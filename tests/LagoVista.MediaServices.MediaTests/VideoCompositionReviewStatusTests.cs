using LagoVista.Core.Models;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class VideoCompositionReviewStatusTests
    {
        [TestMethod]
        public void AvatarFormIncludesCategory()
        {
            CollectionAssert.Contains(new VideoAvatar().GetFormFields(), nameof(VideoAvatar.Category));
        }

        [TestMethod]
        public void NewAndLegacyCompositionsDefaultToNotReviewed()
        {
            Assert.AreEqual(VideoCompositionReviewStatus.NotReviewed, new VideoComposition().ReviewStatus.Value);
            var legacy = JsonConvert.DeserializeObject<VideoComposition>("{}");
            Assert.AreEqual(VideoCompositionReviewStatus.NotReviewed, legacy.ReviewStatus.Value);
            CollectionAssert.Contains(legacy.GetFormFieldsCol2(), nameof(VideoComposition.ReviewStatus));
        }

        [TestMethod]
        public void ReviewStatusIsIndependentOfProcessingAndAssemblyInputs()
        {
            var composition = new VideoComposition();
            var originalHash = composition.CalculateCurrentInputSha256();
            composition.ReviewStatus = EntityHeader<VideoCompositionReviewStatus>.Create(VideoCompositionReviewStatus.Approved);
            Assert.AreEqual(originalHash, composition.CalculateCurrentInputSha256());
            composition.SetStatus(VideoCompositionStatus.Completed);
            Assert.AreEqual(VideoCompositionReviewStatus.Approved, composition.ReviewStatus.Value);
            Assert.AreEqual(VideoCompositionReviewStatus.Approved, composition.CreateSummary().ReviewStatus.Value);
            var restored = JsonConvert.DeserializeObject<VideoComposition>(JsonConvert.SerializeObject(composition));
            Assert.AreEqual(VideoCompositionReviewStatus.Approved, restored.ReviewStatus.Value);
            Assert.AreEqual(VideoCompositionStatus.Completed, restored.Status.Value);
        }

        [TestMethod]
        public void PublishedTemplateTracksCompletedOutputNotEditor()
        {
            var composition = new VideoComposition
            {
                SourceCompositionTemplate = new EntityHeader { Id = "template" },
                SourceCompositionTemplateVersion = 1
            };
            composition.CaptureAssemblyTemplate();
            composition.SourceCompositionTemplateVersion = 2;
            composition.RecordCompletedTemplate(false);
            composition.CapturePublicationTemplate();
            composition.RecordCompletedTemplate(true);
            composition.VimeoVideoUrl = "https://vimeo.com/123";
            Assert.IsTrue(composition.IsPublishedTemplateCurrent("template", 1));
            Assert.IsFalse(composition.IsPublishedTemplateCurrent("template", 2));
            composition.CaptureAssemblyTemplate();
            composition.RecordCompletedTemplate(false);
            composition.CapturePublicationTemplate();
            // A pending or failed replacement must not change the published version.
            Assert.IsTrue(composition.IsPublishedTemplateCurrent("template", 1));
            composition.RecordCompletedTemplate(true);
            Assert.IsTrue(composition.IsPublishedTemplateCurrent("template", 2));
            var restored = JsonConvert.DeserializeObject<VideoComposition>(JsonConvert.SerializeObject(composition));
            Assert.IsTrue(restored.IsPublishedTemplateCurrent("template", 2));
        }

        [TestMethod]
        public void LegacyPublicationDoesNotClaimUnknownTemplateVersion()
        {
            var composition = new VideoComposition { VimeoVideoUrl = "https://vimeo.com/123" };
            Assert.IsFalse(composition.IsPublishedTemplateCurrent("template", 1));
        }

        [TestMethod]
        public void MissingReviewStatusInSummaryDefaultsToNotReviewed()
        {
            var composition = new VideoComposition { ReviewStatus = null };
            Assert.AreEqual(VideoCompositionReviewStatus.NotReviewed, composition.CreateSummary().ReviewStatus.Value);
        }
    }
}
