using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace LagoVista.MediaServices.Models
{
    [JsonConverter(typeof(StringEnumConverter))]
    public enum MediaResourceChangeOperation
    {
        Created, Updated, Renamed, Moved, Deleted, RevisionAdded
    }

    // Operational invalidation, not a preference-controlled human notification.
    public sealed class MediaResourceChangedNotification
    {
        public const string MessageText = "media-resource-changed";
        public string EventId { get; set; }
        public DateTimeOffset TimestampUtc { get; set; }
        public MediaResourceChangeOperation Operation { get; set; }
        public string OrganizationId { get; set; }
        public string LibraryId { get; set; }
        public string PreviousLibraryId { get; set; }
        public string ResourceId { get; set; }
        public string ParentFolderId { get; set; }
        public string PreviousParentFolderId { get; set; }
        public string DisplayName { get; set; }
        public bool IsFolder { get; set; }

        public static MediaResourceChangedNotification Create(MediaResource previous, MediaResource current)
        {
            if (previous == null && current == null) throw new ArgumentNullException(nameof(current));
            var resource = current ?? previous;
            var operation = previous == null ? MediaResourceChangeOperation.Created :
                current == null ? MediaResourceChangeOperation.Deleted :
                previous.ParentFolder?.Id != current.ParentFolder?.Id || previous.MediaLibrary?.Id != current.MediaLibrary?.Id
                    ? MediaResourceChangeOperation.Moved :
                (current.History?.Count ?? 0) > (previous.History?.Count ?? 0) ||
                    (current.CurrentRevision != previous.CurrentRevision && !String.IsNullOrEmpty(current.CurrentRevision))
                    ? MediaResourceChangeOperation.RevisionAdded :
                previous.Name != current.Name ? MediaResourceChangeOperation.Renamed : MediaResourceChangeOperation.Updated;
            return new MediaResourceChangedNotification
            {
                EventId = Guid.NewGuid().ToString("N"),
                TimestampUtc = DateTimeOffset.UtcNow,
                Operation = operation,
                OrganizationId = resource.OwnerOrganization?.Id,
                LibraryId = resource.MediaLibrary?.Id,
                PreviousLibraryId = previous?.MediaLibrary?.Id,
                ResourceId = resource.Id,
                ParentFolderId = current?.ParentFolder?.Id,
                PreviousParentFolderId = previous?.ParentFolder?.Id,
                DisplayName = resource.Name,
                IsFolder = resource.IsFolder
            };
        }
    }
}
