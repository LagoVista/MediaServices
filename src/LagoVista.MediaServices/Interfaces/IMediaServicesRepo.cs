// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 6360dd9a5358d8b908f25c3a0cac7d64169bb94c2cc082262562c696781b6f2c
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Models;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Interfaces
{
    public interface IMediaServicesRepo
    {
        Task<InvokeResult> AddMediaAsync(byte[] data, string org, string fileName, string contentType);
        Task<InvokeResult<byte[]>> GetMediaAsync(string blobReferenceName, string org);
        Task<InvokeResult<string>> GetMediaReadUrlAsync(string blobReferenceName, string org, System.Threading.CancellationToken cancellationToken = default);
        Task<InvokeResult<string>> GetMediaReadUrlAsync(string blobReferenceName, string org, VideoProcessorStorageUrlScope scope, System.Threading.CancellationToken cancellationToken = default);
        Task<InvokeResult<string>> GetMediaReadUrlAsync(string blobReferenceName, string org, System.TimeSpan lifetime, VideoProcessorStorageUrlScope scope, System.Threading.CancellationToken cancellationToken = default);
        Task<MediaResource> GetMediaResourceRecordAsync(string id);
        Task<MediaResource> GetMediaResourceForMoveAsync(string id);
        Task MoveMediaResourceRecordAsync(MediaResource resource);
        Task<MediaResource> TryGetMediaResourceRecordAsync(string id);
        Task DeleteMediaRecordAsync(string id);
        Task DeleteMediaAsync(string blobReferenceName, string orgId);

        Task AddMediaResourceRecordAsync(MediaResource resource);
        Task<ListResponse<MediaResourceSummary>> GetResourcesAsync(string orgId, ListRequest listRequest);
        Task<ListResponse<MediaResourceSummary>> GetResourcesForLibraryAsync(string orgId, string libraryId, ListRequest listRequest);
        Task<ListResponse<MediaResourceSummary>> GetImmediateChildrenAsync(string orgId, string libraryId, string parentFolderId, ListRequest listRequest);
        Task<ListResponse<MediaResourceSummary>> GetResourcesForMediaTypeKeyLibrary(string orgId, string mediaTypeKey, ListRequest listRequest);
        Task UpdateMediaResourceRecordAsync(MediaResource updated);

        Task AddOrUpdateMediaResourceAsync(MediaResource record);
        Task<InvokeResult<string>> AddToContainerAsync(byte[] data, string containerName, string fileName, string contentType, bool isPublic);
    }
}
