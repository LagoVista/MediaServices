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
    public class EntityVideoCompositionController : LagoVistaBaseController
    {
        [Authorize]
        [HttpGet("/api/media/entityvideotemplatedefaults")]
        public Task<EntityVideoTemplateDefaults> GetTemplateDefaultsAsync([FromServices] IEntityVideoTemplatePolicy policy)
            => policy.GetAsync(OrgEntityHeader, UserEntityHeader);

        [Authorize]
        [HttpPost("/api/media/entityvideotemplatedefaults")]
        public Task<InvokeResult> SaveTemplateDefaultsAsync([FromBody] EntityVideoTemplateDefaults defaults, [FromServices] IEntityVideoTemplatePolicy policy)
            => policy.SaveAsync(defaults, OrgEntityHeader, UserEntityHeader);

        [Authorize]
        [HttpPut("/api/media/entityvideocomposition/{entityType}/{entityId}/templateoverrides")]
        public Task<InvokeResult> SaveTemplateOverridesAsync(string entityType, string entityId, [FromBody] EntityVideoTemplateOverrides overrides,
            [FromServices] IEntityVideoTemplatePolicy policy, CancellationToken ct = default)
            => policy.SaveOverridesAsync(entityType, entityId, overrides, OrgEntityHeader, UserEntityHeader, ct);

        [Authorize]
        [HttpPost("/api/media/entityvideorun")]
        public Task<InvokeResult<EntityVideoRun>> StartVideoRunAsync([FromBody] EntityVideoAction action, [FromServices] IEntityVideoRuns runs, CancellationToken ct = default)
            => runs.StartAsync(action, OrgEntityHeader, UserEntityHeader, ct);

        // Separate route: an older host must reject post-presenter completion, not fall back to paid generation.
        [Authorize]
        [HttpPost("/api/media/entityvideocompletion")]
        public Task<InvokeResult<EntityVideoRun>> CompleteVideoAsync([FromBody] EntityVideoAction action, [FromServices] IEntityVideoRuns runs, CancellationToken ct = default)
        {
            action.PostPresenterOnly = true;
            action.PrepareMediaOnly = false;
            action.TemplatesOnly = false;
            return runs.StartAsync(action, OrgEntityHeader, UserEntityHeader, ct);
        }

        [Authorize]
        [HttpPost("/api/media/entityvideobatch")]
        public Task<InvokeResult<EntityVideoBatch>> StartBatchAsync([FromBody] EntityVideoBatchRequest request, [FromServices] IEntityVideoRuns runs, CancellationToken ct = default)
            => runs.StartBatchAsync(request, OrgEntityHeader, UserEntityHeader, ct);

        [Authorize]
        [HttpGet("/api/media/entityvideobatches")]
        public async Task<ListResponse<EntityVideoBatch>> GetBatchesAsync([FromServices] IEntityVideoRuns runs, CancellationToken ct = default)
            => ListResponse<EntityVideoBatch>.Create(GetListRequestFromHeader(), await runs.ListBatchesAsync(OrgEntityHeader, ct));

        [Authorize]
        [HttpGet("/api/media/entityvideobatch/{batchId}")]
        public Task<InvokeResult<EntityVideoBatch>> GetBatchAsync(string batchId, [FromServices] IEntityVideoRuns runs, CancellationToken ct = default)
            => runs.GetBatchAsync(batchId, OrgEntityHeader, ct);

        [Authorize]
        [HttpPost("/api/media/entityvideobatch/{batchId}/retry/{runId}")]
        public Task<InvokeResult<EntityVideoRun>> RetryBatchItemAsync(string batchId, string runId, [FromServices] IEntityVideoRuns runs, CancellationToken ct = default)
            => runs.RetryBatchItemAsync(batchId, runId, OrgEntityHeader, UserEntityHeader, ct);

        [Authorize]
        [HttpGet("/api/media/entityvideoruns")]
        public async Task<ListResponse<EntityVideoRun>> GetVideoRunsAsync([FromServices] IEntityVideoRuns runs, CancellationToken ct = default)
            => ListResponse<EntityVideoRun>.Create(GetListRequestFromHeader(), await runs.ListAsync(OrgEntityHeader, ct));

        private readonly IEntityVideoCompositionManager _manager;
        private readonly IEntityVideoProductionOrchestrator _productionOrchestrator;

        public EntityVideoCompositionController(IEntityVideoCompositionManager manager, IEntityVideoProductionOrchestrator productionOrchestrator, UserManager<AppUser> userManager, IAdminLogger logger) : base(userManager, logger)
        {
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
            _productionOrchestrator = productionOrchestrator ?? throw new ArgumentNullException(nameof(productionOrchestrator));
        }

        [McpEndpoint("entity-video-composition-sources", Description = "sources for entity video composition in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/entityvideocomposition/sources/{entityType}")]
        public Task<ListResponse<EntityVideoCompositionSummary>> GetSourcesAsync(string entityType, CancellationToken cancellationToken = default)
        {
            return _manager.GetSourcesAsync(entityType, OrgEntityHeader, UserEntityHeader, GetListRequestFromHeader(), cancellationToken);
        }

        [McpEndpoint("entity-video-composition-source-get", Description = "source get for entity video composition in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpGet("/api/media/entityvideocomposition/source/{entityType}/{entityId}")]
        public Task<EntityVideoCompositionSource> GetSourceAsync(string entityType, string entityId, CancellationToken cancellationToken = default)
        {
            return _manager.GetSourceAsync(entityType, entityId, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }

        [McpEndpoint("entity-video-composition-create", Description = "create for entity video composition in the authenticated organization. Save draft; does not render or publish.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/entityvideocomposition")]
        public Task<InvokeResult<VideoComposition>> CreateCompositionAsync([FromBody] CreateEntityVideoCompositionRequest request, CancellationToken cancellationToken = default)
        {
            if (String.Equals(request?.EntityType, "BusinessCapability", StringComparison.OrdinalIgnoreCase))
                return _manager.CreateCapabilityCompositionAsync(request, OrgEntityHeader, UserEntityHeader, cancellationToken);

            return _manager.CreateCompositionAsync(request, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }

        [McpEndpoint("entity-video-composition-sync", Description = "sync for entity video composition in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/entityvideocomposition/{entityType}/{entityId}/sync")]
        public Task<InvokeResult<VideoComposition>> SyncCompositionAsync(string entityType, string entityId, CancellationToken cancellationToken = default, string deliverableId = null)
        {
            return _manager.SyncCompositionAsync(entityType, entityId, OrgEntityHeader, UserEntityHeader, cancellationToken, deliverableId);
        }

        [McpEndpoint("entity-video-composition-production-prepare", Description = "production prepare for entity video composition in the authenticated organization. May initiate billable provider work; obtain explicit authorization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/entityvideocomposition/production")]
        public Task<InvokeResult<EntityVideoProductionWorkspace>> PrepareProductionAsync([FromBody] PrepareEntityVideoProductionRequest request, CancellationToken cancellationToken = default)
        {
            if (String.Equals(request?.EntityType, "BusinessCapability", StringComparison.OrdinalIgnoreCase))
                return _manager.PrepareCapabilityProductionAsync(request, OrgEntityHeader, UserEntityHeader, cancellationToken);

            return _productionOrchestrator.PrepareAsync(request, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }

        [McpEndpoint("entity-video-composition-from-production", Description = "from production for entity video composition in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpPost("/api/media/entityvideocomposition/from-production")]
        public Task<InvokeResult<EntityVideoProductionWorkspace>> CreateCompositionFromProductionAsync([FromBody] CreateEntityVideoCompositionFromProductionRequest request, CancellationToken cancellationToken = default)
        {
            return _productionOrchestrator.CreateCompositionAsync(request, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }

        [McpEndpoint("entity-video-composition-info-update", Description = "info update for entity video composition in the authenticated organization.", FamilyId = "media")]
        [Authorize]
        [HttpPut("/api/media/entityvideocomposition/{entityType}/{entityId}/info")]
        public Task<InvokeResult> PatchVideoCompositionInfoAsync(string entityType, string entityId, [FromBody] PatchEntityVideoCompositionInfoRequest request, CancellationToken cancellationToken = default)
        {
            return _manager.PatchVideoCompositionInfoAsync(entityType, entityId, request?.VideoCompositionInfo, OrgEntityHeader, UserEntityHeader, cancellationToken);
        }
    }
}
