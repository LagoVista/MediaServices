// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 22076a3ccdb539e06a8b711beda312e2cfc7e8c44b07503ae79924284e64baa0
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core;
using LagoVista.Core.Exceptions;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Managers;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using OpenTelemetry.Resources;
using RingCentral;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using static LagoVista.Core.Models.AuthorizeResult;

namespace LagoVista.MediaServices.Managers
{
    public class MediaServicesManager : ManagerBase, IMediaServicesManager
    {
        IMediaServicesRepo _mediaRepo;
        IMediaLibraryRepo _libraryRepo;
        ITextToSpeechService _textSpeechService;
        IAppConfig _appConfig;
        ICategoryManager _categoryManager;

        private readonly IAdminLogger _downloadLogger;

        public MediaServicesManager(IMediaServicesRepo mediaRepo, ICategoryManager categoryManager, IMediaLibraryRepo libraryRepo,ITextToSpeechService textToSpeechService, IAdminLogger logger, IAppConfig appConfig, IDependencyManager depmanager, ISecurity security) :
            base(logger, appConfig, depmanager, security)
        {
            _downloadLogger = logger;
            _mediaRepo = mediaRepo ?? throw new ArgumentNullException(nameof(mediaRepo));
            _libraryRepo = libraryRepo ?? throw new ArgumentNullException(nameof(libraryRepo));
            _textSpeechService = textToSpeechService ?? throw new ArgumentNullException(nameof(textToSpeechService));
            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _categoryManager = categoryManager ?? throw new ArgumentNullException(nameof(categoryManager));
        }

        private async Task ValidateFolderDestinationAsync(MediaResource resource, EntityHeader org, EntityHeader user)
        {
            if (resource.OwnerOrganization?.Id != org.Id || String.IsNullOrWhiteSpace(resource.MediaLibrary?.Id))
                throw new NotAuthorizedException("A folder or nested resource must belong to the active organization and a media library.");

            var library = await _libraryRepo.GetMediaLibraryAsync(resource.MediaLibrary.Id);
            if (library == null || library.OwnerOrganization?.Id != org.Id)
                throw new NotAuthorizedException("The selected media library does not belong to the active organization.");
            await AuthorizeAsync(library, AuthorizeActions.Read, user, org);
            resource.MediaLibrary = library.ToEntityHeader();

            if (resource.ParentFolder == null) return;
            var parent = await _mediaRepo.TryGetMediaResourceRecordAsync(resource.ParentFolder.Id);
            if (parent == null || parent.IsDeleted == true || !parent.IsFolder ||
                parent.OwnerOrganization?.Id != org.Id || parent.MediaLibrary?.Id != library.Id)
                throw new InvalidOperationException("The parent must be an existing folder in the same organization and media library.");
            await AuthorizeAsync(parent, AuthorizeActions.Read, user, org);
        }

        public async Task ValidateImageGenerationDestinationAsync(EntityHeader library, EntityHeader parentFolder, EntityHeader org, EntityHeader user)
        {
            var resource = new MediaResource
            {
                Id = Guid.NewGuid().ToId(),
                OwnerOrganization = org,
                CreatedBy = user,
                MediaLibrary = library,
                ParentFolder = parentFolder
            };
            await ValidateFolderDestinationAsync(resource, org, user);
            await AuthorizeAsync(resource, AuthorizeActions.Create, user, org);
            await AuthorizeAsync(user, org, "addDeviceTypeResource", $"{{mediaItemId:'{resource.Id}'}}");
        }

        private void GenerateDownloadLink(MediaResourceSummary summary)
        {
            if (!String.IsNullOrEmpty(summary.Link) &&
                !(Uri.TryCreate(summary.Link, UriKind.Absolute, out var absolute) &&
                  (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps)))
                summary.Link = $"{_appConfig.WebAddress.TrimEnd('/')}/{summary.Link.TrimStart('/')}";
        }

        public async Task<InvokeResult<MediaResourceSummary>> AddMediaResourceRecordAsync(MediaResource resource, EntityHeader org, EntityHeader user)
        {
            if (resource.IsFolder || resource.ParentFolder != null)
            {
                await ValidateFolderDestinationAsync(resource, org, user);
            }
            else if (resource.MediaLibrary != null && String.IsNullOrEmpty(resource.MediaLibrary.Text))
            {
                var library = await _libraryRepo.GetMediaLibraryAsync(resource.MediaLibrary.Id);
                resource.MediaLibrary.Text = library.Name;
            }

            if (resource.IsFolder)
                resource.IsFileUpload = false;
            else
                resource.SetContentType(resource.FileName);

            await AuthorizeAsync(resource, AuthorizeActions.Create, user, org);
            ValidationCheck(resource, Actions.Create);

            await _mediaRepo.AddMediaResourceRecordAsync(resource);
            var summary = resource.CreateSummary();
            GenerateDownloadLink(summary);
            return InvokeResult<MediaResourceSummary>.Create(summary);
        }

        public static byte[] ScaleImage(byte[] imageBytes, int maxWidth, int maxHeight, string fileType)
        {
            using (var image = Image.Load(imageBytes))
            {
                var ratioX = (double)maxWidth / image.Width;
                var ratioY = (double)maxHeight / image.Height;
                var ratio = Math.Min(ratioX, ratioY);

                var newWidth = (int)(image.Width * ratio);
                var newHeight = (int)(image.Height * ratio);

                image.Mutate(x => x.Resize(newWidth, newHeight));

                using (var ms = new MemoryStream())
                {
                    switch (fileType.ToLower())
                    {
                        case "png":
                            image.Save(ms, new PngEncoder());
                            break;
                        case "jpg":
                        case "jpeg":
                            image.Save(ms, new PngEncoder());
                            break;
                        case "webp":
                            image.Save(ms, new WebpEncoder());
                            break;
                    }
                    return ms.ToArray();
                }
            }
        }

        private static string ComputeSha256(byte[] bytes)
        {
            using (var sha256 = SHA256.Create())
            {
                return BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", String.Empty).ToLowerInvariant();
            }
        }


        public async Task<InvokeResult<MediaResource>> ResizeImageAsync(string id, string fileName, int width, int height, string fileType, EntityHeader org, EntityHeader user)
        {
            if(String.IsNullOrEmpty(fileType))
            {
                return InvokeResult<MediaResource>.FromError("File Type is required");
            }

            if(width < 0 || width > 12000 || height < 0 || height > 12000)
            {
                return InvokeResult<MediaResource>.FromError($"Height and Width must be greater than 0 and less than 12000, provided: width={width}, height={height}.");
            }

            switch(fileType)
            {
                case "png":
                case "jpg":
                case "jpeg":
                case "webp":
                    break;
                default: return InvokeResult<MediaResource>.FromError($"Only file types [png, jpg, jpeg, webp] are supported.");
            }

            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            if (resource.IsFolder)
                return InvokeResult<MediaResource>.FromError("Folders cannot contain media bytes.");
            var originalWidth = resource.Width;
            var originalHeight = resource.Height;

            if (org.Id != resource.OwnerOrganization.Id)
                throw new NotAuthorizedException("Not authorized to esize this image resource.");

            var mediaItem = await _mediaRepo.GetMediaAsync(resource.GetCurrentStorageReferenceName(), org.Id);
            if (!mediaItem.Successful)
            {
                throw new RecordNotFoundException("Media Contents", resource.GetCurrentStorageReferenceName());
            }

            var newBuffer = ScaleImage(mediaItem.Result, width, height, fileType);
            var newFileName = $"{fileName}.{fileType}";

            // this will generate a new storage reference name.
            resource.SetContentType(fileType);
            resource.LastUpdatedDate = UtcTimestamp.Now;
            resource.LastUpdatedBy = user;
            resource.ContentSize = newBuffer.Length;

            var history = new MediaResourceHistory()
            {
                StorageReferenceName = resource.StorageReferenceName,
                CreatedBy = user,
                Name = $"Revision {resource.History.Count + 1}",
                CreationDate = resource.LastUpdatedDate,
                FileName = newFileName,
                MimeType = resource.MimeType,
                ContentSize = newBuffer.LongLength,
                ContentSha256 = ComputeSha256(newBuffer),
                Width = width,
                Height = height,
                Notes = $"Resized from {originalWidth}x{originalHeight} to {width}x{height}",
            };

            resource.History.Insert(0, history);
            resource.CurrentRevision = history.Id;

            var upload = await _mediaRepo.AddMediaAsync(newBuffer, org.Id, history.StorageReferenceName, resource.MimeType);
            if (!upload.Successful)
                return InvokeResult<MediaResource>.FromInvokeResult(upload);

            resource.FileName = newFileName;
            resource.Width = width;
            resource.Height = height;

            await _mediaRepo.UpdateMediaResourceRecordAsync(resource);

            return InvokeResult<MediaResource>.Create(resource);
        }

