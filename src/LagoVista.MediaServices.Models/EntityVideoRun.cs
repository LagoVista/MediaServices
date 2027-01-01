using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Models
{
    public sealed class EntityVideoAction
    {
        public string EntityType { get; set; }
        public string EntityId { get; set; }
        public string TrexelId { get; set; }
        public string ConfirmedLookId { get; set; }
        public bool TemplatesOnly { get; set; }
        public bool PostPresenterOnly { get; set; }
        public bool PrepareMediaOnly { get; set; }
        public string Orientation { get; set; }
        public bool ConfirmTemplateReview { get; set; }
        public string ExpectedLandscapeTemplateId { get; set; }
        public int? ExpectedLandscapeTemplateVersion { get; set; }
        public string ExpectedPortraitTemplateId { get; set; }
        public int? ExpectedPortraitTemplateVersion { get; set; }
        public bool ConfirmLandscapeReview { get; set; }
        public bool ConfirmPortraitReview { get; set; }
        public string ExpectedLandscapeDeliverableId { get; set; }
        public string ExpectedPortraitDeliverableId { get; set; }
    }

    public sealed class EntityVideoRun
    {
        public EntityVideoAction Action { get; set; }
        public string RunId { get; set; }
        public string BatchId { get; set; }
        public string Stage { get; set; }
        public string Error { get; set; }
        public string AttemptId { get; set; }
        public string ProductionId { get; set; }
        public string CompositionId { get; set; }
        public string LandscapeId { get; set; }
        public string DeliverableId { get; set; }
        public bool Portrait { get; set; }
        public bool Pending => Stage != "Completed" && Stage != "Failed";
        public string FailedStage { get; set; }
        public bool RetryRequiresReview { get; set; }
        public EntityVideoOrientationResult LandscapeResult { get; set; }
        public EntityVideoOrientationResult PortraitResult { get; set; }

        public EntityVideoOrientationResult CurrentResult()
        {
            if (Portrait) return PortraitResult ??= new EntityVideoOrientationResult();
            return LandscapeResult ??= new EntityVideoOrientationResult();
        }

        public void CaptureStage()
        {
            var result = CurrentResult();
            if (Stage != "Completed" || result.Stage != "Skipped") result.Stage = Stage;
            result.Error = Error;
            result.CompositionId = CompositionId;
        }

        public void CompleteOrientation(bool updatedUrl)
        {
            var result = CurrentResult();
            result.Stage = updatedUrl || result.WorkPerformed || Stage == "Waiting for assembly" ||
                Stage == "Waiting for publication" || Stage == "Waiting for processor" ? "Completed" : "Skipped";
            result.Error = null;
            result.CompositionId = CompositionId;
        }

        // A retry is a new engineering execution, but keeps completed orientations
        // and uses the same approved template versions and post-presenter reconciliation.
        public bool CanRetry => Stage == "Failed" && !RetryRequiresReview && (Action?.PostPresenterOnly == true || Action?.PrepareMediaOnly == true) &&
            !String.IsNullOrWhiteSpace(BatchId) && Error?.StartsWith("Submission interrupted", StringComparison.Ordinal) != true;

        public EntityVideoRun CreateRetry(string runId)
        {
            if (!CanRetry) return null;
            var previous = Portrait ? PortraitResult : LandscapeResult;
            var retry = new EntityVideoRun
            {
                Action = Action, BatchId = BatchId, RunId = runId, Stage = "Queued", Portrait = Portrait,
                LandscapeResult = Portrait && Action.Orientation == "both" ?
                    LandscapeResult ?? new EntityVideoOrientationResult { Stage = "Completed" } : null
            };
            var result = retry.CurrentResult();
            result.Stage = "Queued";
            result.AssemblyOperationId = previous?.AssemblyOperationId;
            result.PublicationOperationId = previous?.PublicationOperationId;
            return retry;
        }
    }

    public sealed class EntityVideoOrientationResult
    {
        public string Stage { get; set; }
        public string Error { get; set; }
        public string CompositionId { get; set; }
        public string AssemblyOperationId { get; set; }
        public string PublicationOperationId { get; set; }
        public bool WorkPerformed { get; set; }
    }

    public sealed class EntityVideoBatchRequest
    {
        public string BatchId { get; set; }
        public List<EntityVideoAction> Actions { get; set; } = new List<EntityVideoAction>();
    }

    public sealed class EntityVideoBatch
    {
        // Existing manifests without this field are Trexel batches.
        public string EntityType { get; set; } = "VirtualTeamMember";
        public bool PrepareMediaOnly { get; set; }
        public string BatchId { get; set; }
        public DateTimeOffset CreatedUtc { get; set; }
        public List<EntityVideoBatchItem> Items { get; set; } = new List<EntityVideoBatchItem>();
    }

    public sealed class EntityVideoBatchItem
    {
        public string EntityId { get; set; }
        public string RunId { get; set; }
        public string Orientation { get; set; }
        public string Name { get; set; }
        public List<string> PreviousRunIds { get; set; } = new List<string>();
        public EntityVideoRun Run { get; set; }
        public bool CanRetry { get; set; }
    }

    public interface IEntityVideoRuns
    {
        Task<InvokeResult<EntityVideoRun>> StartAsync(EntityVideoAction action, EntityHeader org, EntityHeader user, CancellationToken ct);
        Task<List<EntityVideoRun>> ListAsync(EntityHeader org, CancellationToken ct);
        Task<InvokeResult<EntityVideoBatch>> StartBatchAsync(EntityVideoBatchRequest request, EntityHeader org, EntityHeader user, CancellationToken ct);
        Task<List<EntityVideoBatch>> ListBatchesAsync(EntityHeader org, CancellationToken ct);
        Task<InvokeResult<EntityVideoBatch>> GetBatchAsync(string batchId, EntityHeader org, CancellationToken ct);
        Task<InvokeResult<EntityVideoRun>> RetryBatchItemAsync(string batchId, string runId, EntityHeader org, EntityHeader user, CancellationToken ct);
    }

    public static class EntityVideoWake
    {
        public static readonly SemaphoreSlim Signal = new SemaphoreSlim(0, 1);
        public static void Notify()
        {
            try { Signal.Release(); } catch (SemaphoreFullException) { }
        }
    }
}
