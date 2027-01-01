using Azure;
using Azure.Data.Tables;
using LagoVista.CloudStorage.Interfaces;
using LagoVista.CloudStorage.Repositories;
using LagoVista.Core;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.CloudRepos
{
    public sealed class EntityVideoWorker(IServiceScopeFactory scopes, ILogger<EntityVideoWorker> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<EntityVideoRuns>().DrainAsync(ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogError(ex, "Entity video queue unavailable"); }
                await EntityVideoWake.Signal.WaitAsync(TimeSpan.FromSeconds(30), ct);
            }
        }
    }

    public sealed class EntityVideoRuns : IEntityVideoRuns
    {
        private readonly IServiceProvider services;
        private readonly TableClient table;
        private T Get<T>() where T : notnull => services.GetRequiredService<T>();
        public EntityVideoRuns(IMediaServicesConnectionSettings settings, IServiceProvider services)
        {
            this.services = services;
            var account = settings.MediaStorageConnection;
            table = new TableClient(new Uri($"https://{account.AccountId}.table.core.windows.net"), "EntityVideoRuns",
                new TableSharedKeyCredential(account.AccountId, account.AccessKey));
        }

        private static EntityVideoRun Read(TableEntity row) => JsonConvert.DeserializeObject<EntityVideoRun>(row.GetString("Data"));

        public async Task<List<EntityVideoRun>> ListAsync(EntityHeader org, CancellationToken ct)
        {
            var result = new List<EntityVideoRun>();
            await table.CreateIfNotExistsAsync(ct);
            await foreach (var row in table.QueryAsync<TableEntity>(r => r.PartitionKey == org.Id, cancellationToken: ct))
                if (!row.RowKey.StartsWith("batch-", StringComparison.Ordinal) && !row.RowKey.StartsWith("history-", StringComparison.Ordinal)) result.Add(Read(row));
            return result;
        }

        private static TableEntity HistoryRow(string orgId, EntityVideoRun run) =>
            new TableEntity(orgId, "history-" + run.RunId) { ["Data"] = JsonConvert.SerializeObject(run), ["Pending"] = false };

        // Older terminal runs did not have a snapshot. Preserve them before replacing
        // the entity's current row, without consuming space in the batch transaction.
        private async Task PreservePriorAsync(TableEntity row, CancellationToken ct)
        {
            var run = Read(row);
            if (run.Pending || String.IsNullOrWhiteSpace(run.BatchId)) return;
            try { await table.AddEntityAsync(HistoryRow(row.PartitionKey, run), ct); }
            catch (RequestFailedException ex) when (ex.Status == 409) { }
        }

        public async Task<List<EntityVideoBatch>> ListBatchesAsync(EntityHeader org, CancellationToken ct)
        {
            await table.CreateIfNotExistsAsync(ct);
            var batches = new List<EntityVideoBatch>();
            await foreach (var row in table.QueryAsync<TableEntity>(
                TableClient.CreateQueryFilter($"PartitionKey eq {org.Id} and RowKey ge {"batch-"} and RowKey lt {"batch."}"), cancellationToken: ct))
                batches.Add(JsonConvert.DeserializeObject<EntityVideoBatch>(row.GetString("Data")));
            return batches.OrderByDescending(b => b.CreatedUtc).ToList();
        }

        public async Task<InvokeResult<EntityVideoBatch>> GetBatchAsync(string batchId, EntityHeader org, CancellationToken ct)
        {
            if (!Guid.TryParse(batchId, out var id))
                return InvokeResult<EntityVideoBatch>.FromError("Batch not found.");
            await table.CreateIfNotExistsAsync(ct);
            var manifest = await table.GetEntityIfExistsAsync<TableEntity>(org.Id, "batch-" + id.ToString("N"), cancellationToken: ct);
            if (!manifest.HasValue) return InvokeResult<EntityVideoBatch>.FromError("Batch not found.");
            var batch = JsonConvert.DeserializeObject<EntityVideoBatch>(manifest.Value.GetString("Data"));
            foreach (var item in batch.Items)
            {
                var row = await table.GetEntityIfExistsAsync<TableEntity>(org.Id, (batch.EntityType ?? "VirtualTeamMember") + "-" + item.EntityId, cancellationToken: ct);
                var run = row.HasValue ? Read(row.Value) : null;
                if (run?.RunId == item.RunId && run.BatchId == batch.BatchId)
                {
                    item.Run = run;
                    item.CanRetry = run.CanRetry;
                    item.Name ??= row.Value.GetString("JournalEntity");
                }
                else
                {
                    var history = await table.GetEntityIfExistsAsync<TableEntity>(org.Id, "history-" + item.RunId, cancellationToken: ct);
                    if (history.HasValue)
                    {
                        var previous = Read(history.Value);
                        if (previous.BatchId == batch.BatchId) item.Run = previous;
                    }
                }
            }
            return InvokeResult<EntityVideoBatch>.Create(batch);
        }

        public async Task<InvokeResult<EntityVideoRun>> RetryBatchItemAsync(string batchId, string runId, EntityHeader org, EntityHeader user, CancellationToken ct)
        {
            if (!Guid.TryParse(batchId, out var id))
                return InvokeResult<EntityVideoRun>.FromError("Batch not found.");
            await table.CreateIfNotExistsAsync(ct);
            var manifest = await table.GetEntityIfExistsAsync<TableEntity>(org.Id, "batch-" + id.ToString("N"), cancellationToken: ct);
            if (!manifest.HasValue) return InvokeResult<EntityVideoRun>.FromError("Batch not found.");
            var batch = JsonConvert.DeserializeObject<EntityVideoBatch>(manifest.Value.GetString("Data"));
            var item = batch.Items.SingleOrDefault(i => i.RunId == runId || i.PreviousRunIds?.Contains(runId) == true);
            if (item == null) return InvokeResult<EntityVideoRun>.FromError("Batch item not found.");
            var entityType = batch.EntityType ?? "VirtualTeamMember";
            var source = await Get<IEntityVideoCompositionManager>().GetSourceAsync(entityType, item.EntityId, org, user, ct);
            if (source == null || source.Entity.IsDraft || source.Entity.IsDeleted == true)
                return InvokeResult<EntityVideoRun>.FromError("Entity is not active.");
            await Get<Managers.EntityVideoCompositionManager>().AuthorizeProductionAsync(source, org, user);
            var current = await table.GetEntityIfExistsAsync<TableEntity>(org.Id, entityType + "-" + item.EntityId, cancellationToken: ct);
            if (!current.HasValue) return InvokeResult<EntityVideoRun>.FromError("Run is unavailable.");
            var row = current.Value;
            var prior = Read(row);
            if (prior.RunId != item.RunId || prior.BatchId != batch.BatchId)
                return InvokeResult<EntityVideoRun>.FromError("A newer run exists. Review current inventory.");
            // A repeated HTTP request for the same failed run must not create another retry.
            if (item.RunId != runId) return InvokeResult<EntityVideoRun>.Create(prior);
            var run = prior.CreateRetry(Guid.NewGuid().ToId());
            if (run == null) return InvokeResult<EntityVideoRun>.FromError("Only failed runs with a known submission outcome can be retried. Review the engineering execution.");
            item.PreviousRunIds ??= new List<string>();
            item.PreviousRunIds.Add(prior.RunId);
            item.RunId = run.RunId;
            item.Name ??= source.Entity.Name;
            manifest.Value["Data"] = JsonConvert.SerializeObject(batch);
            row["Data"] = JsonConvert.SerializeObject(run);
            row["User"] = JsonConvert.SerializeObject(user);
            row["Pending"] = true;
            row["Until"] = DateTimeOffset.UnixEpoch;
            row["JournalSequence"] = 0L;
            row["JournalState"] = "";
            try
            {
                await table.SubmitTransactionAsync(new[] {
                    new TableTransactionAction(TableTransactionActionType.UpsertReplace, HistoryRow(org.Id, prior)),
                    new TableTransactionAction(TableTransactionActionType.UpdateReplace, row, row.ETag),
                    new TableTransactionAction(TableTransactionActionType.UpdateReplace, manifest.Value, manifest.Value.ETag)
                }, ct);
            }
            catch (RequestFailedException ex) when (ex.Status == 409 || ex.Status == 412)
            {
                return InvokeResult<EntityVideoRun>.FromError("Batch changed. Refresh before retrying.");
            }
            EntityVideoWake.Notify();
            return InvokeResult<EntityVideoRun>.Create(run);
        }

        private static bool PostPresenterType(string entityType) => entityType == "VirtualTeamMember" || entityType == "BusinessCapability";

        private static bool AssociatedCapability(EntityBase member, string capabilityId) =>
            member != null && !member.IsDraft && member.IsDeleted != true &&
            JObject.FromObject(member)["BusinessCapabilities"]?.Any(t => (string)t["Id"] == capabilityId) == true;

        private async Task<List<EntityBase>> CapabilityTrexelsAsync(EntityHeader org) =>
            (await Get<IEntityVideoCatalog>().ListAsync("VirtualTeamMember", org.Id))
                .Where(m => m.OwnerOrganization?.Id == org.Id && !m.IsDraft && m.IsDeleted != true).ToList();

        private static string BindCapabilityTrexel(EntityVideoAction action, IEnumerable<EntityBase> members)
        {
            var matches = members.Where(m => AssociatedCapability(m, action.EntityId)).Select(m => m.Id).Distinct().Take(2).ToArray();
            if (matches.Length != 1) return "Exactly one active associated Trexel is required for capability media production.";
            action.TrexelId = matches[0];
            return null;
        }

        private static string PinCapabilityDeliverable(EntityVideoAction action, EntityVideoCompositionInfo info, bool portrait)
        {
            if (action.EntityType != "BusinessCapability") return null;
            var binding = EntityVideoPlan.CapabilityDeliverable(info, portrait);
            var expected = portrait ? action.ExpectedPortraitDeliverableId : action.ExpectedLandscapeDeliverableId;
            if (!EntityVideoPlan.CapabilityMediaReady(binding) || String.IsNullOrWhiteSpace(binding?.Id))
                return "Create videos and audio before completing this capability.";
            if (expected != null && binding.Id != expected)
                return "The selected capability deliverable changed. Refresh and review.";
            if (portrait) action.ExpectedPortraitDeliverableId = binding.Id;
            else action.ExpectedLandscapeDeliverableId = binding.Id;
            return null;
        }

        public async Task<InvokeResult<EntityVideoRun>> StartAsync(EntityVideoAction action, EntityHeader org, EntityHeader user, CancellationToken ct)
        {
            if (action.PrepareMediaOnly)
            {
                if (action.EntityType != "BusinessCapability" || action.Orientation != "both")
                    return InvokeResult<EntityVideoRun>.FromError("Create videos and audio for both orientations of a Business Capability.");
                action.PostPresenterOnly = false;
                action.TemplatesOnly = false;
            }
            else if (action.PostPresenterOnly)
            {
                if (!PostPresenterType(action.EntityType) || (action.Orientation != "landscape" && action.Orientation != "portrait" && action.Orientation != "both"))
                    return InvokeResult<EntityVideoRun>.FromError("Select a Trexel or Business Capability and landscape, portrait or both.");
            }
            else EntityVideoPlan.TemplateKey(action.EntityType, false);
            var manager = Get<IEntityVideoCompositionManager>();
            var source = await manager.GetSourceAsync(action.EntityType, action.EntityId, org, user, ct);
            if (source == null) return InvokeResult<EntityVideoRun>.FromError("Entity not found.");
            await Get<Managers.EntityVideoCompositionManager>().AuthorizeProductionAsync(source, org, user);
            if (action.PostPresenterOnly || action.PrepareMediaOnly)
            {
                if (source.Entity.IsDraft || source.Entity.IsDeleted == true)
                    return InvokeResult<EntityVideoRun>.FromError("Only active, non-draft entities can be processed.");
                if (action.EntityType == "BusinessCapability" && (action.PrepareMediaOnly ||
                    new[] { false, true }.Any(p => (action.Orientation == "both" || action.Orientation == (p ? "portrait" : "landscape")) &&
                        EntityVideoPlan.CapabilityDeliverable(source.Source.VideoCompositionInfo, p)?.Composition?.Id == null)))
                {
                    var associationError = BindCapabilityTrexel(action, await CapabilityTrexelsAsync(org));
                    if (associationError != null) return InvokeResult<EntityVideoRun>.FromError(associationError);
                }
                foreach (var portrait in new[] { false, true }.Where(p => action.Orientation == "both" || action.Orientation == (p ? "portrait" : "landscape")))
                {
                    var error = action.PrepareMediaOnly ? null : PinCapabilityDeliverable(action, source.Source.VideoCompositionInfo, portrait);
                    if (error != null) return InvokeResult<EntityVideoRun>.FromError(error);
                }
            }
            if (action.EntityType == "VirtualTeamMember")
            {
                action.TrexelId = action.EntityId;
                if (!action.PostPresenterOnly && !action.TemplatesOnly && source.Entity.GetType().GetProperty("AvatarImage")?.GetValue(source.Entity) == null)
                    return InvokeResult<EntityVideoRun>.FromError("Add a profile image before starting video production.");
            }
            await table.CreateIfNotExistsAsync(ct);
            var key = action.EntityType + "-" + source.Entity.Id;
            var prior = await table.GetEntityIfExistsAsync<TableEntity>(org.Id, key, cancellationToken: ct);
            var row = prior.HasValue ? prior.Value : new TableEntity(org.Id, key);
            if (prior.HasValue && Read(row).Pending) return InvokeResult<EntityVideoRun>.Create(Read(row));
            if (prior.HasValue) await PreservePriorAsync(row, ct);
            var run = new EntityVideoRun { Action = action, RunId = Guid.NewGuid().ToId(), Stage = "Queued", Portrait = action.PostPresenterOnly && action.Orientation == "portrait" };
            action.EntityId = source.Entity.Id;
            row["Data"] = JsonConvert.SerializeObject(run);
            row["Org"] = JsonConvert.SerializeObject(org);
            row["User"] = JsonConvert.SerializeObject(user);
            row["Pending"] = true;
            // Only runs accepted after this change participate. A retry gets its own RunId.
            row["JournalSequence"] = 0L;
            row["JournalState"] = "";
            row["JournalEntity"] = source.Entity.Name ?? action.EntityType;
            row["Until"] = DateTimeOffset.UnixEpoch;
            try
            {
                if (prior.HasValue) await table.UpdateEntityAsync(row, row.ETag, TableUpdateMode.Replace, ct);
                else await table.AddEntityAsync(row, ct);
            }
            catch (RequestFailedException ex) when (ex.Status == 409 || ex.Status == 412)
            {
                return InvokeResult<EntityVideoRun>.Create(Read((await table.GetEntityAsync<TableEntity>(org.Id, key, cancellationToken: ct)).Value));
            }
            EntityVideoWake.Notify();
            return InvokeResult<EntityVideoRun>.Create(run);
        }

        // The manifest and every selected entity run are inserted in the same table
        // transaction. A browser disconnect cannot leave a partially submitted batch.
        public async Task<InvokeResult<EntityVideoBatch>> StartBatchAsync(EntityVideoBatchRequest request, EntityHeader org, EntityHeader user, CancellationToken ct)
        {
            if (request == null || !Guid.TryParse(request.BatchId, out var batchGuid) ||
                request.Actions == null || request.Actions.Count == 0 || request.Actions.Count > 99 ||
                request.Actions.Any(a => a == null || !PostPresenterType(a.EntityType) ||
                    String.IsNullOrWhiteSpace(a.EntityId) || (a.Orientation != "landscape" && a.Orientation != "portrait" && a.Orientation != "both")) ||
                request.Actions.Select(a => a.EntityType).Distinct().Count() != 1 ||
                request.Actions.Select(a => a.PrepareMediaOnly).Distinct().Count() != 1 ||
                request.Actions.Any(a => a.PrepareMediaOnly && (a.EntityType != "BusinessCapability" || a.Orientation != "both")) ||
                request.Actions.Select(a => a.EntityId.ToUpperInvariant()).Distinct().Count() != request.Actions.Count)
                return InvokeResult<EntityVideoBatch>.FromError("Select 1–99 distinct active entities of the same type with a valid orientation.");

            await table.CreateIfNotExistsAsync(ct);
            var batchId = batchGuid.ToString("N");
            var batchKey = "batch-" + batchId;
            var saved = await table.GetEntityIfExistsAsync<TableEntity>(org.Id, batchKey, cancellationToken: ct);
            if (saved.HasValue)
                return InvokeResult<EntityVideoBatch>.Create(JsonConvert.DeserializeObject<EntityVideoBatch>(saved.Value.GetString("Data")));
            var batch = new EntityVideoBatch { EntityType = request.Actions[0].EntityType, PrepareMediaOnly = request.Actions[0].PrepareMediaOnly, BatchId = batchId, CreatedUtc = DateTimeOffset.UtcNow };
            var changes = new List<TableTransactionAction>();
            var manager = Get<IEntityVideoCompositionManager>();
            var policy = batch.PrepareMediaOnly ? null : await Get<IEntityVideoTemplatePolicy>().GetAsync(org, user);
            List<EntityBase> members = null;
            foreach (var action in request.Actions)
            {
                var source = await manager.GetSourceAsync(action.EntityType, action.EntityId, org, user, ct);
                if (source == null || source.Entity.IsDraft || source.Entity.IsDeleted == true)
                    return InvokeResult<EntityVideoBatch>.FromError("A selected entity is no longer active. Refresh the inventory.");
                await Get<Managers.EntityVideoCompositionManager>().AuthorizeProductionAsync(source, org, user);
                var info = source.Source.VideoCompositionInfo ?? new EntityVideoCompositionInfo();
                if (action.EntityType == "BusinessCapability" && (action.PrepareMediaOnly ||
                    new[] { false, true }.Any(p => (action.Orientation == "both" || action.Orientation == (p ? "portrait" : "landscape")) &&
                        EntityVideoPlan.CapabilityDeliverable(info, p)?.Composition?.Id == null)))
                {
                    members ??= await CapabilityTrexelsAsync(org);
                    var associationError = BindCapabilityTrexel(action, members);
                    if (associationError != null) return InvokeResult<EntityVideoBatch>.FromError(source.Entity.Name + ": " + associationError);
                }
                foreach (var portrait in new[] { false, true }.Where(p => !action.PrepareMediaOnly && (action.Orientation == "both" || action.Orientation == (p ? "portrait" : "landscape"))))
                {
                    var bindingError = PinCapabilityDeliverable(action, info, portrait);
                    if (bindingError != null) return InvokeResult<EntityVideoBatch>.FromError(source.Entity.Name + ": " + bindingError);
                    var targetId = policy.Resolve(action.EntityType, portrait, info);
                    if (String.IsNullOrWhiteSpace(targetId))
                        return InvokeResult<EntityVideoBatch>.FromError("Configure the target template for " + source.Entity.Name);
                    var master = await Get<IVideoCompositionTemplateManager>().GetVideoCompositionTemplateAsync(targetId, org, user);
                    var expectedId = portrait ? action.ExpectedPortraitTemplateId : action.ExpectedLandscapeTemplateId;
                    var expectedVersion = portrait ? action.ExpectedPortraitTemplateVersion : action.ExpectedLandscapeTemplateVersion;
                    if (!EntityVideoTemplateDefaults.IsValidSelection(master, portrait) ||
                        master.Id != expectedId || master.Version != expectedVersion)
                        return InvokeResult<EntityVideoBatch>.FromError("Template changed for " + source.Entity.Name + ". Refresh and review the batch.");
                }
                action.PostPresenterOnly = !action.PrepareMediaOnly;
                action.TemplatesOnly = false;
                action.EntityId = source.Entity.Id;
                if (action.EntityType == "VirtualTeamMember") action.TrexelId = source.Entity.Id;
                var key = action.EntityType + "-" + action.EntityId;
                var prior = await table.GetEntityIfExistsAsync<TableEntity>(org.Id, key, cancellationToken: ct);
                if (prior.HasValue && Read(prior.Value).Pending)
                    return InvokeResult<EntityVideoBatch>.FromError("Production already pending for " + source.Entity.Name + ". Refresh the inventory.");
                var row = prior.HasValue ? prior.Value : new TableEntity(org.Id, key);
                if (prior.HasValue) await PreservePriorAsync(row, ct);
                var run = new EntityVideoRun { Action = action, BatchId = batchId, RunId = Guid.NewGuid().ToId(),
                    Stage = "Queued", Portrait = action.Orientation == "portrait" };
                row["Data"] = JsonConvert.SerializeObject(run);
                row["Org"] = JsonConvert.SerializeObject(org);
                row["User"] = JsonConvert.SerializeObject(user);
                row["Pending"] = true;
                row["JournalSequence"] = 0L;
                row["JournalState"] = "";
                row["JournalEntity"] = source.Entity.Name ?? action.EntityType;
                row["Until"] = DateTimeOffset.UnixEpoch;
                changes.Add(new TableTransactionAction(prior.HasValue ? TableTransactionActionType.UpdateReplace : TableTransactionActionType.Add, row, prior.HasValue ? row.ETag : default));
                batch.Items.Add(new EntityVideoBatchItem { EntityId = action.EntityId, RunId = run.RunId, Orientation = action.Orientation, Name = source.Entity.Name });
            }
            var manifest = new TableEntity(org.Id, batchKey) { ["Data"] = JsonConvert.SerializeObject(batch), ["Pending"] = false };
            changes.Add(new TableTransactionAction(TableTransactionActionType.Add, manifest));
            try { await table.SubmitTransactionAsync(changes, ct); }
            catch (RequestFailedException ex) when (ex.Status == 409 || ex.Status == 412)
            {
                saved = await table.GetEntityIfExistsAsync<TableEntity>(org.Id, batchKey, cancellationToken: ct);
                if (saved.HasValue)
                    return InvokeResult<EntityVideoBatch>.Create(JsonConvert.DeserializeObject<EntityVideoBatch>(saved.Value.GetString("Data")));
                return InvokeResult<EntityVideoBatch>.FromError("Production changed while submitting. Refresh and review the batch.");
            }
            EntityVideoWake.Notify();
            return InvokeResult<EntityVideoBatch>.Create(batch);
        }

        internal async Task DrainAsync(CancellationToken ct)
        {
            await table.CreateIfNotExistsAsync(ct);
            var now = DateTimeOffset.UtcNow;
            await foreach (var row in table.QueryAsync<TableEntity>(TableClient.CreateQueryFilter($"Pending eq true and Until le {now}"), cancellationToken: ct))
            {
                var run = Read(row);
                async Task Save(bool claim)
                {
                    // Persist the milestone number with the media checkpoint. Repeated polls
                    // and competing workers cannot both commit a transition under the same ETag.
                    var sequence = row.GetInt64("JournalSequence");
                    var step = (run.Portrait ? "Portrait" : "Landscape") + " / " + run.Stage;
                    var state = String.Join("|", step, run.ProductionId, run.CompositionId, run.AttemptId);
                    var changed = sequence.HasValue && row.GetString("JournalState") != state;
                    if (changed)
                    {
                        row["JournalSequence"] = ++sequence;
                        row["JournalState"] = state;
                    }
                    if (run.BatchId != null) run.CaptureStage();
                    row["Data"] = JsonConvert.SerializeObject(run);
                    row["Pending"] = run.Pending;
                    row["Until"] = claim ? DateTimeOffset.UtcNow.AddMinutes(10) : DateTimeOffset.UnixEpoch;
                    if (!run.Pending && run.BatchId != null)
                    {
                        await table.SubmitTransactionAsync(new[] {
                            new TableTransactionAction(TableTransactionActionType.UpdateReplace, row, row.ETag),
                            new TableTransactionAction(TableTransactionActionType.UpsertReplace, HistoryRow(row.PartitionKey, run))
                        }, ct);
                    }
                    else
                    {
                        var response = await table.UpdateEntityAsync(row, row.ETag, TableUpdateMode.Replace, ct);
                        row.ETag = response.Headers.ETag.Value;
                    }
                    if (changed)
                    {
                        try
                        {
                            await Get<IEntityVideoOperationJournal>().RecordRunAsync(row.PartitionKey,
                                row.GetString("JournalEntity"), run, step, sequence.Value, ct);
                        }
                        catch (Exception error) when (!ct.IsCancellationRequested)
                        {
                            // Never retry a paid operation because diagnostics failed.
                            Get<ILogger<EntityVideoRuns>>().LogWarning(error,
                                "Could not journal video run {RunId} milestone {Sequence}", run.RunId, sequence);
                        }
                    }
                }
                try { await Save(true); }
                catch (RequestFailedException ex) when (ex.Status == 412) { continue; }
                try
                {
                    await Advance(run, JsonConvert.DeserializeObject<EntityHeader>(row.GetString("Org")),
                        JsonConvert.DeserializeObject<EntityHeader>(row.GetString("User")), () => Save(true), ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    run.FailedStage = run.Stage;
                    run.RetryRequiresReview = ((run.Stage == "Submitting assembly" || run.Stage == "Submitting publication" ||
                        run.Stage == "Submitting presenter" || run.Action.PrepareMediaOnly) &&
                        (!(ex is InvalidOperationException) || ex.Message.StartsWith("Submission interrupted", StringComparison.Ordinal))) ||
                        run.Stage == "Submitting presenter";
                    run.Stage = "Failed";
                    run.Error = ex is InvalidOperationException ? ex.Message : "Check video production logs for run " + run.RunId;
                    Get<ILogger<EntityVideoRuns>>().LogError(ex, "Video run {RunId} failed", run.RunId);
                }
                await Save(false);
            }
        }

        private static T Require<T>(InvokeResult<T> result)
        {
            if (!result.Successful) throw new InvalidOperationException(result.Errors.First().Message);
            return result.Result;
        }

        // Explicit post-presenter completion. Never invokes an avatar or presenter generation API.
        private async Task AdvancePostPresenter(EntityVideoRun run, EntityHeader org, EntityHeader user, Func<Task> checkpoint, CancellationToken ct)
        {
            var a = run.Action;
            var manager = Get<IEntityVideoCompositionManager>();
            var source = await manager.GetSourceAsync(a.EntityType, a.EntityId, org, user, ct);
            if (source == null || source.Entity.IsDraft || source.Entity.IsDeleted == true)
                throw new InvalidOperationException("Entity is not active.");
            await Get<Managers.EntityVideoCompositionManager>().AuthorizeProductionAsync(source, org, user);
            var info = source.Source.VideoCompositionInfo ?? new EntityVideoCompositionInfo();
            var property = run.Portrait ? "PortraitIntroVideoUrl" : "LandscapeIntroVideoUrl";
            var otherProperty = run.Portrait ? "LandscapeIntroVideoUrl" : "PortraitIntroVideoUrl";
            var url = source.Entity.GetType().GetProperty(property)?.GetValue(source.Entity) as string;
            var otherUrl = source.Entity.GetType().GetProperty(otherProperty)?.GetValue(source.Entity) as string;
            var policy = await Get<IEntityVideoTemplatePolicy>().GetAsync(org, user);
            var targetId = policy.Resolve(a.EntityType, run.Portrait, info);
            if (String.IsNullOrWhiteSpace(targetId))
                throw new InvalidOperationException("Configure the target template.");
            var master = await Get<IVideoCompositionTemplateManager>().GetVideoCompositionTemplateAsync(targetId, org, user);
            if (!EntityVideoTemplateDefaults.IsValidSelection(master, run.Portrait))
                throw new InvalidOperationException("The selected target template is inactive or has the wrong orientation.");
            if (run.BatchId != null && (master.Id != (run.Portrait ? a.ExpectedPortraitTemplateId : a.ExpectedLandscapeTemplateId) ||
                master.Version != (run.Portrait ? a.ExpectedPortraitTemplateVersion : a.ExpectedLandscapeTemplateVersion)))
                throw new InvalidOperationException("The approved batch template changed. Review and submit the updated target.");
            var capability = a.EntityType == "BusinessCapability";
            var binding = capability ? EntityVideoPlan.CapabilityDeliverable(info, run.Portrait)
                : run.Portrait ? info.Deliverables?.LastOrDefault(d => d.Key == "portrait") : null;
            if (capability)
            {
                var expected = run.Portrait ? a.ExpectedPortraitDeliverableId : a.ExpectedLandscapeDeliverableId;
                if (!EntityVideoPlan.CapabilityMediaReady(binding) || expected != binding.Id)
                    throw new InvalidOperationException("The approved capability deliverable changed or is missing. Review the workbench.");
                run.DeliverableId ??= binding.Id;
                if (run.DeliverableId != binding.Id)
                    throw new InvalidOperationException("The capability deliverable changed.");
            }
            run.CompositionId ??= (capability || run.Portrait ? binding?.Composition : info.Composition)?.Id;
            var c = run.CompositionId == null ? null : await Get<IVideoCompositionManager>().GetVideoCompositionAsync(run.CompositionId, org, user);
            if (run.CompositionId != null && c == null)
                throw new InvalidOperationException("The bound composition is unavailable.");
            if (capability && c != null && (c.SourceEntity?.Id != a.EntityId || c.SourceEntityType != a.EntityType ||
                c.SourceDeliverableId != binding.Id || c.Id != binding.Composition.Id))
                throw new InvalidOperationException("The composition does not match the approved capability deliverable.");

            if (run.Stage == "Submitting assembly" || run.Stage == "Submitting publication")
            {
                if (c?.AssemblyState?.AttemptId == null || c.AssemblyState.AttemptId == run.AttemptId)
                    throw new InvalidOperationException("Submission interrupted. Check the workbench before resuming.");
                run.AttemptId = c.AssemblyState.AttemptId;
                run.Stage = run.Stage == "Submitting assembly" ? "Waiting for assembly" : "Waiting for publication";
            }
            if (run.BatchId != null && c?.AssemblyState?.AttemptId != null && c.AssemblyState.AttemptId == run.AttemptId)
            {
                var attempt = c.AssemblyHistory?.LastOrDefault(h => h.AttemptId == run.AttemptId);
                if (attempt?.Kind == "assemble") run.CurrentResult().AssemblyOperationId = attempt.EngineeringOperationId;
                if (attempt?.Kind == "publish") run.CurrentResult().PublicationOperationId = attempt.EngineeringOperationId;
            }
            var waiting = run.Stage == "Waiting for assembly" || run.Stage == "Waiting for publication" || run.Stage == "Waiting for processor";
            if (waiting)
            {
                if (c?.AssemblyState?.AttemptId == null || c.AssemblyState.AttemptId != run.AttemptId)
                    throw new InvalidOperationException("Processor attempt changed.");
                if (c.AssemblyState.Stage == VideoCompositionAssemblyStage.Failed)
                    throw new InvalidOperationException("Processor failed. Check attempt " + run.AttemptId);
                // A Completed progress milestone precedes the final artifact registration callback.
                if (!EntityVideoPlan.ProcessorCompletionRecorded(c)) return;
            }
            if (c?.AssemblyState != null && c.AssemblyState.Stage != VideoCompositionAssemblyStage.None &&
                !EntityVideoPlan.ProcessorCompletionRecorded(c) && c.AssemblyState.Stage != VideoCompositionAssemblyStage.Failed)
            {
                run.Stage = "Waiting for processor";
                run.AttemptId = c.AssemblyState.AttemptId;
                return;
            }
            // Reconcile already published or assembled work without requiring presenter footage.
            var plan = EntityVideoPlan.EvaluatePostPresenter(url, c, master.Id, master.Version, false,
                c?.OutputMediaResource?.Id != null && c.IsCurrent);
            if (plan.Next == EntityVideoStep.Done || plan.Next == EntityVideoStep.UpdateUrl)
            {
                if (plan.Next == EntityVideoStep.UpdateUrl)
                {
                    var vimeoId = EntityVideoPlan.VimeoId(c.VimeoVideoUrl);
                    if (vimeoId == null || vimeoId == EntityVideoPlan.VimeoId(otherUrl))
                        throw new InvalidOperationException("Publication must have a valid Vimeo URL distinct from the other orientation.");
                    var patch = await Get<IEntityUtilsRepository>().PatchEntityFieldsAsync(a.EntityId,
                        new Dictionary<string, JToken> { [property] = new JValue(c.VimeoVideoUrl) }, user, ct);
                    if (!patch.Successful) throw new InvalidOperationException(patch.Errors.First().Message);
                }
                if (run.BatchId != null) run.CompleteOrientation(plan.Next == EntityVideoStep.UpdateUrl);
                if (a.Orientation == "both" && !run.Portrait)
                {
                    run.Portrait = true;
                    run.DeliverableId = run.AttemptId = run.ProductionId = run.CompositionId = null;
                    run.Stage = "Queued";
                    EntityVideoWake.Notify();
                }
                else run.Stage = "Completed";
                return;
            }
            var confirmedReview = run.BatchId == null ? a.ConfirmTemplateReview :
                run.Portrait ? a.ConfirmPortraitReview : a.ConfirmLandscapeReview;
            if (EntityVideoPlan.RequiresReview(c, master.Id) && !confirmedReview)
                throw new InvalidOperationException("Review the template migration or unknown publication provenance before replacing the video.");
            if (run.Stage == "Waiting for publication")
                throw new InvalidOperationException("Publication completed without matching template provenance.");
            if (run.Stage == "Waiting for assembly" && plan.Next != EntityVideoStep.Publish)
                throw new InvalidOperationException("Assembly completed without matching template provenance.");

            VideoProduction p = null;
            var fallback = false;
            if (plan.Next != EntityVideoStep.Publish && capability)
            {
                if (c != null ? !EntityVideoPlan.PreparedCapability(c) : !EntityVideoPlan.CapabilityMediaReady(binding))
                    throw new InvalidOperationException("Create videos and audio before completing this capability.");
                plan = EntityVideoPlan.EvaluatePostPresenter(url, c, master.Id, master.Version, true, false);
            }
            else if (plan.Next != EntityVideoStep.Publish)
            {
                var productions = Get<IVideoProductionManager>();
                var id = (run.Portrait ? binding?.VideoProduction : info.VideoProduction)?.Id;
                if (!String.IsNullOrWhiteSpace(id)) p = await productions.GetVideoProductionAsync(id, org, user);
                bool Ready(VideoProduction candidate) => EntityVideoPlan.PresenterReady(candidate?.Status?.Value, candidate?.FinalVideoMediaResource?.Id);
                if (run.Portrait && !Ready(p) && !String.IsNullOrWhiteSpace(info.VideoProduction?.Id))
                {
                    var landscape = await productions.GetVideoProductionAsync(info.VideoProduction.Id, org, user);
                    if (Ready(landscape)) { p = landscape; fallback = true; }
                }
                if (!Ready(p)) throw new InvalidOperationException("No completed reusable presenter. Create the presenter in the existing workbench.");
                run.ProductionId = p.Id;
                plan = EntityVideoPlan.EvaluatePostPresenter(url, c, master.Id, master.Version, true, false);
            }
            var next = plan.Next;
            if (!capability && next == EntityVideoStep.Assemble && (fallback || c.Blocks?.SingleOrDefault(b => b.Role == VideoCompositionBlockRole.Content)?.MediaResource?.Id != p.FinalVideoMediaResource.Id))
                next = EntityVideoStep.ApplyTemplate;
            if (next == EntityVideoStep.Assemble || next == EntityVideoStep.Publish)
            {
                var assemble = next == EntityVideoStep.Assemble;
                run.Stage = assemble ? "Submitting assembly" : "Submitting publication";
                run.AttemptId = c.AssemblyState?.AttemptId;
                await checkpoint();
                var processor = Get<IVideoAssemblyRequestManager>();
                var result = assemble ? await processor.PrepareAssemblyRequestAsync(c.Id, 3, org, user, ct)
                    : await processor.PrepareVimeoPublishRequestAsync(c.Id, org, user, ct);
                if (assemble && !result.Successful && result.Errors.Any(e => e.Message == EntityVideoPlan.AssemblyCapacityWaitMessage))
                {
                    run.Stage = "Waiting for assembly capacity";
                    return;
                }
                var job = Require(result);
                run.AttemptId = job.Composition.AssemblyState.AttemptId;
                run.Stage = assemble ? "Waiting for assembly" : "Waiting for publication";
                if (run.BatchId != null)
                {
                    var resultState = run.CurrentResult();
                    resultState.WorkPerformed = true;
                    if (assemble) resultState.AssemblyOperationId = job.Composition.AssemblyState.EngineeringOperationId;
                    else resultState.PublicationOperationId = job.Composition.AssemblyState.EngineeringOperationId;
                }
                return;
            }
            if (next != EntityVideoStep.ApplyTemplate)
                throw new InvalidOperationException("No post-presenter action is available.");
            if (run.Stage == "Composition ready")
                throw new InvalidOperationException("The applied composition does not match the target or presenter.");
            if (capability)
            {
                if (run.BatchId != null) run.CurrentResult().WorkPerformed = true;
                run.Stage = "Applying template";
                await checkpoint();
                var capabilityManager = Get<Managers.EntityVideoCompositionManager>();
                if (c != null)
                    run.CompositionId = Require(await capabilityManager.ApplyExistingCapabilityTemplateAsync(
                        a.EntityId, binding.Id, master.Id, org, user, ct)).Id;
                else
                {
                    var trexel = await manager.GetSourceAsync("VirtualTeamMember", a.TrexelId, org, user, ct);
                    if (!AssociatedCapability(trexel?.Entity, a.EntityId))
                        throw new InvalidOperationException("The associated Trexel changed. Refresh and review.");
                    run.CompositionId = Require(await capabilityManager.CreateCapabilityFromPreparedMediaAsync(
                        CapabilityRequest(a, binding, master.Id), org, user, ct)).Id;
                }
                run.Stage = "Composition ready";
                EntityVideoWake.Notify();
                return;
            }
            if (fallback)
            {
                binding ??= new EntityVideoCompositionDeliverable { Key = "portrait", Name = "Portrait" };
                binding.VideoProduction = p.ToEntityHeader();
                binding.VideoAvatar = p.VideoAvatar ?? info.VideoAvatar;
                info.Deliverables ??= new List<EntityVideoCompositionDeliverable>();
                if (!info.Deliverables.Contains(binding)) info.Deliverables.Add(binding);
                var linked = await manager.PatchVideoCompositionInfoAsync(a.EntityType, a.EntityId, info, org, user, ct);
                if (!linked.Successful) throw new InvalidOperationException(linked.Errors.First().Message);
            }
            if (run.BatchId != null) run.CurrentResult().WorkPerformed = true;
            run.Stage = "Applying template";
            await checkpoint();
            run.CompositionId = Require(await Get<IEntityVideoProductionOrchestrator>().CreateCompositionAsync(
                new CreateEntityVideoCompositionFromProductionRequest {
                    EntityType = a.EntityType, EntityId = a.EntityId, VideoAvatarId = p.VideoAvatar?.Id ?? info.VideoAvatar?.Id,
                    DeliverableKey = run.Portrait ? "portrait" : null, RunId = run.RunId, CompositionTemplateId = master.Id
                }, org, user, ct)).Composition.Id;
            run.Stage = "Composition ready";
            EntityVideoWake.Notify();
        }

        private static CreateEntityVideoCompositionRequest CapabilityRequest(EntityVideoAction action, EntityVideoCompositionDeliverable binding, string templateId = null) =>
            new CreateEntityVideoCompositionRequest {
                EntityType = action.EntityType, EntityId = action.EntityId, TrexelId = action.TrexelId,
                DeliverableId = binding.Id, DeliverableKey = binding.Key, DeliverableName = binding.Name,
                VideoAvatarId = binding.VideoAvatar?.Id, Locale = binding.Locale, CompositionTemplateId = templateId,
                SourceEntityProperty = "VideoPresentation"
            };

        private async Task AdvanceCapabilityMedia(EntityVideoRun run, EntityHeader org, EntityHeader user, Func<Task> checkpoint, CancellationToken ct)
        {
            var a = run.Action;
            var manager = Get<IEntityVideoCompositionManager>();
            var source = await manager.GetSourceAsync(a.EntityType, a.EntityId, org, user, ct);
            if (source == null || source.Entity.IsDraft || source.Entity.IsDeleted == true)
                throw new InvalidOperationException("Entity is not active.");
            var capabilityManager = Get<Managers.EntityVideoCompositionManager>();
            await capabilityManager.AuthorizeProductionAsync(source, org, user);
            var trexel = await manager.GetSourceAsync("VirtualTeamMember", a.TrexelId, org, user, ct);
            if (!AssociatedCapability(trexel?.Entity, a.EntityId))
                throw new InvalidOperationException("The associated Trexel changed. Refresh and review.");
            var info = source.Source.VideoCompositionInfo ?? new EntityVideoCompositionInfo();
            var binding = EntityVideoPlan.CapabilityDeliverable(info, run.Portrait);
            if (run.DeliverableId != null && binding?.Id != run.DeliverableId && run.Stage != "Submitting presenter")
                throw new InvalidOperationException("The selected capability deliverable changed. Refresh and review.");

            void Finish(bool work)
            {
                if (run.BatchId != null) run.CompleteOrientation(work);
                if (!run.Portrait)
                {
                    run.Portrait = true;
                    run.DeliverableId = run.ProductionId = null;
                    run.Stage = "Queued";
                    EntityVideoWake.Notify();
                }
                else run.Stage = "Completed";
            }

            if (binding?.Composition?.Id != null)
            {
                var composition = await Get<IVideoCompositionManager>().GetVideoCompositionAsync(binding.Composition.Id, org, user);
                if (!EntityVideoPlan.PreparedCapability(composition))
                    throw new InvalidOperationException("The existing composition is missing presenter or narration media. Review the workbench.");
                Finish(false);
                return;
            }
            var productions = Get<IVideoProductionManager>();
            var production = binding?.VideoProduction?.Id == null ? null :
                await productions.GetVideoProductionAsync(binding.VideoProduction.Id, org, user);
            if (run.Stage == "Submitting presenter" && (binding?.Id != run.DeliverableId || production == null ||
                production.Status?.Value == VideoProductionStatus.Draft || production.Status?.Value == VideoProductionStatus.Failed))
                throw new InvalidOperationException("Submission interrupted. Review the saved presenter before retrying.");
            if (binding == null)
            {
                var member = JObject.FromObject(trexel.Entity);
                var avatarId = (string)member["VideoAvatar"]?["Id"] ?? trexel.Source.VideoCompositionInfo?.VideoAvatar?.Id;
                if (String.IsNullOrWhiteSpace(avatarId))
                    throw new InvalidOperationException("The associated Trexel has no presenter avatar.");
                var avatar = await Get<IVideoAvatarManager>().GetVideoAvatarAsync(avatarId, org, user);
                var look = VideoAvatarLookSelection.Resolve(avatar, trexel.Source.VideoCompositionInfo?.VideoAvatarLookId);
                if (avatar?.Status?.Value != VideoAvatarStatus.Ready || look?.Status?.Value != VideoAvatarStatus.Ready ||
                    String.IsNullOrWhiteSpace(avatar.GetDefaultVoice()?.VoiceId))
                    throw new InvalidOperationException("The associated Trexel needs a ready avatar, look and voice.");
                var landscape = run.Portrait ? EntityVideoPlan.CapabilityDeliverable(info, false) : null;
                if (run.Portrait && landscape?.VideoProduction?.Id == null)
                    throw new InvalidOperationException("Prepare the landscape presenter first.");
                run.DeliverableId = Guid.NewGuid().ToId().Value;
                run.Stage = "Submitting presenter";
                if (run.BatchId != null) run.CurrentResult().WorkPerformed = true;
                await checkpoint();
                var orientation = run.Portrait ? "portrait" : "landscape";
                var workspace = Require(await manager.PrepareCapabilityProductionAsync(new PrepareEntityVideoProductionRequest {
                    EntityType = a.EntityType, EntityId = a.EntityId, TrexelId = a.TrexelId, VideoAvatarId = avatarId,
                    Orientation = orientation, DeliverableId = run.DeliverableId,
                    DeliverableKey = "capability-" + orientation + "-" + run.DeliverableId,
                    DeliverableName = source.Entity.Name + " " + orientation, RunId = run.RunId,
                    Locale = landscape?.Locale, ReuseLandscapePresenter = run.Portrait, ReusedPresenterDeliverableId = landscape?.Id
                }, org, user, ct));
                run.ProductionId = workspace.VideoProduction?.Id;
                run.Stage = "Waiting for presenter";
                EntityVideoWake.Notify();
                return;
            }
            run.DeliverableId = binding.Id;
            run.ProductionId = production?.Id;
            if (production == null || production.Status?.Value == VideoProductionStatus.Failed ||
                production.Status?.Value == VideoProductionStatus.Draft)
                throw new InvalidOperationException("Submission interrupted or presenter failed. Review the existing presenter in the workbench.");
            if (!EntityVideoPlan.PresenterReady(production.Status?.Value, production.FinalVideoMediaResource?.Id))
            {
                run.Stage = "Waiting for presenter";
                if (production.Status?.Value != VideoProductionStatus.ImportingProviderVideo)
                    Require(await productions.RefreshVideoProductionStatusAsync(production.Id, org, user));
                return;
            }
            if (binding.NarrationState == "Completed")
            {
                Finish(false);
                return;
            }
            run.Stage = "Preparing slide audio";
            if (run.BatchId != null) run.CurrentResult().WorkPerformed = true;
            await checkpoint();
            Require(await capabilityManager.PrepareCapabilityMediaAsync(CapabilityRequest(a, binding), run.RunId,
                org, user, checkpoint, ct));
            Finish(true);
        }

        private async Task Advance(EntityVideoRun run, EntityHeader org, EntityHeader user, Func<Task> checkpoint, CancellationToken ct)
        {
            if (run.Action.PrepareMediaOnly)
            {
                await AdvanceCapabilityMedia(run, org, user, checkpoint, ct);
                return;
            }
            if (run.Action.PostPresenterOnly)
            {
                await AdvancePostPresenter(run, org, user, checkpoint, ct);
                return;
            }
            var a = run.Action;
            var manager = Get<IEntityVideoCompositionManager>();
            var source = await manager.GetSourceAsync(a.EntityType, a.EntityId, org, user, ct);
            await Get<Managers.EntityVideoCompositionManager>().AuthorizeProductionAsync(source, org, user);
            var info = source.Source.VideoCompositionInfo;
            bool cap = a.EntityType == "BusinessCapability";
            var orientation = run.Portrait ? "portrait" : "landscape";
            var property = run.Portrait ? "PortraitIntroVideoUrl" : "LandscapeIntroVideoUrl";
            var url = source.Entity.GetType().GetProperty(property)?.GetValue(source.Entity) as string;
            var key = EntityVideoPlan.TemplateKey(a.EntityType, run.Portrait);
            var templates = await Get<IVideoCompositionTemplateManager>().GetVideoCompositionTemplatesForOrgAsync(org, user, new ListRequest { PageIndex = 1, PageSize = 500 });
            var master = templates.Model.SingleOrDefault(t => t.Key == key && t.IsActive)
                ?? throw new InvalidOperationException("Active template missing: " + key);
            var binding = info.Deliverables?.LastOrDefault(d => cap
                ? d.Key?.StartsWith("capability-" + orientation + "-", StringComparison.OrdinalIgnoreCase) == true
                : run.Portrait && d.Key == "portrait");
            var primary = !cap && !run.Portrait;
            run.DeliverableId ??= binding?.Id ?? Guid.NewGuid().ToId().Value;
            if (!run.Portrait) run.LandscapeId = run.DeliverableId;
            var deliverableKey = cap ? binding?.Key ?? "capability-" + orientation + "-" + run.DeliverableId : run.Portrait ? "portrait" : null;
            run.CompositionId ??= (primary ? info.Composition : binding?.Composition)?.Id;
            run.ProductionId ??= (primary ? info.VideoProduction : binding?.VideoProduction)?.Id;
            var c = run.CompositionId == null ? null : await Get<IVideoCompositionManager>().GetVideoCompositionAsync(run.CompositionId, org, user);
            if (run.Stage == "Submitting assembly" || run.Stage == "Submitting publication")
            {
                if (c?.AssemblyState?.AttemptId == null || c.AssemblyState.AttemptId == run.AttemptId)
                    throw new InvalidOperationException("Submission interrupted. Check the workbench before resuming.");
                run.AttemptId = c.AssemblyState.AttemptId;
                run.Stage = "Waiting for processor";
            }
            if (run.Stage == "Waiting for processor")
            {
                if (c?.AssemblyState?.AttemptId == null || c.AssemblyState.AttemptId != run.AttemptId) throw new InvalidOperationException("Processor attempt changed.");
                if (c.AssemblyState.Stage == VideoCompositionAssemblyStage.Failed) throw new InvalidOperationException("Processor failed. Check attempt " + run.AttemptId);
                if (c.AssemblyState.Stage != VideoCompositionAssemblyStage.Completed) return;
            }
            if (c?.AssemblyState != null && c.AssemblyState.Stage != VideoCompositionAssemblyStage.None &&
                c.AssemblyState.Stage != VideoCompositionAssemblyStage.Completed && c.AssemblyState.Stage != VideoCompositionAssemblyStage.Failed)
            {
                run.Stage = "Waiting for processor";
                run.AttemptId = c.AssemblyState.AttemptId;
                return;
            }
            if (!cap && run.Portrait && !a.TemplatesOnly && binding != null && run.ProductionId != null &&
                c?.IsPublishedTemplateCurrent(master.Id, master.Version) != true &&
                !String.Equals(run.ProductionId, info.VideoProduction?.Id, StringComparison.OrdinalIgnoreCase))
            {
                if (info.VideoProduction == null)
                    throw new InvalidOperationException("The landscape presenter is missing.");
                binding.VideoProduction = info.VideoProduction;
                binding.VideoAvatar = info.VideoAvatar;
                var linked = await manager.PatchVideoCompositionInfoAsync(a.EntityType, a.EntityId, info, org, user, ct);
                if (!linked.Successful) throw new InvalidOperationException(linked.Errors.First().Message);
                run.ProductionId = info.VideoProduction.Id;
                run.Stage = "Reusing landscape presenter";
                await checkpoint();
            }
            var productions = Get<IVideoProductionManager>();
            var p = run.ProductionId == null ? null : await productions.GetVideoProductionAsync(run.ProductionId, org, user);
            if (run.Stage == "Submitting presenter" && (p == null || p.Status?.Value == VideoProductionStatus.Failed))
                throw new InvalidOperationException("Presenter submission interrupted. Check provider status before resuming.");
            var presenterReady = EntityVideoPlan.PresenterReady(p?.Status?.Value, p?.FinalVideoMediaResource?.Id);
            if (c?.IsPublishedTemplateCurrent(master.Id, master.Version) != true && p != null && !presenterReady && p.Status?.Value != VideoProductionStatus.Failed)
            {
                run.Stage = "Waiting for presenter";
                if (p.Status?.Value != VideoProductionStatus.ImportingProviderVideo)
                    Require(await productions.RefreshVideoProductionStatusAsync(p.Id, org, user));
                return;
            }
            if (p?.Status?.Value == VideoProductionStatus.Failed && run.Stage != "Queued")
                throw new InvalidOperationException("Presenter failed. Review the video workbench.");
            var plan = EntityVideoPlan.Evaluate(url, c, master.Id, master.Version, presenterReady,
                c?.OutputMediaResource?.Id != null && c.IsCurrent, a.TemplatesOnly);
            if (run.Stage == "Reusing landscape presenter" && presenterReady)
                plan = EntityVideoPlan.Evaluate(null, null, master.Id, master.Version, true, false, false);
            if (run.Stage == "Composition ready" && plan.Next == EntityVideoStep.ApplyTemplate)
                throw new InvalidOperationException("The applied template does not match the active master.");
            if (plan.Next == EntityVideoStep.NeedsPresenter) throw new InvalidOperationException("No reusable presenter. Use Complete Now.");
            if (plan.Next == EntityVideoStep.UpdateUrl || plan.Next == EntityVideoStep.Done)
            {
                if (plan.Next == EntityVideoStep.UpdateUrl)
                {
                    if (EntityVideoPlan.VimeoId(c.VimeoVideoUrl) == null)
                        throw new InvalidOperationException("Publication has no valid Vimeo URL.");
                    var patch = await Get<IEntityUtilsRepository>().PatchEntityFieldsAsync(a.EntityId,
                        new Dictionary<string, JToken> { [property] = new JValue(c.VimeoVideoUrl) }, user, ct);
                    if (!patch.Successful) throw new InvalidOperationException(patch.Errors.First().Message);
                }
                if (run.Portrait)
                {
                    if (!a.TemplatesOnly)
                    {
                        var saved = await manager.GetSourceAsync(a.EntityType, a.EntityId, org, user, ct);
                        var savedInfo = saved.Source.VideoCompositionInfo;
                        var landscapeId = cap ? savedInfo.Deliverables?.LastOrDefault(d => d.Id == run.LandscapeId)?.Composition?.Id
                            : savedInfo.Composition?.Id;
                        var landscape = landscapeId == null ? null : await Get<IVideoCompositionManager>().GetVideoCompositionAsync(landscapeId, org, user);
                        string ReadUrl(string field) => saved.Entity.GetType().GetProperty(field)?.GetValue(saved.Entity) as string;
                        var wide = ReadUrl("LandscapeIntroVideoUrl");
                        var tall = ReadUrl("PortraitIntroVideoUrl");
                        if (EntityVideoPlan.VimeoId(wide) == null || EntityVideoPlan.VimeoId(tall) == null ||
                            EntityVideoPlan.VimeoId(wide) == EntityVideoPlan.VimeoId(tall) ||
                            wide != landscape?.VimeoVideoUrl || tall != c?.VimeoVideoUrl)
                            throw new InvalidOperationException("Check both saved Vimeo links against their landscape and portrait publications.");
                    }
                    run.Stage = "Completed";
                    return;
                }
                run.Portrait = true;
                run.DeliverableId = run.AttemptId = run.ProductionId = run.CompositionId = null;
                run.Stage = "Queued";
                EntityVideoWake.Notify();
                return;
            }
            if (run.Stage == "Waiting for processor" && plan.Next == EntityVideoStep.Assemble)
                throw new InvalidOperationException("Assembly completed without matching template provenance.");
            if (plan.Next == EntityVideoStep.Assemble || plan.Next == EntityVideoStep.Publish)
            {
                var assemble = plan.Next == EntityVideoStep.Assemble;
                run.Stage = assemble ? "Submitting assembly" : "Submitting publication";
                run.AttemptId = c.AssemblyState?.AttemptId;
                await checkpoint();
                var processor = Get<IVideoAssemblyRequestManager>();
                var result = assemble ? await processor.PrepareAssemblyRequestAsync(c.Id, 3, org, user, ct)
                    : await processor.PrepareVimeoPublishRequestAsync(c.Id, org, user, ct);
                if (assemble && !result.Successful && result.Errors.Any(e => e.Message == EntityVideoPlan.AssemblyCapacityWaitMessage))
                {
                    run.Stage = "Waiting for assembly capacity";
                    return;
                }
                var job = Require(result);
                run.AttemptId = job.Composition.AssemblyState.AttemptId;
                run.Stage = "Waiting for processor";
                return;
            }

            var trexel = cap ? await manager.GetSourceAsync("VirtualTeamMember", a.TrexelId, org, user, ct) : source;
            if (trexel == null) throw new InvalidOperationException("Select the associated Trexel.");
            var member = JObject.FromObject(trexel.Entity, JsonSerializer.Create(new JsonSerializerSettings()));
            if (cap && member["BusinessCapabilities"]?.Any(t => (string)t["Id"] == a.EntityId) != true)
                throw new InvalidOperationException("Trexel is not associated with this capability.");
            var selection = trexel.Source.VideoCompositionInfo;
            var avatarId = (string)member["VideoAvatar"]?["Id"] ?? selection.VideoAvatar?.Id;
            var avatar = await Get<IVideoAvatarManager>().GetVideoAvatarAsync(avatarId, org, user);
            var look = EntityVideoPlan.ResolveLook(avatar, selection.VideoAvatarLookId);
            if (look == null || look.Status?.Value == VideoAvatarStatus.Failed)
                throw new InvalidOperationException("Presenter registration failed or the selected look is unavailable.");
            if (look.Status?.Value != VideoAvatarStatus.Ready || String.IsNullOrWhiteSpace(look.ProviderAvatarId))
            {
                run.Stage = "Waiting for avatar registration";
                Require(await Get<IVideoAvatarManager>().RefreshProviderAvatarStatusAsync(avatarId, org, user));
                return;
            }
            var orchestrator = Get<IEntityVideoProductionOrchestrator>();
            if (plan.Next == EntityVideoStep.PreparePresenter)
            {
                if (run.Stage == "Waiting for presenter" && p == null)
                    throw new InvalidOperationException("No presenter job was linked. Review the workbench before resuming.");
                if (cap && binding != null)
                {
                    run.DeliverableId = Guid.NewGuid().ToId().Value;
                    if (!run.Portrait) run.LandscapeId = run.DeliverableId;
                    deliverableKey = "capability-" + orientation + "-" + run.DeliverableId;
                    run.CompositionId = run.ProductionId = null;
                }
                if (!run.Portrait && a.ConfirmedLookId != look.Id)
                    throw new InvalidOperationException("Confirm the normalized presenter look before rendering.");
                var request = new PrepareEntityVideoProductionRequest {
                    EntityType = a.EntityType, EntityId = a.EntityId, VideoAvatarId = avatarId,
                    TrexelId = a.TrexelId, DeliverableKey = deliverableKey, DeliverableId = run.DeliverableId,
                    Orientation = orientation, DeliverableName = source.Entity.Name + " " + orientation,
                    Locale = binding?.Locale ?? "en-US", RunId = run.RunId, ReuseLandscapePresenter = run.Portrait,
                    ReusedPresenterDeliverableId = cap && run.Portrait ? run.LandscapeId : null
                };
                run.Stage = "Submitting presenter";
                await checkpoint();
                var workspace = Require(cap ? await manager.PrepareCapabilityProductionAsync(request, org, user, ct)
                    : await orchestrator.PrepareAsync(request, org, user, ct));
                run.ProductionId = workspace.VideoProduction?.Id;
                if (!cap && run.Portrait && (String.IsNullOrWhiteSpace(run.ProductionId) ||
                    !String.Equals(run.ProductionId, info.VideoProduction?.Id, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("Portrait must reuse the landscape presenter.");
                run.Stage = "Waiting for presenter";
            }
            else
            {
                run.Stage = "Applying template";
                await checkpoint();
                if (cap)
                {
                    var request = new CreateEntityVideoCompositionRequest {
                        EntityType = a.EntityType, EntityId = a.EntityId, VideoAvatarId = avatarId, TrexelId = a.TrexelId,
                        DeliverableId = run.DeliverableId, DeliverableKey = deliverableKey, DeliverableName = binding?.Name,
                        Locale = binding?.Locale ?? "en-US", CompositionTemplateId = master.Id, SourceEntityProperty = "VideoPresentation"
                    };
                    run.CompositionId = Require(await manager.CreateCapabilityCompositionAsync(request, org, user, ct)).Id;
                }
                else
                {
                    var request = new CreateEntityVideoCompositionFromProductionRequest {
                        EntityType = a.EntityType, EntityId = a.EntityId, VideoAvatarId = avatarId,
                        DeliverableKey = deliverableKey, RunId = run.RunId, CompositionTemplateId = master.Id
                    };
                    run.CompositionId = Require(await orchestrator.CreateCompositionAsync(request, org, user, ct)).Composition.Id;
                }
                run.Stage = "Composition ready";
            }
            EntityVideoWake.Notify();
        }
    }
}
