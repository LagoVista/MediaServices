using LagoVista.VideoAssembly.Contracts;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace LagoVista.VideoAssembly
{
    internal static class VideoAssemblyRequestValidation
    {
        private static readonly Regex ColorExpression = new Regex("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

        public static IReadOnlyList<string> Validate(VideoAssemblyRequest request)
        {
            var errors = new List<string>();
            if (request == null)
            {
                errors.Add("The video assembly request is required.");
                return errors;
            }

            if (!String.Equals(request.Version, VideoAssemblyContractVersions.Current, StringComparison.Ordinal)) errors.Add($"Unsupported contract version '{request.Version}'.");
            if (String.IsNullOrWhiteSpace(request.RequestId)) errors.Add("RequestId is required.");
            if (String.IsNullOrWhiteSpace(request.AttemptId)) errors.Add("AttemptId is required.");
            if (String.IsNullOrWhiteSpace(request.ProductionId)) errors.Add("ProductionId is required.");

            if (request.Limits == null) errors.Add("Limits are required.");
            else ValidateLimits(request.Limits, errors);

            var executionOptions = request.ExecutionOptions ?? new VideoAssemblyExecutionOptions();

            if (executionOptions.Operation == VideoAssemblyOperation.Assemble)
            {
                if (request.OutputWidth <= 0) errors.Add($"OutputWidth value {request.OutputWidth} must be greater than zero.");
                if (request.OutputHeight <= 0) errors.Add($"OutputHeight value {request.OutputHeight} must be greater than zero.");
                if (request.Blocks == null || request.Blocks.Count == 0) errors.Add("At least one video assembly block is required for an assemble operation.");
                else
                {
                    if (request.Limits != null && request.Blocks.Count > request.Limits.MaxBlocks) errors.Add($"The request contains {request.Blocks.Count} blocks, exceeding the limit of {request.Limits.MaxBlocks}.");
                    for (var index = 0; index < request.Blocks.Count; index++)
                        ValidateBlock(request.Blocks[index], index, request.Limits, request.OutputWidth, request.OutputHeight, errors);
                }

                if (executionOptions.UploadToObjectStorage) ValidateObjectStorageDestination(request.VideoDestination, errors);
                if (executionOptions.GenerateThumbnail) ValidateThumbnail(request.Thumbnail, errors);
            }
            else if (executionOptions.Operation == VideoAssemblyOperation.Publish)
            {
                if (request.PublishedVideoSource == null)
                {
                    errors.Add("PublishedVideoSource is required for a publish operation.");
                }
                else
                {
                    ValidateUrl(errors, request.PublishedVideoSource.Url, "PublishedVideoSource.Url");
                    if (String.IsNullOrWhiteSpace(request.PublishedVideoSource.FileName)) errors.Add("PublishedVideoSource.FileName is required for a publish operation.");
                    if (String.IsNullOrWhiteSpace(request.PublishedVideoSource.ContentType)) errors.Add("PublishedVideoSource.ContentType is required for a publish operation.");
                }

                if (!executionOptions.UploadToVimeo) errors.Add("UploadToVimeo must be enabled for a publish operation.");
                if (executionOptions.UploadToObjectStorage) errors.Add("UploadToObjectStorage must be disabled for a publish operation.");
                if (executionOptions.GenerateThumbnail) errors.Add("GenerateThumbnail must be disabled for a publish operation.");
            }
            else
            {
                errors.Add($"Unsupported video assembly operation '{executionOptions.Operation}'.");
            }

            if (executionOptions.UploadToVimeo)
            {
                if (request.VimeoUpload == null)
                {
                    errors.Add("VimeoUpload is required when UploadToVimeo is enabled.");
                }
                else if (String.IsNullOrWhiteSpace(request.VimeoUpload.MediaResourceId))
                {
                    errors.Add("VimeoUpload.MediaResourceId is required when UploadToVimeo is enabled.");
                }
                else if (!String.IsNullOrWhiteSpace(request.VimeoUpload.UploadUrl))
                {
                    ValidateUrl(errors, request.VimeoUpload.SessionRequestUrl, "VimeoUpload.SessionRequestUrl");
                }
                else
                {
                    ValidatePath(errors, request.VimeoUpload.SessionRequestUrl, "VimeoUpload.SessionRequestUrl");
                    if (String.IsNullOrWhiteSpace(request.VimeoUpload.SessionAccessToken)) errors.Add("VimeoUpload.SessionAccessToken is required when VimeoUpload.UploadUrl is not supplied.");
                }
            }

            if (executionOptions.SendCallbacks)
            {
                if (request.Callback == null) errors.Add("Callback is required when SendCallbacks is enabled.");
                else
                {
                    if (String.IsNullOrWhiteSpace(request.Callback.Url) && String.IsNullOrWhiteSpace(request.Callback.Path)) errors.Add("Callback.Url or Callback.Path is required when SendCallbacks is enabled.");
                    if (!String.IsNullOrWhiteSpace(request.Callback.Url)) ValidateUrl(errors, request.Callback.Url, "Callback.Url");
                    if (!String.IsNullOrWhiteSpace(request.Callback.Path) && !request.Callback.Path.StartsWith("/", StringComparison.Ordinal)) errors.Add("Callback.Path must begin with '/'.");
                    if (String.IsNullOrWhiteSpace(request.Callback.AccessToken)) errors.Add("Callback.AccessToken is required when SendCallbacks is enabled.");
                }
            }

            return errors;
        }

        private static void ValidateBlock(VideoAssemblyBlock block, int index, VideoAssemblyLimits limits, int outputWidth, int outputHeight, List<string> errors)
        {
            var prefix = $"Blocks[{index}]";
            if (block == null)
            {
                errors.Add($"{prefix} is required.");
                return;
            }

            if (String.IsNullOrWhiteSpace(block.Key)) errors.Add($"{prefix}.Key is required.");
            if (block.Source == null) errors.Add($"{prefix}.Source is required.");
            else ValidateUrl(errors, block.Source.Url, $"{prefix}.Source.Url");

            if (block.Type == VideoAssemblyBlockType.Image && (!block.DurationSeconds.HasValue || block.DurationSeconds.Value <= 0)) errors.Add($"{prefix}.DurationSeconds value {block.DurationSeconds} must be greater than zero for image blocks.");
            //if (block.Type == VideoAssemblyBlockType.Video && block.DurationSeconds.HasValue) errors.Add($"{prefix}.DurationSeconds must be omitted for video blocks.");
            if (block.FadeInSeconds < 0) errors.Add($"{prefix}.FadeInSeconds value {block.FadeInSeconds} must be greater than or equal to zero.");
            if (block.FadeOutSeconds < 0) errors.Add($"{prefix}.FadeOutSeconds value {block.FadeOutSeconds} must be greater than or equal to zero.");

            var labels = block.Labels ?? new List<VideoAssemblyTextLabel>();
            if (limits != null && labels.Count > limits.MaxLabelsPerBlock) errors.Add($"{prefix} contains {labels.Count} labels, exceeding the limit of {limits.MaxLabelsPerBlock}.");
            for (var labelIndex = 0; labelIndex < labels.Count; labelIndex++) ValidateLabel(labels[labelIndex], prefix, labelIndex, outputWidth, outputHeight, errors);
        }

        private static void ValidateLabel(VideoAssemblyTextLabel label, string blockPrefix, int index, int outputWidth, int outputHeight, List<string> errors)
        {
            var prefix = $"{blockPrefix}.Labels[{index}]";
            if (label == null)
            {
                errors.Add($"{prefix} is required.");
                return;
            }

            if (String.IsNullOrWhiteSpace(label.Text)) errors.Add($"{prefix}.Text is required.");
            if (label.X < 0 || label.X >= outputWidth) errors.Add($"{prefix}.X value {label.X} must be between 0 and {outputWidth - 1}.");
            if (label.Y < 0 || label.Y >= outputHeight) errors.Add($"{prefix}.Y value {label.Y} must be between 0 and {outputHeight - 1}.");
            if (label.FontSize < 8 || label.FontSize > 240) errors.Add($"{prefix}.FontSize value {label.FontSize} must be between 8 and 240.");
            if (!ColorExpression.IsMatch(label.Color ?? String.Empty)) errors.Add($"{prefix}.Color value '{label.Color}' must use #RRGGBB format.");
            if (label.MaxWidth.HasValue && label.MaxWidth.Value <= 0) errors.Add($"{prefix}.MaxWidth value {label.MaxWidth} must be greater than zero when supplied.");
            if (label.DelaySeconds < 0) errors.Add($"{prefix}.DelaySeconds value {label.DelaySeconds} must be greater than or equal to zero.");
            if (label.VisibleDurationSeconds.HasValue && label.VisibleDurationSeconds.Value <= 0) errors.Add($"{prefix}.VisibleDurationSeconds value {label.VisibleDurationSeconds} must be greater than zero when supplied.");
            if (label.FadeInSeconds < 0) errors.Add($"{prefix}.FadeInSeconds value {label.FadeInSeconds} must be greater than or equal to zero.");
            if (label.FadeOutSeconds < 0) errors.Add($"{prefix}.FadeOutSeconds value {label.FadeOutSeconds} must be greater than or equal to zero.");
        }

        private static void ValidateObjectStorageDestination(VideoMediaImportDestination destination, List<string> errors)
        {
            if (destination == null)
            {
                errors.Add("VideoDestination is required when UploadToObjectStorage is enabled.");
                return;
            }

            if (String.IsNullOrWhiteSpace(destination.MediaResourceId)) errors.Add("VideoDestination.MediaResourceId is required.");
            ValidateUrl(errors, destination.UploadUrl, "VideoDestination.UploadUrl");
            if (String.IsNullOrWhiteSpace(destination.StorageReferenceName)) errors.Add("VideoDestination.StorageReferenceName is required.");
            if (String.IsNullOrWhiteSpace(destination.FileName)) errors.Add("VideoDestination.FileName is required.");
            if (String.IsNullOrWhiteSpace(destination.ContentType)) errors.Add("VideoDestination.ContentType is required.");
        }

        private static void ValidateThumbnail(VideoMediaImportThumbnail thumbnail, List<string> errors)
        {
            if (thumbnail == null)
            {
                errors.Add("Thumbnail is required when GenerateThumbnail is enabled.");
                return;
            }

            if (!thumbnail.Enabled)
            {
                errors.Add("Thumbnail.Enabled must be true when GenerateThumbnail is enabled.");
                return;
            }

            if (thumbnail.TimeSeconds.HasValue && thumbnail.TimeSeconds.Value < 0) errors.Add("Thumbnail.TimeSeconds cannot be negative.");

            if (thumbnail.Destination == null)
            {
                errors.Add("Thumbnail.Destination is required when GenerateThumbnail is enabled.");
                return;
            }

            if (String.IsNullOrWhiteSpace(thumbnail.Destination.MediaResourceId)) errors.Add("Thumbnail.Destination.MediaResourceId is required.");
            ValidateUrl(errors, thumbnail.Destination.UploadUrl, "Thumbnail.Destination.UploadUrl");
            if (String.IsNullOrWhiteSpace(thumbnail.Destination.StorageReferenceName)) errors.Add("Thumbnail.Destination.StorageReferenceName is required.");
            if (String.IsNullOrWhiteSpace(thumbnail.Destination.FileName)) errors.Add("Thumbnail.Destination.FileName is required.");
            if (String.IsNullOrWhiteSpace(thumbnail.Destination.ContentType)) errors.Add("Thumbnail.Destination.ContentType is required.");
        }

        private static void ValidateLimits(VideoAssemblyLimits limits, List<string> errors)
        {
            if (limits.MaxSourceFileBytes <= 0) errors.Add("Limits.MaxSourceFileBytes must be greater than zero.");
            if (limits.MaxTotalInputBytes <= 0) errors.Add("Limits.MaxTotalInputBytes must be greater than zero.");
            if (limits.MaxOutputFileBytes <= 0) errors.Add("Limits.MaxOutputFileBytes must be greater than zero.");
            if (limits.MaxOutputDurationSeconds <= 0) errors.Add("Limits.MaxOutputDurationSeconds must be greater than zero.");
            if (limits.MaxExecutionMinutes <= 0) errors.Add("Limits.MaxExecutionMinutes must be greater than zero.");
            if (limits.MaxBlocks <= 0) errors.Add("Limits.MaxBlocks must be greater than zero.");
            if (limits.MaxLabelsPerBlock <= 0) errors.Add("Limits.MaxLabelsPerBlock must be greater than zero.");
        }

        private static void ValidateUrl(List<string> errors, string value, string name)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) 
                errors.Add($"{name} must be an absolute HTTP or HTTPS URL. but was [{value}]");
        }

        private static void ValidatePath(List<string> errors, string value, string name)
        {
            if (String.IsNullOrWhiteSpace(value))
            {
                errors.Add($"{name} is required but was empty.");
                return;
            }

            if (!value.StartsWith("/", StringComparison.Ordinal))
            {
                errors.Add($"{name} must begin with '/' but was [{value}]");
            }

            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                errors.Add($"{name} must be a relative path but was [{value}]");
            }
        }
    }
}
