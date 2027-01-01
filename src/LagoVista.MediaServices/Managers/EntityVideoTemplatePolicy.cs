using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Managers;
using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using System;
using System.Threading;
using System.Threading.Tasks;
using static LagoVista.Core.Models.AuthorizeResult;

namespace LagoVista.MediaServices.Managers
{
    public sealed class EntityVideoTemplatePolicy : ManagerBase, IEntityVideoTemplatePolicy
    {
        private readonly IEntityVideoTemplateDefaultsRepo _repo;
        private readonly IVideoCompositionTemplateManager _templates;
        private readonly EntityVideoCompositionManager _entities;

        public EntityVideoTemplatePolicy(IEntityVideoTemplateDefaultsRepo repo, IVideoCompositionTemplateManager templates,
            EntityVideoCompositionManager entities, IAdminLogger logger, IAppConfig config,
            IDependencyManager dependencies, ISecurity security) : base(logger, config, dependencies, security)
        { _repo = repo; _templates = templates; _entities = entities; }

        private static string RecordId(string orgId)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("entity-video-template-defaults:" + orgId.ToLowerInvariant())), 0, 16).Replace("-", "");
        }

        private static EntityVideoTemplateDefaults NewRecord(EntityHeader org, EntityHeader user) => new EntityVideoTemplateDefaults
        {
            Id = RecordId(org.Id), EntityType = nameof(EntityVideoTemplateDefaults), OwnerOrganization = org, Name = "Entity Video Template Defaults", Key = "entity-video-template-defaults",
            CreatedBy = user, CreationDate = UtcTimestamp.Now, LastUpdatedBy = user, LastUpdatedDate = UtcTimestamp.Now
        };

        public async Task<EntityVideoTemplateDefaults> GetAsync(EntityHeader org, EntityHeader user)
        {
            var existing = await _repo.GetAsync(org.Id);
            var result = existing ?? NewRecord(org, user);
            await AuthorizeAsync(result, AuthorizeActions.Read, user, org);
            return result;
        }

        private async Task<bool> ValidAsync(string id, bool portrait, EntityHeader org, EntityHeader user)
            => String.IsNullOrWhiteSpace(id) || EntityVideoTemplateDefaults.IsValidSelection(
                await _templates.GetVideoCompositionTemplateAsync(id, org, user), portrait);

        public async Task<InvokeResult> SaveAsync(EntityVideoTemplateDefaults defaults, EntityHeader org, EntityHeader user)
        {
            if (defaults == null) return InvokeResult.FromError("Template defaults are required.");
            var existing = await _repo.GetAsync(org.Id);
            var record = existing ?? NewRecord(org, user);
            await AuthorizeAsync(record, existing == null ? AuthorizeActions.Create : AuthorizeActions.Update, user, org);
            if (existing != null && !String.Equals(existing.ETag, defaults.ETag, StringComparison.Ordinal))
                return InvokeResult.FromError("Defaults changed. Refresh and retry.");
            if (!await ValidAsync(defaults.TrexelLandscapeTemplateId, false, org, user) ||
                !await ValidAsync(defaults.TrexelPortraitTemplateId, true, org, user) ||
                !await ValidAsync(defaults.BusinessCapabilityLandscapeTemplateId, false, org, user) ||
                !await ValidAsync(defaults.BusinessCapabilityPortraitTemplateId, true, org, user))
                return InvokeResult.FromError("Select active templates matching their orientations.");
            record.TrexelLandscapeTemplateId = defaults.TrexelLandscapeTemplateId;
            record.TrexelPortraitTemplateId = defaults.TrexelPortraitTemplateId;
            record.BusinessCapabilityLandscapeTemplateId = defaults.BusinessCapabilityLandscapeTemplateId;
            record.BusinessCapabilityPortraitTemplateId = defaults.BusinessCapabilityPortraitTemplateId;
            record.LastUpdatedBy = user;
            record.LastUpdatedDate = UtcTimestamp.Now;
            if (existing == null) await _repo.AddAsync(record); else await _repo.UpdateAsync(record);
            return InvokeResult.Success;
        }

        public async Task<InvokeResult> SaveOverridesAsync(string entityType, string entityId, EntityVideoTemplateOverrides overrides,
            EntityHeader org, EntityHeader user, CancellationToken ct)
        {
            if (overrides == null || (entityType != "VirtualTeamMember" && entityType != "BusinessCapability"))
                return InvokeResult.FromError("Entity and overrides are required.");
            var source = await _entities.GetSourceAsync(entityType, entityId, org, user, ct);
            if (source == null) return InvokeResult.FromError("Entity not found.");
            await _entities.AuthorizeProductionAsync(source, org, user);
            if (!await ValidAsync(overrides.LandscapeTemplateOverrideId, false, org, user) ||
                !await ValidAsync(overrides.PortraitTemplateOverrideId, true, org, user))
                return InvokeResult.FromError("Select active templates matching their orientations.");
            var info = source.Source.VideoCompositionInfo ?? new EntityVideoCompositionInfo();
            info.LandscapeTemplateOverrideId = overrides.LandscapeTemplateOverrideId;
            info.PortraitTemplateOverrideId = overrides.PortraitTemplateOverrideId;
            return await _entities.PatchVideoCompositionInfoAsync(entityType, entityId, info, org, user, ct);
        }
    }
}
