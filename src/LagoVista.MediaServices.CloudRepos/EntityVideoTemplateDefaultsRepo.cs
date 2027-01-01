using LagoVista.CloudStorage.DocumentDB;
using LagoVista.CloudStorage.Interfaces;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using System.Linq;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.CloudRepos
{
    public sealed class EntityVideoTemplateDefaultsRepo : DocumentDBRepoBase<EntityVideoTemplateDefaults>, IEntityVideoTemplateDefaultsRepo
    {
        public EntityVideoTemplateDefaultsRepo(IDocumentCloudCachedServices services) : base(services) { }

        public async Task<EntityVideoTemplateDefaults> GetAsync(string orgId)
            => (await QueryAsync(x => x.OwnerOrganization.Id == orgId)).SingleOrDefault();

        public Task AddAsync(EntityVideoTemplateDefaults defaults) => CreateDocumentAsync(defaults);
        public Task UpdateAsync(EntityVideoTemplateDefaults defaults) => UpsertDocumentAsync(defaults, checkEtag: true);
    }
}
