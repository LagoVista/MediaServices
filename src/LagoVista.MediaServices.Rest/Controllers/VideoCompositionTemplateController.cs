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
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Rest.Controllers
{
    [ConfirmedUser]
    public class VideoCompositionTemplateController : LagoVistaBaseController
    {
        private readonly IVideoCompositionTemplateManager _manager;
        private readonly IMediaLibraryRepo _mediaLibraryRepo;

        public VideoCompositionTemplateController(IVideoCompositionTemplateManager manager, IMediaLibraryRepo mediaLibraryRepo, UserManager<AppUser> userManager, IAdminLogger logger) : base(userManager, logger)
        {
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
            _mediaLibraryRepo = mediaLibraryRepo ?? throw new ArgumentNullException(nameof(mediaLibraryRepo));
        }

        [McpEndpoint("video-composition-template-factory", Description = "Create an unsaved draft template; does not render or publish.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocompositiontemplate/factory")]
        public async Task<DetailResponse<VideoCompositionTemplate>> CreateVideoCompositionTemplateAsync()
        {
            var form = DetailResponse<VideoCompositionTemplate>.Create();
            form.Model.Name = $"Video Composition Template {DateTime.Now}";
            form.Model.Key = "vct" + Guid.NewGuid().ToId().Value.ToLowerInvariant();
            SetAuditProperties(form.Model);
            SetOwnedProperties(form.Model);

            var defaultLibrary = await _mediaLibraryRepo.GetMediaLibraryByKeyAsync(OrgEntityHeader.Id, "publishedvideo");
            form.Model.OutputMediaLibrary = defaultLibrary?.ToEntityHeader();

            return form;
        }

        [McpEndpoint("video-composition-template-get", Description = "get for video composition template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocompositiontemplate/{id}")]
        public async Task<DetailResponse<VideoCompositionTemplate>> GetVideoCompositionTemplateAsync(string id)
        {
            var template = await _manager.GetVideoCompositionTemplateAsync(id, OrgEntityHeader, UserEntityHeader);
            return DetailResponse<VideoCompositionTemplate>.Create(template);
        }

        [McpEndpoint("video-composition-template-list", Description = "list for video composition template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocompositiontemplates")]
        public Task<ListResponse<VideoCompositionTemplateSummary>> GetVideoCompositionTemplatesAsync()
        {
            return _manager.GetVideoCompositionTemplatesForOrgAsync(OrgEntityHeader, UserEntityHeader, GetListRequestFromHeader());
        }

        [McpEndpoint("video-composition-template-key-in-use", Description = "key in use for video composition template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocompositiontemplate/{key}/keyinuse")]
        public Task<bool> GetVideoCompositionTemplateKeyInUseAsync(string key)
        {
            return _manager.QueryKeyInUseAsync(key, OrgEntityHeader);
        }

        [McpEndpoint("video-composition-template-create", Description = "create for video composition template in the authenticated organization. Save draft; does not render or publish.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videocompositiontemplate")]
        public Task<InvokeResult> AddVideoCompositionTemplateAsync([FromBody] VideoCompositionTemplate template)
        {
            return _manager.AddVideoCompositionTemplateAsync(template, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-template-from-composition", Description = "from composition for video composition template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videocompositiontemplate/fromcomposition/{compositionId}")]
        public Task<InvokeResult<VideoCompositionTemplate>> CreateVideoCompositionTemplateFromCompositionAsync(string compositionId, [FromBody] CreateVideoCompositionTemplateFromCompositionRequest request)
        {
            return _manager.CreateFromCompositionAsync(compositionId, request, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-template-update", Description = "Update the complete existing record. GET first and preserve unchanged fields, identifiers, server-managed state and history.", FamilyId = "media")]
        [Authorize]
        [HttpPut("/api/media/videocompositiontemplate")]
        public Task<InvokeResult> UpdateVideoCompositionTemplateAsync([FromBody] VideoCompositionTemplate template)
        {
            SetUpdatedProperties(template);
            return _manager.UpdateVideoCompositionTemplateAsync(template, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-template-delete", Description = "delete for video composition template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpDelete("/api/media/videocompositiontemplate/{id}")]
        public Task<InvokeResult> DeleteVideoCompositionTemplateAsync(string id)
        {
            return _manager.DeleteVideoCompositionTemplateAsync(id, OrgEntityHeader, UserEntityHeader);
        }
    }
}