        private async Task<MediaLibrary> CreateOrGetLibraryIfNecessary(string entityTypeName, UtcTimestamp timeStamp, EntityHeader org, EntityHeader user)
        {
            var library = await _libraryRepo.GetMediaLibraryByKeyAsync(org.Id, entityTypeName.ToLower());
            if (library == null)
            {
                library = new MediaLibrary();
                library.OwnerOrganization = org;
                library.CreatedBy = user;
                library.LastUpdatedBy = user;
                library.CreationDate = timeStamp;
                library.LastUpdatedDate = timeStamp;
                library.Name = $"{entityTypeName} Images";
                library.Key = $"{entityTypeName.ToLower()}";
                await _libraryRepo.AddMediaLibraryAsync(library);
            }

            return library;
        }

        public async Task<EntityHeader> CreateCategoryIfNecssary(string categoryKey, string categoryName, UtcTimestamp timeStamp, EntityHeader org, EntityHeader user)
        {
            Console.WriteLine("=========>>>> Create Category If Necessary!");

            var category = EntityHeader.Create(categoryKey, categoryKey, categoryName);

            var categories = await _categoryManager.GetCategoriesAsync(nameof(MediaResource).ToLower(), ListRequest.CreateForAll(), org, user);
            Console.WriteLine($"=========>>>> Found [{categories.Model.Count()}] records for {nameof(MediaResource).ToLower()} ");


            var existingCategory = categories.Model.FirstOrDefault(ctg => ctg.Key == categoryKey);
            if (existingCategory == null)
            {
                Console.WriteLine($"=========>>>> Did not find match for [{categoryKey}]");

                var newCategory = new Category()
                {
                    CreationDate = timeStamp,
                    LastUpdatedDate = timeStamp,
                    LastUpdatedBy = user,
                    Name = category.Text,
                    Key = category.Key,
                    CreatedBy = user,
                    OwnerOrganization = org,
                    CategoryType = nameof(MediaResource).ToLower(),
                    Category = category,
                };

                await _categoryManager.AddCategoryAsync(newCategory, org, user);

                Console.WriteLine($"=========>>>> Did not find match for [{categoryKey}]");

            }

            return category;
        }

        /// <summary>
        /// Store a proportionate preview alongside an uploaded still image.
        /// </summary>
        private async Task AddStillImageThumbnailAsync(MediaResource resource, MediaResourceHistory revision,
            byte[] original, EntityHeader org)
        {
            if (String.IsNullOrWhiteSpace(resource.MimeType) ||
                !resource.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
                resource.MimeType.Equals("image/gif", StringComparison.OrdinalIgnoreCase))
                return;

            using (var image = Image.Load(original))
            {
                resource.Width = image.Width;
                resource.Height = image.Height;
                revision.Width = image.Width;
                revision.Height = image.Height;
                var width = Math.Min(480, image.Width);
                var height = Math.Max(1, (int)Math.Round(image.Height * (double)width / image.Width));
                if (width != image.Width)
                    image.Mutate(x => x.Resize(width, height));

                using (var output = new MemoryStream())
                {
                    image.Save(output, new WebpEncoder());
                    var thumbnailName = $"{Guid.NewGuid().ToId()}.webp";
                    var result = await _mediaRepo.AddMediaAsync(output.ToArray(), org.Id, thumbnailName, "image/webp");
                    if (result.Successful)
                    {
                        revision.ThumbnailStorageReferenceName = thumbnailName;
                        resource.ThumbnailStorageReferenceName = thumbnailName;
                        resource.ThumbnailUrl = $"/api/media/resource/{org.Id}/{resource.Id}/thumbnail";
                    }
                }
            }
        }

        public Task<InvokeResult<MediaResource>> AddResourceMediaAsync(String id, Stream stream, string fileName, string contentType, EntityHeader org, EntityHeader user, bool saveResourceRecord = false, bool isPublic = false, 
            string license = "", string url = "", string responseId = "", string originalPrompt = "", string revisedPrompt = "", string entityTypeName = "", string entityFieldName = "", string size = "", string resourceName = "", ImageGenerationRequest imageGenerationRequest = null, string mediaLibraryId = "")
        {
            return AddResourceMediaCoreAsync(id, stream, fileName, contentType, org, user, saveResourceRecord, isPublic, license, url, responseId, originalPrompt, revisedPrompt, entityTypeName, entityFieldName, size, resourceName, imageGenerationRequest, mediaLibraryId, imageGenerationRequest?.ParentFolder?.Id);
        }

        public Task<InvokeResult<MediaResource>> AddResourceMediaToFolderAsync(string id, Stream stream, string fileName, string contentType, EntityHeader org, EntityHeader user, string resourceName, string mediaLibraryId, string parentFolderId)
        {
            return AddResourceMediaCoreAsync(id, stream, fileName, contentType, org, user, saveResourceRecord: true, resourceName: resourceName, mediaLibraryId: mediaLibraryId, parentFolderId: parentFolderId);
        }

