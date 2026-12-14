using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public sealed class VideoCompositionImageAudioBlockTests
    {
        [TestMethod]
        public void ImageAudioBlockRequiresImageAndNarrationResources()
        {
            var block = new VideoCompositionBlock
            {
                Key = "slide-1",
                Role = VideoCompositionBlockRole.Content,
                Type = VideoCompositionBlockType.ImageAudio,
                MediaResource = EntityHeader.Create("image-1", "Slide image"),
                AudioMediaResource = EntityHeader.Create("audio-1", "Slide narration")
            };

            var valid = new ValidationResult();
            block.Validate(valid);
            Assert.IsTrue(valid.Successful);

            block.AudioMediaResource = null;
            var missingAudio = new ValidationResult();
            block.Validate(missingAudio);
            Assert.IsFalse(missingAudio.Successful);

            block.AudioMediaResource = EntityHeader.Create("audio-1", "Slide narration");
            block.MediaResource = null;
            var missingImage = new ValidationResult();
            block.Validate(missingImage);
            Assert.IsFalse(missingImage.Successful);
        }

        [TestMethod]
        public void ImageAudioBlockAllowsAudioDerivedDurationAndExposesFormFields()
        {
            var block = new VideoCompositionBlock
            {
                Key = "slide-1",
                Role = VideoCompositionBlockRole.Content,
                Type = VideoCompositionBlockType.ImageAudio,
                MediaResource = EntityHeader.Create("image-1", "Slide image"),
                AudioMediaResource = EntityHeader.Create("audio-1", "Slide narration"),
                DurationSeconds = null
            };

            var validation = new ValidationResult();
            block.Validate(validation);
            Assert.IsTrue(validation.Successful);
            CollectionAssert.Contains(block.GetFormFields(), nameof(VideoCompositionBlock.AudioMediaResource));
            CollectionAssert.Contains(block.GetFormFields(), nameof(VideoCompositionBlock.AudioVolume));
            CollectionAssert.Contains(block.GetFormFields(), nameof(VideoCompositionBlock.AudioFadeInSeconds));
            CollectionAssert.Contains(block.GetFormFields(), nameof(VideoCompositionBlock.AudioFadeOutSeconds));
        }

        [TestMethod]
        public void NarrationAudioAndVolumeAreCompositionInputs()
        {
            var composition = new VideoComposition
            {
                Blocks =
                {
                    new VideoCompositionBlock
                    {
                        Key = "slide-1",
                        SortOrder = 0,
                        Role = VideoCompositionBlockRole.Content,
                        Type = VideoCompositionBlockType.ImageAudio,
                        MediaResource = EntityHeader.Create("image-1", "Slide image"),
                        AudioMediaResource = EntityHeader.Create("audio-1", "Slide narration")
                    }
                }
            };

            var firstHash = composition.CalculateCurrentInputSha256();
            composition.Blocks[0].AudioMediaResource = EntityHeader.Create("audio-2", "Updated narration");
            Assert.AreNotEqual(firstHash, composition.CalculateCurrentInputSha256());

            var secondHash = composition.CalculateCurrentInputSha256();
            composition.Blocks[0].AudioVolume = 0.5;
            Assert.AreNotEqual(secondHash, composition.CalculateCurrentInputSha256());
        }

        [TestMethod]
        public void ImageAudioBlockRoundTripsThroughJsonAndBlockTemplate()
        {
            var block = new VideoCompositionBlock
            {
                Key = "slide-1",
                Role = VideoCompositionBlockRole.Content,
                Type = VideoCompositionBlockType.ImageAudio,
                MediaResource = EntityHeader.Create("image-1", "Slide image"),
                AudioMediaResource = EntityHeader.Create("audio-1", "Slide narration"),
                AudioVolume = 0.85,
                AudioFadeInSeconds = 0.25,
                AudioFadeOutSeconds = 0.5
            };

            var restored = JsonConvert.DeserializeObject<VideoCompositionBlock>(JsonConvert.SerializeObject(block));
            Assert.AreEqual(VideoCompositionBlockType.ImageAudio, restored.Type);
            Assert.AreEqual("image-1", restored.MediaResource.Id);
            Assert.AreEqual("audio-1", restored.AudioMediaResource.Id);
            Assert.AreEqual(0.85, restored.AudioVolume);
            Assert.AreEqual(0.25, restored.AudioFadeInSeconds);
            Assert.AreEqual(0.5, restored.AudioFadeOutSeconds);

            var template = new VideoCompositionBlockTemplate { Block = block };
            Assert.AreEqual("audio-1", template.CreateSummary().AudioMediaResource.Id);
        }

        [TestMethod]
        public void LegacyImageAndVideoBlockTypesKeepTheirNumericValues()
        {
            Assert.AreEqual(0, (int)VideoCompositionBlockType.Image);
            Assert.AreEqual(1, (int)VideoCompositionBlockType.Video);
            Assert.AreEqual(2, (int)VideoCompositionBlockType.ImageAudio);
        }
    }
}
