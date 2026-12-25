using LagoVista.VideoAssembly.Contracts;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.VideoAssembly
{
    public sealed class VideoAssemblyCallbackReporter : IProgress<VideoAssemblyProgress>
    {
        private readonly object _syncRoot = new object();
        private readonly VideoAssemblyRequest _request;
        private readonly VideoProcessorCallbackClient _callbackClient;
        private readonly VideoProcessorNotificationPublisher _notificationPublisher;
        private readonly CancellationToken _cancellationToken;
        private Task _pendingCallback = Task.CompletedTask;
        private Task _pendingNotification = Task.CompletedTask;
        private VideoAssemblyStage? _lastReportedStage;
        private int _lastCallbackProgressBucket = -1;
        private string _lastNormalizationBlock;
        private int _lastNormalizationBucket = -1;
        private long _sequence;

        public VideoAssemblyCallbackReporter(VideoAssemblyRequest request, VideoProcessorCallbackClient callbackClient, VideoProcessorNotificationPublisher notificationPublisher, CancellationToken cancellationToken)
        {
            _request = request ?? throw new ArgumentNullException(nameof(request));
            _callbackClient = callbackClient ?? throw new ArgumentNullException(nameof(callbackClient));
            _notificationPublisher = notificationPublisher ?? throw new ArgumentNullException(nameof(notificationPublisher));
            _cancellationToken = cancellationToken;
        }

        public void Report(VideoAssemblyProgress progress)
        {
            if (progress == null) return;
            WriteProgress(progress);

            lock (_syncRoot)
            {
                if (progress.BlockMilestone == null && progress.Stage == VideoAssemblyStage.NormalizingMedia)
                {
                    // One live notification per 5% milestone per block (plus 100%).
                    var block = progress.Message?.Split(new[] { " - " }, StringSplitOptions.None)[0] ?? String.Empty;
                    var percent = Math.Clamp(progress.PercentComplete.GetValueOrDefault(), 0, 100);
                    var bucket = percent / 5;
                    if (block == _lastNormalizationBlock && bucket <= _lastNormalizationBucket) return;
                    _lastNormalizationBlock = block;
                    _lastNormalizationBucket = bucket;
                }

                var notificationProgress = new VideoProcessorLiveProgress
                {
                    JobType = VideoProcessorJobType.VideoAssembly,
                    RequestId = _request.RequestId,
                    AttemptId = _request.AttemptId,
                    ProductionId = _request.ProductionId,
                    MediaResourceId = ResolveMediaResourceId(),
                    Stage = progress.Stage.ToString(),
                    PercentComplete = progress.PercentComplete,
                    Message = progress.Message,
                    BytesCompleted = progress.BytesCompleted,
                    BytesTotal = progress.BytesTotal,
                    TimestampUtc = DateTime.UtcNow.ToString("O")
                };

                _pendingNotification = _pendingNotification.ContinueWith(_ => _notificationPublisher.TryPublishAsync(_request.OrganizationId, progress.Message, notificationProgress, _cancellationToken), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();

                if (_request.ExecutionOptions?.SendCallbacks != true) return;

                var stageChanged = _lastReportedStage != progress.Stage;
                var uploadProgress = progress.BytesTotal.GetValueOrDefault() > 0 && progress.PercentComplete.HasValue;
                var progressBucket = uploadProgress ? Math.Clamp(progress.PercentComplete.Value, 0, 100) / 10 : -1;
                if (progress.BlockMilestone == null && !stageChanged && (!uploadProgress || progressBucket <= _lastCallbackProgressBucket)) return;

                _lastReportedStage = progress.Stage;
                _lastCallbackProgressBucket = progressBucket;
                var callback = CreateCallback(VideoAssemblyCallbackType.Progress, progress.Stage, progress.Message);
                callback.BlockMilestone = progress.BlockMilestone;
                callback.PercentComplete = progress.PercentComplete;
                callback.FailureCode = progress.FailureCode;
                callback.FailurePhase = progress.FailurePhase;
                callback.BytesCompleted = progress.BytesCompleted;
                callback.BytesTotal = progress.BytesTotal;
                _pendingCallback = _pendingCallback.ContinueWith(_ => SendSafelyAsync(callback, _cancellationToken, false), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            }
        }

        private string ResolveMediaResourceId()
        {
            return _request.ExecutionOptions?.Operation == VideoAssemblyOperation.Publish
                ? _request.VimeoUpload?.MediaResourceId
                : _request.VideoDestination?.MediaResourceId;
        }

        public Task SendStartedAsync()
        {
            return SendSafelyAsync(CreateCallback(VideoAssemblyCallbackType.Started, VideoAssemblyStage.Queued, "Video assembly worker started."), _cancellationToken, true);
        }

        public async Task SendCompletedAsync(VideoAssemblyResult result)
        {
            await FlushAsync();
            var callback = CreateCallback(VideoAssemblyCallbackType.Completed, VideoAssemblyStage.Completed, "Video assembly completed.");
            callback.PercentComplete = 100;
            callback.Outputs = result?.Outputs ?? new System.Collections.Generic.List<VideoProcessorOutputArtifact>();
            await SendSafelyAsync(callback, _cancellationToken, true);
        }

        public async Task SendFailedAsync(VideoAssemblyFailure failure, VideoAssemblyStage stage = VideoAssemblyStage.Failed)
        {
            await FlushAsync();
            var callback = CreateCallback(VideoAssemblyCallbackType.Failed, stage, "Video assembly failed.");
            callback.ErrorMessage = failure?.Message ?? "Video assembly failed.";
            callback.FailureCode = failure?.Code ?? "VIDEO_ASSEMBLY_WORKER_FAILED";
            callback.FailurePhase = failure?.Phase ?? "worker_execution";
            await SendSafelyAsync(callback, CancellationToken.None, true);
        }

        public Task FlushAsync()
        {
            lock (_syncRoot) return Task.WhenAll(_pendingCallback, _pendingNotification);
        }

        private VideoProcessorJobCallback CreateCallback(VideoAssemblyCallbackType type, VideoAssemblyStage stage, string message)
        {
            return new VideoProcessorJobCallback
            {
                Version = _request.Version,
                EngineeringOperationId = _request.EngineeringOperationId,
                WorkerStartedUtc = _request.WorkerStartedUtc,
                ProcessorVersion = _request.ProcessorVersion,
                WorkerInstance = _request.WorkerInstance,
                JobType = VideoProcessorJobType.VideoAssembly,
                RequestId = _request.RequestId,
                AttemptId = _request.AttemptId,
                ProductionId = _request.ProductionId,
                MediaResourceId = ResolveMediaResourceId(),
                Sequence = Interlocked.Increment(ref _sequence),
                Type = type,
                Stage = stage.ToString(),
                Message = message,
                TimestampUtc = DateTime.UtcNow.ToString("O")
            };
        }

        private async Task SendSafelyAsync(VideoProcessorJobCallback callback, CancellationToken cancellationToken, bool required)
        {
            try
            {
                await _callbackClient.SendAsync(_request.Callback, callback, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (required) throw;
            }
            catch (Exception ex)
            {
                var failure = VideoAssemblyFailureNormalizer.Normalize("reporting_callback", ex);
                Console.Error.WriteLine(VideoAssemblyFailureNormalizer.Format(failure, _request.EngineeringOperationId, _request.RequestId, _request.AttemptId));
                if (required) throw new InvalidOperationException(VideoAssemblyFailureNormalizer.Format(failure, _request.EngineeringOperationId, _request.RequestId, _request.AttemptId));
            }
        }

        private static void WriteProgress(VideoAssemblyProgress progress)
        {
            var percent = progress.PercentComplete.HasValue ? $" {progress.PercentComplete.Value}%" : String.Empty;
            var bytes = progress.BytesCompleted.HasValue ? $" {progress.BytesCompleted.Value}/{progress.BytesTotal?.ToString() ?? "?"} bytes" : String.Empty;
            Console.WriteLine($"[{progress.Stage}]{percent}{bytes} {progress.Message}");
        }
    }

    public sealed class VideoProcessorLiveProgress
    {
        public VideoProcessorJobType JobType { get; set; }
        public string RequestId { get; set; }
        public string AttemptId { get; set; }
        public string ProductionId { get; set; }
        public string MediaResourceId { get; set; }
        public string Stage { get; set; }
        public int? PercentComplete { get; set; }
        public string Message { get; set; }
        public long? BytesCompleted { get; set; }
        public long? BytesTotal { get; set; }
        public string TimestampUtc { get; set; }
    }
}
