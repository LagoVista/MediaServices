using LagoVista.MediaServices.Managers;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class VideoMcpSubmissionTests
    {
        [TestMethod]
        public void ProviderSubmissionBlocksActiveRendersButAllowsExplicitRetakes()
        {
            var check = typeof(VideoProductionManager).GetMethod("IsSubmissionInFlight", BindingFlags.Static | BindingFlags.NonPublic);
            foreach (var active in new[] { VideoProductionStatus.Submitting, VideoProductionStatus.Submitted, VideoProductionStatus.Rendering, VideoProductionStatus.ProviderCompleted, VideoProductionStatus.ImportingProviderVideo })
                Assert.IsTrue((bool)check.Invoke(null, new object[] { active }));
            foreach (var ready in new[] { VideoProductionStatus.Draft, VideoProductionStatus.PreviewAudioReady, VideoProductionStatus.ProviderVideoReady, VideoProductionStatus.Completed, VideoProductionStatus.Failed })
                Assert.IsFalse((bool)check.Invoke(null, new object[] { ready }));
        }

        [TestMethod]
        public void AssemblySubmissionBlocksActiveWorkerJobsButAllowsExplicitRetries()
        {
            var check = typeof(VideoAssemblyRequestManager).GetMethod("IsAssemblyInFlight", BindingFlags.Static | BindingFlags.NonPublic);
            foreach (var active in new[] { VideoCompositionStatus.Preparing, VideoCompositionStatus.Queued, VideoCompositionStatus.Assembling, VideoCompositionStatus.Uploading, VideoCompositionStatus.ProcessingAtVimeo })
                Assert.IsTrue((bool)check.Invoke(null, new object[] { active }));
            foreach (var ready in new[] { VideoCompositionStatus.Draft, VideoCompositionStatus.Completed, VideoCompositionStatus.Failed, VideoCompositionStatus.Cancelled })
                Assert.IsFalse((bool)check.Invoke(null, new object[] { ready }));
        }
    }
}
