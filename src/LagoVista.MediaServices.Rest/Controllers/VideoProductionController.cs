using LagoVista.Core;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.IoT.Web.Common.Attributes;
using LagoVista.IoT.Web.Common.Controllers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using LagoVista.UserAdmin.Models.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Rest.Controllers
{
    [ConfirmedUser]
    public class VideoProductionController : LagoVistaBaseController
    {
        private readonly IVideoProductionManager _manager;
        private readonly IMediaServicesManager _mediaServicesManager;
        private readonly IVideoProcessorStorageUrlService _videoProcessorStorageUrlService;
        private readonly IMediaLibraryRepo _mediaLibraryRepo;
        private readonly IMediaServicesRepo _mediaRepo;

        public VideoProductionController(IVideoProductionManager manager, IMediaServicesManager mediaServicesManager, IVideoProcessorStorageUrlService videoProcessorStorageUrlService, IMediaLibraryRepo mediaLibraryRepo, IMediaServicesRepo mediaRepo, UserManager<AppUser> userManager, IAdminLogger logger) : base(userManager, logger)
        {
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
            _mediaServicesManager = mediaServicesManager ?? throw new ArgumentNullException(nameof(mediaServicesManager));
            _videoProcessorStorageUrlService = videoProcessorStorageUrlService ?? throw new ArgumentNullException(nameof(videoProcessorStorageUrlService));
            _mediaLibraryRepo = mediaLibraryRepo ?? throw new ArgumentNullException(nameof(mediaLibraryRepo));
            _mediaRepo = mediaRepo ?? throw new ArgumentNullException(nameof(mediaRepo));
        }

        [McpEndpoint("video-production-factory", Description = "Create an unsaved draft template; does not render or publish.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videoproduction/factory")]
        public async Task<DetailResponse<VideoProduction>> CreateVideoProductionAsync()
        {
            var form = DetailResponse<VideoProduction>.Create();
            form.Model.Name = $"Video Production {DateTime.Now}";
            form.Model.Key = "v" + Guid.NewGuid().ToId().ToString();
            SetAuditProperties(form.Model);
            SetOwnedProperties(form.Model);

            var defaultLibrary = await _mediaLibraryRepo.GetMediaLibraryByKeyAsync(OrgEntityHeader.Id, "publishedvideo");
            form.Model.OutputMediaLibrary = defaultLibrary?.ToEntityHeader();

            return form;
        }

        [McpEndpoint("video-production-get", Description = "Get a video production and its retake history for the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videoproduction/{id}")]
        public async Task<DetailResponse<VideoProduction>> GetVideoProductionAsync(string id)
        {
            var production = await _manager.GetVideoProductionAsync(id, OrgEntityHeader, UserEntityHeader);
            return DetailResponse<VideoProduction>.Create(production);
        }

        [McpEndpoint("video-production-list", Description = "List video productions for the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videoproductions")]
        public Task<ListResponse<VideoProductionSummary>> GetVideoProductionsAsync()
        {
            return _manager.GetVideoProductionsForOrgAsync(OrgEntityHeader, UserEntityHeader, GetListRequestFromHeader());
        }

        [McpEndpoint("video-production-create", Description = "create for video production in the authenticated organization. Save draft; does not render or publish.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoproduction")]
        public Task<InvokeResult<VideoProduction>> AddVideoProductionAsync([FromBody] VideoProduction production)
        {
            SetAuditProperties(production);
            return _manager.AddVideoProductionAsync(production, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-production-update", Description = "Update the complete existing record. GET first and preserve unchanged fields, identifiers, server-managed state and history.", FamilyId = "media")]
        [Authorize]
        [HttpPut("/api/media/videoproduction")]
        public Task<InvokeResult<VideoProduction>> UpdateVideoProductionAsync([FromBody] VideoProduction production)
        {
            SetUpdatedProperties(production);
            return _manager.UpdateVideoProductionAsync(production, OrgEntityHeader, UserEntityHeader);
        }

        [HttpDelete("/api/media/videoproduction/{id}")]
        public Task<InvokeResult> DeleteVideoProductionAsync(string id)
        {
            return _manager.DeleteVideoProductionAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-production-cost-estimate", Description = "cost estimate for video production in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoproduction/{id}/cost/estimate")]
        public Task<InvokeResult<VideoProduction>> EstimateVideoProductionCostAsync(string id)
        {
            return _manager.EstimateVideoProductionCostAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-production-preview-audio", Description = "preview audio for video production in the authenticated organization. May initiate billable provider work; obtain explicit authorization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoproduction/{id}/preview/audio")]
        public Task<InvokeResult<VideoProduction>> GeneratePreviewAudioAsync(string id)
        {
            return _manager.GeneratePreviewAudioAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [Authorize]
        [McpEndpoint("video-production-secondary-preview-audio", Description = "secondary preview audio for video production in the authenticated organization. May initiate billable provider work; obtain explicit authorization.", FamilyId = "media")]
        [HttpPost("/api/media/videoproduction/{id}/secondary/{locale}/preview/audio")]
        public Task<InvokeResult<VideoProduction>> GenerateSecondaryPreviewAudioAsync(string id, string locale)
        {
            return _manager.GenerateSecondaryPreviewAudioAsync(id, locale, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-production-submit", Description = "Submit a saved production with current preview audio to the provider and return the persisted production ID and provider status. Explicit billable operation; do not resubmit an in-flight production or request a retake without authorization. Poll video-production-get or status-refresh.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoproduction/{id}/submit")]
        public Task<InvokeResult<VideoProduction>> SubmitVideoProductionAsync(string id)
        {
            return _manager.SubmitVideoProductionAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-production-status-refresh", Description = "status refresh for video production in the authenticated organization. Refresh only; does not submit a new render.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoproduction/{id}/status")]
        public Task<InvokeResult<VideoProduction>> RefreshVideoProductionStatusAsync(string id)
        {
            return _manager.RefreshVideoProductionStatusAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-production-cost-reconcile", Description = "Reconcile one video production and all its HeyGen retakes against available provider request charges; update lifetime costs and publish billing usage only for new billable runs.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoproduction/{id}/cost/reconcile")]
        public Task<InvokeResult<VideoProduction>> ReconcileVideoProductionCostsAsync(string id, CancellationToken cancellationToken = default)
        {
            return _manager.ReconcileVideoProductionCostsAsync(id, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }

        [McpEndpoint("video-production-cost-backfill", Description = "Queue a best-effort reconciliation of all historical HeyGen video production runs for the authenticated organization. Existing legacy runs are updated for cost accounting without automatically issuing duplicate historical billing events.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoproductions/cost/backfill")]
        public Task<InvokeResult<int>> QueueHistoricalVideoCostBackfillAsync()
        {
            return _manager.QueueHistoricalVideoCostBackfillAsync(OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-production-vimeo-publish", Description = "Explicitly publish a completed production to Vimeo. Requires user authorization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoproduction/{id}/vimeo/publish")]
        public Task<InvokeResult<VideoProduction>> PublishVideoProductionToVimeoAsync(string id, CancellationToken cancellationToken = default)
        {
            return _manager.PublishVideoProductionToVimeoAsync(id, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }

        [McpEndpoint("video-production-vimeo-status-refresh", Description = "vimeo status refresh for video production in the authenticated organization. Refresh only; does not submit a new render.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoproduction/{id}/vimeo/refresh")]
        public Task<InvokeResult<VideoProduction>> RefreshVimeoVideoProductionStatusAsync(string id, CancellationToken cancellationToken = default)
        {
            return _manager.RefreshVimeoVideoProductionStatusAsync(id, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }

        [HttpGet("/api/media/videoproduction/mediaresource/{mediaResourceId}/video")]
        public Task<IActionResult> DownloadGeneratedVideoAsync(string mediaResourceId, CancellationToken cancellationToken = default)
        {
            return RedirectToVideoProductionMediaAsync(mediaResourceId, false, cancellationToken);
        }

        [HttpGet("/api/media/videoproduction/mediaresource/{mediaResourceId}/thumbnail")]
        public Task<IActionResult> DownloadGeneratedVideoThumbnailAsync(string mediaResourceId, CancellationToken cancellationToken = default)
        {
            return RedirectToVideoProductionMediaAsync(mediaResourceId, true, cancellationToken);
        }

        // Playback of an immutable historical presenter/assembly video revision.
        // Use the video processor's storage service, not the generic media blob
        // download (processed videos are written through the processor storage path).
        [HttpGet("/api/media/videoproduction/mediaresource/{mediaResourceId}/revision/{revisionId}/video")]
        public Task<IActionResult> DownloadGeneratedVideoRevisionAsync(string mediaResourceId, string revisionId, CancellationToken cancellationToken = default)
        {
            if (String.IsNullOrWhiteSpace(revisionId))
                return Task.FromResult<IActionResult>(BadRequest("Video revision ID is required."));

            return RedirectToVideoProductionMediaAsync(mediaResourceId, false, cancellationToken, revisionId);
        }

        private async Task<IActionResult> RedirectToVideoProductionMediaAsync(string mediaResourceId, bool thumbnail, CancellationToken cancellationToken, string revisionId = null)
        {
            if (String.IsNullOrWhiteSpace(mediaResourceId))
            {
                return BadRequest("Media resource ID is required.");
            }

            var mediaResource = await _mediaServicesManager.GetMediaResourceRecordAsync(mediaResourceId, OrgEntityHeader, UserEntityHeader);
            if (mediaResource == null)
            {
                return NotFound();
            }

            if (mediaResource.ResourceType?.Value != MediaResourceTypes.RawVideo &&
                mediaResource.ResourceType?.Value != MediaResourceTypes.Video)
            {
                return BadRequest($"The media resource is not a generated video-production resource, media type {mediaResource.ResourceType?.Value}.");
            }

            if (mediaResource.Status?.Value != MediaResourceStatus.Ready)
            {
                return Conflict("The generated video media resource is not ready.");
            }

            // For an explicit revision we require that exact ready revision;
            // never silently play the current video instead of an older retake.
            var storageReferenceName = VideoProductionMediaRevision.ResolveStorageReferenceName(
                mediaResource, revisionId, thumbnail);

            if (String.IsNullOrWhiteSpace(storageReferenceName))
            {
                return NotFound(!String.IsNullOrWhiteSpace(revisionId)
                    ? $"The requested ready video revision '{revisionId}' was not found."
                    : (thumbnail ? "The generated video thumbnail is not available." : "The generated video file is not available."));
            }

            var readUrlResult = VideoProductionMediaRevision.UseMediaLibrary(mediaResource, revisionId, thumbnail)
                ? await _mediaRepo.GetMediaReadUrlAsync(storageReferenceName, OrgEntityHeader.Id, cancellationToken)
                : await _videoProcessorStorageUrlService.CreateReadUrlAsync(OrgEntityHeader.Id, storageReferenceName, cancellationToken);
            if (!readUrlResult.Successful)
            {
                return BadRequest(readUrlResult.Errors[0].Message);
            }

            return Redirect(readUrlResult.Result);
        }
    }
}