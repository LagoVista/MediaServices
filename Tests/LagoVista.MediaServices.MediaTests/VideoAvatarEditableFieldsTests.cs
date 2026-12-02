using LagoVista.Core.Models;
using LagoVista.MediaServices.CloudRepos;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class VideoAvatarEditableFieldsTests
    {
        [TestMethod]
        public void AvatarEditUpdatesAndClearsCategoryWithoutChangingProviderIdentity()
        {
            var existing = new VideoAvatar
            {
                Category = EntityHeader.Create("11111111111111111111111111111111", "Old category"),
                ProviderAvatarId = "existing-provider-avatar"
            };
            var submitted = new VideoAvatar
            {
                Category = EntityHeader.Create("22222222222222222222222222222222", "New category"),
                ProviderAvatarId = "untrusted-provider-avatar"
            };

            var merge = typeof(VideoAvatarRepo).GetMethod("ApplyUserEditableFields", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(merge);

            merge.Invoke(null, new object[] { submitted, existing });
            Assert.AreEqual(submitted.Category.Id, existing.Category.Id);
            Assert.AreEqual(submitted.Category.Text, existing.Category.Text);
            Assert.AreEqual("existing-provider-avatar", existing.ProviderAvatarId);

            submitted.Category = null;
            merge.Invoke(null, new object[] { submitted, existing });
            Assert.IsNull(existing.Category);
            Assert.AreEqual("existing-provider-avatar", existing.ProviderAvatarId);
        }
    }
}
