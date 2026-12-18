// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: cbe212271f2e5925ab837494b8dd27dd1139c6513ddef4adb5176aba65ac3499
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.CloudStorage;
using LagoVista.CloudStorage.DocumentDB;
using LagoVista.CloudStorage.Interfaces;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.CloudRepos
{
    public class MediaLibraryRepo : DocumentDBRepoBase<MediaLibrary>, IMediaLibraryRepo
    {
        private readonly IDocumentStorageClient _mediaStorage;

        public MediaLibraryRepo(IDocumentCloudCachedServices services) : base(services)
        {
            _mediaStorage = services.DocumentStorageClientProvider.GetClient();
        }

        public Task AddMediaLibraryAsync(MediaLibrary mediaLibrary)
        {
            return this.CreateDocumentAsync(mediaLibrary);
        }

        public async Task<bool> HasMediaResourcesAsync(string libraryId)
        {
            var resources = await _mediaStorage.QueryAsync<MediaResource>(item =>
                item.IsDeleted != true && item.MediaLibrary != null && item.MediaLibrary.Id == libraryId);
            return resources.Any();
        }

        public Task DeleteStateMachineAsync(string id)
        {
            return this.DeleteDocumentAsync(id);
        }

        public async Task<ListResponse<MediaLibrarySummary>> GetMediaLibrariesForCustomerAsync(string orgId, string customerId, ListRequest listRequest)
        {
            var response = await base.QuerySummaryAsync<MediaLibrarySummary, MediaLibrary>(qry => qry.Customer.Id == customerId && qry.OwnerOrganization.Id == orgId, med => med.Name, listRequest);
            return await PopulateFolderHintsAsync(orgId, response);
        }

        public async Task<ListResponse<MediaLibrarySummary>> GetMediaLibrariesForOrgsAsync(string orgId, ListRequest listRequest)
        {
            var response = await base.QuerySummaryAsync<MediaLibrarySummary, MediaLibrary>(qry => qry.IsPublic == true || qry.OwnerOrganization.Id == orgId, med => med.Name, listRequest);
            return await PopulateFolderHintsAsync(orgId, response);
        }

        private async Task<ListResponse<MediaLibrarySummary>> PopulateFolderHintsAsync(string orgId, ListResponse<MediaLibrarySummary> response)
        {
            if (!response.Successful || response.Model == null || !response.Model.Any()) return response;
            var libraryIds = response.Model.Select(item => item.Id.ToString()).ToArray();
            var roots = await _mediaStorage.QueryAsync<MediaResource>(item =>
                item.OwnerOrganization.Id == orgId && item.IsDeleted != true && !item.IsDraft &&
                item.ResourceType != null && item.ResourceType.Id == MediaResource.DeviceResourceTypes_Folder &&
                item.ParentFolder == null && item.MediaLibrary != null && libraryIds.Contains(item.MediaLibrary.Id));
            var expandable = new HashSet<string>((roots ?? Enumerable.Empty<MediaResource>()).Select(item => item.MediaLibrary.Id));
            foreach (var library in response.Model)
                library.HasChildFolders = expandable.Contains(library.Id.ToString());
            return response;
        }

        public Task<MediaLibrary> GetMediaLibraryAsync(string id)
        {
            return this.GetDocumentAsync(id);
        }

        public async Task<MediaLibrary> GetMediaLibraryByKeyAsync(string orgId, string key)
        {
            var items = await base.QueryAsync(attr => (attr.OwnerOrganization.Id == orgId) && attr.Key == key);
            return items.FirstOrDefault();
        }

        public async Task<bool> QueryKeyInUseAsync(string key, string orgId)
        {
            var items = await base.QueryAsync(attr => (attr.OwnerOrganization.Id == orgId || attr.IsPublic == true) && attr.Key == key);
            return items.Any(); 
        }

        public Task UpdateMediaLibraryAsync(MediaLibrary mediaLibrary)
        {
            return UpsertDocumentAsync(mediaLibrary);
        }
    }
}
