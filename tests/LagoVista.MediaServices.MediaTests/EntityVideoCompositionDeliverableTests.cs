using LagoVista.Core.Models;
using LagoVista.MediaServices.Managers;
using System.Collections.Generic;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public sealed class EntityVideoCompositionDeliverableTests
    {
        [TestMethod]
        public void TemplateFreePresenterCanStartOrResumeNarration()
        {
            var content = new VideoCompositionContent { Title = "Capability", Script = "Introduction" };
            var item = new EntityVideoCompositionDeliverable { TemplateVersion = 0, VideoAvatar = EntityHeader.Create("avatar", "Presenter") };
            var hash = EntityVideoCompositionManager.CalculateSourceContentSha256(content, null, item.VideoAvatar);
            Assert.AreEqual(hash, EntityVideoCompositionManager.CalculatePreparedContentHash(content, item));
            content.Script = "Changed introduction";
            Assert.AreNotEqual(hash, EntityVideoCompositionManager.CalculatePreparedContentHash(content, item));
        }

        [TestMethod]
        public void StoredPresenterKeepsItsDeliverableIdAcrossSourceReads()
        {
            const string json = @"{""Deliverables"":[{""_id"":""abc123"",""VideoProduction"":{""Id"":""presenter""},""Composition"":null},{""Id"":""other""}]}";
            var document = Newtonsoft.Json.Linq.JObject.Parse(json);
            var info = document.ToObject<EntityVideoCompositionInfo>();
            var presenter = info.Deliverables.Single(item => item.Id == "abc123");
            Assert.AreEqual("presenter", presenter.VideoProduction.Id);
            Assert.IsNull(presenter.Composition);
            Assert.AreEqual("other", info.Deliverables[1].Id);
            var saved = Newtonsoft.Json.Linq.JObject.FromObject(presenter);
            Assert.AreEqual("abc123", (string)saved["Id"]);
            Assert.IsNull(saved["_id"]);
        }

        [TestMethod]
        public void CapabilitySlidesSelectImageAudioContentAfterPresenterVideo()
        {
            var presenter = new VideoCompositionBlock { Role = VideoCompositionBlockRole.Content, Type = VideoCompositionBlockType.Video, SortOrder = 1 };
            var slides = new VideoCompositionBlock { Role = VideoCompositionBlockRole.Content, Type = VideoCompositionBlockType.ImageAudio, SortOrder = 2 };
            var blocks = new List<VideoCompositionBlock>
            {
                new VideoCompositionBlock { Role = VideoCompositionBlockRole.Intro, Type = VideoCompositionBlockType.Video, SortOrder = 0 },
                presenter,
                slides,
                new VideoCompositionBlock { Role = VideoCompositionBlockRole.CallToAction, Type = VideoCompositionBlockType.Video, SortOrder = 3 }
            };

            Assert.AreSame(slides, EntityVideoCompositionManager.SelectCapabilityContentBlock(blocks));
            Assert.AreEqual(VideoCompositionBlockType.Video, presenter.Type);
            Assert.AreEqual(4, blocks.Count);
            blocks.Remove(slides);
            Assert.IsNull(EntityVideoCompositionManager.SelectCapabilityContentBlock(blocks));
        }

        [TestMethod]
        public void CapabilitySlidesRetainLegacyUnassignedImageAudioFallback()
        {
            var slides = new VideoCompositionBlock { Role = VideoCompositionBlockRole.None, Type = VideoCompositionBlockType.ImageAudio };
            Assert.AreSame(slides, EntityVideoCompositionManager.SelectCapabilityContentBlock(new List<VideoCompositionBlock> { slides }));
        }


        [TestMethod]
        public void RecoverHeadingFromMatchingSavedBulletsAndCompactRows()
        {
            var slide = new VideoCompositionBlock { Key = "capability-slide-2", SortOrder = 2, Type = VideoCompositionBlockType.ImageAudio };
            var points = new List<string> { "A", "B", "C", "D", "E" };
            foreach (var point in points) slide.CompositionLabels.Add(new VideoCompositionTextLabel { X = 115, Text = "• " + point });
            var video = new VideoComposition { SourceEntityType = "BusinessCapability", Blocks = new List<VideoCompositionBlock> { slide } };
            var source = new VideoCompositionContent();
            source.Slides.Add(new VideoCompositionSlideContent { Title = "Saved heading", BulletPoints = points });
            Assert.IsTrue(EntityVideoCompositionManager.RefreshGeneratedSlides(video, source));
            Assert.AreEqual("Saved heading", slide.CompositionLabels[0].Text);
            Assert.AreEqual(6, slide.CompositionLabels.Count);
            Assert.IsTrue(slide.CompositionLabels[2].Y - slide.CompositionLabels[1].Y < 185);
            Assert.IsTrue(slide.CompositionLabels.Last().Y + 2 * slide.CompositionLabels.Last().FontSize < 1080);
            Assert.IsFalse(EntityVideoCompositionManager.RefreshGeneratedSlides(video, source));
        }

        [TestMethod]
        public void RefreshOnlyGeneratedCapabilitySlidesOnce()
        {
            var slide = new VideoCompositionBlock { Key = "capability-slide-2", SortOrder = 2, Type = VideoCompositionBlockType.ImageAudio };
            slide.CompositionLabels.Add(new VideoCompositionTextLabel { Y = 378, FontSize = 64, Text = "Old title" });
            slide.CompositionLabels.Add(new VideoCompositionTextLabel { X = 153, Y = 518, FontSize = 48, Text = "• One\n• Two\n• Three" });
            var video = new VideoComposition { SourceEntityType = "VirtualTeamMember", Blocks = new List<VideoCompositionBlock> { slide } };
            Assert.IsFalse(EntityVideoCompositionManager.RefreshGeneratedSlides(video));
            video.SourceEntityType = "BusinessCapability";
            Assert.IsTrue(EntityVideoCompositionManager.RefreshGeneratedSlides(video));
            Assert.AreEqual(4, slide.CompositionLabels.Count);
            Assert.AreEqual("Old title", slide.CompositionLabels.First().Text);
            Assert.AreEqual("• Three", slide.CompositionLabels.Last().Text);
            Assert.IsFalse(EntityVideoCompositionManager.RefreshGeneratedSlides(video));
        }

        [TestMethod]
        public void ActualFourSceneReferenceShapeExpandsFiveSavedSlidesAndKeepsPresenter()
        {
            // The actual DEV template stores identity, type and role on the references,
            // but the artwork and labels on the independently saved scene designs.
            var references = new List<VideoCompositionBlock>
            {
                new VideoCompositionBlock { Key = "trexel-intro-landscape", SortOrder = 0, Type = VideoCompositionBlockType.Video, Role = VideoCompositionBlockRole.Intro, SourceBlockTemplate = EntityHeader.Create("intro", "Introduction") },
                new VideoCompositionBlock { Key = "trexel-video-landscape", SortOrder = 1, Type = VideoCompositionBlockType.Video, Role = VideoCompositionBlockRole.Content, SourceBlockTemplate = EntityHeader.Create("presenter", "Trexel video") },
                new VideoCompositionBlock { Key = "business-capability-details", SortOrder = 2, Type = VideoCompositionBlockType.ImageAudio, Role = VideoCompositionBlockRole.Content, SourceBlockTemplate = EntityHeader.Create("details", "Details") },
                new VideoCompositionBlock { Key = "trexel-cta-landscape", SortOrder = 3, Type = VideoCompositionBlockType.Video, Role = VideoCompositionBlockRole.CallToAction, SourceBlockTemplate = EntityHeader.Create("cta", "Closing") }
            };
            var designs = new List<VideoCompositionBlock>
            {
                new VideoCompositionBlock { Type = VideoCompositionBlockType.Video, MediaResource = EntityHeader.Create("intro-video", "Intro"), DurationSeconds = 15 },
                new VideoCompositionBlock { Type = VideoCompositionBlockType.Video, MediaResource = EntityHeader.Create("sample-presenter", "Unrelated sample"), DurationSeconds = 37 },
                new VideoCompositionBlock { Type = VideoCompositionBlockType.ImageAudio, MediaResource = EntityHeader.Create("slide-image", "Artwork") },
                new VideoCompositionBlock { Type = VideoCompositionBlockType.Video, MediaResource = EntityHeader.Create("cta-video", "CTA") }
            };
            designs[0].CompositionLabels.Add(new VideoCompositionTextLabel { Binding = VideoCompositionLabelBinding.Title, Text = "Name" });
            designs[2].OverlayImages.Add(new VideoCompositionBlockImage { MediaResource = EntityHeader.Create("overlay", "Artwork") });
            var scenes = references.Select((reference, index) => EntityVideoCompositionManager.MaterializeCapabilityScene(reference, designs[index])).ToList();
            var source = new VideoCompositionContent { Script = "Saved introduction." };
            var titles = new[] { "What Engineering Change Delivery Does", "The Delivery Basis", "From Request to Outcome", "Evidence and Disposition", "Clear Capability Boundaries" };
            foreach (var title in titles)
                source.Slides.Add(new VideoCompositionSlideContent { Title = title, BulletPoints = new List<string> { "First", "Second", "Third" }, NarrationScript = "Saved narration." });
            var audio = Enumerable.Range(0, 5).Select(i => EntityHeader.Create("audio-" + i, "Narration")).ToList();
            var blocks = EntityVideoCompositionManager.ExpandCapabilityScenes(scenes, source, EntityHeader.Create("actual-presenter", "Presenter"), 8,
                audio, VideoProductionAspectRatio.Landscape16x9, new VideoCompositionContent { Title = "Alex Morgan" });

            Assert.AreEqual(8, blocks.Count);
            CollectionAssert.AreEqual(Enumerable.Range(0, 8).ToList(), blocks.Select(block => block.SortOrder).ToList());
            Assert.AreEqual("intro-video", blocks[0].MediaResource.Id);
            Assert.AreEqual("Alex Morgan", blocks[0].CompositionLabels.Single().Text);
            Assert.AreEqual("actual-presenter", blocks[1].MediaResource.Id);
            Assert.AreEqual(8.0, blocks[1].DurationSeconds.Value);
            Assert.AreEqual("cta-video", blocks[7].MediaResource.Id);
            for (var index = 0; index < 5; index++)
            {
                var block = blocks[index + 2];
                Assert.IsNull(block.SourceBlockTemplate);
                Assert.AreEqual(VideoCompositionBlockType.ImageAudio, block.Type);
                Assert.AreEqual("slide-image", block.MediaResource.Id);
                Assert.AreEqual(audio[index].Id, block.AudioMediaResource.Id);
                CollectionAssert.AreEqual(new[] { titles[index], "• First", "• Second", "• Third" }, block.CompositionLabels.Select(x => x.Text).ToArray());
                Assert.IsTrue(block.CompositionLabels.Skip(1).All(x => x.Bold == true && x.FontSize == 74 && x.MaxWidth == 1689));
                Assert.IsTrue(block.CompositionLabels.All(label => label.Binding == VideoCompositionLabelBinding.None));
                Assert.AreEqual(0, block.OverlayImages.Count);
                Assert.IsNull(block.DurationSeconds);
            }
            Assert.AreEqual(8, blocks.Select(block => block.Id).Distinct().Count());
            Assert.IsNull(references[2].MediaResource);
            Assert.AreEqual(0, designs[2].CompositionLabels.Count);
            Assert.AreEqual("sample-presenter", designs[1].MediaResource.Id);
        }

        [TestMethod]
        public void CapabilityTemplateRefreshReusesMediaAndAppliesUpdatedSceneDesign()
        {
            var template = new VideoCompositionTemplate { Id = "A17E0000000000000000000000000301", Name = "Capability master", Version = 1 };
            var presenter = new VideoCompositionBlock { Key = "presenter", SortOrder = 0, Type = VideoCompositionBlockType.Video, Role = VideoCompositionBlockRole.Content };
            var detail = new VideoCompositionBlock { Key = "details", SortOrder = 1, Type = VideoCompositionBlockType.ImageAudio, Role = VideoCompositionBlockRole.Content, MediaResource = EntityHeader.Create("old-art", "Old artwork") };
            var closing = new VideoCompositionBlock { Key = "closing", SortOrder = 2, Type = VideoCompositionBlockType.Video, Role = VideoCompositionBlockRole.CallToAction, MediaResource = EntityHeader.Create("old-ending", "Old closing") };
            presenter.CompositionLabels.Add(new VideoCompositionTextLabel { Binding = VideoCompositionLabelBinding.Title, Text = "Presenter" });
            var scenes = new List<VideoCompositionBlock> { presenter, detail, closing };
            var content = new VideoCompositionContent { Script = "Introduction", Title = "Capability" };
            content.Slides.Add(new VideoCompositionSlideContent { Title = "Slide 1", BulletPoints = new List<string> { "First" }, NarrationScript = "First narration" });
            content.Slides.Add(new VideoCompositionSlideContent { Title = "Slide 2", BulletPoints = new List<string> { "Second" }, NarrationScript = "Second narration" });
            var audio = new List<EntityHeader> { EntityHeader.Create("audio-1", "Audio 1"), EntityHeader.Create("audio-2", "Audio 2") };
            var composition = new VideoComposition
            {
                SourceEntityType = "BusinessCapability",
                SourceCompositionTemplate = template.ToEntityHeader(),
                SourceCompositionTemplateVersion = 1,
                SourceContentSha256 = EntityVideoCompositionManager.CalculateSourceContentSha256(content, template, null),
                SourcePresenterTitle = "Existing presenter",
                BackgroundMediaResource = EntityHeader.Create("existing-backdrop", "Existing background"),
                BackgroundAudioMediaResource = EntityHeader.Create("existing-music", "Existing soundtrack"),
                BackgroundAudioVolume = .2,
                BackgroundAudioFadeInSeconds = 1,
                BackgroundAudioFadeOutSeconds = 2,
                LoopBackgroundAudio = true,
                Blocks = EntityVideoCompositionManager.ExpandCapabilityScenes(scenes, content, EntityHeader.Create("actual-video", "Presenter"), 9, audio,
                    VideoProductionAspectRatio.Landscape16x9, new VideoCompositionContent { Title = "Existing presenter" })
            };
            var ids = composition.Blocks.Where(b => b.Type == VideoCompositionBlockType.ImageAudio).Select(b => b.Id).ToArray();
            template.Version = 2;
            template.BackgroundMediaResource = EntityHeader.Create("new-backdrop", "New background");
            template.BackgroundAudioMediaResource = EntityHeader.Create("music", "New music");
            template.BackgroundAudioVolume = .35;
            template.BackgroundAudioFadeInSeconds = 3;
            template.BackgroundAudioFadeOutSeconds = 4;
            template.LoopBackgroundAudio = false;
            presenter.PresenterScale = .8;
            // A referenced block design can change without a master version increment;
            // the current scene resolution is supplied to the same expansion every time.
            detail.MediaResource = EntityHeader.Create("new-art", "New artwork");
            detail.SortOrder = 2;
            closing.MediaResource = EntityHeader.Create("new-ending", "New closing");
            closing.SortOrder = 1;
            Assert.IsNull(EntityVideoCompositionManager.ApplyCapabilityTemplate(composition, template, scenes, content));
            Assert.AreEqual(2, composition.SourceCompositionTemplateVersion);
            Assert.AreEqual("actual-video", composition.Blocks[0].MediaResource.Id);
            Assert.AreEqual(9.0, composition.Blocks[0].DurationSeconds.Value);
            Assert.AreEqual(.8, composition.Blocks[0].PresenterScale);
            Assert.AreEqual("Existing presenter", composition.Blocks[0].CompositionLabels[0].Text);
            Assert.AreEqual("new-ending", composition.Blocks[1].MediaResource.Id);
            Assert.AreEqual("existing-backdrop", composition.BackgroundMediaResource.Id);
            Assert.AreEqual("existing-music", composition.BackgroundAudioMediaResource.Id);
            Assert.AreEqual(.2, composition.BackgroundAudioVolume);
            Assert.AreEqual(1d, composition.BackgroundAudioFadeInSeconds);
            Assert.AreEqual(2d, composition.BackgroundAudioFadeOutSeconds);
            Assert.IsTrue(composition.LoopBackgroundAudio);
            var refreshed = composition.Blocks.Skip(2).ToArray();
            CollectionAssert.AreEqual(ids, refreshed.Select(b => b.Id).ToArray());
            CollectionAssert.AreEqual(new[] { "audio-1", "audio-2" }, refreshed.Select(b => b.AudioMediaResource.Id).ToArray());
            Assert.IsTrue(refreshed.All(b => b.MediaResource.Id == "new-art"));
            Assert.AreEqual("Slide 1", refreshed[0].CompositionLabels[0].Text);
            var hash = composition.CalculateCurrentInputSha256();
            Assert.IsNull(EntityVideoCompositionManager.ApplyCapabilityTemplate(composition, template, scenes, content));
            Assert.AreEqual(hash, composition.CalculateCurrentInputSha256());
            detail.MediaResource = EntityHeader.Create("newer-art", "Newer artwork");
            Assert.IsNull(EntityVideoCompositionManager.ApplyCapabilityTemplate(composition, template, scenes, content));
            Assert.AreEqual("newer-art", composition.Blocks[2].MediaResource.Id);
            Assert.AreNotEqual(hash, composition.CalculateCurrentInputSha256());
            var alternate = new VideoCompositionTemplate { Id = "A17E0000000000000000000000000302", Name = "Alternate master", Version = 2, AspectRatio = template.AspectRatio };
            Assert.IsNull(EntityVideoCompositionManager.ApplyCapabilityTemplate(composition, alternate, scenes, content));
            Assert.AreEqual("A17E0000000000000000000000000302", composition.SourceCompositionTemplate.Id);
            Assert.AreEqual("actual-video", composition.Blocks[0].MediaResource.Id);
            CollectionAssert.AreEqual(new[] { "audio-1", "audio-2" }, composition.Blocks.Skip(2).Select(b => b.AudioMediaResource.Id).ToArray());
            content.Slides[0].NarrationScript = "Different narration";
            template.Version = 3;
            var blocks = composition.Blocks;
            Assert.IsNotNull(EntityVideoCompositionManager.ApplyCapabilityTemplate(composition, template, scenes, content));
            Assert.AreSame(blocks, composition.Blocks);
            Assert.AreEqual(2, composition.SourceCompositionTemplateVersion);
        }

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
