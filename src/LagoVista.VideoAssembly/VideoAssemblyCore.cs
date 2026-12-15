using LagoVista.VideoAssembly.Contracts;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.VideoAssembly
{
    public interface IVideoAssemblyService
    {
        Task<VideoAssemblyResult> AssembleAsync(VideoAssemblyRequest request, IProgress<VideoAssemblyProgress> progress, CancellationToken cancellationToken = default);
    }

    public sealed class VideoAssemblyOptions
    {
        public string FfmpegPath { get; set; } = "ffmpeg";
        public string FfprobePath { get; set; } = "ffprobe";
        public string WorkspaceRoot { get; set; }
        public bool PreserveFailedWorkspace { get; set; }
        public int HttpTimeoutMinutes { get; set; } = 15;
        public int CallbackTimeoutSeconds { get; set; } = 30;
        public string CallbackBaseUrl { get; set; }
        public int CallbackMaxAttempts { get; set; } = 3;
        public int CallbackRetryDelaySeconds { get; set; } = 2;
        public string FontFamily { get; set; } = "Manrope";
        public string FontDirectory { get; set; }
        public int TusChunkSizeBytes { get; set; } = 16777216;
    }

    public sealed class VideoAssemblyProgress
    {
        public VideoAssemblyBlockMilestone BlockMilestone { get; set; }
        public VideoAssemblyStage Stage { get; set; }
        public int? PercentComplete { get; set; }
        public string Message { get; set; }
        public string FailureCode { get; set; }
        public string FailurePhase { get; set; }
        public long? BytesCompleted { get; set; }
        public string OrganizationId { get; set; }
        public long? BytesTotal { get; set; }
        public int? ProcessedDurationSeconds { get; set; }
        public int? TotalDurationSeconds { get; set; }
    }

    public sealed class VideoAssemblyRequestValidator
    {
        public IReadOnlyList<string> Validate(VideoAssemblyRequest request) => VideoAssemblyRequestValidation.Validate(request);
    }
}
