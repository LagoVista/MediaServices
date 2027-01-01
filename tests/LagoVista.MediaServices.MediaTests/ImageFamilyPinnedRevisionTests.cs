using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Managers;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class ImageFamilyPinnedRevisionTests
    {
        private static readonly EntityHeader Org = EntityHeader.Create("CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC", "Organization");
        private static readonly EntityHeader User = EntityHeader.Create("DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD", "User");

        [DataTestMethod]
        [DataRow("committed", true)]
        [DataRow("ready", true)]
        [DataRow("historical", true)]
        [DataRow("pending", false)]
        [DataRow("pending-pointer", false)]
        [DataRow("failed", false)]
        [DataRow("deprecated", false)]
        [DataRow("missing", false)]
        [DataRow("folder", false)]
        [DataRow("nonimage", false)]
        [DataRow("no-storage", false)]
        [DataRow("no-hash", false)]
        [DataRow("no-size", false)]
        public async Task PinRequiresAnAuthorizedCommittedImageRevision(string scenario, bool expected)
        {
            var revision = new MediaResourceHistory
            {
                Id = "revision-1",
                MimeType = "image/png",
                StorageReferenceName = "revision-1.png",
                ContentSize = 360,
                ContentSha256 = new string('a', 64)
            };
            var resource = new MediaResource
            {
                Id = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                OwnerOrganization = Org,
                Name = "Synthetic image",
                Key = "synthetic-image",
                CurrentRevision = revision.Id
            };
            resource.History.Add(revision);

            switch (scenario)
            {
                case "ready":
                    revision.Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Ready);
                    break;
                case "historical":
                    resource.CurrentRevision = "revision-2";
                    resource.History.Add(new MediaResourceHistory { Id = "revision-2" });
                    break;
                case "pending":
                    revision.Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Pending);
                    break;
                case "pending-pointer":
                    resource.PendingRevision = revision.Id;
                    break;
                case "failed":
                    revision.Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Failed);
                    break;
                case "deprecated":
                    revision.Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Deprecated);
                    break;
                case "missing":
                    resource.History.Clear();
                    break;
                case "folder":
                    resource.ResourceType = EntityHeader<MediaResourceTypes>.Create(MediaResourceTypes.Folder);
                    break;
                case "nonimage":
                    revision.MimeType = "video/mp4";
                    break;
                case "no-storage":
                    revision.StorageReferenceName = null;
                    break;
                case "no-hash":
                    revision.ContentSha256 = null;
                    break;
                case "no-size":
                    revision.ContentSize = null;
                    break;
            }

            var family = new ImageFamily
            {
                Id = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB",
                Name = "Synthetic style",
                Key = "synthetic-style",
                OwnerOrganization = Org,
                CreatedBy = User,
                LastUpdatedBy = User,
                CreationDate = "2026-12-30T00:00:00.000Z",
                LastUpdatedDate = "2026-12-30T00:00:00.000Z",
                Description = "Synthetic DEV test fixture.",
                StyleGuidance = "Use the pinned image."
            };
            family.PinnedReferenceImages.Add(new ImageFamilyReference
            {
                MediaResource = EntityHeader.Create(resource.Id, resource.Name),
                RevisionId = revision.Id
            });

            var mediaRepo = new Mock<IMediaServicesRepo>();
            mediaRepo.Setup(repo => repo.TryGetMediaResourceRecordAsync(resource.Id)).ReturnsAsync(resource);
            var familyRepo = new Mock<IImageFamilyRepo>();
            familyRepo.Setup(repo => repo.QueryKeyInUseAsync(family.Key, Org.Id, null)).ReturnsAsync(false);
            familyRepo.Setup(repo => repo.AddImageFamilyAsync(family)).Returns(Task.CompletedTask);
            var security = new Mock<ISecurity>();
            security.Setup(service => service.AuthorizeAsync(
                It.IsAny<IOwnedEntity>(), It.IsAny<AuthorizeResult.AuthorizeActions>(),
                It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>(), It.IsAny<string>()))
                .Returns(Task.CompletedTask);
            var manager = new ImageFamilyManager(familyRepo.Object, new Mock<IAdminLogger>().Object,
                new Mock<IAppConfig>().Object, new Mock<IDependencyManager>().Object, security.Object, mediaRepo.Object);

            var result = await manager.AddImageFamilyAsync(family, Org, User);

            Assert.AreEqual(expected, result.Successful, scenario);
            security.Verify(service => service.AuthorizeAsync(resource, AuthorizeResult.AuthorizeActions.Read,
                User, Org, It.IsAny<string>()), Times.Once);
            familyRepo.Verify(repo => repo.AddImageFamilyAsync(family), expected ? Times.Once() : Times.Never());
            Assert.AreEqual("revision-1", family.PinnedReferenceImages[0].RevisionId);
        }
    }
}