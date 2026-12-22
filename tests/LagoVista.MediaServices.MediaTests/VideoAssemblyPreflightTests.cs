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
                Manager = new VideoAssemblyRequestManager(
                    Repo.Object, Media.Object, Mock.Of<IMediaServicesRepo>(), sources.Object,
                    Storage.Object, Requests.Object, Callbacks.Object, Launcher.Object,
                    Mock.Of<IVimeoVideoService>(), Mock.Of<IOrganizationLoaderRepo>(), Mock.Of<ISecureStorage>(),
                    Mock.Of<IMediaLibraryRepo>(), Mock.Of<ICacheProvider>(), Templates.Object,
                    Mock.Of<IVideoCompositionTemplateManager>(), services.Object);
            }

            public void VerifyNoWrites()
            {
                Repo.Verify(repo => repo.UpdateVideoCompositionAsync(It.IsAny<VideoComposition>()), Times.Never);
                Storage.VerifyNoOtherCalls();
                Requests.VerifyNoOtherCalls();
                Callbacks.VerifyNoOtherCalls();
                Launcher.VerifyNoOtherCalls();
                Media.Verify(manager => manager.GetMediaResourceRecordAsync("EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE", It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()), Times.Never);
            }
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
