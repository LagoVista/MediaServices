using System;
using System.Text.RegularExpressions;

namespace LagoVista.VideoAssembly
{
    public sealed class VideoAssemblyFailure
    {
        public string Code { get; set; }
        public string Phase { get; set; }
        public string Message { get; set; }
    }

    public sealed class VideoAssemblyPhaseException : Exception
    {
        public VideoAssemblyFailure Failure { get; }

        public VideoAssemblyPhaseException(VideoAssemblyFailure failure, Exception innerException)
            : base(failure?.Message ?? "Video assembly failed.", innerException) => Failure = failure;
    }

    /// <summary>Maps implementation exceptions to stable, searchable worker diagnostics.</summary>
    public static class VideoAssemblyFailureNormalizer
    {
        public static VideoAssemblyFailure Normalize(string phase, Exception exception)
        {
            phase = String.IsNullOrWhiteSpace(phase) ? "worker_execution" : phase.Trim().ToLowerInvariant();
            if (exception is VideoAssemblyPhaseException phaseException && phaseException.Failure != null)
                return phaseException.Failure;

            var code = phase switch
            {
                "loading_assembly_request" => "VIDEO_ASSEMBLY_REQUEST_LOAD_FAILED",
                "validating_assembly_request" => "VIDEO_ASSEMBLY_REQUEST_INVALID",
                "adding_new_block" => "VIDEO_BLOCK_ADD_FAILED",
                "rendering_block" => "VIDEO_BLOCK_RENDER_FAILED",
                "assembling_video" => "VIDEO_OUTPUT_ASSEMBLY_FAILED",
                "mixing_background_audio" => "VIDEO_BACKGROUND_AUDIO_FAILED",
                "generating_thumbnail" => "VIDEO_THUMBNAIL_FAILED",
                "uploading_video" => "VIDEO_OUTPUT_UPLOAD_FAILED",
                "publishing_video" => "VIDEO_PROVIDER_PUBLISH_FAILED",
                "loading_remote_configuration" => "VIDEO_WORKER_CONFIGURATION_LOAD_FAILED",
                "validating_storage_configuration" => "VIDEO_WORKER_STORAGE_CONFIGURATION_INVALID",
                "reporting_callback" => "VIDEO_CALLBACK_DELIVERY_FAILED",
                "worker_cancelled" => "VIDEO_WORKER_CANCELLED",
                _ => "VIDEO_ASSEMBLY_WORKER_FAILED"
            };

            var message = exception?.Message ?? "An unknown video assembly failure occurred.";
            message = Regex.Replace(message, @"(?i)(https?://[^\s\?]+)\?[^\s]+", "$1?[redacted]");
            message = Regex.Replace(message, @"(?i)Bearer\s+[^\s,;]+", "Bearer [redacted]");
            if (message.Length > 1200) message = message.Substring(0, 1200);
            return new VideoAssemblyFailure { Code = code, Phase = phase, Message = message };
        }

        public static string Format(VideoAssemblyFailure failure, string operationId = null, string requestId = null, string attemptId = null)
        {
            if (failure == null) return "VIDEO_ASSEMBLY_FAILURE phase=worker_execution code=VIDEO_ASSEMBLY_WORKER_FAILED";
            return $"VIDEO_ASSEMBLY_FAILURE phase={failure.Phase} code={failure.Code} operationId={SafeId(operationId)} requestId={SafeId(requestId)} attemptId={SafeId(attemptId)} message={failure.Message}";
        }

        private static string SafeId(string value) => String.IsNullOrWhiteSpace(value) ? "unknown" : value.Replace(" ", "_");
    }
}
