using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Models
{
    public sealed class EntityVideoAction
    {
        public string EntityType { get; set; }
        public string EntityId { get; set; }
        public string TrexelId { get; set; }
        public string ConfirmedLookId { get; set; }
        public bool TemplatesOnly { get; set; }
        public bool PostPresenterOnly { get; set; }
        public string Orientation { get; set; }
        public bool ConfirmTemplateReview { get; set; }
        public string ExpectedLandscapeTemplateId { get; set; }
        public int? ExpectedLandscapeTemplateVersion { get; set; }
        public string ExpectedPortraitTemplateId { get; set; }
        public int? ExpectedPortraitTemplateVersion { get; set; }
        public bool ConfirmLandscapeReview { get; set; }
        public bool ConfirmPortraitReview { get; set; }
    }

    public sealed class EntityVideoRun
    {
        public EntityVideoAction Action { get; set; }
        public string RunId { get; set; }
        public string BatchId { get; set; }
        public string Stage { get; set; }
        public string Error { get; set; }
        public string AttemptId { get; set; }
        public string ProductionId { get; set; }
        public string CompositionId { get; set; }
        public string LandscapeId { get; set; }
        public string DeliverableId { get; set; }
        public bool Portrait { get; set; }
        public bool Pending => Stage != "Completed" && Stage != "Failed";
    }

    public sealed class EntityVideoBatchRequest
    {
        public string BatchId { get; set; }
        public List<EntityVideoAction> Actions { get; set; } = new List<EntityVideoAction>();
    }

    public sealed class EntityVideoBatch
    {
        public string BatchId { get; set; }
        public DateTimeOffset CreatedUtc { get; set; }
        public List<EntityVideoBatchItem> Items { get; set; } = new List<EntityVideoBatchItem>();
    }

    public sealed class EntityVideoBatchItem
    {
        public string EntityId { get; set; }
        public string RunId { get; set; }
        public string Orientation { get; set; }
    }

    public interface IEntityVideoRuns
    {
        Task<InvokeResult<EntityVideoRun>> StartAsync(EntityVideoAction action, EntityHeader org, EntityHeader user, CancellationToken ct);
        Task<List<EntityVideoRun>> ListAsync(EntityHeader org, CancellationToken ct);
        Task<InvokeResult<EntityVideoBatch>> StartBatchAsync(EntityVideoBatchRequest request, EntityHeader org, EntityHeader user, CancellationToken ct);
    }

    public static class EntityVideoWake
    {
        public static readonly SemaphoreSlim Signal = new SemaphoreSlim(0, 1);
        public static void Notify()
        {
            try { Signal.Release(); } catch (SemaphoreFullException) { }
        }
    }
}
