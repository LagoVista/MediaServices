using LagoVista.Core.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Models
{
    public interface IEntityVideoCatalog
    {
        Task<IEnumerable<EntityBase>> ListAsync(string type, string orgId);
        Task<EntityBase> LoadAsync(string type, string id);
    }
}
