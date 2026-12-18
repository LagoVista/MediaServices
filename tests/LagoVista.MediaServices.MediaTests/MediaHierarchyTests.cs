using LagoVista.CloudStorage;
using LagoVista.CloudStorage.DocumentDB;
using LagoVista.CloudStorage.Interfaces;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Exceptions;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Managers;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.CloudRepos;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class MediaHierarchyTests
    {
        private static readonly EntityHeader Org = EntityHeader.Create("org1", "Organization");
        private static readonly EntityHeader Library = EntityHeader.Create("lib1", "Library");

        private static MediaResource Folder(string id, EntityHeader parent = null) => new MediaResource
        {
            Id = id.ToUpperInvariant().PadRight(32, '0'),
            Name = id,
            Key = id.ToLowerInvariant(),
            OwnerOrganization = Org,
            CreatedBy = EntityHeader.Create("11111111111111111111111111111111", "User"),
            LastUpdatedBy = EntityHeader.Create("11111111111111111111111111111111", "User"),
            CreationDate = LagoVista.Core.UtcTimestamp.Now,
            LastUpdatedDate = LagoVista.Core.UtcTimestamp.Now,
            MediaLibrary = Library,
            ParentFolder = parent,
            IsFileUpload = false,
            ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Folder),
            ETag = "existing-tag"
        };

        private static (MediaServicesRepo repo, Mock<IDocumentStorageClient> storage, Dictionary<string, MediaResource> records) CreateRepo(Mock<INotificationPublisher> publisher = null, Mock<ICacheProvider> cacheOverride = null)
        {
            var records = new Dictionary<string, MediaResource>();
            var storage = new Mock<IDocumentStorageClient>();
            storage.SetupGet(s => s.DatabaseName).Returns("test");
            storage.Setup(s => s.GetDocumentAsync<MediaResource>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync((string id, string partition, bool required) => records.TryGetValue(id, out var value) ? value : null);
            storage.Setup(s => s.CreateDocumentAsync(It.IsAny<MediaResource>()))
                .ReturnsAsync((MediaResource item) => new OperationResponse<MediaResource>(item));
            storage.Setup(s => s.UpsertDocumentAsync(It.IsAny<MediaResource>(), It.IsAny<string>()))
                .ReturnsAsync((MediaResource item, string tag) => new OperationResponse<MediaResource>(item));
            var provider = new Mock<IDocumentStorageClientProvider>();
            provider.Setup(s => s.GetClient()).Returns(storage.Object);
            var cache = cacheOverride ?? new Mock<ICacheProvider>();
            if (cacheOverride == null) cache.Setup(s => s.AttemptAcquireLockAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan?>())).ReturnsAsync(true);
            if (cacheOverride == null) cache.Setup(s => s.ReleaseLockAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            var services = new Mock<IDocumentCloudCachedServices>();
            services.SetupGet(s => s.AdminLogger).Returns(Mock.Of<IAdminLogger>());
            services.SetupGet(s => s.DocumentStorageClientProvider).Returns(provider.Object);
            services.SetupGet(s => s.CacheProvider).Returns(cache.Object);
            return (new MediaServicesRepo(Mock.Of<ICloudFileStorageClient>(), services.Object, publisher?.Object ?? Mock.Of<INotificationPublisher>()), storage, records);
        }

        [TestMethod]
        public void ChangePayloadIdentifiesOperationsAndAffectedFolders()
        {
            var parent = Folder("parent");
            var before = Folder("child");
            var after = Folder("child", parent.ToEntityHeader());
            var move = MediaResourceChangedNotification.Create(before, after);
            Assert.AreEqual(MediaResourceChangeOperation.Moved, move.Operation);
            Assert.AreEqual(parent.Id.ToString(), move.ParentFolderId);
            Assert.IsNull(move.PreviousParentFolderId);
            Assert.AreEqual(Library.Id, move.LibraryId);
            Assert.AreEqual(after.Id.ToString(), move.ResourceId);
            Assert.IsTrue(move.IsFolder);
            Assert.IsFalse(string.IsNullOrWhiteSpace(move.EventId));
            Assert.AreEqual(MediaResourceChangeOperation.Created, MediaResourceChangedNotification.Create(null, after).Operation);
            var deleted = MediaResourceChangedNotification.Create(after, null);
            Assert.AreEqual(MediaResourceChangeOperation.Deleted, deleted.Operation);
            Assert.AreEqual(parent.Id.ToString(), deleted.PreviousParentFolderId);
            Assert.IsNull(deleted.ParentFolderId);
            var renamed = Folder("child", parent.ToEntityHeader());
            renamed.Name = "Renamed";
            Assert.AreEqual(MediaResourceChangeOperation.Renamed, MediaResourceChangedNotification.Create(after, renamed).Operation);
            Assert.AreEqual(MediaResourceChangeOperation.Updated, MediaResourceChangedNotification.Create(after, after).Operation);
            var revised = Folder("child", parent.ToEntityHeader());
            revised.History.Add(new MediaResourceHistory());
            Assert.AreEqual(MediaResourceChangeOperation.RevisionAdded, MediaResourceChangedNotification.Create(after, revised).Operation);
        }

        [TestMethod]
        public async Task PublishOccursOnceAfterPersistenceAndNeverAfterFailedWrite()
        {
            var publisher = new Mock<INotificationPublisher>();
            var (repo, storage, records) = CreateRepo(publisher);
            var persisted = false;
            var parent = Folder("parent");
            var child = Folder("child", parent.ToEntityHeader());
            records[parent.Id] = parent;
            storage.Setup(s => s.CreateDocumentAsync(It.IsAny<MediaResource>()))
                .ReturnsAsync((MediaResource item) => { persisted = true; return new OperationResponse<MediaResource>(item); });
            publisher.Setup(p => p.PublishAsync(Targets.WebSocket, Channels.Entity, $"media-library:{Org.Id}:{Library.Id}",
                    MediaResourceChangedNotification.MessageText, It.IsAny<MediaResourceChangedNotification>(), NotificationVerbosity.Normal))
                .Callback<Targets, Channels, string, string, MediaResourceChangedNotification, NotificationVerbosity>((t, c, id, msg, change, v) =>
                {
                    Assert.IsTrue(persisted);
                    Assert.AreEqual(MediaResourceChangeOperation.Created, change.Operation);
                    Assert.AreEqual(parent.Id.ToString(), change.ParentFolderId);
                }).Returns(Task.CompletedTask);
            await repo.AddMediaResourceRecordAsync(child);
            publisher.Verify(p => p.PublishAsync(Targets.WebSocket, Channels.Entity, $"media-library:{Org.Id}:{Library.Id}",
                    MediaResourceChangedNotification.MessageText, It.IsAny<MediaResourceChangedNotification>(), NotificationVerbosity.Normal), Times.Once);
            storage.Setup(s => s.CreateDocumentAsync(It.IsAny<MediaResource>()))
                .ThrowsAsync(new InvalidOperationException("storage unavailable"));
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.AddMediaResourceRecordAsync(Folder("other", parent.ToEntityHeader())));
            publisher.Verify(p => p.PublishAsync(Targets.WebSocket, Channels.Entity, $"media-library:{Org.Id}:{Library.Id}",
                    MediaResourceChangedNotification.MessageText, It.IsAny<MediaResourceChangedNotification>(), NotificationVerbosity.Normal), Times.Once);
        }

        [TestMethod]
        public async Task SlowAndFailingPublisherDoesNotHoldHierarchyLock()
        {
            var publisher = new Mock<INotificationPublisher>();
            var cache = new Mock<ICacheProvider>();
            var gate = new object();
            string owner = null;
            cache.Setup(c => c.AttemptAcquireLockAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan?>()))
                .ReturnsAsync((string key, string token, TimeSpan? lease) =>
                {
                    lock (gate) { if (owner != null) return false; owner = token; return true; }
                });
            cache.Setup(c => c.ReleaseLockAsync(It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync((string key, string token) =>
                {
                    lock (gate) { if (owner != token) return false; owner = null; return true; }
                });
            var (repo, storage, records) = CreateRepo(publisher, cache);
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            string ownerAtPublish = "not observed";
            publisher.Setup(p => p.PublishAsync(Targets.WebSocket, Channels.Entity, It.IsAny<string>(),
                MediaResourceChangedNotification.MessageText, It.IsAny<MediaResourceChangedNotification>(), NotificationVerbosity.Normal))
                .Returns((Targets target, Channels channel, string id, string msg, MediaResourceChangedNotification change, NotificationVerbosity v) =>
                {
                    if (change.DisplayName != "first") return Task.CompletedTask;
                    lock (gate) ownerAtPublish = owner;
                    entered.TrySetResult(true);
                    return finish.Task;
                });
            var first = repo.AddMediaResourceRecordAsync(Folder("first"));
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.IsNull(ownerAtPublish);
                await repo.AddMediaResourceRecordAsync(Folder("second")).WaitAsync(TimeSpan.FromSeconds(5));
                Assert.IsFalse(first.IsCompleted);
                storage.Verify(st => st.CreateDocumentAsync(It.IsAny<MediaResource>()), Times.Exactly(2));
            }
            finally { finish.TrySetException(new InvalidOperationException("publisher unavailable")); }
            await first.WaitAsync(TimeSpan.FromSeconds(5));
            cache.Verify(c => c.ReleaseLockAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Exactly(2));
        }

        [TestMethod]
        public async Task FlatQueriesExcludeFoldersButRetainNestedMedia()
        {
            var (repo, storage, records) = CreateRepo();
            var root = Folder("root");
            root.MediaTypeKey = "images";
            var media = Folder("photo", root.ToEntityHeader());
            media.MediaTypeKey = "images";
            media.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
            media.ExternalUrl = "https://example.com/photo.png";
            var all = new[] { root, media };
            storage.Setup(st => st.QuerySummaryAsync("MediaResource", It.IsAny<Expression<Func<MediaResource, bool>>>(),
                It.IsAny<Expression<Func<MediaResource, string>>>(), It.IsAny<ListRequest>(), It.IsAny<bool>()))
                .ReturnsAsync((string entityType, Expression<Func<MediaResource, bool>> query, Expression<Func<MediaResource, string>> sort, ListRequest request, bool descending) =>
                    ListResponse<MediaResource>.Create(request, all.Where(query.Compile())));
            foreach (var response in new[] {
                await repo.GetResourcesAsync(Org.Id, ListRequest.Create(1, 10)),
                await repo.GetResourcesForLibraryAsync(Org.Id, Library.Id, ListRequest.Create(1, 10)),
                await repo.GetResourcesForMediaTypeKeyLibrary(Org.Id, "images", ListRequest.Create(1, 10)) })
            {
                CollectionAssert.AreEqual(new[] { media.Id.ToString() }, response.Model.Select(x => x.Id.ToString()).ToArray());
            }
            var children = await repo.GetImmediateChildrenAsync(Org.Id, Library.Id, null, ListRequest.Create(1, 10));
            Assert.IsTrue(children.Model.Single().IsFolder);
        }

        [DataTestMethod]
        [DataRow(true, false, false)]
        [DataRow(false, true, false)]
        [DataRow(true, true, true)]
        public async Task OrganizationalEditsPreserveIdentityAndAuthorizedMetadata(bool rename, bool move, bool publish)
        {
            var parent = Folder("parent");
            var original = Folder("photo");
            original.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
            original.IsFileUpload = true;
            original.FileName = "original.png";
            original.MimeType = "image/png";
            original.StorageReferenceName = "original.png";
            original.OriginalUrl = "https://example.com/source.png";
            original.ThumbnailStorageReferenceName = "thumb.png";
            original.ThumbnailUrl = "https://example.com/thumb.png";
            original.ContentSha256 = "original-hash";
            original.ContentSize = 42;
            original.History.Add(new MediaResourceHistory { StorageReferenceName = original.StorageReferenceName });
            original.CurrentRevision = original.History[0].Id;
            var edited = Folder("photo", move ? parent.ToEntityHeader() : null);
            edited.ResourceType = original.ResourceType;
            edited.Name = rename ? "Renamed" : original.Name;
            edited.Key = "changed";
            edited.Description = "Editable description";
            edited.IsPublic = publish;
            edited.StorageReferenceName = "wrong.png";
            edited.PublicPromotedBy = EntityHeader.Create("forged", "Forged");
            var repo = new Mock<IMediaServicesRepo>();
            repo.Setup(r => r.GetMediaResourceRecordAsync(original.Id)).ReturnsAsync(original);
            repo.Setup(r => r.TryGetMediaResourceRecordAsync(parent.Id)).ReturnsAsync(parent);
            var libraries = new Mock<IMediaLibraryRepo>();
            libraries.Setup(r => r.GetMediaLibraryAsync(Library.Id)).ReturnsAsync(new MediaLibrary
            {
                Id = Library.Id.PadRight(32, '0').ToUpperInvariant(), Name = Library.Text,
                OwnerOrganization = Org, Key = "library"
            });
            // Use the canonical persisted library identity.
            var library = await libraries.Object.GetMediaLibraryAsync(Library.Id);
            original.MediaLibrary = edited.MediaLibrary = parent.MediaLibrary = library.ToEntityHeader();
            libraries.Setup(r => r.GetMediaLibraryAsync(library.Id)).ReturnsAsync(library);
            var security = new Mock<ISecurity>();
            var manager = new MediaServicesManager(repo.Object, Mock.Of<ICategoryManager>(), libraries.Object,
                Mock.Of<ITextToSpeechService>(), Mock.Of<IAdminLogger>(), Mock.Of<IAppConfig>(), Mock.Of<IDependencyManager>(), security.Object);
            var user = original.LastUpdatedBy;
            var result = await manager.UpdateMediaResourceRecordAsync(edited, Org, user);
            Assert.IsTrue(result.Successful, result.ErrorMessage);
            Assert.AreEqual(original.Id.ToString(), edited.Id.ToString());
            Assert.AreEqual(original.Key.ToString(), edited.Key.ToString());
            Assert.AreEqual(original.StorageReferenceName, edited.StorageReferenceName);
            Assert.AreEqual(original.OriginalUrl, edited.OriginalUrl);
            Assert.AreEqual(original.ThumbnailUrl, edited.ThumbnailUrl);
            Assert.AreEqual(original.DownloadPath, edited.DownloadPath);
            Assert.AreEqual(original.CurrentRevision, edited.CurrentRevision);
            Assert.AreSame(original.History, edited.History);
            Assert.AreEqual(original.ContentSha256, edited.ContentSha256);
            Assert.AreEqual("Editable description", edited.Description);
            Assert.AreEqual(publish, edited.IsPublic);
            Assert.AreEqual(publish ? user.Id : null, edited.PublicPromotedBy?.Id);
            Assert.AreEqual(move ? parent.Id.ToString() : null, edited.ParentFolder?.Id);
            repo.Verify(r => r.UpdateMediaResourceRecordAsync(edited), Times.Once);
        }

        [TestMethod]
        public async Task UnauthorizedVisibilityChangeCannotPersist()
        {
            var original = Folder("private");
            var edited = Folder("private");
            edited.Name = "Renamed";
            edited.IsPublic = true;
            var foreign = EntityHeader.Create("foreign", "Foreign");
            var repo = new Mock<IMediaServicesRepo>();
            repo.Setup(r => r.GetMediaResourceRecordAsync(original.Id)).ReturnsAsync(original);
            var security = new Mock<ISecurity>();
            security.Setup(r => r.AuthorizeAsync(It.IsAny<IOwnedEntity>(), AuthorizeResult.AuthorizeActions.Update,
                It.IsAny<EntityHeader>(), foreign, It.IsAny<string>())).ThrowsAsync(new NotAuthorizedException("Denied"));
            var manager = new MediaServicesManager(repo.Object, Mock.Of<ICategoryManager>(), Mock.Of<IMediaLibraryRepo>(),
                Mock.Of<ITextToSpeechService>(), Mock.Of<IAdminLogger>(), Mock.Of<IAppConfig>(), Mock.Of<IDependencyManager>(), security.Object);
            await Assert.ThrowsExactlyAsync<NotAuthorizedException>(() => manager.UpdateMediaResourceRecordAsync(edited, foreign, original.LastUpdatedBy));
            repo.Verify(r => r.UpdateMediaResourceRecordAsync(It.IsAny<MediaResource>()), Times.Never);
        }

        [TestMethod]
        public void FolderSummaryIncludesParentWithoutDownloadAndLegacyRootRemainsNull()
        {
            var parent = Folder("parent");
            var folder = Folder("child", parent.ToEntityHeader());
            var summary = folder.CreateSummary();
            Assert.AreEqual(parent.Id.ToString(), summary.ParentFolder.Id);
            Assert.IsNull(summary.DownloadPath);
            Assert.IsTrue(string.IsNullOrEmpty(summary.ExternalUrl));
            Assert.IsNull(parent.CreateSummary().ParentFolder);
            var validation = new ValidationResult();
            folder.Validate(validation);
            Assert.IsTrue(validation.Successful);
            folder.History.Add(new MediaResourceHistory());
            folder.Validate(validation);
            Assert.IsFalse(validation.Successful);
            Assert.ThrowsExactly<InvalidOperationException>(() => folder.SetContentType("image/png"));
        }

        [TestMethod]
        public async Task RejectsMissingNonFolderForeignLibraryAndForeignOrgParents()
        {
            var (repo, storage, records) = CreateRepo();
            var parent = Folder("parent");
            var child = Folder("child", parent.ToEntityHeader());
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.AddMediaResourceRecordAsync(child));
            records[parent.Id] = parent;
            parent.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.AddMediaResourceRecordAsync(child));
            parent.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Folder);
            parent.MediaLibrary = EntityHeader.Create("other-library", "Other");
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.AddMediaResourceRecordAsync(child));
            parent.MediaLibrary = Library;
            parent.OwnerOrganization = EntityHeader.Create("other-org", "Other");
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.AddMediaResourceRecordAsync(child));
            storage.Verify(s => s.CreateDocumentAsync(It.IsAny<MediaResource>()), Times.Never);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task MoveFileUsesStorageTokenAndPreservesIdentity(bool crossLibrary)
        {
            var (repo, storage, records) = CreateRepo();
            var root = Folder("photo");
            root.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
            root.ExternalUrl = "https://example.com/photo.png";
            var destination = Folder("destination");
            destination.MediaLibrary = crossLibrary ? EntityHeader.Create("lib2", "Other") : Library;
            records[root.Id] = root;
            records[destination.Id] = destination;
            var updated = Folder("photo", destination.ToEntityHeader());
            updated.ResourceType = root.ResourceType;
            updated.ExternalUrl = root.ExternalUrl;
            updated.MediaLibrary = destination.MediaLibrary;
            await repo.MoveMediaResourceRecordAsync(updated);
            storage.Verify(s => s.UpsertDocumentAsync(It.Is<MediaResource>(r =>
                r.Id == root.Id && r.MediaLibrary.Id == destination.MediaLibrary.Id &&
                r.ParentFolder.Id == destination.Id.ToString() && r.ExternalUrl == root.ExternalUrl), "existing-tag"), Times.Once);
            if (crossLibrary)
            {
                var movedFolder = Folder("destination");
                movedFolder.MediaLibrary = Library;
                await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.MoveMediaResourceRecordAsync(movedFolder));
            }
        }

        [TestMethod]
        public async Task MoveManagerLoadsCurrentRecordAndRejectsCrossLibraryFolders()
        {
            var original = Folder("photo");
            original.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
            original.ExternalUrl = "https://example.com/photo.png";
            var destination = new MediaLibrary { Id = "22222222222222222222222222222222", Name = "Destination", Key = "destination", OwnerOrganization = Org };
            var parent = Folder("parent");
            parent.MediaLibrary = destination.ToEntityHeader();
            var repo = new Mock<IMediaServicesRepo>();
            repo.Setup(r => r.GetMediaResourceForMoveAsync(original.Id)).ReturnsAsync(original);
            repo.Setup(r => r.TryGetMediaResourceRecordAsync(parent.Id)).ReturnsAsync(parent);
            var libraries = new Mock<IMediaLibraryRepo>();
            libraries.Setup(r => r.GetMediaLibraryAsync(destination.Id)).ReturnsAsync(destination);
            var manager = new MediaServicesManager(repo.Object, Mock.Of<ICategoryManager>(), libraries.Object,
                Mock.Of<ITextToSpeechService>(), Mock.Of<IAdminLogger>(), Mock.Of<IAppConfig>(), Mock.Of<IDependencyManager>(), Mock.Of<ISecurity>());
            var result = await manager.MoveMediaResourceAsync(original.Id, Library.Id, destination.Id, parent.Id, Org, original.LastUpdatedBy);
            Assert.IsTrue(result.Successful, result.ErrorMessage);
            Assert.AreEqual("existing-tag", original.ETag);
            Assert.AreEqual("https://example.com/photo.png", original.ExternalUrl);
            Assert.AreEqual(destination.Id.ToString(), original.MediaLibrary.Id);
            Assert.AreEqual(parent.Id.ToString(), original.ParentFolder.Id);
            repo.Verify(r => r.MoveMediaResourceRecordAsync(original), Times.Once);
            original.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Folder);
            var rejected = await manager.MoveMediaResourceAsync(original.Id, destination.Id, Library.Id, null, Org, original.LastUpdatedBy);
            Assert.IsFalse(rejected.Successful);
            repo.Verify(r => r.MoveMediaResourceRecordAsync(It.IsAny<MediaResource>()), Times.Once);
        }

        [TestMethod]
        public async Task FolderHintsUseOneBatchedQueryAndExcludeFilesAndDeletedFolders()
        {
            var (repo, storage, records) = CreateRepo();
            var first = Folder("first");
            var second = Folder("second");
            var third = Folder("third");
            var nested = Folder("nested", first.ToEntityHeader());
            var image = Folder("image", second.ToEntityHeader());
            image.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
            var deleted = Folder("deleted", third.ToEntityHeader());
            deleted.IsDeleted = true;
            var all = new[] { first, second, third, nested, image, deleted };
            storage.Setup(st => st.QuerySummaryAsync("MediaResource", It.IsAny<Expression<Func<MediaResource, bool>>>(),
                It.IsAny<Expression<Func<MediaResource, string>>>(), It.IsAny<ListRequest>(), It.IsAny<bool>()))
                .ReturnsAsync((string entityType, Expression<Func<MediaResource, bool>> query, Expression<Func<MediaResource, string>> sort, ListRequest request, bool descending) =>
                    ListResponse<MediaResource>.Create(request, all.Where(query.Compile())));
            storage.Setup(st => st.QueryAsync(It.IsAny<Expression<Func<MediaResource, bool>>>()))
                .ReturnsAsync((Expression<Func<MediaResource, bool>> query) => all.Where(query.Compile()));
            var response = await repo.GetImmediateChildrenAsync(Org.Id, Library.Id, null, ListRequest.Create(1, 10));
            var hints = response.Model.ToDictionary(item => item.Id.ToString(), item => item.HasChildFolders);
            Assert.AreEqual(true, hints[first.Id.ToString()]);
            Assert.AreEqual(false, hints[second.Id.ToString()]);
            Assert.AreEqual(false, hints[third.Id.ToString()]);
            storage.Verify(st => st.QueryAsync(It.IsAny<Expression<Func<MediaResource, bool>>>()), Times.Once);
        }

        [TestMethod]
        public async Task LibraryDeleteCheckIncludesFilesFoldersDraftsAndNestedRecords()
        {
            var (_, storage, _) = CreateRepo();
            var child = Folder("child", Folder("parent").ToEntityHeader());
            var file = Folder("file");
            file.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
            var draft = Folder("draft");
            draft.IsDraft = true;
            var unrelated = Folder("unrelated");
            unrelated.MediaLibrary = EntityHeader.Create("another", "Another");
            var deleted = Folder("deleted");
            deleted.IsDeleted = true;
            var records = new List<MediaResource> { unrelated, deleted };
            storage.Setup(st => st.QueryAsync(It.IsAny<Expression<Func<MediaResource, bool>>>()))
                .ReturnsAsync((Expression<Func<MediaResource, bool>> query) => records.Where(query.Compile()));
            var provider = new Mock<IDocumentStorageClientProvider>();
            provider.Setup(s => s.GetClient()).Returns(storage.Object);
            var services = new Mock<IDocumentCloudCachedServices>();
            services.SetupGet(s => s.AdminLogger).Returns(Mock.Of<IAdminLogger>());
            services.SetupGet(s => s.DocumentStorageClientProvider).Returns(provider.Object);
            services.SetupGet(s => s.CacheProvider).Returns(Mock.Of<ICacheProvider>());
            var repo = new MediaLibraryRepo(services.Object);
            Assert.IsFalse(await repo.HasMediaResourcesAsync(Library.Id));
            foreach (var item in new[] { child, file, draft })
            {
                records.Add(item);
                Assert.IsTrue(await repo.HasMediaResourcesAsync(Library.Id));
                records.Remove(item);
            }
        }

        [TestMethod]
        public async Task NonemptyLibraryIsNotDeleted()
        {
            var library = new MediaLibrary { Id = "11111111111111111111111111111111", Name = "Library", OwnerOrganization = Org };
            var repo = new Mock<IMediaLibraryRepo>();
            repo.Setup(r => r.GetMediaLibraryAsync(library.Id)).ReturnsAsync(library);
            repo.Setup(r => r.HasMediaResourcesAsync(library.Id)).ReturnsAsync(true);
            var manager = new MediaLibraryManager(repo.Object, Mock.Of<IAdminLogger>(), Mock.Of<IAppConfig>(), Mock.Of<IDependencyManager>(), Mock.Of<ISecurity>());
            var result = await manager.DeleteMediaLibraryAsync(library.Id, Org, Folder("user").LastUpdatedBy);
            Assert.IsFalse(result.Successful);
            repo.Verify(r => r.DeleteStateMachineAsync(It.IsAny<string>()), Times.Never);
        }

        [TestMethod]
        public async Task LibraryHintsUseOneBatchedQueryForReturnedLibraries()
        {
            var (_, storage, _) = CreateRepo();
            var first = new MediaLibrary { Id = "11111111111111111111111111111111", Name = "First", Key = "first", OwnerOrganization = Org };
            var second = new MediaLibrary { Id = "22222222222222222222222222222222", Name = "Second", Key = "second", OwnerOrganization = Org };
            var folder = Folder("child");
            folder.MediaLibrary = first.ToEntityHeader();
            var image = Folder("image");
            image.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
            image.MediaLibrary = second.ToEntityHeader();
            var libraries = new[] { first, second };
            var resources = new[] { folder, image };
            storage.Setup(st => st.QuerySummaryAsync("MediaLibrary", It.IsAny<Expression<Func<MediaLibrary, bool>>>(),
                It.IsAny<Expression<Func<MediaLibrary, string>>>(), It.IsAny<ListRequest>(), It.IsAny<bool>()))
                .ReturnsAsync((string entityType, Expression<Func<MediaLibrary, bool>> query, Expression<Func<MediaLibrary, string>> sort, ListRequest request, bool descending) =>
                    ListResponse<MediaLibrary>.Create(request, libraries.Where(query.Compile())));
            storage.Setup(st => st.QueryAsync(It.IsAny<Expression<Func<MediaResource, bool>>>()))
                .ReturnsAsync((Expression<Func<MediaResource, bool>> query) => resources.Where(query.Compile()));
            var provider = new Mock<IDocumentStorageClientProvider>();
            provider.Setup(s => s.GetClient()).Returns(storage.Object);
            var services = new Mock<IDocumentCloudCachedServices>();
            services.SetupGet(s => s.AdminLogger).Returns(Mock.Of<IAdminLogger>());
            services.SetupGet(s => s.DocumentStorageClientProvider).Returns(provider.Object);
            services.SetupGet(s => s.CacheProvider).Returns(Mock.Of<ICacheProvider>());
            var repo = new MediaLibraryRepo(services.Object);
            var response = await repo.GetMediaLibrariesForOrgsAsync(Org.Id, ListRequest.Create(1, 10));
            var hints = response.Model.ToDictionary(item => item.Id.ToString(), item => item.HasChildFolders);
            Assert.AreEqual(true, hints[first.Id.ToString()]);
            Assert.AreEqual(false, hints[second.Id.ToString()]);
            storage.Verify(st => st.QueryAsync(It.IsAny<Expression<Func<MediaResource, bool>>>()), Times.Once);
        }

        [TestMethod]
        public async Task RejectsSelfAndDescendantCycles()
        {
            var (repo, storage, records) = CreateRepo();
            var root = Folder("root");
            var child = Folder("child", root.ToEntityHeader());
            var grandchild = Folder("grandchild", child.ToEntityHeader());
            records[root.Id] = root;
            records[child.Id] = child;
            records[grandchild.Id] = grandchild;
            var self = Folder("root", root.ToEntityHeader());
            var cycle = Folder("root", grandchild.ToEntityHeader());
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.UpdateMediaResourceRecordAsync(self));
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.UpdateMediaResourceRecordAsync(cycle));
            storage.Verify(s => s.UpsertDocumentAsync(It.IsAny<MediaResource>(), It.IsAny<string>()), Times.Never);
        }

        [TestMethod]
        public async Task ChildrenQueryFiltersAtStorageAndNeverReturnsDescendants()
        {
            var (repo, storage, records) = CreateRepo();
            var root = Folder("root");
            var child = Folder("child", root.ToEntityHeader());
            var second = Folder("second", root.ToEntityHeader());
            var grandchild = Folder("grandchild", child.ToEntityHeader());
            var foreign = Folder("foreign", root.ToEntityHeader());
            foreign.OwnerOrganization = EntityHeader.Create("other", "Other");
            var otherLibrary = Folder("otherlibrary", root.ToEntityHeader());
            otherLibrary.MediaLibrary = EntityHeader.Create("other", "Other");
            var all = new[] { root, child, second, grandchild, foreign, otherLibrary };
            storage.Setup(s => s.QuerySummaryAsync("MediaResource", It.IsAny<Expression<Func<MediaResource, bool>>>(),
                    It.IsAny<Expression<Func<MediaResource, string>>>(), It.IsAny<ListRequest>(), It.IsAny<bool>()))
                .ReturnsAsync((string entityType, Expression<Func<MediaResource, bool>> query, Expression<Func<MediaResource, string>> sort, ListRequest request, bool descending) =>
                    ListResponse<MediaResource>.Create(request, all.Where(query.Compile()).OrderBy(sort.Compile())
                        .Skip((request.PageIndex - 1) * request.PageSize).Take(request.PageSize)));
            var roots = await repo.GetImmediateChildrenAsync(Org.Id, Library.Id, null, ListRequest.Create(1, 10));
            CollectionAssert.AreEqual(new[] { root.Id.ToString() }, roots.Model.Select(item => item.Id.ToString()).ToArray());
            var children = await repo.GetImmediateChildrenAsync(Org.Id, Library.Id, root.Id, ListRequest.Create(1, 1));
            CollectionAssert.AreEqual(new[] { child.Id.ToString() }, children.Model.Select(item => item.Id.ToString()).ToArray());
            Assert.IsTrue(children.Model.Single().CanExpand);
            var pageTwo = await repo.GetImmediateChildrenAsync(Org.Id, Library.Id, root.Id, ListRequest.Create(2, 1));
            CollectionAssert.AreEqual(new[] { second.Id.ToString() }, pageTwo.Model.Select(item => item.Id.ToString()).ToArray());
            var empty = await repo.GetImmediateChildrenAsync(Org.Id, Library.Id, grandchild.Id, ListRequest.Create(1, 10));
            Assert.IsFalse(empty.Model.Any());
        }

        [TestMethod]
        public async Task NonemptyFolderCannotBeDeletedIncludingDraftChildren()
        {
            var (repo, storage, records) = CreateRepo();
            var root = Folder("root");
            var child = Folder("child", root.ToEntityHeader());
            child.IsDraft = true;
            records[root.Id] = root;
            storage.Setup(s => s.QuerySummaryAsync("MediaResource", It.IsAny<Expression<Func<MediaResource, bool>>>(),
                    It.IsAny<Expression<Func<MediaResource, string>>>(), It.IsAny<ListRequest>(), It.IsAny<bool>()))
                .ReturnsAsync((string entityType, Expression<Func<MediaResource, bool>> query, Expression<Func<MediaResource, string>> sort, ListRequest request, bool descending) =>
                {
                    Assert.IsTrue(request.ShowDrafts);
                    Assert.AreEqual(1, request.PageSize);
                    return ListResponse<MediaResource>.Create(request, new[] { child }.Where(query.Compile()));
                });
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.DeleteMediaRecordAsync(root.Id));
            storage.Verify(s => s.DeleteDocumentAsync<MediaResource>(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }
    }
}