        private async Task<InvokeResult<MediaResource>> AddResourceMediaCoreAsync(String id, Stream stream, string fileName, string contentType, EntityHeader org, EntityHeader user, bool saveResourceRecord = false, bool isPublic = false, 
            string license = "", string url = "", string responseId = "", string originalPrompt = "", string revisedPrompt = "", string entityTypeName = "", string entityFieldName = "", string size = "", string resourceName = "", ImageGenerationRequest imageGenerationRequest = null, string mediaLibraryId = "", string parentFolderId = null)
        {
            var timeStamp = UtcTimestamp.Now;

            MediaResource mediaResource = null;

            if (saveResourceRecord)
            {
                mediaResource = await _mediaRepo.TryGetMediaResourceRecordAsync(id);
            }

            if (mediaResource == null)
            {
                mediaResource = new MediaResource
                {
                    Id = id,
                    CreationDate = timeStamp,
                    LastUpdatedDate = timeStamp,
                    CreatedBy = user,
                    IsPublic = isPublic,
                    LastUpdatedBy = user,
                    OwnerOrganization = org
                };
            }
            else
            {
                await AuthorizeAsync(mediaResource, AuthorizeActions.Update, user, org);
                if (mediaResource.IsFolder)
                    return InvokeResult<MediaResource>.FromError("Folders cannot contain media bytes.");
                mediaResource.LastUpdatedDate = timeStamp;
                mediaResource.LastUpdatedBy = user;
                mediaResource.IsPublic = isPublic;
            }

            if (saveResourceRecord)
            {
                if (!String.IsNullOrWhiteSpace(resourceName))
                {
                    mediaResource.Name = resourceName.Trim();
                }
                else if (String.IsNullOrWhiteSpace(mediaResource.Name))
                {
                    mediaResource.Name = !String.IsNullOrWhiteSpace(fileName)
                        ? Path.GetFileNameWithoutExtension(fileName)
                        : $"Auto Inserted {DateTime.UtcNow}";
                }

                if (String.IsNullOrWhiteSpace(mediaResource.Key))
                {
                    mediaResource.Key = $"autoinserted{DateTime.UtcNow.Ticks}";
                }

                if (!String.IsNullOrWhiteSpace(mediaLibraryId))
                {
                    var mediaLibrary = await _libraryRepo.GetMediaLibraryAsync(mediaLibraryId);
                    if (mediaLibrary == null)
                    {
                        return InvokeResult<MediaResource>.FromError($"Could not find Media Library '{mediaLibraryId}'.");
                    }

                    if (mediaLibrary.OwnerOrganization == null || !String.Equals(mediaLibrary.OwnerOrganization.Id, org.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        return InvokeResult<MediaResource>.FromError("The selected Media Library does not belong to the active organization.");
                    }

                    mediaResource.MediaLibrary = mediaLibrary.ToEntityHeader();
                }
            }

            if (!String.IsNullOrEmpty(entityTypeName) && !String.IsNullOrEmpty(entityFieldName))
            {
                var categoryKey = $"{entityTypeName.ToLower()}{entityFieldName.ToLower()}";
                var categoryName = $"{entityTypeName} {entityFieldName}";
                mediaResource.MediaLibrary = (await CreateOrGetLibraryIfNecessary(entityTypeName, timeStamp, org, user)).ToEntityHeader();
                mediaResource.Category = await CreateCategoryIfNecssary(categoryKey, categoryName, timeStamp, org, user);
            }

            await AuthorizeAsync(user, org, "addDeviceTypeResource", $"{{mediaItemId:'{id}'}}");

            if (!String.IsNullOrWhiteSpace(parentFolderId))
            {
                if (String.IsNullOrWhiteSpace(mediaLibraryId))
                    return InvokeResult<MediaResource>.FromError("A destination media library is required.");
                if (mediaResource.ParentFolder != null && mediaResource.ParentFolder.Id != parentFolderId)
                    return InvokeResult<MediaResource>.FromError("Use the move operation to change an existing resource's folder.");

                mediaResource.ParentFolder = EntityHeader.Create(parentFolderId, "Folder");
                await ValidateFolderDestinationAsync(mediaResource, org, user);
                var parent = await _mediaRepo.GetMediaResourceRecordAsync(parentFolderId);
                mediaResource.ParentFolder = parent.ToEntityHeader();
            }

            // Also sets the blob reference name.
            mediaResource.SetContentType(contentType);
            if (mediaResource.MimeType == "application/octet-stream")
                mediaResource.SetContentType(fileName);

            if(mediaResource.ResourceType.Value == MediaResourceTypes.Other)
                mediaResource.ResourceType = EntityHeader<MediaResourceTypes>.Create(mediaResource.MimeType.StartsWith("image") ? MediaResourceTypes.Picture : MediaResourceTypes.Other);

            var bytes = new byte[stream.Length];
            stream.Position = 0;
            stream.Read(bytes, 0, (int)stream.Length);
            mediaResource.FileName = fileName;
            mediaResource.ContentSize = stream.Length;
            mediaResource.ImageGenerationRequest = imageGenerationRequest?.CreateSnapshot();

            if (!String.IsNullOrEmpty(size))
            {
                var part = size.Split('x');
                if (part.Length != 2)
                    return InvokeResult<MediaResource>.FromError($"Invalid Size: {size}");

                if (int.TryParse(part[0], out int w))
                {
                    mediaResource.Width = w;
                }
                else
                    return InvokeResult<MediaResource>.FromError($"Invalid Width on Size: {size}");

                if (int.TryParse(part[1], out int h))
                {
                    mediaResource.Height = h;
                }
                else
                    return InvokeResult<MediaResource>.FromError($"Invalid Heigth on Size: {size}");
            }

            var history = new MediaResourceHistory()
            {
                StorageReferenceName = mediaResource.StorageReferenceName,
                OriginalPrompt = originalPrompt,
                RevisedPrompt = revisedPrompt,
                ResponseId = responseId,
                CreatedBy = user,
                Name = "Revision 1",
                CreationDate = mediaResource.LastUpdatedDate,
                FileName = mediaResource.FileName,
                MimeType = mediaResource.MimeType,
                ContentSize = bytes.LongLength,
                ContentSha256 = ComputeSha256(bytes),
                Width = mediaResource.Width,
                Height = mediaResource.Height,
                ImageGenerationRequest = imageGenerationRequest?.CreateSnapshot(),
            };

            mediaResource.CurrentRevision = history.Id;
            mediaResource.History.Insert(0, history);

            var result = await _mediaRepo.AddMediaAsync(bytes, org.Id, mediaResource.StorageReferenceName, contentType);
            if (result.Successful)
            {
                await AddStillImageThumbnailAsync(mediaResource, history, bytes, org);
                if (saveResourceRecord)
                    await _mediaRepo.AddOrUpdateMediaResourceAsync(mediaResource);

                return InvokeResult<MediaResource>.Create(mediaResource);
            }
            else
            {
                return InvokeResult<MediaResource>.FromInvokeResult(result);
            }
        }

        public async Task<InvokeResult<MediaResource>> AddResourceMediaRevisionAsync(String id, Stream stream, string fileName, string contentType, EntityHeader org, EntityHeader user, bool saveResourceRecord = false, bool isPublic = false, string license = "", string url = ""
            , string responseId = "", string originalPrompt = "", string revisedPrompt = "", string size = "", ImageGenerationRequest imageGenerationRequest = null)
        {
            var mediaResource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            await AuthorizeAsync(mediaResource, AuthorizeActions.Update, user, org);
            if (mediaResource.IsFolder)
                return InvokeResult<MediaResource>.FromError("Folders cannot have revisions.");
            
            mediaResource.LastUpdatedDate = UtcTimestamp.Now;
            mediaResource.LastUpdatedBy = user;

            mediaResource.SetContentType(contentType);
            if (mediaResource.MimeType == "application/octet-stream")
                mediaResource.SetContentType(fileName);
            if (mediaResource.ResourceType.Value == MediaResourceTypes.Other)
                mediaResource.ResourceType = EntityHeader<MediaResourceTypes>.Create(mediaResource.MimeType.StartsWith("image") ? MediaResourceTypes.Picture : MediaResourceTypes.Other);

            var bytes = new byte[stream.Length];
            stream.Position = 0;
            stream.Read(bytes, 0, (int)stream.Length);
            mediaResource.FileName = fileName;
            mediaResource.ContentSize = stream.Length;
            mediaResource.ImageGenerationRequest = imageGenerationRequest?.CreateSnapshot();

            if (!String.IsNullOrEmpty(size))
            {
                var part = size.Split('x');
                if(part.Length != 2)
                    return InvokeResult<MediaResource>.FromError($"Invalid Size: {size}");
              
                if(int.TryParse(part[0], out int w))
                {
                    mediaResource.Width = w;
                }
                else
                    return InvokeResult<MediaResource>.FromError($"Invalid Width on Size: {size}");

                if (int.TryParse(part[1], out int h))
                {
                    mediaResource.Height = h;
                }
                else
                    return InvokeResult<MediaResource>.FromError($"Invalid Heigth on Size: {size}");
            }

            var history = new MediaResourceHistory()
            {
                StorageReferenceName = mediaResource.StorageReferenceName,
                OriginalPrompt = originalPrompt,
                RevisedPrompt = revisedPrompt,
                ResponseId = responseId,
                CreatedBy = user,
                CreationDate = mediaResource.LastUpdatedDate,
                FileName = mediaResource.FileName,
                MimeType = mediaResource.MimeType,
                ContentSize = bytes.LongLength,
                ContentSha256 = ComputeSha256(bytes),
                Name = $"Revision {mediaResource.History.Count + 1}",
                Width = mediaResource.Width,
                Height = mediaResource.Height,
                ImageGenerationRequest = imageGenerationRequest?.CreateSnapshot(),

            };

            mediaResource.CurrentRevision = history.Id;
            mediaResource.History.Insert(0, history);

            var result = await _mediaRepo.AddMediaAsync(bytes, org.Id, mediaResource.StorageReferenceName, contentType);
            if(result.Successful)
            {
                await AddStillImageThumbnailAsync(mediaResource, history, bytes, org);
                if (saveResourceRecord)
                {
                    await _mediaRepo.UpdateMediaResourceRecordAsync(mediaResource);
                }
          
                return InvokeResult<MediaResource>.Create(mediaResource);
            }
            else
            {
                return InvokeResult<MediaResource>.FromInvokeResult(result.ToInvokeResult());
            }
        }


        public async Task<InvokeResult<ImageDetails>> AddImageAsPngAsync(Stream stream, string containerName, bool isPublic, int width, int height)
        {
            var fileName = $"{Guid.NewGuid().ToId()}.png";

            var imageDetails = new ImageDetails()
            {
                Id = Guid.NewGuid().ToId(),
                Width = width,
                Height = height
            };

            var bytes = new byte[stream.Length];
            stream.Position = 0;
            stream.Read(bytes, 0, (int)stream.Length);

            var newBuffer = ScaleImage(bytes, width, height, "png");

            var result = await _mediaRepo.AddToContainerAsync(newBuffer, containerName, fileName, "image/png", isPublic);
            if (result.Successful)
            {
                imageDetails.ImageUrl = result.Result;
                return InvokeResult<ImageDetails>.Create(imageDetails);
            }
            else
            {
                return InvokeResult<ImageDetails>.FromInvokeResult(result.ToInvokeResult());
            }
        }

        public async Task<InvokeResult<MediaResource>> AddResourceMediaAsync(Uri url, string name, EntityHeader org, EntityHeader user, bool saveResourceRecord = false, bool isPublic = false, string license = "")
        {
            using (var client = new HttpClient())
            using (var response = await client.GetAsync(url))
            using (var stream = await response.Content.ReadAsStreamAsync())
            {   
                return await AddResourceMediaAsync(Guid.NewGuid().ToId(), stream, name, response.Content.Headers.ContentType.ToString(), org, user, saveResourceRecord, isPublic, license, url.ToString());
            }
        }

        public async Task<InvokeResult> DeleteMediaResourceAsync(string id, EntityHeader org, EntityHeader user)
        {
            var record = await _mediaRepo.GetMediaResourceRecordAsync(id);
            await AuthorizeAsync(record, AuthorizeActions.Delete, user, org);

            await _mediaRepo.DeleteMediaRecordAsync(id);

            if (record.IsFileUpload)
            {
                foreach(var history in record.History)
                {
                    await _mediaRepo.DeleteMediaAsync(history.StorageReferenceName, org.Id);
                }
            }

            return InvokeResult.Success;
        }

        public async Task<MediaResource> GetMediaResourceRecordAsync(string id, EntityHeader org, EntityHeader user)
        {
            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            await AuthorizeAsync(resource, AuthorizeActions.Read, user, org);
            if(!String.IsNullOrEmpty(resource.MimeType) && resource.MimeType.StartsWith("image"))
            {
                if(!resource.Width.HasValue)
                {
                    var media = await _mediaRepo.GetMediaAsync(resource.GetCurrentStorageReferenceName(), org.Id);
                    if(media.Successful)
                    {
                        var image = Image.Load(media.Result);
                        resource.Width = image.Width;
                        resource.Height = image.Height;
                        await _mediaRepo.UpdateMediaResourceRecordAsync(resource);
                    }
                }
            }

            return resource;
        }


        /// <summary>
        /// MCP gallery browsing uses a database-paged six-item summary query, then
        /// issues at most fifteen short-lived read-only URLs. The API never fetches image bytes.
        /// Audio, documents and videos without poster thumbnails produce type tiles.
        /// </summary>
        public async Task<InvokeResult<MediaGalleryPage>> GetMediaGalleryPageAsync(
            string libraryId, int pageIndex, EntityHeader org, EntityHeader user)
        {
            if (String.IsNullOrWhiteSpace(libraryId))
                return InvokeResult<MediaGalleryPage>.FromError("A Media Library ID is required.");
            if (pageIndex < 1 || pageIndex > 1000)
                return InvokeResult<MediaGalleryPage>.FromError("Gallery page must be between 1 and 1000.");
            if (org == null || String.IsNullOrWhiteSpace(org.Id))
                return InvokeResult<MediaGalleryPage>.FromError("Active organization is required.");

            const int pageSize = 15;
            var list = await GetMediaResourceSummariesAsync(
                libraryId, org.Id, ListRequest.Create(pageIndex, pageSize), user);
            if (!list.Successful)
                return InvokeResult<MediaGalleryPage>.FromInvokeResult(list.ToInvokeResult());

            var page = new MediaGalleryPage
            {
                LibraryId = libraryId,
                PageIndex = pageIndex,
                PageSize = pageSize,
                HasMore = list.HasMoreRecords
            };

            foreach (var summary in list.Model ?? Enumerable.Empty<MediaResourceSummary>())
            {
                var tile = new MediaGalleryItem
                {
                    Id = summary.Id,
                    Name = summary.Name,
                    ResourceType = summary.ResourceType,
                    MimeType = summary.MimeType,
                    ContentSize = summary.ContentSize,
                    Kind = MediaGalleryItem.DetectKind(
                        summary.MimeType, summary.ResourceType, summary.IsFileUpload, summary.ExternalUrl)
                };
                page.Items.Add(tile);

                // An audio/video/file type never causes a full media read. Video
                // receives a poster only when a real thumbnail storage ref exists.
                if (tile.Kind != "image" && tile.Kind != "video")
                    continue;

                // A summary deliberately excludes revision storage references. Do
                // bounded metadata reads (at most 15), never media byte reads.
                var resource = await _mediaRepo.TryGetMediaResourceRecordAsync(summary.Id);
                if (resource?.OwnerOrganization == null ||
                    !String.Equals(resource.OwnerOrganization.Id, org.Id, StringComparison.OrdinalIgnoreCase))
                    continue;

                await AuthorizeAsync(resource, AuthorizeActions.Read, user, org);
                var revision = resource.GetCurrentRevision();
                tile.RevisionId = revision?.Id ?? resource.CurrentRevision;
                tile.FileName = revision?.FileName ?? resource.FileName;
                var imageMime = revision?.MimeType ?? resource.MimeType;
                var thumbnailReference = revision?.ThumbnailStorageReferenceName ??
                    resource.ThumbnailStorageReferenceName;

                // Older uploaded images have no thumbnails. For this initial
                // gallery, permit a bounded original-image fallback directly from
                // storage. Never do this for video/audio or large image assets.
                if (String.IsNullOrWhiteSpace(thumbnailReference) &&
                    tile.Kind == "image" &&
                    MediaGalleryItem.AllowsOriginalFallback(
                        imageMime, revision?.ContentSize ?? resource.ContentSize, resource.IsFileUpload))
                {
                    thumbnailReference = revision?.StorageReferenceName ?? resource.StorageReferenceName;
                    tile.UsesOriginalAsPreview = !String.IsNullOrWhiteSpace(thumbnailReference);
                }

                if (String.IsNullOrWhiteSpace(thumbnailReference))
                    continue;

                var url = await _mediaRepo.GetMediaReadUrlAsync(
                    thumbnailReference, org.Id, TimeSpan.FromMinutes(10), VideoProcessorStorageUrlScope.Public);
                if (!url.Successful || !Uri.TryCreate(url.Result, UriKind.Absolute, out var uri) ||
                    uri.Scheme != Uri.UriSchemeHttps)
                    continue;

                // Restrict signed URLs to our configured storage delivery origins.
                // CSP independently enforces the same restriction inside the iframe.
                if (String.Equals(uri.Host, "storage-dev.nuviot.com", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(uri.Host, "storage.nuviot.com", StringComparison.OrdinalIgnoreCase))
                    tile.PreviewUrl = url.Result;
            }

            return InvokeResult<MediaGalleryPage>.Create(page);
        }

        public async Task<ListResponse<MediaResourceSummary>> GetMediaResourceSummariesAsync(string libraryId, string orgId, ListRequest listRequest, EntityHeader user)
        {
            await AuthorizeOrgAccessAsync(user, orgId, typeof(MediaResource));
            var results = await _mediaRepo.GetResourcesForLibraryAsync(orgId, libraryId, listRequest);
            foreach (var res in results.Model)
            {
                GenerateDownloadLink(res);
            }
            return results;
        }

        public async Task<ListResponse<MediaResourceSummary>> GetImmediateChildrenAsync(string libraryId, string parentFolderId, ListRequest listRequest, EntityHeader org, EntityHeader user)
        {
            await AuthorizeOrgAccessAsync(user, org.Id, typeof(MediaResource));
            if (String.IsNullOrWhiteSpace(libraryId))
                return ListResponse<MediaResourceSummary>.FromError("A media library ID is required.");

            var library = await _libraryRepo.GetMediaLibraryAsync(libraryId);
            if (library == null || library.OwnerOrganization?.Id != org.Id)
                throw new NotAuthorizedException("The selected media library does not belong to the active organization.");
            await AuthorizeAsync(library, AuthorizeActions.Read, user, org);

            parentFolderId = String.IsNullOrWhiteSpace(parentFolderId) ? null : parentFolderId;
            if (parentFolderId != null)
            {
                var parent = await _mediaRepo.TryGetMediaResourceRecordAsync(parentFolderId);
                if (parent == null || parent.IsDeleted == true || !parent.IsFolder ||
                    parent.OwnerOrganization?.Id != org.Id || parent.MediaLibrary?.Id != libraryId)
                    return ListResponse<MediaResourceSummary>.FromError("The parent must be an existing folder in the selected media library.");
                await AuthorizeAsync(parent, AuthorizeActions.Read, user, org);
            }

            listRequest = listRequest ?? ListRequest.Create(1, 100);
            listRequest.PageSize = listRequest.PageSize <= 0 || listRequest.PageSize == ListRequest.MaxPageSize
                ? 100 : Math.Min(listRequest.PageSize, 200);
            listRequest.PageIndex = Math.Max(1, listRequest.PageIndex);
            if (listRequest.PageIndex > Int32.MaxValue / listRequest.PageSize)
                return ListResponse<MediaResourceSummary>.FromError("The requested page is outside the supported range.");
            listRequest.ShowDeleted = false;
            listRequest.OrderBy = null;
            listRequest.OrderByDesc = null;

            var results = await _mediaRepo.GetImmediateChildrenAsync(org.Id, libraryId, parentFolderId, listRequest);
            if (results.Successful)
                foreach (var summary in results.Model)
                    GenerateDownloadLink(summary);
            return results;
        }

        public async Task<ListResponse<MediaResourceSummary>> GetMediaResourceSummariesAsync(ListRequest listRequest, EntityHeader org, EntityHeader user)
        {
            await AuthorizeOrgAccessAsync(user, org, typeof(MediaResource));
            var results = await _mediaRepo.GetResourcesAsync(org.Id, listRequest);
            foreach (var res in results.Model)
            {
                GenerateDownloadLink(res);
            }
            return results;
        }

        public async Task<ListResponse<MediaResourceSummary>> GetResourcesForMediaTypeKeyLibrary(string mediaTypeKey, string orgId, ListRequest listRequest, EntityHeader user)
        {
            await AuthorizeOrgAccessAsync(user, orgId, typeof(MediaResource));
            var results = await _mediaRepo.GetResourcesForMediaTypeKeyLibrary(orgId, mediaTypeKey, listRequest);
            foreach (var res in results.Model)
            {
                GenerateDownloadLink(res);
            }

            return results;
        }


        public async Task<MediaItemResponse> GetResourceMediaAsync(string id, EntityHeader org, EntityHeader user)
        {
            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            if (!resource.IsPublic && org.Id != resource.OwnerOrganization.Id)
                throw new NotAuthorizedException("Not authorized to download image resource.");

            if (resource.IsFolder)
                throw new RecordNotFoundException("Media File Contents", id);
            var mediaItem = await _mediaRepo.GetMediaAsync(resource.GetCurrentStorageReferenceName(), org.Id);
            if (!mediaItem.Successful)
            {
                throw new RecordNotFoundException(nameof(MediaResource), id);
            }

            return new MediaItemResponse()
            {
                ContentType = resource.MimeType,
                FileName = resource.FileName,
                ImageBytes = mediaItem.Result
            };
        }

        public async Task<MediaItemResponse> GetPublicThumbnailAsync(string orgId, string id)
        {
            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            if (resource == null || resource.OwnerOrganization?.Id != orgId || !resource.IsPublic)
                throw new RecordNotFoundException(nameof(MediaResource), id);

            var thumbnailName = resource.GetCurrentRevision()?.ThumbnailStorageReferenceName
                ?? resource.ThumbnailStorageReferenceName;
            if (String.IsNullOrWhiteSpace(thumbnailName))
                throw new RecordNotFoundException("Media Thumbnail", id);

            var thumbnail = await _mediaRepo.GetMediaAsync(thumbnailName, orgId);
            if (!thumbnail.Successful)
                throw new RecordNotFoundException("Media Thumbnail Contents", thumbnailName);

            return new MediaItemResponse
            {
                ImageBytes = thumbnail.Result,
                ContentType = "image/webp",
                FileName = $"{resource.Id}-thumbnail.webp"
            };
        }

        public Task<MediaItemResponse> GetPublicResourceRecordAsync(string orgId, string id, string lastModified = null)
        {
            return GetDownloadResourceRecordAsync(orgId, id, lastModified, null, null);
        }

        public async Task<MediaItemResponse> GetDownloadResourceRecordAsync(string orgId, string id, string lastModified, EntityHeader authenticatedOrg, EntityHeader authenticatedUser)
        {
            var response = new MediaItemResponse();

            var stopWatch = Stopwatch.StartNew();
            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            if (resource == null)
            {
                Console.WriteLine($"ERROR: Could not find media record for orgid: {orgId} - mediaid: {id}");
                throw new RecordNotFoundException(nameof(MediaResource), id);
            }

            // The URL organization must always match the resource owner, regardless of visibility.
            if (resource.OwnerOrganization == null ||
                !String.Equals(resource.OwnerOrganization.Id, orgId, StringComparison.OrdinalIgnoreCase))
            {
                throw new RecordNotFoundException(nameof(MediaResource), id);
            }

            // Anonymous downloads remain public-only. Private resources additionally require
            // an authenticated user in the owning organization and normal read authorization.
            if (!resource.IsPublic)
            {
                if (String.IsNullOrWhiteSpace(authenticatedOrg?.Id) ||
                    String.IsNullOrWhiteSpace(authenticatedUser?.Id) ||
                    !String.Equals(authenticatedOrg.Id, orgId, StringComparison.OrdinalIgnoreCase))
                {
                    throw new RecordNotFoundException(nameof(MediaResource), id);
                }

                await AuthorizeAsync(resource, AuthorizeActions.Read, authenticatedUser, authenticatedOrg);
            }

            if (resource.IsFolder)
                throw new RecordNotFoundException("Media File Contents", id);

            response.LastModified = resource.LastUpdatedDate;
            response.Timings.Add(new ResultTiming() { Key = "GetMediaResourceRecord", Ms = stopWatch.Elapsed.TotalMilliseconds });

            var entityLastUpdated = resource.LastUpdatedDate.ToDateTimeUtc();
            var rountedLastupdate = entityLastUpdated.Subtract(TimeSpan.FromMilliseconds(entityLastUpdated.Millisecond)).ToJSONString();
            response.NotModified = false;

            if (rountedLastupdate == lastModified)
            {
                response.NotModified = true;
            }

            stopWatch.Restart();
            var mediaItem = await _mediaRepo.GetMediaAsync(resource.GetCurrentStorageReferenceName(), orgId);
            if (!mediaItem.Successful)
            {
                _downloadLogger.AddCustomEvent(LagoVista.Core.PlatformSupport.LogLevel.Error, "MediaDownloadFailed",
                    $"MediaResourceId={resource.Id}, Name={resource.Name}, Revision={resource.CurrentRevision}, StorageKey={resource.GetCurrentStorageReferenceName()}, OrgId={orgId}, TraceId={Activity.Current?.Id}");
                throw new RecordNotFoundException("Media File Contents", resource.GetCurrentStorageReferenceName());
            }
            response.Timings.AddRange(mediaItem.Timings);
            response.Timings.Add(new ResultTiming() { Key = "GetMediaResourceRecord", Ms = stopWatch.Elapsed.TotalMilliseconds });
            response.AiResponseId = resource.ResponseId;
            response.ContentType = resource.MimeType;
            response.FileName = resource.FileName;
            response.ImageBytes = mediaItem.Result;

            return response;
        }


        public async Task<InvokeResult<ImmutableMediaRevision>> GetImmutableMediaRevisionAsync(string id, string revisionId, EntityHeader org, EntityHeader user)
        {
            if (String.IsNullOrWhiteSpace(id))
                return InvokeResult<ImmutableMediaRevision>.FromError("A media resource ID is required.");

            if (String.IsNullOrWhiteSpace(revisionId))
                return InvokeResult<ImmutableMediaRevision>.FromError("A media revision ID is required.");

            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            if (resource == null)
                return InvokeResult<ImmutableMediaRevision>.FromError($"Could not find media resource '{id}'.");

            if (org == null || String.IsNullOrWhiteSpace(org.Id) ||
                resource.OwnerOrganization == null ||
                !String.Equals(resource.OwnerOrganization.Id, org.Id, StringComparison.OrdinalIgnoreCase))
            {
                return InvokeResult<ImmutableMediaRevision>.FromError("The media resource does not belong to the active organization.");
            }

            await AuthorizeAsync(resource, AuthorizeActions.Read, user, org);

            if (resource.IsFolder)
                return InvokeResult<ImmutableMediaRevision>.FromError("Folders cannot have revisions.");
            var revision = resource.History?.FirstOrDefault(rev => rev.Id == revisionId);
            if (revision == null)
                return InvokeResult<ImmutableMediaRevision>.FromError($"Could not find media revision '{revisionId}' on resource '{id}'.");

            if (String.IsNullOrWhiteSpace(revision.StorageReferenceName))
                return InvokeResult<ImmutableMediaRevision>.FromError($"Media revision '{revisionId}' does not have a storage reference.");

            var mediaItem = await _mediaRepo.GetMediaAsync(revision.StorageReferenceName, org.Id);
            if (!mediaItem.Successful)
                return InvokeResult<ImmutableMediaRevision>.FromInvokeResult(mediaItem.ToInvokeResult());

            var bytes = mediaItem.Result ?? Array.Empty<byte>();

            if (revision.ContentSize.HasValue && revision.ContentSize.Value != bytes.LongLength)
                return InvokeResult<ImmutableMediaRevision>.FromError($"Media revision '{revisionId}' failed content-size verification.");

            if (!String.IsNullOrWhiteSpace(revision.ContentSha256))
            {
                var actualSha256 = ComputeSha256(bytes);
                if (!String.Equals(revision.ContentSha256, actualSha256, StringComparison.OrdinalIgnoreCase))
                    return InvokeResult<ImmutableMediaRevision>.FromError($"Media revision '{revisionId}' failed SHA-256 verification.");
            }

            return InvokeResult<ImmutableMediaRevision>.Create(new ImmutableMediaRevision
            {
                MediaResourceId = resource.Id,
                RevisionId = revision.Id,
                FileName = revision.FileName,
                ContentType = revision.MimeType,
                ContentSize = revision.ContentSize,
                ContentSha256 = revision.ContentSha256,
                ContentBytes = bytes,
                ContentSizeVerified = revision.ContentSize.HasValue,
                ContentSha256Verified = !String.IsNullOrWhiteSpace(revision.ContentSha256)
            });
        }


        /// <summary>
        /// Return a canonical website-ready public download URL, not a temporary
        /// signed storage lease and not an MCP gateway-relative URL.
        /// </summary>
        public async Task<InvokeResult<PublicMediaResourceUrl>> GetPublicMediaResourceUrlAsync(
            string id, EntityHeader org, EntityHeader user)
        {
            if (String.IsNullOrWhiteSpace(id))
                return InvokeResult<PublicMediaResourceUrl>.FromError("A media resource ID is required.");

            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            if (resource == null)
                return InvokeResult<PublicMediaResourceUrl>.FromError($"Could not find media resource '{id}'.");

            if (org == null || String.IsNullOrWhiteSpace(org.Id) ||
                resource.OwnerOrganization == null ||
                !String.Equals(resource.OwnerOrganization.Id, org.Id, StringComparison.OrdinalIgnoreCase))
                return InvokeResult<PublicMediaResourceUrl>.FromError("The media resource does not belong to the active organization.");

            await AuthorizeAsync(resource, AuthorizeActions.Read, user, org);

            if (resource.IsDeleted == true || !resource.IsPublic)
                return InvokeResult<PublicMediaResourceUrl>.FromError("The media resource is not public. Publish it before requesting a public URL.");

            if (!resource.IsFileUpload || String.IsNullOrWhiteSpace(resource.GetCurrentStorageReferenceName()))
                return InvokeResult<PublicMediaResourceUrl>.FromError("The media resource does not contain a downloadable file.");

            if (String.IsNullOrWhiteSpace(_appConfig.WebAddress) ||
                !Uri.TryCreate(_appConfig.WebAddress, UriKind.Absolute, out var baseUri) ||
                !String.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                !String.IsNullOrEmpty(baseUri.Query) || !String.IsNullOrEmpty(baseUri.Fragment))
                return InvokeResult<PublicMediaResourceUrl>.FromError("The public MediaServices web address must be configured as an absolute HTTPS URL.");

            var revision = resource.GetCurrentRevision();
            var thumbnailReference = revision?.ThumbnailStorageReferenceName ?? resource.ThumbnailStorageReferenceName;
            var thumbnailPath = $"/api/media/resource/{org.Id}/{resource.Id}/thumbnail";

            return InvokeResult<PublicMediaResourceUrl>.Create(new PublicMediaResourceUrl
            {
                MediaResourceId = resource.Id,
                Url = new Uri(baseUri, resource.DownloadPath).AbsoluteUri,
                ThumbnailUrl = String.IsNullOrWhiteSpace(thumbnailReference)
                    ? null : new Uri(baseUri, thumbnailPath).AbsoluteUri,
                Name = resource.Name,
                FileName = revision?.FileName ?? resource.FileName,
                MimeType = revision?.MimeType ?? resource.MimeType,
                Width = revision?.Width ?? resource.Width,
                Height = revision?.Height ?? resource.Height,
                CurrentRevisionId = revision?.Id ?? resource.CurrentRevision,
                IsPublic = true,
            });
        }

        private const int DefaultImmutableReadLeaseMinutes = 60;
        private const int MaximumImmutableReadLeaseMinutes = 120;

        public async Task<InvokeResult<ImmutableMediaReadLease>> CreateImmutableMediaReadLeaseAsync(string id, string revisionId, EntityHeader org, EntityHeader user, int? lifetimeMinutes = null)
        {
            if (String.IsNullOrWhiteSpace(id))
                return InvokeResult<ImmutableMediaReadLease>.FromError("A media resource ID is required.");

            if (String.IsNullOrWhiteSpace(revisionId))
                return InvokeResult<ImmutableMediaReadLease>.FromError("A media revision ID is required.");

            var requestedLifetimeMinutes = lifetimeMinutes ?? DefaultImmutableReadLeaseMinutes;
            if (requestedLifetimeMinutes <= 0 || requestedLifetimeMinutes > MaximumImmutableReadLeaseMinutes)
                return InvokeResult<ImmutableMediaReadLease>.FromError($"Immutable media read lease lifetime must be between 1 and {MaximumImmutableReadLeaseMinutes} minutes.");

            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            if (resource == null)
                return InvokeResult<ImmutableMediaReadLease>.FromError($"Could not find media resource '{id}'.");

            if (org == null || String.IsNullOrWhiteSpace(org.Id) ||
                resource.OwnerOrganization == null ||
                !String.Equals(resource.OwnerOrganization.Id, org.Id, StringComparison.OrdinalIgnoreCase))
            {
                return InvokeResult<ImmutableMediaReadLease>.FromError("The media resource does not belong to the active organization.");
            }

            await AuthorizeAsync(resource, AuthorizeActions.Read, user, org);

            if (resource.IsFolder)
                return InvokeResult<ImmutableMediaReadLease>.FromError("Folders cannot have revisions.");
            var revision = resource.History?.FirstOrDefault(rev => rev.Id == revisionId);
            if (revision == null)
                return InvokeResult<ImmutableMediaReadLease>.FromError($"Could not find media revision '{revisionId}' on resource '{id}'.");

            if (String.IsNullOrWhiteSpace(revision.StorageReferenceName))
                return InvokeResult<ImmutableMediaReadLease>.FromError($"Media revision '{revisionId}' does not have a storage reference.");

            var lifetime = TimeSpan.FromMinutes(requestedLifetimeMinutes);
            var urlResult = await _mediaRepo.GetMediaReadUrlAsync(
                revision.StorageReferenceName,
                org.Id,
                lifetime,
                VideoProcessorStorageUrlScope.Public);

            if (!urlResult.Successful)
                return InvokeResult<ImmutableMediaReadLease>.FromInvokeResult(urlResult.ToInvokeResult());

            if (!Uri.TryCreate(urlResult.Result, UriKind.Absolute, out var readUri) ||
                !String.Equals(readUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return InvokeResult<ImmutableMediaReadLease>.FromError("Immutable media read lease did not produce a valid external HTTPS URL.");
            }

            return InvokeResult<ImmutableMediaReadLease>.Create(new ImmutableMediaReadLease
            {
                Url = urlResult.Result,
                ValidUntilUtc = DateTime.UtcNow.Add(lifetime),
                MediaResourceId = resource.Id,
                RevisionId = revision.Id,
                FileName = revision.FileName,
                ContentType = revision.MimeType,
                ContentLength = revision.ContentSize,
                ContentSha256 = revision.ContentSha256
            });
        }

        public async Task<MediaItemResponse> GetMediaRevisionAsync(string id, string revisionId, EntityHeader org, EntityHeader user)
        {
            var response = new MediaItemResponse();

            var stopWatch = Stopwatch.StartNew();
            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);

            if (resource == null)
            {
                Console.WriteLine($"ERROR: Could not find media record formediaid: {id}");
                throw new RecordNotFoundException(nameof(MediaResource), id);
            }

            response.Timings.Add(new ResultTiming() { Key = "GetMediaResourceRecord", Ms = stopWatch.Elapsed.TotalMilliseconds });
            stopWatch.Restart();

            await AuthorizeAsync(resource, AuthorizeActions.Read, user, org);

            var revision = resource.History?.FirstOrDefault(rev => rev.Id == revisionId);
            if (revision == null)
                throw new RecordNotFoundException(nameof(MediaResourceHistory), revisionId);

            var mediaItem = await _mediaRepo.GetMediaAsync(revision.StorageReferenceName, org.Id);
            if (!mediaItem.Successful)
            {
                Console.WriteLine($"ERROR: Could not find media/image for orgid: {org.Id} - revisionid: {revisionId}");
                throw new RecordNotFoundException("Media File Contents", revision.StorageReferenceName);
            }

            response.Timings.AddRange(mediaItem.Timings);
            response.Timings.Add(new ResultTiming() { Key = "GetMediaResourceRecord", Ms = stopWatch.Elapsed.TotalMilliseconds });
            response.AiResponseId = revision.ResponseId;
            response.ContentType = String.IsNullOrWhiteSpace(revision.MimeType) ? resource.MimeType : revision.MimeType;
            response.FileName = String.IsNullOrWhiteSpace(revision.FileName) ? resource.FileName : revision.FileName;
            response.ImageBytes = mediaItem.Result;

            return response;
        }

        // A move changes only organization metadata on the latest persisted record.
        // It does not round-trip the full media document or its storage token through the browser.
        public async Task<InvokeResult<MediaResourceSummary>> MoveMediaResourceAsync(string id, string sourceLibraryId, string destinationLibraryId, string parentFolderId, EntityHeader org, EntityHeader user)
        {
            if (String.IsNullOrWhiteSpace(id) || String.IsNullOrWhiteSpace(sourceLibraryId) || String.IsNullOrWhiteSpace(destinationLibraryId))
                return InvokeResult<MediaResourceSummary>.FromError("Source resource and both library IDs are required.");
            var resource = await _mediaRepo.GetMediaResourceForMoveAsync(id);
            if (resource == null || resource.IsDeleted == true)
                return InvokeResult<MediaResourceSummary>.FromError("The media resource no longer exists.");
            if (resource.OwnerOrganization?.Id != org.Id)
                throw new NotAuthorizedException("Only the owning organization may move a media resource.");
            await AuthorizeAsync(resource, AuthorizeActions.Update, user, org);
            if (resource.MediaLibrary?.Id != sourceLibraryId)
                return InvokeResult<MediaResourceSummary>.FromError("The resource has moved to another library. Refresh and try again.");
            if (resource.IsFolder && sourceLibraryId != destinationLibraryId)
                return InvokeResult<MediaResourceSummary>.FromError("Moving folders between libraries is not supported.");
            parentFolderId = String.IsNullOrWhiteSpace(parentFolderId) ? null : parentFolderId;
            resource.MediaLibrary = EntityHeader.Create(destinationLibraryId, "Library");
            resource.ParentFolder = parentFolderId == null ? null : EntityHeader.Create(parentFolderId, "Folder");
            await ValidateFolderDestinationAsync(resource, org, user);
            resource.LastUpdatedBy = user;
            resource.LastUpdatedDate = UtcTimestamp.Now;
            try
            {
                await _mediaRepo.MoveMediaResourceRecordAsync(resource);
            }
            catch (LagoVista.CloudStorage.Exceptions.ContentModifiedException)
            {
                return InvokeResult<MediaResourceSummary>.FromError("The media resource was modified. Refresh and try again.");
            }
            return InvokeResult<MediaResourceSummary>.Create(resource.CreateSummary());
        }

        public async Task<InvokeResult<MediaResourceSummary>> UpdateMediaResourceRecordAsync(MediaResource resource, EntityHeader org, EntityHeader user)
        {
            var existing = await _mediaRepo.GetMediaResourceRecordAsync(resource.Id);
            await AuthorizeAsync(existing, AuthorizeActions.Update, user, org);

            if (existing.OwnerOrganization?.Id != resource.OwnerOrganization?.Id || existing.IsFolder != resource.IsFolder)
                return InvokeResult<MediaResourceSummary>.FromError("The resource organization and folder type cannot be changed.");

            if (existing.IsFolder || existing.ParentFolder != null || resource.ParentFolder != null)
            {
                if (existing.MediaLibrary?.Id != resource.MediaLibrary?.Id)
                    return InvokeResult<MediaResourceSummary>.FromError("Moving resources between libraries is not supported.");
                await ValidateFolderDestinationAsync(resource, org, user);
            }

            if (existing.IsFolder || existing.ParentFolder?.Id != resource.ParentFolder?.Id || existing.Name != resource.Name)
            {
                // Organizational changes never replace immutable media identity or revision data.
                resource.Key = existing.Key;
                resource.FileName = existing.FileName;
                resource.MimeType = existing.MimeType;
                resource.StorageReferenceName = existing.StorageReferenceName;
                resource.ThumbnailStorageReferenceName = existing.ThumbnailStorageReferenceName;
                resource.ThumbnailUrl = existing.ThumbnailUrl;
                resource.History = existing.History;
                resource.CurrentRevision = existing.CurrentRevision;
                resource.PendingRevision = existing.PendingRevision;
                resource.ExternalUrl = existing.ExternalUrl;
                resource.ExternalAssets = existing.ExternalAssets;
                resource.IsFileUpload = existing.IsFileUpload;
                resource.ContentSize = existing.ContentSize;
                resource.ContentSha256 = existing.ContentSha256;
                resource.OriginalUrl = existing.OriginalUrl;
            }

            // Visibility follows the existing owner-authorized media update flow.
            // Promotion audit fields are server-owned, not supplied by the caller.
            if (resource.IsPublic != existing.IsPublic && existing.OwnerOrganization?.Id != org.Id)
                throw new NotAuthorizedException("Only the owning organization may change media visibility.");

            resource.PublicPromotedBy = existing.PublicPromotedBy;
            resource.PublicPromotionDate = existing.PublicPromotionDate;
            if (resource.IsPublic && !existing.IsPublic)
            {
                resource.PublicPromotedBy = user;
                resource.PublicPromotionDate = UtcTimestamp.Now;
            }

            ValidationCheck(resource, Actions.Update);

            await _mediaRepo.UpdateMediaResourceRecordAsync(resource);

            return InvokeResult<MediaResourceSummary>.Create(resource.CreateSummary());
        }

        public async Task<InvokeResult<MediaResourceSummary>> UpdateGeneratedAudioAsync(string requestId, TextToSpeechRequest request, EntityHeader org, EntityHeader user)
        {
            var mediaResource = await _mediaRepo.GetMediaResourceRecordAsync(requestId);
            await AuthorizeAsync(mediaResource, AuthorizeActions.Update, user, org);
            if (mediaResource.IsFolder)
                return InvokeResult<MediaResourceSummary>.FromError("Folders cannot have revisions.");
            var response = await _textSpeechService.GenerateAudio(request);

            if (response.Successful)
            {
                mediaResource.Name = request.Name;
                mediaResource.LastUpdatedDate = UtcTimestamp.Now;
                mediaResource.LastUpdatedBy = user;
                mediaResource.TextGenerationRequest = request;


                mediaResource.RegenerateStorageReferenceName();

                var history = new MediaResourceHistory()
                {
                    StorageReferenceName = mediaResource.StorageReferenceName,
                    CreatedBy = user,
                    Name = $"Revision {mediaResource.History.Count + 1}",
                    CreationDate = mediaResource.LastUpdatedDate,
                    FileName = mediaResource.FileName,
                    MimeType = mediaResource.MimeType,
                    ContentSize = response.Result.LongLength,
                    ContentSha256 = ComputeSha256(response.Result),
                    OriginalPrompt = request.Text,
                    Notes = $"Updated Audio",
                    TextGenerationRequest = request,
                };

                mediaResource.History.Insert(0, history);
                mediaResource.CurrentRevision = history.Id;

                var stored = await _mediaRepo.AddMediaAsync(response.Result, org.Id, mediaResource.GetCurrentStorageReferenceName(), mediaResource.MimeType);
                if (!stored.Successful)
                    return InvokeResult<MediaResourceSummary>.FromInvokeResult(stored);
                await _mediaRepo.UpdateMediaResourceRecordAsync(mediaResource);
                var summary = mediaResource.CreateSummary();
                GenerateDownloadLink(summary);
                return InvokeResult<MediaResourceSummary>.Create(summary);
            }
            else
            {
                return InvokeResult<MediaResourceSummary>.FromInvokeResult(response.ToInvokeResult());
            }
        }
        
        public async Task<InvokeResult<MediaResourceSummary>> GenerateAudioAsync(TextToSpeechRequest request, EntityHeader org, EntityHeader user)
        {
            if (request.ParentFolder != null)
            {
                var destination = new MediaResource { OwnerOrganization = org, MediaLibrary = request.Library, ParentFolder = request.ParentFolder };
                await ValidateFolderDestinationAsync(destination, org, user);
                request.Library = destination.MediaLibrary;
                var parent = await _mediaRepo.GetMediaResourceRecordAsync(request.ParentFolder.Id);
                request.ParentFolder = parent.ToEntityHeader();
            }

            var response = await _textSpeechService.GenerateAudio(request);

            if (response.Successful)
            {
                var resourceId = Guid.NewGuid().ToId();

                var mediaResource = new MediaResource()
                {
                    Id = resourceId,
                    Name = request.Name,
                    Key = request.Key,
                    OwnerOrganization = org,
                    CreationDate = UtcTimestamp.Now,
                    LastUpdatedDate = UtcTimestamp.Now,
                    CreatedBy = user,
                    LastUpdatedBy = user,
                    IsPublic = false,
                    ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Audio),
                    MimeType = "audio/mpeg",
                    FileName = $"{request.Name}.mp3",
                    ContentSize = response.Result.Length,
                    StorageReferenceName = $"{resourceId}.mp3",
                    MediaLibrary = request.Library,
                    ParentFolder = request.ParentFolder,
                    TextGenerationRequest = request                   
                };

                mediaResource.SetContentType("mp3");

                var history = new MediaResourceHistory()
                {
                    StorageReferenceName = mediaResource.StorageReferenceName,
                    CreatedBy = user,
                    Name = $"Revision {mediaResource.History.Count + 1}",
                    CreationDate = mediaResource.LastUpdatedDate,
                    FileName = mediaResource.FileName,
                    MimeType = mediaResource.MimeType,
                    ContentSize = response.Result.LongLength,
                    ContentSha256 = ComputeSha256(response.Result),
                    OriginalPrompt = request.Text,
                    Notes = $"Generated Audio",
                    TextGenerationRequest = request,
                };

                mediaResource.History.Add(history);
                mediaResource.CurrentRevision = history.Id;

                var stored = await _mediaRepo.AddMediaAsync(response.Result, org.Id, mediaResource.GetCurrentStorageReferenceName(), mediaResource.MimeType);
                if (!stored.Successful)
                    return InvokeResult<MediaResourceSummary>.FromInvokeResult(stored);
                await _mediaRepo.AddMediaResourceRecordAsync(mediaResource);
                var summary = mediaResource.CreateSummary();
                GenerateDownloadLink(summary);
                return InvokeResult<MediaResourceSummary>.Create(summary);
            }
            else
            {
                return InvokeResult<MediaResourceSummary>.FromInvokeResult(response.ToInvokeResult());
            }
        }

        public async Task<InvokeResult<MediaResourceSummary>> UpdateAudioAsync(string resourceId, TextToSpeechRequest request, EntityHeader org, EntityHeader user)
        {
            var resource = await _mediaRepo.GetMediaResourceRecordAsync(resourceId);
            if (resource.OwnerOrganization.Id != org.Id)
                throw new NotAuthorizedException("Org mismatch");
            await AuthorizeAsync(resource, AuthorizeActions.Update, user, org);
            if (resource.IsFolder)
                return InvokeResult<MediaResourceSummary>.FromError("Folders cannot have revisions.");

            var response = await _textSpeechService.GenerateAudio(request);
            if (response.Successful)
            {

                resource.RegenerateStorageReferenceName();

                var history = new MediaResourceHistory()
                {
                    StorageReferenceName = resource.StorageReferenceName,
                    CreatedBy = user,
                    Name = $"Revision {resource.History.Count + 1}",
                    CreationDate = resource.LastUpdatedDate,
                    FileName = resource.FileName,
                    MimeType = resource.MimeType,
                    ContentSize = response.Result.LongLength,
                    ContentSha256 = ComputeSha256(response.Result),
                    OriginalPrompt = request.Text,
                    Notes = $"Updated Audio",
                    TextGenerationRequest = request,
                };

                resource.History.Insert(0, history);
                resource.CurrentRevision = history.Id;

                var stored = await _mediaRepo.AddMediaAsync(response.Result, org.Id, resource.GetCurrentStorageReferenceName(), resource.MimeType);
                if (!stored.Successful)
                    return InvokeResult<MediaResourceSummary>.FromInvokeResult(stored);

                resource.LastUpdatedDate = UtcTimestamp.Now;
                resource.LastUpdatedBy = user;

                await _mediaRepo.UpdateMediaResourceRecordAsync(resource);
                var summary = resource.CreateSummary();
                return InvokeResult<MediaResourceSummary>.Create(summary);
            }
            else
            {
                return InvokeResult<MediaResourceSummary>.FromInvokeResult(response.ToInvokeResult());
            }
        }

        public Task<InvokeResult<List<EntityHeader>>> GetVoicesAsync(string languageCode, EntityHeader org, EntityHeader user)
        {
            return _textSpeechService.GetVoicesForLanguageAsync(languageCode);
        }

        public async Task<Stream> PreviewAudioAsync(TextToSpeechRequest request, EntityHeader org, EntityHeader user)
        {
             var result = await _textSpeechService.GenerateAudio(request);
            if (result.Successful)
                return new MemoryStream(result.Result);

            throw new Exception($"Could not get preview: {result.ErrorMessage}");;
        }

        public async Task<InvokeResult<MediaResource>> CloneMediaResourceAsync(string id, string entityTypeName, string entityFieldName, string resourceName, EntityHeader orgEntityHeader, EntityHeader userEntityHeader)
        {
            var timeStamp = UtcTimestamp.Now;

            var mediaResource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            await AuthorizeAsync(mediaResource, AuthorizeActions.Create, userEntityHeader, orgEntityHeader);
            if (mediaResource.IsFolder)
                return InvokeResult<MediaResource>.FromError("Folder cloning is not supported.");
            mediaResource.ParentFolder = null;
            mediaResource.Id = Guid.NewGuid().ToId();
            mediaResource.CreatedBy = userEntityHeader;
            mediaResource.LastUpdatedBy = userEntityHeader;
            mediaResource.CreationDate = timeStamp;
            mediaResource.LastUpdatedDate = timeStamp;
            mediaResource.ClonedFromId = EntityHeader.Create(id, mediaResource.Key, mediaResource.Name);
            mediaResource.ClonedFromOrg = orgEntityHeader;

            if (!String.IsNullOrEmpty(entityTypeName) && !String.IsNullOrEmpty(entityFieldName))
            {
                var categoryKey = $"{entityTypeName.ToLower()}{entityFieldName.ToLower()}";
                var categoryName = $"{entityTypeName} {entityFieldName}";
                mediaResource.MediaLibrary = (await CreateOrGetLibraryIfNecessary(entityTypeName, timeStamp, orgEntityHeader, userEntityHeader)).ToEntityHeader();
                mediaResource.Category = await CreateCategoryIfNecssary(categoryKey, categoryName, timeStamp, orgEntityHeader, userEntityHeader);
            }

            await _mediaRepo.AddMediaResourceRecordAsync(mediaResource);

            return InvokeResult<MediaResource>.Create(mediaResource);
        }

        public async Task<InvokeResult> ImportMediaResourceContentsAsync(string id, Stream stream, EntityHeader org, EntityHeader user)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentNullException(nameof(id));
            if (stream == null) throw new ArgumentNullException(nameof(stream));

            var resource = await _mediaRepo.GetMediaResourceRecordAsync(id);
            if (resource == null)
            {
                throw new RecordNotFoundException(nameof(MediaResource), id);
            }

            if (resource.OwnerOrganization == null || resource.OwnerOrganization.Id != org.Id)
            {
                throw new NotAuthorizedException("Org mismatch");
            }

            await AuthorizeAsync(resource, AuthorizeActions.Update, user, org);

            if (resource.IsFolder)
                return InvokeResult.FromError("Folders cannot contain media bytes.");

            if (string.IsNullOrWhiteSpace(resource.StorageReferenceName))
            {
                return InvokeResult.FromError($"Media resource '{id}' does not have a storage reference name.");
            }

            if (string.IsNullOrWhiteSpace(resource.MimeType))
            {
                return InvokeResult.FromError($"Media resource '{id}' does not have a mime type.");
            }

            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);

            var bytes = ms.ToArray();
            var stored = await _mediaRepo.AddMediaAsync(bytes, org.Id, resource.GetCurrentStorageReferenceName(), resource.MimeType);
            if (!stored.Successful)
                return stored;

            resource.LastUpdatedDate = UtcTimestamp.Now;
            resource.LastUpdatedBy = user;
            await _mediaRepo.UpdateMediaResourceRecordAsync(resource);
            return stored;
        }
    }
}
