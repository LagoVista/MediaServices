using LagoVista.MediaServices.Models;
using LagoVista.Core.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class EntityVideoTemplatePolicyTests
    {
        [TestMethod]
        public void SelectionRequiresActiveTemplateOfCorrectOrientation()
        {
            var template = new VideoCompositionTemplate { IsActive = true,
                AspectRatio = EntityHeader<VideoProductionAspectRatio>.Create(VideoProductionAspectRatio.Portrait9x16) };
            Assert.IsTrue(EntityVideoTemplateDefaults.IsValidSelection(template, true));
            Assert.IsFalse(EntityVideoTemplateDefaults.IsValidSelection(template, false));
            template.IsActive = false;
            Assert.IsFalse(EntityVideoTemplateDefaults.IsValidSelection(template, true));
            Assert.IsFalse(EntityVideoTemplateDefaults.IsValidSelection(null, true));
        }

        [TestMethod]
        public void DefaultsAndOverridesAreIndependentOfAppliedTemplate()
        {
            var defaults = new EntityVideoTemplateDefaults { TrexelLandscapeTemplateId = "wide", TrexelPortraitTemplateId = "tall",
                BusinessCapabilityLandscapeTemplateId = "bc-wide", BusinessCapabilityPortraitTemplateId = "bc-tall" };
            var info = new EntityVideoCompositionInfo { PortraitTemplateOverrideId = "special" };
            Assert.AreEqual("wide", defaults.Resolve("VirtualTeamMember", false, info));
            Assert.AreEqual("special", defaults.Resolve("VirtualTeamMember", true, info));
            info.PortraitTemplateOverrideId = null;
            Assert.AreEqual("tall", defaults.Resolve("VirtualTeamMember", true, info));
            Assert.AreEqual("bc-wide", defaults.Resolve("BusinessCapability", false, info));
            Assert.AreEqual("bc-tall", defaults.Resolve("BusinessCapability", true, info));
            Assert.IsNull(new EntityVideoTemplateDefaults().Resolve("VirtualTeamMember", true, null));
        }
    }
}
