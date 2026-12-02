using LagoVista.CloudStorage.DocumentDB;
using LagoVista.CloudStorage.Interfaces;
using LagoVista.Core.Interfaces;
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
            Id = id,
            Name = id,
            Key = id.ToLowerInvariant(),
            OwnerOrganization = Org,
            MediaLibrary = Library,
            ParentFolder = parent,
            IsFileUpload = false,
            ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Folder),
            ETag = "existing-tag"
        };

        private static (MediaServicesRepo repo, Mock<IDocumentStorageClient> storage, Dictionary<string, MediaResource> records) CreateRepo()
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
            var cache = new Mock<ICacheProvider>();
            cache.Setup(s => s.AttemptAcquireLockAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan?>())).ReturnsAsync(true);
            cache.Setup(s => s.ReleaseLockAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            var services = new Mock<IDocumentCloudCachedServices>();
            services.SetupGet(s => s.AdminLogger).Returns(Mock.Of<IAdminLogger>());
            services.SetupGet(s => s.DocumentStorageClientProvider).Returns(provider.Object);
            services.SetupGet(s => s.CacheProvider).Returns(cache.Object);
            return (new MediaServicesRepo(Mock.Of<ICloudFileStorageClient>(), services.Object), storage, records);
        }

        [TestMethod]
        public void FolderSummaryIncludesParentWithoutDownloadAndLegacyRootRemainsNull()
        {
            var parent = Folder("parent");
            var folder = Folder("child", parent.ToEntityHeader());
            var summary = folder.CreateSummary();
            Assert.AreEqual(parent.Id, summary.ParentFolder.Id);
            Assert.IsNull(summary.DownloadPath);
            Assert.IsTrue(string.IsNullOrEmpty(summary.ExternalUrl));
            Assert.IsNull(parent.CreateSummary().ParentFolder);
            var validation = new ValidationResult();
            folder.Validate(validation);
            Assert.IsTrue(validation.Successful);
            folder.History.Add(new MediaResourceHistory());
            folder.Validate(validation);
            Assert.IsFalse(validation.Successful);
            Assert.ThrowsException<InvalidOperationException>(() => folder.SetContentType("image/png"));
        }

        [TestMethod]
        public async Task RejectsMissingNonFolderForeignLibraryAndForeignOrgParents()
        {
            var (repo, storage, records) = CreateRepo();
            var parent = Folder("parent");
            var child = Folder("child", parent.ToEntityHeader());
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => repo.AddMediaResourceRecordAsync(child));
            records[parent.Id] = parent;
            parent.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Picture);
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => repo.AddMediaResourceRecordAsync(child));
            parent.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Folder);
            parent.MediaLibrary = EntityHeader.Create("other-library", "Other");
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => repo.AddMediaResourceRecordAsync(child));
            parent.MediaLibrary = Library;
            parent.OwnerOrganization = EntityHeader.Create("other-org", "Other");
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => repo.AddMediaResourceRecordAsync(child));
            storage.Verify(s => s.CreateDocumentAsync(It.IsAny<MediaResource>()), Times.Never);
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
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => repo.UpdateMediaResourceRecordAsync(self));
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => repo.UpdateMediaResourceRecordAsync(cycle));
            storage.Verify(s => s.UpsertDocumentAsync(It.IsAny<MediaResource>(), It.IsAny<string>()), Times.Never);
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
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => repo.DeleteMediaRecordAsync(root.Id));
            storage.Verify(s => s.DeleteDocumentAsync<MediaResource>(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }
    }
}
