using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Models;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Interfaces
{
    public interface IEntityVideoTemplateDefaultsRepo
    {
        Task<EntityVideoTemplateDefaults> GetAsync(string orgId);
        Task AddAsync(EntityVideoTemplateDefaults defaults);
        Task UpdateAsync(EntityVideoTemplateDefaults defaults);
    }

    public interface IEntityVideoTemplatePolicy
    {
        Task<EntityVideoTemplateDefaults> GetAsync(EntityHeader org, EntityHeader user);
        Task<InvokeResult> SaveAsync(EntityVideoTemplateDefaults defaults, EntityHeader org, EntityHeader user);
        Task<InvokeResult> SaveOverridesAsync(string entityType, string entityId, EntityVideoTemplateOverrides overrides, EntityHeader org, EntityHeader user, CancellationToken ct);
    }
}
