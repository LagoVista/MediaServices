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
        [DataTestMethod]
        [DataRow(VideoProductionAspectRatio.Landscape16x9)]
        [DataRow(VideoProductionAspectRatio.Portrait9x16)]
        public void TemplateFieldsPreserveValuesAndResolveImages(VideoProductionAspectRatio aspect)
        {
            var composition = new VideoComposition { AspectRatio = EntityHeader<VideoProductionAspectRatio>.Create(aspect) };
            var first = new VideoCompositionBlock { SortOrder = 0 };
            first.TemplateFields.Add(new VideoCompositionTemplateField { Key = "headline", Title = "Headline", DefaultValue = "First" });
            var second = new VideoCompositionBlock { SortOrder = 1 };
            second.TemplateFields.Add(new VideoCompositionTemplateField { Key = "headline", Title = "Other", DefaultValue = "Second" });
            second.TemplateFields.Add(new VideoCompositionTemplateField { Key = "details", Title = "Details", DefaultValue = "Independent" });
            composition.Blocks.Add(second);
            composition.Blocks.Add(first);
            composition.CollectTemplateFields();
            Assert.AreEqual(2, composition.TemplateFields.Count);
            Assert.AreEqual("Headline", composition.TemplateFields[0].Title);
            Assert.AreEqual("First", composition.TemplateValues["headline"]);
            Assert.AreEqual("Independent", composition.TemplateValues["details"]);
            var label = new VideoCompositionTextLabel { TemplateFieldKey = "headline", Text = "Fallback" };
            Assert.AreEqual("First", composition.ResolveTemplateLabelText(label));
            var hash = composition.CalculateCurrentInputSha256();
            composition.TemplateValues["headline"] = "";
            Assert.AreNotEqual(hash, composition.CalculateCurrentInputSha256());
            composition.Blocks.Remove(first);
            composition.CollectTemplateFields();
            Assert.AreEqual("", composition.ResolveTemplateLabelText(label));
            composition = JsonConvert.DeserializeObject<VideoComposition>(JsonConvert.SerializeObject(composition));
            Assert.AreEqual("", composition.TemplateValues["headline"]);
            var overlay = new VideoCompositionBlockImage { UseCompositionImage = true, MediaResource = EntityHeader.Create("fallback", "Fallback") };
            Assert.AreEqual("fallback", composition.ResolveOverlayImage(overlay).Id);
            composition.Image = EntityHeader.Create("override", "Override");
            Assert.AreEqual("override", composition.ResolveOverlayImage(overlay).Id);
            overlay.UseCompositionImage = false;
            Assert.AreEqual("fallback", composition.ResolveOverlayImage(overlay).Id);
            Assert.AreEqual("Static", composition.ResolveTemplateLabelText(new VideoCompositionTextLabel { Text = "Static" }));
        }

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
