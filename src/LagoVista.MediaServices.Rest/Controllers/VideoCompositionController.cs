using LagoVista.Core;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.IoT.Web.Common.Attributes;
using LagoVista.IoT.Web.Common.Controllers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using LagoVista.UserAdmin.Models.Users;
using LagoVista.VideoAssembly.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Rest.Controllers
{
    [ConfirmedUser]
    public class VideoCompositionController : LagoVistaBaseController
    {
        private readonly IVideoCompositionManager _manager;
        private readonly IVideoAssemblyRequestManager _videoAssemblyRequestManager;
        private readonly IMediaLibraryRepo _mediaLibraryRepo;

        public VideoCompositionController(IVideoCompositionManager manager, IVideoAssemblyRequestManager videoAssemblyRequestManager, IMediaLibraryRepo mediaLibraryRepo, UserManager<AppUser> userManager, IAdminLogger logger) : base(userManager, logger)
        {
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
            _videoAssemblyRequestManager = videoAssemblyRequestManager ?? throw new ArgumentNullException(nameof(videoAssemblyRequestManager));
            _mediaLibraryRepo = mediaLibraryRepo ?? throw new ArgumentNullException(nameof(mediaLibraryRepo));
        }

        [McpEndpoint("video-composition-factory", Description = "Create an unsaved video composition template.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/factory")]
        public async Task<DetailResponse<VideoComposition>> CreateVideoCompositionAsync()
        {
            var form = DetailResponse<VideoComposition>.Create();
            form.Model.Name = $"Video Composition {DateTime.Now}";
            form.Model.Key = "vc" + Guid.NewGuid().ToId().Value.ToLower();
            SetAuditProperties(form.Model);
            SetOwnedProperties(form.Model);

            var defaultLibrary = await _mediaLibraryRepo.GetMediaLibraryByKeyAsync(OrgEntityHeader.Id, "publishedvideo");
            form.Model.OutputMediaLibrary = defaultLibrary?.ToEntityHeader();

            return form;
        }

        [McpEndpoint("video-composition-block-factory", Description = "Create an unsaved video composition block template.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/block/factory")]
        public DetailResponse<VideoCompositionBlock> CreateVideoCompositionBlock()
        {
            return DetailResponse<VideoCompositionBlock>.Create(new VideoCompositionBlock
            {
                Key = "block" + Guid.NewGuid().ToId().Value.Substring(0, 6).ToLower(),
                Type = VideoCompositionBlockType.Image,
                DurationSeconds = 5,
                FadeInSeconds = 0,
                FadeOutSeconds = 0
            });
        }

        [McpEndpoint("video-composition-label-factory", Description = "Create an unsaved video composition text label template.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/label/factory")]
        public DetailResponse<VideoCompositionTextLabel> CreateVideoCompositionTextLabel()
        {
            return DetailResponse<VideoCompositionTextLabel>.Create(new VideoCompositionTextLabel
            {
                FontSize = 48,
                Color = "#FFFFFF",
                Alignment = VideoCompositionTextAlignment.Left
            });
        }

        [McpEndpoint("video-composition-get", Description = "Get a video composition by id.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/{id}")]
        public async Task<DetailResponse<VideoComposition>> GetVideoCompositionAsync(string id)
        {
            var composition = await _manager.GetVideoCompositionAsync(id, OrgEntityHeader, UserEntityHeader);
            return DetailResponse<VideoComposition>.Create(composition);
        }

        [McpEndpoint("video-composition-list", Description = "List video compositions for the current organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocompositions")]
        public Task<ListResponse<VideoCompositionSummary>> GetVideoCompositionsAsync()
        {
            return _manager.GetVideoCompositionsForOrgAsync(OrgEntityHeader, UserEntityHeader, GetListRequestFromHeader());
        }

        [McpEndpoint("video-composition-key-in-use", Description = "Check whether a video composition key is in use.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/{key}/keyinuse")]
        public Task<bool> GetVideoCompositionKeyInUseAsync(string key)
        {
            return _manager.QueryKeyInUseAsync(key, OrgEntityHeader);
        }

        [McpEndpoint("video-composition-create", Description = "Create a video composition for the current organization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videocomposition")]
        public Task<InvokeResult> AddVideoCompositionAsync([FromBody] VideoComposition composition)
        {
            return _manager.AddVideoCompositionAsync(composition, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-update", Description = "Update a video composition.", FamilyId = "media")]
        [Authorize]
        [HttpPut("/api/media/videocomposition")]
        public Task<InvokeResult> UpdateVideoCompositionAsync([FromBody] VideoComposition composition)
        {
            SetUpdatedProperties(composition);
            return _manager.UpdateVideoCompositionAsync(composition, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-create-social-post", Description = "Create a standalone social media post from a completed video composition.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videocomposition/{id}/socialpost")]
        public Task<InvokeResult<VideoCompositionSocialMediaPostReference>> CreateSocialMediaPostAsync(string id, [FromBody] SocialMediaPostCreationRequest request)
        {
            return _manager.CreateSocialMediaPostAsync(id, request, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-assemble", Description = "Queue assembly of an existing composition using the existing video worker. Returns a safe job receipt; poll video-composition-get for progress and deliverables. Does not publish to Vimeo.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videocomposition/{id}/mcp/assemble")]
        public async Task<InvokeResult<VideoMcpJobReceipt>> QueueAssemblyForMcpAsync(string id, [FromQuery] double? thumbnailTimeSeconds = null, CancellationToken cancellationToken = default)
        {
            var result = await _videoAssemblyRequestManager.PrepareAssemblyRequestAsync(id, thumbnailTimeSeconds, OrgEntityHeader, UserEntityHeader, cancellationToken);
            if (!result.Successful) return result.ToInvokeResult<VideoMcpJobReceipt>();
            return InvokeResult<VideoMcpJobReceipt>.Create(VideoMcpJobReceipt.FromComposition(result.Result.Composition));
        }

        [McpEndpoint("video-composition-vimeo-publish", Description = "Queue explicit Vimeo publication for a completed composition. Requires user publication authorization. Returns a safe job receipt; poll video-composition-get.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videocomposition/{id}/mcp/vimeo")]
        public async Task<InvokeResult<VideoMcpJobReceipt>> QueueVimeoPublishForMcpAsync(string id, CancellationToken cancellationToken = default)
        {
            var result = await _videoAssemblyRequestManager.PrepareVimeoPublishRequestAsync(id, OrgEntityHeader, UserEntityHeader, cancellationToken);
            if (!result.Successful) return result.ToInvokeResult<VideoMcpJobReceipt>();
            return InvokeResult<VideoMcpJobReceipt>.Create(VideoMcpJobReceipt.FromComposition(result.Result.Composition));
        }

        [HttpPost("/api/media/videocomposition/{id}/assemble")]
        public Task<InvokeResult<VideoAssemblyPreparationResult>> PrepareAssemblyRequestAsync(string id, [FromQuery] double? thumbnailTimeSeconds = null, CancellationToken cancellationToken = default)
        {
            return _videoAssemblyRequestManager.PrepareAssemblyRequestAsync(id, thumbnailTimeSeconds, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }

        [HttpPost("/api/media/videocomposition/{id}/vimeo")]
        public Task<InvokeResult<VideoAssemblyPreparationResult>> PrepareVimeoPublishRequestAsync(string id, CancellationToken cancellationToken = default)
        {
            return _videoAssemblyRequestManager.PrepareVimeoPublishRequestAsync(id, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }

        [AllowAnonymous]
        [HttpPost("/api/media/videocomposition/vimeo/session")]
        public async Task<IActionResult> CreateVimeoUploadSessionAsync([FromBody] VideoAssemblyVimeoSessionRequest request, CancellationToken cancellationToken = default)
        {
            var result = await _videoAssemblyRequestManager.CreateVimeoUploadSessionAsync(request, GetBearerToken(Request.Headers["Authorization"].ToString()), cancellationToken);
            if (!result.Successful) return BadRequest(result);
            return Ok(result.Result);
        }

        [McpEndpoint("video-composition-delete", Description = "Delete a video composition by id.", FamilyId = "media")]
        [Authorize]
        [HttpDelete("/api/media/videocomposition/{id}")]
        public Task<InvokeResult> DeleteVideoCompositionAsync(string id)
        {
            return _manager.DeleteVideoCompositionAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        private static string GetBearerToken(string authorizationHeader)
        {
            const string bearerPrefix = "Bearer ";
            if (String.IsNullOrWhiteSpace(authorizationHeader) || !authorizationHeader.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase)) return null;

            var accessToken = authorizationHeader.Substring(bearerPrefix.Length).Trim();
            return String.IsNullOrWhiteSpace(accessToken) ? null : accessToken;
        }
    }
}
