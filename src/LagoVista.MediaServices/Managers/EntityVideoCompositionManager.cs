using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.PlatformSupport;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;
using LagoVista.Core.Managers;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Managers
{
    public class EntityVideoCompositionManager : ManagerBase, IEntityVideoCompositionManager
    {
        private readonly IEntityVideoCompositionRepo _repo;
        private readonly IEntityTypeResolver _entityTypeResolver;
        private readonly IVideoCompositionTemplateManager _templateManager;
        private readonly IVideoCompositionManager _compositionManager;
        private readonly IVideoAvatarManager _videoAvatarManager;
        private readonly IVideoProductionManager _videoProductionManager;
        private readonly IVideoCompositionBlockTemplateManager _blockTemplateManager;
        private readonly IMediaServicesManager _mediaServicesManager;

        public EntityVideoCompositionManager(IEntityVideoCompositionRepo repo, IEntityTypeResolver entityTypeResolver, IVideoCompositionTemplateManager templateManager, IVideoCompositionManager compositionManager, IVideoAvatarManager videoAvatarManager, IVideoProductionManager videoProductionManager, IVideoCompositionBlockTemplateManager blockTemplateManager, IMediaServicesManager mediaServicesManager, ICoreAppServices coreAppServices, IServiceScopeFactory scopes = null, IVideoProductionRepo productions = null) : base(coreAppServices)
        {
            _scopes = scopes;
            _productions = productions;
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _entityTypeResolver = entityTypeResolver ?? throw new ArgumentNullException(nameof(entityTypeResolver));
            _templateManager = templateManager ?? throw new ArgumentNullException(nameof(templateManager));
            _compositionManager = compositionManager ?? throw new ArgumentNullException(nameof(compositionManager));
            _videoAvatarManager = videoAvatarManager ?? throw new ArgumentNullException(nameof(videoAvatarManager));
            _videoProductionManager = videoProductionManager ?? throw new ArgumentNullException(nameof(videoProductionManager));
            _blockTemplateManager = blockTemplateManager ?? throw new ArgumentNullException(nameof(blockTemplateManager));
            _mediaServicesManager = mediaServicesManager ?? throw new ArgumentNullException(nameof(mediaServicesManager));
        }

        public async Task AuthorizeProductionAsync(EntityVideoCompositionSource source, EntityHeader org, EntityHeader user)
        {
            await AuthorizeAsync(source.Entity, AuthorizeResult.AuthorizeActions.Update, user, org);
        }

        public async Task<ListResponse<EntityVideoCompositionSummary>> GetSourcesAsync(string entityType, EntityHeader org, EntityHeader user, ListRequest listRequest, CancellationToken cancellationToken = default)
        {
            var modelType = ResolveSourceType(entityType);
            await AuthorizeOrgAccessAsync(user, org.Id, modelType);

            return await _repo.GetSourcesAsync(entityType.Trim(), org.Id, listRequest, cancellationToken).ConfigureAwait(false);
        }

        public async Task<EntityVideoCompositionSource> GetSourceAsync(string entityType, string entityId, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default)
        {
            ResolveSourceType(entityType);

            var source = await _repo.GetSourceAsync(entityType.Trim(), entityId, org.Id, cancellationToken).ConfigureAwait(false);
            if (source == null)
            {
                return null;
            }

            await AuthorizeAsync(source.Entity, AuthorizeResult.AuthorizeActions.Read, user, org);
            return source;
        }

        public Task<InvokeResult<VideoComposition>> CreateCompositionAsync(CreateEntityVideoCompositionRequest request, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default)
            => CreateCompositionCoreAsync(request, org, user, cancellationToken);

        private async Task<InvokeResult<VideoComposition>> CreateCompositionCoreAsync(CreateEntityVideoCompositionRequest request, EntityHeader org, EntityHeader user, CancellationToken cancellationToken, List<VideoCompositionBlock> capabilityBlocks = null, VideoCompositionContent capabilityPresenter = null)
        {
            if (request == null)
            {
                return InvokeResult<VideoComposition>.FromError("Create entity video composition request is required.");
            }

            if (String.IsNullOrWhiteSpace(request.EntityType))
            {
                return InvokeResult<VideoComposition>.FromError("Entity type is required.");
            }

            if (String.IsNullOrWhiteSpace(request.EntityId))
            {
                return InvokeResult<VideoComposition>.FromError("Entity id is required.");
            }

            if (String.IsNullOrWhiteSpace(request.CompositionTemplateId))
            {
                return InvokeResult<VideoComposition>.FromError("Composition template id is required.");
            }

            var source = await GetSourceAsync(request.EntityType, request.EntityId, org, user, cancellationToken).ConfigureAwait(false);
            if (source == null)
            {
                return InvokeResult<VideoComposition>.FromError($"Could not find entity '{request.EntityId}'.");
            }

            var existingInfo = source.Source.VideoCompositionInfo;
            if (String.IsNullOrWhiteSpace(request.DeliverableId) &&
                existingInfo?.Composition != null && !String.IsNullOrWhiteSpace(existingInfo.Composition.Id))
            {
                return InvokeResult<VideoComposition>.FromError($"Entity '{source.Entity.Name}' already has a default video composition. Supply a deliverable ID to create an additional independent video.");
            }

            if (!String.IsNullOrWhiteSpace(request.DeliverableId) &&
                existingInfo?.Deliverables?.Any(item => String.Equals(item.Id, request.DeliverableId, StringComparison.OrdinalIgnoreCase) && !String.IsNullOrWhiteSpace(item.Composition?.Id)) == true)
            {
                return InvokeResult<VideoComposition>.FromError($"Video deliverable '{request.DeliverableId}' already exists for entity '{source.Entity.Name}'.");
            }

            var template = await _templateManager.GetVideoCompositionTemplateAsync(request.CompositionTemplateId, org, user).ConfigureAwait(false);
            if (template == null)
            {
                return InvokeResult<VideoComposition>.FromError($"Could not find video composition template '{request.CompositionTemplateId}'.");
            }

            EntityHeader videoAvatar = source.Source.VideoCompositionInfo?.VideoAvatar;
            if (!String.IsNullOrWhiteSpace(request.VideoAvatarId))
            {
                var avatar = await _videoAvatarManager.GetVideoAvatarAsync(request.VideoAvatarId, org, user).ConfigureAwait(false);
                if (avatar == null)
                {
                    return InvokeResult<VideoComposition>.FromError($"Could not find video avatar '{request.VideoAvatarId}'.");
                }

                videoAvatar = avatar.ToEntityHeader();
            }

            var content = source.GetContent() ?? new VideoCompositionContent();
            var sourceContentSha256 = CalculateSourceContentSha256(content, template, videoAvatar);
            var blocks = capabilityBlocks ?? CloneBlocks(template.Blocks);
            if (capabilityBlocks == null)
            {
                if (content.Slides?.Count > 0)
                    return InvokeResult<VideoComposition>.FromError("Prepare the capability presenter and narration before creating its composition.");

                var contentBlock = blocks.FirstOrDefault(block => block.Role == VideoCompositionBlockRole.Content)
                    ?? blocks.OrderBy(block => block.SortOrder).FirstOrDefault(block => block.Type == VideoCompositionBlockType.Video || block.Type == VideoCompositionBlockType.ImageAudio);
                if (contentBlock == null)
                    return InvokeResult<VideoComposition>.FromError($"Video composition template '{template.Name}' does not contain a content block.");
                contentBlock.Role = VideoCompositionBlockRole.Content;
                if (request.ContentBackgroundMediaResource != null && !String.IsNullOrWhiteSpace(request.ContentBackgroundMediaResource.Id))
                    contentBlock.BackgroundMediaResource = request.ContentBackgroundMediaResource;
            }

            var composition = new VideoComposition
            {
                Name = $"{source.Entity.Name} Video",
                Key = "vc" + Guid.NewGuid().ToId().Value.ToLowerInvariant(),
                Description = $"Video composition created for {source.Entity.Name}.",
                OwnerOrganization = org,
                CreatedBy = user,
                CreationDate = UtcTimestamp.Now,
                LastUpdatedBy = user,
                LastUpdatedDate = UtcTimestamp.Now,
                DefaultLocale = !String.IsNullOrWhiteSpace(request.Locale)
                    ? request.Locale.Trim()
                    : (String.IsNullOrWhiteSpace(template.DefaultLocale) ? VideoComposition.DefaultLocaleCode : template.DefaultLocale),
                AspectRatio = template.AspectRatio,
                Title = content.Title,
                Subtitle = content.Subtitle,
                CallToAction = content.CallToAction,
                SourceScript = content.Script,
                BackgroundMediaResource = template.BackgroundMediaResource,
                BackgroundAudioMediaResource = request.BackgroundAudioMediaResource != null && !String.IsNullOrWhiteSpace(request.BackgroundAudioMediaResource.Id)
                    ? request.BackgroundAudioMediaResource
                    : template.BackgroundAudioMediaResource,
                BackgroundAudioVolume = template.BackgroundAudioVolume,
                BackgroundAudioFadeInSeconds = template.BackgroundAudioFadeInSeconds,
                BackgroundAudioFadeOutSeconds = template.BackgroundAudioFadeOutSeconds,
                LoopBackgroundAudio = template.LoopBackgroundAudio,
                OutputMediaLibrary = template.OutputMediaLibrary,
                Blocks = blocks,
                SourceEntity = source.Entity.ToEntityHeader(),
                SourceEntityType = request.EntityType.Trim(),
                SourceEntityProperty = request.SourceEntityProperty,
                SourceDeliverableId = request.DeliverableId,
                SourceCompositionTemplate = template.ToEntityHeader(),
                SourceCompositionTemplateVersion = template.Version,
                SourceVideoAvatar = videoAvatar,
                SourcePresenterTitle = capabilityPresenter?.Title,
                SourcePresenterSubtitle = capabilityPresenter?.Subtitle,
                SourceContentSha256 = sourceContentSha256
            };


            var addResult = await _compositionManager.AddVideoCompositionAsync(composition, org, user).ConfigureAwait(false);
            if (!addResult.Successful)
            {
                return addResult.ToInvokeResult<VideoComposition>();
            }

            var info = source.Source.VideoCompositionInfo ?? new EntityVideoCompositionInfo();
            if (!String.IsNullOrWhiteSpace(request.DeliverableId))
            {
                info.Deliverables = info.Deliverables ?? new List<EntityVideoCompositionDeliverable>();
                var deliverable = info.Deliverables.FirstOrDefault(item => String.Equals(item.Id, request.DeliverableId, StringComparison.OrdinalIgnoreCase));
                if (deliverable == null)
                {
                    deliverable = new EntityVideoCompositionDeliverable
                    {
                        Id = request.DeliverableId.Trim(),
                        Key = String.IsNullOrWhiteSpace(request.DeliverableKey) ? request.DeliverableId.Trim() : request.DeliverableKey.Trim(),
                        Name = String.IsNullOrWhiteSpace(request.DeliverableName) ? composition.Name : request.DeliverableName.Trim()
                    };
                    info.Deliverables.Add(deliverable);
                }
                deliverable.Locale = composition.DefaultLocale;
                deliverable.SourceEntityProperty = request.SourceEntityProperty;
                deliverable.Composition = composition.ToEntityHeader();
                if (capabilityBlocks != null) deliverable.NarrationState = "Completed";
                deliverable.CompositionTemplate = template.ToEntityHeader();
                deliverable.VideoAvatar = videoAvatar;
                deliverable.TemplateVersion = template.Version;
                deliverable.SourceContentSha256 = sourceContentSha256;
            }
            else
            {
                info.Composition = composition.ToEntityHeader();
                info.CompositionTemplate = template.ToEntityHeader();
                info.VideoAvatar = videoAvatar;
                info.TemplateVersion = template.Version;
                info.SourceContentSha256 = sourceContentSha256;
                info.Locale = composition.DefaultLocale;
                info.SourceEntityProperty = request.SourceEntityProperty;
            }

            var patchResult = await PatchVideoCompositionInfoInternalAsync(request.EntityType, source.Entity, info, org, user, cancellationToken).ConfigureAwait(false);
            if (!patchResult.Successful)
            {
                return patchResult.ToInvokeResult<VideoComposition>();
            }

            return InvokeResult<VideoComposition>.Create(composition);
        }

        public async Task<InvokeResult<EntityVideoProductionWorkspace>> PrepareCapabilityProductionAsync(PrepareEntityVideoProductionRequest request, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default)
        {
            if (request == null || String.IsNullOrWhiteSpace(request.EntityId) || String.IsNullOrWhiteSpace(request.DeliverableId) ||
                String.IsNullOrWhiteSpace(request.TrexelId))
                return InvokeResult<EntityVideoProductionWorkspace>.FromError("Select a Trexel, capability and independent deliverable.");

            var source = await GetSourceAsync(request.EntityType, request.EntityId, org, user, cancellationToken);
            if (source == null)
                return InvokeResult<EntityVideoProductionWorkspace>.FromError("The selected capability was not found.");
            var content = source.GetContent();
            var contentError = ValidateCapabilityContent(content);
            if (contentError != null)
                return InvokeResult<EntityVideoProductionWorkspace>.FromError(contentError);

            await AuthorizeAsync(source.Entity, AuthorizeResult.AuthorizeActions.Update, user, org);
            VideoCompositionTemplate template = null;
            if (!String.IsNullOrWhiteSpace(request.CompositionTemplateId))
            {
                template = await _templateManager.GetVideoCompositionTemplateAsync(request.CompositionTemplateId, org, user);
                var scenes = await ResolveCapabilityScenesAsync(template, org, user);
                if (!scenes.Successful)
                    return scenes.ToInvokeResult<EntityVideoProductionWorkspace>();
            }
            var orientation = request.Orientation?.Trim().ToLowerInvariant();
            if (orientation != null && orientation != "landscape" && orientation != "portrait")
                return InvokeResult<EntityVideoProductionWorkspace>.FromError("Select landscape or portrait orientation.");
            var ratio = orientation == null ? template?.AspectRatio?.Value :
                orientation == "portrait" ? VideoProductionAspectRatio.Portrait9x16 : VideoProductionAspectRatio.Landscape16x9;
            if (!ratio.HasValue || (template != null && template.AspectRatio?.Value != ratio))
                return InvokeResult<EntityVideoProductionWorkspace>.FromError("Select an orientation matching the optional template.");

            var trexel = await GetSourceAsync("VirtualTeamMember", request.TrexelId, org, user, cancellationToken);
            var avatar = await _videoAvatarManager.GetVideoAvatarAsync(request.VideoAvatarId, org, user);
            if (trexel == null || avatar?.Status?.Value != VideoAvatarStatus.Ready)
                return InvokeResult<EntityVideoProductionWorkspace>.FromError("Select a Trexel with a ready presenter avatar.");
            var voice = avatar.GetDefaultVoice();
            var look = VideoAvatarLookSelection.Resolve(avatar, trexel.Source.VideoCompositionInfo?.VideoAvatarLookId);
            if (voice == null || String.IsNullOrWhiteSpace(voice.VoiceId) || look?.Status?.Value != VideoAvatarStatus.Ready ||
                String.IsNullOrWhiteSpace(look.ProviderAvatarId))
                return InvokeResult<EntityVideoProductionWorkspace>.FromError("The selected Trexel must have a ready active Look and default voice.");

            var locale = String.IsNullOrWhiteSpace(request.Locale) ? (voice.Locale ?? template?.DefaultLocale ?? VideoComposition.DefaultLocaleCode) : request.Locale.Trim();
            var info = source.Source.VideoCompositionInfo ?? new EntityVideoCompositionInfo();
            info.Deliverables ??= new List<EntityVideoCompositionDeliverable>();
            var existing = info.Deliverables.FirstOrDefault(item => item.Id == request.DeliverableId);
            if (existing != null)
                return InvokeResult<EntityVideoProductionWorkspace>.FromError("This deliverable already has a presenter. Select it to refresh its status or create a new independent deliverable.");

            var production = new VideoProduction
            {
                Id = Guid.NewGuid().ToId(),
                Key = "vp" + Guid.NewGuid().ToId().Value.ToLowerInvariant(),
                Name = $"{source.Entity.Name} Presenter Video",
                VideoName = $"{source.Entity.Name} Presenter Video",
                Description = $"Capability introduction for {source.Entity.Name}.",
                OwnerOrganization = org,
                CreatedBy = user,
                CreationDate = UtcTimestamp.Now,
                LastUpdatedBy = user,
                LastUpdatedDate = UtcTimestamp.Now,
                VideoAvatar = avatar.ToEntityHeader(),
                VideoAvatarLookId = look.Id,
                Script = content.Script,
                VoiceBindingId = voice.Id,
                VoiceId = voice.VoiceId,
                VoiceName = String.IsNullOrWhiteSpace(voice.VoiceName) ? voice.Label : voice.VoiceName,
                LanguageCode = voice.LanguageCode,
                Locale = locale,
                DefaultLocale = locale,
                TargetEntityType = request.EntityType.Trim(),
                TargetEntityId = request.EntityId,
                TargetEntityName = source.Entity.Name,
                TargetEntityProperty = nameof(EntityVideoCompositionInfo.VideoProduction),
                SourceEntityProperty = "VideoIntroScript",
                SourceDeliverableId = request.DeliverableId,
                NotificationRunId = request.RunId
            };
            production.Settings.AspectRatio = EntityHeader<VideoProductionAspectRatio>.Create(ratio.Value);
            var reuse = request.ReuseLandscapePresenter || !String.IsNullOrWhiteSpace(request.ReusedPresenterDeliverableId);
            if (reuse)
            {
                var original = info.Deliverables.FirstOrDefault(d => d.Id == request.ReusedPresenterDeliverableId);
                if (ratio.Value != VideoProductionAspectRatio.Portrait9x16 || String.IsNullOrWhiteSpace(original?.VideoProduction?.Id) ||
                    original.VideoAvatar?.Id != request.VideoAvatarId || !String.IsNullOrEmpty(original.ReusedPresenterDeliverableId))
                    return InvokeResult<EntityVideoProductionWorkspace>.FromError("Select a landscape presenter from this capability for a new portrait video.");

                production = await _videoProductionManager.GetVideoProductionAsync(original.VideoProduction.Id, org, user);
                if (production == null || production.OwnerOrganization?.Id != org.Id || production.TargetEntityId != request.EntityId ||
                    production.SourceDeliverableId != original.Id || production.Settings?.AspectRatio?.Value != VideoProductionAspectRatio.Landscape16x9 ||
                    production.VideoAvatar?.Id != request.VideoAvatarId || production.VideoAvatarLookId != look.Id ||
                    production.VoiceId != voice.VoiceId || production.Script != content.Script ||
                    !String.Equals(production.Locale, locale, StringComparison.OrdinalIgnoreCase))
                    return InvokeResult<EntityVideoProductionWorkspace>.FromError("The landscape presenter must match the saved introduction, avatar, look, voice and locale.");
                if ((production.Status?.Value != VideoProductionStatus.ProviderVideoReady && production.Status?.Value != VideoProductionStatus.Completed) ||
                    String.IsNullOrWhiteSpace(production.FinalVideoMediaResource?.Id))
                    return InvokeResult<EntityVideoProductionWorkspace>.FromError("Wait for the landscape presenter to finish importing.");
            }
            else
            {
                var addResult = await _videoProductionManager.AddVideoProductionAsync(production, org, user);
                if (!addResult.Successful)
                    return addResult.ToInvokeResult<EntityVideoProductionWorkspace>();
            }

            info.Deliverables.Add(new EntityVideoCompositionDeliverable
            {
                Id = request.DeliverableId,
                Key = request.DeliverableKey,
                Name = String.IsNullOrWhiteSpace(request.DeliverableName) ? production.Name : request.DeliverableName,
                Locale = locale,
                CompositionTemplate = template?.ToEntityHeader(),
                TemplateVersion = template?.Version ?? 0,
                VideoAvatar = avatar.ToEntityHeader(),
                VideoAvatarLookId = look.Id,
                ReusedPresenterDeliverableId = reuse ? request.ReusedPresenterDeliverableId : null,
                PresenterLinkedUtc = UtcTimestamp.Now,
                VideoProduction = production.ToEntityHeader(),
                ActiveRunId = request.RunId,
                SourceEntityProperty = "VideoPresentation",
                SourceContentSha256 = CalculateSourceContentSha256(content, template, avatar.ToEntityHeader())
            });
            var patch = await PatchVideoCompositionInfoInternalAsync(request.EntityType, source.Entity, info, org, user, cancellationToken);
            if (!patch.Successful)
                return patch.ToInvokeResult<EntityVideoProductionWorkspace>();

            if (!reuse)
            {
                var submitted = await _videoProductionManager.SubmitVideoProductionAsync(production.Id, org, user, generateAudioIfNeeded: true);
                if (!submitted.Successful)
                    return submitted.ToInvokeResult<EntityVideoProductionWorkspace>();
            }

            return InvokeResult<EntityVideoProductionWorkspace>.Create(new EntityVideoProductionWorkspace
            {
                EntityType = request.EntityType, EntityId = request.EntityId, RunId = request.RunId,
                DeliverableKey = request.DeliverableKey, Stage = reuse ? EntityVideoProductionStage.ProductionReady : EntityVideoProductionStage.Submitted,
                Message = reuse ? "Landscape presenter linked to portrait video." : "Capability presenter submitted. Refresh status before creating the composition.",
                VideoProduction = production.ToEntityHeader()
            });
        }

        private readonly IServiceScopeFactory _scopes;
        private readonly IVideoProductionRepo _productions;
        private static readonly ConcurrentDictionary<string, string> ActiveNarrations = new ConcurrentDictionary<string, string>();

        public async Task<InvokeResult<VideoComposition>> CreateCapabilityCompositionAsync(CreateEntityVideoCompositionRequest request, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default)
        {
            if (request == null || !request.RunInBackground)
                return await GenerateCapabilityAsync(request, org, user, cancellationToken, null);

            var key = $"{org.Id}/{request.EntityId}/{request.DeliverableId}";
            var run = Guid.NewGuid().ToString("N");
            var queue = BackgroundServiceTaskQueueProvider.Instance;
            var scopes = _scopes;
            if (queue == null || scopes == null)
                return InvokeResult<VideoComposition>.FromError("Narration queue unavailable. Refresh and resume.");
            if (!ActiveNarrations.TryAdd(key, run))
                return InvokeResult<VideoComposition>.FromError("Narration already running. Refresh status.");
            var accepted = false;
            try
            {
                var source = await GetSourceAsync(request.EntityType, request.EntityId, org, user, cancellationToken);
                var item = source?.Source.VideoCompositionInfo?.Deliverables?.FirstOrDefault(x => x.Id == request.DeliverableId);
                if (item?.VideoProduction == null || item.Composition != null)
                    return InvokeResult<VideoComposition>.FromError("Refresh and select a prepared presenter.");
                await AuthorizeAsync(source.Entity, AuthorizeResult.AuthorizeActions.Update, user, org);
                if (item.NarrationState == "Running" && DateTimeOffset.TryParse(item.NarrationUpdatedUtc, out var updated) && updated > DateTimeOffset.UtcNow.AddMinutes(-10))
                    return InvokeResult<VideoComposition>.FromError("Narration already running. Refresh status.");
                item.NarrationRunId = run;
                item.NarrationState = "Running";
                item.NarrationUpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
                item.NarrationError = null;
                var patch = await PatchVideoCompositionInfoInternalAsync(request.EntityType, source.Entity, source.Source.VideoCompositionInfo, org, user, cancellationToken);
                if (!patch.Successful) return patch.ToInvokeResult<VideoComposition>();
                accepted = queue.TryQueueBackgroundWorkItem(async token =>
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        var manager = (EntityVideoCompositionManager)scope.ServiceProvider.GetRequiredService<IEntityVideoCompositionManager>();
                        try
                        {
                            var result = await manager.GenerateCapabilityAsync(request, org, user, token, run);
                            if (!result.Successful)
                                await manager.RecordNarrationAsync(request, org, user, run, null, result.Errors.FirstOrDefault()?.Message ?? "Narration failed.");
                        }
                        catch (Exception)
                        {
                            await manager.RecordNarrationAsync(request, org, user, run, null, "Narration interrupted. Resume to reuse completed slides.");
                            throw;
                        }
                    }
                    finally { ActiveNarrations.TryRemove(key, out _); }
                });
                if (!accepted)
                {
                    await RecordNarrationAsync(request, org, user, run, null, "Queue unavailable. Resume when the host is ready.");
                    return InvokeResult<VideoComposition>.FromError("Queue unavailable. Refresh and resume.");
                }
                return InvokeResult<VideoComposition>.Create(null);
            }
            finally { if (!accepted) ActiveNarrations.TryRemove(key, out _); }
        }

        private async Task RecordNarrationAsync(CreateEntityVideoCompositionRequest request, EntityHeader org, EntityHeader user, string run, int? completed, string error)
        {
            var source = await GetSourceAsync(request.EntityType, request.EntityId, org, user);
            var item = source?.Source.VideoCompositionInfo?.Deliverables?.FirstOrDefault(x => x.Id == request.DeliverableId);
            if (item == null || item.NarrationRunId != run || item.Composition != null)
                throw new InvalidOperationException("Narration run superseded.");
            if (completed.HasValue) item.NarratedSlides = completed.Value;
            item.NarrationUpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
            item.NarrationState = error == null ? "Running" : "Interrupted";
            item.NarrationError = error;
            var saved = await PatchVideoCompositionInfoInternalAsync(request.EntityType, source.Entity, source.Source.VideoCompositionInfo, org, user, CancellationToken.None);
            if (!saved.Successful) throw new InvalidOperationException("Could not save narration progress.");
        }

        // Media-only and composition-only paths share the same source and narration matching rules.
        public async Task<InvokeResult<VideoComposition>> PrepareCapabilityMediaAsync(CreateEntityVideoCompositionRequest request, string run,
            EntityHeader org, EntityHeader user, Func<Task> checkpoint, CancellationToken ct)
        {
            var key = $"{org.Id}/{request.EntityId}/{request.DeliverableId}";
            if (!ActiveNarrations.TryAdd(key, run))
                return InvokeResult<VideoComposition>.FromError("Narration already running. Refresh status.");
            try
            {
                var source = await GetSourceAsync(request.EntityType, request.EntityId, org, user, ct);
                var item = source?.Source.VideoCompositionInfo?.Deliverables?.FirstOrDefault(d => d.Id == request.DeliverableId);
                if (item?.VideoProduction == null || item.Composition != null)
                    return InvokeResult<VideoComposition>.FromError("Select a prepared presenter without a composition.");
                await AuthorizeProductionAsync(source, org, user);
                if (item.NarrationRunId != run && item.NarrationState == "Running" &&
                    DateTimeOffset.TryParse(item.NarrationUpdatedUtc, out var updated) && updated > DateTimeOffset.UtcNow.AddMinutes(-10))
                    return InvokeResult<VideoComposition>.FromError("Narration already running. Refresh status.");
                item.NarrationRunId = run;
                item.NarrationState = "Running";
                item.NarrationUpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
                item.NarrationError = null;
                var patch = await PatchVideoCompositionInfoInternalAsync(request.EntityType, source.Entity, source.Source.VideoCompositionInfo, org, user, ct);
                if (!patch.Successful) return patch.ToInvokeResult<VideoComposition>();
                try
                {
                    var result = await GenerateCapabilityAsync(request, org, user, ct, run, prepareOnly: true, checkpoint: checkpoint);
                    if (!result.Successful)
                        await RecordNarrationAsync(request, org, user, run, null, result.Errors.FirstOrDefault()?.Message ?? "Narration failed.");
                    return result;
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    await RecordNarrationAsync(request, org, user, run, null, "Narration interrupted. Review the saved production records.");
                    throw;
                }
            }
            finally { ActiveNarrations.TryRemove(key, out _); }
        }

        public Task<InvokeResult<VideoComposition>> CreateCapabilityFromPreparedMediaAsync(CreateEntityVideoCompositionRequest request,
            EntityHeader org, EntityHeader user, CancellationToken ct) =>
            GenerateCapabilityAsync(request, org, user, ct, null, reuseOnly: true);

        private async Task<InvokeResult<VideoComposition>> GenerateCapabilityAsync(CreateEntityVideoCompositionRequest request, EntityHeader org, EntityHeader user, CancellationToken cancellationToken, string run,
            bool prepareOnly = false, bool reuseOnly = false, Func<Task> checkpoint = null)
        {
            if (request == null || String.IsNullOrWhiteSpace(request.DeliverableId) || String.IsNullOrWhiteSpace(request.TrexelId))
                return InvokeResult<VideoComposition>.FromError("Select a prepared capability presenter deliverable.");

            var source = await GetSourceAsync(request.EntityType, request.EntityId, org, user, cancellationToken);
            if (source == null)
                return InvokeResult<VideoComposition>.FromError("The selected capability was not found.");
            var content = source.GetContent();
            var error = ValidateCapabilityContent(content);
            if (error != null)
                return InvokeResult<VideoComposition>.FromError(error);

            var deliverable = source.Source.VideoCompositionInfo?.Deliverables?.FirstOrDefault(item => item.Id == request.DeliverableId);
            if (deliverable == null || String.IsNullOrWhiteSpace(deliverable.VideoProduction?.Id))
                return InvokeResult<VideoComposition>.FromError("Select a prepared presenter deliverable.");
            await AuthorizeAsync(source.Entity, AuthorizeResult.AuthorizeActions.Update, user, org);
            if (deliverable.VideoAvatar?.Id != request.VideoAvatarId ||
                !String.Equals(deliverable.Locale, request.Locale, StringComparison.OrdinalIgnoreCase))
                return InvokeResult<VideoComposition>.FromError("The selected avatar or locale changed. Prepare a new independent presenter deliverable.");
            if (!prepareOnly && String.IsNullOrWhiteSpace(request.CompositionTemplateId))
                return InvokeResult<VideoComposition>.FromError("Explicitly select a composition template.");
            if (reuseOnly && deliverable.Composition == null && deliverable.NarrationState != "Completed")
                return InvokeResult<VideoComposition>.FromError("Create videos and audio before completing the composition.");
            var priorHash = CalculatePreparedContentHash(content, deliverable);
            if (deliverable.Composition == null && !String.Equals(priorHash, deliverable.SourceContentSha256, StringComparison.OrdinalIgnoreCase))
                return InvokeResult<VideoComposition>.FromError("Saved capability content changed. Prepare a new independent presenter deliverable.");

            var presenter = await _videoProductionManager.GetVideoProductionAsync(deliverable.VideoProduction.Id, org, user);
            if (presenter == null || (presenter.Status?.Value != VideoProductionStatus.ProviderVideoReady && presenter.Status?.Value != VideoProductionStatus.Completed) ||
                String.IsNullOrWhiteSpace(presenter.FinalVideoMediaResource?.Id))
                return InvokeResult<VideoComposition>.FromError("Refresh status and wait for the capability presenter video to finish importing.");
            if (!String.Equals(presenter.Script, content.Script, StringComparison.Ordinal) ||
                presenter.TargetEntityId != request.EntityId || presenter.SourceDeliverableId != (deliverable.ReusedPresenterDeliverableId ?? deliverable.Id))
                return InvokeResult<VideoComposition>.FromError("The saved capability introduction changed. Prepare a new presenter deliverable.");

            var trexel = await GetSourceAsync("VirtualTeamMember", request.TrexelId, org, user, cancellationToken);
            var avatar = await _videoAvatarManager.GetVideoAvatarAsync(request.VideoAvatarId, org, user);
            var voice = avatar?.GetDefaultVoice();
            var look = avatar == null ? null : VideoAvatarLookSelection.Resolve(avatar, trexel?.Source.VideoCompositionInfo?.VideoAvatarLookId);
            if (trexel == null || avatar?.Status?.Value != VideoAvatarStatus.Ready || voice == null || String.IsNullOrWhiteSpace(voice.VoiceId) ||
                look?.Status?.Value != VideoAvatarStatus.Ready || String.IsNullOrWhiteSpace(look.ProviderAvatarId) ||
                presenter.VideoAvatarLookId != look.Id || presenter.VoiceId != voice.VoiceId)
                return InvokeResult<VideoComposition>.FromError("The selected presenter Look or voice changed. Prepare a new presenter deliverable.");

            var template = prepareOnly ? null : await _templateManager.GetVideoCompositionTemplateAsync(request.CompositionTemplateId, org, user);
            var scenes = prepareOnly ? null : await ResolveCapabilityScenesAsync(template, org, user);
            if (!prepareOnly && !scenes.Successful)
                return scenes.ToInvokeResult<VideoComposition>();
            var portrait = prepareOnly ? deliverable.Key?.StartsWith("capability-portrait-", StringComparison.OrdinalIgnoreCase) == true :
                template.AspectRatio?.Value == VideoProductionAspectRatio.Portrait9x16;
            var ratio = portrait ? VideoProductionAspectRatio.Portrait9x16 : VideoProductionAspectRatio.Landscape16x9;
            var reused = deliverable.ReusedPresenterDeliverableId != null;
            if (reused && !source.Source.VideoCompositionInfo.Deliverables.Any(d => d.Id == presenter.SourceDeliverableId &&
                d.VideoProduction?.Id == deliverable.VideoProduction.Id && d.VideoAvatar?.Id == request.VideoAvatarId))
                return InvokeResult<VideoComposition>.FromError("The linked landscape presenter is no longer available.");
            if (reused ? (presenter.Settings?.AspectRatio?.Value != VideoProductionAspectRatio.Landscape16x9 ||
                          !portrait)
                       : presenter.Settings?.AspectRatio?.Value != ratio)
                return InvokeResult<VideoComposition>.FromError("The selected template has a different orientation. Prepare a matching presenter deliverable.");

            if (deliverable.Composition != null)
            {
                var composition = await _compositionManager.GetVideoCompositionAsync(deliverable.Composition.Id, org, user);
                if (composition == null || composition.SourceEntity?.Id != request.EntityId ||
                    composition.SourceDeliverableId != deliverable.Id || composition.SourceVideoAvatar?.Id != request.VideoAvatarId)
                    return InvokeResult<VideoComposition>.FromError("The saved composition does not match this deliverable.");
                var status = composition.Status?.Value;
                if (status == VideoCompositionStatus.Preparing || status == VideoCompositionStatus.Queued ||
                    status == VideoCompositionStatus.Assembling || status == VideoCompositionStatus.Uploading ||
                    status == VideoCompositionStatus.ProcessingAtVimeo)
                    return InvokeResult<VideoComposition>.FromError("Wait for the current assembly or publication to finish.");
                var applyError = ApplyCapabilityTemplate(composition, template, scenes.Result, content);
                if (applyError != null)
                    return InvokeResult<VideoComposition>.FromError(applyError);
                var saved = await _compositionManager.UpdateVideoCompositionAsync(composition, org, user);
                if (!saved.Successful) return saved.ToInvokeResult<VideoComposition>();
                deliverable.CompositionTemplate = composition.SourceCompositionTemplate;
                deliverable.TemplateVersion = composition.SourceCompositionTemplateVersion;
                deliverable.SourceContentSha256 = composition.SourceContentSha256;
                var patch = await PatchVideoCompositionInfoInternalAsync(request.EntityType, source.Entity, source.Source.VideoCompositionInfo, org, user, cancellationToken);
                if (!patch.Successful) return patch.ToInvokeResult<VideoComposition>();
                return InvokeResult<VideoComposition>.Create(composition);
            }

            var presenterMedia = await _mediaServicesManager.GetMediaResourceRecordAsync(presenter.FinalVideoMediaResource.Id, org, user);
            if (presenterMedia == null || presenterMedia.Status?.Value != MediaResourceStatus.Ready)
                return InvokeResult<VideoComposition>.FromError("The completed presenter media is not ready.");

            var locale = deliverable.Locale;
            request.Locale = locale;
            request.VideoAvatarId = avatar.Id;
            request.SourceEntityProperty = "VideoPresentation";

            var scripts = new List<(string Script, string SourceProperty)>();
            for (var index = 0; index < content.Slides.Count; index++)
                scripts.Add((content.Slides[index].NarrationScript, $"VideoPresentation[{index}].NarrationScript"));

            var audioSources = new HashSet<string> { deliverable.Id };
            if (portrait || prepareOnly || reuseOnly)
            {
                foreach (var other in source.Source.VideoCompositionInfo.Deliverables)
                    if (!String.IsNullOrWhiteSpace(other.Id) && other.VideoAvatar?.Id == avatar.Id &&
                        (other.Id == deliverable.ReusedPresenterDeliverableId || other.Key?.StartsWith("capability-landscape-", StringComparison.Ordinal) == true ||
                            ((prepareOnly || reuseOnly) && other.Key?.StartsWith("capability-portrait-", StringComparison.Ordinal) == true)))
                        audioSources.Add(other.Id);
            }
            var previous = _productions == null ? new List<VideoProduction>() :
                (await _productions.GetFullVideoProductionsForTargetAsync(request.EntityType, request.EntityId, org.Id))
                .Where(p => p.OwnerOrganization?.Id == org.Id && audioSources.Contains(p.SourceDeliverableId))
                .OrderByDescending(p => p.SourceDeliverableId == deliverable.Id)
                .ThenByDescending(p => p.SourceDeliverableId == deliverable.ReusedPresenterDeliverableId).ToList();
            var audioResources = new List<EntityHeader>();
            foreach (var item in scripts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (checkpoint != null) await checkpoint();
                if (run != null) await RecordNarrationAsync(request, org, user, run, audioResources.Count, null);
                bool Matches(VideoProduction p) => p.SourceEntityProperty == item.SourceProperty &&
                    p.Script == item.Script && p.VoiceId == voice.VoiceId && p.Locale == locale && p.VideoAvatar?.Id == avatar.Id;
                var ready = previous.FirstOrDefault(p => Matches(p) && p.Status?.Value == VideoProductionStatus.PreviewAudioReady &&
                    !String.IsNullOrWhiteSpace(p.PreviewAudioMediaResource?.Id));
                if (ready != null)
                {
                    audioResources.Add(ready.PreviewAudioMediaResource);
                    continue;
                }
                if (reuseOnly)
                    return InvokeResult<VideoComposition>.FromError($"Missing saved audio for '{item.SourceProperty}'. Run Create Videos and Audio first.");
                if (prepareOnly && previous.Any(p => Matches(p) && p.Status?.Value == VideoProductionStatus.GeneratingPreviewAudio))
                    return InvokeResult<VideoComposition>.FromError($"Submission interrupted for '{item.SourceProperty}'. Review the existing narration production.");
                var production = new VideoProduction
                {
                    Id = Guid.NewGuid().ToId(),
                    Key = "vp" + Guid.NewGuid().ToId().Value.ToLowerInvariant(),
                    Name = $"{source.Entity.Name} {item.SourceProperty} Narration",
                    VideoName = $"{source.Entity.Name} Narration",
                    Description = $"Narration audio for {source.Entity.Name} ({item.SourceProperty}).",
                    OwnerOrganization = org,
                    CreatedBy = user,
                    CreationDate = UtcTimestamp.Now,
                    LastUpdatedBy = user,
                    LastUpdatedDate = UtcTimestamp.Now,
                    VideoAvatar = avatar.ToEntityHeader(),
                    Script = item.Script,
                    VoiceBindingId = voice.Id,
                    VoiceId = voice.VoiceId,
                    VoiceName = String.IsNullOrWhiteSpace(voice.VoiceName) ? voice.Label : voice.VoiceName,
                    LanguageCode = voice.LanguageCode,
                    Locale = locale,
                    DefaultLocale = locale,
                    TargetEntityType = request.EntityType.Trim(),
                    TargetEntityId = request.EntityId,
                    TargetEntityName = source.Entity.Name,
                    TargetEntityProperty = item.SourceProperty,
                    SourceEntityProperty = item.SourceProperty,
                    SourceDeliverableId = request.DeliverableId
                };

                var addResult = await _videoProductionManager.AddVideoProductionAsync(production, org, user).ConfigureAwait(false);
                if (!addResult.Successful)
                    return addResult.ToInvokeResult<VideoComposition>();

                var audioResult = await _videoProductionManager.GeneratePreviewAudioAsync(production.Id, org, user).ConfigureAwait(false);
                if (!audioResult.Successful)
                    return audioResult.ToInvokeResult<VideoComposition>();

                var audio = audioResult.Result.PreviewAudioMediaResource;
                if (audio == null || String.IsNullOrWhiteSpace(audio.Id))
                    return InvokeResult<VideoComposition>.FromError($"Audio generation for '{item.SourceProperty}' completed without returning an Audio Media Resource.");
                audioResources.Add(audio);
            }

            if (run != null) await RecordNarrationAsync(request, org, user, run, audioResources.Count, null);
            if (prepareOnly)
            {
                var latest = await GetSourceAsync(request.EntityType, request.EntityId, org, user, cancellationToken);
                var prepared = latest?.Source.VideoCompositionInfo?.Deliverables?.FirstOrDefault(d => d.Id == request.DeliverableId);
                if (prepared == null || prepared.NarrationRunId != run || prepared.Composition != null)
                    return InvokeResult<VideoComposition>.FromError("Narration preparation was superseded.");
                prepared.NarrationState = "Completed";
                prepared.NarratedSlides = audioResources.Count;
                prepared.NarrationUpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
                prepared.NarrationError = null;
                var saved = await PatchVideoCompositionInfoInternalAsync(request.EntityType, latest.Entity, latest.Source.VideoCompositionInfo, org, user, cancellationToken);
                return saved.Successful ? InvokeResult<VideoComposition>.Create(null) : saved.ToInvokeResult<VideoComposition>();
            }
            var blocks = ExpandCapabilityScenes(scenes.Result, content, presenter.FinalVideoMediaResource, presenterMedia.DurationSeconds,
                audioResources, template.AspectRatio?.Value ?? VideoProductionAspectRatio.Landscape16x9, trexel.GetContent());
            foreach (var block in blocks.Where(b => b.Type == VideoCompositionBlockType.Video && b.Role == VideoCompositionBlockRole.Content))
            {
                block.PresenterAutoFit ??= true;
                block.PresenterBottomAnchored ??= true;
            }
            return await CreateCompositionCoreAsync(request, org, user, cancellationToken, blocks, trexel.GetContent());
        }

        public Task<InvokeResult> RefreshCapabilityTemplateAsync(VideoComposition composition, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default) =>
            RefreshCapabilityTemplateAsync(composition, org, user, cancellationToken, null);

        private async Task<InvokeResult> RefreshCapabilityTemplateAsync(VideoComposition composition, EntityHeader org, EntityHeader user, CancellationToken cancellationToken, string selectedTemplateId)
        {
            if (composition?.SourceEntityType != "BusinessCapability" || String.IsNullOrWhiteSpace(composition.SourceCompositionTemplate?.Id))
                return InvokeResult.FromError("Select a capability composition with a source template.");
            var source = await GetSourceAsync("BusinessCapability", composition.SourceEntity?.Id, org, user, cancellationToken);
            if (source == null)
                return InvokeResult.FromError("The source Business Capability could not be found.");
            var template = await _templateManager.GetVideoCompositionTemplateAsync(selectedTemplateId ?? composition.SourceCompositionTemplate.Id, org, user);
            var scenes = await ResolveCapabilityScenesAsync(template, org, user);
            if (!scenes.Successful)
                return InvokeResult.FromError(scenes.Errors.FirstOrDefault()?.Message ?? "Unable to resolve the capability template.");
            var error = ApplyCapabilityTemplate(composition, template, scenes.Result, source.GetContent());
            return String.IsNullOrWhiteSpace(error) ? InvokeResult.Success : InvokeResult.FromError(error);
        }

        // Re-expand the latest scene designs against already-produced media. The source
        // content hash is checked against the version actually used at generation time,
        // not the latest template version, so a design edit never requires another render.
        public static string ApplyCapabilityTemplate(VideoComposition composition, VideoCompositionTemplate template,
            List<VideoCompositionBlock> scenes, VideoCompositionContent content)
        {
            if (composition?.SourceEntityType != "BusinessCapability" || template == null ||
                String.IsNullOrWhiteSpace(composition.SourceCompositionTemplate?.Id))
                return "Select a template for an existing capability composition.";
            if (composition.AspectRatio?.Value != template.AspectRatio?.Value)
                return "The capability template aspect ratio changed. Prepare a compatible presenter deliverable.";
            var error = ValidateCapabilityContent(content);
            if (error != null) return error;
            var previousTemplate = new VideoCompositionTemplate { Id = composition.SourceCompositionTemplate.Id };
            var originalHash = CalculateSourceContentSha256(content, previousTemplate, composition.SourceVideoAvatar, composition.SourceCompositionTemplateVersion);
            if (!String.Equals(composition.SourceContentSha256, originalHash, StringComparison.OrdinalIgnoreCase))
                return "The saved capability content changed or cannot be matched to its existing narration. Prepare a new deliverable before assembling.";
            var oldBlocks = composition.Blocks ?? new List<VideoCompositionBlock>();
            var presenters = oldBlocks.Where(b => b.Role == VideoCompositionBlockRole.Content && b.Type == VideoCompositionBlockType.Video).ToList();
            var slides = oldBlocks.Where(b => b.Type == VideoCompositionBlockType.ImageAudio &&
                b.Key?.StartsWith("capability-slide-", StringComparison.Ordinal) == true).OrderBy(b => b.SortOrder).ToList();
            if (presenters.Count != 1 || String.IsNullOrWhiteSpace(presenters[0].MediaResource?.Id) ||
                slides.Count != content.Slides.Count || slides.Any(b => String.IsNullOrWhiteSpace(b.AudioMediaResource?.Id)))
                return "The existing capability composition is missing its presenter or slide narration.";
            if (SelectCapabilityContentBlock(scenes) == null ||
                scenes.Count(b => b.Role == VideoCompositionBlockRole.Content && b.Type == VideoCompositionBlockType.Video) != 1)
                return "The capability template must contain its presenter and slide scenes.";

            // Older compositions materialized presenter labels without retaining the
            // presenter metadata. Recover those values by stable label identity.
            string PriorPresenterLabel(VideoCompositionLabelBinding binding)
            {
                foreach (var scene in scenes)
                {
                    var previous = oldBlocks.FirstOrDefault(b => b.Key == scene.Key);
                    foreach (var label in scene.CompositionLabels ?? new List<VideoCompositionTextLabel>())
                    {
                        if (label.Binding != binding || String.IsNullOrWhiteSpace(label.Id)) continue;
                        var saved = previous?.CompositionLabels?.FirstOrDefault(l => l.Id == label.Id && l.Binding == VideoCompositionLabelBinding.None);
                        if (!String.IsNullOrWhiteSpace(saved?.Text)) return saved.Text;
                    }
                }
                return null;
            }
            var presenter = presenters[0];
            var presenterContent = new VideoCompositionContent
            {
                Title = composition.SourcePresenterTitle ?? PriorPresenterLabel(VideoCompositionLabelBinding.Title) ?? composition.SourceVideoAvatar?.Text,
                Subtitle = composition.SourcePresenterSubtitle ?? PriorPresenterLabel(VideoCompositionLabelBinding.Subtitle)
            };
            var fresh = ExpandCapabilityScenes(scenes, content, presenter.MediaResource, presenter.DurationSeconds,
                slides.Select(b => b.AudioMediaResource).ToList(), composition.AspectRatio?.Value ?? VideoProductionAspectRatio.Landscape16x9, presenterContent);
            var slideIndex = 0;
            foreach (var block in fresh)
            {
                var isSlide = block.Type == VideoCompositionBlockType.ImageAudio && block.Key?.StartsWith("capability-slide-", StringComparison.Ordinal) == true;
                var old = isSlide ? slides[slideIndex++] :
                    block.Role == VideoCompositionBlockRole.Content && block.Type == VideoCompositionBlockType.Video ? presenter :
                    oldBlocks.FirstOrDefault(b => b.Key == block.Key);
                if (old == null) continue;
                block.Id = old.Id;
                if (block.Type == VideoCompositionBlockType.Video && block.Role == VideoCompositionBlockRole.Content)
                    TrexelVideoCompositionTemplateRefresh.PreservePresenterRecording(block, old);
                if (isSlide)
                {
                    // Generated labels get new IDs during expansion; retain them on
                    // unchanged content so repeated assembly has a stable input hash.
                    var priorLabels = old.CompositionLabels ?? new List<VideoCompositionTextLabel>();
                    if (priorLabels.Count == block.CompositionLabels.Count)
                        for (var index = 0; index < priorLabels.Count; index++)
                            if (priorLabels[index].Text == block.CompositionLabels[index].Text)
                                block.CompositionLabels[index].Id = priorLabels[index].Id;
                }
            }
            var before = composition.CalculateCurrentInputSha256();
            composition.Blocks = fresh;
            TrexelVideoCompositionTemplateRefresh.ApplyTemplateProperties(composition, template);
            composition.SourceCompositionTemplate = template.ToEntityHeader();
            composition.SourceCompositionTemplateVersion = template.Version;
            composition.SourcePresenterTitle = presenterContent.Title;
            composition.SourcePresenterSubtitle = presenterContent.Subtitle;
            composition.SourceContentSha256 = CalculateSourceContentSha256(content, template, composition.SourceVideoAvatar);
            if (!String.Equals(before, composition.CalculateCurrentInputSha256(), StringComparison.OrdinalIgnoreCase))
                composition.IsReady = false;
            return null;
        }

        private async Task<InvokeResult<List<VideoCompositionBlock>>> ResolveCapabilityScenesAsync(VideoCompositionTemplate template, EntityHeader org, EntityHeader user)
        {
            if (template == null || !template.IsActive)
                return InvokeResult<List<VideoCompositionBlock>>.FromError("Select an active capability video composition template.");

            var scenes = new List<VideoCompositionBlock>();
            foreach (var reference in template.Blocks.OrderBy(block => block.SortOrder))
            {
                var scene = reference;
                if (!String.IsNullOrWhiteSpace(reference.SourceBlockTemplate?.Id))
                {
                    var design = await _blockTemplateManager.GetVideoCompositionBlockTemplateAsync(reference.SourceBlockTemplate.Id, org, user);
                    if (design == null || design.IsDeleted == true || !design.IsActive || design.Block == null ||
                        design.AspectRatio?.Value != template.AspectRatio?.Value)
                        return InvokeResult<List<VideoCompositionBlock>>.FromError($"Scene design '{reference.SourceBlockTemplate.Text}' is unavailable or has a different aspect ratio.");
                    scene = MaterializeCapabilityScene(reference, design.Block);
                }
                else
                    scene = MaterializeCapabilityScene(reference, reference);

                scenes.Add(scene);
            }

            var details = SelectCapabilityContentBlock(scenes);
            if (details == null || String.IsNullOrWhiteSpace(details.MediaResource?.Id))
                return InvokeResult<List<VideoCompositionBlock>>.FromError($"Capability video template '{template.Name}' must provide an Image + Audio content scene with an image.");
            if (scenes.Count(block => block.Role == VideoCompositionBlockRole.Content && block.Type == VideoCompositionBlockType.Video) != 1)
                return InvokeResult<List<VideoCompositionBlock>>.FromError($"Capability video template '{template.Name}' must provide one presenter Video content scene.");

            foreach (var scene in scenes.Where(block => !(block.Role == VideoCompositionBlockRole.Content && block.Type == VideoCompositionBlockType.Video)))
            {
                if (String.IsNullOrWhiteSpace(scene.MediaResource?.Id))
                    return InvokeResult<List<VideoCompositionBlock>>.FromError($"Scene '{scene.Key}' must reference media.");
                var media = await _mediaServicesManager.GetMediaResourceRecordAsync(scene.MediaResource.Id, org, user);
                if (media == null || media.Status?.Value != MediaResourceStatus.Ready)
                    return InvokeResult<List<VideoCompositionBlock>>.FromError($"Scene '{scene.Key}' media is not ready.");
            }
            return InvokeResult<List<VideoCompositionBlock>>.Create(scenes);
        }

        // Generated compositions own their resolved scene snapshots, including per-slide values.
        // The reusable composition and scene templates remain unmodified.
        public static VideoCompositionBlock MaterializeCapabilityScene(VideoCompositionBlock reference, VideoCompositionBlock design)
        {
            var scene = CloneBlocks(new List<VideoCompositionBlock> { design }).Single();
            scene.Id = reference.Id;
            scene.Key = reference.Key;
            scene.Role = reference.Role;
            scene.SortOrder = reference.SortOrder;
            scene.SourceBlockTemplate = null;
            return scene;
        }

        public static List<VideoCompositionBlock> ExpandCapabilityScenes(List<VideoCompositionBlock> scenes, VideoCompositionContent content,
            EntityHeader presenterMedia, double? presenterDuration, List<EntityHeader> audioResources, VideoProductionAspectRatio aspectRatio, VideoCompositionContent presenter)
        {
            var details = SelectCapabilityContentBlock(scenes);
            var expanded = new List<VideoCompositionBlock>();
            foreach (var scene in scenes.OrderBy(block => block.SortOrder))
            {
                if (scene == details)
                {
                    for (var index = 0; index < content.Slides.Count; index++)
                    {
                        var slide = content.Slides[index];
                        var block = CloneBlocks(new List<VideoCompositionBlock> { details }).Single();
                        ConfigureCapabilitySlideBlock(block, VideoCompositionBlockRole.Content, expanded.Count, audioResources[index], slide.Title, null);
                        LayoutCapabilityBullets(block, aspectRatio, slide.BulletPoints, slide.Title, slide.BulletIconKeys);
                        expanded.Add(block);
                    }
                    continue;
                }

                var copy = CloneBlocks(new List<VideoCompositionBlock> { scene }).Single();
                copy.SortOrder = expanded.Count;
                if (copy.Role == VideoCompositionBlockRole.Content && copy.Type == VideoCompositionBlockType.Video)
                {
                    copy.MediaResource = presenterMedia;
                    copy.MediaResourceFileName = null;
                    copy.MediaResourceMimeType = null;
                    copy.ThumbnailUrl = null;
                    copy.DurationSeconds = presenterDuration;
                }
                foreach (var label in copy.CompositionLabels ?? new List<VideoCompositionTextLabel>())
                {
                    if (label.Binding == VideoCompositionLabelBinding.Title && !String.IsNullOrWhiteSpace(presenter?.Title))
                    {
                        label.Text = presenter.Title;
                        label.Binding = VideoCompositionLabelBinding.None;
                    }
                    else if (label.Binding == VideoCompositionLabelBinding.Subtitle && !String.IsNullOrWhiteSpace(presenter?.Subtitle))
                    {
                        label.Text = presenter.Subtitle;
                        label.Binding = VideoCompositionLabelBinding.None;
                    }
                }
                expanded.Add(copy);
            }
            return expanded;
        }

        public static void LayoutCapabilityBullets(VideoCompositionBlock block, VideoProductionAspectRatio ratio, IEnumerable<string> points, string title, IReadOnlyList<string> iconKeys = null)
        {
            var bullets = points.Select((point, index) => new { Text = point?.Trim(), Icon = iconKeys != null && index < iconKeys.Count ? iconKeys[index] : null })
                .Where(p => !String.IsNullOrWhiteSpace(p.Text)).ToList();
            var portrait = ratio == VideoProductionAspectRatio.Portrait9x16;
            var width = portrait ? 1080 : 1920;
            var height = portrait ? 1920 : 1080;
            var row = Math.Min(portrait ? 285 : 185, height * 68 / 100 / Math.Max(1, bullets.Count));
            var size = Math.Min(portrait ? 60 : 76, Math.Max(20, row * 2 / 5));
            block.OverlayImages?.Clear();
            block.CompositionLabels = new List<VideoCompositionTextLabel>
            {
                new VideoCompositionTextLabel {
                    Text = title, Binding = VideoCompositionLabelBinding.None,
                    X = width * 6 / 100, Y = height * 6 / 100, MaxWidth = width * 88 / 100,
                    FontSize = portrait ? 68 : 86, Bold = true, Color = "#FFFFFF",
                    Effect = VideoCompositionTextEffect.DropShadow, EffectColor = "#000000"
                }
            };
            for (var i = 0; i < bullets.Count; i++)
            {
                block.CompositionLabels.Add(new VideoCompositionTextLabel
                {
                    Text = "• " + bullets[i].Text, BulletIconKey = bullets[i].Icon, Binding = VideoCompositionLabelBinding.None,
                    X = width * 6 / 100, Y = height * 26 / 100 + row * i,
                    FontSize = size, Bold = true, MaxWidth = width * 88 / 100,
                    Color = "#FFFFFF", Effect = VideoCompositionTextEffect.DropShadow, EffectColor = "#000000"
                });
            }
        }

        public static bool IsGeneratedBulletSlide(VideoCompositionBlock block) =>
            block.Type == VideoCompositionBlockType.ImageAudio && block.Key == $"capability-slide-{block.SortOrder}" &&
            block.CompositionLabels?.Count > 0 && block.CompositionLabels.All(x =>
                x?.Text?.StartsWith("• ", StringComparison.Ordinal) == true && (x.X == 115 || x.X == 64));

        public static bool RefreshGeneratedSlides(VideoComposition composition, VideoCompositionContent content = null)
        {
            if (composition.SourceEntityType != "BusinessCapability" || composition.Blocks == null) return false;
            var changed = false;
            foreach (var block in composition.Blocks)
            {
                var labels = block.CompositionLabels;
                if (IsGeneratedBulletSlide(block))
                {
                    var points = labels.Select(x => x.Text.Substring(2)).ToArray();
                    var match = content?.Slides?.FirstOrDefault(s => s.BulletPoints != null &&
                        s.BulletPoints.Where(p => !String.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).SequenceEqual(points));
                    if (!String.IsNullOrWhiteSpace(match?.Title))
                    {
                        LayoutCapabilityBullets(block, composition.AspectRatio?.Value ?? VideoProductionAspectRatio.Landscape16x9, points, match.Title, match.BulletIconKeys);
                        changed = true;
                    }
                    continue;
                }
                if (block.Type != VideoCompositionBlockType.ImageAudio || block.Key != $"capability-slide-{block.SortOrder}" ||
                    labels?.Count != 2 || labels[0]?.FontSize != 64 || labels[0].Y != 378 ||
                    labels[1]?.FontSize != 48 || labels[1].X != 153 || labels[1].Y != 518 ||
                    labels[1].Text?.StartsWith("• ", StringComparison.Ordinal) != true ||
                    block.OverlayImages?.Any(image => image.MediaResource?.Id != block.MediaResource?.Id) == true) continue;
                LayoutCapabilityBullets(block, VideoProductionAspectRatio.Landscape16x9,
                    labels[1].Text.Substring(2).Split(new[] { "\n• " }, StringSplitOptions.None), labels[0].Text);
                changed = true;
            }
            return changed;
        }

        private static string ValidateCapabilityContent(VideoCompositionContent content)
        {
            if (String.IsNullOrWhiteSpace(content?.Script))
                return "The Business Capability VideoIntroScript is required before creating a video.";
            if (content.Slides == null || content.Slides.Count == 0)
                return "The Business Capability VideoPresentation must contain at least one slide.";
            if (content.Slides.Any(slide => String.IsNullOrWhiteSpace(slide?.Title) || String.IsNullOrWhiteSpace(slide?.NarrationScript) ||
                slide.BulletPoints == null || !slide.BulletPoints.Any(point => !String.IsNullOrWhiteSpace(point))))
                return "Every saved slide must have a title, bullet points and narration script.";
            return null;
        }

        public Task<InvokeResult<VideoComposition>> SyncCompositionAsync(string entityType, string entityId, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default, string deliverableId = null) =>
            SyncCompositionAsync(entityType, entityId, org, user, cancellationToken, deliverableId, null);

        // The post-presenter queue can only refresh an existing composition. It
        // never enters CreateCapabilityCompositionAsync (which may generate narration).
        public Task<InvokeResult<VideoComposition>> ApplyExistingCapabilityTemplateAsync(string entityId, string deliverableId, string templateId,
            EntityHeader org, EntityHeader user, CancellationToken ct) =>
            SyncCompositionAsync("BusinessCapability", entityId, org, user, ct, deliverableId, templateId);

        private async Task<InvokeResult<VideoComposition>> SyncCompositionAsync(string entityType, string entityId, EntityHeader org, EntityHeader user, CancellationToken cancellationToken, string deliverableId, string selectedTemplateId)
        {
            var source = await GetSourceAsync(entityType, entityId, org, user, cancellationToken).ConfigureAwait(false);
            if (source == null)
            {
                return InvokeResult<VideoComposition>.FromError($"Could not find entity '{entityId}'.");
            }

            var info = source.Source.VideoCompositionInfo;
            if (String.Equals(entityType, "BusinessCapability", StringComparison.OrdinalIgnoreCase))
            {
                var deliverable = !String.IsNullOrWhiteSpace(deliverableId)
                    ? info?.Deliverables?.FirstOrDefault(d => d.Id == deliverableId)
                    : info?.Composition == null && info?.Deliverables?.Count(d => d.Composition != null) == 1
                        ? info.Deliverables.Single(d => d.Composition != null) : null;
                var binding = !String.IsNullOrWhiteSpace(deliverableId) ? deliverable?.Composition : deliverable?.Composition ?? info?.Composition;
                if (binding == null)
                    return InvokeResult<VideoComposition>.FromError("Select a capability video deliverable to synchronize.");
                var capability = await _compositionManager.GetVideoCompositionAsync(binding.Id, org, user);
                if (capability == null)
                    return InvokeResult<VideoComposition>.FromError("The bound capability composition could not be found.");
                if (selectedTemplateId != null && (capability.SourceEntity?.Id != entityId ||
                    capability.SourceDeliverableId != deliverableId || !EntityVideoPlan.PreparedCapability(capability)))
                    return InvokeResult<VideoComposition>.FromError("The capability composition does not match a prepared deliverable.");
                if (selectedTemplateId != null && (capability.Status?.Value == VideoCompositionStatus.Preparing ||
                    capability.Status?.Value == VideoCompositionStatus.Queued || capability.Status?.Value == VideoCompositionStatus.Assembling ||
                    capability.Status?.Value == VideoCompositionStatus.Uploading || capability.Status?.Value == VideoCompositionStatus.ProcessingAtVimeo))
                    return InvokeResult<VideoComposition>.FromError("Wait for the current assembly or publication to finish.");
                var refreshed = await RefreshCapabilityTemplateAsync(capability, org, user, cancellationToken, selectedTemplateId);
                if (!refreshed.Successful) return refreshed.ToInvokeResult<VideoComposition>();
                capability.LastUpdatedBy = user;
                capability.LastUpdatedDate = UtcTimestamp.Now;
                var saved = await _compositionManager.UpdateVideoCompositionAsync(capability, org, user);
                if (!saved.Successful) return saved.ToInvokeResult<VideoComposition>();
                if (deliverable != null)
                {
                    deliverable.TemplateVersion = capability.SourceCompositionTemplateVersion;
                    deliverable.CompositionTemplate = capability.SourceCompositionTemplate;
                    deliverable.SourceContentSha256 = capability.SourceContentSha256;
                }
                else
                {
                    info.TemplateVersion = capability.SourceCompositionTemplateVersion;
                    info.CompositionTemplate = capability.SourceCompositionTemplate;
                    info.SourceContentSha256 = capability.SourceContentSha256;
                }
                var updated = await PatchVideoCompositionInfoInternalAsync(entityType, source.Entity, info, org, user, cancellationToken);
                return updated.Successful ? InvokeResult<VideoComposition>.Create(capability) : updated.ToInvokeResult<VideoComposition>();
            }
            if (info?.Composition == null || String.IsNullOrWhiteSpace(info.Composition.Id))
            {
                return InvokeResult<VideoComposition>.FromError($"Entity '{source.Entity.Name}' is not bound to a video composition.");
            }

            var composition = await _compositionManager.GetVideoCompositionAsync(info.Composition.Id, org, user).ConfigureAwait(false);
            if (composition == null)
            {
                return InvokeResult<VideoComposition>.FromError($"Could not find bound video composition '{info.Composition.Id}'.");
            }

            VideoCompositionTemplate template = null;
            if (info.CompositionTemplate != null && !String.IsNullOrWhiteSpace(info.CompositionTemplate.Id))
            {
                template = await _templateManager.GetVideoCompositionTemplateAsync(info.CompositionTemplate.Id, org, user).ConfigureAwait(false);
            }

            var content = source.GetContent() ?? new VideoCompositionContent();
            var sourceContentSha256 = CalculateSourceContentSha256(content, template, info.VideoAvatar);

            composition.Title = content.Title;
            composition.Subtitle = content.Subtitle;
            composition.CallToAction = content.CallToAction;
            composition.SourceScript = content.Script;
            composition.SourceEntity = source.Entity.ToEntityHeader();
            composition.SourceEntityType = entityType.Trim();
            composition.SourceVideoAvatar = info.VideoAvatar;
            composition.SourceContentSha256 = sourceContentSha256;

            if (template != null)
            {
                composition.SourceCompositionTemplate = template.ToEntityHeader();
                composition.SourceCompositionTemplateVersion = template.Version;
                info.CompositionTemplate = template.ToEntityHeader();
                info.TemplateVersion = template.Version;
            }

            if (TrexelVideoCompositionTemplateRefresh.AppliesTo(composition))
            {
                if (template == null)
                    return InvokeResult<VideoComposition>.FromError(
                        "The Trexel's standard video composition template is missing.");

                var previousInputHash = composition.CalculateCurrentInputSha256();
                var refreshError = TrexelVideoCompositionTemplateRefresh.Apply(composition, template);
                if (!String.IsNullOrWhiteSpace(refreshError))
                    return InvokeResult<VideoComposition>.FromError(refreshError);

                if (!String.Equals(previousInputHash, composition.CalculateCurrentInputSha256(), StringComparison.OrdinalIgnoreCase))
                    composition.IsReady = false;
            }

            composition.LastUpdatedBy = user;
            composition.LastUpdatedDate = UtcTimestamp.Now;

            var updateResult = await _compositionManager.UpdateVideoCompositionAsync(composition, org, user).ConfigureAwait(false);
            if (!updateResult.Successful)
            {
                return updateResult.ToInvokeResult<VideoComposition>();
            }

            info.Composition = composition.ToEntityHeader();
            info.SourceContentSha256 = sourceContentSha256;

            var patchResult = await PatchVideoCompositionInfoInternalAsync(entityType, source.Entity, info, org, user, cancellationToken).ConfigureAwait(false);
            if (!patchResult.Successful)
            {
                return patchResult.ToInvokeResult<VideoComposition>();
            }

            return InvokeResult<VideoComposition>.Create(composition);
        }

        public async Task<InvokeResult> PatchVideoCompositionInfoAsync(string entityType, string entityId, EntityVideoCompositionInfo videoCompositionInfo, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default)
        {
            var source = await GetSourceAsync(entityType, entityId, org, user, cancellationToken).ConfigureAwait(false);
            if (source == null)
            {
                return InvokeResult.FromError($"Could not find entity '{entityId}'.");
            }

            await AuthorizeAsync(source.Entity, AuthorizeResult.AuthorizeActions.Update, user, org);
            return await PatchVideoCompositionInfoInternalAsync(entityType, source.Entity, videoCompositionInfo, org, user, cancellationToken).ConfigureAwait(false);
        }

        private Task<InvokeResult> PatchVideoCompositionInfoInternalAsync(string entityType, EntityBase sourceEntity, EntityVideoCompositionInfo videoCompositionInfo, EntityHeader org, EntityHeader user, CancellationToken cancellationToken)
        {
            return _repo.PatchVideoCompositionInfoAsync(
                sourceEntity.Id,
                videoCompositionInfo,
                user,
                cancellationToken);
        }

        private Type ResolveSourceType(string entityType)
        {
            if (String.IsNullOrWhiteSpace(entityType))
            {
                throw new ArgumentException("Entity type is required.", nameof(entityType));
            }

            if (!_entityTypeResolver.TryGetEntityType(entityType.Trim(), out var modelType) || modelType == null)
            {
                throw new InvalidOperationException($"Could not resolve entity type '{entityType}'.");
            }

            if (!typeof(EntityBase).IsAssignableFrom(modelType))
            {
                throw new InvalidOperationException($"Entity type '{entityType}' does not inherit from {nameof(EntityBase)}.");
            }

            if (!typeof(IVideoCompositionSource).IsAssignableFrom(modelType))
            {
                throw new InvalidOperationException($"Entity type '{entityType}' does not implement {nameof(IVideoCompositionSource)}.");
            }

            return modelType;
        }

        private static void ConfigureCapabilitySlideBlock(
            VideoCompositionBlock block,
            VideoCompositionBlockRole role,
            int sortOrder,
            EntityHeader audioMediaResource,
            string title,
            string subtitle)
        {
            block.Id = Guid.NewGuid().ToId();
            block.Key = role == VideoCompositionBlockRole.Intro ? "capability-intro" : $"capability-slide-{sortOrder}";
            block.SortOrder = sortOrder;
            block.Type = VideoCompositionBlockType.ImageAudio;
            block.Role = role;
            block.AudioMediaResource = audioMediaResource;
            block.DurationSeconds = null; // The assembler derives this from the narration resource.
            block.BackgroundMediaResource = null;

            foreach (var label in block.CompositionLabels ?? new List<VideoCompositionTextLabel>())
            {
                if (label.Binding == VideoCompositionLabelBinding.Title)
                {
                    label.Text = title;
                    label.Binding = VideoCompositionLabelBinding.None;
                }
                else if (label.Binding == VideoCompositionLabelBinding.Subtitle)
                {
                    label.Text = subtitle;
                    label.Binding = VideoCompositionLabelBinding.None;
                }
            }
        }

        public static VideoCompositionBlock SelectCapabilityContentBlock(List<VideoCompositionBlock> blocks)
        {
            if (blocks == null)
                return null;

            var slideBlock = blocks.OrderBy(block => block.SortOrder).FirstOrDefault(block =>
                block.Role == VideoCompositionBlockRole.Content && block.Type == VideoCompositionBlockType.ImageAudio);
            if (slideBlock != null || blocks.Any(block => block.Role == VideoCompositionBlockRole.Content))
                return slideBlock;

            // Preserve the existing positional fallback for legacy templates without content roles.
            var legacy = blocks.OrderBy(block => block.SortOrder).FirstOrDefault(block =>
                block.Type == VideoCompositionBlockType.Video || block.Type == VideoCompositionBlockType.ImageAudio);
            return legacy?.Type == VideoCompositionBlockType.ImageAudio ? legacy : null;
        }

        private static List<VideoCompositionBlock> CloneBlocks(List<VideoCompositionBlock> blocks)
        {
            if (blocks == null || blocks.Count == 0)
            {
                return new List<VideoCompositionBlock>();
            }

            return JsonConvert.DeserializeObject<List<VideoCompositionBlock>>(JsonConvert.SerializeObject(blocks)) ?? new List<VideoCompositionBlock>();
        }

        public static string CalculatePreparedContentHash(VideoCompositionContent content, EntityVideoCompositionDeliverable deliverable)
        {
            var id = deliverable.CompositionTemplate?.Id;
            var prior = String.IsNullOrWhiteSpace(id) ? null : new VideoCompositionTemplate { Id = id };
            return CalculateSourceContentSha256(content, prior, deliverable.VideoAvatar, deliverable.TemplateVersion);
        }

        public static string CalculateSourceContentSha256(VideoCompositionContent content, VideoCompositionTemplate template, EntityHeader videoAvatar, int? templateVersion = null)
        {
            var value = new StringBuilder();
            value.AppendLine($"title={NormalizeHashValue(content?.Title)}");
            value.AppendLine($"subtitle={NormalizeHashValue(content?.Subtitle)}");
            value.AppendLine($"script={NormalizeHashValue(content?.Script)}");
            value.AppendLine($"callToAction={NormalizeHashValue(content?.CallToAction)}");
            foreach (var slide in content?.Slides ?? new List<VideoCompositionSlideContent>())
            {
                value.AppendLine($"slideTitle={NormalizeHashValue(slide?.Title)}");
                value.AppendLine($"slideBullets={NormalizeHashValue(String.Join("|", slide?.BulletPoints ?? new List<string>()))}");
                value.AppendLine($"slideNarration={NormalizeHashValue(slide?.NarrationScript)}");
            }
            value.AppendLine($"templateId={NormalizeHashValue(template?.Id)}");
            value.AppendLine($"templateVersion={templateVersion ?? template?.Version ?? 0}");
            value.AppendLine($"videoAvatarId={NormalizeHashValue(videoAvatar?.Id)}");

            using var sha256 = SHA256.Create();
            var hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(value.ToString()));
            return BitConverter.ToString(hash).Replace("-", String.Empty).ToLowerInvariant();
        }

        private static string NormalizeHashValue(string value)
        {
            return String.IsNullOrWhiteSpace(value) ? String.Empty : value.Trim();
        }
    }
}
