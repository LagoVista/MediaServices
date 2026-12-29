using LagoVista.MediaServices.Managers;
using LagoVista.MediaServices.Models.Icons;
using LagoVista.MediaServices.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class IconAlphaReviewTests
    {
        [TestMethod]
        public void CountsOnlyClearPixelsDisconnectedFromTheExterior()
        {
            var mask = new bool[5,5];
            for (int n=0; n<5; n++)
                mask[n,0] = mask[0,n] = mask[n,4] = mask[4,n] = true;
            Assert.AreEqual(0, IconAlphaReview.CountEnclosed((bool[,])mask.Clone()));
            mask[2,2] = true;
            Assert.AreEqual(1, IconAlphaReview.CountEnclosed((bool[,])mask.Clone()));
            mask[2,1] = true;
            Assert.AreEqual(0, IconAlphaReview.CountEnclosed(mask));
        }

        [TestMethod]
        public void SemanticStyleRequiresOpaqueWhiteInside()
        {
            var request = new LagoVistaIconGenerationRequest { Meaning = "Audio library" };
            request.SourceEntity.DisplayName = "Audio Library";
            var prompt = new LagoVistaIconPromptBuilder().BuildPrompt(request, new LagoVistaIconStyleProfile()).Result;
            StringAssert.Contains(prompt, "opaque white (#FFFFFF, alpha 255)");
            StringAssert.Contains(prompt, "fully transparent");
            Assert.IsFalse(prompt.Contains("cutout-style"));
        }
    }
}
