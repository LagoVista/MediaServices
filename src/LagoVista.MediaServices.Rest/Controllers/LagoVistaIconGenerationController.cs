using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.IoT.Web.Common.Attributes;
using LagoVista.MediaServices.Managers;
using Microsoft.Extensions.Configuration;
using LagoVista.IoT.Web.Common.Controllers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models.Icons;
using LagoVista.UserAdmin.Models.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Rest.Controllers
{
    public class LagoVistaIconGenerationController : LagoVistaBaseController
    {
        private readonly IMediaServicesConnectionSettings _settings;
        private readonly IConfiguration _configuration;
        private readonly ILagoVistaIconGenerationManager _iconGenerationManager;
        private readonly ILagoVistaEntityInstanceIconGenerationManager _manager;

        public LagoVistaIconGenerationController(UserManager<AppUser> userManager, IAdminLogger logger, ILagoVistaEntityInstanceIconGenerationManager manager, ILagoVistaIconGenerationManager iconGenerationManager, IMediaServicesConnectionSettings settings, IConfiguration configuration) : base(userManager, logger)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
            _iconGenerationManager = iconGenerationManager ?? throw new ArgumentNullException(nameof(iconGenerationManager));
        }

        [SystemAdmin]
        [ConfirmedUser]
        [Authorize]
        [McpEndpoint("semantic-icon-prompt", FamilyId = "sys", DevOnly = true, Description = "Build the existing semantic icon prompt without generating or publishing an asset.")]
        [HttpPost("/sys/api/media/icons/semantic/prompt")]
        public InvokeResult<string> BuildMcpPrompt([FromBody] LagoVistaIconGenerationRequest request)
            => BuildPrompt(request);

        [SystemAdmin]
        [ConfirmedUser]
        [Authorize]
        [McpEndpoint("semantic-icon-generate", FamilyId = "sys", DevOnly = true, Description = "Generate and publish a semantic icon using the existing style and pipeline. Requires an explicitly authorized icon storage account. Shared catalog assets are visible to DEV and LIVE. Returns published asset URLs and metadata; does not change menus.")]
        [HttpPost("/sys/api/media/icons/semantic/generate")]
        public Task<InvokeResult<LagoVistaIconPublishResult>> GenerateMcpAsync([FromBody] LagoVistaIconGenerationRequest request)
        {
            if (!HasAuthorizedMcpStorage())
                return Task.FromResult(InvokeResult<LagoVistaIconPublishResult>.FromError(McpStorageError));

            if (request != null)
                request.CdnBaseUrl = null;
            return GenerateAsync(request);
        }

        [SystemAdmin]
        [ConfirmedUser]
        [Authorize]
        [McpEndpoint("semantic-icon-publish", FamilyId = "sys", DevOnly = true, Description = "Publish an existing semantic icon image via the existing publisher in explicitly authorized icon storage. Returns published asset URLs and metadata; does not change menus.")]
        [HttpPost("/sys/api/media/icons/semantic/publish")]
        public Task<InvokeResult<LagoVistaIconPublishResult>> PublishMcpAsync([FromBody] LagoVistaIconAssetPublishRequest request)
        {
            if (!HasAuthorizedMcpStorage())
                return Task.FromResult(InvokeResult<LagoVistaIconPublishResult>.FromError(McpStorageError));

            if (request != null)
            {
                request.CdnBaseUrl = null;
                if (request.GenerationRequest != null)
                    request.GenerationRequest.CdnBaseUrl = null;
            }
            return PublishAsync(request);
        }

        [SystemAdmin]
        [ConfirmedUser]
        [Authorize]
        [McpEndpoint("semantic-icon-instance-generate", FamilyId = "sys", DevOnly = true, Description = "Generate an instance icon with existing entity metadata and organization namespace in explicitly authorized icon storage. Shared catalog icons retain their portable lago-icon reference. Does not apply the icon to the entity.")]
        [HttpPost("/sys/api/media/icons/semantic/instance/generate")]
        public async Task<InvokeResult<LagoVistaGeneratedInstanceIconResult>> GenerateMcpInstanceAsync([FromBody] LagoVistaGeneratedInstanceIconRequest request)
        {
            if (!HasAuthorizedMcpStorage())
                return InvokeResult<LagoVistaGeneratedInstanceIconResult>.FromError(McpStorageError);

            var result = await GenerateInstanceIconAsync(request);
            if (result.Successful && result.Result != null && !LagoVistaIconMcpStorageGuard.IsSharedCatalogAccount(_settings.IconStorageConnection?.AccountId))
                result.Result.IconReference = result.Result.PreviewUrl;
            return result;
        }

        private const string McpStorageError = "Semantic icon MCP writes require a matching authorized storage account and configured write credentials. Configure SemanticIcons:AuthorizedMcpStorageAccount and IconStorageConnection. No asset was written.";

        private bool HasAuthorizedMcpStorage()
            => !String.IsNullOrWhiteSpace(_settings.IconStorageConnection?.AccessKey)
                && LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount(_settings.IconStorageConnection?.AccountId,
                    _configuration["SemanticIcons:AuthorizedMcpStorageAccount"],
                    _configuration["SemanticIcons:DevMcpStorageAccount"]);

        [HttpPost("/api/media/icons/semantic/prompt")]
        public InvokeResult<string> BuildPrompt([FromBody] LagoVistaIconGenerationRequest request)
        {
            return _iconGenerationManager.BuildPrompt(request);
        }

        [HttpPost("/api/media/icons/semantic/generate")]
        public Task<InvokeResult<LagoVistaIconPublishResult>> GenerateAsync([FromBody] LagoVistaIconGenerationRequest request)
        {
            return _iconGenerationManager.GenerateAsync(request, OrgEntityHeader, UserEntityHeader);
        }

        [HttpPost("/api/media/icons/semantic/publish")]
        public Task<InvokeResult<LagoVistaIconPublishResult>> PublishAsync([FromBody] LagoVistaIconAssetPublishRequest publishRequest)
        {
            return _iconGenerationManager.PublishAsync(publishRequest, OrgEntityHeader, UserEntityHeader);
        }


        [HttpPost("/api/media/icons/semantic/instance/generate")]
        public Task<InvokeResult<LagoVistaGeneratedInstanceIconResult>> GenerateInstanceIconAsync([FromBody] LagoVistaGeneratedInstanceIconRequest request)
        {
            return _manager.GenerateInstanceIconAsync(request, OrgEntityHeader, UserEntityHeader);
        }
    }
}
