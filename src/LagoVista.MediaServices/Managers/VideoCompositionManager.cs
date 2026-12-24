using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Managers;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.PlatformSupport;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using Newtonsoft.Json;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Managers
{
    public class VideoCompositionManager : ManagerBase, IVideoCompositionManager
    {
        private readonly IVideoCompositionRepo _repo;
        private readonly IMediaServicesRepo _mediaRepo;
        private readonly INotificationPublisher _notificationPublisher;
        private readonly ISocialMediaPostCreator _socialMediaPostCreator;
        private readonly IVideoCompositionBlockTemplateManager _blockTemplates;

        public VideoCompositionManager(IVideoCompositionRepo repo, IMediaServicesRepo mediaRepo, ISocialMediaPostCreator socialMediaPostCreator, ICoreAppServices coreAppServices, IVideoCompositionBlockTemplateManager blockTemplates = null) : base(coreAppServices)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _blockTemplates = blockTemplates;
            _mediaRepo = mediaRepo ?? throw new ArgumentNullException(nameof(mediaRepo));
            _socialMediaPostCreator = socialMediaPostCreator ?? throw new ArgumentNullException(nameof(socialMediaPostCreator));
            _notificationPublisher = coreAppServices?.NotificationPublisher ?? throw new ArgumentNullException(nameof(coreAppServices.NotificationPublisher));
        }

        public async Task<InvokeResult> AddVideoCompositionAsync(VideoComposition composition, EntityHeader org, EntityHeader user)
        {
            NormalizeVideoComposition(composition);

            ValidationCheck(composition, Actions.Create);

            await AuthorizeAsync(composition, AuthorizeResult.AuthorizeActions.Create, user, org);

            await InitializePresenterSourcesAsync(composition, null, org);
            await CollectTemplateFieldsAsync(composition, org, user);
            await _repo.AddVideoCompositionAsync(composition);

            await PublishVideoCompositionUpdatedAsync(composition);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> UpdateVideoCompositionAsync(VideoComposition composition, EntityHeader org, EntityHeader user)
        {
            NormalizeVideoComposition(composition);

            ValidationCheck(composition, Actions.Update);
            await AuthorizeAsync(composition, AuthorizeResult.AuthorizeActions.Update, user, org);

            // Operation references are server-owned and must survive edits from a stale editor.
            var persisted = await _repo.GetVideoCompositionAsync(composition.Id);
            if (persisted != null)
            {
                composition.AssemblyHistory = persisted.AssemblyHistory;
                composition.ExecutionTemplateId = persisted.ExecutionTemplateId;
                composition.ExecutionTemplateVersion = persisted.ExecutionTemplateVersion;
                composition.AssembledTemplateId = persisted.AssembledTemplateId;
                composition.AssembledTemplateVersion = persisted.AssembledTemplateVersion;
                composition.PublishedTemplateId = persisted.PublishedTemplateId;
                composition.PublishedTemplateVersion = persisted.PublishedTemplateVersion;
                if (!String.IsNullOrWhiteSpace(persisted.AssemblyState?.EngineeringOperationId))
                    composition.AssemblyState = persisted.AssemblyState;
            }

            await InitializePresenterSourcesAsync(composition, persisted, org);
            composition.TemplateValues = composition.TemplateValues ?? new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
            if (persisted?.TemplateValues != null)
                foreach (var value in persisted.TemplateValues)
                    if (!composition.TemplateValues.ContainsKey(value.Key)) composition.TemplateValues[value.Key] = value.Value;
            await CollectTemplateFieldsAsync(composition, org, user);

            // Preserve legacy readiness behavior; binding changes make an existing render stale.
            if (persisted != null && (composition.TemplateValues.Count > 0 || persisted.TemplateValues?.Count > 0 ||
                composition.Image != null || persisted.Image != null ||
                composition.Blocks.Any(block => block.OverlayImages?.Any(image => image.UseCompositionImage) == true)) &&
                !String.Equals(persisted.CalculateCurrentInputSha256(), composition.CalculateCurrentInputSha256(), StringComparison.Ordinal))
                composition.CurrentInputSha256 = null;

            if (composition.OutputMediaResource != null && !String.IsNullOrWhiteSpace(composition.OutputMediaResource.Id) && composition.OutputMediaLibrary != null && !String.IsNullOrWhiteSpace(composition.OutputMediaLibrary.Id))
            {
                var mediaResource = await _mediaRepo.GetMediaResourceRecordAsync(composition.OutputMediaResource.Id);
                if (mediaResource != null && !String.Equals(mediaResource.MediaLibrary?.Id, composition.OutputMediaLibrary.Id, StringComparison.OrdinalIgnoreCase))
                {
                    mediaResource.MediaLibrary = composition.OutputMediaLibrary;
                    mediaResource.LastUpdatedBy = user;
                    mediaResource.LastUpdatedDate = UtcTimestamp.Now;
                    await _mediaRepo.UpdateMediaResourceRecordAsync(mediaResource);
                }
            }

            await _repo.UpdateVideoCompositionAsync(composition);
            await PublishVideoCompositionUpdatedAsync(composition);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> DeleteVideoCompositionAsync(string id, EntityHeader org, EntityHeader user)
        {
            var composition = await _repo.GetVideoCompositionAsync(id);

            await AuthorizeAsync(composition, AuthorizeResult.AuthorizeActions.Delete, user, org);
            await ConfirmNoDepenenciesAsync(composition);
            await _repo.DeleteVideoCompositionAsync(id);
            await PublishVideoCompositionDeletedAsync(composition);

            return InvokeResult.Success;
        }

        public async Task<VideoComposition> GetVideoCompositionAsync(string id, EntityHeader org, EntityHeader user)
        {
            var composition = await _repo.GetVideoCompositionAsync(id);
            await AuthorizeAsync(composition, AuthorizeResult.AuthorizeActions.Read, user, org);
            await CollectTemplateFieldsAsync(composition, org, user);
            return composition;
        }

        public async Task<ListResponse<VideoCompositionSummary>> GetVideoCompositionsForOrgAsync(EntityHeader org, EntityHeader user, ListRequest listRequest)
        {
            await AuthorizeOrgAccessAsync(user, org.Id, typeof(VideoComposition));
            return await _repo.GetVideoCompositionSummariesForOrgAsync(org.Id, listRequest);
        }

        public Task<bool> QueryKeyInUseAsync(string key, EntityHeader org)
        {
            return _repo.QueryKeyInUseAsync(key, org.Id);
        }

        public async Task<InvokeResult<VideoCompositionSocialMediaPostReference>> CreateSocialMediaPostAsync(string compositionId, SocialMediaPostCreationRequest request, EntityHeader org, EntityHeader user)
        {
            if (request == null) return InvokeResult<VideoCompositionSocialMediaPostReference>.FromError("A social media post request is required.");

            var composition = await _repo.GetVideoCompositionAsync(compositionId);
            await AuthorizeAsync(composition, AuthorizeResult.AuthorizeActions.Update, user, org);

            if (composition.Status?.Value != VideoCompositionStatus.Completed)
                return InvokeResult<VideoCompositionSocialMediaPostReference>.FromError("The video composition must be completed before creating a social media post.");

            if (composition.OutputMediaResource == null || String.IsNullOrWhiteSpace(composition.OutputMediaResource.Id))
                return InvokeResult<VideoCompositionSocialMediaPostReference>.FromError("Assemble the composition before creating a social media post.");

            if (String.IsNullOrWhiteSpace(request.Name) || String.IsNullOrWhiteSpace(request.Content) || String.IsNullOrWhiteSpace(request.Locale))
                return InvokeResult<VideoCompositionSocialMediaPostReference>.FromError("Title, content and locale are required.");

            request.Media = composition.OutputMediaResource;
            var createdPost = await _socialMediaPostCreator.CreateAsync(request, org, user);
            if (!createdPost.Successful)
                return InvokeResult<VideoCompositionSocialMediaPostReference>.FromInvokeResult(createdPost.ToInvokeResult());

            var reference = new VideoCompositionSocialMediaPostReference
            {
                Post = createdPost.Result,
                Locale = request.Locale,
                AddedUtc = UtcTimestamp.Now,
                AddedBy = user
            };

            composition.SocialMediaPosts = composition.SocialMediaPosts ?? new System.Collections.Generic.List<VideoCompositionSocialMediaPostReference>();
            composition.SocialMediaPosts.Add(reference);
            await _repo.UpdateVideoCompositionAsync(composition);
            await PublishVideoCompositionUpdatedAsync(composition);

            return InvokeResult<VideoCompositionSocialMediaPostReference>.Create(reference);
        }

        private async Task InitializePresenterSourcesAsync(VideoComposition composition, VideoComposition persisted, EntityHeader org)
        {
            foreach (var block in composition.Blocks.Where(b => b.Type == VideoCompositionBlockType.Video && !String.IsNullOrWhiteSpace(b.MediaResource?.Id)))
            {
                var old = persisted?.Blocks?.FirstOrDefault(b => b.Id == block.Id);
                if (String.Equals(old?.MediaResource?.Id, block.MediaResource.Id, StringComparison.OrdinalIgnoreCase)) continue;
                var media = await _mediaRepo.GetMediaResourceRecordAsync(block.MediaResource.Id);
                if (media == null || !String.Equals(media.OwnerOrganization?.Id, org.Id, StringComparison.OrdinalIgnoreCase)) continue;
                var isAi = String.Equals(media.SourceEntityType, nameof(VideoProduction), StringComparison.OrdinalIgnoreCase);
                if (isAi)
                {
                    block.PresenterAutoFit ??= true;
                    block.PresenterBottomAnchored ??= true;
                    block.ShowAiGeneratedCharacter ??= true;
                }
                if ((isAi || block.PresenterAutoFit == true) && media.DurationSeconds > 0)
                    block.DurationSeconds = media.DurationSeconds.Value;
            }
        }

        private async Task CollectTemplateFieldsAsync(VideoComposition composition, EntityHeader org, EntityHeader user)
        {
            if (_blockTemplates != null)
            {
                foreach (var block in composition.Blocks ?? new System.Collections.Generic.List<VideoCompositionBlock>())
                {
                    if (String.IsNullOrWhiteSpace(block.SourceBlockTemplate?.Id)) continue;
                    var template = await _blockTemplates.GetVideoCompositionBlockTemplateAsync(block.SourceBlockTemplate.Id, org, user);
                    if (template?.Block != null) block.TemplateFields = template.Block.TemplateFields;
                }
            }
            composition.CollectTemplateFields();
        }

        private static void NormalizeVideoComposition(VideoComposition composition)
        {
            if (composition == null) throw new ArgumentException(nameof(composition));

            if (composition.Status == null)
            {
                composition.SetStatus(VideoCompositionStatus.Draft);
            }

            if (composition.ReviewStatus == null)
            {
                composition.ReviewStatus = EntityHeader<VideoCompositionReviewStatus>.Create(VideoCompositionReviewStatus.NotReviewed);
            }

            if (String.IsNullOrWhiteSpace(composition.DefaultLocale))
            {
                composition.DefaultLocale = VideoComposition.DefaultLocaleCode;
            }

            composition.Blocks = composition.Blocks ?? new System.Collections.Generic.List<VideoCompositionBlock>();

            var orderedBlocks = composition.Blocks.OrderBy(block => block.SortOrder).ToList();
            for (var index = 0; index < orderedBlocks.Count; index++)
            {
                var block = orderedBlocks[index];

                block.Id = String.IsNullOrWhiteSpace(block.Id) ? Guid.NewGuid().ToId().Value : block.Id;
                block.Key = String.IsNullOrWhiteSpace(block.Key) ? $"block{index + 1}" : block.Key.Trim().ToLowerInvariant();
                block.SortOrder = index;
                block.CompositionLabels = block.CompositionLabels ?? new System.Collections.Generic.List<VideoCompositionTextLabel>();
            }
            composition.Blocks = orderedBlocks;

            composition.AssemblyState = composition.AssemblyState ?? new VideoCompositionAssemblyState();
        }

        private async Task PublishVideoCompositionUpdatedAsync(VideoComposition composition)
        {
            await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Entity, composition.Id, "video-composition-updated", composition);
            await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Org, composition.OwnerOrganization.Id, "video-composition-updated", composition);
        }

        private async Task PublishVideoCompositionDeletedAsync(VideoComposition composition)
        {
            await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Entity, composition.Id, "video-composition-deleted", composition);
            await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Org, composition.OwnerOrganization.Id, "video-composition-deleted", composition);
        }
    }
}
