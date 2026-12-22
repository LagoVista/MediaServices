// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 826c150e8f7f6fcafa4cd121967be2dacecb4fb698f8cde9e5ed0fe1b5015706
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.CloudStorage.DocumentDB;
using LagoVista.CloudStorage.Interfaces;
using LagoVista.Core;
using LagoVista.Core.Interfaces;
using System.Linq;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.PlatformSupport;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.CloudRepos
{
    public class MediaServicesRepo : DocumentDBRepoBase<MediaResource>, IMediaServicesRepo
    {
        private readonly ILogger _logger;
        private readonly ICloudFileStorageClient _fileStorage;
        private readonly ICacheProvider _cacheProvider;
        private readonly INotificationPublisher _notificationPublisher;
        private readonly IDocumentStorageClient _mediaStorage;

        public MediaServicesRepo(ICloudFileStorageClient fileStorage, IDocumentCloudCachedServices services, INotificationPublisher notificationPublisher) : base(services)
        {
            _logger = services.AdminLogger;
            _mediaStorage = services.DocumentStorageClientProvider.GetClient();
            _cacheProvider = services.CacheProvider ?? throw new ArgumentNullException(nameof(services.CacheProvider));
            _notificationPublisher = notificationPublisher ?? throw new ArgumentNullException(nameof(notificationPublisher));
            _fileStorage = fileStorage ?? throw new ArgumentNullException(nameof(fileStorage));
        }

        private static string GetStorageContainerName(string suffix, string prefix = "dtresource-")
        {
            if (String.IsNullOrWhiteSpace(suffix))
                throw new ArgumentNullException(nameof(suffix));

            return $"{prefix}{suffix}".ToLowerInvariant();
        }

        public async Task AddMediaResourceRecordAsync(MediaResource resource)
        {
            var change = await WithHierarchyLockAsync(resource.OwnerOrganization?.Id, async () =>
            {
                await ValidateHierarchyAsync(resource, null);
                await CreateDocumentAsync(resource);
                return MediaResourceChangedNotification.Create(null, resource);
            });
            await PublishResourceChangedAsync(change);
        }

        // Serialize hierarchy checks and writes across hosts, including callers that write
        // through the repository directly. Use the existing token-owned cache lock.
        private async Task<MediaResourceChangedNotification> WithHierarchyLockAsync(string orgId, Func<Task<MediaResourceChangedNotification>> action)
        {
            if (String.IsNullOrWhiteSpace(orgId))
                throw new InvalidOperationException("A media resource organization is required.");

            var key = $"media-resource:hierarchy:{orgId}".ToLowerInvariant();
            var token = Guid.NewGuid().ToString("N");
            var acquired = false;
            try
            {
                for (var attempt = 0; attempt < 20 && !acquired; attempt++)
                {
                    acquired = await _cacheProvider.AttemptAcquireLockAsync(key, token, TimeSpan.FromMinutes(5));
                    if (!acquired) await Task.Delay(100);
                }

                if (!acquired)
                    throw new InvalidOperationException("The media library is being modified. Retry the operation.");

                return await action();
            }
            catch (Exception ex)
            {
                _logger.AddCustomEvent(LogLevel.Error, "MediaResourceHierarchyWrite", ex.Message, orgId.ToKVP("organizationId"));
                throw;
            }
            finally
            {
                if (acquired)
                {
                    try
                    {
                        if (!await _cacheProvider.ReleaseLockAsync(key, token))
                            _logger.AddCustomEvent(LogLevel.Error, "MediaResourceHierarchyLockRelease",
                                "The hierarchy lock token was no longer owned at release.", orgId.ToKVP("organizationId"));
                    }
                    catch (Exception ex)
                    {
                        _logger.AddCustomEvent(LogLevel.Error, "MediaResourceHierarchyLockRelease", ex.Message, orgId.ToKVP("organizationId"));
                    }
                }
            }
        }

        private async Task ValidateHierarchyAsync(MediaResource resource, MediaResource previous)
        {
            if (previous != null)
            {
                if (previous.OwnerOrganization?.Id != resource.OwnerOrganization?.Id)
                    throw new InvalidOperationException("A media resource cannot change organizations.");
                if (previous.IsFolder != resource.IsFolder)
                    throw new InvalidOperationException("A folder cannot be converted to or from a media file.");
                if (previous.IsFolder && previous.MediaLibrary?.Id != resource.MediaLibrary?.Id)
                    throw new InvalidOperationException("Moving folders between libraries is not supported.");
            }

            if (resource.IsFolder && String.IsNullOrWhiteSpace(resource.MediaLibrary?.Id))
                throw new InvalidOperationException("A folder must belong to a media library.");

            if (resource.ParentFolder == null) return;
            if (String.IsNullOrWhiteSpace(resource.MediaLibrary?.Id) || String.IsNullOrWhiteSpace(resource.ParentFolder.Id))
                throw new InvalidOperationException("A parent folder and media library ID are required.");

            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { resource.Id };
            var parentId = resource.ParentFolder.Id;
            while (!String.IsNullOrWhiteSpace(parentId))
            {
                if (!visited.Add(parentId))
                    throw new InvalidOperationException("A resource cannot be placed inside itself or one of its descendants.");

                // Bypass cached document reads for the hierarchy invariant.
                var parent = await GetDocumentAsync(parentId, null, false);
                if (parent == null || parent.IsDeleted == true || !parent.IsFolder ||
                    parent.OwnerOrganization?.Id != resource.OwnerOrganization?.Id ||
                    parent.MediaLibrary?.Id != resource.MediaLibrary?.Id)
                    throw new InvalidOperationException("The parent must be an existing folder in the same organization and media library.");

                if (parentId == resource.ParentFolder.Id)
                    resource.ParentFolder = parent.ToEntityHeader();

                parentId = parent.ParentFolder?.Id;
            }
        }

        private async Task SaveResourceAsync(MediaResource resource, bool allowCreate, bool forceCheckEtag = false)
        {
            var change = await WithHierarchyLockAsync(resource.OwnerOrganization?.Id, async () =>
            {
                var previous = await GetDocumentAsync(resource.Id, null, false);
                if (previous == null)
                {
                    if (!allowCreate)
                        throw new InvalidOperationException("The media resource no longer exists.");
                    await ValidateHierarchyAsync(resource, null);
                    await CreateDocumentAsync(resource);
                    return MediaResourceChangedNotification.Create(null, resource);
                }

                if (previous.IsDeleted == true)
                    throw new InvalidOperationException("The media resource has been deleted.");

                await ValidateHierarchyAsync(resource, previous);
                var hierarchyEdit = previous.IsFolder || previous.ParentFolder != null || resource.ParentFolder != null;
                await UpsertDocumentAsync(resource, checkEtag: forceCheckEtag || hierarchyEdit);
                return MediaResourceChangedNotification.Create(previous, resource);
            });
            await PublishResourceChangedAsync(change);
        }

        // All record mutation paths (REST, MCP, worker and direct repo callers)
        // publish here once, after successful persistence. A library entity channel
        // avoids broadcasting private metadata to an entire organization.
        private async Task PublishResourceChangedAsync(MediaResourceChangedNotification change)
        {
            var libraries = new[] { change.LibraryId, change.PreviousLibraryId }
                .Where(id => !String.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var libraryId in libraries)
            {
                try
                {
                    await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Entity, $"media-library:{change.OrganizationId}:{libraryId}",
                        MediaResourceChangedNotification.MessageText, change);
                }
                catch (Exception ex)
                {
                    _logger.AddCustomEvent(LogLevel.Error, "MediaResourceChangedNotification_Publish",
                        ex.Message, change.EventId.ToKVP("eventId"), change.ResourceId.ToKVP("resourceId"),
                        libraryId.ToKVP("libraryId"));
                }
            }
        }

        public async Task<InvokeResult> AddMediaAsync(byte[] data, string orgId, string fileName, string contentType)
        {
            var sw = Stopwatch.StartNew();
            var result = await _fileStorage.AddFileAsync(GetStorageContainerName(orgId), fileName, data, contentType);

            if (result.Successful)
            {
                _logger.AddCustomEvent(
                    LogLevel.Message,
                    "MediaServicesRepo_AddMediaAsync",
                    $"Uploaded file {fileName} to S3 storage in {sw.Elapsed.TotalMilliseconds}ms.",
                    sw.Elapsed.TotalMilliseconds.ToString().ToKVP("ms"),
                    contentType.ToKVP("contentType"));
            }

            return result.ToInvokeResult();
        }

        public async Task<InvokeResult<string>> AddToContainerAsync(byte[] data, string containerName, string fileName, string contentType, bool isPublic)
        {
            // Public/private bucket policy is an infrastructure concern for S3/SeaweedFS.
            // Keep the flag for contract compatibility without leaking provider-specific ACL APIs here.
            _ = isPublic;

            var sw = Stopwatch.StartNew();
            var result = await _fileStorage.AddFileAsync(GetStorageContainerName(containerName, String.Empty), fileName, data, contentType);
            if (!result.Successful)
                return InvokeResult<string>.FromInvokeResult(result.ToInvokeResult());

            _logger.AddCustomEvent(
                LogLevel.Message,
                "MediaServicesRepo_AddToContainerAsync",
                $"Uploaded file {fileName} to S3 storage in {sw.Elapsed.TotalMilliseconds}ms.",
                sw.Elapsed.TotalMilliseconds.ToString().ToKVP("ms"),
                contentType.ToKVP("contentType"));

            return InvokeResult<string>.Create(result.Result.ToString());
        }

        public async Task<InvokeResult> UpdateMediaAsync(byte[] data, string orgId, string fileName, string contentType)
        {
            var result = await _fileStorage.AddFileAsync(GetStorageContainerName(orgId), fileName, data, contentType);
            return result.ToInvokeResult();
        }

        public Task AddOrUpdateMediaResourceAsync(MediaResource updated)
        {
            return SaveResourceAsync(updated, true);
        }

        public Task<MediaResource> GetMediaResourceForMoveAsync(string id) => GetDocumentAsync(id, null, false);

        public Task MoveMediaResourceRecordAsync(MediaResource resource) => SaveResourceAsync(resource, false, true);

        public Task UpdateMediaResourceRecordAsync(MediaResource updated)
        {
            return SaveResourceAsync(updated, false);
        }

        public async Task<MediaResource> TryGetMediaResourceRecordAsync(string id)
        {
            var record = await this.GetDocumentAsync(id, false);
            if (record == null)
                return null;

            if (string.IsNullOrEmpty(record.CurrentRevision) && record.IsFileUpload)
            {
                var timeStamp = UtcTimestamp.Now;
                if (record.History.Count > 0)
                {
                    record.CurrentRevision = record.History[0].Id;
                }
                else
                {
                    var history = new MediaResourceHistory()
                    {
                        CreatedBy = record.CreatedBy,
                        CreationDate = timeStamp,
                        FileName = record.FileName,
                        MimeType = record.MimeType,
                        ContentSize = record.ContentSize,
                        ContentSha256 = record.ContentSha256,
                        Height = record.Height,
                        Name = $"Revision 1",
                        Width = record.Width,
                        Id = Guid.NewGuid().ToId(),
                        StorageReferenceName = record.StorageReferenceName
                    };

                    record.CurrentRevision = history.Id;
                    record.History.Add(history);
                }
                record.LastUpdatedDate = timeStamp;
                await SaveResourceAsync(record, false);
            }

            return record;
        }

        public async Task<MediaResource> GetMediaResourceRecordAsync(string id)
        {
            var record = await this.GetDocumentAsync(id);
            if (string.IsNullOrEmpty(record.CurrentRevision) && record.IsFileUpload)
            {
                var timeStamp = UtcTimestamp.Now;
                if (record.History.Count > 0)
                {
                    record.CurrentRevision = record.History[0].Id;
                }
                else
                {
                    var history = new MediaResourceHistory()
                    {
                        CreatedBy = record.CreatedBy,
                        CreationDate = timeStamp,
                        FileName = record.FileName,
                        MimeType = record.MimeType,
                        ContentSize = record.ContentSize,
                        ContentSha256 = record.ContentSha256,
                        Height = record.Height,
                        Name = $"Revision 1",
                        Width = record.Width,
                        Id = Guid.NewGuid().ToId(),
                        StorageReferenceName = record.StorageReferenceName
                    };

                    record.CurrentRevision = history.Id;
                    record.History.Add(history);
                }
                record.LastUpdatedDate = timeStamp;
                await SaveResourceAsync(record, false);
            }

            return record;
        }

        public async Task DeleteMediaRecordAsync(string id)
        {
            var existing = await GetDocumentAsync(id, null, false);
            if (existing == null || existing.IsDeleted == true)
                throw new InvalidOperationException("The media resource no longer exists.");

            var change = await WithHierarchyLockAsync(existing.OwnerOrganization?.Id, async () =>
            {
                var current = await GetDocumentAsync(id, null, false);
                if (current == null || current.IsDeleted == true)
                    throw new InvalidOperationException("The media resource no longer exists.");
                if (current.IsFolder)
                {
                    var children = await QuerySummaryAsync<MediaResourceSummary, MediaResource>(
                        item => item.ParentFolder != null && item.ParentFolder.Id == id,
                        item => item.Id, new ListRequest { PageIndex = 1, PageSize = 1, ShowDrafts = true });
                    if (!children.Successful)
                        throw new InvalidOperationException("Could not check whether the folder is empty.");
                    if (children.Model.Any())
                        throw new InvalidOperationException("The folder is not empty.");
                }

                await DeleteDocumentAsync(id);
                return MediaResourceChangedNotification.Create(current, null);
            });
            await PublishResourceChangedAsync(change);
        }

        public Task<InvokeResult<string>> GetMediaReadUrlAsync(string blobReferenceName, string org, System.Threading.CancellationToken cancellationToken = default)
        {
            return GetMediaReadUrlAsync(blobReferenceName, org, VideoProcessorStorageUrlScope.Public, cancellationToken);
        }

        public Task<InvokeResult<string>> GetMediaReadUrlAsync(string blobReferenceName, string org, VideoProcessorStorageUrlScope scope, System.Threading.CancellationToken cancellationToken = default)
        {
            return GetMediaReadUrlAsync(blobReferenceName, org, TimeSpan.FromHours(1), scope, cancellationToken);
        }

        public async Task<InvokeResult<string>> GetMediaReadUrlAsync(string blobReferenceName, string org, TimeSpan lifetime, VideoProcessorStorageUrlScope scope, System.Threading.CancellationToken cancellationToken = default)
        {
            if (String.IsNullOrWhiteSpace(blobReferenceName))
                return InvokeResult<string>.FromError("A media storage reference name is required.");

            if (String.IsNullOrWhiteSpace(org))
                return InvokeResult<string>.FromError("An organization ID is required.");

            if (lifetime <= TimeSpan.Zero)
                return InvokeResult<string>.FromError("A positive media read URL lifetime is required.");

            cancellationToken.ThrowIfCancellationRequested();

            var result = await _fileStorage.CreateReadUrlAsync(
                GetStorageContainerName(org),
                blobReferenceName,
                lifetime,
                scope == VideoProcessorStorageUrlScope.Internal ? CloudStorageUrlScope.Internal : CloudStorageUrlScope.Public);

            if (!result.Successful)
            {
                _logger.AddCustomEvent(LogLevel.Error, "MediaStorageReadFailed",
                    $"Operation=CreateReadUrl, Bucket={GetStorageContainerName(org)}, StorageKey={blobReferenceName}, TraceId={Activity.Current?.Id}");
                return InvokeResult<string>.FromInvokeResult(result.ToInvokeResult());
            }

            return InvokeResult<string>.Create(result.Result.ToString());
        }

        public async Task<InvokeResult<byte[]>> GetMediaAsync(string blobReferenceName, string org)
        {
            var sw = Stopwatch.StartNew();
            var result = await _fileStorage.GetFileAsync(GetStorageContainerName(org), blobReferenceName);

            if (!result.Successful)
            {
                _logger.AddCustomEvent(LogLevel.Error, "MediaStorageReadFailed",
                    $"Operation=Download, Bucket={GetStorageContainerName(org)}, StorageKey={blobReferenceName}, TraceId={Activity.Current?.Id}");
                return InvokeResult<byte[]>.FromInvokeResult(result.ToInvokeResult());
            }

            var ms = sw.Elapsed.TotalMilliseconds;
            var timings = new List<ResultTiming>
            {
                new ResultTiming() { Key = "GetS3Object", Ms = ms }
            };

            return InvokeResult<byte[]>.Create(result.Result, timings);
        }

        public Task<ListResponse<MediaResourceSummary>> GetResourcesForLibraryAsync(string orgId, string libraryId, ListRequest listRequest)
        {
            return base.QuerySummaryAsync<MediaResourceSummary, MediaResource>(qry => (qry.IsPublic == true || qry.OwnerOrganization.Id == orgId) && qry.MediaLibrary.Id == libraryId && (qry.ResourceType == null || qry.ResourceType.Id != MediaResource.DeviceResourceTypes_Folder), med => med.Name, listRequest);
        }

        public async Task<ListResponse<MediaResourceSummary>> GetImmediateChildrenAsync(string orgId, string libraryId, string parentFolderId, ListRequest listRequest)
        {
            // Use a unique sort key for repeatable offset pages. A null parent also
            // matches legacy documents with no ParentFolder in Mongo storage.
            var response = parentFolderId == null
                ? await QuerySummaryAsync<MediaResourceSummary, MediaResource>(
                    item => item.OwnerOrganization.Id == orgId && item.MediaLibrary.Id == libraryId && item.ParentFolder == null,
                    item => item.Id, listRequest)
                : await QuerySummaryAsync<MediaResourceSummary, MediaResource>(
                    item => item.OwnerOrganization.Id == orgId && item.MediaLibrary.Id == libraryId &&
                        item.ParentFolder != null && item.ParentFolder.Id == parentFolderId,
                    item => item.Id, listRequest);
            if (!response.Successful || response.Model == null) return response;
            var folders = response.Model.Where(item => item.IsFolder).ToList();
            if (folders.Count == 0) return response;
            var folderIds = folders.Select(item => item.Id.ToString()).ToArray();
            // One lookup for the page; only folder records are read, not media bytes.
            var children = await _mediaStorage.QueryAsync<MediaResource>(item =>
                item.OwnerOrganization.Id == orgId && item.MediaLibrary.Id == libraryId &&
                item.IsDeleted != true && !item.IsDraft &&
                item.ResourceType != null && item.ResourceType.Id == MediaResource.DeviceResourceTypes_Folder &&
                item.ParentFolder != null && folderIds.Contains(item.ParentFolder.Id));
            var expandable = new HashSet<string>((children ?? Enumerable.Empty<MediaResource>()).Select(item => item.ParentFolder.Id));
            foreach (var folder in folders)
                folder.HasChildFolders = expandable.Contains(folder.Id.ToString());
            return response;
        }

        public Task<ListResponse<MediaResourceSummary>> GetResourcesForMediaTypeKeyLibrary(string orgId, string mediaTypeKey, ListRequest listRequest)
        {
            return base.QuerySummaryAsync<MediaResourceSummary, MediaResource>(qry => (qry.IsPublic == true || qry.OwnerOrganization.Id == orgId) && qry.MediaTypeKey == mediaTypeKey && (qry.ResourceType == null || qry.ResourceType.Id != MediaResource.DeviceResourceTypes_Folder), med => med.Name, listRequest);
        }

        public async Task DeleteMediaAsync(string blobReferenceName, string orgId)
        {
            var result = await _fileStorage.DeleteFileAsync(GetStorageContainerName(orgId), blobReferenceName);
            if (!result.Successful)
            {
                _logger.AddCustomEvent(
                    LogLevel.Warning,
                    "MediaServicesRepo_DeleteMediaAsync",
                    "Could not delete media from S3 storage.",
                    blobReferenceName.ToKVP("storageReferenceName"),
                    orgId.ToKVP("organizationId"));
            }
        }

        public Task<ListResponse<MediaResourceSummary>> GetResourcesAsync(string orgId, ListRequest listRequest)
        {
            return QuerySummaryAsync<MediaResourceSummary, MediaResource>(qry => qry.OwnerOrganization.Id == orgId && (qry.ResourceType == null || qry.ResourceType.Id != MediaResource.DeviceResourceTypes_Folder), qry => qry.Name, listRequest);
        }
    }
}
