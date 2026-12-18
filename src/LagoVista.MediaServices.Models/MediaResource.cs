// --- BEGIN CODE INDEX META (do not edit)
// ContentHash: 5e90afd06a45bb5972894afa0fdcd6a7a130826382c0e4209be97a8b55effbcc
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core;
using LagoVista.Core.Attributes;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Models.Resources;
using System;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.MediaServices.Models
{
    public enum MediaResourceStatus
    {
        Pending,
        Ready,
        Failed,
        Deprecated,
        Obsolete
    }

    public enum MediaResourceTypes
    {
        [EnumLabel(MediaResource.DeviceResourceTypes_Manual, MediaServicesResources.Names.MediaResourceType_Manual, typeof(Resources.MediaServicesResources))]
        Manual,
        [EnumLabel(MediaResource.DeviceResourceTypes_UserGuide, MediaServicesResources.Names.MediaResourceType_UserGuide, typeof(Resources.MediaServicesResources))]
        UserGuide,
        [EnumLabel(MediaResource.DeviceResourceTypes_Specification, MediaServicesResources.Names.MediaResourceType_Specification, typeof(Resources.MediaServicesResources))]
        Specification,
        [EnumLabel(MediaResource.DeviceResourceTypes_PartsList, MediaServicesResources.Names.MediaResourceType_PartsList, typeof(Resources.MediaServicesResources))]
        PartList,
        [EnumLabel(MediaResource.DeviceResourceTypes_Picture, MediaServicesResources.Names.MediaResourceType_Picture, typeof(Resources.MediaServicesResources))]
        Picture,
        [EnumLabel(MediaResource.DeviceResourceTypes_Video, MediaServicesResources.Names.MediaResourceType_Video, typeof(Resources.MediaServicesResources))]
        Video,
        [EnumLabel(MediaResource.DeviceResourceTypes_Other, MediaServicesResources.Names.MediaResourceType_Other, typeof(Resources.MediaServicesResources))]
        Other,
        [EnumLabel(MediaResource.DeviceResourceTypes_Content, MediaServicesResources.Names.MediaResourceType_Content, typeof(Resources.MediaServicesResources))]
        Content,
        [EnumLabel(MediaResource.DeviceResourceTypes_CompressedFile, MediaServicesResources.Names.MediaResourceType_CompressedFile, typeof(Resources.MediaServicesResources))]
        CompressedFile,
        [EnumLabel(MediaResource.DeviceResourceTypes_Audio, MediaServicesResources.Names.DeviceResourceTypes_Audio, typeof(Resources.MediaServicesResources))]
        Audio,
        [EnumLabel(MediaResource.DeviceResourceTypes_RawVideo, MediaServicesResources.Names.MediaResourceType_RawVideo, typeof(Resources.MediaServicesResources))]
        RawVideo,
        [EnumLabel(MediaResource.DeviceResourceTypes_Folder, MediaServicesResources.Names.MediaResourceType_Folder, typeof(Resources.MediaServicesResources))]
        Folder,
    }

    public enum MediaResourceStorageType
    {
        RepositoryManaged,
        ServiceManaged,
        LinkOnly
    }

    public enum MediaExternalAssetProvider
    {
        HeyGen,
        Vimeo,
        YouTube,
        Facebook
    }

    public enum MediaExternalAssetPurpose
    {
        ProcessingAsset,
        Publication
    }

    public enum MediaExternalAssetStatus
    {
        Pending,
        Ready,
        Failed,
        Removed
    }

    public class MediaExternalAsset
    {
        public string Id { get; set; } = Guid.NewGuid().ToId();
        public EntityHeader<MediaExternalAssetProvider> Provider { get; set; }
        public EntityHeader<MediaExternalAssetPurpose> Purpose { get; set; }
        public string ProviderAssetId { get; set; }
        public string ProviderUri { get; set; }
        public string ExternalUrl { get; set; }
        public EntityHeader<MediaExternalAssetStatus> Status { get; set; }
        public string ContentSha256 { get; set; }
        public string CreatedUtc { get; set; }
        public string ReadyUtc { get; set; }
        public string LastStatusCheckUtc { get; set; }
        public string ErrorMessage { get; set; }
    }

    [ShareableStorage]
    [CollectionName("MediaResources")]
    [EntityDescription(MediaServicesDomain.MediaServices, MediaServicesResources.Names.MediaResource_Title, MediaServicesResources.Names.MediaResource_Help, 
        MediaServicesResources.Names.MediaResource_Description, EntityDescriptionAttribute.EntityTypes.SimpleModel, ResourceType: typeof(MediaServicesResources),
        EditUIUrl: "/contentmanagement/mediaresource/{id}", ListUIUrl: "/contentmanagement/mediaresources", CreateUIUrl: "/contentmanagement/mediaresource/add",
        FactoryUrl: "/api/media/resource/factory", GetListUrl: "/api/media/library/{libraryid}/resources", GetUrl: "/api/media/resource/{id}", DeleteUrl: "/api/media/resource/{id}",
        SaveUrl: "/api/media/resource", Icon: "lago-icon://system/nuvos-semantic-icon/media-resource-default")]
    public class MediaResource : EntityBase, IValidateable, IDescriptionEntity, IFormDescriptor, IFormConditionalFields, ISummaryFactory, IFormDescriptorAdvanced, IDiscussable
    {
        public const string DeviceResourceTypes_Manual = "manual";
        public const string DeviceResourceTypes_UserGuide = "userguide";
        public const string DeviceResourceTypes_Specification = "specification";
        public const string DeviceResourceTypes_PartsList = "partslist";
        public const string DeviceResourceTypes_Picture = "picture";
        public const string DeviceResourceTypes_Video = "video";
        public const string DeviceResourceTypes_Audio = "audio";
        public const string DeviceResourceTypes_Other = "other";
        public const string DeviceResourceTypes_Content = "content";
        public const string DeviceResourceTypes_CompressedFile = "zip";
        public const string DeviceResourceTypes_RawVideo = "rawvideo";
        public const string DeviceResourceTypes_Folder = "folder";

        public const string DetailsRow = "detailsrow";

        public MediaResource()
        {
            Icon = "lago-icon://system/nuvos-semantic-icon/media-resource-default";
            IsFileUpload = true;
            Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Ready);
            ExternalAssets = new List<MediaExternalAsset>();
        }

        public string MediaTypeKey { get; set; }

        public EntityHeader<MediaResourceStatus> Status { get; set; }

        public string ContentSha256 { get; set; }

        public string ContentDescription { get; set; }

        public string ContentDescriptionSourceSha256 { get; set; }

        public string ContentDescriptionUpdatedUtc { get; set; }

        public string SourceScript { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_ThumbnailUrl, HelpResource: MediaServicesResources.Names.MediaResource_ThumbnailUrl_Help, FieldType: FieldTypes.WebLink, ResourceType: typeof(MediaServicesResources))]
        public string ThumbnailUrl { get; set; }

        // Immediate producer/source (for example, VideoProduction).
        public string SourceEntityType { get; set; }

        public EntityHeader SourceEntity { get; set; }

        // Stable origin identity for future entity/field/locale resource resolution.
        public string Locale { get; set; }

        public string OriginEntityType { get; set; }

        public EntityHeader OriginEntity { get; set; }

        public string SourceEntityProperty { get; set; }

        public string SourceDeliverableId { get; set; }

        public string ThumbnailStorageReferenceName { get; set; }

        public int? DurationSeconds { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.MediaResources_FileName, FieldType: FieldTypes.FileUpload, IsUserEditable: false, ResourceType: typeof(MediaServicesResources))]
        public string FileName { get; set; }
        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_IsFileUpload, HelpResource: Resources.MediaServicesResources.Names.MediaResource_IsFileUpload_Help, FieldType: FieldTypes.CheckBox, ResourceType: typeof(MediaServicesResources))]
        public bool IsFileUpload { get; set; }
       
        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_Link, HelpResource: MediaServicesResources.Names.MediaResource_Link_Help, FieldType: FieldTypes.WebLink, ResourceType: typeof(MediaServicesResources))]
        public string ExternalUrl { get; set; }

        [Obsolete("Use ExternalUrl instead.")]
        public string Link
        {
            get => ExternalUrl;
            set
            {
                if (String.IsNullOrWhiteSpace(ExternalUrl))
                {
                    ExternalUrl = value;
                }
            }
        }

        public bool ShouldSerializeLink()
        {
            return false;
        }

        public MediaResourceStorageType GetStorageType()
        {
            if (IsFileUpload)
            {
                return MediaResourceStorageType.RepositoryManaged;
            }

            if (!String.IsNullOrWhiteSpace(StorageReferenceName))
            {
                return MediaResourceStorageType.ServiceManaged;
            }

            return MediaResourceStorageType.LinkOnly;
        }

        public List<MediaExternalAsset> ExternalAssets { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_ContentLength, ParentRowName: DetailsRow, ParentRowIndex:1, FieldType: FieldTypes.Integer, IsUserEditable: false, ResourceType: typeof(MediaServicesResources))]
        public long? ContentSize { get; set; }
        [FormField(LabelResource: MediaServicesResources.Names.MediaResources_MimeType, ParentRowName:DetailsRow, ParentRowIndex: 2, IsUserEditable: false, FieldType: FieldTypes.Text, ResourceType: typeof(MediaServicesResources))]
        public string MimeType { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_Content, FieldType: FieldTypes.HtmlEditor, ResourceType: typeof(MediaServicesResources))]
        public string Content { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_MediaLibrary, EntityHeaderPickerUrl: "/api/media/libraries", FieldType: FieldTypes.EntityHeaderPicker, IsRequired: false, IsUserEditable: true, ResourceType: typeof(MediaServicesResources))]
        public EntityHeader MediaLibrary { get; set; }

        public EntityHeader ParentFolder { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.MediaResources_ResourceType, WaterMark: MediaServicesResources.Names.MediaResources_ResourceType_Select, HelpResource: Resources.MediaServicesResources.Names.MediaResource_ResourceType_Help, IsRequired: true, EnumType: typeof(MediaResourceTypes), FieldType: FieldTypes.Picker, ResourceType: typeof(MediaServicesResources))]
        public EntityHeader<MediaResourceTypes> ResourceType { get; set; }

        public bool IsFolder => ResourceType?.Value == MediaResourceTypes.Folder;


        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_Width, ParentRowName: DetailsRow, ParentRowIndex: 3, FieldType: FieldTypes.Integer, IsUserEditable: false, ResourceType: typeof(MediaServicesResources))]
        public int? Width { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_Height, ParentRowName: DetailsRow, ParentRowIndex: 4, FieldType: FieldTypes.Integer, IsUserEditable: false, ResourceType: typeof(MediaServicesResources))]
        public int? Height { get; set; }

        public string CurrentRevision { get; set; }

        public string PendingRevision { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_License, FieldType: FieldTypes.WebLink, IsUserEditable:false, ResourceType: typeof(MediaServicesResources))]
        public string License { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.MediaResource_OriginalSource, FieldType: FieldTypes.WebLink, IsUserEditable:false, ResourceType: typeof(MediaServicesResources))]
        public string OriginalUrl { get; set; }

        public string DownloadPath { get => IsFolder ? null : $"/api/media/resource/{OwnerOrganization.Id}/{Id}/download"; }

        public string StorageReferenceName { get; set; }

        public ImageGenerationRequest ImageGenerationRequest { get; set; }

        public string ResponseId => GetCurrentRevision()?.ResponseId ?? String.Empty;

        public string OriginalPrompt => GetCurrentRevision()?.OriginalPrompt ?? String.Empty;

        public string RevisedPrompt => GetCurrentRevision()?.RevisedPrompt ?? String.Empty;

        [Obsolete("Use ExternalAssets for provider asset registrations.")]
        public string HeyGenAssetId { get; set; }

        [Obsolete("Avatar provider identity belongs on VideoAvatar or VideoAvatarLook.")]
        public string HeyGenAvatarId { get; set;}

        public MediaResourceHistory GetPendingRevision()
        {
            if (History == null || History.Count == 0 || String.IsNullOrWhiteSpace(PendingRevision))
            {
                return null;
            }

            return History.FirstOrDefault(revision => revision.Id == PendingRevision);
        }

        public MediaResourceHistory GetCurrentRevision()
        {
            if (History == null || History.Count == 0)
                return null;

            if (!String.IsNullOrEmpty(CurrentRevision))
            {
                var revision = History.FirstOrDefault(rev => rev.Id == CurrentRevision);
                if (revision == null)
                    throw new Exception($"Could not find content revision with id {CurrentRevision} on resource {Id}.");

                return revision;
            }

            return History.FirstOrDefault(revision => revision.Id != PendingRevision);
        }

        public void RegenerateStorageReferenceName()
        { 
            var parts = StorageReferenceName.Split('.');
            if (parts.Length == 2)
                StorageReferenceName = $"{Guid.NewGuid().ToId()}.{parts[1]}";
            else
                StorageReferenceName = $"{Guid.NewGuid().ToId()}.media";
        }

        public void SetContentType(string contentType, string id = "")
        {
            if (IsFolder)
                throw new InvalidOperationException("Folders cannot contain media bytes.");

            if (string.IsNullOrEmpty(contentType))
                throw new ArgumentNullException(nameof(contentType));

            if (String.IsNullOrEmpty(id))
                id = Guid.NewGuid().ToId();

            StorageReferenceName = $"{id}.media";
            MimeType = "application/octet-stream";
            ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Other);

            if (contentType.ToLower().Contains("gif"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.gif";
                MimeType = "image/gif";
            }
            else if (contentType.ToLower().Contains("png"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.png";
                MimeType = "image/png";
            }
            else if (contentType.ToLower().Contains("jpg"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.jpg";
                MimeType = "image/jpeg";
            }
            else if (contentType.ToLower().Contains("jpeg"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.jpeg";
                MimeType = "image/jpeg";
            }
            else if (contentType.ToLower().Contains("webp"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.webp";
                MimeType = "image/webp";
            }
            else if (contentType.ToLower().Contains("pdf"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Other);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.pdf";
                MimeType = "application/pdf";
            }
            else if (contentType.ToLower().Contains("csv"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Other);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.csv";
                MimeType = "text/plain";
            }
            else if (contentType.ToLower().Contains("zip"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.CompressedFile);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.zip";
                MimeType = "application/zip";
            }
            else if (contentType.ToLower().Contains("mp3"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Audio);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.mp3";
                MimeType = "audio/mpeg";
            }
            else if (contentType.ToLower().Contains("mpeg"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Audio);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.mp3";
                MimeType = "audio/mpeg";
            }
            else if (contentType.ToLower().Contains("mp4"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Video);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.mp4";
                MimeType = "video/mp4";
            }
            else if (contentType.ToLower().Contains("ogg"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Audio);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.ogg";
                MimeType = "audio/ogg";
            }
            else if (contentType.ToLower().Contains("m4a"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Audio);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.m4a";
                MimeType = "audio/m4a";
            }
            else if (contentType.ToLower().Contains("wav"))
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Audio);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.wav";
                MimeType = "audio/wav";
            }
            else 
            {
                ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Audio);
                if (String.IsNullOrEmpty(StorageReferenceName)) StorageReferenceName = $"{id}.bin";
                MimeType = "octet/stream";
            }
        }

        public string GetCurrentStorageReferenceName()
        {
            var revision = GetCurrentRevision();
            return revision?.StorageReferenceName ?? StorageReferenceName;
        }

        public List<MediaResourceHistory> History { get; set; } = new List<MediaResourceHistory>();

        public TextToSpeechRequest TextGenerationRequest { get; set; }

        public MediaResourceSummary CreateSummary()
        {
            var summary = new MediaResourceSummary()
            {
                Description = Description,
                ResourceType = ResourceType.Text,
                MimeType = MimeType,
                ContentSize = ContentSize,
                ThumbnailUrl = ThumbnailUrl,
                MediaLibrary = MediaLibrary,
                ParentFolder = ParentFolder,
                IsFolder = IsFolder,
                CanExpand = IsFolder,
                DurationSeconds = DurationSeconds,
                ExternalUrl = ExternalUrl,
                Link = ExternalUrl,
                Name = Name,
                IsFileUpload = IsFileUpload,
                MediaTypeKey = MediaTypeKey,
                DownloadPath = DownloadPath,
            };

            summary.Populate(this);

            if(!IsFolder && String.IsNullOrEmpty(summary.ExternalUrl))
            {
                summary.ExternalUrl = $"/api/media/resource/{this.OwnerOrganization.Id}/{this.Id}/download";
                summary.Link = summary.ExternalUrl;
            }

            return summary;
        }

        [CustomValidator]
        public void Validate(ValidationResult result)
        {
            if (IsFolder)
            {
                if (String.IsNullOrWhiteSpace(MediaLibrary?.Id))
                    result.AddUserError("A folder must belong to a media library.");
                if (IsFileUpload || !String.IsNullOrWhiteSpace(FileName) || !String.IsNullOrWhiteSpace(MimeType) ||
                    !String.IsNullOrWhiteSpace(StorageReferenceName) || !String.IsNullOrWhiteSpace(ExternalUrl) ||
                    !String.IsNullOrWhiteSpace(ThumbnailStorageReferenceName) || !String.IsNullOrWhiteSpace(ThumbnailUrl) ||
                    !String.IsNullOrWhiteSpace(CurrentRevision) || !String.IsNullOrWhiteSpace(PendingRevision) ||
                    ContentSize.HasValue || (History?.Count ?? 0) > 0 || (ExternalAssets?.Count ?? 0) > 0)
                    result.AddUserError("Folders cannot contain media bytes, links or revisions.");
                return;
            }

            if (IsFileUpload)
            {
                ExternalUrl = String.Empty;

                if (String.IsNullOrEmpty(FileName))
                {
                    result.AddUserError("Must provide file name.");
                }
                else if (String.IsNullOrEmpty(MimeType))
                {
                    result.AddUserError("Mime Type is a Required Field.");
                }
            }
            else if (String.IsNullOrEmpty(StorageReferenceName))
            {
                ContentSize = null;
                MimeType = null;
                FileName = null;

                if (String.IsNullOrEmpty(ExternalUrl))
                {
                    result.AddUserError("Must provide an external URL.");
                }
            }
        }

        public List<string> GetFormFields()
        {
            return new List<string>()
            {   nameof(Name),
                nameof(Key),
                nameof(Icon),
                nameof(Category),
                nameof(IsFileUpload),
                nameof(ResourceType),
                nameof(MediaLibrary),
                nameof(Description),
                nameof(Content),
                nameof(ThumbnailUrl),
                nameof(ExternalUrl),
            };
        }

        public FormConditionals GetConditionalFields()
        {
            return new FormConditionals()
            {
                ConditionalFields = new List<string> { nameof(ContentSize), nameof(MimeType), nameof(ExternalUrl), nameof(Content), nameof(Width), nameof(Height) },
                Conditionals = new List<FormConditional>()
                {
                    new FormConditional()
                    {
                        Field = nameof(ResourceType),
                        Value = DeviceResourceTypes_Content,
                        VisibleFields = new List<string>() {nameof(Content)}
                    },
                    new FormConditional()
                    {
                        Field = nameof(IsFileUpload),
                        Value = "true",
                        VisibleFields = new List<string>() {nameof(ContentSize), nameof(MimeType)}
                    },
                    new FormConditional()
                    {
                        Field = nameof(ResourceType),
                        Value = nameof(MediaResourceTypes.Picture),
                        VisibleFields = new List<string>() {nameof(Height), nameof(Width)}
                    },
                    new FormConditional()
                    {
                        Field = nameof(IsFileUpload),
                        Value = "true",
                        VisibleFields = new List<string>() {nameof(ContentSize), nameof(MimeType)}
                    },
                    new FormConditional()
                    {
                        Field = nameof(IsFileUpload),
                        Value = "false",
                        VisibleFields = new List<string>() {nameof(ExternalUrl)}
                    }
                }
            };
        }

        ISummaryData ISummaryFactory.CreateSummary()
        {
            return CreateSummary();
        }

        public List<string> GetAdvancedFields()
        {
            return new List<string>()
            {
                nameof(Name),
                nameof(Key),
                nameof(Icon),
                nameof(IsFileUpload),
                nameof(ResourceType),
                nameof(Description),
                nameof(Content),
                nameof(ExternalUrl),
                nameof(License),
                nameof(OriginalUrl),
            };
        }
    }

    [EntityDescription(MediaServicesDomain.MediaServices, MediaServicesResources.Names.MediaResources_Title, MediaServicesResources.Names.MediaResource_Help,
    MediaServicesResources.Names.MediaResource_Description, EntityDescriptionAttribute.EntityTypes.Summary, ResourceType: typeof(MediaServicesResources),
        Icon: "lago-icon://system/nuvos-semantic-icon/media-resource-default",
    FactoryUrl: "/api/media/resource/factory", GetListUrl: "/api/media/library/{libraryid}/resources", GetUrl: "/api/media/resource/{id}", DeleteUrl: "/api/media/resource/{id}",
    SaveUrl: "/api/media/resource")]
    public class MediaResourceSummary : SummaryData
    {
        public string ResourceType { get; set; }
        public bool IsFolder { get; set; }
        // A folder may be expanded on demand, including an empty folder.
        public bool CanExpand { get; set; }
        public bool? HasChildFolders { get; set; }
        public string MimeType { get; set; }
        public long? ContentSize { get; set; }
        public bool IsFileUpload { get; set; }
        public string ExternalUrl { get; set; }
        public string Link { get; set; }

        public EntityHeader MediaLibrary { get; set; }
        public EntityHeader ParentFolder { get; set; }
        public string ThumbnailUrl { get; set; }
        public double? DurationSeconds { get; set; }
        public string DownloadPath { get; set; }
        public string MediaTypeKey { get; set; }

        // this looks ugly so we can standardized on inserting a media resource summary into other records rather
        // then just an entity header.
        private string _name;
        public new string Name
        {
            get {
                if (String.IsNullOrEmpty(_name))
                    return Text;

                return _name;
            }
            set { _name = value; }
        }

        public string Text
        {
            get; set;
        }
    }

    public sealed class AudioGenerationReceipt
    {
        public string Provider { get; set; }
        public string ProviderRequestId { get; set; }
        public string ScriptSha256 { get; set; }
        public string SpeechInputSha256 { get; set; }
        public string VoiceId { get; set; }
        public string Locale { get; set; }
        public decimal? VoiceSpeed { get; set; }
        public decimal? VoicePitch { get; set; }
        public decimal? VoiceVolume { get; set; }
        public int? DurationSeconds { get; set; }
        public decimal? ActualCost { get; set; }
        public string Currency { get; set; }
        public string BillingEventId { get; set; }
        public string GeneratedUtc { get; set; }

        public AudioGenerationReceipt CreateSnapshot()
        {
            return new AudioGenerationReceipt
            {
                Provider = Provider,
                ProviderRequestId = ProviderRequestId,
                ScriptSha256 = ScriptSha256,
                SpeechInputSha256 = SpeechInputSha256,
                VoiceId = VoiceId,
                Locale = Locale,
                VoiceSpeed = VoiceSpeed,
                VoicePitch = VoicePitch,
                VoiceVolume = VoiceVolume,
                DurationSeconds = DurationSeconds,
                ActualCost = ActualCost,
                Currency = Currency,
                BillingEventId = BillingEventId,
                GeneratedUtc = GeneratedUtc
            };
        }
    }

    public class MediaResourceHistory
    { 
        public string Id { get; set; } = Guid.NewGuid().ToId(); 
        public string Name { get; set; }
        public EntityHeader CreatedBy { get; set; }
        public string CreationDate { get; set; }
        public string ResponseId { get; set; }
        public string LinkUrl { get; set; }
        public string OriginalPrompt { get; set; }
        public string RevisedPrompt { get; set; }
        public string StorageReferenceName { get; set; }
        public string ThumbnailStorageReferenceName { get; set; }
        public string FileName { get; set; }
        public string MimeType { get; set; }
        public long? ContentSize { get; set; }
        public int? DurationSeconds { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
        public string ContentSha256 { get; set; }
        public EntityHeader<MediaResourceStatus> Status { get; set; }
        public string ErrorMessage { get; set; }
        public string CompletedUtc { get; set; }
        public string Notes { get; set; }
        public TextToSpeechRequest TextGenerationRequest { get; set; }

        public AudioGenerationReceipt AudioGenerationReceipt { get; set; }

        public ImageGenerationRequest ImageGenerationRequest { get; set; }
    }
}