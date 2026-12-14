using LagoVista.Core.Models;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public sealed class EntityVideoCompositionDeliverableTests
    {
        [TestMethod]
        public void LegacySingleCompositionRemainsAValidDefaultDeliverable()
        {
            var info = new EntityVideoCompositionInfo
            {
                Composition = EntityHeader.Create("composition-1", "Default video")
            };

            Assert.IsTrue(info.Deliverables != null);
            Assert.AreEqual(0, info.Deliverables.Count);
            Assert.AreEqual(1, new EntityVideoCompositionSummary { VideoCompositionInfo = info }.DeliverableCount);
            Assert.IsTrue(new EntityVideoCompositionSummary { VideoCompositionInfo = info }.HasComposition);
        }

        [TestMethod]
        public void AdditionalDeliverablesRemainIndependentOfLegacyDefaultComposition()
        {
            var info = new EntityVideoCompositionInfo
            {
                Composition = EntityHeader.Create("composition-default", "Default video"),
                Locale = "en-US",
                Deliverables =
                {
                    new EntityVideoCompositionDeliverable
                    {
                        Id = "deliverable-portrait",
                        Key = "portrait",
                        Name = "Portrait overview",
                        Locale = "en-US",
                        SourceEntityProperty = "VideoPresentation",
                        Composition = EntityHeader.Create("composition-portrait", "Portrait overview"),
                        CompositionTemplate = EntityHeader.Create("template-portrait", "Portrait template"),
                        TemplateVersion = 2
                    },
                    new EntityVideoCompositionDeliverable
                    {
                        Id = "deliverable-fr",
                        Key = "overview-fr",
                        Name = "French overview",
                        Locale = "fr-FR",
                        SourceEntityProperty = "VideoPresentation",
                        Composition = EntityHeader.Create("composition-fr", "French overview"),
                        CompositionTemplate = EntityHeader.Create("template-landscape", "Landscape template"),
                        TemplateVersion = 4
                    }
                }
            };

            var summary = new EntityVideoCompositionSummary { VideoCompositionInfo = info };

            Assert.AreEqual("composition-default", info.Composition.Id);
            Assert.AreEqual(2, info.Deliverables.Count);
            Assert.AreEqual(3, summary.DeliverableCount);
            Assert.IsTrue(summary.HasComposition);
            Assert.AreNotEqual(info.Deliverables[0].Composition.Id, info.Deliverables[1].Composition.Id);
            Assert.AreEqual("en-US", info.Deliverables[0].Locale);
            Assert.AreEqual("fr-FR", info.Deliverables[1].Locale);
            Assert.AreEqual("template-portrait", info.Deliverables[0].CompositionTemplate.Id);
            Assert.AreEqual("template-landscape", info.Deliverables[1].CompositionTemplate.Id);
        }

        [TestMethod]
        public void DeliverableGetsAnIdentityWhenCreated()
        {
            var deliverable = new EntityVideoCompositionDeliverable();

            Assert.IsFalse(string.IsNullOrWhiteSpace(deliverable.Id));
        }

        [TestMethod]
        public void GeneratedMediaRetainsLocaleAndOriginFieldIdentity()
        {
            var media = new MediaResource
            {
                Locale = "fr-FR",
                OriginEntityType = "BusinessCapability",
                OriginEntity = EntityHeader.Create("capability-1", "Capability"),
                SourceEntityProperty = "VideoPresentation",
                SourceDeliverableId = "overview-fr"
            };

            Assert.AreEqual("fr-FR", media.Locale);
            Assert.AreEqual("BusinessCapability", media.OriginEntityType);
            Assert.AreEqual("capability-1", media.OriginEntity.Id);
            Assert.AreEqual("VideoPresentation", media.SourceEntityProperty);
            Assert.AreEqual("overview-fr", media.SourceDeliverableId);
        }
    }
}
