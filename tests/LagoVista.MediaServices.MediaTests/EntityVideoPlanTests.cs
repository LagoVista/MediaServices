using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class EntityVideoPlanTests
    {
        [TestMethod]
        public void CapabilityUsesLatestOrientationSpecificDeliverableAndRequiresNarration()
        {
            var info = new EntityVideoCompositionInfo();
            info.Deliverables.Add(new EntityVideoCompositionDeliverable { Id = "old-landscape", Key = "capability-landscape-old" });
            info.Deliverables.Add(new EntityVideoCompositionDeliverable { Id = "portrait", Key = "capability-portrait-one" });
            info.Deliverables.Add(new EntityVideoCompositionDeliverable { Id = "new-landscape", Key = "capability-landscape-new" });
            Assert.AreEqual("new-landscape", EntityVideoPlan.CapabilityDeliverable(info, false).Id);
            Assert.AreEqual("portrait", EntityVideoPlan.CapabilityDeliverable(info, true).Id);
            var c = new VideoComposition { SourceEntityType = "BusinessCapability" };
            c.Blocks.Add(new VideoCompositionBlock { Role = VideoCompositionBlockRole.Content, Type = VideoCompositionBlockType.Video,
                MediaResource = LagoVista.Core.Models.EntityHeader.Create("presenter", "Presenter") });
            Assert.IsFalse(EntityVideoPlan.PreparedCapability(c));
            var slide = new VideoCompositionBlock { Key = "capability-slide-1", Role = VideoCompositionBlockRole.Content, Type = VideoCompositionBlockType.ImageAudio };
            c.Blocks.Add(slide);
            Assert.IsFalse(EntityVideoPlan.PreparedCapability(c));
            slide.AudioMediaResource = LagoVista.Core.Models.EntityHeader.Create("narration", "Narration");
            Assert.IsTrue(EntityVideoPlan.PreparedCapability(c));
            Assert.AreEqual(EntityVideoStep.ApplyTemplate,
                EntityVideoPlan.EvaluatePostPresenter(null, c, "master", 2, EntityVideoPlan.PreparedCapability(c), false).Next);
            slide.AudioMediaResource = null;
            Assert.AreEqual(EntityVideoStep.NeedsPresenter,
                EntityVideoPlan.EvaluatePostPresenter(null, c, "master", 2, EntityVideoPlan.PreparedCapability(c), false).Next);
        }

        [TestMethod]
        public void CapabilityBatchRetainsTypeAndApprovedDeliverableOnRetry()
        {
            var historical = Newtonsoft.Json.JsonConvert.DeserializeObject<EntityVideoBatch>("{\"BatchId\":\"old\"}");
            Assert.AreEqual("VirtualTeamMember", historical.EntityType);
            var manifest = new EntityVideoBatch { EntityType = "BusinessCapability" };
            Assert.AreEqual("BusinessCapability", Newtonsoft.Json.JsonConvert.DeserializeObject<EntityVideoBatch>(
                Newtonsoft.Json.JsonConvert.SerializeObject(manifest)).EntityType);
            var run = new EntityVideoRun { Stage = "Failed", BatchId = "batch", Portrait = true,
                Action = new EntityVideoAction { EntityType = "BusinessCapability", PostPresenterOnly = true, Orientation = "portrait",
                    ExpectedPortraitDeliverableId = "approved", ExpectedPortraitTemplateVersion = 1 } };
            var retry = run.CreateRetry("retry");
            Assert.AreEqual("BusinessCapability", retry.Action.EntityType);
            Assert.AreEqual("approved", retry.Action.ExpectedPortraitDeliverableId);
            Assert.AreEqual(1, retry.Action.ExpectedPortraitTemplateVersion);
        }

        [TestMethod]
        public void AllocatedResourceDoesNotMeanPresenterImportFinished()
        {
            Assert.IsFalse(EntityVideoPlan.PresenterReady(VideoProductionStatus.ImportingProviderVideo, "reserved"));
            Assert.IsFalse(EntityVideoPlan.PresenterReady(VideoProductionStatus.ProviderCompleted, "reserved"));
            Assert.IsFalse(EntityVideoPlan.PresenterReady(VideoProductionStatus.ProviderVideoReady, null));
            Assert.IsTrue(EntityVideoPlan.PresenterReady(VideoProductionStatus.ProviderVideoReady, "imported"));
            Assert.IsTrue(EntityVideoPlan.PresenterReady(VideoProductionStatus.Completed, "imported"));
        }

        [TestMethod]
        public void RestartRetainsAttemptAndOrientation()
        {
            var run = new EntityVideoRun { Stage = "Waiting for processor", AttemptId = "abc", Portrait = true,
                ProductionId = "p", CompositionId = "c", Action = new EntityVideoAction { TemplatesOnly = true } };
            var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<EntityVideoRun>(Newtonsoft.Json.JsonConvert.SerializeObject(run));
            Assert.IsTrue(restored.Pending && restored.Portrait && restored.Action.TemplatesOnly);
            Assert.AreEqual("abc", restored.AttemptId);
            Assert.AreEqual("p", restored.ProductionId);
            Assert.AreEqual("c", restored.CompositionId);
            restored.Stage = "Failed";
            Assert.IsFalse(restored.Pending);
            restored.Stage = "Completed";
            Assert.IsFalse(restored.Pending);
        }

        [TestMethod]
        public void MissingOrientationDoesNotCreatePaidWorkInTemplateMode()
        {
            Assert.AreEqual(EntityVideoStep.Done, EntityVideoPlan.Evaluate(null, null, "portrait", 1, false, false, true).Next);
            Assert.AreEqual(EntityVideoStep.PreparePresenter, EntityVideoPlan.Evaluate(null, null, "portrait", 1, false, false, false).Next);
        }

        [TestMethod]
        public void VimeoLinksRequireAVideoOnVimeo()
        {
            Assert.AreEqual("123", EntityVideoPlan.VimeoId("https://vimeo.com/123/abc123"));
            Assert.AreEqual("123", EntityVideoPlan.VimeoId("https://player.vimeo.com/video/123?h=abc123"));
            Assert.IsNull(EntityVideoPlan.VimeoId("https://vimeo.com.example.org/123"));
            Assert.IsNull(EntityVideoPlan.VimeoId("https://vimeo.com/"));
            Assert.IsNull(EntityVideoPlan.VimeoId(null));
        }

        [TestMethod]
        public void FourDistinctTemplates()
        {
            var keys = new System.Collections.Generic.HashSet<string>();
            foreach (var type in new[] { "VirtualTeamMember", "BusinessCapability" })
                foreach (var portrait in new[] { false, true })
                    Assert.IsTrue(keys.Add(EntityVideoPlan.TemplateKey(type, portrait)));
        }

        [TestMethod]
        public void VersionChangePreservesCompletionAndReusesFootage()
        {
            var c = new VideoComposition { VimeoVideoUrl = "https://vimeo.com/123", PublishedTemplateId = "t", PublishedTemplateVersion = 1 };
            Assert.IsTrue(EntityVideoPlan.Evaluate(c.VimeoVideoUrl, c, "t", 1, true, true, false).Current);
            var stale = EntityVideoPlan.Evaluate(c.VimeoVideoUrl, c, "t", 2, true, true, true);
            Assert.IsTrue(stale.Complete);
            Assert.IsFalse(stale.Current);
            Assert.AreEqual(EntityVideoStep.ApplyTemplate, stale.Next);
            Assert.AreEqual(EntityVideoStep.NeedsPresenter, EntityVideoPlan.Evaluate(c.VimeoVideoUrl, c, "t", 2, false, false, true).Next);
            Assert.AreEqual(EntityVideoStep.UpdateUrl, EntityVideoPlan.Evaluate(null, c, "t", 1, true, true, false).Next);
            c.AssembledTemplateId = "t";
            c.AssembledTemplateVersion = 2;
            Assert.AreEqual(EntityVideoStep.Publish, EntityVideoPlan.Evaluate(c.VimeoVideoUrl, c, "t", 2, true, true, true).Next);
            Assert.AreEqual(1, c.PublishedTemplateVersion.Value);
        }

        [TestMethod]
        public void PostPresenterPlanSkipsCurrentAndNeverPreparesPresenter()
        {
            var c = new VideoComposition { VimeoVideoUrl = "https://vimeo.com/123", PublishedTemplateId = "t", PublishedTemplateVersion = 1 };
            Assert.AreEqual(EntityVideoStep.Done, EntityVideoPlan.EvaluatePostPresenter(c.VimeoVideoUrl, c, "t", 1, false, false).Next);
            Assert.AreEqual(EntityVideoStep.UpdateUrl, EntityVideoPlan.EvaluatePostPresenter(null, c, "t", 1, false, false).Next);
            Assert.AreEqual(EntityVideoStep.NeedsPresenter, EntityVideoPlan.EvaluatePostPresenter(null, null, "t", 1, false, false).Next);
            Assert.AreEqual(EntityVideoStep.ApplyTemplate, EntityVideoPlan.EvaluatePostPresenter(c.VimeoVideoUrl, c, "t", 2, true, false).Next);
            c.AssembledTemplateId = "t"; c.AssembledTemplateVersion = 2;
            Assert.AreEqual(EntityVideoStep.Publish, EntityVideoPlan.EvaluatePostPresenter(c.VimeoVideoUrl, c, "t", 2, false, true).Next);
            Assert.AreEqual("https://vimeo.com/123", c.VimeoVideoUrl);
        }

        [TestMethod]
        public void ProcessorCompletedMilestoneMustWaitForRegisteredArtifact()
        {
            var c = new VideoComposition
            {
                VimeoVideoUrl = "https://vimeo.com/123",
                ExecutionTemplateId = "t",
                ExecutionTemplateVersion = 7,
                AssemblyState = new VideoCompositionAssemblyState { Stage = VideoCompositionAssemblyStage.Completed }
            };

            // Progress can report Completed before the final callback registers output provenance.
            c.SetStatus(VideoCompositionStatus.Assembling);
            Assert.IsFalse(EntityVideoPlan.ProcessorCompletionRecorded(c));

            c.RecordCompletedTemplate(false);
            c.SetStatus(VideoCompositionStatus.Completed);
            Assert.IsTrue(EntityVideoPlan.ProcessorCompletionRecorded(c));
            Assert.AreEqual(EntityVideoStep.Publish,
                EntityVideoPlan.EvaluatePostPresenter(c.VimeoVideoUrl, c, "t", 7, false, true).Next);
            Assert.AreEqual("https://vimeo.com/123", c.VimeoVideoUrl);

            // Publication has the same progress-vs-final callback distinction.
            c.SetStatus(VideoCompositionStatus.ProcessingAtVimeo);
            Assert.IsFalse(EntityVideoPlan.ProcessorCompletionRecorded(c));
            c.CapturePublicationTemplate();
            c.RecordCompletedTemplate(true);
            c.SetStatus(VideoCompositionStatus.Completed);
            Assert.IsTrue(EntityVideoPlan.ProcessorCompletionRecorded(c));
            Assert.AreEqual(EntityVideoStep.UpdateUrl,
                EntityVideoPlan.EvaluatePostPresenter(null, c, "t", 7, false, true).Next);
        }

        [TestMethod]
        public void UpdatedTemplateDoesNotWaitForPreviouslyCompletedProcessorAttempt()
        {
            var c = new VideoComposition
            {
                VimeoVideoUrl = "https://vimeo.com/123",
                SourceCompositionTemplate = LagoVista.Core.Models.EntityHeader.Create("t", "Template"),
                SourceCompositionTemplateVersion = 2,
                ExecutionTemplateId = "t",
                ExecutionTemplateVersion = 1,
                AssembledTemplateId = "t",
                AssembledTemplateVersion = 1,
                PublishedTemplateId = "t",
                PublishedTemplateVersion = 1,
                CurrentInputSha256 = "new-input",
                ExecutionInputSha256 = "old-input",
                OutputInputSha256 = "old-input",
                IsReady = false,
                AssemblyState = new VideoCompositionAssemblyState
                {
                    AttemptId = "previous-attempt",
                    Stage = VideoCompositionAssemblyStage.Completed,
                    CompletedUtc = "2027-01-01T13:42:42Z"
                }
            };
            c.SetStatus(VideoCompositionStatus.Draft);

            Assert.IsTrue(EntityVideoPlan.ProcessorCompletionRecorded(c));
            Assert.IsFalse(c.IsCurrent);
            Assert.AreEqual(EntityVideoStep.Assemble,
                EntityVideoPlan.EvaluatePostPresenter(c.VimeoVideoUrl, c, "t", 2, true, c.IsCurrent).Next);
            Assert.AreEqual("https://vimeo.com/123", c.VimeoVideoUrl);

            // A new attempt starts with its own assembly state; Completed progress alone
            // must never be treated as the terminal callback, even with an older output.
            c.ExecutionInputSha256 = c.CurrentInputSha256;
            c.AssemblyState = new VideoCompositionAssemblyState
            {
                AttemptId = "new-attempt",
                Stage = VideoCompositionAssemblyStage.Completed
            };
            c.SetStatus(VideoCompositionStatus.Assembling);
            Assert.IsFalse(EntityVideoPlan.ProcessorCompletionRecorded(c));

            c.AssemblyState.CompletedUtc = "2027-01-01T13:50:00Z";
            c.OutputInputSha256 = c.ExecutionInputSha256;
            c.IsReady = true;
            c.RecordCompletedTemplate(false);
            c.SetStatus(VideoCompositionStatus.Completed);
            Assert.IsTrue(EntityVideoPlan.ProcessorCompletionRecorded(c));
            Assert.IsTrue(c.IsCurrent);
        }

        [TestMethod]
        public void BatchRetryKeepsCompletedLandscapeAndReconcilesOnlyFailedPortrait()
        {
            var run = new EntityVideoRun
            {
                BatchId = "batch", RunId = "old", Stage = "Failed", Portrait = true, Error = "Vimeo failed",
                Action = new EntityVideoAction { PostPresenterOnly = true, Orientation = "both", ExpectedPortraitTemplateId = "t", ExpectedPortraitTemplateVersion = 2 },
                LandscapeResult = new EntityVideoOrientationResult { Stage = "Completed", PublicationOperationId = "wide-publish" },
                PortraitResult = new EntityVideoOrientationResult { Stage = "Failed", AssemblyOperationId = "tall-assemble" }
            };
            var retry = run.CreateRetry("new");
            Assert.IsNotNull(retry);
            Assert.AreEqual("new", retry.RunId);
            Assert.AreEqual("batch", retry.BatchId);
            Assert.IsTrue(retry.Portrait && retry.Pending && retry.Action.PostPresenterOnly);
            Assert.AreEqual("Completed", retry.LandscapeResult.Stage);
            Assert.AreEqual("wide-publish", retry.LandscapeResult.PublicationOperationId);
            Assert.AreEqual("tall-assemble", retry.PortraitResult.AssemblyOperationId);
            Assert.AreEqual(2, retry.Action.ExpectedPortraitTemplateVersion);
            Assert.IsNull(retry.AttemptId);
            Assert.IsNull(retry.Error);
            Assert.AreEqual("Failed", run.Stage);

            var composition = new VideoComposition
            {
                VimeoVideoUrl = "https://vimeo.com/123", PublishedTemplateId = "t", PublishedTemplateVersion = 1,
                AssembledTemplateId = "t", AssembledTemplateVersion = 2, IsReady = true,
                CurrentInputSha256 = "current", OutputInputSha256 = "current"
            };
            Assert.AreEqual(EntityVideoStep.Publish,
                EntityVideoPlan.EvaluatePostPresenter(composition.VimeoVideoUrl, composition, "t", 2, false, composition.IsCurrent).Next);
            composition.PublishedTemplateVersion = 2;
            Assert.AreEqual(EntityVideoStep.UpdateUrl,
                EntityVideoPlan.EvaluatePostPresenter("https://vimeo.com/456", composition, "t", 2, false, false).Next);
            Assert.AreEqual(EntityVideoStep.Done,
                EntityVideoPlan.EvaluatePostPresenter(composition.VimeoVideoUrl, composition, "t", 2, false, false).Next);
        }

        [TestMethod]
        public void BatchRetryRejectsPendingCompletedAndUncertainSubmission()
        {
            var run = new EntityVideoRun { BatchId = "batch", Stage = "Queued",
                Action = new EntityVideoAction { PostPresenterOnly = true } };
            Assert.IsNull(run.CreateRetry("new"));
            run.Stage = "Completed";
            Assert.IsNull(run.CreateRetry("new"));
            run.Stage = "Failed";
            run.RetryRequiresReview = true;
            Assert.IsNull(run.CreateRetry("new"));
            run.RetryRequiresReview = false;
            run.Error = "Submission interrupted. Check the workbench before resuming.";
            Assert.IsNull(run.CreateRetry("new"));
        }

        [TestMethod]
        public void BatchResultSeparatesSkippedAndCompletedOrientations()
        {
            var run = new EntityVideoRun { BatchId = "batch", Stage = "Queued", Action = new EntityVideoAction { Orientation = "both" } };
            run.CaptureStage();
            run.CompleteOrientation(false);
            run.Portrait = true;
            run.Stage = "Queued";
            run.CaptureStage();
            run.CurrentResult().WorkPerformed = true;
            run.CompleteOrientation(false);
            run.Stage = "Completed";
            run.CaptureStage();
            var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<EntityVideoRun>(Newtonsoft.Json.JsonConvert.SerializeObject(run));
            Assert.AreEqual("Skipped", restored.LandscapeResult.Stage);
            Assert.AreEqual("Completed", restored.PortraitResult.Stage);
            Assert.IsFalse(restored.Pending);
        }

        [TestMethod]
        public void CapabilityMediaReadyDoesNotRequireCompositionButRequiresNarration()
        {
            var binding = new EntityVideoCompositionDeliverable { VideoProduction = new LagoVista.Core.Models.EntityHeader { Id = "presenter" } };
            Assert.IsFalse(EntityVideoPlan.CapabilityMediaReady(binding));
            binding.NarrationState = "Running";
            Assert.IsFalse(EntityVideoPlan.CapabilityMediaReady(binding));
            binding.NarrationState = "Completed";
            Assert.IsTrue(EntityVideoPlan.CapabilityMediaReady(binding));
            Assert.IsNull(binding.Composition);
            Assert.AreEqual(EntityVideoStep.ApplyTemplate,
                EntityVideoPlan.EvaluatePostPresenter(null, null, "template", 1, true, false).Next);
            binding.VideoProduction = null;
            Assert.IsFalse(EntityVideoPlan.CapabilityMediaReady(binding));
            binding.Composition = new LagoVista.Core.Models.EntityHeader { Id = "existing-composition" };
            Assert.IsTrue(EntityVideoPlan.CapabilityMediaReady(binding));
        }

        [TestMethod]
        public void CapabilityMediaBatchRetryPreservesPhaseAndCompletedOrientation()
        {
            var run = new EntityVideoRun { BatchId = "batch", RunId = "old", Stage = "Failed", Portrait = true,
                Action = new EntityVideoAction { EntityType = "BusinessCapability", PrepareMediaOnly = true, Orientation = "both", TrexelId = "trexel" },
                LandscapeResult = new EntityVideoOrientationResult { Stage = "Completed" }, Error = "Narration failed" };
            var retry = run.CreateRetry("new");
            Assert.IsNotNull(retry);
            Assert.IsTrue(retry.Action.PrepareMediaOnly);
            Assert.IsFalse(retry.Action.PostPresenterOnly);
            Assert.AreEqual("trexel", retry.Action.TrexelId);
            Assert.IsTrue(retry.Portrait);
            Assert.AreEqual("Completed", retry.LandscapeResult.Stage);
            run.Error = "Submission interrupted. Review the existing presenter.";
            Assert.IsNull(run.CreateRetry("new"));
            var manifest = Newtonsoft.Json.JsonConvert.DeserializeObject<EntityVideoBatch>("{\"entityType\":\"BusinessCapability\"}");
            Assert.IsFalse(manifest.PrepareMediaOnly);
        }

        [TestMethod]
        public void UnknownPublicationRequiresReview()
        {
            var c = new VideoComposition { VimeoVideoUrl = "https://vimeo.com/123" };
            Assert.IsTrue(EntityVideoPlan.RequiresReview(c, "t"));
            c.PublishedTemplateId = "t"; c.PublishedTemplateVersion = 1;
            Assert.IsFalse(EntityVideoPlan.RequiresReview(c, "t"));
        }

        [TestMethod]
        public void ExplicitLookNeverFallsBackToPrimary()
        {
            var a = new VideoAvatar();
            a.Looks.Add(new VideoAvatarLook { Id = "a", IsPrimary = true });
            a.Looks.Add(new VideoAvatarLook { Id = "b" });
            Assert.AreEqual("a", EntityVideoPlan.ResolveLook(a, null).Id);
            Assert.AreEqual("b", EntityVideoPlan.ResolveLook(a, "b").Id);
            Assert.IsNull(EntityVideoPlan.ResolveLook(a, "missing"));
        }
    }
}
