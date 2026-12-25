using LagoVista.VideoAssembly.Contracts;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.VideoAssembly
{
    public sealed class FfmpegVideoAssemblyService : IVideoAssemblyService
    {
        private readonly VideoAssemblyWorkspaceFactory _workspaceFactory;
        private readonly VideoAssemblySourceDownloader _sourceDownloader;
        private readonly FfprobeMediaInspectionService _inspectionService;
        private readonly ProcessRunner _processRunner;
        private readonly AssSubtitleDocumentBuilder _subtitleBuilder;
        private readonly SignedUrlUploader _signedUrlUploader;
        private readonly VideoThumbnailExtractor _thumbnailExtractor;
        private readonly VimeoUploadSessionClient _vimeoUploadSessionClient;
        private readonly TusVideoUploader _tusVideoUploader;
        private readonly VideoAssemblyOptions _options;

        public FfmpegVideoAssemblyService(VideoAssemblyWorkspaceFactory workspaceFactory, VideoAssemblySourceDownloader sourceDownloader, FfprobeMediaInspectionService inspectionService, ProcessRunner processRunner, AssSubtitleDocumentBuilder subtitleBuilder, SignedUrlUploader signedUrlUploader, VideoThumbnailExtractor thumbnailExtractor, VimeoUploadSessionClient vimeoUploadSessionClient, TusVideoUploader tusVideoUploader, VideoAssemblyOptions options)
        {
            _workspaceFactory = workspaceFactory ?? throw new ArgumentNullException(nameof(workspaceFactory));
            _sourceDownloader = sourceDownloader ?? throw new ArgumentNullException(nameof(sourceDownloader));
            _inspectionService = inspectionService ?? throw new ArgumentNullException(nameof(inspectionService));
            _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
            _subtitleBuilder = subtitleBuilder ?? throw new ArgumentNullException(nameof(subtitleBuilder));
            _signedUrlUploader = signedUrlUploader ?? throw new ArgumentNullException(nameof(signedUrlUploader));
            _thumbnailExtractor = thumbnailExtractor ?? throw new ArgumentNullException(nameof(thumbnailExtractor));
            _vimeoUploadSessionClient = vimeoUploadSessionClient ?? throw new ArgumentNullException(nameof(vimeoUploadSessionClient));
            _tusVideoUploader = tusVideoUploader ?? throw new ArgumentNullException(nameof(tusVideoUploader));
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public async Task<VideoAssemblyResult> AssembleAsync(VideoAssemblyRequest request, IProgress<VideoAssemblyProgress> progress, CancellationToken cancellationToken = default)
        {
            if (request.ExecutionOptions?.Operation == VideoAssemblyOperation.Publish) return await PublishAsync(request, progress, cancellationToken);

            using var executionTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            executionTimeout.CancelAfter(TimeSpan.FromMinutes(request.Limits.MaxExecutionMinutes));
            using var workspace = _workspaceFactory.Create(request);
            workspace.Preserve = request.ExecutionOptions?.PreserveOutputFile == true;

            try
            {
                var segments = new List<VideoAssemblySegment>();
                long totalInputBytes = 0;
                double totalDurationSeconds = 0;
                var assemblyStartedUtc = DateTimeOffset.TryParse(request.WorkerStartedUtc, out var startedUtc) ? startedUtc : DateTimeOffset.UtcNow;

                for (var index = 0; index < request.Blocks.Count; index++)
                {
                    var segment = await TrackBlockAsync(request, index, "adding_new_block", VideoAssemblyStage.DownloadingMedia, progress,
                        () => DownloadAndInspectAsync(request.Blocks[index], index, workspace, request, progress, executionTimeout.Token));
                    totalInputBytes += segment.SourceSizeBytes;
                    totalDurationSeconds += segment.DurationSeconds;

                    if (totalInputBytes > request.Limits.MaxTotalInputBytes) throw new InvalidOperationException($"Total input size of {totalInputBytes} bytes exceeds the limit of {request.Limits.MaxTotalInputBytes} bytes.");
                    if (totalDurationSeconds > request.Limits.MaxOutputDurationSeconds) throw new InvalidOperationException($"Total requested duration of {totalDurationSeconds:F1} seconds exceeds the limit of {request.Limits.MaxOutputDurationSeconds} seconds.");

                    segments.Add(segment);
                }

                string compositionBackgroundAudioPath = null;

                if (request.BackgroundAudio?.Source != null)
                {
                    if (request.BackgroundAudio.Volume < 0 || request.BackgroundAudio.Volume > 1) throw new InvalidOperationException("Composition background audio volume must be between zero and one.");
                    if (request.BackgroundAudio.FadeInSeconds < 0 || request.BackgroundAudio.FadeOutSeconds < 0) throw new InvalidOperationException("Composition background audio fades cannot be negative.");

                    compositionBackgroundAudioPath = workspace.CompositionBackgroundAudioPath;
                    var downloadedAudio = await _sourceDownloader.DownloadAsync(request.BackgroundAudio.Source, compositionBackgroundAudioPath, request.Limits.MaxSourceFileBytes, VideoAssemblyStage.DownloadingMedia, progress, executionTimeout.Token);
                    totalInputBytes += downloadedAudio.SizeBytes;

                    if (totalInputBytes > request.Limits.MaxTotalInputBytes) throw new InvalidOperationException($"Total input size of {totalInputBytes} bytes exceeds the limit of {request.Limits.MaxTotalInputBytes} bytes.");
                }

                double normalizedDurationSeconds = 0;
                for (var index = 0; index < segments.Count; index++)
                {
                    await TrackBlockAsync(request, index, "rendering_block", VideoAssemblyStage.NormalizingMedia, progress, async () =>
                    {
                        await NormalizeAsync(request.OrganizationId, segments[index], index + 1, segments.Count, normalizedDurationSeconds, totalDurationSeconds, progress, executionTimeout.Token);
                        return true;
                    });
                    normalizedDurationSeconds += segments[index].DurationSeconds;
                }
                await ConcatenateAsync(request.OrganizationId, segments, workspace, progress, executionTimeout.Token);

                if (!String.IsNullOrWhiteSpace(compositionBackgroundAudioPath))
                {
                    await MixCompositionBackgroundAudioAsync(request.OrganizationId, request.BackgroundAudio, compositionBackgroundAudioPath, totalDurationSeconds, workspace, progress, executionTimeout.Token);
                }

                await StampAssemblyAsync(request, workspace, assemblyStartedUtc, executionTimeout.Token);
                progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.InspectingMedia, Message = "Inspecting assembled output." });
                var outputInspection = await _inspectionService.InspectAsync(workspace.OutputPath, executionTimeout.Token);
                if (outputInspection.SizeBytes > request.Limits.MaxOutputFileBytes) throw new InvalidOperationException($"Output size of {outputInspection.SizeBytes} bytes exceeds the limit of {request.Limits.MaxOutputFileBytes} bytes.");
                if (outputInspection.DurationSeconds > request.Limits.MaxOutputDurationSeconds) throw new InvalidOperationException($"Output duration of {outputInspection.DurationSeconds:F1} seconds exceeds the limit of {request.Limits.MaxOutputDurationSeconds} seconds.");

                var sha256 = await CalculateSha256Async(workspace.OutputPath, executionTimeout.Token);
                var outputDurationSeconds = (int)Math.Round(outputInspection.DurationSeconds);
                var outputs = new List<VideoProcessorOutputArtifact>();
                string vimeoVideoUri = null;
                string vimeoVideoId = null;

                if (request.ExecutionOptions?.UploadToObjectStorage == true)
                {
                    progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.UploadingToObjectStorage, PercentComplete = 0, Message = "Uploading assembled video to object storage.", BytesCompleted = 0, BytesTotal = outputInspection.SizeBytes });
                    var videoUploadProgress = new InlineProgress<SignedUrlUploadProgress>(upload => progress?.Report(new VideoAssemblyProgress
                    {
                        OrganizationId = request.OrganizationId,
                        Stage = VideoAssemblyStage.UploadingToObjectStorage,
                        PercentComplete = upload.PercentComplete,
                        Message = "Uploading assembled video to object storage.",
                        BytesCompleted = upload.BytesCompleted,
                        BytesTotal = upload.BytesTotal
                    }));
                    await _signedUrlUploader.UploadAsync(workspace.OutputPath, request.VideoDestination, executionTimeout.Token, videoUploadProgress);

                    outputs.Add(new VideoProcessorOutputArtifact
                    {
                        Type = VideoProcessorOutputArtifactType.Video,
                        MediaResourceId = request.VideoDestination.MediaResourceId,
                        StorageReferenceName = request.VideoDestination.StorageReferenceName,
                        FileName = request.VideoDestination.FileName,
                        ContentType = request.VideoDestination.ContentType,
                        SizeBytes = outputInspection.SizeBytes,
                        DurationSeconds = outputDurationSeconds,
                        Width = outputInspection.Width,
                        Height = outputInspection.Height,
                        Sha256 = sha256
                    });

                    progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.UploadingToObjectStorage, PercentComplete = 100, Message = "Assembled video uploaded to object storage.", BytesCompleted = outputInspection.SizeBytes, BytesTotal = outputInspection.SizeBytes });
                }

                if (request.ExecutionOptions?.GenerateThumbnail == true)
                {
                    progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.GeneratingThumbnail, PercentComplete = 0, Message = "Generating assembled video thumbnail." });

                    var thumbnailTimeSeconds = request.Thumbnail.TimeSeconds ?? 1.0;
                    await _thumbnailExtractor.ExtractAsync(workspace.OutputPath, workspace.ThumbnailPath, thumbnailTimeSeconds, outputInspection.DurationSeconds, executionTimeout.Token);

                    var thumbnailInspection = await _inspectionService.InspectAsync(workspace.ThumbnailPath, executionTimeout.Token);
                    var thumbnailSha256 = await CalculateSha256Async(workspace.ThumbnailPath, executionTimeout.Token);
                    var thumbnailFileInfo = new FileInfo(workspace.ThumbnailPath);

                    progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.GeneratingThumbnail, PercentComplete = 100, Message = "Assembled video thumbnail generated." });
                    progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.UploadingThumbnail, PercentComplete = 0, Message = "Uploading assembled video thumbnail to object storage.", BytesCompleted = 0, BytesTotal = thumbnailFileInfo.Length });

                    var thumbnailUploadProgress = new InlineProgress<SignedUrlUploadProgress>(upload => progress?.Report(new VideoAssemblyProgress
                    {
                        OrganizationId = request.OrganizationId,
                        Stage = VideoAssemblyStage.UploadingThumbnail,
                        PercentComplete = upload.PercentComplete,
                        Message = "Uploading assembled video thumbnail to object storage.",
                        BytesCompleted = upload.BytesCompleted,
                        BytesTotal = upload.BytesTotal
                    }));
                    await _signedUrlUploader.UploadAsync(workspace.ThumbnailPath, request.Thumbnail.Destination, executionTimeout.Token, thumbnailUploadProgress);

                    outputs.Add(new VideoProcessorOutputArtifact
                    {
                        Type = VideoProcessorOutputArtifactType.Thumbnail,
                        MediaResourceId = request.Thumbnail.Destination.MediaResourceId,
                        StorageReferenceName = request.Thumbnail.Destination.StorageReferenceName,
                        FileName = request.Thumbnail.Destination.FileName,
                        ContentType = request.Thumbnail.Destination.ContentType,
                        SizeBytes = thumbnailFileInfo.Length,
                        Width = thumbnailInspection.Width,
                        Height = thumbnailInspection.Height,
                        Sha256 = thumbnailSha256
                    });

                    progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.UploadingThumbnail, PercentComplete = 100, Message = "Assembled video thumbnail uploaded to object storage.", BytesCompleted = thumbnailFileInfo.Length, BytesTotal = thumbnailFileInfo.Length });
                }

                if (request.ExecutionOptions?.UploadToVimeo == true)
                {
                    var uploadUrl = request.VimeoUpload.UploadUrl;
                    vimeoVideoUri = request.VimeoUpload.VideoUri;
                    vimeoVideoId = request.VimeoUpload.VideoId;

                    if (String.IsNullOrWhiteSpace(uploadUrl))
                    {
                        progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.UploadingToVimeo, Message = "Requesting Vimeo upload session." });
                        var session = await _vimeoUploadSessionClient.CreateSessionAsync(request, outputInspection.SizeBytes, outputDurationSeconds, sha256, executionTimeout.Token);
                        uploadUrl = session.UploadUrl;
                        vimeoVideoUri = session.VideoUri;
                        vimeoVideoId = session.VideoId;
                    }

                    progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.UploadingToVimeo, PercentComplete = 0, Message = "Uploading assembled video to Vimeo.", BytesCompleted = 0, BytesTotal = outputInspection.SizeBytes });
                    await _tusVideoUploader.UploadAsync(uploadUrl, workspace.OutputPath, progress, executionTimeout.Token);

                    outputs.Add(new VideoProcessorOutputArtifact
                    {
                        Type = VideoProcessorOutputArtifactType.Video,
                        MediaResourceId = request.VimeoUpload.MediaResourceId,
                        ContentType = "video/mp4",
                        SizeBytes = outputInspection.SizeBytes,
                        DurationSeconds = outputDurationSeconds,
                        Width = outputInspection.Width,
                        Height = outputInspection.Height,
                        Sha256 = sha256,
                        ExternalUri = vimeoVideoUri,
                        ExternalId = vimeoVideoId
                    });
                }

                progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.Completed, PercentComplete = 100, Message = "Video assembly and configured uploads completed." });
                return new VideoAssemblyResult
                {
                    Successful = true,
                    OutputFilePath = workspace.OutputPath,
                    Outputs = outputs,
                    VimeoVideoUri = vimeoVideoUri,
                    VimeoVideoId = vimeoVideoId,
                    OutputSizeBytes = outputInspection.SizeBytes,
                    OutputDurationSeconds = outputDurationSeconds,
                    Sha256 = sha256
                };
            }
            catch (Exception ex)
            {
                if (_options.PreserveFailedWorkspace) workspace.Preserve = true;
                var failure = VideoAssemblyFailureNormalizer.Normalize(ex is VideoAssemblyPhaseException phaseException ? phaseException.Failure?.Phase : "assembling_video", ex);
                progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.Failed, Message = failure.Message, FailureCode = failure.Code, FailurePhase = failure.Phase });
                return new VideoAssemblyResult { Successful = false, OutputFilePath = workspace.Preserve ? workspace.OutputPath : null, ErrorMessage = failure.Message, FailureCode = failure.Code, FailurePhase = failure.Phase };
            }
        }

        private static async Task<T> TrackBlockAsync<T>(VideoAssemblyRequest request, int index, string phase, VideoAssemblyStage stage, IProgress<VideoAssemblyProgress> progress, Func<Task<T>> action)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            void Report(string outcome, long? durationMs = null, VideoAssemblyFailure failure = null) => progress?.Report(new VideoAssemblyProgress
            {
                OrganizationId = request.OrganizationId,
                Stage = stage,
                Message = $"Block {index + 1} of {request.Blocks.Count} ({request.Blocks[index].Key}) - {phase} {outcome}",
                BlockMilestone = new VideoAssemblyBlockMilestone
                {
                    BlockId = request.Blocks[index].BlockId,
                    BlockName = request.Blocks[index].BlockName,
                    BlockNumber = index + 1,
                    BlockCount = request.Blocks.Count,
                    BlockKey = request.Blocks[index].Key,
                    Phase = phase,
                    Outcome = outcome,
                    DurationMs = durationMs
                },
                FailureCode = failure?.Code,
                FailurePhase = failure?.Phase
            });
            Report("started");
            try
            {
                var result = await action();
                Report("completed", timer.ElapsedMilliseconds);
                return result;
            }
            catch (Exception ex)
            {
                var failure = VideoAssemblyFailureNormalizer.Normalize(phase, ex);
                Report("failed", timer.ElapsedMilliseconds, failure);
                throw new VideoAssemblyPhaseException(failure, ex);
            }
        }

        private async Task<VideoAssemblyResult> PublishAsync(VideoAssemblyRequest request, IProgress<VideoAssemblyProgress> progress, CancellationToken cancellationToken)
        {
            using var executionTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            executionTimeout.CancelAfter(TimeSpan.FromMinutes(request.Limits.MaxExecutionMinutes));
            using var workspace = _workspaceFactory.Create(request);
            workspace.Preserve = request.ExecutionOptions?.PreserveOutputFile == true;

            try
            {
                progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.DownloadingMedia, PercentComplete = 0, Message = "Downloading approved video for Vimeo publishing." });
                var downloaded = await _sourceDownloader.DownloadAsync(request.PublishedVideoSource, workspace.OutputPath, request.Limits.MaxSourceFileBytes, VideoAssemblyStage.DownloadingMedia, progress, executionTimeout.Token);

                progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.InspectingMedia, Message = "Inspecting approved video before Vimeo publishing." });
                var outputInspection = await _inspectionService.InspectAsync(workspace.OutputPath, executionTimeout.Token);
                if (outputInspection.SizeBytes > request.Limits.MaxOutputFileBytes) throw new InvalidOperationException($"Published video size of {outputInspection.SizeBytes} bytes exceeds the limit of {request.Limits.MaxOutputFileBytes} bytes.");
                if (outputInspection.DurationSeconds > request.Limits.MaxOutputDurationSeconds) throw new InvalidOperationException($"Published video duration of {outputInspection.DurationSeconds:F1} seconds exceeds the limit of {request.Limits.MaxOutputDurationSeconds} seconds.");

                var sha256 = await CalculateSha256Async(workspace.OutputPath, executionTimeout.Token);
                var outputDurationSeconds = (int)Math.Round(outputInspection.DurationSeconds);
                var uploadUrl = request.VimeoUpload.UploadUrl;
                var vimeoVideoUri = request.VimeoUpload.VideoUri;
                var vimeoVideoId = request.VimeoUpload.VideoId;

                if (String.IsNullOrWhiteSpace(uploadUrl))
                {
                    progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.UploadingToVimeo, Message = "Requesting Vimeo upload session." });
                    var session = await _vimeoUploadSessionClient.CreateSessionAsync(request, outputInspection.SizeBytes, outputDurationSeconds, sha256, executionTimeout.Token);
                    uploadUrl = session.UploadUrl;
                    vimeoVideoUri = session.VideoUri;
                    vimeoVideoId = session.VideoId;
                }

                progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.UploadingToVimeo, PercentComplete = 0, Message = "Uploading approved video to Vimeo.", BytesCompleted = 0, BytesTotal = downloaded.SizeBytes });
                await _tusVideoUploader.UploadAsync(uploadUrl, workspace.OutputPath, progress, executionTimeout.Token);

                var output = new VideoProcessorOutputArtifact
                {
                    Type = VideoProcessorOutputArtifactType.Video,
                    MediaResourceId = request.VimeoUpload.MediaResourceId,
                    FileName = request.PublishedVideoSource.FileName,
                    ContentType = request.PublishedVideoSource.ContentType,
                    SizeBytes = outputInspection.SizeBytes,
                    DurationSeconds = outputDurationSeconds,
                    Width = outputInspection.Width,
                    Height = outputInspection.Height,
                    Sha256 = sha256,
                    ExternalUri = vimeoVideoUri,
                    ExternalId = vimeoVideoId
                };

                progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.Completed, PercentComplete = 100, Message = "Approved video uploaded to Vimeo." });

                return new VideoAssemblyResult
                {
                    Successful = true,
                    OutputFilePath = workspace.OutputPath,
                    Outputs = new List<VideoProcessorOutputArtifact> { output },
                    VimeoVideoUri = vimeoVideoUri,
                    VimeoVideoId = vimeoVideoId,
                    OutputSizeBytes = outputInspection.SizeBytes,
                    OutputDurationSeconds = outputDurationSeconds,
                    Sha256 = sha256
                };
            }
            catch (Exception ex)
            {
                if (_options.PreserveFailedWorkspace) workspace.Preserve = true;
                var failure = VideoAssemblyFailureNormalizer.Normalize("publishing_video", ex);
                progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.Failed, Message = failure.Message, FailureCode = failure.Code, FailurePhase = failure.Phase });
                return new VideoAssemblyResult { Successful = false, OutputFilePath = workspace.Preserve ? workspace.OutputPath : null, ErrorMessage = failure.Message, FailureCode = failure.Code, FailurePhase = failure.Phase };
            }
        }

        private async Task<VideoAssemblySegment> DownloadAndInspectAsync(VideoAssemblyBlock block, int index, VideoAssemblyWorkspace workspace, VideoAssemblyRequest request, IProgress<VideoAssemblyProgress> progress, CancellationToken cancellationToken)
        {
            var hasSource = block.Source != null;
            var sourcePath = hasSource ? workspace.GetSourcePath(index, block.Type) : null;
            var backgroundPath = block.Background == null ? null : workspace.GetBackgroundPath(index);
            var backgroundAudioPath = block.BackgroundAudio?.Source == null ? null : workspace.GetBackgroundAudioPath(index);
            var overlayImagePaths = new List<string>();
            var fullScreenOpaqueImages = new HashSet<int>();
            var normalizedPath = workspace.GetNormalizedPath(index);
            var subtitlePath = workspace.GetSubtitlePath(index);
            long sourceSizeBytes = 0;

            if (hasSource)
            {
                var downloaded = await _sourceDownloader.DownloadAsync(block.Source, sourcePath, request.Limits.MaxSourceFileBytes, VideoAssemblyStage.DownloadingMedia, progress, cancellationToken);
                sourceSizeBytes = downloaded.SizeBytes;
            }

            if (block.Background != null)
            {
                if (block.Type != VideoAssemblyBlockType.Video) throw new InvalidOperationException($"Background compositing is only supported for video block '{block.Key}'.");
                var backgroundIsImage = block.Background.ContentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;
                var backgroundIsVideo = block.Background.ContentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;
                if (!backgroundIsImage && !backgroundIsVideo) throw new InvalidOperationException($"Background for block '{block.Key}' must be an image or video.");

                if (hasSource)
                {
                    if (block.PresenterLayout == null) throw new InvalidOperationException($"Video block '{block.Key}' must provide presenter layout when a background is configured.");
                    if (block.PresenterLayout.Scale <= 0) throw new InvalidOperationException($"Video block '{block.Key}' presenter scale must be greater than zero.");
                    if (block.PresenterLayout.PositionX < 0 || block.PresenterLayout.PositionX > 1) throw new InvalidOperationException($"Video block '{block.Key}' presenter X position must be between zero and one.");
                    if (block.PresenterLayout.PositionY < 0 || block.PresenterLayout.PositionY > 1) throw new InvalidOperationException($"Video block '{block.Key}' presenter Y position must be between zero and one.");
                }

                var downloadedBackground = await _sourceDownloader.DownloadAsync(block.Background, backgroundPath, request.Limits.MaxSourceFileBytes, VideoAssemblyStage.DownloadingMedia, progress, cancellationToken);
                sourceSizeBytes += downloadedBackground.SizeBytes;
            }

            if (block.BackgroundAudio?.Source != null)
            {
                if (block.BackgroundAudio.Volume < 0 || block.BackgroundAudio.Volume > 1) throw new InvalidOperationException($"Background audio volume for block '{block.Key}' must be between zero and one.");
                if (block.BackgroundAudio.FadeInSeconds < 0 || block.BackgroundAudio.FadeOutSeconds < 0) throw new InvalidOperationException($"Background audio fades for block '{block.Key}' cannot be negative.");
                var downloadedAudio = await _sourceDownloader.DownloadAsync(block.BackgroundAudio.Source, backgroundAudioPath, request.Limits.MaxSourceFileBytes, VideoAssemblyStage.DownloadingMedia, progress, cancellationToken);
                sourceSizeBytes += downloadedAudio.SizeBytes;
            }

            for (var imageIndex = 0; imageIndex < (block.Images?.Count ?? 0); imageIndex++)
            {
                var image = block.Images[imageIndex];
                if (image.Source == null) throw new InvalidOperationException($"Overlay image {imageIndex + 1} on block '{block.Key}' does not have a source.");
                if (image.Scale <= 0) throw new InvalidOperationException($"Overlay image {imageIndex + 1} on block '{block.Key}' must have a scale greater than zero.");
                if (image.PositionX < 0 || image.PositionX > 1 || image.PositionY < 0 || image.PositionY > 1) throw new InvalidOperationException($"Overlay image {imageIndex + 1} on block '{block.Key}' must use positions between zero and one.");
                if (image.Opacity < 0 || image.Opacity > 1) throw new InvalidOperationException($"Overlay image {imageIndex + 1} on block '{block.Key}' opacity must be between zero and one.");

                var imagePath = workspace.GetOverlayImagePath(index, imageIndex);
                var downloadedImage = await _sourceDownloader.DownloadAsync(image.Source, imagePath, request.Limits.MaxSourceFileBytes, VideoAssemblyStage.DownloadingMedia, progress, cancellationToken);
                overlayImagePaths.Add(imagePath);
                sourceSizeBytes += downloadedImage.SizeBytes;
                if (block.Type == VideoAssemblyBlockType.Video && hasSource && block.PresenterLayout != null &&
                    block.Images.Count > 1 && image.Opacity == 1 && image.Scale >= 1)
                {
                    var imageInspection = await _inspectionService.InspectAsync(imagePath, cancellationToken);
                    if (CoversFrame(image, imageInspection, request.OutputWidth > 0 ? request.OutputWidth : 1920,
                        request.OutputHeight > 0 ? request.OutputHeight : 1080) && await IsOpaqueAsync(imagePath, cancellationToken))
                        fullScreenOpaqueImages.Add(imageIndex);
                }
            }

            MediaInspectionResult inspection = null;
            double durationSeconds;
            var loopSourceVideo = false;

            if (block.Type == VideoAssemblyBlockType.Video)
            {
                if (hasSource)
                {
                    progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.InspectingMedia, Message = $"Inspecting block '{block.Key}'." });
                    inspection = await _inspectionService.InspectAsync(sourcePath, cancellationToken);
                    if (block.Background != null && block.PresenterLayout?.TargetHeightRatio != null)
                    {
                        var layout = block.PresenterLayout;
                        layout.FitToSource(inspection.Width, inspection.Height, request.OutputWidth, request.OutputHeight);
                        progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId,
                            Stage = VideoAssemblyStage.InspectingMedia,
                            Message = $"Presenter fit {block.Key}: {inspection.Width}x{inspection.Height} on {request.OutputWidth}x{request.OutputHeight}, scale {layout.Scale:F4}, bottom aligned." });
                    }
                    if (inspection.DurationSeconds <= 0) throw new InvalidOperationException($"Video block '{block.Key}' has no measurable duration.");

                    // A source video always plays once through its measured end. Block duration is for still images and source-less scenes.
                    durationSeconds = inspection.DurationSeconds;
                    loopSourceVideo = false;
                }
                else
                {
                    if (block.Background == null) throw new InvalidOperationException($"Source-less video block '{block.Key}' must provide a background source.");
                    if (!block.DurationSeconds.HasValue || block.DurationSeconds.Value <= 0) throw new InvalidOperationException($"Source-less video block '{block.Key}' must provide a positive duration.");
                    durationSeconds = block.DurationSeconds.Value;
                }
            }
            else
            {
                if (!block.DurationSeconds.HasValue || block.DurationSeconds.Value <= 0) throw new InvalidOperationException($"Image block '{block.Key}' must provide a positive duration.");
                durationSeconds = block.DurationSeconds.Value;
            }

            if ((block.Labels?.Count ?? 0) > 0)
            {
                progress?.Report(new VideoAssemblyProgress { OrganizationId = request.OrganizationId, Stage = VideoAssemblyStage.RenderingLabels, Message = $"Preparing labels for block '{block.Key}'." });
                var width = request.OutputWidth > 0 ? request.OutputWidth : 1920;
                var height = request.OutputHeight > 0 ? request.OutputHeight : 1080;
                var widths = await MeasureLabelsAsync(block, subtitlePath, width, cancellationToken);
                await File.WriteAllTextAsync(subtitlePath,
                    _subtitleBuilder.BuildMeasured(block, durationSeconds, width, height, null, false, widths),
                    cancellationToken);
            }

            return new VideoAssemblySegment
            {
                Block = block,
                SourcePath = sourcePath,
                BackgroundPath = backgroundPath,
                BackgroundAudioPath = backgroundAudioPath,
                OverlayImagePaths = overlayImagePaths,
                FullScreenOpaqueImages = fullScreenOpaqueImages,
                BackgroundIsImage = block.Background?.ContentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true,
                LoopSourceVideo = loopSourceVideo,
                NormalizedPath = normalizedPath,
                SubtitlePath = subtitlePath,
                SourceSizeBytes = sourceSizeBytes,
                DurationSeconds = durationSeconds,
                Inspection = inspection,
                FrameWidth = request.OutputWidth > 0 ? request.OutputWidth : 1920,
                FrameHeight = request.OutputHeight > 0 ? request.OutputHeight : 1080
            };
        }

        private async Task NormalizeAsync(string organizationId, VideoAssemblySegment segment, int blockNumber, int blockCount, double completedDurationSeconds, double totalDurationSeconds, IProgress<VideoAssemblyProgress> progress, CancellationToken cancellationToken)
        {
            var overallStart = CalculateOverallNormalizationPercent(completedDurationSeconds, 0, totalDurationSeconds);
            progress?.Report(new VideoAssemblyProgress { OrganizationId = organizationId, Stage = VideoAssemblyStage.NormalizingMedia, PercentComplete = 0, Message = $"Block {blockNumber} of {blockCount} - 0% done ({overallStart}% overall normalization)", TotalDurationSeconds = (int)Math.Ceiling(segment.DurationSeconds) });
            var processResult = await _processRunner.RunAsync(_options.FfmpegPath, BuildNormalizeArguments(segment), line => ReportFfmpegProgress(organizationId, line, segment, blockNumber, blockCount, completedDurationSeconds, totalDurationSeconds, progress), cancellationToken: cancellationToken);
            if (processResult.ExitCode != 0) throw new InvalidOperationException($"FFmpeg failed while normalizing block '{segment.Block.Key}'. {processResult.StandardError}");
            if (!File.Exists(segment.NormalizedPath)) throw new InvalidOperationException($"FFmpeg did not create normalized block '{segment.Block.Key}'.");
            var overallEnd = CalculateOverallNormalizationPercent(completedDurationSeconds, segment.DurationSeconds, totalDurationSeconds);
            progress?.Report(new VideoAssemblyProgress { OrganizationId = organizationId, Stage = VideoAssemblyStage.NormalizingMedia, PercentComplete = 100, Message = $"Block {blockNumber} of {blockCount} - 100% done ({overallEnd}% overall normalization)", TotalDurationSeconds = (int)Math.Ceiling(segment.DurationSeconds) });
        }

        private async Task StampAssemblyAsync(VideoAssemblyRequest request, VideoAssemblyWorkspace workspace, DateTimeOffset startedUtc, CancellationToken cancellationToken)
        {
            var inspection = await _inspectionService.InspectAsync(workspace.OutputPath, cancellationToken);
            var subtitlePath = Path.Combine(workspace.RootPath, "assembly-stamp.ass");
            var stampedPath = Path.Combine(workspace.RootPath, "output-stamped.mp4");
            await File.WriteAllTextAsync(subtitlePath, _subtitleBuilder.BuildAssemblyStamp(inspection.DurationSeconds, inspection.Width, inspection.Height, startedUtc, request.ProcessorVersion), cancellationToken);
            var fonts = String.IsNullOrWhiteSpace(_options.FontDirectory) ? String.Empty : $":fontsdir='{EscapeFilterPath(_options.FontDirectory)}'";
            var filter = $"subtitles=filename='{EscapeFilterPath(subtitlePath)}'{fonts}";
            var arguments = $"-y -i {ProcessRunner.Quote(workspace.OutputPath)} -vf \"{filter}\" -map 0:v:0 -map 0:a? -c:v libx264 -preset medium -crf 18 -pix_fmt yuv420p -c:a copy -movflags +faststart {ProcessRunner.Quote(stampedPath)}";
            var result = await _processRunner.RunAsync(_options.FfmpegPath, arguments, cancellationToken: cancellationToken);
            if (result.ExitCode != 0 || !File.Exists(stampedPath)) throw new InvalidOperationException($"FFmpeg failed while stamping assembled output. {result.StandardError}");
            File.Move(stampedPath, workspace.OutputPath, true);
        }

        private async Task ConcatenateAsync(string organizationId, IReadOnlyList<VideoAssemblySegment> segments, VideoAssemblyWorkspace workspace, IProgress<VideoAssemblyProgress> progress, CancellationToken cancellationToken)
        {
            await File.WriteAllLinesAsync(workspace.ConcatManifestPath, segments.Select(segment => $"file '{EscapeConcatPath(segment.NormalizedPath)}'").ToList(), cancellationToken);
            progress?.Report(new VideoAssemblyProgress { OrganizationId = organizationId, Stage = VideoAssemblyStage.Encoding, Message = $"Concatenating {segments.Count} normalized block(s)." });

            var arguments = $"-y -f concat -safe 0 -i {ProcessRunner.Quote(workspace.ConcatManifestPath)} -c copy -movflags +faststart {ProcessRunner.Quote(workspace.OutputPath)}";
            var processResult = await _processRunner.RunAsync(_options.FfmpegPath, arguments, cancellationToken: cancellationToken);
            if (processResult.ExitCode != 0) throw new InvalidOperationException($"FFmpeg failed while concatenating normalized blocks. {processResult.StandardError}");
            if (!File.Exists(workspace.OutputPath)) throw new InvalidOperationException("FFmpeg did not create the assembled output file.");
        }

        private async Task MixCompositionBackgroundAudioAsync(string organizationId, VideoAssemblyAudio audio, string audioPath, double durationSeconds, VideoAssemblyWorkspace workspace, IProgress<VideoAssemblyProgress> progress, CancellationToken cancellationToken)
        {
            progress?.Report(new VideoAssemblyProgress
            {
                OrganizationId = organizationId,
                Stage = VideoAssemblyStage.Encoding,
                Message = "Mixing composition background audio across the complete video.",
                TotalDurationSeconds = (int)Math.Ceiling(durationSeconds)
            });

            var inputs = audio.Loop
                ? $"-i {ProcessRunner.Quote(workspace.OutputPath)} -stream_loop -1 -i {ProcessRunner.Quote(audioPath)}"
                : $"-i {ProcessRunner.Quote(workspace.OutputPath)} -i {ProcessRunner.Quote(audioPath)}";

            var backgroundFilters = new List<string>
            {
                "aresample=48000",
                $"volume={FormatSeconds(audio.Volume)}",
                $"atrim=0:{FormatSeconds(durationSeconds)}",
                "asetpts=N/SR/TB"
            };

            if (audio.FadeInSeconds > 0)
            {
                backgroundFilters.Add($"afade=t=in:st=0:d={FormatSeconds(Math.Min(audio.FadeInSeconds, durationSeconds))}");
            }

            if (audio.FadeOutSeconds > 0)
            {
                var fadeDuration = Math.Min(audio.FadeOutSeconds, durationSeconds);
                backgroundFilters.Add($"afade=t=out:st={FormatSeconds(Math.Max(0, durationSeconds - fadeDuration))}:d={FormatSeconds(fadeDuration)}");
            }

            var filter = $"[0:a]aresample=48000[primarya];[1:a]{String.Join(",", backgroundFilters)}[backgrounda];[primarya][backgrounda]amix=inputs=2:duration=first:dropout_transition=0[aout]";
            var arguments = $"-y {inputs} -filter_complex \"{filter}\" -map 0:v:0 -map \"[aout]\" -c:v copy -c:a aac -ar 48000 -ac 2 -t {FormatSeconds(durationSeconds)} -movflags +faststart -progress pipe:1 -nostats {ProcessRunner.Quote(workspace.MixedOutputPath)}";

            var processResult = await _processRunner.RunAsync(_options.FfmpegPath, arguments, cancellationToken: cancellationToken);
            if (processResult.ExitCode != 0) throw new InvalidOperationException($"FFmpeg failed while mixing composition background audio. {processResult.StandardError}");
            if (!File.Exists(workspace.MixedOutputPath)) throw new InvalidOperationException("FFmpeg did not create the composition background audio mix.");

            File.Delete(workspace.OutputPath);
            File.Move(workspace.MixedOutputPath, workspace.OutputPath);
        }

        private async Task<Dictionary<VideoAssemblyTextLabel, int>> MeasureLabelsAsync(VideoAssemblyBlock block, string path, int frameWidth, CancellationToken cancellationToken)
        {
            var widths = new Dictionary<VideoAssemblyTextLabel, int>();
            var labels = block.Labels?.Where(l => !String.IsNullOrWhiteSpace(l?.Text) && !AssSubtitleDocumentBuilder.UsesMultilineLayout(l)).ToList();
            if (labels == null || labels.Count == 0) return widths;

            // A wide black strip per label lets libass measure overflow before the final frame clips it.
            var width = frameWidth * 2;
            var height = Math.Max(256, labels.Max(l => l.FontSize) * 4);
            var probe = new VideoAssemblyBlock
            {
                Labels = labels.Select((l, i) => new VideoAssemblyTextLabel
                {
                    Text = l.Text, Bold = l.Bold, FontSize = l.FontSize, MaxWidth = l.MaxWidth,
                    X = width / 2, Y = 4, Alignment = VideoAssemblyTextAlignment.Center,
                    DelaySeconds = i, VisibleDurationSeconds = 1
                }).ToList()
            };
            await File.WriteAllTextAsync(path, _subtitleBuilder.Build(probe, labels.Count, width, height), cancellationToken);
            var fonts = String.IsNullOrWhiteSpace(_options.FontDirectory) ? String.Empty : $":fontsdir='{EscapeFilterPath(_options.FontDirectory)}'";
            var filter = $"subtitles=filename='{EscapeFilterPath(path)}'{fonts},bbox";
            var args = $"-nostats -f lavfi -i color=black:s={width}x{height}:r=1:d={labels.Count} -vf \"{filter}\" -f null -";
            var result = await _processRunner.RunAsync(_options.FfmpegPath, args, cancellationToken: cancellationToken);
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(
                result.StandardError ?? String.Empty, @"Parsed_bbox[^\r\n]*? n:(\d+) [^\r\n]*? w:(\d+) "))
            {
                var index = Int32.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                if (index < labels.Count) widths[labels[index]] = Int32.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            }
            if (widths.Count != labels.Count)
                Console.Error.WriteLine($"Label measurement incomplete for block '{block.Key}' ({widths.Count}/{labels.Count}). Keeping configured size for unmeasured labels.");
            return widths;
        }

        private string BuildNormalizeArguments(VideoAssemblySegment segment)
        {
            if (!String.IsNullOrWhiteSpace(segment.BackgroundPath) || !String.IsNullOrWhiteSpace(segment.BackgroundAudioPath) || segment.OverlayImagePaths.Count > 0)
            {
                return BuildCompositeArguments(segment);
            }

            var videoFilter = BuildVideoFilter(segment);
            var audioFilter = BuildAudioFilter(segment);
            var outputOptions = $"-vf \"{videoFilter}\" -af \"{audioFilter}\" -c:v libx264 -preset medium -crf 20 -pix_fmt yuv420p -r 30 -c:a aac -ar 48000 -ac 2 -t {FormatSeconds(segment.DurationSeconds)} -movflags +faststart -progress pipe:1 -nostats";

            if (segment.Block.Type == VideoAssemblyBlockType.Image) return $"-y -loop 1 -framerate 30 -i {ProcessRunner.Quote(segment.SourcePath)} -f lavfi -i anullsrc=channel_layout=stereo:sample_rate=48000 -map 0:v:0 -map 1:a:0 {outputOptions} {ProcessRunner.Quote(segment.NormalizedPath)}";

            var sourceInput = segment.LoopSourceVideo
                ? $"-stream_loop -1 -i {ProcessRunner.Quote(segment.SourcePath)}"
                : $"-i {ProcessRunner.Quote(segment.SourcePath)}";

            if (segment.Inspection.HasAudio) return $"-y {sourceInput} -map 0:v:0 -map 0:a:0 {outputOptions} {ProcessRunner.Quote(segment.NormalizedPath)}";
            return $"-y {sourceInput} -f lavfi -i anullsrc=channel_layout=stereo:sample_rate=48000 -map 0:v:0 -map 1:a:0 {outputOptions} -shortest {ProcessRunner.Quote(segment.NormalizedPath)}";
        }

        private string BuildCompositeArguments(VideoAssemblySegment segment)
        {
            var inputs = new List<string>();
            var nextInput = 0;
            int? sourceInput = null;

            if (!String.IsNullOrWhiteSpace(segment.SourcePath))
            {
                sourceInput = nextInput++;
                var videoDecoder = String.Equals(segment.Inspection?.VideoCodec, "vp9", StringComparison.OrdinalIgnoreCase)
                    ? "-c:v libvpx-vp9 "
                    : String.Empty;

                inputs.Add(segment.Block.Type == VideoAssemblyBlockType.Image
                    ? $"-loop 1 -framerate 30 -i {ProcessRunner.Quote(segment.SourcePath)}"
                    : segment.LoopSourceVideo
                        ? $"-stream_loop -1 {videoDecoder}-i {ProcessRunner.Quote(segment.SourcePath)}"
                        : $"{videoDecoder}-i {ProcessRunner.Quote(segment.SourcePath)}");
            }

            int? backgroundInput = null;
            if (!String.IsNullOrWhiteSpace(segment.BackgroundPath))
            {
                backgroundInput = nextInput++;
                inputs.Add(segment.BackgroundIsImage
                    ? $"-loop 1 -framerate 30 -i {ProcessRunner.Quote(segment.BackgroundPath)}"
                    : $"-stream_loop -1 -i {ProcessRunner.Quote(segment.BackgroundPath)}");
            }

            var imageInputs = new List<int>();
            foreach (var imagePath in segment.OverlayImagePaths)
            {
                imageInputs.Add(nextInput++);
                inputs.Add($"-loop 1 -framerate 30 -i {ProcessRunner.Quote(imagePath)}");
            }

            var sourceHasAudio = sourceInput.HasValue && segment.Block.Type == VideoAssemblyBlockType.Video && segment.Inspection?.HasAudio == true;
            var primaryAudioInput = sourceHasAudio ? sourceInput.Value : nextInput++;
            if (!sourceHasAudio)
            {
                inputs.Add("-f lavfi -i anullsrc=channel_layout=stereo:sample_rate=48000");
            }

            int? backgroundAudioInput = null;
            if (!String.IsNullOrWhiteSpace(segment.BackgroundAudioPath))
            {
                backgroundAudioInput = nextInput++;
                inputs.Add(segment.Block.BackgroundAudio.Loop
                    ? $"-stream_loop -1 -i {ProcessRunner.Quote(segment.BackgroundAudioPath)}"
                    : $"-i {ProcessRunner.Quote(segment.BackgroundAudioPath)}");
            }

            var filter = BuildCompositeFilter(segment, sourceInput, backgroundInput, imageInputs, primaryAudioInput, backgroundAudioInput);
            return $"-y {String.Join(" ", inputs)} -filter_complex \"{filter}\" -map \"[vout]\" -map \"[aout]\" -c:v libx264 -preset medium -crf 20 -pix_fmt yuv420p -r 30 -c:a aac -ar 48000 -ac 2 -t {FormatSeconds(segment.DurationSeconds)} -movflags +faststart -progress pipe:1 -nostats {ProcessRunner.Quote(segment.NormalizedPath)}";
        }

        // Render-only timing: keep the lower illustration opaque until the upper one
        // has faded fully in. Fading both alpha channels would expose the presenter.
        private static (double Start, double End, double FadeIn, double FadeOut)[] PlanOverlayTimings(VideoAssemblySegment segment, bool hasSource)
        {
            var images = segment.Block.Images ?? new List<VideoAssemblyImageOverlay>();
            var timings = images.Select(image =>
            {
                var duration = Math.Min(image.VisibleDurationSeconds ?? Math.Max(0, segment.DurationSeconds - image.DelaySeconds), Math.Max(0, segment.DurationSeconds - image.DelaySeconds));
                return (Start: image.DelaySeconds, End: image.DelaySeconds + duration,
                    FadeIn: image.FadeInSeconds, FadeOut: image.FadeOutSeconds);
            }).ToArray();
            if (!hasSource || segment.Block.Type != VideoAssemblyBlockType.Video || segment.Block.PresenterLayout == null)
                return timings;

            var authored = timings.ToArray();
            for (var i = 0; i + 1 < authored.Length; i++)
            {
                if (!segment.FullScreenOpaqueImages.Contains(i) || !segment.FullScreenOpaqueImages.Contains(i + 1)) continue;
                var previous = authored[i];
                var next = authored[i + 1];
                var gap = next.Start - previous.End;
                // Decimal-authored times can differ by a floating point rounding error.
                if (gap < -1e-9 || gap >= 2 - 1e-9 || previous.End <= previous.Start || next.End <= next.Start) continue;
                // Do not alter a transition involving another authored overlapping layer.
                if (authored.Where((_, index) => index != i && index != i + 1)
                    .Any(other => other.Start < next.End && other.End > previous.Start)) continue;

                var available = next.End - next.Start - Math.Min(next.FadeOut, next.End - next.Start);
                if (available <= 0) continue;
                var fade = Math.Min(next.FadeIn > 0 ? next.FadeIn : previous.FadeOut > 0 ? previous.FadeOut : 0.25, available);
                timings[i].End = next.Start + fade;
                timings[i].FadeOut = 0;
                timings[i + 1].FadeIn = fade;
            }
            return timings;
        }

        private static bool CoversFrame(VideoAssemblyImageOverlay image, MediaInspectionResult inspection, int frameWidth, int frameHeight)
        {
            if (image.Opacity != 1 || inspection.Width <= 0 || inspection.Height <= 0) return false;
            var width = Math.Max(2, (int)Math.Round(frameWidth * image.Scale / 2) * 2);
            var height = Math.Max(2, (int)Math.Round((double)width * inspection.Height / inspection.Width / 2, MidpointRounding.AwayFromZero) * 2);
            return width / 2.0 >= frameWidth * Math.Max(image.PositionX, 1 - image.PositionX)
                && height / 2.0 >= frameHeight * Math.Max(image.PositionY, 1 - image.PositionY);
        }

        private async Task<bool> IsOpaqueAsync(string path, CancellationToken cancellationToken)
        {
            // Inspect the decoded alpha plane, not just the file extension or pixel format.
            // signalstats maps full-range alpha 255 to limited-range luma 235.
            var result = await _processRunner.RunAsync(_options.FfmpegPath,
                $"-v error -i {ProcessRunner.Quote(path)} -vf format=rgba,alphaextract,format=yuv444p,signalstats,metadata=print:key=lavfi.signalstats.YMIN:file=- -frames:v 1 -f null -",
                cancellationToken: cancellationToken);
            return result.ExitCode == 0 && result.StandardOutput.Split('\n').Any(line => line.Trim() == "lavfi.signalstats.YMIN=235");
        }

        private string BuildCompositeFilter(VideoAssemblySegment segment, int? sourceInput, int? backgroundInput, IReadOnlyList<int> imageInputs, int primaryAudioInput, int? backgroundAudioInput)
        {
            var filters = new List<string>();
            string currentVideo;

            if (backgroundInput.HasValue)
            {
                filters.Add($"[{backgroundInput.Value}:v]scale={segment.FrameWidth}:{segment.FrameHeight}:force_original_aspect_ratio=increase,crop={segment.FrameWidth}:{segment.FrameHeight},setsar=1,fps=30[background]");

                if (sourceInput.HasValue)
                {
                    var layout = segment.Block.PresenterLayout ?? new VideoAssemblyPresenterLayout();
                    var presenterWidth = Math.Max(2, (int)Math.Round(segment.FrameWidth * layout.Scale / 2) * 2);
                    filters.Add($"[{sourceInput.Value}:v]format=rgba,scale={presenterWidth}:-2[presenter]");
                    filters.Add($"[background][presenter]overlay=x='(W-w)*{FormatSeconds(layout.PositionX)}':y='(H-h)*{FormatSeconds(layout.PositionY)}':format=auto[video0]");
                }
                else
                {
                    filters.Add("[background]null[video0]");
                }

                currentVideo = "video0";
            }
            else if (sourceInput.HasValue)
            {
                filters.Add($"[{sourceInput.Value}:v]{BuildBaseVideoFilter(segment)}[video0]");
                currentVideo = "video0";
            }
            else
            {
                throw new InvalidOperationException($"Block '{segment.Block.Key}' does not have a source or background video input.");
            }

            var timings = PlanOverlayTimings(segment, sourceInput.HasValue);
            for (var imageIndex = 0; imageIndex < imageInputs.Count; imageIndex++)
            {
                var image = segment.Block.Images[imageIndex];
                var width = Math.Max(2, (int)Math.Round(segment.FrameWidth * image.Scale / 2) * 2);
                var timing = timings[imageIndex];
                var visibleDuration = timing.End - timing.Start;
                var imageFilters = new List<string> { $"format=rgba,scale={width}:-2", $"colorchannelmixer=aa={FormatSeconds(image.Opacity)}" };
                if (timing.FadeIn > 0) imageFilters.Add($"fade=t=in:st={FormatSeconds(timing.Start)}:d={FormatSeconds(Math.Min(timing.FadeIn, visibleDuration))}:alpha=1");
                if (timing.FadeOut > 0)
                {
                    var fadeDuration = Math.Min(timing.FadeOut, visibleDuration);
                    imageFilters.Add($"fade=t=out:st={FormatSeconds(timing.Start + Math.Max(0, visibleDuration - fadeDuration))}:d={FormatSeconds(fadeDuration)}:alpha=1");
                }

                filters.Add($"[{imageInputs[imageIndex]}:v]{String.Join(",", imageFilters)}[image{imageIndex}]");
                var nextVideo = $"video{imageIndex + 1}";
                filters.Add($"[{currentVideo}][image{imageIndex}]overlay=x='W*{FormatSeconds(image.PositionX)}-w/2':y='H*{FormatSeconds(image.PositionY)}-h/2':enable='between(t,{FormatSeconds(timing.Start)},{FormatSeconds(timing.Start + visibleDuration)})':format=auto[{nextVideo}]");
                currentVideo = nextVideo;
            }

            var outputFilters = new List<string> { $"[{currentVideo}]format=yuv420p" };
            if (segment.Block.FadeInSeconds > 0) outputFilters.Add($"fade=t=in:st=0:d={FormatSeconds(Math.Min(segment.Block.FadeInSeconds, segment.DurationSeconds))}");
            if (segment.Block.FadeOutSeconds > 0)
            {
                var fadeDuration = Math.Min(segment.Block.FadeOutSeconds, segment.DurationSeconds);
                outputFilters.Add($"fade=t=out:st={FormatSeconds(Math.Max(0, segment.DurationSeconds - fadeDuration))}:d={FormatSeconds(fadeDuration)}");
            }

            if (File.Exists(segment.SubtitlePath))
            {
                var fontDirectory = String.IsNullOrWhiteSpace(_options.FontDirectory) ? String.Empty : $":fontsdir='{EscapeFilterPath(_options.FontDirectory)}'";
                outputFilters.Add($"subtitles=filename='{EscapeFilterPath(segment.SubtitlePath)}'{fontDirectory}");
            }

            filters.Add($"{String.Join(",", outputFilters)}[vout]");
            filters.Add($"[{primaryAudioInput}:a]{BuildAudioFilter(segment)}[primarya]");

            if (backgroundAudioInput.HasValue)
            {
                var audio = segment.Block.BackgroundAudio;
                // ResolveNarrationAudioSourceAsync supplies source duration only for Image + Audio.
                var narration = segment.Block.Type == VideoAssemblyBlockType.Image &&
                    !audio.Loop && audio.Source?.DurationSeconds > 0;
                var backgroundFilters = new List<string>
                {
                    narration ? SpeechFilter : "aresample=48000",
                    $"volume={FormatSeconds(audio.Volume)}",
                    $"atrim=0:{FormatSeconds(segment.DurationSeconds)}"
                };

                if (audio.FadeInSeconds > 0) backgroundFilters.Add($"afade=t=in:st=0:d={FormatSeconds(Math.Min(audio.FadeInSeconds, segment.DurationSeconds))}");
                if (audio.FadeOutSeconds > 0)
                {
                    var fadeDuration = Math.Min(audio.FadeOutSeconds, segment.DurationSeconds);
                    backgroundFilters.Add($"afade=t=out:st={FormatSeconds(Math.Max(0, segment.DurationSeconds - fadeDuration))}:d={FormatSeconds(fadeDuration)}");
                }

                filters.Add($"[{backgroundAudioInput.Value}:a]{String.Join(",", backgroundFilters)}[backgrounda]");
                // The primary track for a narrated still is silent. Averaging would halve the voice.
                filters.Add(narration
                    ? "[primarya][backgrounda]amix=inputs=2:duration=first:dropout_transition=0:normalize=0[aout]"
                    : "[primarya][backgrounda]amix=inputs=2:duration=first:dropout_transition=0[aout]");
            }
            else
            {
                filters.Add("[primarya]anull[aout]");
            }

            return String.Join(";", filters);
        }

        private string BuildVideoFilter(VideoAssemblySegment segment)
        {
            var filters = new List<string> { BuildBaseVideoFilter(segment) };
            if (segment.Block.FadeInSeconds > 0) filters.Add($"fade=t=in:st=0:d={FormatSeconds(Math.Min(segment.Block.FadeInSeconds, segment.DurationSeconds))}");

            if (segment.Block.FadeOutSeconds > 0)
            {
                var fadeDuration = Math.Min(segment.Block.FadeOutSeconds, segment.DurationSeconds);
                filters.Add($"fade=t=out:st={FormatSeconds(Math.Max(0, segment.DurationSeconds - fadeDuration))}:d={FormatSeconds(fadeDuration)}");
            }

            if (File.Exists(segment.SubtitlePath))
            {
                var fontDirectory = String.IsNullOrWhiteSpace(_options.FontDirectory) ? String.Empty : $":fontsdir='{EscapeFilterPath(_options.FontDirectory)}'";
                filters.Add($"subtitles=filename='{EscapeFilterPath(segment.SubtitlePath)}'{fontDirectory}");
            }

            return String.Join(",", filters);
        }

        private static string BuildBaseVideoFilter(VideoAssemblySegment segment)
        {
            // A base scene (image or video) fills the canvas. Presenter and foreground
            // overlays are handled separately by BuildCompositeFilter.
            return $"scale={segment.FrameWidth}:{segment.FrameHeight}:force_original_aspect_ratio=increase,crop={segment.FrameWidth}:{segment.FrameHeight},setsar=1,fps=30,format=yuv420p";
        }

        private const string SpeechFilter = "aformat=channel_layouts=stereo,loudnorm=I=-16:TP=-1.5:LRA=11,aresample=48000";

        private static string BuildAudioFilter(VideoAssemblySegment segment)
        {
            var filters = new List<string>
            {
                segment.Block.Type == VideoAssemblyBlockType.Video && segment.Inspection?.HasAudio == true
                    ? SpeechFilter : "aresample=48000"
            };
            if (segment.Block.FadeInSeconds > 0) filters.Add($"afade=t=in:st=0:d={FormatSeconds(Math.Min(segment.Block.FadeInSeconds, segment.DurationSeconds))}");

            if (segment.Block.FadeOutSeconds > 0)
            {
                var fadeDuration = Math.Min(segment.Block.FadeOutSeconds, segment.DurationSeconds);
                filters.Add($"afade=t=out:st={FormatSeconds(Math.Max(0, segment.DurationSeconds - fadeDuration))}:d={FormatSeconds(fadeDuration)}");
            }

            return String.Join(",", filters);
        }

        private static void ReportFfmpegProgress(string organizationId, string line, VideoAssemblySegment segment, int blockNumber, int blockCount, double completedDurationSeconds, double totalDurationSeconds, IProgress<VideoAssemblyProgress> progress)
        {
            if (!line.StartsWith("out_time_ms=", StringComparison.OrdinalIgnoreCase)) return;
            if (!Int64.TryParse(line.Substring("out_time_ms=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds)) return;

            var processedSeconds = Math.Clamp(microseconds / 1000000.0, 0, segment.DurationSeconds);
            var blockPercent = (int)Math.Clamp(Math.Floor(processedSeconds * 100 / segment.DurationSeconds), 0, 100);
            var overallPercent = CalculateOverallNormalizationPercent(completedDurationSeconds, processedSeconds, totalDurationSeconds);
            progress?.Report(new VideoAssemblyProgress { OrganizationId = organizationId, Stage = VideoAssemblyStage.NormalizingMedia, PercentComplete = blockPercent, Message = $"Block {blockNumber} of {blockCount} - {blockPercent}% done ({overallPercent}% overall normalization)", ProcessedDurationSeconds = (int)processedSeconds, TotalDurationSeconds = (int)Math.Ceiling(segment.DurationSeconds) });
        }

        private static int CalculateOverallNormalizationPercent(double completedDurationSeconds, double currentBlockSeconds, double totalDurationSeconds)
        {
            if (totalDurationSeconds <= 0) return 0;
            return (int)Math.Clamp(Math.Floor((completedDurationSeconds + currentBlockSeconds) * 100 / totalDurationSeconds), 0, 100);
        }

        private static string EscapeFilterPath(string path)
        {
            return path.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'");
        }

        private static string EscapeConcatPath(string path)
        {
            return path.Replace("'", "'\\''").Replace("\\", "/");
        }

        private static string FormatSeconds(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static async Task<string> CalculateSha256Async(string filePath, CancellationToken cancellationToken)
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var hash = await SHA256.HashDataAsync(stream, cancellationToken);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private sealed class VideoAssemblySegment
        {
            public VideoAssemblyBlock Block { get; set; }
            public string SourcePath { get; set; }
            public string BackgroundPath { get; set; }
            public string BackgroundAudioPath { get; set; }
            public List<string> OverlayImagePaths { get; set; } = new List<string>();
            public HashSet<int> FullScreenOpaqueImages { get; set; } = new HashSet<int>();
            public bool BackgroundIsImage { get; set; }
            public bool LoopSourceVideo { get; set; }
            public string NormalizedPath { get; set; }
            public string SubtitlePath { get; set; }
            public long SourceSizeBytes { get; set; }
            public double DurationSeconds { get; set; }
            public MediaInspectionResult Inspection { get; set; }
            public int FrameWidth { get; set; } = 1920;
            public int FrameHeight { get; set; } = 1080;
        }
    }
}