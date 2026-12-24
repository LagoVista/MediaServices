using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.IoT.Web.Common.Attributes;
using LagoVista.IoT.Web.Common.Controllers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using LagoVista.MediaServices.Services;
using LagoVista.UserAdmin.Models.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Rest.Controllers
{
    [ConfirmedUser]
    public class VideoProviderController : LagoVistaBaseController
    {
        private readonly IHeyGenVideoService _heyGenVideoService;

        public VideoProviderController(IHeyGenVideoService heyGenVideoService, UserManager<AppUser> userManager, IAdminLogger logger) : base(userManager, logger)
        {
            _heyGenVideoService = heyGenVideoService ?? throw new ArgumentNullException(nameof(heyGenVideoService));
        }

        [McpEndpoint("video-provider-heygen-voices", Description = "heygen voices for video provider in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/video/providers/heygen/voices")]
        public Task<InvokeResult<HeyGenVoiceListResult>> GetHeyGenVoicesAsync([FromQuery] string language, [FromQuery] string gender, [FromQuery] string type, [FromQuery] string token, [FromQuery] string engine)
        {
            var request = new HeyGenVoiceListRequest
            {
                Engine = engine,
                Language = language,
                Gender = gender,
                Type = type,
                Token = token,
                Limit = 50
            };

            return _heyGenVideoService.GetVoicesAsync(request);
        }

        [HttpPost("/api/media/video/providers/heygen/speech/preview")]
        public Task<InvokeResult<HeyGenSpeechPreviewResult>> GenerateHeyGenSpeechPreviewAsync([FromBody] HeyGenSpeechPreviewRequest request)
        {
            return _heyGenVideoService.GenerateSpeechPreviewAsync(request);
        }
    }
}