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
    public class VideoCompositionBlockTemplateController : LagoVistaBaseController
    {
        private readonly IVideoCompositionBlockTemplateManager _manager;

        public VideoCompositionBlockTemplateController(IVideoCompositionBlockTemplateManager manager, UserManager<AppUser> userManager, IAdminLogger logger) : base(userManager, logger)
        {
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        }

        [McpEndpoint("video-composition-block-template-factory", Description = "Create an unsaved draft template; does not render or publish.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/blocktemplate/factory")]
        public DetailResponse<VideoCompositionBlockTemplate> CreateVideoCompositionBlockTemplate()
        {
            var form = DetailResponse<VideoCompositionBlockTemplate>.Create();
            form.Model.Name = "New Block Template";
            form.Model.Key = "block-template-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            SetAuditProperties(form.Model);
            SetOwnedProperties(form.Model);
            return form;
        }

        [McpEndpoint("video-composition-block-template-from-block", Description = "from block for video composition block template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videocomposition/blocktemplate/fromblock")]
        public Task<DetailResponse<VideoCompositionBlockTemplate>> CreateVideoCompositionBlockTemplateFromBlockAsync([FromBody] CreateVideoCompositionBlockTemplateRequest request)
        {
            return _manager.CreateTemplateFromBlockAsync(request, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-block-template-update-from-block", Description = "update from block for video composition block template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpPut("/api/media/videocomposition/blocktemplate/{id}/fromblock")]
        public Task<InvokeResult> UpdateVideoCompositionBlockTemplateFromBlockAsync(string id, [FromBody] UpdateVideoCompositionBlockTemplateFromBlockRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            return _manager.UpdateVideoCompositionBlockTemplateFromBlockAsync(id, request.Block, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-block-template-block-from-template", Description = "block from template for video composition block template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/blocktemplate/{id}/block")]
        public Task<DetailResponse<VideoCompositionBlock>> CreateVideoCompositionBlockFromTemplateAsync(string id)
        {
            return _manager.CreateBlockFromTemplateAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-block-template-block-reference-from-template", Description = "block reference from template for video composition block template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/blocktemplate/{id}/block-reference")]
        public Task<DetailResponse<VideoCompositionBlock>> CreateVideoCompositionBlockReferenceFromTemplateAsync(string id)
        {
            return _manager.CreateBlockReferenceFromTemplateAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-block-template-get", Description = "get for video composition block template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/blocktemplate/{id}")]
        public async Task<DetailResponse<VideoCompositionBlockTemplate>> GetVideoCompositionBlockTemplateAsync(string id)
        {
            var template = await _manager.GetVideoCompositionBlockTemplateAsync(id, OrgEntityHeader, UserEntityHeader);
            return DetailResponse<VideoCompositionBlockTemplate>.Create(template);
        }

        [McpEndpoint("video-composition-block-template-list", Description = "list for video composition block template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/blocktemplates")]
        public Task<ListResponse<VideoCompositionBlockTemplateSummary>> GetVideoCompositionBlockTemplatesAsync()
        {
            return _manager.GetVideoCompositionBlockTemplatesForOrgAsync(OrgEntityHeader, UserEntityHeader, GetListRequestFromHeader());
        }

        [McpEndpoint("video-composition-block-template-key-in-use", Description = "key in use for video composition block template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videocomposition/blocktemplate/{key}/keyinuse")]
        public Task<bool> GetVideoCompositionBlockTemplateKeyInUseAsync(string key)
        {
            return _manager.QueryKeyInUseAsync(key, OrgEntityHeader);
        }

        [McpEndpoint("video-composition-block-template-create", Description = "create for video composition block template in the authenticated organization. Save draft; does not render or publish.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videocomposition/blocktemplate")]
        public Task<InvokeResult> AddVideoCompositionBlockTemplateAsync([FromBody] VideoCompositionBlockTemplate template)
        {
            return _manager.AddVideoCompositionBlockTemplateAsync(template, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-block-template-update", Description = "Update the complete existing record. GET first and preserve unchanged fields, identifiers, server-managed state and history.", FamilyId = "media")]
        [Authorize]
        [HttpPut("/api/media/videocomposition/blocktemplate")]
        public Task<InvokeResult> UpdateVideoCompositionBlockTemplateAsync([FromBody] VideoCompositionBlockTemplate template)
        {
            SetUpdatedProperties(template);
            return _manager.UpdateVideoCompositionBlockTemplateAsync(template, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-composition-block-template-delete", Description = "delete for video composition block template in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpDelete("/api/media/videocomposition/blocktemplate/{id}")]
        public Task<InvokeResult> DeleteVideoCompositionBlockTemplateAsync(string id)
        {
            return _manager.DeleteVideoCompositionBlockTemplateAsync(id, OrgEntityHeader, UserEntityHeader);
        }
    }
}
