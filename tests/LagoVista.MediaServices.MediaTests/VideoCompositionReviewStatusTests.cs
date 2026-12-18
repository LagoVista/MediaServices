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
        public void MissingReviewStatusInSummaryDefaultsToNotReviewed()
        {
            var composition = new VideoComposition { ReviewStatus = null };
            Assert.AreEqual(VideoCompositionReviewStatus.NotReviewed, composition.CreateSummary().ReviewStatus.Value);
        }
    }
}
