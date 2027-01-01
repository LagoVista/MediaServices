extern alias RendererContracts;
using Renderer = RendererContracts::LagoVista.VideoAssembly.Contracts;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.PlatformSupport;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Managers;
using LagoVista.MediaServices.Models;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.VideoAssembly.Contracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class VideoAssemblyPreflightTests
    {
        [TestMethod]
        public void StampSpansFourSecondBlockAndOneSecondOutro()
        {
            var builder = new LagoVista.VideoAssembly.AssSubtitleDocumentBuilder(new LagoVista.VideoAssembly.VideoAssemblyOptions());
            StringAssert.Contains(builder.BuildAssemblyStamp(4, 1280, 720, "AT-7F3C92", 1), "Dialogue: 10,0:00:02.00,");
            StringAssert.Contains(builder.BuildAssemblyStamp(1, 1280, 720, "AT-7F3C92"), "Dialogue: 10,0:00:00.00,");
        }

        [DataTestMethod]
        [DataRow(1280, 720, 6)]
        [DataRow(720, 1280, 6)]
        [DataRow(720, 1280, 2)]
        public async Task AssemblyStampAppearsOnlyInFinalThreeSeconds(int width, int height, int seconds)
        {
            var builder = new LagoVista.VideoAssembly.AssSubtitleDocumentBuilder(new LagoVista.VideoAssembly.VideoAssemblyOptions());
            var doc = builder.BuildAssemblyStamp(seconds, width, height, "AT-7F3C92");
            StringAssert.Contains(doc, "AT-7F3C92");
            Assert.IsFalse(doc.Contains("Assembler"));
            var path = System.IO.Path.GetTempFileName();
            try
            {
                await System.IO.File.WriteAllTextAsync(path, doc);
                var start = new System.Diagnostics.ProcessStartInfo("ffmpeg") {
                    WorkingDirectory = System.IO.Path.GetDirectoryName(path),
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
                };
                foreach (var arg in new[] { "-loglevel", "error", "-f", "lavfi", "-i", $"color=black:s={width}x{height}:r=1:d={seconds}",
                    "-vf", $"ass={System.IO.Path.GetFileName(path)}", "-threads", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "pipe:1" }) start.ArgumentList.Add(arg);
                using var process = System.Diagnostics.Process.Start(start);
                using var output = new System.IO.MemoryStream();
                var stderr = process.StandardError.ReadToEndAsync();
                await process.StandardOutput.BaseStream.CopyToAsync(output);
                await process.WaitForExitAsync();
                Assert.AreEqual(0, process.ExitCode, await stderr);
                int stride = width * height * 3;
                Assert.AreEqual((long)seconds * stride, output.Length);
                var pixels = output.GetBuffer();
                for (int frame = 0; frame < seconds; frame++)
                {
                    int bright = 0;
                    for (int y = height * 8 / 10; y < height; y++)
                        for (int x = width / 3; x < width; x++)
                            if (pixels[frame * stride + (y * width + x) * 3] > 200) bright++;
                    Assert.AreEqual(frame >= Math.Max(0, seconds - 3), bright > 20, $"Frame {frame}");
                }
            }
            catch (System.ComponentModel.Win32Exception) { Assert.Inconclusive("FFmpeg unavailable on test agent."); }
            finally { System.IO.File.Delete(path); }
        }

        [DataTestMethod]
        [DataRow(1920, 1080)]
        [DataRow(1080, 1920)]
        public async Task FfmpegRevealsCapabilityChecks(int width, int height)
        {
            var block = new Renderer.VideoAssemblyBlock {
                Key = "capability-slide-2",
                Labels = new[] { "The Delivery Basis", "• Approved, bounded scope", "• Defined acceptance criteria", "• Assigned delivery owner" }
                    .Select(t => new Renderer.VideoAssemblyTextLabel { Text = t }).ToList()
            };
            var builder = new LagoVista.VideoAssembly.AssSubtitleDocumentBuilder(new LagoVista.VideoAssembly.VideoAssemblyOptions());
            var path = System.IO.Path.GetTempFileName();
            try
            {
                await System.IO.File.WriteAllTextAsync(path, builder.Build(block, 12, width, height));
                var start = new System.Diagnostics.ProcessStartInfo("ffmpeg") {
                    WorkingDirectory = System.IO.Path.GetDirectoryName(path),
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
                };
                foreach (var arg in new[] { "-loglevel", "error", "-f", "lavfi", "-i", $"color=white:s={width}x{height}:r=1:d=12",
                    "-vf", $"ass={System.IO.Path.GetFileName(path)},select='eq(mod(n,4),1)'", "-vsync", "0",
                    "-threads", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "pipe:1" }) start.ArgumentList.Add(arg);
                using var process = System.Diagnostics.Process.Start(start);
                using var output = new System.IO.MemoryStream();
                var stderr = process.StandardError.ReadToEndAsync();
                await process.StandardOutput.BaseStream.CopyToAsync(output);
                await process.WaitForExitAsync();
                Assert.AreEqual(0, process.ExitCode, await stderr);
                var pixels = output.GetBuffer();
                int stride = width * height * 3;
                Assert.AreEqual(3L * stride, output.Length);
                // At 1, 5 and 9 seconds count distinct gold checkmarks below the heading.
                for (int frame = 0; frame < 3; frame++)
                {
                    int checks = 0, last = -10;
                    for (int y = height / 3; y < height * 85 / 100; y++)
                    {
                        for (int x = 0; x < width / 3; x++)
                        {
                            int p = frame * stride + (y * width + x) * 3;
                            if (pixels[p] < 215 || pixels[p+1] < 155 || pixels[p+2] > 115) continue;
                            if (y - last > 5) checks++;
                            last = y;
                            break;
                        }
                    }
                    Assert.AreEqual(frame + 1, checks, $"Frame {frame}");
                }
            }
            catch (System.ComponentModel.Win32Exception) { Assert.Inconclusive("FFmpeg unavailable on test agent."); }
            finally { System.IO.File.Delete(path); }
        }

        [DataTestMethod]
        [DataRow(1920, 1080)]
        [DataRow(1080, 1920)]
        public void CapabilityIconsFollowBullets(int width, int height)
        {
            var slide = new VideoCompositionBlock();
            EntityVideoCompositionManager.LayoutCapabilityBullets(slide, width > height ?
                VideoProductionAspectRatio.Landscape16x9 : VideoProductionAspectRatio.Portrait9x16,
                new[] { " ", "Approve", "Deliver", "Record" }, "Delivery", new[] { "clock", "shield-check", "package" });
            var labels = slide.CompositionLabels;
            Assert.AreEqual("shield-check", labels[1].BulletIconKey);
            Assert.AreEqual("package", labels[2].BulletIconKey);
            Assert.IsNull(labels[3].BulletIconKey);
            var block = new Renderer.VideoAssemblyBlock {
                Key = "capability-slide-2",
                Labels = labels.Select(l => new Renderer.VideoAssemblyTextLabel { Text = l.Text, BulletIconKey = l.BulletIconKey }).ToList()
            };
            var builder = new LagoVista.VideoAssembly.AssSubtitleDocumentBuilder(new LagoVista.VideoAssembly.VideoAssemblyOptions());
            string Render() => builder.Build(block, 12, width, height);
            var doc = Render();
            StringAssert.Contains(doc, "m 12 2 l 21 6");
            StringAssert.Contains(doc, "m 2 7 l 12 2");
            block.Labels[3].BulletIconKey = "unsupported";
            Assert.AreEqual(doc, Render());
            block.Labels[3].BulletIconKey = "check";
            Assert.AreEqual(doc, Render());
        }

        [DataTestMethod]
        [DataRow(1920, 1080)]
        [DataRow(1080, 1920)]
        public void CapabilityCardsFollowNarration(int width, int height)
        {
            var block = new Renderer.VideoAssemblyBlock {
                Key = "capability-slide-1", Labels = new List<Renderer.VideoAssemblyTextLabel>()
            };
            var builder = new LagoVista.VideoAssembly.AssSubtitleDocumentBuilder(new LagoVista.VideoAssembly.VideoAssemblyOptions());
            string Render() => builder.Build(block, 12, width, height);
            block.Labels.Add(new Renderer.VideoAssemblyTextLabel { Text = "The Delivery Basis", FontSize = 60 });
            Assert.IsFalse(Render().Contains(@"\p1"));
            block.Labels.Add(new Renderer.VideoAssemblyTextLabel { Text = "• Approved" });
            StringAssert.Contains(Render(), "Dialogue: 1,0:00:00.00,0:00:12.00");
            block.Labels.Add(new Renderer.VideoAssemblyTextLabel { Text = "• " });
            block.Labels.Add(new Renderer.VideoAssemblyTextLabel { Text = "• Defined acceptance criteria for the engineering change request" });
            block.Labels.Add(new Renderer.VideoAssemblyTextLabel { Text = "• Assigned" });
            var doc = Render();
            StringAssert.Contains(doc, "Dialogue: 1,0:00:00.00,0:00:04.00");
            StringAssert.Contains(doc, "Dialogue: 1,0:00:04.00,0:00:08.00");
            StringAssert.Contains(doc, "Dialogue: 4,0:00:08.00,0:00:12.00");
            StringAssert.Contains(doc, @"\move(");
            StringAssert.Contains(doc, @"\blur");
            StringAssert.Contains(doc, @"\3c&HFFBD27&");
            StringAssert.Contains(doc, @"\b800");
            StringAssert.Contains(doc, "Dialogue: 3,0:00:04.00,0:00:08.00");
            StringAssert.Contains(doc, @"\N");
            Assert.IsFalse(doc.Contains("•"));
            block.Key = "intro";
            StringAssert.Contains(Render(), "• Approved");
        }

        [DataTestMethod]
        [DataRow(1080, 1920, 960)]
        [DataRow(1920, 1080, 1710)]
        public void AuthoredMultilineLabelsKeepFontAndUseNativeWrapping(int width, int height, int maxWidth)
        {
            var label = new Renderer.VideoAssemblyTextLabel
            {
                X = width / 2, Y = height / 2, FontSize = 92, Bold = true,
                Alignment = Renderer.VideoAssemblyTextAlignment.Center, MaxWidth = maxWidth,
                Text = "How Your AppTrex\nAccount Works\r\nNo credit card required."
            };
            var block = new Renderer.VideoAssemblyBlock { Labels = new List<Renderer.VideoAssemblyTextLabel> { label } };
            var builder = new LagoVista.VideoAssembly.AssSubtitleDocumentBuilder(new LagoVista.VideoAssembly.VideoAssemblyOptions());
            var doc = builder.Build(block, 5, width, height);
            StringAssert.Contains(doc, @"\fnLato\b700\fs110.4\q1");
            StringAssert.Contains(doc, @"How Your AppTrex\NAccount Works\NNo credit card required.");
            StringAssert.Contains(doc, $",Default,,{(width - maxWidth) / 2},{width - maxWidth - (width - maxWidth) / 2},0,,");
            Assert.AreEqual(92, LagoVista.VideoAssembly.AssSubtitleDocumentBuilder.FitFontSize(label, width, width * 2));
            label.MaxWidth = null;
            Assert.AreEqual(92, LagoVista.VideoAssembly.AssSubtitleDocumentBuilder.FitFontSize(label, width, width * 2));
            StringAssert.Contains(builder.Build(block, 5, width, height), @"\fs110.4\q2");
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void OnlyCustomizedBlocksKeepSavedDesign(bool portrait)
        {
            var saved = Composition(portrait ? VideoProductionAspectRatio.Portrait9x16 : VideoProductionAspectRatio.Landscape16x9);
            var block = saved.Blocks[0];
            block.SourceBlockTemplate = EntityHeader.Create(MediaId, "Introduction");
            block.CompositionLabels = new List<VideoCompositionTextLabel> { new VideoCompositionTextLabel { FontSize = 92 } };
            var effective = JsonConvert.DeserializeObject<VideoComposition>(JsonConvert.SerializeObject(saved));
            effective.Blocks[0].CompositionLabels[0].FontSize = 62;
            var method = typeof(VideoAssemblyRequestManager).GetMethod("PreserveCustomBlocks", BindingFlags.NonPublic | BindingFlags.Static);
            method.Invoke(null, new object[] { effective, saved });
            Assert.AreEqual(62, effective.Blocks[0].CompositionLabels[0].FontSize);
            block.CustomizedFromTemplate = block.SourceBlockTemplate;
            block.SourceBlockTemplate = null;
            method.Invoke(null, new object[] { effective, saved });
            Assert.AreEqual(92, effective.Blocks[0].CompositionLabels[0].FontSize);
            Assert.AreNotSame(block, effective.Blocks[0]);
        }

        [TestMethod]
        public void AdaptiveTextPreservesHardBreaksAndHonorsMinimum()
        {
            var label = new VideoCompositionTextLabel { FontSize = 92, MinimumFontSize = 40, MaximumLines = 2, MaximumTextHeight = 132, MaxWidth = 960 };
            var method = typeof(VideoAssemblyRequestManager).GetMethod("FitBoundText", BindingFlags.NonPublic | BindingFlags.Static);
            var fit = ((string Text, int Size))method.Invoke(null, new object[] { label, "Title\nSubtitle" });
            Assert.AreEqual("Title\nSubtitle", fit.Text);
            Assert.AreEqual(60, fit.Size);
            label.MaxWidth = 20;
            fit = ((string Text, int Size))method.Invoke(null, new object[] { label, "Long bound title" });
            Assert.AreEqual(40, fit.Size);
        }

        [DataTestMethod]
        [DataRow(1920, 2000, 86)]
        [DataRow(1080, 1200, 80)]
        [DataRow(1080, 400, 100)]
        [DataRow(1920, 4000, 60)]
        public void FitNameWithoutChangingTemplate(int width, int measured, int expected)
        {
            var label = new Renderer.VideoAssemblyTextLabel { X = width / 2, Alignment = Renderer.VideoAssemblyTextAlignment.Center, FontSize = 100 };
            Assert.AreEqual(expected, LagoVista.VideoAssembly.AssSubtitleDocumentBuilder.FitFontSize(label, width, measured));
            Assert.AreEqual(100, label.FontSize);
        }

        [DataTestMethod]
        [DataRow(1080, 1920, 600, 960, 0.80, 960)]
        [DataRow(1920, 1080, 600, 960, 0.88, 594)]
        [DataRow(1080, 1920, 960, 600, 0.80, 1080)]
        public void FitFromMeasuredPresenterOverridesTemplate(int w, int h, int sw, int sh, double ratio, int pixels)
        {
            var layout = new Renderer.VideoAssemblyPresenterLayout { Scale = 0.70, PositionX = 0.4, PositionY = 0.78 };
            layout.FitToSource(sw, sh, w, h);
            Assert.AreEqual(0.70, layout.Scale);
            Assert.AreEqual(0.78, layout.PositionY);
            layout.TargetHeightRatio = ratio;
            layout.FitToSource(sw, sh, w, h);
            Assert.AreEqual((double)pixels, layout.Scale * w, 0.001);
            Assert.AreEqual(0.4, layout.PositionX);
            Assert.AreEqual(1.0, layout.PositionY);
        }

        private const string OrgId = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        private const string MediaId = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        private const string TemplateId = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";
        private static readonly EntityHeader Org = EntityHeader.Create(OrgId, "Test organization");
        private static readonly EntityHeader User = EntityHeader.Create("DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD", "Test user");

        private static IReadOnlyList<string> Validate(VideoAssemblyRequest request)
        {
            // The API and worker compile this same internal source; keep the worker's public API unchanged.
            var validator = typeof(VideoAssemblyRequestManager).Assembly.GetType("LagoVista.VideoAssembly.VideoAssemblyRequestValidation");
            Assert.IsNotNull(validator);
            var method = validator.GetMethod("Validate", BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(method);
            return (IReadOnlyList<string>)method.Invoke(null, new object[] { request });
        }

        private static VideoAssemblyRequest Request(int width, int height) => new VideoAssemblyRequest
        {
            RequestId = "request",
            AttemptId = "attempt",
            ProductionId = "composition",
            OutputWidth = width,
            OutputHeight = height,
            ExecutionOptions = new VideoAssemblyExecutionOptions
            {
                UploadToObjectStorage = false,
                GenerateThumbnail = false,
                SendCallbacks = false
            },
            Blocks = new List<VideoAssemblyBlock>
            {
                new VideoAssemblyBlock
                {
                    Key = "scene",
                    Type = VideoAssemblyBlockType.Image,
                    Source = new VideoAssemblySource { Url = "https://example.com/image.png" },
                    DurationSeconds = 5,
                    Labels = new List<VideoAssemblyTextLabel>
                    {
                        new VideoAssemblyTextLabel { Text = "Corner", X = width - 1, Y = height - 1 }
                    }
                }
            }
        };

        [DataTestMethod]
        [DataRow(1920, 1080)]
        [DataRow(1080, 1920)]
        [DataRow(1080, 1350)]
        [DataRow(1350, 1080)]
        [DataRow(1080, 1080)]
        public void LabelBoundsUseActualOutputDimensionsAndReportActualValues(int width, int height)
        {
            var request = Request(width, height);
            Assert.AreEqual(0, Validate(request).Count, "The last pixel in the configured output must be valid.");

            request.Blocks[0].Labels[0].X = width;
            request.Blocks[0].Labels[0].Y = height;
            var errors = Validate(request);
            Assert.AreEqual(2, errors.Count);
            CollectionAssert.Contains(errors.ToList(), $"Blocks[0].Labels[0].X value {width} must be between 0 and {width - 1}.");
            CollectionAssert.Contains(errors.ToList(), $"Blocks[0].Labels[0].Y value {height} must be between 0 and {height - 1}.");
        }

        [DataTestMethod]
        [DataRow(1920, 1080)]
        [DataRow(1080, 1920)]
        [DataRow(1080, 1350)]
        [DataRow(1350, 1080)]
        [DataRow(1080, 1080)]
        public void SubtitleGeometryUsesCompositionDimensions(int width, int height)
        {
            var block = new Renderer.VideoAssemblyBlock
            {
                Labels = new List<Renderer.VideoAssemblyTextLabel> { new Renderer.VideoAssemblyTextLabel() }
            };
            block.Labels[0].X = width / 2;
            block.Labels[0].Y = height / 2;
            block.Labels[0].Alignment = Renderer.VideoAssemblyTextAlignment.Center;
            block.Labels[0].Text = "Short";
            var builder = new LagoVista.VideoAssembly.AssSubtitleDocumentBuilder(new LagoVista.VideoAssembly.VideoAssemblyOptions());
            var document = builder.Build(block, 5, width, height, new DateTime(2026, 12, 15), true);
            StringAssert.Contains(document, "Kerning: yes");
            StringAssert.Contains(document, $"PlayResX: {width}");
            StringAssert.Contains(document, $"PlayResY: {height}");
            StringAssert.Contains(document, $"\\an8\\pos({width / 2},{height / 2})");
            StringAssert.Contains(document, $"\\an3\\pos({width - 40},{height - 32})");
            block.Labels[0].Text = "Accounting Operations Support Coordinator";
            document = builder.Build(block, 5, width, height);
            StringAssert.Contains(document, $"\\an8\\pos({width / 2},{height / 2})");
            StringAssert.Contains(document, "Accounting Operations Support Coordinator");
        }

        [DataTestMethod]
        [DataRow(1080, 1920)]
        [DataRow(1920, 1080)]
        [DataRow(1080, 1080)]
        public void BaseImageAndVideoScenesCoverFrame(int width, int height)
        {
            var service = typeof(LagoVista.VideoAssembly.FfmpegVideoAssemblyService);
            var segmentType = service.GetNestedType("VideoAssemblySegment", BindingFlags.NonPublic);
            var segment = Activator.CreateInstance(segmentType, true);
            var block = new Renderer.VideoAssemblyBlock { Type = Renderer.VideoAssemblyBlockType.Image };
            segmentType.GetProperty("Block").SetValue(segment, block);
            segmentType.GetProperty("FrameWidth").SetValue(segment, width);
            segmentType.GetProperty("FrameHeight").SetValue(segment, height);
            var filter = service.GetMethod("BuildBaseVideoFilter", BindingFlags.NonPublic | BindingFlags.Static);
            var imageFilter = (string)filter.Invoke(null, new[] { segment });
            StringAssert.Contains(imageFilter, $"scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height}");
            block.Type = Renderer.VideoAssemblyBlockType.Video;
            var videoFilter = (string)filter.Invoke(null, new[] { segment });
            Assert.AreEqual(imageFilter, videoFilter);
        }

        [TestMethod]
        public void NarrationKeepsAuthoredGainWithoutAveragingWithSilence()
        {
            var voice = ImageCompositeFilter(1920, 1080, 0.5, 0.5, audio: new Renderer.VideoAssemblyAudio
            {
                Source = new Renderer.VideoAssemblySource { DurationSeconds = 1 }, Loop = false, Volume = 0.75, FadeOutSeconds = 0.2
            });
            StringAssert.Contains(voice, "loudnorm=I=-16:TP=-1.5:LRA=11,aresample=48000,volume=0.75");
            StringAssert.Contains(voice, "afade=t=out");
            StringAssert.Contains(voice, "normalize=0[aout]");
            var music = ImageCompositeFilter(1920, 1080, 0.5, 0.5, audio: new Renderer.VideoAssemblyAudio
            {
                Source = new Renderer.VideoAssemblySource(), Loop = false, Volume = 0.2
            });
            Assert.IsFalse(music.Contains("loudnorm"));
            Assert.IsFalse(music.Contains("normalize=0"));
            StringAssert.Contains(music, "volume=0.2");
        }

        private static string ImageCompositeFilter(int width, int height, double x, double y, bool presenter = false, Renderer.VideoAssemblyAudio audio = null)
        {
            var serviceType = typeof(LagoVista.VideoAssembly.FfmpegVideoAssemblyService);
            var segmentType = serviceType.GetNestedType("VideoAssemblySegment", BindingFlags.NonPublic);
            var segment = Activator.CreateInstance(segmentType, true);
            var block = new Renderer.VideoAssemblyBlock
            {
                Type = Renderer.VideoAssemblyBlockType.Image,
                Images = new List<Renderer.VideoAssemblyImageOverlay>
                {
                    new Renderer.VideoAssemblyImageOverlay { Scale = 0.8, PositionX = x, PositionY = y, Opacity = 1 }
                },
                BackgroundAudio = audio,
                PresenterLayout = new Renderer.VideoAssemblyPresenterLayout { PositionX = x, PositionY = y }
            };
            segmentType.GetProperty("Block").SetValue(segment, block);
            segmentType.GetProperty("FrameWidth").SetValue(segment, width);
            segmentType.GetProperty("FrameHeight").SetValue(segment, height);
            segmentType.GetProperty("DurationSeconds").SetValue(segment, 1.0);
            // Filter construction has no I/O dependencies when no subtitle file is supplied.
            var service = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(serviceType);
            var method = serviceType.GetMethod("BuildCompositeFilter", BindingFlags.NonPublic | BindingFlags.Instance);
            return (string)method.Invoke(service, new object[] { segment, 0, presenter ? (int?)3 : null, new int[] { 1 }, 2, audio == null ? (int?)null : 4 });
        }

        [TestMethod]
        public void ImageOverlayUsesCanvasCenterWithoutChangingPresenterTravel()
        {
            var filter = ImageCompositeFilter(1920, 1080, 0.25, 0.3, true);
            StringAssert.Contains(filter, "[background][presenter]overlay=x='(W-w)*0.25':y='(H-h)*0.3'");
            StringAssert.Contains(filter, "[video0][image0]overlay=x='W*0.25-w/2':y='H*0.3-h/2':enable='between(t,0,1)'");
            StringAssert.Contains(filter, "format=rgba,scale=1536:-2,colorchannelmixer=aa=1");
        }

        [DataTestMethod]
        [DataRow(1920, 1080, 0.5, 0.3, 1536, 564)]
        [DataRow(320, 180, 0.25, 0.7, 256, 94)]
        [DataRow(320, 180, 0.5, 0.5, 256, 94)]
        [DataRow(320, 180, 0.0, 0.0, 256, 94)]
        [DataRow(320, 180, 1.0, 1.0, 256, 94)]
        [DataRow(180, 320, 0.75, 0.3, 144, 52)]
        [DataRow(180, 320, 0.5, 0.5, 144, 52)]
        [DataRow(180, 320, 0.0, 1.0, 144, 52)]
        [DataRow(180, 320, 1.0, 0.0, 144, 52)]
        public async Task FfmpegImageOverlayMatchesPreviewCenter(int width, int height, double x, double y, int overlayWidth, int overlayHeight)
        {
            var filter = ImageCompositeFilter(width, height, x, y) + ";[aout]anullsink";
            var start = new System.Diagnostics.ProcessStartInfo("ffmpeg")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in new[] {
                "-hide_banner", "-loglevel", "error", "-filter_complex_threads", "1",
                "-f", "lavfi", "-i", $"color=black:s={width}x{height}:r=30:d=1",
                "-f", "lavfi", "-i", "color=white:s=256x94:r=30:d=1",
                "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo",
                "-filter_complex", filter, "-map", "[vout]", "-frames:v", "1",
                "-threads", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "pipe:1" })
                start.ArgumentList.Add(argument);

            System.Diagnostics.Process process;
            try { process = System.Diagnostics.Process.Start(start); }
            catch (System.ComponentModel.Win32Exception)
            {
                Assert.Inconclusive("FFmpeg is not installed on this test agent.");
                return;
            }
            using (process)
            using (var output = new System.IO.MemoryStream())
            {
                var stderr = process.StandardError.ReadToEndAsync();
                await process.StandardOutput.BaseStream.CopyToAsync(output);
                await process.WaitForExitAsync();
                Assert.AreEqual(0, process.ExitCode, await stderr);
                var pixels = output.ToArray();
                Assert.AreEqual(width * height * 3, pixels.Length);

                var left = width;
                var top = height;
                var right = -1;
                var bottom = -1;
                for (var row = 0; row < height; row++)
                    for (var column = 0; column < width; column++)
                        if (pixels[(row * width + column) * 3] > 128)
                        {
                            left = Math.Min(left, column);
                            top = Math.Min(top, row);
                            right = Math.Max(right, column);
                            bottom = Math.Max(bottom, row);
                        }

                var expectedLeft = width * x - overlayWidth / 2.0;
                var expectedTop = height * y - overlayHeight / 2.0;
                Assert.AreEqual(Math.Max(0, expectedLeft), (double)left, 2.0, "left");
                Assert.AreEqual(Math.Max(0, expectedTop), (double)top, 2.0, "top");
                Assert.AreEqual(Math.Min(width, expectedLeft + overlayWidth) - 1, (double)right, 2.0, "right");
                Assert.AreEqual(Math.Min(height, expectedTop + overlayHeight) - 1, (double)bottom, 2.0, "bottom");
            }
        }

        [TestMethod]
        public void SlideBackgroundUsesExplicitThenSlideThenComposition()
        {
            var composition = Composition(VideoProductionAspectRatio.Portrait9x16);
            var block = composition.Blocks[0];
            block.Type = VideoCompositionBlockType.Image;
            composition.BackgroundMediaResource = EntityHeader.Create(TemplateId, "Composition");
            var method = typeof(VideoAssemblyRequestManager).GetMethod("ResolveSlideSource", BindingFlags.NonPublic | BindingFlags.Static);
            EntityHeader Resolve() => (EntityHeader)method.Invoke(null, new object[] { composition, block });
            block.BackgroundMediaResource = EntityHeader.Create(MediaId, "Block");
            Assert.AreSame(block.BackgroundMediaResource, Resolve());
            block.BackgroundMediaResource = null;
            Assert.AreSame(block.MediaResource, Resolve());
            block.MediaResource = null;
            Assert.AreSame(composition.BackgroundMediaResource, Resolve());
            Assert.IsNull(block.MediaResource);
        }

        [TestMethod]
        public void StandaloneAnimatedBackgroundDoesNotInheritPresenterOfficeBackground()
        {
            var composition = Composition(VideoProductionAspectRatio.Portrait9x16);
            composition.BackgroundMediaResource = EntityHeader.Create(MediaId, "Office background");
            var block = new VideoCompositionBlock
            {
                Type = VideoCompositionBlockType.Video,
                Role = VideoCompositionBlockRole.None,
                MediaResource = EntityHeader.Create(TemplateId, "Star Background Animated")
            };
            var media = new MediaResource { Name = "Star Background Animated", MimeType = "video/mp4" };
            var resolve = typeof(VideoAssemblyRequestManager).GetMethod("ResolveBlockBackground", BindingFlags.NonPublic | BindingFlags.Static);
            EntityHeader Background(MediaResource source) => (EntityHeader)resolve.Invoke(null, new object[] { composition, block, source });

            Assert.IsNull(Background(media), "An ordinary animated scene must not be treated as a presenter.");
            media.SourceEntityType = nameof(VideoProduction);
            Assert.AreSame(composition.BackgroundMediaResource, Background(media), "Generated presenters inherit the composition background.");
            media.SourceEntityType = null;
            block.Role = VideoCompositionBlockRole.Content;
            Assert.AreSame(composition.BackgroundMediaResource, Background(media));
            Assert.AreSame(composition.BackgroundMediaResource, Background(null));
            block.Role = VideoCompositionBlockRole.None;
            block.PresenterPositionY = 1;
            Assert.AreSame(composition.BackgroundMediaResource, Background(media), "Preserve existing manually positioned presenter layout.");
            block.PresenterPositionY = 0.5;
            block.BackgroundMediaResource = EntityHeader.Create(TemplateId, "Explicit background");
            Assert.AreSame(block.BackgroundMediaResource, Background(media), "Explicit overrides take precedence.");
        }

        [TestMethod]
        public void EveryLabelIsValidatedEvenWhenBlockLimitIsExceeded()
        {
            var request = Request(1920, 1080);
            request.Limits.MaxBlocks = 1;
            request.Blocks[0].Labels.Add(new VideoAssemblyTextLabel { Text = "Late label", Y = 1450, DelaySeconds = 2 });
            var second = Request(1920, 1080).Blocks[0];
            second.Key = "scene-2";
            second.Labels[0].X = -1;
            request.Blocks.Add(second);

            var errors = Validate(request);
            Assert.IsTrue(errors.Any(error => error.Contains("exceeding the limit of 1")));
            CollectionAssert.Contains(errors.ToList(), "Blocks[0].Labels[1].Y value 1450 must be between 0 and 1079.");
            CollectionAssert.Contains(errors.ToList(), "Blocks[1].Labels[0].X value -1 must be between 0 and 1919.");
        }

        [TestMethod]
        public void FinalRequestStillValidatesOutputAndCallbackRequirements()
        {
            var request = Request(1920, 1080);
            request.ExecutionOptions = new VideoAssemblyExecutionOptions();
            var errors = Validate(request);
            Assert.IsTrue(errors.Any(error => error.StartsWith("VideoDestination")));
            Assert.IsTrue(errors.Any(error => error.StartsWith("Thumbnail")));
            Assert.IsTrue(errors.Any(error => error.StartsWith("Callback")));
        }

        private static VideoComposition Composition(VideoProductionAspectRatio aspectRatio) => new VideoComposition
        {
            Name = "Composition under test",
            OwnerOrganization = Org,
            AspectRatio = EntityHeader<VideoProductionAspectRatio>.Create(aspectRatio),
            Status = EntityHeader<VideoCompositionStatus>.Create(VideoCompositionStatus.Completed),
            OutputMediaResource = EntityHeader.Create("EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE", "Existing output"),
            Blocks = new List<VideoCompositionBlock>
            {
                new VideoCompositionBlock
                {
                    Key = "scene",
                    Type = VideoCompositionBlockType.Image,
                    MediaResource = EntityHeader.Create(MediaId, "Source image"),
                    DurationSeconds = 5,
                    CompositionLabels = new List<VideoCompositionTextLabel>
                    {
                        new VideoCompositionTextLabel { Text = "First label", Y = 1450 },
                        new VideoCompositionTextLabel { Text = "Second label", Y = 1600 }
                    }
                }
            }
        };

        private sealed class Fixture
        {
            public readonly Mock<IVideoCompositionRepo> Repo = new Mock<IVideoCompositionRepo>(MockBehavior.Strict);
            public readonly Mock<IMediaServicesManager> Media = new Mock<IMediaServicesManager>(MockBehavior.Strict);
            public readonly Mock<IVideoProcessorStorageUrlService> Storage = new Mock<IVideoProcessorStorageUrlService>(MockBehavior.Strict);
            public readonly Mock<IVideoProcessorRequestStore> Requests = new Mock<IVideoProcessorRequestStore>(MockBehavior.Strict);
            public readonly Mock<IVideoProcessorCallbackRegistrationStore> Callbacks = new Mock<IVideoProcessorCallbackRegistrationStore>(MockBehavior.Strict);
            public readonly Mock<IVideoProcessorLauncher> Launcher = new Mock<IVideoProcessorLauncher>(MockBehavior.Strict);
            public readonly Mock<IVideoCompositionBlockTemplateManager> Templates = new Mock<IVideoCompositionBlockTemplateManager>(MockBehavior.Strict);
            public readonly VideoAssemblyRequestManager Manager;
            public readonly Mock<IVideoAssemblyMediaSourceResolver> Sources = new Mock<IVideoAssemblyMediaSourceResolver>();

            public Fixture(VideoComposition composition)
            {
                Repo.Setup(repo => repo.GetVideoCompositionAsync(composition.Id)).ReturnsAsync(composition);
                Repo.Setup(repo => repo.CountActiveAssembliesAsync()).ReturnsAsync(0);
                Launcher.Setup(x => x.CountActiveAssemblyJobsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(0);
                var media = new MediaResource
                {
                    Id = MediaId,
                    Name = "Source image",
                    MimeType = "image/png",
                    OwnerOrganization = Org,
                    Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Ready)
                };
                Media.Setup(manager => manager.GetMediaResourceRecordAsync(MediaId, It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>())).ReturnsAsync(media);
                var sources = Sources;
                sources.Setup(resolver => resolver.ResolveAsync(It.IsAny<MediaResource>(), OrgId, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(InvokeResult<VideoAssemblySource>.Create(new VideoAssemblySource
                    {
                        Url = "https://example.com/image.png",
                        ContentType = "image/png",
                        FileName = "image.png"
                    }));
                var services = new Mock<ICoreAppServices>();
                services.SetupGet(value => value.Logger).Returns(Mock.Of<ILogger>());
                services.SetupGet(value => value.AppConfig).Returns(Mock.Of<IAppConfig>());
                services.SetupGet(value => value.NotificationPublisher).Returns(Mock.Of<INotificationPublisher>());
                var cache = new Mock<ICacheProvider>();
                cache.Setup(value => value.AttemptAcquireLockAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan>())).ReturnsAsync(true);
                Manager = new VideoAssemblyRequestManager(
                    Repo.Object, Media.Object, Mock.Of<IMediaServicesRepo>(), sources.Object,
                    Storage.Object, Requests.Object, Callbacks.Object, Launcher.Object,
                    Mock.Of<IVimeoVideoService>(), Mock.Of<IOrganizationLoaderRepo>(), Mock.Of<ISecureStorage>(),
                    Mock.Of<IMediaLibraryRepo>(), cache.Object, Templates.Object,
                    Mock.Of<IVideoCompositionTemplateManager>(), services.Object);
            }

            public void VerifyNoWrites()
            {
                Repo.Verify(repo => repo.UpdateVideoCompositionAsync(It.IsAny<VideoComposition>()), Times.Never);
                Storage.VerifyNoOtherCalls();
                Requests.VerifyNoOtherCalls();
                Callbacks.VerifyNoOtherCalls();
                Launcher.Verify(x => x.CountActiveAssemblyJobsAsync(It.IsAny<CancellationToken>()), Times.AtMostOnce());
                Launcher.VerifyNoOtherCalls();
                Media.Verify(manager => manager.GetMediaResourceRecordAsync("EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE", It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()), Times.Never);
            }
        }

        [TestMethod]
        public async Task ThirdAssemblyWaitsWithoutCreatingOutputOrLaunchingWorker()
        {
            var composition = Composition(VideoProductionAspectRatio.Landscape16x9);
            var fixture = new Fixture(composition);
            fixture.Repo.Setup(repo => repo.CountActiveAssembliesAsync()).ReturnsAsync(2);
            fixture.Launcher.Setup(x => x.CountActiveAssemblyJobsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(2);
            var result = await fixture.Manager.PrepareAssemblyRequestAsync(composition.Id, 3, Org, User);
            Assert.IsFalse(result.Successful);
            Assert.AreEqual(EntityVideoPlan.AssemblyCapacityWaitMessage, result.Errors[0].Message);
            fixture.VerifyNoWrites();
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task ReferencedPresenterBackgroundReachesWorkerBlock(bool portrait)
        {
            var composition = Composition(portrait ? VideoProductionAspectRatio.Portrait9x16 : VideoProductionAspectRatio.Landscape16x9);
            var local = composition.Blocks[0];
            local.Type = VideoCompositionBlockType.Video;
            local.Role = VideoCompositionBlockRole.Content;
            local.CompositionLabels.Clear();
            local.SourceBlockTemplate = EntityHeader.Create(TemplateId, "Presenter template");
            var localId = "11111111111111111111111111111111";
            var templateId = "22222222222222222222222222222222";
            var defaultId = "33333333333333333333333333333333";
            composition.BackgroundMediaResource = EntityHeader.Create(defaultId, "Default");
            local.BackgroundMediaResource = EntityHeader.Create(localId, "Local");
            var localAudioId = "44444444444444444444444444444444";
            var templateAudioId = "55555555555555555555555555555555";
            local.BackgroundAudioMediaResource = EntityHeader.Create(localAudioId, "Local audio");
            local.BackgroundAudioVolume = 0.37;
            local.BackgroundAudioFadeInSeconds = 0.3;
            local.BackgroundAudioFadeOutSeconds = 0.7;
            local.LoopBackgroundAudio = false;
            local.ShowAiGeneratedCharacter = false;
            var template = new VideoCompositionBlock
            {
                Type = VideoCompositionBlockType.Video,
                Role = VideoCompositionBlockRole.Content,
                BackgroundMediaResource = EntityHeader.Create(templateId, "Template"),
                BackgroundAudioMediaResource = EntityHeader.Create(templateAudioId, "Template audio"),
                BackgroundAudioVolume = 0.2,
                ShowAiGeneratedCharacter = true
            };
            template.CompositionLabels.Add(new VideoCompositionTextLabel
            { Text = "AI Generated Character", X = 123, Y = 456, FontSize = 42 });
            var fixture = new Fixture(composition);
            fixture.Templates.Setup(manager => manager.GetVideoCompositionBlockTemplateAsync(TemplateId, It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()))
                .ReturnsAsync(new VideoCompositionBlockTemplate { Id = TemplateId, Name = "Presenter template", Revision = 7, IsActive = true, AspectRatio = composition.AspectRatio, Block = template });
            foreach (var id in new[] { localId, templateId, defaultId, MediaId, localAudioId, templateAudioId })
            {
                fixture.Media.Setup(manager => manager.GetMediaResourceRecordAsync(id, It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()))
                    .ReturnsAsync(new MediaResource { Id = id, Name = id, MimeType = id == MediaId ? "video/mp4" : id == localAudioId || id == templateAudioId ? "audio/mpeg" : "image/png", OwnerOrganization = Org, Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Ready) });
            }
            fixture.Sources.Setup(resolver => resolver.ResolveAsync(It.IsAny<MediaResource>(), OrgId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((MediaResource media, string org, CancellationToken token) => InvokeResult<VideoAssemblySource>.Create(new VideoAssemblySource
                { Url = "https://example.com/" + media.Id, FileName = media.Id, ContentType = media.MimeType }));
            var resolve = typeof(VideoAssemblyRequestManager).GetMethod("ResolveReferencedBlocksAsync", BindingFlags.NonPublic | BindingFlags.Instance);
            var build = typeof(VideoAssemblyRequestManager).GetMethod("CreateAssemblyBlocksAsync", BindingFlags.NonPublic | BindingFlags.Instance);
            async Task Check(string expected, string expectedAudio, double volume)
            {
                var copy = JsonConvert.DeserializeObject<VideoComposition>(JsonConvert.SerializeObject(composition));
                var snapshots = new List<AssemblyBlockSnapshot>();
                var resolved = await (Task<InvokeResult>)resolve.Invoke(fixture.Manager, new object[] { copy, Org, User, CancellationToken.None, snapshots });
                Assert.AreEqual(TemplateId, snapshots[0].TemplateId);
                Assert.AreEqual("Presenter template", snapshots[0].TemplateName);
                Assert.AreEqual("7", snapshots[0].TemplateRevision);
                Assert.IsTrue(resolved.Successful);
                var blocks = await (Task<InvokeResult<List<VideoAssemblyBlock>>>)build.Invoke(fixture.Manager, new object[] { copy, Org, User, CancellationToken.None });
                Assert.IsTrue(blocks.Successful);
                var worker = blocks.Result.Single();
                Assert.AreEqual("https://example.com/" + expected, worker.Background.Url);
                Assert.AreEqual("https://example.com/" + expectedAudio, worker.BackgroundAudio.Source.Url);
                Assert.AreEqual(volume, worker.BackgroundAudio.Volume, 0.001);
                if (expectedAudio == localAudioId)
                {
                    Assert.AreEqual(0.3, worker.BackgroundAudio.FadeInSeconds, 0.001);
                    Assert.AreEqual(0.7, worker.BackgroundAudio.FadeOutSeconds, 0.001);
                    Assert.IsFalse(worker.BackgroundAudio.Loop);
                }
                Assert.AreEqual("https://example.com/" + MediaId, worker.Source.Url);
                Assert.AreEqual(5d, worker.DurationSeconds.Value, 0.001);
                var label = worker.Labels.Single(l => l.Text == "AI Generated Character");
                Assert.AreEqual(123, label.X);
                Assert.AreEqual(456, label.Y);
                Assert.AreEqual(42, label.FontSize);
            }
            await Check(templateId, localAudioId, 0.37);
            template.BackgroundMediaResource = null;
            await Check(defaultId, localAudioId, 0.37);
            template.BackgroundMediaResource = EntityHeader.Create(templateId, "Template");
            local.BackgroundMediaResource = null;
            local.BackgroundAudioMediaResource = null;
            local.ShowAiGeneratedCharacter = true; // Historic flag must not inject another label.
            await Check(templateId, templateAudioId, 0.2);
            template.BackgroundMediaResource = null;
            await Check(defaultId, templateAudioId, 0.2);
            Assert.IsNull(local.BackgroundMediaResource);
            fixture.VerifyNoWrites();
        }

        [TestMethod]
        public async Task FailedReadIdentifiesInputWithoutLeakingStorageDetails()
        {
            var composition = Composition(VideoProductionAspectRatio.Landscape16x9);
            composition.Blocks[0].CompositionLabels.Clear();
            var fixture = new Fixture(composition);
            fixture.Sources.Setup(x => x.ResolveAsync(It.IsAny<MediaResource>(), OrgId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(InvokeResult<VideoAssemblySource>.FromError("MinIO private.media?signature=secret"));
            var result = await fixture.Manager.PrepareAssemblyRequestAsync(composition.Id, 3, Org, User);
            Assert.IsFalse(result.Successful);
            var message = result.Errors.Single().Message;
            StringAssert.Contains(message, "Source image");
            StringAssert.Contains(message, "scene");
            StringAssert.Contains(message, composition.Name);
            Assert.IsFalse(message.Contains("private.media") || message.Contains("secret"));
            fixture.VerifyNoWrites();
        }

        [TestMethod]
        public async Task InvalidCoordinatesReturnEveryErrorWithoutChangingCompositionOrDispatching()
        {
            var composition = Composition(VideoProductionAspectRatio.Landscape16x9);
            var second = Composition(VideoProductionAspectRatio.Landscape16x9).Blocks[0];
            second.Key = "scene-2";
            second.SortOrder = 1;
            second.CompositionLabels = new List<VideoCompositionTextLabel> { new VideoCompositionTextLabel { Text = "Outside", X = 1920 } };
            composition.Blocks.Add(second);
            var before = JsonConvert.SerializeObject(composition);
            var fixture = new Fixture(composition);

            var result = await fixture.Manager.PrepareAssemblyRequestAsync(composition.Id, 3, Org, User);

            Assert.IsFalse(result.Successful);
            Assert.AreEqual(3, result.Errors.Count);
            CollectionAssert.Contains(result.Errors.Select(error => error.Message).ToList(), "Blocks[0].Labels[0].Y value 1450 must be between 0 and 1079.");
            CollectionAssert.Contains(result.Errors.Select(error => error.Message).ToList(), "Blocks[0].Labels[1].Y value 1600 must be between 0 and 1079.");
            CollectionAssert.Contains(result.Errors.Select(error => error.Message).ToList(), "Blocks[1].Labels[0].X value 1920 must be between 0 and 1919.");
            Assert.AreEqual(before, JsonConvert.SerializeObject(composition));
            fixture.VerifyNoWrites();
        }

        [TestMethod]
        public async Task ResolvedTemplateLabelsAreValidatedWithoutLosingReferenceMetadata()
        {
            var composition = Composition(VideoProductionAspectRatio.Portrait9x16);
            var templateBlock = composition.Blocks[0];
            templateBlock.CompositionLabels[0].Y = 1920;
            templateBlock.CompositionLabels[1].Y = 1450; // Valid in portrait, despite exceeding the old landscape bound.
            composition.Blocks[0] = new VideoCompositionBlock
            {
                Key = "referenced-scene",
                SourceBlockTemplate = EntityHeader.Create(TemplateId, "Portrait template")
            };
            var before = JsonConvert.SerializeObject(composition);
            var fixture = new Fixture(composition);
            fixture.Templates.Setup(manager => manager.GetVideoCompositionBlockTemplateAsync(TemplateId, It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()))
                .ReturnsAsync(new VideoCompositionBlockTemplate
                {
                    Id = TemplateId,
                    Name = "Portrait template",
                    IsActive = true,
                    AspectRatio = composition.AspectRatio,
                    Block = templateBlock
                });

            var result = await fixture.Manager.PrepareAssemblyRequestAsync(composition.Id, 3, Org, User);

            Assert.IsFalse(result.Successful);
            Assert.AreEqual(1, result.Errors.Count);
            Assert.AreEqual("Blocks[0].Labels[0].Y value 1920 must be between 0 and 1919.", result.Errors[0].Message);
            Assert.AreEqual(before, JsonConvert.SerializeObject(composition));
            fixture.Templates.Verify(manager => manager.GetVideoCompositionBlockTemplateAsync(TemplateId, It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()), Times.Once);
            fixture.VerifyNoWrites();
        }
    }
}
