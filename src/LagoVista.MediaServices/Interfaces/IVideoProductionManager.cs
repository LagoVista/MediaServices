using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Models;
using LagoVista.MediaServices.Services;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Interfaces
{
    public interface IVideoProductionManager
    {
        Task<InvokeResult<VideoProduction>> AddVideoProductionAsync(VideoProduction production, EntityHeader org, EntityHeader user);
        Task<InvokeResult<VideoProduction>> UpdateVideoProductionAsync(VideoProduction production, EntityHeader org, EntityHeader user);
        Task<InvokeResult> DeleteVideoProductionAsync(string id, EntityHeader org, EntityHeader user);
        Task<VideoProduction> GetVideoProductionAsync(string id, EntityHeader org, EntityHeader user);
        Task<ListResponse<VideoProductionSummary>> GetVideoProductionsForOrgAsync(EntityHeader org, EntityHeader user, ListRequest listRequest);
        Task<InvokeResult<VideoProduction>> EstimateVideoProductionCostAsync(string id, EntityHeader org, EntityHeader user);
        Task<InvokeResult<VideoProduction>> GeneratePreviewAudioAsync(string id, EntityHeader org, EntityHeader user);
        Task<InvokeResult<VideoProduction>> GenerateSecondaryPreviewAudioAsync(string id, string locale, EntityHeader org, EntityHeader user);
        Task<InvokeResult<VideoProduction>> SubmitVideoProductionAsync(string id, EntityHeader org, EntityHeader user, bool generateAudioIfNeeded = false);
        Task<InvokeResult<VideoProduction>> RefreshVideoProductionStatusAsync(string id, EntityHeader org, EntityHeader user);
        Task<InvokeResult<VideoProduction>> ReconcileVideoProductionCostsAsync(string id, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default);
        Task<InvokeResult<int>> QueueHistoricalVideoCostBackfillAsync(EntityHeader org, EntityHeader user);
        Task<InvokeResult<VideoProduction>> ProcessHeyGenWebhookAsync(HeyGenWebhookEvent webhookEvent, CancellationToken cancellationToken = default);
        Task<InvokeResult<VideoProduction>> PublishVideoProductionToVimeoAsync(string id, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default);
        Task<InvokeResult<VideoProduction>> RefreshVimeoVideoProductionStatusAsync(string id, EntityHeader org, EntityHeader user, CancellationToken cancellationToken = default);
    }
}
