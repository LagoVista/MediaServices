using LagoVista.MediaServices.Managers;
using LagoVista.MediaServices.Models.Icons;
using LagoVista.MediaServices.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System.IO;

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
        public void FitsVisibleBoundsAndKeepsExteriorClearAndInteriorWhite()
        {
            using var source = new Image<Rgba32>(200,140);
            for (int y=12;y<62;y++)
            for (int x=14;x<114;x++)
                source[x,y] = new Rgba32(25,118,210,254);
            for (int y=25;y<45;y++)
            for (int x=40;x<88;x++)
                source[x,y] = x < 65 ? default : new Rgba32(254,254,254,254);
            source[0,0] = new Rgba32(0,0,0,2);
            using var stream = new MemoryStream();
            source.SaveAsPng(stream);
            using var icon = IconLayout.Render(stream.ToArray(),true);
            Assert.AreEqual(200,icon.Height);
            Assert.AreEqual(0,(int)icon[14,100].A);
            Assert.AreEqual(255,(int)icon[15,100].A);
            Assert.AreEqual(255,(int)icon[184,100].A);
            Assert.AreEqual(0,(int)icon[185,100].A);
            Assert.AreEqual(0,(int)icon[100,56].A);
            Assert.AreEqual(255,(int)icon[100,57].A);
            var white = new Rgba32(255,255,255,255);
            Assert.AreEqual(white,icon[80,100]);
            Assert.AreEqual(white,icon[120,100]);
            IconLayout.Resize(icon,32);
            Assert.AreEqual(white,icon[16,16]);
            Assert.AreEqual(0,(int)icon[0,0].A);
            using var original = IconLayout.Render(stream.ToArray(),false);
            Assert.AreEqual(140,original.Height);
            Assert.AreEqual(0,(int)original[45,30].A);
        }

        [TestMethod]
        public void ClearsFaintExteriorNoiseButRetainsAntialiasing()
        {
            using var source = new Image<Rgba32>(100,100);
            source[20,20] = new Rgba32(0,0,255,1);
            source[21,20] = new Rgba32(0,0,255,85);
            source[22,20] = new Rgba32(253,253,253,254);
            IconLayout.Resize(source,100);
            Assert.AreEqual(0,(int)source[20,20].A);
            Assert.AreEqual(85,(int)source[21,20].A);
            Assert.AreEqual(new Rgba32(255,255,255,255),source[22,20]);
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
