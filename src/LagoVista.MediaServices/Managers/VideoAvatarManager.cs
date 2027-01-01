using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Managers;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.PlatformSupport;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using LagoVista.MediaServices.Services;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Managers
{
    public class VideoAvatarManager : ManagerBase, IVideoAvatarManager
    {
        private readonly IVideoAvatarRepo _repo;
        private readonly IMediaServicesManager _mediaServicesManager;
        private readonly IHeyGenVideoService _heyGenVideoService;
        private readonly INotificationPublisher _notificationPublisher;
        private readonly ILogger _adminLogger;
        private readonly IBillingEventRecorder _billingEventRecorder;
        private readonly IServiceScopeFactory _scopeFactory;
        private static readonly TimeSpan ProviderStatusPollInterval = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan ProviderStatusPollTimeout = TimeSpan.FromMinutes(5);

        public VideoAvatarManager(IVideoAvatarRepo repo, IMediaServicesManager mediaServicesManager, IBillingEventRecorder billingEventRecorder,
                                  IHeyGenVideoService heyGenVideoService, ICoreAppServices coreAppServices, IServiceScopeFactory scopeFactory) : base(coreAppServices)
        {
            _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
            _repo = repo ?? throw new NullReferenceException(nameof(repo));
            _mediaServicesManager = mediaServicesManager ?? throw new NullReferenceException(nameof(mediaServicesManager));
            _heyGenVideoService = heyGenVideoService ?? throw new NullReferenceException(nameof(heyGenVideoService));
            _adminLogger = coreAppServices?.Logger ?? throw new ArgumentNullException(nameof(coreAppServices.Logger));
            _notificationPublisher = coreAppServices?.NotificationPublisher ?? throw new ArgumentNullException(nameof(coreAppServices.NotificationPublisher));
            _billingEventRecorder = billingEventRecorder ?? throw new NullReferenceException(nameof(billingEventRecorder));

        }

        public async Task<InvokeResult<VideoAvatar>> AddVideoAvatarAsync(VideoAvatar avatar, EntityHeader org, EntityHeader user)
        {
            if (avatar == null)
            {
                return InvokeResult<VideoAvatar>.FromError("Video avatar is required.");
            }

            NormalizeVideoAvatar(avatar);
            ReconcileLooks(avatar);

            var voiceValidation = ValidateVoices(avatar);
            if (!voiceValidation.Successful)
            {
                return voiceValidation.ToInvokeResult<VideoAvatar>();
            }

            ValidationCheck(avatar, Actions.Create);
            await AuthorizeAsync(avatar, AuthorizeResult.AuthorizeActions.Create, user, org);

            await _repo.AddVideoAvatarAsync(avatar);

            return InvokeResult<VideoAvatar>.Create(avatar);
        }

        public async Task<InvokeResult<VideoAvatar>> UpdateVideoAvatarAsync(VideoAvatar avatar, EntityHeader org, EntityHeader user)
        {
            if (avatar == null)
            {
                return InvokeResult<VideoAvatar>.FromError("Video avatar is required.");
            }

            if (String.IsNullOrWhiteSpace(avatar.Id))
            {
                return InvokeResult<VideoAvatar>.FromError("Video avatar ID is required.");
            }

            var currentAvatar = await _repo.GetVideoAvatarAsync(avatar.Id);
            avatar.Looks = currentAvatar?.Looks ?? avatar.Looks;

            NormalizeVideoAvatar(avatar);
            ReconcileLooks(avatar);

            var voiceValidation = ValidateVoices(avatar);
            if (!voiceValidation.Successful)
            {
                return voiceValidation.ToInvokeResult<VideoAvatar>();
            }

            ValidationCheck(avatar, Actions.Update);
            await AuthorizeAsync(avatar, AuthorizeResult.AuthorizeActions.Update, user, org);

            var updatedAvatar = await _repo.UpdateVideoAvatarAsync(avatar);

            QueueProviderAvatarReconciliation(updatedAvatar.Id, org, user);

            return InvokeResult<VideoAvatar>.Create(updatedAvatar);
        }

        public async Task<InvokeResult> DeleteVideoAvatarAsync(string id, EntityHeader org, EntityHeader user)
        {
            var avatar = await _repo.GetVideoAvatarAsync(id);

            await AuthorizeAsync(avatar, AuthorizeResult.AuthorizeActions.Delete, user, org);
            await ConfirmNoDepenenciesAsync(avatar);

            await _repo.DeleteVideoAvatarAsync(id);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult<VideoAvatar>> DeleteFailedVideoAvatarLookAsync(string id, string lookId, EntityHeader org, EntityHeader user)
        {
            if (String.IsNullOrWhiteSpace(id))
            {
                return InvokeResult<VideoAvatar>.FromError("Video avatar ID is required.");
            }

            if (String.IsNullOrWhiteSpace(lookId))
            {
                return InvokeResult<VideoAvatar>.FromError("Video avatar look ID is required.");
            }

            var avatar = await _repo.GetVideoAvatarAsync(id);
            if (avatar == null)
            {
                return InvokeResult<VideoAvatar>.FromError($"Could not find video avatar '{id}'.");
            }

            await AuthorizeAsync(avatar, AuthorizeResult.AuthorizeActions.Update, user, org);

            NormalizeVideoAvatar(avatar);

            var look = avatar.Looks?.FirstOrDefault(candidate => candidate != null && String.Equals(candidate.Id, lookId, StringComparison.OrdinalIgnoreCase));
            if (look == null)
            {
                return InvokeResult<VideoAvatar>.FromError($"Could not find video avatar look '{lookId}'.");
            }

            if (!IsLookStatus(look, VideoAvatarStatus.Failed))
            {
                return InvokeResult<VideoAvatar>.FromError("Only failed video avatar looks can be permanently removed.");
            }

            var sourceMediaResourceId = look.SourceMediaResource?.Id;

            if (look.IsPrimary || (!String.IsNullOrWhiteSpace(sourceMediaResourceId) && String.Equals(avatar.PrimaryLookResource?.Id, sourceMediaResourceId, StringComparison.OrdinalIgnoreCase)))
            {
                avatar.PrimaryLookResource = null;
            }

            if (avatar.AlternateLookResources != null && !String.IsNullOrWhiteSpace(sourceMediaResourceId))
            {
                avatar.AlternateLookResources.RemoveAll(resource => resource != null && String.Equals(resource.Id, sourceMediaResourceId, StringComparison.OrdinalIgnoreCase));
            }

            avatar.Looks.RemoveAll(candidate => candidate != null && String.Equals(candidate.Id, lookId, StringComparison.OrdinalIgnoreCase));

            if (!String.IsNullOrWhiteSpace(look.ProviderAssetId) && String.Equals(avatar.ProviderAssetId, look.ProviderAssetId, StringComparison.OrdinalIgnoreCase))
            {
                avatar.ProviderAssetId = null;
            }

            if (!String.IsNullOrWhiteSpace(look.ProviderAvatarId) && String.Equals(avatar.ProviderAvatarId, look.ProviderAvatarId, StringComparison.OrdinalIgnoreCase))
            {
                avatar.ProviderAvatarId = null;
                avatar.ProviderAvatarStatus = null;
            }

            UpdateAggregateStatus(avatar);
            avatar.LastUpdatedBy = user;
            avatar.LastUpdatedDate = UtcTimestamp.Now;

            var updatedAvatar = await _repo.UpdateVideoAvatarProviderLifecycleAsync(avatar);
            await PublishAvatarUpdatedAsync(updatedAvatar);

            _adminLogger.Trace($"{this.Tag()} [FAILED LOOK REMOVED] AvatarId={updatedAvatar.Id}, LookId={lookId}, SourceMediaResourceId={sourceMediaResourceId}, ProviderAvatarId={look.ProviderAvatarId}, ProviderAvatarGroupId={updatedAvatar.ProviderAvatarGroupId}");

            return InvokeResult<VideoAvatar>.Create(updatedAvatar);
        }

        public async Task<VideoAvatar> GetVideoAvatarAsync(string id, EntityHeader org, EntityHeader user)
        {
            var avatar = await _repo.GetVideoAvatarAsync(id);
            await AuthorizeAsync(avatar, AuthorizeResult.AuthorizeActions.Read, user, org);
            return avatar;
        }

        public async Task<ListResponse<VideoAvatarSummary>> GetVideoAvatarsForOrgAsync(EntityHeader org, EntityHeader user, ListRequest listRequest)
        {
            await AuthorizeOrgAccessAsync(user, org.Id, typeof(VideoAvatar));
            return await _repo.GetVideoAvatarSummariesForOrgAsync(org.Id, listRequest);
        }

        public async Task<InvokeResult<VideoAvatar>> EnsureProviderAvatarAsync(string id, EntityHeader org, EntityHeader user)
        {
            if (String.IsNullOrWhiteSpace(id))
            {
                return InvokeResult<VideoAvatar>.FromError("Video avatar ID is required.");
            }

            var lockToken = Guid.NewGuid().ToString("N");
            var lockAcquired = await _repo.AttemptAcquireProviderCreationLockAsync(id, lockToken);

            if (!lockAcquired)
            {
                return InvokeResult<VideoAvatar>.FromError("This video avatar is already being prepared.");
            }

            try
            {
                var avatar = await GetVideoAvatarAsync(id, org, user);

                NormalizeVideoAvatar(avatar);
                ReconcileLooks(avatar);

                var activeLooks = avatar.Looks
                    .Where(look => look != null && look.IsActive && !String.IsNullOrWhiteSpace(look.SourceMediaResource?.Id))
                    .OrderByDescending(look => look.IsPrimary)
                    .ThenBy(look => look.Name)
                    .ToList();

                if (activeLooks.Count == 0)
                {
                    return InvokeResult<VideoAvatar>.FromError("At least one active video avatar look is required.");
                }

                var shouldPoll = false;

                foreach (var sourceLook in activeLooks)
                {
                    var look = sourceLook;
                    var sourceMediaResource = await _mediaServicesManager.GetMediaResourceRecordAsync(look.SourceMediaResource.Id, org, user);

                    if (sourceMediaResource == null)
                    {
                        look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Failed);
                        look.ErrorMessage = $"Could not find the source Media Resource for avatar look '{look.Name ?? look.Id}'.";
                        look.LastStatusCheck = UtcTimestamp.Now;
                        continue;
                    }

                    var currentContentSha256 = sourceMediaResource.ContentSha256;
                    var sourceRevisionChanged = !String.IsNullOrWhiteSpace(look.SourceContentSha256) &&
                                                !String.Equals(look.SourceContentSha256, currentContentSha256, StringComparison.OrdinalIgnoreCase);
                    var failedLegacyLookRequiresRetry = IsLookStatus(look, VideoAvatarStatus.Failed) &&
                                                        String.IsNullOrWhiteSpace(look.SourceContentSha256);

                    if (sourceRevisionChanged || failedLegacyLookRequiresRetry)
                    {
                        _adminLogger.Trace($"{this.Tag()} [LOOK SOURCE CHANGED] AvatarId={avatar.Id}, LookId={look.Id}, PreviousContentSha256={look.SourceContentSha256}, CurrentContentSha256={currentContentSha256}, PreviousProviderAssetId={look.ProviderAssetId}, PreviousProviderAvatarId={look.ProviderAvatarId}");

                        look.ProviderAssetId = null;
                        look.ProviderAvatarId = null;
                        look.ProviderAvatarStatus = null;
                        look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Draft);
                        look.ErrorMessage = null;
                        look.LastStatusCheck = UtcTimestamp.Now;
                    }
                    else if (String.IsNullOrWhiteSpace(look.SourceContentSha256) && !String.IsNullOrWhiteSpace(look.ProviderAvatarId))
                    {
                        // Adopt the current revision for legacy successful looks without rebuilding them.
                        look.SourceContentSha256 = currentContentSha256;
                    }

                    if (!String.IsNullOrWhiteSpace(look.ProviderAvatarId))
                    {
                        if (!IsLookStatus(look, VideoAvatarStatus.Ready) && !IsLookStatus(look, VideoAvatarStatus.Failed))
                        {
                            shouldPoll = true;
                        }

                        continue;
                    }

                    var assetResult = await GetOrCreateProviderAssetIdAsync(look.SourceMediaResource.Id, org, user);
                    if (!assetResult.Successful)
                    {
                        look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Failed);
                        look.ErrorMessage = $"Could not upload avatar look '{look.Name ?? look.SourceMediaResource?.Text ?? look.Id}' to HeyGen. {assetResult.Errors.FirstOrDefault()?.Message ?? "The provider did not return an error message."}";
                        look.LastStatusCheck = UtcTimestamp.Now;
                        continue;
                    }

                    look.ProviderAssetId = assetResult.Result;
                    look.SourceContentSha256 = currentContentSha256;
                    look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Preparing);
                    look.ErrorMessage = null;
                    look.LastStatusCheck = UtcTimestamp.Now;

                    UpdateAggregateStatus(avatar);
                    avatar = await _repo.UpdateVideoAvatarProviderLifecycleAsync(avatar);
                    look = avatar.Looks.FirstOrDefault(item => String.Equals(item.Id, look.Id, StringComparison.OrdinalIgnoreCase));

                    if (look == null)
                    {
                        throw new InvalidOperationException($"Provider avatar look '{sourceLook.Id}' was not persisted for avatar '{avatar.Id}'.");
                    }

                    if (!look.IsPrimary && String.IsNullOrWhiteSpace(avatar.ProviderAvatarGroupId))
                    {
                        look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Failed);
                        look.ErrorMessage = "The primary HeyGen avatar look must create an avatar group before alternate looks can be created.";
                        look.LastStatusCheck = UtcTimestamp.Now;
                        continue;
                    }

                    var avatarRequest = new HeyGenPhotoAvatarRequest
                    {
                        Name = String.IsNullOrWhiteSpace(look.Name) ? avatar.Name : $"{avatar.Name} - {look.Name}",
                        AvatarGroupId = avatar.ProviderAvatarGroupId,
                        File = new HeyGenPhotoAvatarFile
                        {
                            AssetId = assetResult.Result
                        }
                    };

                    var createResult = await _heyGenVideoService.CreatePhotoAvatarAsync(avatarRequest);
                    if (!createResult.Successful)
                    {
                        look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Failed);
                        look.ErrorMessage = $"HeyGen uploaded avatar look '{look.Name ?? look.SourceMediaResource?.Text ?? look.Id}', but could not convert it into a photo-avatar look. {createResult.Errors.FirstOrDefault()?.Message ?? "The provider did not return an error message."}";
                        look.LastStatusCheck = UtcTimestamp.Now;
                        continue;
                    }

                    if (String.IsNullOrWhiteSpace(avatar.ProviderAvatarGroupId))
                    {
                        avatar.ProviderAvatarGroupId = createResult.Result.AvatarGroupId;
                    }
                    else if (!String.Equals(avatar.ProviderAvatarGroupId, createResult.Result.AvatarGroupId, StringComparison.OrdinalIgnoreCase))
                    {
                        look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Failed);
                        look.ErrorMessage = $"HeyGen returned unexpected avatar group '{createResult.Result.AvatarGroupId}'. Expected '{avatar.ProviderAvatarGroupId}'.";
                        look.LastStatusCheck = UtcTimestamp.Now;
                        continue;
                    }

                    look.BillingProductId = createResult.Result.BillingProductId;
                    look.ProviderAvatarId = createResult.Result.AvatarId;
                    look.ProviderAvatarStatus = createResult.Result.Status ?? VideoAvatar.Status_WaitingForProvider;
                    look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.WaitingForProvider);
                    look.ErrorMessage = null;
                    look.LastStatusCheck = UtcTimestamp.Now;
                    shouldPoll = true;
                }

                UpdateAggregateStatus(avatar);
                var currentAvatar = await _repo.UpdateVideoAvatarProviderLifecycleAsync(avatar);

                if (shouldPoll)
                {
                    QueueProviderAvatarStatusPolling(currentAvatar.Id, org, user);
                }

                await PublishAvatarUpdatedAsync(currentAvatar);

                return InvokeResult<VideoAvatar>.Create(currentAvatar);
            }
            finally
            {
                await _repo.ReleaseProviderCreationLockAsync(id, lockToken);
            }
        }

        private static VideoAvatarProviderState CreateProviderState(VideoAvatar avatar)
        {
            return new VideoAvatarProviderState
            {
                ProviderAssetId = avatar.ProviderAssetId,
                ProviderAvatarId = avatar.ProviderAvatarId,
                ProviderAvatarStatus = avatar.ProviderAvatarStatus,
                Status = avatar.Status,
                ErrorMessage = avatar.ErrorMessage,
                LastStatusCheck = avatar.LastStatusCheck
            };
        }

        private void QueueProviderAvatarReconciliation(string avatarId, EntityHeader org, EntityHeader user)
        {
            var queue = BackgroundServiceTaskQueueProvider.Instance;
            var reconciliationOrg = EntityHeader.Create(org.Id, org.Text);
            var reconciliationUser = EntityHeader.Create(user.Id, user.Text);

            if (queue == null)
            {
                _adminLogger.AddCustomEvent(LogLevel.Warning, this.Tag(), $"Background task queue is unavailable. Provider reconciliation was not queued for avatar '{avatarId}'.");
                return;
            }

            // Retain only the root-owned scope factory and the queued identity, not this request manager.
            var scopeFactory = _scopeFactory;
            var queued = queue.TryQueueBackgroundWorkItem(async cancellationToken =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                using var scope = scopeFactory.CreateScope();
                var manager = (VideoAvatarManager)scope.ServiceProvider.GetRequiredService<IVideoAvatarManager>();
                await manager.ReconcileProviderAvatarInBackgroundAsync(avatarId, reconciliationOrg, reconciliationUser, cancellationToken);
            });

            if (!queued)
            {
                _adminLogger.AddCustomEvent(LogLevel.Warning, this.Tag(), $"Provider reconciliation could not be queued for avatar '{avatarId}'.");
            }
        }

        private async Task ReconcileProviderAvatarInBackgroundAsync(string avatarId, EntityHeader org, EntityHeader user, CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var reconcileResult = await ReconcileProviderAvatarAsync(avatarId, org, user);

                if (!reconcileResult.Successful)
                {
                    var errorMessage = reconcileResult.Errors?.FirstOrDefault()?.Message ?? "Provider avatar reconciliation failed.";
                    _adminLogger.AddCustomEvent(LogLevel.Warning, this.Tag(), $"Provider reconciliation failed for avatar '{avatarId}'. {errorMessage}");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _adminLogger.AddException(this.Tag(), ex, new KeyValuePair<string, string>("AvatarId", avatarId));
            }
        }

        private void QueueProviderAvatarStatusPolling(string avatarId, EntityHeader org, EntityHeader user)
        {
            var queue = BackgroundServiceTaskQueueProvider.Instance;
            var pollingOrg = EntityHeader.Create(org.Id, org.Text);
            var pollingUser = EntityHeader.Create(user.Id, user.Text);

            if (queue == null)
            {
                _adminLogger.AddCustomEvent(LogLevel.Warning, this.Tag(), $"Background task queue is unavailable. Provider status polling was not queued for avatar '{avatarId}'.");
                return;
            }

            var scopeFactory = _scopeFactory;
            var queued = queue.TryQueueBackgroundWorkItem(async cancellationToken =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                using var scope = scopeFactory.CreateScope();
                var manager = (VideoAvatarManager)scope.ServiceProvider.GetRequiredService<IVideoAvatarManager>();
                await manager.PollProviderAvatarStatusAsync(avatarId, pollingOrg, pollingUser, cancellationToken);
            });

            if (!queued)
            {
                _adminLogger.AddCustomEvent(LogLevel.Warning, this.Tag(), $"Provider status polling could not be queued for avatar '{avatarId}'.");
            }
        }

        private static bool IsLookStatus(VideoAvatarLook look, VideoAvatarStatus status)
        {
            return String.Equals(look?.Status?.Key, status.ToString(), StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(look?.Status?.Id, status.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        private async Task PollProviderAvatarStatusAsync(string avatarId, EntityHeader org, EntityHeader user, CancellationToken cancellationToken)
        {
            var startedUtc = DateTime.UtcNow;
            var idx = 0;

            _adminLogger.Trace($"{this.Tag()} - Starting provider status polling for avatar '{avatarId}'.");

            try
            {
                while (DateTime.UtcNow - startedUtc < ProviderStatusPollTimeout)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var avatar = await GetVideoAvatarAsync(avatarId, org, user);
                    NormalizeVideoAvatar(avatar);

                    var pendingLooks = avatar.Looks
                        .Where(look => look != null &&
                                       look.IsActive &&
                                       !String.IsNullOrWhiteSpace(look.ProviderAvatarId) &&
                                       !IsLookStatus(look, VideoAvatarStatus.Ready) &&
                                       !IsLookStatus(look, VideoAvatarStatus.Failed))
                        .ToList();

                    if (pendingLooks.Count == 0)
                    {
                        return;
                    }

                    var changed = false;

                    foreach (var look in pendingLooks)
                    {
                        var wasReady = IsLookStatus(look, VideoAvatarStatus.Ready);
                        var statusResult = await _heyGenVideoService.GetAvatarStatusAsync(look.ProviderAvatarId, cancellationToken);

                        if (!statusResult.Successful)
                        {
                            look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Failed);
                            look.ErrorMessage = statusResult.Errors[0].Message;
                            look.LastStatusCheck = UtcTimestamp.Now;
                            changed = true;
                            continue;
                        }

                        ApplyProviderStatus(look, statusResult.Result);
                        changed = true;

                        if (!wasReady && statusResult.Result.IsReady)
                        {
                            await RecordLookBillingIfNeededAsync(avatar, look);
                        }
                    }

                    if (changed)
                    {
                        UpdateAggregateStatus(avatar);
                        avatar = await _repo.UpdateVideoAvatarProviderLifecycleAsync(avatar);
                        await PublishAvatarUpdatedAsync(avatar);
                    }

                    if (!avatar.Looks.Any(look => look != null &&
                                                  look.IsActive &&
                                                  !String.IsNullOrWhiteSpace(look.ProviderAvatarId) &&
                                                  !IsLookStatus(look, VideoAvatarStatus.Ready) &&
                                                  !IsLookStatus(look, VideoAvatarStatus.Failed)))
                    {
                        return;
                    }

                    await Task.Delay(ProviderStatusPollInterval, cancellationToken);
                    _adminLogger.Trace($"{this.Tag()} - Avatar looks not ready '{avatarId}' - {idx++}.");
                }

                await RecordProviderPollingTimeoutAsync(avatarId, org, user);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _adminLogger.AddException(this.Tag(), ex, new KeyValuePair<string, string>("AvatarId", avatarId));
            }
        }

        private async Task RecordProviderPollingTimeoutAsync(string avatarId, EntityHeader org, EntityHeader user)
        {
            var avatar = await GetVideoAvatarAsync(avatarId, org, user);
            NormalizeVideoAvatar(avatar);

            var pendingLooks = avatar.Looks
                .Where(look => look != null &&
                               look.IsActive &&
                               !String.IsNullOrWhiteSpace(look.ProviderAvatarId) &&
                               !IsLookStatus(look, VideoAvatarStatus.Ready) &&
                               !IsLookStatus(look, VideoAvatarStatus.Failed))
                .ToList();

            if (pendingLooks.Count == 0)
            {
                return;
            }

            foreach (var look in pendingLooks)
            {
                look.LastStatusCheck = UtcTimestamp.Now;
            }

            UpdateAggregateStatus(avatar);

            var currentAvatar = await _repo.UpdateVideoAvatarProviderLifecycleAsync(avatar);
            await PublishAvatarUpdatedAsync(currentAvatar);
        }

        private async Task RecordLookBillingIfNeededAsync(VideoAvatar avatar, VideoAvatarLook look)
        {
            if (!IsLookStatus(look, VideoAvatarStatus.Ready) || !String.IsNullOrWhiteSpace(look.BillingEventId))
            {
                return;
            }

            try
            {
                var key = $"video-avatar-look:{avatar.Id}:{look.Id}".ToLowerInvariant();
                var receipt = await _billingEventRecorder.RecordUsageAsync(BillingEventType.VideoAvatarCreated, 1, BillingUsageContext.ForIntelligence(look.BillingProductId, $"HeyGen Video Avatar Look '{look.Name ?? look.Id}' is ready", avatar.OwnerOrganization, avatar.LastUpdatedBy, key));
                look.BillingEventId = receipt.ToString();
                look.BilledUtc = UtcTimestamp.Now;
            }
            catch (Exception ex)
            {
                _adminLogger.AddException(this.Tag(), ex, new KeyValuePair<string, string>("AvatarId", avatar.Id), new KeyValuePair<string, string>("LookId", look.Id));
            }
        }

        private static void ApplyProviderStatus(VideoAvatarLook look, HeyGenAvatarStatusResult providerStatus)
        {
            look.ProviderAvatarStatus = providerStatus.Status;
            look.LastStatusCheck = UtcTimestamp.Now;
            look.ErrorMessage = providerStatus.ErrorMessage;

            if (providerStatus.IsReady)
            {
                look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Ready);
                look.ErrorMessage = null;
            }
            else if (!String.IsNullOrWhiteSpace(providerStatus.ErrorCode))
            {
                look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Failed);
            }
            else
            {
                look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.WaitingForProvider);
            }
        }

        public async Task<InvokeResult<VideoAvatar>> RefreshProviderAvatarStatusAsync(string id, EntityHeader org, EntityHeader user)
        {
            var avatar = await GetVideoAvatarAsync(id, org, user);

            NormalizeVideoAvatar(avatar);
            ReconcileLooks(avatar);

            var providerLooks = avatar.Looks
                .Where(look => look != null && look.IsActive && !String.IsNullOrWhiteSpace(look.ProviderAvatarId))
                .ToList();

            if (providerLooks.Count == 0)
            {
                return InvokeResult<VideoAvatar>.FromError("No provider avatar looks have been created.");
            }

            foreach (var look in providerLooks)
            {
                var statusResult = await _heyGenVideoService.GetAvatarStatusAsync(look.ProviderAvatarId);

                if (!statusResult.Successful)
                {
                    look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Failed);
                    look.ErrorMessage = statusResult.Errors[0].Message;
                    look.LastStatusCheck = UtcTimestamp.Now;
                    continue;
                }

                ApplyProviderStatus(look, statusResult.Result);
                await RecordLookBillingIfNeededAsync(avatar, look);
            }

            UpdateAggregateStatus(avatar);

            var currentAvatar = await _repo.UpdateVideoAvatarProviderLifecycleAsync(avatar);
            await PublishAvatarUpdatedAsync(currentAvatar);

            return InvokeResult<VideoAvatar>.Create(currentAvatar);
        }

        public async Task<InvokeResult<VideoAvatar>> ReconcileProviderAvatarAsync(string id, EntityHeader org, EntityHeader user)
        {
            if (String.IsNullOrWhiteSpace(id))
            {
                return InvokeResult<VideoAvatar>.FromError("Video avatar ID is required.");
            }

            var avatar = await GetVideoAvatarAsync(id, org, user);

            NormalizeVideoAvatar(avatar);
            ReconcileLooks(avatar);
            UpdateAggregateStatus(avatar);

            var activeLooks = avatar.Looks
                .Where(look => look != null && look.IsActive && !String.IsNullOrWhiteSpace(look.SourceMediaResource?.Id))
                .ToList();

            avatar = await _repo.UpdateVideoAvatarProviderLifecycleAsync(avatar);

            if (activeLooks.Count == 0)
            {
                await PublishAvatarUpdatedAsync(avatar);
                return InvokeResult<VideoAvatar>.Create(avatar);
            }

            return await EnsureProviderAvatarAsync(id, org, user);
        }

        private static void UpdateAggregateStatus(VideoAvatar avatar)
        {
            var primaryLook = avatar.Looks?.FirstOrDefault(look => look != null && look.IsActive && look.IsPrimary) ??
                              avatar.Looks?.FirstOrDefault(look => look != null && look.IsActive);

            if (primaryLook == null)
            {
                avatar.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Draft);
                avatar.ProviderAssetId = null;
                avatar.ProviderAvatarId = null;
                avatar.ProviderAvatarStatus = null;
                avatar.LastStatusCheck = null;
                avatar.ErrorMessage = null;
                return;
            }

            avatar.Status = primaryLook.Status ?? EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Draft);
            avatar.ProviderAssetId = primaryLook.ProviderAssetId;
            avatar.ProviderAvatarId = primaryLook.ProviderAvatarId;
            avatar.ProviderAvatarStatus = primaryLook.ProviderAvatarStatus;
            avatar.LastStatusCheck = primaryLook.LastStatusCheck;
            avatar.ErrorMessage = primaryLook.ErrorMessage;
        }

        private async Task<InvokeResult<string>> GetOrCreateProviderAssetIdAsync(string mediaResourceId, EntityHeader org, EntityHeader user)
        {
            var mediaResource = await _mediaServicesManager.GetMediaResourceRecordAsync(mediaResourceId, org, user);
            if (mediaResource == null)
            {
                return InvokeResult<string>.FromError($"Could not find media resource '{mediaResourceId}'.");
            }

            var externalAsset = mediaResource.ExternalAssets?.FirstOrDefault(asset =>
                asset.Provider?.Value == MediaExternalAssetProvider.HeyGen &&
                asset.Purpose?.Value == MediaExternalAssetPurpose.ProcessingAsset &&
                (String.IsNullOrWhiteSpace(asset.ContentSha256) || String.Equals(asset.ContentSha256, mediaResource.ContentSha256, StringComparison.OrdinalIgnoreCase)));

            if (!String.IsNullOrWhiteSpace(externalAsset?.ProviderAssetId))
            {
                return InvokeResult<string>.Create(externalAsset.ProviderAssetId);
            }

            var content = await _mediaServicesManager.GetResourceMediaAsync(mediaResourceId, org, user);
            if (content == null || content.ImageBytes == null || content.ImageBytes.Length == 0)
            {
                return InvokeResult<string>.FromError($"Media resource '{mediaResourceId}' does not contain image content.");
            }

            var fileName = String.IsNullOrWhiteSpace(content.FileName) ? mediaResource.Name ?? mediaResource.Id : content.FileName;
            var contentType = content.ContentType?.Trim().ToLowerInvariant();
            var extension = Path.GetExtension(fileName)?.ToLowerInvariant();
            var isWebP = contentType == "image/webp" || extension == ".webp";
            var supportedContentType = contentType == "image/jpeg" || contentType == "image/jpg" || contentType == "image/png";
            var supportedExtension = extension == ".jpg" || extension == ".jpeg" || extension == ".png";

            if (!isWebP && !supportedContentType && !supportedExtension)
            {
                var detectedFormat = !String.IsNullOrWhiteSpace(contentType) ? contentType : extension ?? "unknown format";
                return InvokeResult<string>.FromError($"HeyGen photo-avatar looks require a PNG or JPEG image. '{fileName}' is '{detectedFormat}'. Supported WebP images are converted to PNG automatically before upload.");
            }

            var uploadBytes = content.ImageBytes;
            var uploadFileName = fileName;
            var uploadContentType = contentType;

            if (isWebP)
            {
                try
                {
                    using var image = SixLabors.ImageSharp.Image.Load(content.ImageBytes);
                    using var output = new MemoryStream();
                    image.Save(output, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
                    uploadBytes = output.ToArray();
                    uploadFileName = Path.ChangeExtension(fileName, ".png");
                    uploadContentType = "image/png";
                }
                catch (Exception ex)
                {
                    _adminLogger.AddException(this.Tag(), ex, new KeyValuePair<string, string>("MediaResourceId", mediaResourceId));
                    return InvokeResult<string>.FromError($"Could not convert WebP avatar look image '{fileName}' to PNG for HeyGen. {ex.Message}");
                }
            }
            else if (contentType == "image/png" || (!supportedContentType && extension == ".png"))
            {
                uploadContentType = "image/png";
                uploadFileName = Path.ChangeExtension(fileName, ".png");
            }
            else
            {
                uploadContentType = "image/jpeg";

                if (extension != ".jpg" && extension != ".jpeg")
                {
                    uploadFileName = Path.ChangeExtension(fileName, ".jpg");
                }
            }

            using var stream = new MemoryStream(uploadBytes, writable: false);

            var uploadResult = await _heyGenVideoService.UploadAssetAsync(stream, uploadFileName, uploadContentType, mediaResource.Id);
            if (!uploadResult.Successful)
            {
                var providerError = uploadResult.Errors.FirstOrDefault()?.Message ?? "The provider did not return an error message.";
                return InvokeResult<string>.FromError($"HeyGen could not accept avatar look image '{uploadFileName}'. {providerError}");
            }

            if (mediaResource.ExternalAssets == null)
            {
                mediaResource.ExternalAssets = new List<MediaExternalAsset>();
            }

            if (externalAsset == null)
            {
                externalAsset = new MediaExternalAsset
                {
                    Provider = EntityHeader<MediaExternalAssetProvider>.Create(MediaExternalAssetProvider.HeyGen),
                    Purpose = EntityHeader<MediaExternalAssetPurpose>.Create(MediaExternalAssetPurpose.ProcessingAsset),
                    CreatedUtc = UtcTimestamp.Now
                };

                mediaResource.ExternalAssets.Add(externalAsset);
            }

            externalAsset.ProviderAssetId = uploadResult.Result.AssetId;
            externalAsset.ContentSha256 = mediaResource.ContentSha256;
            externalAsset.Status = EntityHeader<MediaExternalAssetStatus>.Create(MediaExternalAssetStatus.Ready);
            externalAsset.ReadyUtc = UtcTimestamp.Now;
            externalAsset.LastStatusCheckUtc = UtcTimestamp.Now;
            externalAsset.ErrorMessage = null;

            await _mediaServicesManager.UpdateMediaResourceRecordAsync(mediaResource, org, user);

            return InvokeResult<string>.Create(externalAsset.ProviderAssetId);
        }

        private static void NormalizeVideoAvatar(VideoAvatar avatar)
        {
            if (avatar == null)
            {
                return;
            }

            if (avatar.Provider == null)
            {
                avatar.Provider = EntityHeader<VideoAvatarProvider>.Create(VideoAvatarProvider.HeyGen);
            }

            if (avatar.Role == null)
            {
                avatar.Role = EntityHeader<VideoAvatarRole>.Create(VideoAvatarRole.Primary);
            }

            if (avatar.Status == null)
            {
                avatar.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Draft);
            }

            if (avatar.AlternateLookResources == null)
            {
                avatar.AlternateLookResources = new List<ImageEntityHeader>();
            }

            if (avatar.Looks == null)
            {
                avatar.Looks = new List<VideoAvatarLook>();
            }

            NormalizeVoices(avatar);
        }

        private static void ReconcileLooks(VideoAvatar avatar)
        {
            var desiredResources = new Dictionary<string, KeyValuePair<ImageEntityHeader, bool>>(StringComparer.OrdinalIgnoreCase);

            if (avatar.PrimaryLookResource != null && !String.IsNullOrWhiteSpace(avatar.PrimaryLookResource.Id))
            {
                desiredResources[avatar.PrimaryLookResource.Id] = new KeyValuePair<ImageEntityHeader, bool>(avatar.PrimaryLookResource, true);
            }

            foreach (var resource in avatar.AlternateLookResources)
            {
                if (resource == null || String.IsNullOrWhiteSpace(resource.Id) || desiredResources.ContainsKey(resource.Id))
                {
                    continue;
                }

                desiredResources[resource.Id] = new KeyValuePair<ImageEntityHeader, bool>(resource, false);
            }

            foreach (var look in avatar.Looks)
            {
                if (look == null)
                {
                    continue;
                }

                look.IsPrimary = false;
                look.IsActive = false;
            }

            foreach (var desiredResource in desiredResources.Values)
            {
                var resource = desiredResource.Key;
                var isPrimary = desiredResource.Value;
                var look = avatar.Looks.FirstOrDefault(candidate => candidate != null && String.Equals(candidate.SourceMediaResource?.Id, resource.Id, StringComparison.OrdinalIgnoreCase));

                if (look == null)
                {
                    look = new VideoAvatarLook
                    {
                        Name = String.IsNullOrWhiteSpace(resource.Text) ? (isPrimary ? "Primary Look" : "Alternate Look") : resource.Text,
                        SourceMediaResource = resource,
                        Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Draft)
                    };

                    avatar.Looks.Add(look);
                }
                else
                {
                    look.SourceMediaResource = resource;

                    if (look.Status == null)
                    {
                        look.Status = EntityHeader<VideoAvatarStatus>.Create(VideoAvatarStatus.Draft);
                    }
                }

                look.IsPrimary = isPrimary;
                look.IsActive = true;
            }
        }

        private async Task PublishAvatarUpdatedAsync(VideoAvatar avatar)
        {
            await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Entity, avatar.Id, "video-avatar-updated", avatar);
            await _notificationPublisher.PublishAsync(Targets.WebSocket, Channels.Org, avatar.OwnerOrganization.Id, "video-avatar-updated", avatar);
        }

        private static void NormalizeVoices(VideoAvatar avatar)
        {
            var sourceVoices = avatar.Voices ?? new List<VideoAvatarVoice>();
            var normalizedVoices = new List<VideoAvatarVoice>();
            var voicesByIdentity = new Dictionary<string, VideoAvatarVoice>(StringComparer.OrdinalIgnoreCase);

            foreach (var voice in sourceVoices)
            {
                if (voice == null || String.IsNullOrWhiteSpace(voice.VoiceId))
                {
                    continue;
                }

                voice.VoiceId = voice.VoiceId.Trim();
                voice.Locale = NormalizeOptionalValue(voice.Locale);
                voice.LanguageCode = NormalizeOptionalValue(voice.LanguageCode);
                voice.LanguageName = NormalizeOptionalValue(voice.LanguageName);
                voice.VoiceName = NormalizeOptionalValue(voice.VoiceName);
                voice.Label = NormalizeOptionalValue(voice.Label);
                voice.Gender = NormalizeOptionalValue(voice.Gender);
                voice.Accent = NormalizeOptionalValue(voice.Accent);
                voice.VoiceType = NormalizeOptionalValue(voice.VoiceType);

                var identity = CreateVoiceIdentity(voice);

                if (voicesByIdentity.TryGetValue(identity, out var existing))
                {
                    MergeMissingVoiceValues(existing, voice);
                    existing.IsDefault = existing.IsDefault || voice.IsDefault;
                    continue;
                }

                if (String.IsNullOrWhiteSpace(voice.Id))
                {
                    voice.Id = Guid.NewGuid().ToId();
                }

                if (String.IsNullOrWhiteSpace(voice.Label))
                {
                    voice.Label = CreateVoiceLabel(voice);
                }

                voicesByIdentity[identity] = voice;
                normalizedVoices.Add(voice);
            }

            NormalizeDefaultVoice(normalizedVoices);

            avatar.Voices = normalizedVoices;
        }

        private static string CreateVoiceIdentity(VideoAvatarVoice voice)
        {
            var voiceId = voice.VoiceId.Trim().ToLowerInvariant();
            var locale = (voice.Locale ?? String.Empty).Trim().ToLowerInvariant();

            return $"{voiceId}|{locale}";
        }

        private static void NormalizeDefaultVoice(IList<VideoAvatarVoice> voices)
        {
            if (voices == null || voices.Count == 0)
            {
                return;
            }

            var defaultVoiceSeen = false;

            foreach (var voice in voices)
            {
                if (!voice.IsDefault)
                {
                    continue;
                }

                if (defaultVoiceSeen)
                {
                    voice.IsDefault = false;
                }
                else
                {
                    defaultVoiceSeen = true;
                }
            }

            if (!defaultVoiceSeen)
            {
                voices[0].IsDefault = true;
            }
        }

        private static void MergeMissingVoiceValues(VideoAvatarVoice target, VideoAvatarVoice source)
        {
            target.Id = FirstValue(target.Id, source.Id);
            target.Label = FirstValue(target.Label, source.Label);
            target.VoiceName = FirstValue(target.VoiceName, source.VoiceName);
            target.LanguageCode = FirstValue(target.LanguageCode, source.LanguageCode);
            target.LanguageName = FirstValue(target.LanguageName, source.LanguageName);
            target.Locale = FirstValue(target.Locale, source.Locale);
            target.Gender = FirstValue(target.Gender, source.Gender);
            target.Accent = FirstValue(target.Accent, source.Accent);
            target.VoiceType = FirstValue(target.VoiceType, source.VoiceType);
            target.PreviewAudioUrl = FirstValue(target.PreviewAudioUrl, source.PreviewAudioUrl);
            target.IsPreviewable = target.IsPreviewable || source.IsPreviewable;

            if (String.IsNullOrWhiteSpace(target.Label))
            {
                target.Label = CreateVoiceLabel(target);
            }

            if (String.IsNullOrWhiteSpace(target.Id))
            {
                target.Id = Guid.NewGuid().ToId();
            }
        }

        private static string FirstValue(string current, string candidate)
        {
            return !String.IsNullOrWhiteSpace(current) ? current : NormalizeOptionalValue(candidate);
        }

        private static string NormalizeOptionalValue(string value)
        {
            return String.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static string CreateVoiceLabel(VideoAvatarVoice voice)
        {
            if (!string.IsNullOrWhiteSpace(voice.Label))
            {
                return voice.Label;
            }

            if (!string.IsNullOrWhiteSpace(voice.LanguageCode) && !string.IsNullOrWhiteSpace(voice.VoiceName))
            {
                return $"{voice.LanguageCode} - {voice.VoiceName}";
            }

            return voice.VoiceName ?? voice.VoiceId ?? "Voice";
        }

        private static InvokeResult ValidateVoices(VideoAvatar avatar)
        {
            var voices = avatar?.Voices ?? new List<VideoAvatarVoice>();

            foreach (var voice in voices)
            {
                if (String.IsNullOrWhiteSpace(voice.VoiceId))
                {
                    return InvokeResult.FromError("Every avatar voice must have a HeyGen voice ID.");
                }

                if (String.IsNullOrWhiteSpace(voice.Id))
                {
                    return InvokeResult.FromError($"Voice '{voice.VoiceName ?? voice.VoiceId}' does not have a binding ID.");
                }
            }

            var duplicateIdentity = voices
                .GroupBy(CreateVoiceIdentity, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);

            if (duplicateIdentity != null)
            {
                return InvokeResult.FromError($"The avatar contains duplicate voice binding '{duplicateIdentity.Key}'.");
            }

            var defaultCount = voices.Count(voice => voice.IsDefault);

            if (voices.Count > 0 && defaultCount != 1)
            {
                return InvokeResult.FromError("An avatar with voices must have exactly one default voice.");
            }

            if (voices.Count == 0 && defaultCount != 0)
            {
                return InvokeResult.FromError("An avatar without voices cannot have a default voice.");
            }

            return InvokeResult.Success;
        }

        public Task<VideoAvatar> UpdateVideoAvatarProviderStateAsync(string id, VideoAvatarProviderState state)
        {
            return _repo.UpdateVideoAvatarProviderStateAsync(id, state);
        }
    }
}