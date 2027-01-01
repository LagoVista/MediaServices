extern alias RendererContracts;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using LagoVista.VideoAssembly;
using RendererContracts::LagoVista.VideoAssembly.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class IntelligentOverlayTransitionTests
    {
        private static readonly Type Service = typeof(FfmpegVideoAssemblyService);
        private static readonly Type Segment = Service.GetNestedType("VideoAssemblySegment", BindingFlags.NonPublic);

        private static VideoAssemblyImageOverlay Image(double start, double duration) => new VideoAssemblyImageOverlay
        {
            Scale = 1, Opacity = 1, DelaySeconds = start, VisibleDurationSeconds = duration,
            FadeInSeconds = 0.25, FadeOutSeconds = 0.25
        };

        private static object Scene(double gap, bool fullScreen = true, bool presenter = true, int width = 32, int height = 32)
        {
            var scene = Activator.CreateInstance(Segment, true);
            Segment.GetProperty("Block").SetValue(scene, new VideoAssemblyBlock
            {
                Type = VideoAssemblyBlockType.Video,
                PresenterLayout = presenter ? new VideoAssemblyPresenterLayout() : null,
                Images = new List<VideoAssemblyImageOverlay> { Image(0.5, 1), Image(1.5 + gap, 1) }
            });
            Segment.GetProperty("DurationSeconds").SetValue(scene, 6d);
            Segment.GetProperty("FrameWidth").SetValue(scene, width);
            Segment.GetProperty("FrameHeight").SetValue(scene, height);
            Segment.GetProperty("FullScreenOpaqueImages").SetValue(scene, fullScreen ? new HashSet<int> { 0, 1 } : new HashSet<int> { 0 });
            return scene;
        }

        private static (double Start, double End, double FadeIn, double FadeOut)[] Plan(object scene) =>
            ((double, double, double, double)[])Service.GetMethod("PlanOverlayTimings", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new[] { scene, (object)true });

        [DataTestMethod]
        [DataRow(0d, true)]
        [DataRow(0.1, true)]
        [DataRow(0.5, true)]
        [DataRow(1.999, true)]
        [DataRow(2d, false)]
        [DataRow(3d, false)]
        [DataRow(-0.1, false)]
        public void BridgeOnlyShortNonnegativeGaps(double gap, bool bridge)
        {
            var scene = Scene(gap);
            var timings = Plan(scene);
            Assert.AreEqual(0.5, timings[0].Start, 0.000001);
            Assert.AreEqual(0.25, timings[0].FadeIn, 0.000001);
            Assert.AreEqual(bridge ? 1.75 + gap : 1.5, timings[0].End, 0.000001);
            Assert.AreEqual(bridge ? 0 : 0.25, timings[0].FadeOut, 0.000001);
            Assert.AreEqual(1.5 + gap, timings[1].Start, 0.000001);
            Assert.AreEqual(2.5 + gap, timings[1].End, 0.000001);
            Assert.AreEqual(0.25, timings[1].FadeIn, 0.000001);
            Assert.AreEqual(0.25, timings[1].FadeOut, 0.000001);
            var block = (VideoAssemblyBlock)Segment.GetProperty("Block").GetValue(scene);
            Assert.AreEqual(1d, block.Images[0].VisibleDurationSeconds.Value);
            Assert.AreEqual(0.25, block.Images[0].FadeOutSeconds);
        }

        [TestMethod]
        public void PreservePartialTransparentNonPresenterAndOverlappingLayers()
        {
            foreach (var scene in new[] { Scene(0.1, false), Scene(0.1, true, false) })
                Assert.AreEqual(1.5, Plan(scene)[0].End, 0.000001);
            var overlap = Scene(0.1);
            var block = (VideoAssemblyBlock)Segment.GetProperty("Block").GetValue(overlap);
            block.Images.Add(Image(1.3, 0.6));
            Assert.AreEqual(1.5, Plan(overlap)[0].End, 0.000001);
        }

        [DataTestMethod]
        [DataRow(1080, 1920, 459, 816)]
        [DataRow(1920, 1080, 816, 459)]
        public void RequiresActualCanvasCoverage(int width, int height, int imageWidth, int imageHeight)
        {
            var method = Service.GetMethod("CoversFrame", BindingFlags.NonPublic | BindingFlags.Static);
            var image = Image(0, 1);
            var inspection = new MediaInspectionResult { Width = imageWidth, Height = imageHeight };
            bool Covers() => (bool)method.Invoke(null, new object[] { image, inspection, width, height });
            Assert.IsTrue(Covers());
            image.Scale = 0.8;
            Assert.IsFalse(Covers());
            image.Scale = 1;
            image.Opacity = 0.9;
            Assert.IsFalse(Covers());
            image.Opacity = 1;
            image.PositionX = 0.6;
            Assert.IsFalse(Covers());
            image.PositionX = 0.5;
            inspection.Height /= 2;
            Assert.IsFalse(Covers());
        }

        [DataTestMethod]
        [DataRow(0d, 64, 36)]
        [DataRow(0.1, 64, 36)]
        [DataRow(0.5, 36, 64)]
        [DataRow(1.999, 36, 64)]
        public async Task RenderedFramesNeverExposePresenterDuringBridge(double gap, int width, int height)
        {
            var scene = Scene(gap, true, true, width, height);
            var service = RuntimeHelpers.GetUninitializedObject(Service);
            var filter = (string)Service.GetMethod("BuildCompositeFilter", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(service, new object[] { scene, 0, null, new int[] { 1, 2 }, 3, null });
            var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-filter_complex_threads", "1",
                "-f", "lavfi", "-i", $"color=lime:s={width}x{height}:r=30:d=6",
                "-f", "lavfi", "-i", $"color=red:s={width}x{height}:r=30:d=6",
                "-f", "lavfi", "-i", $"color=blue:s={width}x{height}:r=30:d=6",
                "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo",
                "-filter_complex", filter + ";[aout]anullsink", "-map", "[vout]", "-frames:v", "180",
                "-threads", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "pipe:1" })
                start.ArgumentList.Add(arg);
            Process process;
            try { process = Process.Start(start); }
            catch (System.ComponentModel.Win32Exception) { Assert.Inconclusive("FFmpeg is not installed on this test agent."); return; }
            using (process)
            using (var output = new MemoryStream())
            {
                var error = process.StandardError.ReadToEndAsync();
                await process.StandardOutput.BaseStream.CopyToAsync(output);
                await process.WaitForExitAsync();
                Assert.AreEqual(0, process.ExitCode, await error);
                var pixels = output.ToArray();
                var frameBytes = width * height * 3;
                Assert.AreEqual(180 * frameBytes, pixels.Length);
                // Include every frame from the old outgoing fade through the end of the new incoming fade.
                for (var frame = 38; frame <= (int)Math.Ceiling((1.75 + gap) * 30); frame++)
                    for (var index = frame * frameBytes + 1; index < (frame + 1) * frameBytes; index += 3)
                        Assert.IsTrue(pixels[index] < 12, $"Presenter green at frame {frame}, byte {index}: {pixels[index]}");
            }
        }
    }
}
