using LagoVista.Core;
using LagoVista.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using LagoVista.Core.Models;
using LagoVista.Core.PlatformSupport;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using LagoVista.MediaServices.Services;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Models.Orgs;
using LagoVista.VideoAssembly;
using LagoVista.VideoAssembly.Contracts;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Managers
{
    public class VideoAssemblyRequestManager : IVideoAssemblyRequestManager
    {
        private readonly IVideoCompositionRepo _videoCompositionRepo;
        private readonly IServiceScopeFactory _capabilityScopes;
        private readonly IVideoCompositionBlockTemplateManager _blockTemplateManager;
        private readonly IVideoCompositionTemplateManager _compositionTemplateManager;
        private readonly IMediaServicesManager _mediaServicesManager;
        private readonly IMediaServicesRepo _mediaServicesRepo;
        private readonly IVideoAssemblyMediaSourceResolver _mediaSourceResolver;
        private readonly IVideoProcessorStorageUrlService _videoProcessorStorageUrlService;
        private readonly IVideoProcessorRequestStore _videoProcessorRequestStore;
        private readonly IVideoProcessorCallbackRegistrationStore _videoProcessorCallbackRegistrationStore;
        private readonly IVideoProcessorLauncher _videoProcessorLauncher;
        private readonly IVimeoVideoService _vimeoVideoService;
        private readonly IOrganizationLoaderRepo _organizationLoaderRepo;
        private readonly ISecureStorage _secureStorage;
        private readonly INotificationPublisher _notificationPublisher;
        private readonly ILogger _adminLogger;
        private readonly IAppConfig _appConfig;
        private readonly ICacheProvider _cacheProvider;
        private readonly IMediaLibraryRepo _mediaLibraryRepo;
        private readonly IVideoAssemblyOperationJournal _operationJournal;

        public VideoAssemblyRequestManager(IVideoCompositionRepo videoCompositionRepo, IMediaServicesManager mediaServicesManager, IMediaServicesRepo mediaServicesRepo, IVideoAssemblyMediaSourceResolver mediaSourceResolver, 
            IVideoProcessorStorageUrlService videoProcessorStorageUrlService, IVideoProcessorRequestStore videoProcessorRequestStore, IVideoProcessorCallbackRegistrationStore videoProcessorCallbackRegistrationStore, 
            IVideoProcessorLauncher videoProcessorLauncher, IVimeoVideoService vimeoVideoService, IOrganizationLoaderRepo organizationLoaderRepo, ISecureStorage secureStorage, 
            IMediaLibraryRepo mediaLibraryRepo, ICacheProvider cacheProvider, IVideoCompositionBlockTemplateManager blockTemplateManager,
            IVideoCompositionTemplateManager compositionTemplateManager, ICoreAppServices coreAppServices, IVideoAssemblyOperationJournal operationJournal = null, IServiceScopeFactory capabilityScopes = null)
        {
            _videoCompositionRepo = videoCompositionRepo ?? throw new ArgumentNullException(nameof(videoCompositionRepo));
            _operationJournal = operationJournal;
            _capabilityScopes = capabilityScopes;
            _blockTemplateManager = blockTemplateManager ?? throw new ArgumentNullException(nameof(blockTemplateManager));
            _compositionTemplateManager = compositionTemplateManager ?? throw new ArgumentNullException(nameof(compositionTemplateManager));
            _mediaServicesManager = mediaServicesManager ?? throw new ArgumentNullException(nameof(mediaServicesManager));
            _mediaServicesRepo = mediaServicesRepo ?? throw new ArgumentNullException(nameof(mediaServicesRepo));
            _mediaSourceResolver = mediaSourceResolver ?? throw new ArgumentNullException(nameof(mediaSourceResolver));
            _videoProcessorStorageUrlService = videoProcessorStorageUrlService ?? throw new ArgumentNullException(nameof(videoProcessorStorageUrlService));
            _videoProcessorRequestStore = videoProcessorRequestStore ?? throw new ArgumentNullException(nameof(videoProcessorRequestStore));
            _videoProcessorCallbackRegistrationStore = videoProcessorCallbackRegistrationStore ?? throw new ArgumentNullException(nameof(videoProcessorCallbackRegistrationStore));
            _videoProcessorLauncher = videoProcessorLauncher ?? throw new ArgumentNullException(nameof(videoProcessorLauncher));
            _vimeoVideoService = vimeoVideoService ?? throw new ArgumentNullException(nameof(vimeoVideoService));
            _organizationLoaderRepo = organizationLoaderRepo ?? throw new ArgumentNullException(nameof(organizationLoaderRepo));
            _secureStorage = secureStorage ?? throw new ArgumentNullException(nameof(secureStorage));
            _notificationPublisher = coreAppServices?.NotificationPublisher ?? throw new ArgumentNullException(nameof(coreAppServices.NotificationPublisher));
            _adminLogger = coreAppServices?.Logger ?? throw new ArgumentNullException(nameof(coreAppServices.Logger));
            _appConfig = coreAppServices?.AppConfig ?? throw new ArgumentNullException(nameof(coreAppServices.AppConfig));
            _cacheProvider = cacheProvider ?? throw new ArgumentNullException(nameof(cacheProvider));
            _mediaLibraryRepo = mediaLibraryRepo ?? throw new ArgumentNullException(nameof(mediaLibraryRepo));
        }

        public async Task<InvokeResult<VideoAssemblyPreparationResult>> PrepareAssemblyRequestAsync(string compositionId, double? thumbnailTimeSeconds, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default)
        {
            if (String.IsNullOrWhiteSpace(compositionId) || String.IsNullOrWhiteSpace(org?.Id))
                return InvokeResult<VideoAssemblyPreparationResult>.FromError("Composition and organization are required.");

            var lockKey = $"media-services:composition:assemble:{compositionId}".ToLowerInvariant();
            var lockToken = Guid.NewGuid().ToString("N");
            if (!await _cacheProvider.AttemptAcquireLockAsync(lockKey, lockToken, TimeSpan.FromMinutes(10)))
                return InvokeResult<VideoAssemblyPreparationResult>.FromError("Assembly submission is already in progress. Refresh composition status.");

            try
            {
                // Serialize admission across hosts and organizations. The persisted composition
                // status reserves capacity before launch and survives a host restart.
                var admissionKey = $"media-services:assembly-admission:{_appConfig.Environment}".ToLowerInvariant();
                var admissionToken = Guid.NewGuid().ToString("N");
                if (!await _cacheProvider.AttemptAcquireLockAsync(admissionKey, admissionToken, TimeSpan.FromMinutes(10)))
                    return InvokeResult<VideoAssemblyPreparationResult>.FromError(EntityVideoPlan.AssemblyCapacityWaitMessage);
                try
                {
                    // Kubernetes is authoritative for real processor occupancy; historical
                    // abandoned composition statuses must not permanently consume slots.
                    var active = _appConfig.Environment == Environments.LocalDevelopment || _appConfig.Environment == Environments.Local
                        ? await _videoCompositionRepo.CountActiveAssembliesAsync()
                        : await _videoProcessorLauncher.CountActiveAssemblyJobsAsync(cancellationToken);
                    if (active >= EntityVideoPlan.MaximumConcurrentAssemblies)
                        return InvokeResult<VideoAssemblyPreparationResult>.FromError(EntityVideoPlan.AssemblyCapacityWaitMessage);
                    return await PrepareAssemblyRequestCoreAsync(compositionId, thumbnailTimeSeconds, org, user, cancellationToken);
                }
                finally
                {
                    await _cacheProvider.ReleaseLockAsync(admissionKey, admissionToken);
                }
            }
            finally
            {
                await _cacheProvider.ReleaseLockAsync(lockKey, lockToken);
            }
        }

        internal static bool IsAssemblyInFlight(VideoCompositionStatus? status) =>
            status == VideoCompositionStatus.Preparing ||
            status == VideoCompositionStatus.Queued ||
            status == VideoCompositionStatus.Assembling ||
            status == VideoCompositionStatus.Uploading ||
            status == VideoCompositionStatus.ProcessingAtVimeo;

        private async Task<InvokeResult<VideoAssemblyPreparationResult>> PrepareAssemblyRequestCoreAsync(string compositionId, double? thumbnailTimeSeconds, EntityHeader org, EntityHeader user, CancellationToken cancellationToken)
        {
            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY PREPARE STARTED] CompositionId={compositionId}, OrgId={org?.Id}, ThumbnailTimeSeconds={thumbnailTimeSeconds}, Environment={_appConfig.Environment}");

            if (String.IsNullOrWhiteSpace(compositionId))
            {
                return InvokeResult<VideoAssemblyPreparationResult>.FromError("Video composition ID is required.");
            }

            if (org == null || String.IsNullOrWhiteSpace(org.Id))
            {
                return InvokeResult<VideoAssemblyPreparationResult>.FromError("An organization is required.");
            }

            if (thumbnailTimeSeconds.HasValue && thumbnailTimeSeconds.Value < 0)
            {
                return InvokeResult<VideoAssemblyPreparationResult>.FromError("Thumbnail time cannot be negative.");
            }

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY COMPOSITION LOADING] CompositionId={compositionId}, OrgId={org.Id}");
            var composition = await _videoCompositionRepo.GetVideoCompositionAsync(compositionId);
            if (composition == null)
            {
                return InvokeResult<VideoAssemblyPreparationResult>.FromError($"Could not find video composition '{compositionId}'.");
            }

            if (composition.OwnerOrganization == null || !String.Equals(composition.OwnerOrganization.Id, org.Id, StringComparison.OrdinalIgnoreCase))
            {
                return InvokeResult<VideoAssemblyPreparationResult>.FromError("The video composition does not belong to the active organization.");
            }

            if (IsAssemblyInFlight(composition.Status?.Value))
                return InvokeResult<VideoAssemblyPreparationResult>.FromError("A composition operation is already active. Refresh its status before requesting another assembly.");

            if (composition.Blocks == null || composition.Blocks.Count == 0)
            {
                return InvokeResult<VideoAssemblyPreparationResult>.FromError("The video composition does not contain any blocks.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY COMPOSITION VALIDATED] CompositionId={composition.Id}, BlockCount={composition.Blocks.Count}, CurrentStatus={composition.Status?.Value}");
            var effectiveComposition = JsonConvert.DeserializeObject<VideoComposition>(JsonConvert.SerializeObject(composition));
            var capabilityRefresh = effectiveComposition.SourceEntityType == "BusinessCapability" &&
                !String.IsNullOrWhiteSpace(effectiveComposition.SourceCompositionTemplate?.Id);
            if (capabilityRefresh)
            {
                if (_capabilityScopes == null)
                    return InvokeResult<VideoAssemblyPreparationResult>.FromError("Capability template refresh is unavailable.");
                using var scope = _capabilityScopes.CreateScope();
                var manager = scope.ServiceProvider.GetRequiredService<IEntityVideoCompositionManager>();
                var refreshed = await manager.RefreshCapabilityTemplateAsync(effectiveComposition, org, user, cancellationToken);
                if (!refreshed.Successful) return refreshed.ToInvokeResult<VideoAssemblyPreparationResult>();
            }
            VideoCompositionContent savedSlides = null;
            if (!capabilityRefresh && effectiveComposition.SourceEntityType == "BusinessCapability" && _capabilityScopes != null &&
                !String.IsNullOrWhiteSpace(effectiveComposition.SourceEntity?.Id) &&
                effectiveComposition.Blocks.Any(EntityVideoCompositionManager.IsGeneratedBulletSlide))
            {
                using var scope = _capabilityScopes.CreateScope();
                var manager = scope.ServiceProvider.GetRequiredService<IEntityVideoCompositionManager>();
                var source = await manager.GetSourceAsync("BusinessCapability", effectiveComposition.SourceEntity.Id, org, user, cancellationToken);
                savedSlides = source?.GetContent();
            }
            var refreshedSlides = !capabilityRefresh && EntityVideoCompositionManager.RefreshGeneratedSlides(effectiveComposition, savedSlides);
            var masterResult = await RefreshTrexelTemplateAsync(effectiveComposition, org, user);
            if (!masterResult.Successful)
                return masterResult.ToInvokeResult<VideoAssemblyPreparationResult>();

            var snapshots = new List<AssemblyBlockSnapshot>();
            PreserveCustomBlocks(effectiveComposition, composition);
            var resolveResult = await ResolveReferencedBlocksAsync(effectiveComposition, org, user, cancellationToken, snapshots);
            if (!resolveResult.Successful)
            {
                return resolveResult.ToInvokeResult<VideoAssemblyPreparationResult>();
            }

            // Linked layout comes entirely from the resolved block.
            effectiveComposition.CollectTemplateFields();

            if (TrexelVideoCompositionTemplateRefresh.AppliesTo(effectiveComposition) &&
                effectiveComposition.Blocks.Any(b => b.Role == VideoCompositionBlockRole.Content && b.PresenterAutoFit != false))
            {
                // Both the master composition and referenced block templates have
                // now been resolved. Fit the restored presenter to its actual
                // cropped media dimensions *after* those defaults are applied.
                var presenterBlock = effectiveComposition.Blocks.SingleOrDefault(
                    block => block.Role == VideoCompositionBlockRole.Content);
                if (String.IsNullOrWhiteSpace(presenterBlock?.MediaResource?.Id))
                    return InvokeResult<VideoAssemblyPreparationResult>.FromError(
                        "The Trexel presenter block does not contain a source video.");

                var presenterMedia = await _mediaServicesManager.GetMediaResourceRecordAsync(
                    presenterBlock.MediaResource.Id, org, user);
                if (presenterMedia == null)
                    return InvokeResult<VideoAssemblyPreparationResult>.FromError(
                        $"Could not find Trexel presenter video '{presenterBlock.MediaResource.Id}'.");

                if (!presenterMedia.Width.HasValue || presenterMedia.Width.Value <= 0 ||
                    !presenterMedia.Height.HasValue || presenterMedia.Height.Value <= 0)
                    return InvokeResult<VideoAssemblyPreparationResult>.FromError(
                        "The Trexel presenter video must have valid cropped width and height metadata to assemble.");

                if (presenterBlock.PresenterAutoFit == true ||
                    effectiveComposition.AspectRatio?.Value != VideoProductionAspectRatio.Landscape16x9)
                    TrexelPresenterLayout.FitAutomaticPresenter(presenterBlock, presenterMedia.Width.Value, presenterMedia.Height.Value,
                        effectiveComposition.AspectRatio?.Value ?? VideoProductionAspectRatio.Landscape16x9);
                else
                    TrexelPresenterLayout.Apply(presenterBlock, presenterMedia.Width.Value, presenterMedia.Height.Value);
                _adminLogger.Trace(
                    $"{this.Tag()} [TREXEL PRESENTER FIT] CompositionId={composition.Id}, Source={presenterMedia.Width}x{presenterMedia.Height}, Scale={presenterBlock.PresenterScale}, PositionX={presenterBlock.PresenterPositionX}, PositionY={presenterBlock.PresenterPositionY}");
            }

            if (effectiveComposition.SourceEntityType == "BusinessCapability" &&
                (effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Landscape16x9 ||
                 effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Portrait9x16))
            {
                var presenter = effectiveComposition.Blocks.FirstOrDefault(b => b.Role == VideoCompositionBlockRole.Content && b.Type == VideoCompositionBlockType.Video);
                var backdrop = effectiveComposition.Blocks.FirstOrDefault(b => b.Type == VideoCompositionBlockType.ImageAudio &&
                    b.Key == $"capability-slide-{b.SortOrder}")?.MediaResource;
                if (presenter?.MediaResource?.Id != null &&
                    (presenter.BackgroundMediaResource?.Id != null || effectiveComposition.BackgroundMediaResource?.Id != null || backdrop?.Id != null))
                {
                    var media = await _mediaServicesManager.GetMediaResourceRecordAsync(presenter.MediaResource.Id, org, user);
                    presenter.BackgroundMediaResource ??= effectiveComposition.BackgroundMediaResource ?? backdrop;
                    refreshedSlides = true;
                    if (presenter.PresenterAutoFit != false && media?.Width > 0 && media.Height > 0)
                    {
                        if (presenter.PresenterAutoFit == true)
                            TrexelPresenterLayout.FitAutomaticPresenter(presenter, media.Width.Value, media.Height.Value, effectiveComposition.AspectRatio.Value);
                        else
                            TrexelPresenterLayout.FitCapabilityPresenter(presenter, media.Width.Value, media.Height.Value,
                                effectiveComposition.AspectRatio.Value == VideoProductionAspectRatio.Portrait9x16);
                        refreshedSlides = true;
                    }
                }
            }

            foreach (var block in effectiveComposition.Blocks)
                TrexelVideoCompositionTemplateRefresh.RemoveLegacyDisclosureLabels(block);
            effectiveComposition.VideoDisclosurePolicyVersion = null;

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY BLOCK RESOLUTION STARTED] CompositionId={composition.Id}, BlockCount={composition.Blocks.Count}");
            var blocksResult = await CreateAssemblyBlocksAsync(effectiveComposition, org, user, cancellationToken);
            if (!blocksResult.Successful)
            {
                return blocksResult.ToInvokeResult<VideoAssemblyPreparationResult>();
            }

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY BLOCK RESOLUTION COMPLETED] CompositionId={composition.Id}, BlockCount={blocksResult.Result.Count}");

            var backgroundAudioSourceResult = await ResolveOptionalAssemblySourceAsync(
                effectiveComposition, null, effectiveComposition.BackgroundAudioMediaResource,
                "composition background audio",
                org,
                user,
                cancellationToken);

            if (!backgroundAudioSourceResult.Successful)
            {
                return backgroundAudioSourceResult.ToInvokeResult<VideoAssemblyPreparationResult>();
            }

            var requestId = String.IsNullOrWhiteSpace(composition.AssemblyState?.RequestId) ? Guid.NewGuid().ToId().Value : composition.AssemblyState.RequestId;
            var attemptId = Guid.NewGuid().ToId().Value;
            var operationId = _operationJournal == null ? null : attemptId;
            var request = new VideoAssemblyRequest
            {
                EngineeringOperationId = operationId,
                RequestId = requestId,
                AttemptId = attemptId,
                ProductionId = composition.Id,
                OrganizationId = org.Id,
                OutputWidth = effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Portrait9x16 ? 1080
                    : effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Portrait4x5 || effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Square1x1 ? 1080
                    : effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Landscape5x4 ? 1350 : 1920,
                OutputHeight = effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Portrait9x16 ? 1920
                    : effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Portrait4x5 ? 1350
                    : effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Square1x1 ? 1080
                    : effectiveComposition.AspectRatio?.Value == VideoProductionAspectRatio.Landscape5x4 ? 1080 : 1080,
                BackgroundAudio = backgroundAudioSourceResult.Result == null
                    ? null
                    : new VideoAssemblyAudio
                    {
                        Source = backgroundAudioSourceResult.Result,
                        Volume = effectiveComposition.BackgroundAudioVolume,
                        FadeInSeconds = effectiveComposition.BackgroundAudioFadeInSeconds,
                        FadeOutSeconds = effectiveComposition.BackgroundAudioFadeOutSeconds,
                        Loop = effectiveComposition.LoopBackgroundAudio
                    },
                Blocks = blocksResult.Result,
                ExecutionOptions = new VideoAssemblyExecutionOptions
                {
                    UploadToObjectStorage = false,
                    GenerateThumbnail = false,
                    UploadToVimeo = false,
                    SendCallbacks = false
                }
            };

            // Check the complete resolved content before changing status or creating outputs.
            // Validate a copy with reference markers cleared so model rules inspect template content.
            var validationComposition = JsonConvert.DeserializeObject<VideoComposition>(JsonConvert.SerializeObject(effectiveComposition));
            foreach (var block in validationComposition.Blocks)
            {
                block.MediaResource = ResolveSlideSource(effectiveComposition, block);
                block.SourceBlockTemplate = null;
                block.CompositionLabels = (block.CompositionLabels ?? new List<VideoCompositionTextLabel>()).Where(label => label != null).ToList();
                foreach (var label in block.CompositionLabels)
                    label.Text = ResolveCompositionLabelText(effectiveComposition, label);
                foreach (var image in block.OverlayImages ?? new List<VideoCompositionBlockImage>())
                {
                    image.MediaResource = effectiveComposition.ResolveOverlayImage(image);
                    image.UseCompositionImage = false;
                }
            }
            var validationResult = new InvokeResult<VideoAssemblyPreparationResult>();
            validationComposition.Validate(validationResult);
            foreach (var error in VideoAssemblyRequestValidation.Validate(request))
                validationResult.AddUserError(error);
            if (!validationResult.Successful)
                return validationResult;

            // Keep the resolved background in the worker request, not as an authored
            // override on the saved presenter. A cleared override must inherit again.
            var effectiveInputHash = effectiveComposition.CalculateCurrentInputSha256();
            foreach (var block in effectiveComposition.Blocks.Where(b => b.Type == VideoCompositionBlockType.Video && b.Role == VideoCompositionBlockRole.Content &&
                !TrexelVideoCompositionTemplateRefresh.AppliesTo(composition) && !capabilityRefresh))
            {
                var original = composition.Blocks.FirstOrDefault(b => b.Id == block.Id);
                if (original == null) continue;
                block.BackgroundMediaResource = original.BackgroundMediaResource;
                block.BackgroundAudioMediaResource = original.BackgroundAudioMediaResource;
                block.BackgroundAudioVolume = original.BackgroundAudioVolume;
                block.BackgroundAudioFadeInSeconds = original.BackgroundAudioFadeInSeconds;
                block.BackgroundAudioFadeOutSeconds = original.BackgroundAudioFadeOutSeconds;
                block.LoopBackgroundAudio = original.LoopBackgroundAudio;
            }

            if (TrexelVideoCompositionTemplateRefresh.AppliesTo(composition))
            {
                // Store the effective master layout too, so the composition editor and
                // assembly output describe the same current scenes and placeholders.
                // The presenter media is retained by TrexelVideoCompositionTemplateRefresh.
                composition.Blocks = effectiveComposition.Blocks;
                composition.DefaultLocale = effectiveComposition.DefaultLocale;
                composition.AspectRatio = effectiveComposition.AspectRatio;
                composition.OutputMediaLibrary = effectiveComposition.OutputMediaLibrary;
                composition.BackgroundMediaResource = effectiveComposition.BackgroundMediaResource;
                composition.BackgroundAudioMediaResource = effectiveComposition.BackgroundAudioMediaResource;
                composition.BackgroundAudioVolume = effectiveComposition.BackgroundAudioVolume;
                composition.BackgroundAudioFadeInSeconds = effectiveComposition.BackgroundAudioFadeInSeconds;
                composition.BackgroundAudioFadeOutSeconds = effectiveComposition.BackgroundAudioFadeOutSeconds;
                composition.LoopBackgroundAudio = effectiveComposition.LoopBackgroundAudio;
                composition.SourceCompositionTemplateVersion = effectiveComposition.SourceCompositionTemplateVersion;
                composition.VideoDisclosurePolicyVersion = effectiveComposition.VideoDisclosurePolicyVersion;
            }

            if (capabilityRefresh)
            {
                composition.Blocks = effectiveComposition.Blocks;
                composition.DefaultLocale = effectiveComposition.DefaultLocale;
                composition.AspectRatio = effectiveComposition.AspectRatio;
                composition.OutputMediaLibrary = effectiveComposition.OutputMediaLibrary;
                composition.BackgroundMediaResource = effectiveComposition.BackgroundMediaResource;
                composition.BackgroundAudioMediaResource = effectiveComposition.BackgroundAudioMediaResource;
                composition.BackgroundAudioVolume = effectiveComposition.BackgroundAudioVolume;
                composition.BackgroundAudioFadeInSeconds = effectiveComposition.BackgroundAudioFadeInSeconds;
                composition.BackgroundAudioFadeOutSeconds = effectiveComposition.BackgroundAudioFadeOutSeconds;
                composition.LoopBackgroundAudio = effectiveComposition.LoopBackgroundAudio;
                composition.SourceCompositionTemplate = effectiveComposition.SourceCompositionTemplate;
                composition.SourceCompositionTemplateVersion = effectiveComposition.SourceCompositionTemplateVersion;
                composition.SourceContentSha256 = effectiveComposition.SourceContentSha256;
                composition.SourcePresenterTitle = effectiveComposition.SourcePresenterTitle;
                composition.SourcePresenterSubtitle = effectiveComposition.SourcePresenterSubtitle;
                composition.IsReady = effectiveComposition.IsReady;
            }
            if (refreshedSlides) composition.Blocks = effectiveComposition.Blocks;
            foreach (var block in composition.Blocks) TrexelVideoCompositionTemplateRefresh.RemoveLegacyDisclosureLabels(block);
            composition.VideoDisclosurePolicyVersion = null;
            composition.TemplateValues = effectiveComposition.TemplateValues;
            composition.TemplateFields = effectiveComposition.TemplateFields;
            composition.CurrentInputSha256 = effectiveInputHash;
            composition.ExecutionInputSha256 = composition.CurrentInputSha256;
            composition.CaptureAssemblyTemplate();
            composition.SetStatus(VideoCompositionStatus.Preparing);
            composition.AssemblyState = composition.AssemblyState ?? new VideoCompositionAssemblyState();
            composition.AssemblyState.Stage = VideoCompositionAssemblyStage.Queued;
            composition.AssemblyState.PercentComplete = 1;
            composition.AssemblyState.Message = "Resolving video composition media sources.";
            composition.AssemblyState.LastUpdatedUtc = UtcTimestamp.Now;
            composition.ErrorMessage = null;

            await _videoCompositionRepo.UpdateVideoCompositionAsync(composition);

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY OUTPUT MEDIA PREPARING] CompositionId={composition.Id}, ExistingMediaResourceId={composition.OutputMediaResource?.Id}");
            var outputMediaResource = await GetOrCreateOutputMediaResourceAsync(composition, org, user);
            if (outputMediaResource == null)
            {
                return await ApplyPreparationFailureAsync(composition, "Could not create the output media resource.");
            }

            if (composition.OutputMediaLibrary != null && !String.IsNullOrWhiteSpace(composition.OutputMediaLibrary.Id))
            {
                outputMediaResource.MediaLibrary = composition.OutputMediaLibrary;
            }
            else if (outputMediaResource.MediaLibrary == null)
            {
                var createLibraryResult = await GetOrCreateRawVideoLibraryAsync("publishedvideo", org, user);
                if (!createLibraryResult.Successful)
                {
                    return createLibraryResult.ToInvokeResult<VideoAssemblyPreparationResult>();
                }

                outputMediaResource.MediaLibrary = createLibraryResult.Result.ToEntityHeader();
                composition.OutputMediaLibrary = outputMediaResource.MediaLibrary;
            }

            string productionCode;
            do
            {
                productionCode = "AT-" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant();
            } while (await _videoCompositionRepo.ProductionCodeInUseAsync(productionCode, org.Id));
            request.ProductionCode = productionCode;
            var pendingRevision = PreparePendingRevision(outputMediaResource, user);
            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY VIDEO DESTINATION CREATING] CompositionId={composition.Id}, MediaResourceId={outputMediaResource.Id}, StorageReferenceName={pendingRevision.StorageReferenceName}");
            var videoDestinationResult = await _videoProcessorStorageUrlService.CreateWriteDestinationAsync(org.Id, pendingRevision.StorageReferenceName, "video/mp4", VideoProcessorStorageUrlScope.Internal, cancellationToken);
            if (!videoDestinationResult.Successful)
            {
                return await ApplyPreparationFailureAsync(composition, videoDestinationResult.Errors[0].Message);
            }

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY THUMBNAIL DESTINATION CREATING] CompositionId={composition.Id}, MediaResourceId={outputMediaResource.Id}, StorageReferenceName={pendingRevision.ThumbnailStorageReferenceName}");
            var thumbnailDestinationResult = await _videoProcessorStorageUrlService.CreateWriteDestinationAsync(org.Id, pendingRevision.ThumbnailStorageReferenceName, "image/jpeg", VideoProcessorStorageUrlScope.Internal, cancellationToken);
            if (!thumbnailDestinationResult.Successful)
            {
                return await ApplyPreparationFailureAsync(composition, thumbnailDestinationResult.Errors[0].Message);
            }

            outputMediaResource.ExternalUrl = videoDestinationResult.Result.BlobUrl;
            outputMediaResource.StorageReferenceName = videoDestinationResult.Result.StorageReferenceName;
            outputMediaResource.ThumbnailUrl = thumbnailDestinationResult.Result.BlobUrl;
            outputMediaResource.ThumbnailStorageReferenceName = thumbnailDestinationResult.Result.StorageReferenceName;

            if (composition.OutputMediaResource == null || String.IsNullOrWhiteSpace(composition.OutputMediaResource.Id))
            {
                var addResult = await _mediaServicesManager.AddMediaResourceRecordAsync(outputMediaResource, org, user);
                if (!addResult.Successful)
                {
                    return await ApplyPreparationFailureAsync(composition, addResult.Errors[0].Message);
                }

                composition.OutputMediaResource = outputMediaResource.ToEntityHeader();
            }
            else
            {
                var updateResult = await _mediaServicesManager.UpdateMediaResourceRecordAsync(outputMediaResource, org, user);
                if (!updateResult.Successful)
                {
                    return await ApplyPreparationFailureAsync(composition, updateResult.Errors[0].Message);
                }
            }

            var callbackAccessToken = CreateCallbackAccessToken();
            var callbackRegistration = new VideoProcessorCallbackRegistration
            {
                PartitionKey = requestId,
                RowKey = attemptId,
                EngineeringOperationId = operationId,
                OrganizationId = org.Id,
                JobType = VideoProcessorJobType.VideoAssembly.ToString(),
                RequestId = requestId,
                AttemptId = attemptId,
                ProductionId = composition.Id,
                MediaResourceId = outputMediaResource.Id,
                AccessTokenSha256 = ComputeSha256(callbackAccessToken),
                CreatedUtc = DateTime.UtcNow.ToString("o"),
                ExpiresUtc = DateTime.UtcNow.AddMinutes(90).ToString("o"),
                LastSequence = -1,
                IsCompleted = false
            };

            request.VideoDestination = new VideoMediaImportDestination
            {
                MediaResourceId = outputMediaResource.Id,
                UploadUrl = videoDestinationResult.Result.UploadUrl,
                StorageReferenceName = pendingRevision.StorageReferenceName,
                FileName = pendingRevision.FileName,
                ContentType = "video/mp4"
            };
            request.Callback = new VideoAssemblyCallbackSettings
            {
                Path = "/api/media/webhooks/video-assembly",
                AccessToken = callbackAccessToken
            };
            request.Thumbnail = new VideoMediaImportThumbnail
            {
                Enabled = true,
                TimeSeconds = thumbnailTimeSeconds,
                Destination = new VideoMediaImportDestination
                {
                    MediaResourceId = outputMediaResource.Id,
                    UploadUrl = thumbnailDestinationResult.Result.UploadUrl,
                    StorageReferenceName = pendingRevision.ThumbnailStorageReferenceName,
                    FileName = CreateThumbnailFileName(pendingRevision, outputMediaResource.Id),
                    ContentType = "image/jpeg"
                }
            };
            request.ExecutionOptions = new VideoAssemblyExecutionOptions
            {
                UploadToObjectStorage = true,
                GenerateThumbnail = true,
                UploadToVimeo = false,
                SendCallbacks = true
            };

            var requestErrors = VideoAssemblyRequestValidation.Validate(request);
            if (requestErrors.Count > 0)
            {
                await ApplyPreparationFailureAsync(composition, String.Join(" | ", requestErrors));
                var failure = new InvokeResult<VideoAssemblyPreparationResult>();
                foreach (var error in requestErrors)
                    failure.AddUserError(error);
                return failure;
            }

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY CALLBACK REGISTERING] CompositionId={composition.Id}, MediaResourceId={outputMediaResource.Id}, RequestId={requestId}, AttemptId={attemptId}, ExpiresUtc={callbackRegistration.ExpiresUtc}");
            await _videoProcessorCallbackRegistrationStore.AddAsync(callbackRegistration, cancellationToken);
            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY CALLBACK REGISTERED] CompositionId={composition.Id}, RequestId={requestId}, AttemptId={attemptId}");

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY REQUEST STORING] CompositionId={composition.Id}, MediaResourceId={outputMediaResource.Id}, RequestId={requestId}, AttemptId={attemptId}, JobType={request.JobType}");
            var storedRequestResult = await _videoProcessorRequestStore.SaveAsync(org.Id, request.JobType.ToString(), requestId, attemptId, request, cancellationToken);
            if (!storedRequestResult.Successful)
            {
                await _videoProcessorCallbackRegistrationStore.DeleteAsync(requestId, attemptId, cancellationToken);
                return await ApplyPreparationFailureAsync(composition, storedRequestResult.Errors[0].Message);
            }

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY REQUEST STORED] CompositionId={composition.Id}, RequestId={requestId}, AttemptId={attemptId}, StorageReferenceName={storedRequestResult.Result.StorageReferenceName}");

            composition.AssemblyRequestStorageReferenceName = storedRequestResult.Result.StorageReferenceName;
            composition.AssemblyRequestBlobUrl = storedRequestResult.Result.BlobUrl;
            composition.AssemblyRequestUrl = storedRequestResult.Result.RequestUrl;
            composition.AssemblyState = new VideoCompositionAssemblyState();
            composition.AssemblyState.EngineeringOperationId = operationId;
            composition.AssemblyState.RequestId = requestId;
            composition.AssemblyState.AttemptId = attemptId;
            await StartOperationAsync(composition, org.Id, requestId, attemptId, operationId, "assemble", outputMediaResource.Id, cancellationToken, pendingRevision.Id, snapshots, productionCode);
            composition.AssemblyState.ContractVersion = request.Version;
            composition.AssemblyState.Stage = VideoCompositionAssemblyStage.Queued;
            composition.AssemblyState.PercentComplete = 5;
            composition.AssemblyState.Message = "Video assembly request prepared and ready for launch.";
            composition.AssemblyState.LastUpdatedUtc = UtcTimestamp.Now;
            composition.SetStatus(VideoCompositionStatus.Queued);
            composition.SubmittedUtc = UtcTimestamp.Now;
            composition.ErrorMessage = null;

            await _videoCompositionRepo.UpdateVideoCompositionAsync(composition);
            await PublishVideoCompositionUpdatedAsync(composition);

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY PROCESSOR LAUNCH STARTED] CompositionId={composition.Id}, RequestId={requestId}, AttemptId={attemptId}, JobType={request.JobType}, Environment={_appConfig.Environment}");

            if (_appConfig.Environment == Environments.LocalDevelopment || _appConfig.Environment == Environments.Local)
            {
                composition.AssemblyLaunchProvider = "local-manual";
                composition.AssemblyLaunchId = Guid.Empty.ToString().ToLower();
                composition.AssemblyLaunchNamespace = "local";
                composition.AssemblyLaunchJobName = "local";
                composition.AssemblyLaunchedUtc = UtcTimestamp.Now;
                composition.AssemblyState.Message = "Video assembly request prepared for local manual execution.";

                _adminLogger.Trace($"{this.Tag()} [ASSEMBLY MANUAL LAUNCH] CompositionId={composition.Id}, RequestId={requestId}, AttemptId={attemptId}, RequestUrl='{storedRequestResult.Result.RequestUrl}'");
            }
            else
            {
                var launchResult = await _videoProcessorLauncher.LaunchAsync(new VideoProcessorLaunchRequest
                {
                    JobType = request.JobType,
                    ProductionId = composition.Id,
                    RequestId = requestId,
                    AttemptId = attemptId,
                    RequestUrl = storedRequestResult.Result.RequestUrl
                }, cancellationToken);

                if (!launchResult.Successful)
                {
                    var launchError = String.Join(" | ", launchResult.Errors.Select(error =>
                        String.IsNullOrWhiteSpace(error.Details) ? error.Message : $"{error.Message} Details={error.Details}"));
                    _adminLogger.Trace($"{this.Tag()} [ASSEMBLY PROCESSOR LAUNCH FAILED] CompositionId={composition.Id}, RequestId={requestId}, AttemptId={attemptId}, Error={launchError}");
                    if (operationId != null)
                    {
                        var attempt = composition.AssemblyHistory.First(item => item.EngineeringOperationId == operationId);
                        attempt.Outcome = "failed";
                        attempt.CompletedUtc = UtcTimestamp.Now.Value;
                        await _operationJournal.FailDispatchAsync(org.Id, operationId, launchError, cancellationToken);
                    }
                    var failure = await ApplyPreparationFailureAsync(composition, launchError);
                    return failure;
                }

                composition.AssemblyLaunchProvider = launchResult.Result.Provider;
                composition.AssemblyLaunchId = launchResult.Result.LaunchId;
                composition.AssemblyLaunchNamespace = launchResult.Result.Namespace;
                composition.AssemblyLaunchJobName = launchResult.Result.JobName;
                composition.AssemblyLaunchedUtc = launchResult.Result.LaunchedUtc;
                composition.AssemblyState.Message = "Video assembly processor launched.";

                _adminLogger.Trace($"{this.Tag()} [ASSEMBLY PROCESSOR LAUNCHED] CompositionId={composition.Id}, RequestId={requestId}, AttemptId={attemptId}, Provider={launchResult.Result.Provider}, Namespace={launchResult.Result.Namespace}, JobName={launchResult.Result.JobName}, LaunchId={launchResult.Result.LaunchId}");
            }

            composition.AssemblyState.LastUpdatedUtc = UtcTimestamp.Now;
            await _videoCompositionRepo.UpdateVideoCompositionAsync(composition);
            await PublishVideoCompositionUpdatedAsync(composition);

            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY PREPARE COMPLETED] CompositionId={composition.Id}, MediaResourceId={outputMediaResource.Id}, RequestId={requestId}, AttemptId={attemptId}, LaunchProvider={composition.AssemblyLaunchProvider}");

            return InvokeResult<VideoAssemblyPreparationResult>.Create(new VideoAssemblyPreparationResult
            {
                Composition = composition,
                OutputMediaResource = outputMediaResource,
                Request = request,
                RequestStorageReferenceName = storedRequestResult.Result.StorageReferenceName,
                RequestBlobUrl = storedRequestResult.Result.BlobUrl,
                RequestUrl = storedRequestResult.Result.RequestUrl
            });
        }

        private async Task<InvokeResult<MediaLibrary>> GetOrCreateRawVideoLibraryAsync(string libraryKey, EntityHeader org, EntityHeader user)
        {

            var existingLibrary = await _mediaLibraryRepo.GetMediaLibraryByKeyAsync(org.Id, libraryKey);
            if (existingLibrary != null)
            {
                return InvokeResult<MediaLibrary>.Create(existingLibrary);
            }

            var lockKey = $"media-library:create:{org.Id}:{libraryKey}";
            var lockToken = Guid.NewGuid().ToId().Value;
            var lockAcquired = await _cacheProvider.AttemptAcquireLockAsync(lockKey, lockToken, TimeSpan.FromSeconds(15));

            if (!lockAcquired)
            {
                await Task.Delay(250);

                existingLibrary = await _mediaLibraryRepo.GetMediaLibraryByKeyAsync(org.Id, libraryKey);
                if (existingLibrary != null)
                {
                    return InvokeResult<MediaLibrary>.Create(existingLibrary);
                }

                return InvokeResult<MediaLibrary>.FromError("The video clips media library is currently being created. Please retry.");
            }

            try
            {
                existingLibrary = await _mediaLibraryRepo.GetMediaLibraryByKeyAsync(org.Id, libraryKey);
                if (existingLibrary != null)
                {
                    return InvokeResult<MediaLibrary>.Create(existingLibrary);
                }

                var now = UtcTimestamp.Now;
                var library = new MediaLibrary
                {
                    Id = Guid.NewGuid().ToId(),
                    Key = libraryKey,
                    Name = libraryKey == "rawvideo" ? "Video Clips" : "Published Video",
                    Description = libraryKey == "rawvideo" ? "Reusable raw video clips available for video compositions." : "Published and Produced Video",
                    OwnerOrganization = org,
                    CreatedBy = user,
                    LastUpdatedBy = user,
                    CreationDate = now,
                    LastUpdatedDate = now
                };

                await _mediaLibraryRepo.AddMediaLibraryAsync(library);
                return InvokeResult<MediaLibrary>.Create(library);
            }
            finally
            {
                await _cacheProvider.ReleaseLockAsync(lockKey, lockToken);
            }
        }

        public async Task<InvokeResult<VideoAssemblyPreparationResult>> PrepareVimeoPublishRequestAsync(string compositionId, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default)
        {
            _adminLogger.Trace($"{this.Tag()} [VIMEO PUBLISH PREPARE STARTED] CompositionId={compositionId}, OrgId={org?.Id}, Environment={_appConfig.Environment}");

            if (String.IsNullOrWhiteSpace(compositionId)) return InvokeResult<VideoAssemblyPreparationResult>.FromError("Video composition ID is required.");
            if (org == null || String.IsNullOrWhiteSpace(org.Id)) return InvokeResult<VideoAssemblyPreparationResult>.FromError("An organization is required.");

            var composition = await _videoCompositionRepo.GetVideoCompositionAsync(compositionId);
            if (composition == null) return InvokeResult<VideoAssemblyPreparationResult>.FromError($"Could not find video composition '{compositionId}'.");
            if (composition.OwnerOrganization == null || !String.Equals(composition.OwnerOrganization.Id, org.Id, StringComparison.OrdinalIgnoreCase)) return InvokeResult<VideoAssemblyPreparationResult>.FromError("The video composition does not belong to the active organization.");
            if (composition.Status?.Value == VideoCompositionStatus.ProcessingAtVimeo)
                return InvokeResult<VideoAssemblyPreparationResult>.FromError("Vimeo publishing is already in progress for this composition. Refresh its status before submitting another publication.");
            if (composition.Status?.Value != VideoCompositionStatus.Failed &&
                composition.Status?.Value != VideoCompositionStatus.Cancelled &&
                composition.Status?.Value != VideoCompositionStatus.Completed) return InvokeResult<VideoAssemblyPreparationResult>.FromError("The video composition must be completed before it can be published to Vimeo.");
            if (composition.OutputMediaResource == null || String.IsNullOrWhiteSpace(composition.OutputMediaResource.Id)) return InvokeResult<VideoAssemblyPreparationResult>.FromError("The video composition does not have an object storage output media resource.");

            cancellationToken.ThrowIfCancellationRequested();

            var azureMediaResource = await _mediaServicesManager.GetMediaResourceRecordAsync(composition.OutputMediaResource.Id, org, user);
            if (azureMediaResource == null) return InvokeResult<VideoAssemblyPreparationResult>.FromError($"Could not find object storage output media resource '{composition.OutputMediaResource.Id}'.");
            if (azureMediaResource.Status?.Value != MediaResourceStatus.Ready) return InvokeResult<VideoAssemblyPreparationResult>.FromError("The object storage output media resource is not ready for Vimeo publishing.");

            var sourceResult = await _mediaSourceResolver.ResolveAsync(azureMediaResource, org.Id, cancellationToken);
            if (!sourceResult.Successful) return sourceResult.ToInvokeResult<VideoAssemblyPreparationResult>();

            var publishedVideoSource = sourceResult.Result;

            publishedVideoSource.ContentType = !String.IsNullOrWhiteSpace(azureMediaResource.MimeType)
                ? azureMediaResource.MimeType
                : "video/mp4";

            MediaResource publishedMediaResource;
            if (composition.PublishedVideoMediaResource != null && !String.IsNullOrWhiteSpace(composition.PublishedVideoMediaResource.Id))
            {
                publishedMediaResource = await _mediaServicesManager.GetMediaResourceRecordAsync(composition.PublishedVideoMediaResource.Id, org, user);
                if (publishedMediaResource == null) return InvokeResult<VideoAssemblyPreparationResult>.FromError($"Could not find Vimeo media resource '{composition.PublishedVideoMediaResource.Id}'.");
            }
            else
            {
                var now = UtcTimestamp.Now;
                publishedMediaResource = new MediaResource
                {
                    Id = Guid.NewGuid().ToId(),
                    Name = String.IsNullOrWhiteSpace(composition.Name) ? "Published Vimeo Video" : composition.Name,
                    Key = $"vimeovideo{DateTime.UtcNow.Ticks}",
                    Description = composition.Description,
                    FileName = String.IsNullOrWhiteSpace(azureMediaResource.FileName)
                                ? $"{composition.Id}.mp4"
                                : Path.HasExtension(azureMediaResource.FileName)
                                    ? azureMediaResource.FileName
                                    : $"{azureMediaResource.FileName}.mp4",
                    IsFileUpload = false,
                    MimeType = "video/mp4",
                    ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Video),
                    Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Pending),
                    ExternalUrl = "TBD",
                    OwnerOrganization = org,
                    CreatedBy = user,
                    LastUpdatedBy = user,
                    CreationDate = now,
                    LastUpdatedDate = now,
                    SourceEntityType = nameof(MediaResource),
                    SourceEntity = azureMediaResource.ToEntityHeader()
                };

                var addResult = await _mediaServicesManager.AddMediaResourceRecordAsync(publishedMediaResource, org, user);
                if (!addResult.Successful) return addResult.ToInvokeResult<VideoAssemblyPreparationResult>();

                composition.PublishedVideoMediaResource = publishedMediaResource.ToEntityHeader();
            }

            if (publishedMediaResource.MediaLibrary == null)
            {
                var createLibraryResult = await GetOrCreateRawVideoLibraryAsync("publishedvideo", org, user);
                if(!createLibraryResult.Successful)
                {
                    return createLibraryResult.ToInvokeResult<VideoAssemblyPreparationResult>();
                }

                publishedMediaResource.MediaLibrary = createLibraryResult.Result.ToEntityHeader();
            }
            publishedMediaResource.Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Pending);
            publishedMediaResource.LastUpdatedDate = UtcTimestamp.Now;
            publishedMediaResource.LastUpdatedBy = user;

            var updatePublishedResult = await _mediaServicesManager.UpdateMediaResourceRecordAsync(publishedMediaResource, org, user);
            if (!updatePublishedResult.Successful) return updatePublishedResult.ToInvokeResult<VideoAssemblyPreparationResult>();

            var requestId = Guid.NewGuid().ToId().Value;
            var attemptId = Guid.NewGuid().ToId().Value;
            var operationId = _operationJournal == null ? null : attemptId;
            var callbackAccessToken = CreateCallbackAccessToken();
            var callbackRegistration = new VideoProcessorCallbackRegistration
            {
                PartitionKey = requestId,
                RowKey = attemptId,
                EngineeringOperationId = operationId,
                OrganizationId = org.Id,
                JobType = VideoProcessorJobType.VideoAssembly.ToString(),
                RequestId = requestId,
                AttemptId = attemptId,
                ProductionId = composition.Id,
                MediaResourceId = publishedMediaResource.Id,
                AccessTokenSha256 = ComputeSha256(callbackAccessToken),
                CreatedUtc = DateTime.UtcNow.ToString("o"),
                ExpiresUtc = DateTime.UtcNow.AddMinutes(90).ToString("o"),
                LastSequence = -1,
                IsCompleted = false
            };

            await _videoProcessorCallbackRegistrationStore.AddAsync(callbackRegistration, cancellationToken);

            var request = new VideoAssemblyRequest
            {
                EngineeringOperationId = operationId,
                RequestId = requestId,
                AttemptId = attemptId,
                ProductionId = composition.Id,
                OrganizationId = org.Id,
                PublishedVideoSource = publishedVideoSource,
                VimeoUpload = new VideoAssemblyVimeoUpload
                {
                    MediaResourceId = publishedMediaResource.Id,
                    SessionRequestUrl = "/api/media/videocomposition/vimeo/session",
                    SessionAccessToken = callbackAccessToken
                },
                Callback = new VideoAssemblyCallbackSettings
                {
                    Path = "/api/media/webhooks/video-assembly",
                    AccessToken = callbackAccessToken
                },
                ExecutionOptions = new VideoAssemblyExecutionOptions
                {
                    Operation = VideoAssemblyOperation.Publish,
                    UploadToObjectStorage = false,
                    GenerateThumbnail = false,
                    UploadToVimeo = true,
                    SendCallbacks = true
                }
            };

            var storedRequestResult = await _videoProcessorRequestStore.SaveAsync(org.Id, request.JobType.ToString(), requestId, attemptId, request, cancellationToken);
            if (!storedRequestResult.Successful)
            {
                await _videoProcessorCallbackRegistrationStore.DeleteAsync(requestId, attemptId, cancellationToken);
                return storedRequestResult.ToInvokeResult<VideoAssemblyPreparationResult>();
            }

            composition.AssemblyRequestStorageReferenceName = storedRequestResult.Result.StorageReferenceName;
            composition.AssemblyRequestBlobUrl = storedRequestResult.Result.BlobUrl;
            composition.AssemblyRequestUrl = storedRequestResult.Result.RequestUrl;
            composition.AssemblyState = composition.AssemblyState ?? new VideoCompositionAssemblyState();
            composition.AssemblyState = new VideoCompositionAssemblyState();
            composition.AssemblyState.EngineeringOperationId = operationId;
            composition.AssemblyState.RequestId = requestId;
            composition.AssemblyState.AttemptId = attemptId;
            composition.CapturePublicationTemplate();
            await StartOperationAsync(composition, org.Id, requestId, attemptId, operationId, "publish", publishedMediaResource.Id, cancellationToken);
            composition.AssemblyState.ContractVersion = request.Version;
            composition.AssemblyState.Stage = VideoCompositionAssemblyStage.Queued;
            composition.AssemblyState.PercentComplete = 5;
            composition.AssemblyState.Message = "Vimeo publishing request prepared and ready for launch.";
            composition.AssemblyState.LastUpdatedUtc = UtcTimestamp.Now;
            composition.SetStatus(VideoCompositionStatus.ProcessingAtVimeo);
            composition.ErrorMessage = null;

            await _videoCompositionRepo.UpdateVideoCompositionAsync(composition);
            await PublishVideoCompositionUpdatedAsync(composition);

            if (_appConfig.Environment == Environments.LocalDevelopment || _appConfig.Environment == Environments.Local)
            {
                composition.AssemblyLaunchProvider = "local-manual";
                composition.AssemblyLaunchId = Guid.Empty.ToString().ToLower();
                composition.AssemblyLaunchNamespace = "local";
                composition.AssemblyLaunchJobName = "local-vimeo-publish";
                composition.AssemblyLaunchedUtc = UtcTimestamp.Now;
                composition.AssemblyState.Message = "Vimeo publishing request prepared for local manual execution.";
                _adminLogger.Trace($"{this.Tag()} [VIMEO PUBLISH MANUAL LAUNCH] CompositionId={composition.Id}, RequestId={requestId}, AttemptId={attemptId}, RequestUrl='{storedRequestResult.Result.RequestUrl}'");
            }
            else
            {
                var launchResult = await _videoProcessorLauncher.LaunchAsync(new VideoProcessorLaunchRequest
                {
                    EngineeringOperationId = operationId,
                    JobType = request.JobType,
                    IsPublication = true,
                    ProductionId = composition.Id,
                    RequestId = requestId,
                    AttemptId = attemptId,
                    RequestUrl = storedRequestResult.Result.RequestUrl
                }, cancellationToken);

                if (!launchResult.Successful)
                {
                    var launchError = String.Join(" | ", launchResult.Errors.Select(error => error.Message));
                    if (operationId != null)
                    {
                        var attempt = composition.AssemblyHistory.First(item => item.EngineeringOperationId == operationId);
                        attempt.Outcome = "failed";
                        attempt.CompletedUtc = UtcTimestamp.Now.Value;
                        await _operationJournal.FailDispatchAsync(org.Id, operationId, launchError, cancellationToken);
                    }
                    var failure = await ApplyPreparationFailureAsync(composition, launchError);
                    return failure;
                }

                composition.AssemblyLaunchProvider = launchResult.Result.Provider;
                composition.AssemblyLaunchId = launchResult.Result.LaunchId;
                composition.AssemblyLaunchNamespace = launchResult.Result.Namespace;
                composition.AssemblyLaunchJobName = launchResult.Result.JobName;
                composition.AssemblyLaunchedUtc = launchResult.Result.LaunchedUtc;
                composition.AssemblyState.Message = "Vimeo publishing processor launched.";
            }

            composition.AssemblyState.LastUpdatedUtc = UtcTimestamp.Now;
            await _videoCompositionRepo.UpdateVideoCompositionAsync(composition);
            await PublishVideoCompositionUpdatedAsync(composition);

            _adminLogger.Trace($"{this.Tag()} [VIMEO PUBLISH PREPARE COMPLETED] CompositionId={composition.Id}, StorageMediaResourceId={azureMediaResource.Id}, VimeoMediaResourceId={publishedMediaResource.Id}, RequestId={requestId}, AttemptId={attemptId}");

            return InvokeResult<VideoAssemblyPreparationResult>.Create(new VideoAssemblyPreparationResult
            {
                Composition = composition,
                OutputMediaResource = publishedMediaResource,
                Request = request,
                RequestStorageReferenceName = storedRequestResult.Result.StorageReferenceName,
                RequestBlobUrl = storedRequestResult.Result.BlobUrl,
                RequestUrl = storedRequestResult.Result.RequestUrl
            });
        }

        public async Task<InvokeResult<VideoAssemblyVimeoSessionResponse>> CreateVimeoUploadSessionAsync(VideoAssemblyVimeoSessionRequest request, string accessToken, CancellationToken cancellationToken = default)
        {
            if (request == null) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("A Vimeo upload session request is required.");
            if (String.IsNullOrWhiteSpace(request.RequestId)) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("RequestId is required.");
            if (String.IsNullOrWhiteSpace(request.AttemptId)) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("AttemptId is required.");
            if (String.IsNullOrWhiteSpace(request.ProductionId)) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("ProductionId is required.");
            if (request.OutputSizeBytes <= 0) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("The Vimeo upload size must be greater than zero.");

            var registration = await _videoProcessorCallbackRegistrationStore.GetAsync(request.RequestId, request.AttemptId, cancellationToken);
            if (registration == null) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError($"Could not find processor registration for request '{request.RequestId}' attempt '{request.AttemptId}'.");
            if (!IsAccessTokenValid(accessToken, registration.AccessTokenSha256)) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("The Vimeo upload session bearer token is invalid.");
            if (!String.Equals(registration.ProductionId, request.ProductionId, StringComparison.OrdinalIgnoreCase)) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("The Vimeo upload session production ID does not match the registered composition.");
            if (!DateTime.TryParse(registration.ExpiresUtc, out var expiresUtc) || expiresUtc.ToUniversalTime() <= DateTime.UtcNow) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("The Vimeo upload session registration has expired.");

            var composition = await _videoCompositionRepo.GetVideoCompositionAsync(request.ProductionId);
            if (composition == null) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError($"Could not find video composition '{request.ProductionId}'.");
            if (composition.OwnerOrganization == null || !String.Equals(composition.OwnerOrganization.Id, registration.OrganizationId, StringComparison.OrdinalIgnoreCase)) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("The video composition does not belong to the registered organization.");
            if (composition.PublishedVideoMediaResource == null || !String.Equals(composition.PublishedVideoMediaResource.Id, registration.MediaResourceId, StringComparison.OrdinalIgnoreCase)) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("The registered Vimeo media resource does not match the composition publishing resource.");

            // This operation is authenticated by the short-lived processor token above, not
            // by an interactive user's claims. Resolve the exact registered resource through
            // the internal repository after confirming its tenant ownership, before contacting
            // Vimeo (so an invalid resource cannot leave an orphaned Vimeo upload).
            var publishingResourceResult = await GetRegisteredVimeoPublishingResourceAsync(_mediaServicesRepo, composition, registration);
            if (!publishingResourceResult.Successful)
                return publishingResourceResult.ToInvokeResult<VideoAssemblyVimeoSessionResponse>();
            var publishedMediaResource = publishingResourceResult.Result;

            var organization = await _organizationLoaderRepo.GetOrganizationAsync(registration.OrganizationId);
            if (organization == null) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError($"Could not load organization '{registration.OrganizationId}'.");
            if (!organization.VimeoEnabled) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("Vimeo publishing is not enabled for this organization.");
            if (String.IsNullOrWhiteSpace(organization.VimeoAccessTokenSecretId)) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("The organization does not have a Vimeo access token configured.");

            var user = composition.LastUpdatedBy ?? composition.CreatedBy;
            var tokenResult = await _secureStorage.GetSecretAsync(composition.OwnerOrganization, organization.VimeoAccessTokenSecretId, user);
            if (!tokenResult.Successful) return tokenResult.ToInvokeResult<VideoAssemblyVimeoSessionResponse>();
            if (String.IsNullOrWhiteSpace(tokenResult.Result)) return InvokeResult<VideoAssemblyVimeoSessionResponse>.FromError("The configured Vimeo access token is empty.");

            var privacy = organization.VimeoDefaultPrivacy?.Id;
            if (String.IsNullOrWhiteSpace(privacy)) privacy = Organization.Organization_VimeoUnlisted;

            var uploadResult = await _vimeoVideoService.CreateTusUploadAsync(tokenResult.Result, new VimeoTusUploadRequest
            {
                Name = composition.Name,
                Description = composition.Description,
                Upload = new VimeoTusUploadSource { Size = request.OutputSizeBytes },
                Privacy = new VimeoPrivacySettings { View = privacy }
            }, cancellationToken);

            if (!uploadResult.Successful) return uploadResult.ToInvokeResult<VideoAssemblyVimeoSessionResponse>();

            var videoUri = uploadResult.Result.Uri;
            var videoId = ResolveVimeoVideoId(videoUri);

            // Retain a publication entry for each Vimeo upload, including its full
            // provider link (unlisted Vimeo URLs can include a private hash).
            // The completion callback promotes this pending entry to Ready.
            publishedMediaResource.ExternalAssets = publishedMediaResource.ExternalAssets ?? new List<MediaExternalAsset>();
            if (!publishedMediaResource.ExternalAssets.Any(asset =>
                asset.Provider?.Value == MediaExternalAssetProvider.Vimeo &&
                asset.Purpose?.Value == MediaExternalAssetPurpose.Publication &&
                String.Equals(asset.ProviderAssetId, videoId, StringComparison.OrdinalIgnoreCase)))
            {
                publishedMediaResource.ExternalAssets.Add(new MediaExternalAsset
                {
                    Provider = EntityHeader<MediaExternalAssetProvider>.Create(MediaExternalAssetProvider.Vimeo),
                    Purpose = EntityHeader<MediaExternalAssetPurpose>.Create(MediaExternalAssetPurpose.Publication),
                    ProviderAssetId = videoId,
                    ProviderUri = videoUri,
                    ExternalUrl = uploadResult.Result.Link,
                    Status = EntityHeader<MediaExternalAssetStatus>.Create(MediaExternalAssetStatus.Pending),
                    CreatedUtc = UtcTimestamp.Now
                });
                publishedMediaResource.LastUpdatedDate = UtcTimestamp.Now;
                publishedMediaResource.LastUpdatedBy = user;
                await _mediaServicesRepo.UpdateMediaResourceRecordAsync(publishedMediaResource);
            }

            composition.VimeoVideoUri = videoUri;
            composition.VimeoVideoId = videoId;
            // Keep the last successful publication URL until the completion callback.
            composition.SetStatus(VideoCompositionStatus.ProcessingAtVimeo);
            composition.AssemblyState = composition.AssemblyState ?? new VideoCompositionAssemblyState();
            composition.AssemblyState.Stage = VideoCompositionAssemblyStage.UploadingToVimeo;
            composition.AssemblyState.Message = "Uploading approved video to Vimeo.";
            composition.AssemblyState.LastUpdatedUtc = UtcTimestamp.Now;
            composition.ErrorMessage = null;

            if (!String.IsNullOrWhiteSpace(organization.VimeoDefaultFolderUri))
            {
                var folderResult = await _vimeoVideoService.AddVideoToFolderAsync(videoUri, organization.VimeoDefaultFolderUri, tokenResult.Result, cancellationToken);
                if (!folderResult.Successful) return folderResult.ToInvokeResult<VideoAssemblyVimeoSessionResponse>();

                composition.VimeoFolderUri = organization.VimeoDefaultFolderUri;
                composition.VimeoFolderAssignedUtc = UtcTimestamp.Now;
            }

            await _videoCompositionRepo.UpdateVideoCompositionAsync(composition);
            await PublishVideoCompositionUpdatedAsync(composition);

            return InvokeResult<VideoAssemblyVimeoSessionResponse>.Create(new VideoAssemblyVimeoSessionResponse
            {
                UploadUrl = uploadResult.Result.Upload.UploadLink,
                VideoUri = videoUri,
                VideoId = videoId
            });
        }

        // This helper is only used after the job token, registration expiry, request/attempt,
        // production and composition ownership have been validated by the session endpoint.
        // Never use an unscoped repository read as a replacement for ordinary user authorization.
        private static async Task<InvokeResult<MediaResource>> GetRegisteredVimeoPublishingResourceAsync(
            IMediaServicesRepo mediaServicesRepo, VideoComposition composition, VideoProcessorCallbackRegistration registration)
        {
            if (registration == null || String.IsNullOrWhiteSpace(registration.OrganizationId) ||
                composition?.OwnerOrganization?.Id == null ||
                !String.Equals(composition.OwnerOrganization.Id, registration.OrganizationId, StringComparison.OrdinalIgnoreCase))
                return InvokeResult<MediaResource>.FromError("The video composition does not belong to the registered organization.");

            if (String.IsNullOrWhiteSpace(registration.MediaResourceId) ||
                !String.Equals(composition.PublishedVideoMediaResource?.Id, registration.MediaResourceId, StringComparison.OrdinalIgnoreCase))
                return InvokeResult<MediaResource>.FromError("The registered Vimeo media resource does not match the composition publishing resource.");

            var mediaResource = await mediaServicesRepo.GetMediaResourceRecordAsync(registration.MediaResourceId);
            if (mediaResource == null || mediaResource.OwnerOrganization == null ||
                !String.Equals(mediaResource.OwnerOrganization.Id, registration.OrganizationId, StringComparison.OrdinalIgnoreCase))
                return InvokeResult<MediaResource>.FromError("The composition publishing media resource is unavailable or does not belong to the registered organization.");

            return InvokeResult<MediaResource>.Create(mediaResource);
        }

        private async Task<InvokeResult> RefreshTrexelTemplateAsync(VideoComposition composition, EntityHeader org, EntityHeader user)
        {
            if (!TrexelVideoCompositionTemplateRefresh.AppliesTo(composition))
                return InvokeResult.Success;

            if (String.IsNullOrWhiteSpace(composition.SourceCompositionTemplate?.Id))
                return InvokeResult.FromError("Select a standard three-block VideoCompositionTemplate before assembling a Trexel video.");

            var template = await _compositionTemplateManager.GetVideoCompositionTemplateAsync(
                composition.SourceCompositionTemplate.Id, org, user).ConfigureAwait(false);
            var error = TrexelVideoCompositionTemplateRefresh.Apply(composition, template);
            return String.IsNullOrWhiteSpace(error) ? InvokeResult.Success : InvokeResult.FromError(error);
        }

        private static void PreserveCustomBlocks(VideoComposition effective, VideoComposition saved)
        {
            foreach (var custom in saved.Blocks.Where(b => b?.CustomizedFromTemplate?.Id != null && b.SourceBlockTemplate == null))
            {
                var index = effective.Blocks.FindIndex(b => b.Id == custom.Id);
                if (index >= 0)
                    effective.Blocks[index] = JsonConvert.DeserializeObject<VideoCompositionBlock>(JsonConvert.SerializeObject(custom));
            }
        }


        private async Task<InvokeResult> ResolveReferencedBlocksAsync(VideoComposition composition, EntityHeader org, EntityHeader user, CancellationToken cancellationToken, List<AssemblyBlockSnapshot> snapshots)
        {
            var result = new InvokeResult();
            var resolvedBlocks = new List<VideoCompositionBlock>();
            var blocks = composition.Blocks.OrderBy(block => block?.SortOrder ?? 0).ToList();
            for (var index = 0; index < blocks.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var block = blocks[index];
                if (block == null)
                {
                    result.AddUserError($"Blocks[{index}] is required.");
                    continue;
                }
                if (block.SourceBlockTemplate == null || String.IsNullOrWhiteSpace(block.SourceBlockTemplate.Id))
                {
                    resolvedBlocks.Add(block);
                    snapshots.Add(new AssemblyBlockSnapshot { BlockId = block.Id });
                    continue;
                }

                var template = await _blockTemplateManager.GetVideoCompositionBlockTemplateAsync(block.SourceBlockTemplate.Id, org, user);
                if (template == null || template.IsDeleted == true || !template.IsActive || template.Block == null)
                {
                    result.AddUserError($"Blocks[{index}].SourceBlockTemplate value '{block.SourceBlockTemplate.Id}' is unavailable for block '{block.Key}'.");
                    continue;
                }

                var compositionAspectRatio = composition.AspectRatio?.Value ?? VideoProductionAspectRatio.Landscape16x9;
                var blockAspectRatio = template.AspectRatio?.Value ?? VideoProductionAspectRatio.Landscape16x9;
                if (blockAspectRatio != compositionAspectRatio)
                {
                    result.AddUserError($"Blocks[{index}].SourceBlockTemplate '{template.Name}' aspect ratio value {blockAspectRatio} must match composition aspect ratio {compositionAspectRatio}.");
                    continue;
                }

                snapshots.Add(new AssemblyBlockSnapshot
                {
                    BlockId = block.Id, TemplateId = template.Id, TemplateName = template.Name,
                    TemplateRevision = template.Revision.ToString(), TemplateHash = template.Sha256Hex
                });
                var resolved = JsonConvert.DeserializeObject<VideoCompositionBlock>(JsonConvert.SerializeObject(template.Block));
                resolved.Id = block.Id;
                resolved.Key = block.Key;
                resolved.SortOrder = block.SortOrder;
                resolved.SourceBlockTemplate = block.SourceBlockTemplate;
                resolved.Role = block.Role;
                var entityTemplate = TrexelVideoCompositionTemplateRefresh.AppliesTo(composition) ||
                    composition.SourceEntityType == "BusinessCapability";
                if (!entityTemplate && block.AudioMediaResource?.Id != null) resolved.AudioMediaResource = block.AudioMediaResource;
                if (block.Role == VideoCompositionBlockRole.Content || (block.Type == VideoCompositionBlockType.Video &&
                    block.PresenterAutoFit.HasValue && !String.IsNullOrWhiteSpace(block.MediaResource?.Id)))
                {
                    // Keep the assigned presenter recording even when the scene uses a live block template.
                    resolved.MediaResource = block.MediaResource;
                    resolved.MediaResourceFileName = block.MediaResourceFileName;
                    resolved.MediaResourceMimeType = block.MediaResourceMimeType;
                    resolved.ThumbnailUrl = block.ThumbnailUrl;
                    if (block.DurationSeconds.HasValue)
                        resolved.DurationSeconds = block.DurationSeconds;
                    if (block.Type == VideoCompositionBlockType.Video)
                    {
                        if (entityTemplate)
                            TrexelVideoCompositionTemplateRefresh.PreservePresenterRecording(resolved, block);
                        else
                            TrexelVideoCompositionTemplateRefresh.PreservePresenterTimeline(resolved, block);
                    }
                    // A linked block's cached background must never override the current template.
                    resolved.BackgroundMediaResource = template.Block.BackgroundMediaResource;
                }

                if (TrexelVideoCompositionTemplateRefresh.AppliesTo(composition))
                    TrexelVideoCompositionTemplateRefresh.MergeAuthoredLabels(resolved, block);

                resolvedBlocks.Add(resolved);
            }

            if (result.Successful)
                composition.Blocks = resolvedBlocks;
            return result;
        }

        // Image slides render their backing image as the primary source. Video
        // blocks retain the presenter as source and resolve a separate backdrop.
        private static EntityHeader ResolveSlideSource(VideoComposition composition, VideoCompositionBlock block)
        {
            if (block.Type == VideoCompositionBlockType.Video) return block.MediaResource;
            if (!String.IsNullOrWhiteSpace(block.BackgroundMediaResource?.Id)) return block.BackgroundMediaResource;
            return !String.IsNullOrWhiteSpace(block.MediaResource?.Id) ? block.MediaResource : composition.BackgroundMediaResource;
        }

        private static EntityHeader ResolveBlockBackground(VideoComposition composition, VideoCompositionBlock block, MediaResource sourceMedia)
        {
            if (block.Type != VideoCompositionBlockType.Video) return null;
            if (!String.IsNullOrWhiteSpace(block.BackgroundMediaResource?.Id)) return block.BackgroundMediaResource;

            // A standalone scene video is itself the background. Only presenter scenes
            // (including existing explicitly positioned sources) inherit the composition background.
            if (!String.IsNullOrWhiteSpace(block.SourceBlockTemplate?.Id) || sourceMedia == null ||
                block.Role == VideoCompositionBlockRole.Content ||
                String.Equals(sourceMedia.SourceEntityType, nameof(VideoProduction), StringComparison.OrdinalIgnoreCase) ||
                block.PresenterScale != 1.0 || block.PresenterPositionX != 0.5 || block.PresenterPositionY != 0.5)
                return composition.BackgroundMediaResource;

            return null;
        }

        private async Task<InvokeResult<List<VideoAssemblyBlock>>> CreateAssemblyBlocksAsync(VideoComposition composition, EntityHeader org, EntityHeader user, CancellationToken cancellationToken)
        {
            var assemblyBlocks = new List<VideoAssemblyBlock>();

            foreach (var block in composition.Blocks.OrderBy(block => block.SortOrder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                _adminLogger.Trace($"{this.Tag()} [ASSEMBLY BLOCK RESOLVING] CompositionId={composition.Id}, BlockKey={block.Key}, SortOrder={block.SortOrder}, BlockType={block.Type}, MediaResourceId={block.MediaResource?.Id}");

                VideoAssemblySource source = null;
                MediaResource sourceMedia = null;
                var slideSource = ResolveSlideSource(composition, block);
                var hasSource = slideSource != null && !String.IsNullOrWhiteSpace(slideSource.Id);

                if (hasSource)
                {
                    var mediaResource = await _mediaServicesManager.GetMediaResourceRecordAsync(slideSource.Id, org, user);
                    if (mediaResource == null)
                    {
                        return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Could not find media resource '{slideSource.Id}' for block '{block.Key}'.");
                    }

                    if (mediaResource.Status?.Value != MediaResourceStatus.Ready)
                    {
                        return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Media resource '{mediaResource.Name}' for block '{block.Key}' is not ready.");
                    }

                    _adminLogger.Trace($"{this.Tag()} [ASSEMBLY SOURCE URL CREATING] CompositionId={composition.Id}, BlockKey={block.Key}, MediaResourceId={mediaResource.Id}, IsFileUpload={mediaResource.IsFileUpload}, ResourceType={mediaResource.ResourceType?.Value}, StorageReferenceName={mediaResource.GetCurrentStorageReferenceName()}");
                    var sourceResult = await ResolveInputAsync(composition, block, "source", mediaResource, org.Id, cancellationToken);
                    if (!sourceResult.Successful)
                    {
                        return sourceResult.ToInvokeResult<List<VideoAssemblyBlock>>();
                    }

                    source = sourceResult.Result;
                    sourceMedia = mediaResource;
                    _adminLogger.Trace($"{this.Tag()} [ASSEMBLY SOURCE URL CREATED] CompositionId={composition.Id}, BlockKey={block.Key}, MediaResourceId={mediaResource.Id}, FileName={source.FileName}, ContentType={source.ContentType}");
                }
                else
                {
                    if (block.Role != VideoCompositionBlockRole.Content)
                    {
                        return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Video composition block '{block.Key}' does not reference a media resource.");
                    }

                    if (!block.DurationSeconds.HasValue || block.DurationSeconds.Value <= 0)
                    {
                        return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Content block '{block.Key}' must provide a positive duration when it does not reference a source media resource.");
                    }

                    _adminLogger.Trace($"{this.Tag()} [ASSEMBLY SOURCELESS CONTENT] CompositionId={composition.Id}, BlockKey={block.Key}, DurationSeconds={block.DurationSeconds.Value}");
                }

                if (block.Type == VideoCompositionBlockType.Video && block.PresenterAutoFit == true)
                {
                    if (sourceMedia?.Width > 0 && sourceMedia.Height > 0)
                        TrexelPresenterLayout.FitAutomaticPresenter(block, sourceMedia.Width.Value, sourceMedia.Height.Value,
                            composition.AspectRatio?.Value ?? VideoProductionAspectRatio.Landscape16x9);
                    else
                        return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Presenter '{block.Key}' requires valid cropped video width and height metadata for automatic framing. Reprocess the source or choose manual framing.");
                }

                VideoAssemblySource backgroundSource = null;
                var effectiveBackground = ResolveBlockBackground(composition, block, sourceMedia);

                if (effectiveBackground != null && !String.IsNullOrWhiteSpace(effectiveBackground.Id))
                {
                    _adminLogger.Trace($"{this.Tag()} [ASSEMBLY BACKGROUND RESOLVING] CompositionId={composition.Id}, BlockKey={block.Key}, MediaResourceId={effectiveBackground.Id}, IsOverride={block.BackgroundMediaResource != null}");

                    var backgroundMediaResource = await _mediaServicesManager.GetMediaResourceRecordAsync(effectiveBackground.Id, org, user);
                    if (backgroundMediaResource == null)
                    {
                        return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Could not find background media resource '{effectiveBackground.Id}' for block '{block.Key}'.");
                    }

                    if (backgroundMediaResource.Status?.Value != MediaResourceStatus.Ready)
                    {
                        return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Background media resource '{backgroundMediaResource.Name}' for block '{block.Key}' is not ready.");
                    }

                    var backgroundIsImage = backgroundMediaResource.MimeType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;
                    var backgroundIsVideo = backgroundMediaResource.MimeType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;
                    if (!backgroundIsImage && !backgroundIsVideo)
                    {
                        return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Background media resource '{backgroundMediaResource.Name}' for block '{block.Key}' must be an image or video.");
                    }

                    var backgroundResult = await ResolveInputAsync(composition, block, "background", backgroundMediaResource, org.Id, cancellationToken);
                    if (!backgroundResult.Successful)
                    {
                        return backgroundResult.ToInvokeResult<List<VideoAssemblyBlock>>();
                    }

                    backgroundSource = backgroundResult.Result;
                    _adminLogger.Trace($"{this.Tag()} [ASSEMBLY BACKGROUND RESOLVED] CompositionId={composition.Id}, BlockKey={block.Key}, MediaResourceId={backgroundMediaResource.Id}, FileName={backgroundSource.FileName}, ContentType={backgroundSource.ContentType}");
                }

                if (source == null && backgroundSource == null)
                {
                    return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Content block '{block.Key}' must have an effective background media resource when it does not reference a source media resource.");
                }

                if (block.Type == VideoCompositionBlockType.ImageAudio &&
                    (String.IsNullOrWhiteSpace(source?.ContentType) || !source.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
                {
                    return InvokeResult<List<VideoAssemblyBlock>>.FromError($"Image + Audio block '{block.Key}' must reference a JPEG, PNG or WebP image resource.");
                }

                var narrationAudioResult = block.Type == VideoCompositionBlockType.ImageAudio
                    ? await ResolveNarrationAudioSourceAsync(composition, block, block.AudioMediaResource, block.Key, org, user, cancellationToken)
                    : InvokeResult<VideoAssemblySource>.Create(null);
                if (!narrationAudioResult.Successful)
                {
                    return narrationAudioResult.ToInvokeResult<List<VideoAssemblyBlock>>();
                }

                var backgroundAudioResult = await ResolveOptionalAssemblySourceAsync(composition, block, block.BackgroundAudioMediaResource, "background audio", org, user, cancellationToken);
                if (!backgroundAudioResult.Successful)
                {
                    return backgroundAudioResult.ToInvokeResult<List<VideoAssemblyBlock>>();
                }

                var images = new List<VideoAssemblyImageOverlay>();
                foreach (var image in block.OverlayImages ?? new List<VideoCompositionBlockImage>())
                {
                    var media = composition.ResolveOverlayImage(image);
                    if (String.IsNullOrWhiteSpace(media?.Id))
                        return InvokeResult<List<VideoAssemblyBlock>>.FromError($"An overlay image on block '{block.Key}' has no composition image or fallback media resource.");
                    var imageResult = await ResolveOptionalAssemblySourceAsync(composition, block, media, "overlay image", org, user, cancellationToken);
                    if (!imageResult.Successful)
                    {
                        return imageResult.ToInvokeResult<List<VideoAssemblyBlock>>();
                    }

                    images.Add(new VideoAssemblyImageOverlay
                    {
                        Source = imageResult.Result,
                        Scale = image.Scale,
                        PositionX = image.PositionX,
                        PositionY = image.PositionY,
                        Opacity = image.Opacity,
                        DelaySeconds = image.DelaySeconds,
                        VisibleDurationSeconds = image.VisibleDurationSeconds,
                        FadeInSeconds = image.FadeInSeconds,
                        FadeOutSeconds = image.FadeOutSeconds
                    });
                }

                var effectiveBlockAudio = narrationAudioResult.Result != null
                    ? new VideoAssemblyAudio
                    {
                        Source = narrationAudioResult.Result,
                        Volume = block.AudioVolume,
                        FadeInSeconds = block.AudioFadeInSeconds,
                        FadeOutSeconds = block.AudioFadeOutSeconds,
                        Loop = false
                    }
                    : backgroundAudioResult.Result == null
                        ? null
                        : new VideoAssemblyAudio
                        {
                            Source = backgroundAudioResult.Result,
                            Volume = block.BackgroundAudioVolume,
                            FadeInSeconds = block.BackgroundAudioFadeInSeconds,
                            FadeOutSeconds = block.BackgroundAudioFadeOutSeconds,
                            Loop = block.LoopBackgroundAudio
                        };

                var effectiveBlockDuration = block.DurationSeconds;
                if (block.Type == VideoCompositionBlockType.ImageAudio && !effectiveBlockDuration.HasValue)
                {
                    effectiveBlockDuration = narrationAudioResult.Result.DurationSeconds;
                }

                assemblyBlocks.Add(new VideoAssemblyBlock
                {
                    BlockId = block.Id,
                    BlockName = block.SourceBlockTemplate?.Text ?? block.Key,
                    Key = block.Key,
                    Type = block.Type == VideoCompositionBlockType.Video ? VideoAssemblyBlockType.Video : VideoAssemblyBlockType.Image,
                    Source = source,
                    Background = backgroundSource,
                    PresenterLayout = source == null || backgroundSource == null
                        ? null
                        : new VideoAssemblyPresenterLayout
                        {
                            Scale = block.PresenterScale,
                            TargetHeightRatio = !block.PresenterAutoFit.HasValue && composition.SourceEntityType == "BusinessCapability" &&
                                block.Role == VideoCompositionBlockRole.Content && block.Type == VideoCompositionBlockType.Video
                                ? composition.AspectRatio?.Value switch
                                {
                                    VideoProductionAspectRatio.Portrait9x16 => 0.80,
                                    VideoProductionAspectRatio.Landscape16x9 => 0.88,
                                    _ => (double?)null
                                } : null,
                            PositionX = block.PresenterPositionX,
                            PositionY = block.PresenterPositionY
                        },
                    BackgroundAudio = effectiveBlockAudio,
                    Images = images,
                    DurationSeconds = effectiveBlockDuration,
                    FadeInSeconds = block.FadeInSeconds,
                    FadeOutSeconds = block.FadeOutSeconds,
                    Labels = (block.CompositionLabels ?? new List<VideoCompositionTextLabel>())
                        .Where(label => label != null && (String.IsNullOrWhiteSpace(label.TemplateFieldKey) || !String.IsNullOrWhiteSpace(ResolveCompositionLabelText(composition, label))))
                        .Select(label => CreateAssemblyLabel(composition, label)).ToList()
                });
            }

            return InvokeResult<List<VideoAssemblyBlock>>.Create(assemblyBlocks);
        }

        private async Task<InvokeResult<VideoAssemblySource>> ResolveInputAsync(VideoComposition composition, VideoCompositionBlock block,
            string role, MediaResource asset, string orgId, CancellationToken cancellationToken)
        {
            var result = await _mediaSourceResolver.ResolveAsync(asset, orgId, cancellationToken);
            if (result.Successful) return result;

            var where = block == null ? "composition" : $"block '{block.Key}' (order {block.SortOrder}, {block.Type})";
            var message = $"Cannot read {role} '{asset.Name ?? asset.FileName ?? asset.Id}' for {where} in '{composition.Name}'.";
            _adminLogger.AddCustomEvent(LogLevel.Error, "VideoAssemblyInputFailed",
                $"{message} CompositionId={composition.Id}, BlockId={block?.Id}, MediaResourceId={asset.Id}, Revision={asset.CurrentRevision}, StorageKey={asset.GetCurrentStorageReferenceName()}, OrgId={orgId}, TraceId={System.Diagnostics.Activity.Current?.Id}");
            return InvokeResult<VideoAssemblySource>.FromError(message);
        }

        private async Task<InvokeResult<VideoAssemblySource>> ResolveNarrationAudioSourceAsync(VideoComposition composition, VideoCompositionBlock block, EntityHeader mediaResourceHeader, string blockKey, EntityHeader org, EntityHeader user, CancellationToken cancellationToken)
        {
            if (mediaResourceHeader == null || String.IsNullOrWhiteSpace(mediaResourceHeader.Id))
            {
                return InvokeResult<VideoAssemblySource>.FromError($"Image + Audio block '{blockKey}' must reference a narration audio media resource.");
            }

            var mediaResource = await _mediaServicesManager.GetMediaResourceRecordAsync(mediaResourceHeader.Id, org, user);
            if (mediaResource == null)
            {
                return InvokeResult<VideoAssemblySource>.FromError($"Could not find narration audio media resource '{mediaResourceHeader.Id}' for block '{blockKey}'.");
            }

            if (mediaResource.ResourceType?.Value != MediaResourceTypes.Audio)
            {
                return InvokeResult<VideoAssemblySource>.FromError($"Narration resource '{mediaResource.Name}' for Image + Audio block '{blockKey}' must be an Audio media resource.");
            }

            if (mediaResource.Status?.Value != MediaResourceStatus.Ready)
            {
                return InvokeResult<VideoAssemblySource>.FromError($"Narration audio resource '{mediaResource.Name}' for block '{blockKey}' is not ready.");
            }

            if (!mediaResource.DurationSeconds.HasValue || mediaResource.DurationSeconds.Value <= 0)
            {
                return InvokeResult<VideoAssemblySource>.FromError($"Narration audio resource '{mediaResource.Name}' for block '{blockKey}' must have a positive duration.");
            }

            var sourceResult = await ResolveInputAsync(composition, block, "narration", mediaResource, org.Id, cancellationToken);
            if (!sourceResult.Successful)
            {
                return sourceResult;
            }

            sourceResult.Result.DurationSeconds = mediaResource.DurationSeconds.Value;
            return sourceResult;
        }

        private async Task<InvokeResult<VideoAssemblySource>> ResolveOptionalAssemblySourceAsync(VideoComposition composition, VideoCompositionBlock block, EntityHeader mediaResourceHeader, string description, EntityHeader org, EntityHeader user, CancellationToken cancellationToken)
        {
            if (mediaResourceHeader == null || String.IsNullOrWhiteSpace(mediaResourceHeader.Id))
            {
                return InvokeResult<VideoAssemblySource>.Create(null);
            }

            var mediaResource = await _mediaServicesManager.GetMediaResourceRecordAsync(mediaResourceHeader.Id, org, user);
            if (mediaResource == null)
            {
                return InvokeResult<VideoAssemblySource>.FromError($"Could not find {description} media resource '{mediaResourceHeader.Id}'.");
            }

            if (mediaResource.Status?.Value != MediaResourceStatus.Ready)
            {
                return InvokeResult<VideoAssemblySource>.FromError($"The {description} media resource '{mediaResource.Name}' is not ready.");
            }

            return await ResolveInputAsync(composition, block, description, mediaResource, org.Id, cancellationToken);
        }

        private async Task<MediaResource> GetOrCreateOutputMediaResourceAsync(VideoComposition composition, EntityHeader org, EntityHeader user)
        {
            if (composition.OutputMediaResource != null && !String.IsNullOrWhiteSpace(composition.OutputMediaResource.Id))
            {
                return await _mediaServicesManager.GetMediaResourceRecordAsync(composition.OutputMediaResource.Id, org, user);
            }

            var now = UtcTimestamp.Now;
            var mediaResource = new MediaResource
            {
                Id = Guid.NewGuid().ToId(),
                Name = String.IsNullOrWhiteSpace(composition.Name) ? "Assembled Video" : composition.Name,
                Key = $"assembledvideo{DateTime.UtcNow.Ticks}",
                Description = composition.Description,
                FileName = CreateVideoFileName(composition),
                IsFileUpload = false,
                ExternalUrl = null,
                MimeType = "video/mp4",
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.RawVideo),
                Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Pending),
                OwnerOrganization = org,
                CreatedBy = user,
                LastUpdatedBy = user,
                CreationDate = now,
                LastUpdatedDate = now,
                SourceEntityType = nameof(VideoComposition),
                SourceEntity = composition.ToEntityHeader()
            };

            return mediaResource;
        }

        private static bool IsAccessTokenValid(string accessToken, string expectedSha256)
        {
            if (String.IsNullOrWhiteSpace(accessToken) || String.IsNullOrWhiteSpace(expectedSha256)) return false;

            var actualBytes = Encoding.ASCII.GetBytes(ComputeSha256(accessToken));
            var expectedBytes = Encoding.ASCII.GetBytes(expectedSha256.ToLowerInvariant());
            if (actualBytes.Length != expectedBytes.Length) return false;

            var difference = 0;
            for (var index = 0; index < actualBytes.Length; index++) difference |= actualBytes[index] ^ expectedBytes[index];
            return difference == 0;
        }

        private static string ResolveVimeoVideoId(string videoUri)
        {
            if (String.IsNullOrWhiteSpace(videoUri)) return null;

            var segments = videoUri.Trim('/').Split('/');
            return segments.Length == 0 ? null : segments[segments.Length - 1];
        }

        private static MediaResourceHistory PreparePendingRevision(MediaResource mediaResource, EntityHeader user)
        {
            var pendingRevision = mediaResource.GetPendingRevision();
            if (pendingRevision == null || pendingRevision.Status?.Value != MediaResourceStatus.Pending)
            {
                pendingRevision = new MediaResourceHistory
                {
                    Name = $"Video assembly {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
                    CreatedBy = user,
                    CreationDate = UtcTimestamp.Now,
                    StorageReferenceName = $"{Guid.NewGuid().ToId()}.mp4",
                    ThumbnailStorageReferenceName = $"{Guid.NewGuid().ToId()}.jpg",
                    FileName = String.IsNullOrWhiteSpace(mediaResource.FileName) ? $"{mediaResource.Id}.mp4" : mediaResource.FileName,
                    MimeType = "video/mp4",
                    Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Pending)
                };

                mediaResource.History.Add(pendingRevision);
                mediaResource.PendingRevision = pendingRevision.Id;
            }

            mediaResource.LastUpdatedDate = UtcTimestamp.Now;
            mediaResource.LastUpdatedBy = user;
            mediaResource.Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Pending);

            return pendingRevision;
        }

        // Lato advance widths in thousandths of an em, printable ASCII starting at space.
        private static readonly int[] RegularWidths = { 193,343,397,580,580,786,703,230,300,300,400,580,212,347,212,373,580,580,580,580,580,580,580,580,580,580,252,252,580,580,580,398,822,680,647,685,753,581,566,734,756,307,444,681,514,920,756,798,611,798,644,530,590,730,680,1019,643,629,624,300,375,300,580,394,307,507,559,467,559,524,337,511,556,256,254,524,256,821,556,556,552,559,403,434,373,556,512,766,504,512,462,300,300,300,580 };
        private static readonly int[] BoldWidths = { 193,360,422,580,580,803,714,238,300,300,400,580,225,359,225,387,580,580,580,580,580,580,580,580,580,580,265,265,580,580,580,420,822,710,652,670,748,572,562,723,756,314,437,698,517,930,756,800,625,800,655,536,595,728,710,1046,679,654,617,300,390,300,580,394,319,524,570,477,570,534,350,518,568,271,269,552,271,842,568,568,566,570,408,437,387,568,534,791,540,534,470,300,300,300,580 };

        private static (string Text, int Size) FitBoundText(VideoCompositionTextLabel label, string text)
        {
            if (String.IsNullOrWhiteSpace(text) || !(label.MaxWidth > 0) ||
                !(label.MinimumFontSize > 0 || label.MaximumLines > 0 || label.MaximumTextHeight > 0))
                return (text, label.FontSize);
            var widths = label.Bold ? BoldWidths : RegularWidths;
            var floor = Math.Min(label.FontSize, Math.Max(8, label.MinimumFontSize ?? (int)Math.Ceiling(label.FontSize * .6)));
            for (var size = label.FontSize; size >= floor; size--)
            {
                var lines = new List<string>();
                bool fits = true;
                foreach (var paragraph in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                {
                    var line = "";
                    var length = 0;
                    foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var advance = word.Sum(c => c >= 32 && c <= 126 ? widths[c - 32] : 1000);
                        if (length > 0 && (length + widths[0] + advance) * (double)size > label.MaxWidth.Value * 1000.0)
                        {
                            lines.Add(line);
                            line = "";
                            length = 0;
                        }
                        if (length > 0) { line += " "; length += widths[0]; }
                        line += word;
                        length += advance;
                        if (length * (double)size > label.MaxWidth.Value * 1000.0) fits = false;
                    }
                    lines.Add(line);
                }
                if (size == floor || (fits && (!(label.MaximumLines > 0) || lines.Count <= label.MaximumLines.Value)
                    && (!(label.MaximumTextHeight > 0) || lines.Count * size * 1.1 <= label.MaximumTextHeight.Value)))
                    return (String.Join("\n", lines), size);
            }
            return (text, label.FontSize);
        }

        private static VideoAssemblyTextLabel CreateAssemblyLabel(VideoComposition composition, VideoCompositionTextLabel label)
        {
            if (label == null) return null;
            var fit = FitBoundText(label, ResolveCompositionLabelText(composition, label));
            return new VideoAssemblyTextLabel
            {
                Text = fit.Text,
                BulletIconKey = label.BulletIconKey,
                X = label.X,
                Y = label.Y,
                FontSize = fit.Size,
                Bold = label.Bold,
                Color = label.Color,
                Effect = label.Effect == VideoCompositionTextEffect.DropShadow
                    ? VideoAssemblyTextEffect.DropShadow
                    : label.Effect == VideoCompositionTextEffect.Glow
                        ? VideoAssemblyTextEffect.Glow
                        : VideoAssemblyTextEffect.None,
                EffectColor = label.EffectColor,
                Alignment = label.Alignment == VideoCompositionTextAlignment.Center ? VideoAssemblyTextAlignment.Center : label.Alignment == VideoCompositionTextAlignment.Right ? VideoAssemblyTextAlignment.Right : VideoAssemblyTextAlignment.Left,
                MaxWidth = label.MaxWidth,
                DelaySeconds = label.DelaySeconds,
                VisibleDurationSeconds = label.VisibleDurationSeconds,
                FadeInSeconds = label.FadeInSeconds,
                FadeOutSeconds = label.FadeOutSeconds
            };
        }

        private static string ResolveCompositionLabelText(VideoComposition composition, VideoCompositionTextLabel label)
        {
            if (label == null)
            {
                return String.Empty;
            }

            if (!String.IsNullOrWhiteSpace(label.TemplateFieldKey))
                return composition?.ResolveTemplateLabelText(label) ?? label.Text ?? String.Empty;

            string boundValue;

            switch (label.Binding)
            {
                case VideoCompositionLabelBinding.Title:
                    boundValue = composition?.Title;
                    break;

                case VideoCompositionLabelBinding.Subtitle:
                    boundValue = composition?.Subtitle;
                    break;

                case VideoCompositionLabelBinding.CallToAction:
                    boundValue = composition?.CallToAction;
                    break;

                default:
                    boundValue = null;
                    break;
            }

            return String.IsNullOrWhiteSpace(boundValue)
                ? label.Text ?? String.Empty
                : boundValue.Trim();
        }

        private static string CreateVideoFileName(VideoComposition composition)
        {
            var name = String.IsNullOrWhiteSpace(composition.Name) ? "assembled-video" : composition.Name;

            foreach (var invalidCharacter in System.IO.Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalidCharacter, '-');
            }

            return name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? name : $"{name}.mp4";
        }

        private static string CreateThumbnailFileName(MediaResourceHistory revision, string mediaResourceId)
        {
            if (!String.IsNullOrWhiteSpace(revision.FileName))
            {
                return $"{System.IO.Path.GetFileNameWithoutExtension(revision.FileName)}-thumbnail.jpg";
            }

            return $"{mediaResourceId}-thumbnail.jpg";
        }

        private async Task StartOperationAsync(VideoComposition composition, string organizationId, string requestId, string attemptId, string operationId, string kind, string mediaResourceId, CancellationToken cancellationToken, string revisionId = null, List<AssemblyBlockSnapshot> snapshots = null, string productionCode = null)
        {
            if (operationId == null) return;
            await _operationJournal.StartAsync(organizationId, composition.Id, operationId, kind, cancellationToken);
            composition.AssemblyHistory = composition.AssemblyHistory ?? new List<VideoCompositionOperationReference>();
            composition.AssemblyHistory.Add(new VideoCompositionOperationReference
            {
                EngineeringOperationId = operationId,
                RequestId = requestId,
                AttemptId = attemptId,
                Kind = kind,
                RequestedUtc = UtcTimestamp.Now.Value,
                MediaResourceId = mediaResourceId,
                RevisionId = revisionId,
                TemplateId = kind == "assemble" ? composition.ExecutionTemplateId : null,
                TemplateName = kind == "assemble" ? composition.SourceCompositionTemplate?.Text : null,
                TemplateVersion = kind == "assemble" ? composition.ExecutionTemplateVersion : null,
                BlockSnapshots = snapshots,
                ProductionCode = productionCode,
                BlockCount = snapshots?.Count ?? 0
            });
        }

        private async Task<InvokeResult<VideoAssemblyPreparationResult>> ApplyPreparationFailureAsync(VideoComposition composition, string message)
        {
            _adminLogger.Trace($"{this.Tag()} [ASSEMBLY PREPARE FAILED] CompositionId={composition?.Id}, RequestId={composition?.AssemblyState?.RequestId}, AttemptId={composition?.AssemblyState?.AttemptId}, Message={message}");

            composition.SetStatus(VideoCompositionStatus.Failed);
            composition.AssemblyState = composition.AssemblyState ?? new VideoCompositionAssemblyState();
            composition.AssemblyState.Stage = VideoCompositionAssemblyStage.Failed;
            composition.AssemblyState.Message = message;
            composition.AssemblyState.ErrorMessage = message;
            composition.AssemblyState.LastUpdatedUtc = UtcTimestamp.Now;
            composition.ErrorMessage = message;

            await _videoCompositionRepo.UpdateVideoCompositionAsync(composition);
            await PublishVideoCompositionUpdatedAsync(composition);

            return InvokeResult<VideoAssemblyPreparationResult>.FromError(message);
        }

        private async Task PublishVideoCompositionUpdatedAsync(VideoComposition composition)
        {
            await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Entity, composition.Id, "video-composition-updated", composition);
            await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Org, composition.OwnerOrganization.Id, "video-composition-updated", composition);

            if (!String.IsNullOrWhiteSpace(composition.NotificationRunId))
            {
                await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Entity, composition.NotificationRunId, "video-composition-updated", composition);
            }
        }

        private static string CreateCallbackAccessToken()
        {
            var tokenBytes = new byte[32];

            using (var randomNumberGenerator = RandomNumberGenerator.Create())
            {
                randomNumberGenerator.GetBytes(tokenBytes);
            }

            return Convert.ToBase64String(tokenBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static string ComputeSha256(string value)
        {
            using (var sha256 = SHA256.Create())
            {
                var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(value));
                var builder = new StringBuilder(hashBytes.Length * 2);

                foreach (var hashByte in hashBytes)
                {
                    builder.Append(hashByte.ToString("x2"));
                }

                return builder.ToString();
            }
        }
    }
}
