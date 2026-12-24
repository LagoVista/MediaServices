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
    public class VideoAvatarController : LagoVistaBaseController
    {
        private readonly IVideoAvatarManager _manager;

        public VideoAvatarController(IVideoAvatarManager manager, UserManager<AppUser> userManager, IAdminLogger logger) : base(userManager, logger)
        {
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        }

        [McpEndpoint("video-avatar-factory", Description = "Create an unsaved draft template; does not render or publish.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videoavatar/factory")]
        public DetailResponse<VideoAvatar> CreateVideoAvatar()
        {
            var form = DetailResponse<VideoAvatar>.Create();
            SetAuditProperties(form.Model);
            SetOwnedProperties(form.Model);
            return form;
        }

        [McpEndpoint("video-avatar-get", Description = "get for video avatar in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videoavatar/{id}")]
        public async Task<DetailResponse<VideoAvatar>> GetVideoAvatarAsync(string id)
        {
            var avatar = await _manager.GetVideoAvatarAsync(id, OrgEntityHeader, UserEntityHeader);
            return DetailResponse<VideoAvatar>.Create(avatar);
        }

        [McpEndpoint("video-avatar-list", Description = "list for video avatar in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/videoavatars")]
        public Task<ListResponse<VideoAvatarSummary>> GetVideoAvatarsAsync()
        {
            return _manager.GetVideoAvatarsForOrgAsync(OrgEntityHeader, UserEntityHeader, GetListRequestFromHeader());
        }

        [McpEndpoint("video-avatar-create", Description = "create for video avatar in the authenticated organization. Save draft; does not render or publish.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoavatar")]
        public Task<InvokeResult<VideoAvatar>> AddVideoAvatarAsync([FromBody] VideoAvatar avatar)
        {
            SetAuditProperties(avatar);
            return _manager.AddVideoAvatarAsync(avatar, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-avatar-update", Description = "Update the complete existing record. GET first and preserve unchanged fields, identifiers, server-managed state and history.", FamilyId = "media")]
        [Authorize]
        [HttpPut("/api/media/videoavatar")]
        public Task<InvokeResult<VideoAvatar>> UpdateVideoAvatarAsync([FromBody] VideoAvatar avatar)
        {
            SetUpdatedProperties(avatar);
            return _manager.UpdateVideoAvatarAsync(avatar, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-avatar-delete", Description = "delete for video avatar in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpDelete("/api/media/videoavatar/{id}")]
        public Task<InvokeResult> DeleteVideoAvatarAsync(string id)
        {
            return _manager.DeleteVideoAvatarAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-avatar-delete-failed-look", Description = "delete failed look for video avatar in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpDelete("/api/media/videoavatar/{id}/look/{lookId}")]
        public Task<InvokeResult<VideoAvatar>> DeleteFailedVideoAvatarLookAsync(string id, string lookId)
        {
            return _manager.DeleteFailedVideoAvatarLookAsync(id, lookId, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-avatar-provider-ensure", Description = "provider ensure for video avatar in the authenticated organization. May initiate billable provider work; obtain explicit authorization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoavatar/{id}/provider/ensure")]
        public Task<InvokeResult<VideoAvatar>> EnsureProviderAvatarAsync(string id)
        {
            return _manager.EnsureProviderAvatarAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-avatar-provider-status", Description = "provider status for video avatar in the authenticated organization. Refresh only; does not submit a new render.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoavatar/{id}/provider/status")]
        public Task<InvokeResult<VideoAvatar>> RefreshProviderAvatarStatusAsync(string id)
        {
            return _manager.RefreshProviderAvatarStatusAsync(id, OrgEntityHeader, UserEntityHeader);
        }

        [McpEndpoint("video-avatar-provider-reconcile", Description = "provider reconcile for video avatar in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/videoavatar/{id}/provider/reconcile")]
        public Task<InvokeResult<VideoAvatar>> ReconcileProviderAvatarAsync(string id)
        {
            return _manager.ReconcileProviderAvatarAsync(id, OrgEntityHeader, UserEntityHeader);
        }
    }
}