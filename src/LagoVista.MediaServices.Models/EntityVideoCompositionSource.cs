using LagoVista.Core;
using LagoVista.Core.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.MediaServices.Models
{
    public interface IVideoCompositionSource
    {
        EntityVideoCompositionInfo VideoCompositionInfo { get; set; }

        VideoCompositionContent GetVideoCompositionContent();
    }

    // The original fields remain the default/legacy deliverable so existing VTM video
    // associations continue to deserialize and behave as before. New independent videos
    // are recorded in Deliverables rather than replacing the original association.
    public sealed class EntityVideoCompositionInfo
    {
        // Explicit policy choices; never inferred from historical composition metadata.
        public string LandscapeTemplateOverrideId { get; set; }
        public string PortraitTemplateOverrideId { get; set; }

        public EntityHeader Composition { get; set; }

        public EntityHeader CompositionTemplate { get; set; }

        public EntityHeader VideoAvatar { get; set; }

        // Requested Look for the next presenter production. Persisted separately from
        // VideoProduction.VideoAvatarLookId so completed renders retain their source.
        public string VideoAvatarLookId { get; set; }

        public EntityHeader VideoProduction { get; set; }

        public string ActiveRunId { get; set; }

        public int? TemplateVersion { get; set; }

        public UtcTimestamp? LastGeneratedUtc { get; set; }

        public UtcTimestamp? LastPublishedUtc { get; set; }

        public string SourceContentSha256 { get; set; }

        // Explicit locale and source field identity for the default/legacy deliverable.
        public string Locale { get; set; }

        public string SourceEntityProperty { get; set; }

        // Additional videos for the same entity. Each has independent template,
        // composition, production, locale and source-field provenance.
        public List<EntityVideoCompositionDeliverable> Deliverables { get; set; } = new List<EntityVideoCompositionDeliverable>();
    }

    public sealed class EntityVideoCompositionDeliverable
    {
        public string NarrationRunId { get; set; }
        public string NarrationState { get; set; }
        public string NarrationUpdatedUtc { get; set; }
        public int NarratedSlides { get; set; }
        public string NarrationError { get; set; }

        public string ReusedPresenterDeliverableId { get; set; }
        public UtcTimestamp? PresenterLinkedUtc { get; set; }

        public EntityVideoCompositionDeliverable()
        {
            Id = Guid.NewGuid().ToId();
        }

        public string Id { get; set; }

        // Raw entity documents use Mongo's nested _id. Keep the public JSON shape unchanged.
        [Newtonsoft.Json.JsonProperty("_id")]
        private string StoredId { set { if (!String.IsNullOrWhiteSpace(value)) Id = value; } }

        public string Key { get; set; }

        public string Name { get; set; }

        public string Locale { get; set; }

        public string SourceEntityProperty { get; set; }

        public EntityHeader Composition { get; set; }

        public EntityHeader CompositionTemplate { get; set; }

        public EntityHeader VideoAvatar { get; set; }

        public string VideoAvatarLookId { get; set; }

        public EntityHeader VideoProduction { get; set; }

        public string ActiveRunId { get; set; }

        public int? TemplateVersion { get; set; }

        public UtcTimestamp? LastGeneratedUtc { get; set; }

        public UtcTimestamp? LastPublishedUtc { get; set; }

        public string SourceContentSha256 { get; set; }
    }

    public sealed class VideoCompositionSlideContent
    {
        public string Title { get; set; }

        public List<string> BulletPoints { get; set; } = new List<string>();

        public List<string> BulletIconKeys { get; set; } = new List<string>();

        public string NarrationScript { get; set; }
    }

    public sealed class VideoCompositionContent
    {
        public string Title { get; set; }

        public string Subtitle { get; set; }

        public string Script { get; set; }

        public string CallToAction { get; set; }

        // Ordered, structured slide content supplied by sources such as BusinessCapability.
        public List<VideoCompositionSlideContent> Slides { get; set; } = new List<VideoCompositionSlideContent>();

        // Optional ordered slide data for mechanical capability-to-video composition.

    }



    public sealed class EntityVideoCompositionSummary
    {
        public string PortraitIntroVideoUrl { get; set; }
        public string LandscapeIntroVideoUrl { get; set; }
        public string Id { get; set; }

        public string Name { get; set; }

        public string Key { get; set; }

        public string EntityType { get; set; }

        public bool IsDraft { get; set; }

        public EntityVideoCompositionInfo VideoCompositionInfo { get; set; }

        public int DeliverableCount =>
            (VideoCompositionInfo?.Composition != null && !String.IsNullOrWhiteSpace(VideoCompositionInfo.Composition.Id) ? 1 : 0) +
            (VideoCompositionInfo?.Deliverables?.Count(item => item?.Composition != null && !String.IsNullOrWhiteSpace(item.Composition.Id)) ?? 0);

        public bool HasComposition => DeliverableCount > 0;
    }

    public sealed class EntityVideoCompositionSource
    {
        public EntityVideoCompositionSource(EntityBase entity, IVideoCompositionSource source)
        {
            Entity = entity ?? throw new ArgumentNullException(nameof(entity));
            Source = source ?? throw new ArgumentNullException(nameof(source));
        }

        public EntityBase Entity { get; }

        public IVideoCompositionSource Source { get; }

        public VideoCompositionContent GetContent()
        {
            return Source.GetVideoCompositionContent();
        }
    }

    public sealed class CreateEntityVideoCompositionRequest
    {
        public bool RunInBackground { get; set; }
        public string EntityType { get; set; }

        public string EntityId { get; set; }

        public string CompositionTemplateId { get; set; }

        public string VideoAvatarId { get; set; }

        public EntityHeader BackgroundAudioMediaResource { get; set; }

        public EntityHeader ContentBackgroundMediaResource { get; set; }

        public string DeliverableId { get; set; }

        public string DeliverableKey { get; set; }

        public string DeliverableName { get; set; }

        public string Locale { get; set; }

        public string SourceEntityProperty { get; set; }

        public string TrexelId { get; set; }

        public EntityHeader IntroAudioMediaResource { get; set; }

        public List<EntityHeader> SlideNarrationAudioMediaResources { get; set; } = new List<EntityHeader>();
    }

    public enum EntityVideoProductionStage
    {
        Validating,
        CompositionReady,
        WaitingForAvatar,
        Submitted,
        Rendering,
        Assembling,
        Completed,
        Failed,
        ProductionReady
    }

    public sealed class PrepareEntityVideoProductionRequest
    {
        public string Orientation { get; set; }
        public string DeliverableId { get; set; }
        public string DeliverableName { get; set; }
        public string CompositionTemplateId { get; set; }
        public string TrexelId { get; set; }
        public string Locale { get; set; }

        // Omit for the existing default (landscape) production.
        public string DeliverableKey { get; set; }

        // Bind a completed landscape presenter instead of submitting a new render.
        public bool ReuseLandscapePresenter { get; set; }
        public string ReusedPresenterDeliverableId { get; set; }

        public string EntityType { get; set; }

        public string EntityId { get; set; }

        public string VideoAvatarId { get; set; }

        public string RunId { get; set; }
    }

    public sealed class CreateEntityVideoCompositionFromProductionRequest
    {
        public string DeliverableKey { get; set; }

        public string EntityType { get; set; }

        public string EntityId { get; set; }

        public string CompositionTemplateId { get; set; }

        public string VideoAvatarId { get; set; }

        public string RunId { get; set; }
    }

    public sealed class EntityVideoProductionWorkspace
    {
        public string DeliverableKey { get; set; }

        public string RunId { get; set; }

        public string EntityType { get; set; }

        public string EntityId { get; set; }

        public EntityVideoProductionStage Stage { get; set; }

        public string Message { get; set; }

        public EntityHeader Composition { get; set; }

        public EntityHeader VideoProduction { get; set; }

        public EntityHeader OutputMediaResource { get; set; }
    }

    public sealed class PatchEntityVideoCompositionInfoRequest
    {
        public EntityVideoCompositionInfo VideoCompositionInfo { get; set; }
    }
}
