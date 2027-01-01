using LagoVista.Core;
using LagoVista.Core.Attributes;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.MediaServices.Models.Resources;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace LagoVista.MediaServices.Models
{
    public enum VideoCompositionStatus
    {
        [EnumLabel(VideoComposition.Status_Draft, MediaServicesResources.Names.VideoCompositionStatus_Draft, typeof(MediaServicesResources))]
        Draft,

        [EnumLabel(VideoComposition.Status_Preparing, MediaServicesResources.Names.VideoCompositionStatus_Preparing, typeof(MediaServicesResources))]
        Preparing,

        [EnumLabel(VideoComposition.Status_Queued, MediaServicesResources.Names.VideoCompositionStatus_Queued, typeof(MediaServicesResources))]
        Queued,

        [EnumLabel(VideoComposition.Status_Assembling, MediaServicesResources.Names.VideoCompositionStatus_Assembling, typeof(MediaServicesResources))]
        Assembling,

        [EnumLabel(VideoComposition.Status_Uploading, MediaServicesResources.Names.VideoCompositionStatus_Uploading, typeof(MediaServicesResources))]
        Uploading,

        [EnumLabel(VideoComposition.Status_ProcessingAtVimeo, MediaServicesResources.Names.VideoCompositionStatus_ProcessingAtVimeo, typeof(MediaServicesResources))]
        ProcessingAtVimeo,

        [EnumLabel(VideoComposition.Status_Completed, MediaServicesResources.Names.VideoCompositionStatus_Completed, typeof(MediaServicesResources))]
        Completed,

        [EnumLabel(VideoComposition.Status_Failed, MediaServicesResources.Names.VideoCompositionStatus_Failed, typeof(MediaServicesResources))]
        Failed,

        [EnumLabel(VideoComposition.Status_Cancelled, MediaServicesResources.Names.VideoCompositionStatus_Cancelled, typeof(MediaServicesResources))]
        Cancelled
    }

    public enum VideoCompositionReviewStatus
    {
        [EnumLabel(VideoComposition.ReviewStatus_NotReviewed, MediaServicesResources.Names.VideoCompositionReviewStatus_NotReviewed, typeof(MediaServicesResources))]
        NotReviewed,

        [EnumLabel(VideoComposition.ReviewStatus_Approved, MediaServicesResources.Names.VideoCompositionReviewStatus_Approved, typeof(MediaServicesResources))]
        Approved,

        [EnumLabel(VideoComposition.ReviewStatus_NeedsUpdates, MediaServicesResources.Names.VideoCompositionReviewStatus_NeedsUpdates, typeof(MediaServicesResources))]
        NeedsUpdates,

        [EnumLabel(VideoComposition.ReviewStatus_Abandoned, MediaServicesResources.Names.VideoCompositionReviewStatus_Abandoned, typeof(MediaServicesResources))]
        Abandoned
    }

    public enum VideoCompositionBlockType
    {
        [EnumLabel(VideoComposition.BlockType_Image, MediaServicesResources.Names.VideoCompositionBlockType_Image, typeof(MediaServicesResources))]
        Image,

        [EnumLabel(VideoComposition.BlockType_Video, MediaServicesResources.Names.VideoCompositionBlockType_Video, typeof(MediaServicesResources))]
        Video,

        [EnumLabel(VideoComposition.BlockType_ImageAudio, MediaServicesResources.Names.VideoCompositionBlockType_ImageAudio, typeof(MediaServicesResources))]
        ImageAudio
    }

    public enum VideoCompositionBlockRole
    {
        [EnumLabel(
            VideoComposition.BlockRole_None,
            MediaServicesResources.Names.VideoCompositionBlockRole_None,
            typeof(MediaServicesResources))]
        None,

        [EnumLabel(
            VideoComposition.BlockRole_Intro,
            MediaServicesResources.Names.VideoCompositionBlockRole_Intro,
            typeof(MediaServicesResources))]
        Intro,

        [EnumLabel(
            VideoComposition.BlockRole_Content,
            MediaServicesResources.Names.VideoCompositionBlockRole_Content,
            typeof(MediaServicesResources))]
        Content,

        [EnumLabel(
            VideoComposition.BlockRole_CallToAction,
            MediaServicesResources.Names.VideoCompositionBlockRole_CallToAction,
            typeof(MediaServicesResources))]
        CallToAction
    }

    public enum VideoCompositionVisualStyle
    {
        [EnumLabel("unspecified", VideoCompositionIntentResources.Names.VisualStyle_Unspecified, typeof(VideoCompositionIntentResources))]
        Unspecified,

        [EnumLabel("clean", VideoCompositionIntentResources.Names.VisualStyle_Clean, typeof(VideoCompositionIntentResources))]
        Clean,

        [EnumLabel("premium", VideoCompositionIntentResources.Names.VisualStyle_Premium, typeof(VideoCompositionIntentResources))]
        Premium,

        [EnumLabel("technical", VideoCompositionIntentResources.Names.VisualStyle_Technical, typeof(VideoCompositionIntentResources))]
        Technical,

        [EnumLabel("editorial", VideoCompositionIntentResources.Names.VisualStyle_Editorial, typeof(VideoCompositionIntentResources))]
        Editorial,

        [EnumLabel("conversational", VideoCompositionIntentResources.Names.VisualStyle_Conversational, typeof(VideoCompositionIntentResources))]
        Conversational,

        [EnumLabel("energetic", VideoCompositionIntentResources.Names.VisualStyle_Energetic, typeof(VideoCompositionIntentResources))]
        Energetic,

        [EnumLabel("minimal", VideoCompositionIntentResources.Names.VisualStyle_Minimal, typeof(VideoCompositionIntentResources))]
        Minimal,

        [EnumLabel("cinematic", VideoCompositionIntentResources.Names.VisualStyle_Cinematic, typeof(VideoCompositionIntentResources))]
        Cinematic
    }

    public enum VideoCompositionPacing
    {
        [EnumLabel("unspecified", VideoCompositionIntentResources.Names.Pacing_Unspecified, typeof(VideoCompositionIntentResources))]
        Unspecified,

        [EnumLabel("slow", VideoCompositionIntentResources.Names.Pacing_Slow, typeof(VideoCompositionIntentResources))]
        Slow,

        [EnumLabel("moderate", VideoCompositionIntentResources.Names.Pacing_Moderate, typeof(VideoCompositionIntentResources))]
        Moderate,

        [EnumLabel("brisk", VideoCompositionIntentResources.Names.Pacing_Brisk, typeof(VideoCompositionIntentResources))]
        Brisk,

        [EnumLabel("dynamic", VideoCompositionIntentResources.Names.Pacing_Dynamic, typeof(VideoCompositionIntentResources))]
        Dynamic
    }

    public enum VideoCompositionPresenterEmphasis
    {
        [EnumLabel("unspecified", VideoCompositionIntentResources.Names.PresenterEmphasis_Unspecified, typeof(VideoCompositionIntentResources))]
        Unspecified,

        [EnumLabel("presenter-led", VideoCompositionIntentResources.Names.PresenterEmphasis_PresenterLed, typeof(VideoCompositionIntentResources))]
        PresenterLed,

        [EnumLabel("balanced", VideoCompositionIntentResources.Names.PresenterEmphasis_Balanced, typeof(VideoCompositionIntentResources))]
        Balanced,

        [EnumLabel("visual-led", VideoCompositionIntentResources.Names.PresenterEmphasis_VisualLed, typeof(VideoCompositionIntentResources))]
        VisualLed
    }

    public enum VideoCompositionAudience
    {
        [EnumLabel("unspecified", VideoCompositionIntentResources.Names.Audience_Unspecified, typeof(VideoCompositionIntentResources))]
        Unspecified,

        [EnumLabel("executive", VideoCompositionIntentResources.Names.Audience_Executive, typeof(VideoCompositionIntentResources))]
        Executive,

        [EnumLabel("general-business", VideoCompositionIntentResources.Names.Audience_GeneralBusiness, typeof(VideoCompositionIntentResources))]
        GeneralBusiness,

        [EnumLabel("technical", VideoCompositionIntentResources.Names.Audience_Technical, typeof(VideoCompositionIntentResources))]
        Technical,

        [EnumLabel("instructional", VideoCompositionIntentResources.Names.Audience_Instructional, typeof(VideoCompositionIntentResources))]
        Instructional,

        [EnumLabel("marketing", VideoCompositionIntentResources.Names.Audience_Marketing, typeof(VideoCompositionIntentResources))]
        Marketing
    }

    public enum VideoCompositionTone
    {
        [EnumLabel("unspecified", VideoCompositionIntentResources.Names.Tone_Unspecified, typeof(VideoCompositionIntentResources))]
        Unspecified,

        [EnumLabel("confident", VideoCompositionIntentResources.Names.Tone_Confident, typeof(VideoCompositionIntentResources))]
        Confident,

        [EnumLabel("warm", VideoCompositionIntentResources.Names.Tone_Warm, typeof(VideoCompositionIntentResources))]
        Warm,

        [EnumLabel("authoritative", VideoCompositionIntentResources.Names.Tone_Authoritative, typeof(VideoCompositionIntentResources))]
        Authoritative,

        [EnumLabel("conversational", VideoCompositionIntentResources.Names.Tone_Conversational, typeof(VideoCompositionIntentResources))]
        Conversational,

        [EnumLabel("urgent", VideoCompositionIntentResources.Names.Tone_Urgent, typeof(VideoCompositionIntentResources))]
        Urgent
    }

    public enum VideoCompositionInformationDensity
    {
        [EnumLabel("unspecified", VideoCompositionIntentResources.Names.InformationDensity_Unspecified, typeof(VideoCompositionIntentResources))]
        Unspecified,

        [EnumLabel("sparse", VideoCompositionIntentResources.Names.InformationDensity_Sparse, typeof(VideoCompositionIntentResources))]
        Sparse,

        [EnumLabel("moderate", VideoCompositionIntentResources.Names.InformationDensity_Moderate, typeof(VideoCompositionIntentResources))]
        Moderate,

        [EnumLabel("dense", VideoCompositionIntentResources.Names.InformationDensity_Dense, typeof(VideoCompositionIntentResources))]
        Dense
    }

    public enum VideoCompositionBlockVisualFocus
    {
        [EnumLabel("unspecified", VideoCompositionIntentResources.Names.BlockVisualFocus_Unspecified, typeof(VideoCompositionIntentResources))]
        Unspecified,

        [EnumLabel("presenter", VideoCompositionIntentResources.Names.BlockVisualFocus_Presenter, typeof(VideoCompositionIntentResources))]
        Presenter,

        [EnumLabel("supporting-visual", VideoCompositionIntentResources.Names.BlockVisualFocus_SupportingVisual, typeof(VideoCompositionIntentResources))]
        SupportingVisual,

        [EnumLabel("text", VideoCompositionIntentResources.Names.BlockVisualFocus_Text, typeof(VideoCompositionIntentResources))]
        Text,

        [EnumLabel("balanced", VideoCompositionIntentResources.Names.BlockVisualFocus_Balanced, typeof(VideoCompositionIntentResources))]
        Balanced
    }

    public enum VideoCompositionBlockEmphasis
    {
        [EnumLabel("unspecified", VideoCompositionIntentResources.Names.BlockEmphasis_Unspecified, typeof(VideoCompositionIntentResources))]
        Unspecified,

        [EnumLabel("supporting", VideoCompositionIntentResources.Names.BlockEmphasis_Supporting, typeof(VideoCompositionIntentResources))]
        Supporting,

        [EnumLabel("standard", VideoCompositionIntentResources.Names.BlockEmphasis_Standard, typeof(VideoCompositionIntentResources))]
        Standard,

        [EnumLabel("key-message", VideoCompositionIntentResources.Names.BlockEmphasis_KeyMessage, typeof(VideoCompositionIntentResources))]
        KeyMessage
    }

    public enum VideoCompositionTextAlignment
    {
        [EnumLabel(VideoComposition.TextAlignment_Left, MediaServicesResources.Names.VideoCompositionTextAlignment_Left, typeof(MediaServicesResources))]
        Left,

        [EnumLabel(VideoComposition.TextAlignment_Center, MediaServicesResources.Names.VideoCompositionTextAlignment_Center, typeof(MediaServicesResources))]
        Center,

        [EnumLabel(VideoComposition.TextAlignment_Right, MediaServicesResources.Names.VideoCompositionTextAlignment_Right, typeof(MediaServicesResources))]
        Right
    }

    public enum VideoCompositionLabelBinding
    {
        None,
        Title,
        Subtitle,
        CallToAction
    }

    public enum VideoCompositionTextEffect
    {
        None,
        DropShadow,
        Glow
    }

    public enum VideoCompositionAssemblyStage
    {
        [EnumLabel(VideoComposition.AssemblyStage_None, MediaServicesResources.Names.VideoCompositionAssemblyStage_None, typeof(MediaServicesResources))]
        None,

        [EnumLabel(VideoComposition.AssemblyStage_Queued, MediaServicesResources.Names.VideoCompositionAssemblyStage_Queued, typeof(MediaServicesResources))]
        Queued,

        [EnumLabel(VideoComposition.AssemblyStage_DownloadingMedia, MediaServicesResources.Names.VideoCompositionAssemblyStage_DownloadingMedia, typeof(MediaServicesResources))]
        DownloadingMedia,

        [EnumLabel(VideoComposition.AssemblyStage_InspectingMedia, MediaServicesResources.Names.VideoCompositionAssemblyStage_InspectingMedia, typeof(MediaServicesResources))]
        InspectingMedia,

        [EnumLabel(VideoComposition.AssemblyStage_RenderingLabels, MediaServicesResources.Names.VideoCompositionAssemblyStage_RenderingLabels, typeof(MediaServicesResources))]
        RenderingLabels,

        [EnumLabel(VideoComposition.AssemblyStage_NormalizingMedia, MediaServicesResources.Names.VideoCompositionAssemblyStage_NormalizingMedia, typeof(MediaServicesResources))]
        NormalizingMedia,

        [EnumLabel(VideoComposition.AssemblyStage_Encoding, MediaServicesResources.Names.VideoCompositionAssemblyStage_Encoding, typeof(MediaServicesResources))]
        Encoding,

        [EnumLabel(VideoComposition.AssemblyStage_GeneratingThumbnail, MediaServicesResources.Names.VideoCompositionAssemblyStage_GeneratingThumbnail, typeof(MediaServicesResources))]
        GeneratingThumbnail,

        [EnumLabel(VideoComposition.AssemblyStage_UploadingThumbnail, MediaServicesResources.Names.VideoCompositionAssemblyStage_UploadingThumbnail, typeof(MediaServicesResources))]
        UploadingThumbnail,

        [EnumLabel(VideoComposition.AssemblyStage_UploadingToAzure, MediaServicesResources.Names.VideoCompositionAssemblyStage_UploadingToAzure, typeof(MediaServicesResources))]
        UploadingToAzure,

        [EnumLabel(VideoComposition.AssemblyStage_UploadingToVimeo, MediaServicesResources.Names.VideoCompositionAssemblyStage_UploadingToVimeo, typeof(MediaServicesResources))]
        UploadingToVimeo,

        [EnumLabel(VideoComposition.AssemblyStage_Completed, MediaServicesResources.Names.VideoCompositionAssemblyStage_Completed, typeof(MediaServicesResources))]
        Completed,

        [EnumLabel(VideoComposition.AssemblyStage_Failed, MediaServicesResources.Names.VideoCompositionAssemblyStage_Failed, typeof(MediaServicesResources))]
        Failed
    }

    public sealed class VideoCompositionCreativeDirection
    {
        public EntityHeader<VideoCompositionVisualStyle> VisualStyle { get; set; } = EntityHeader<VideoCompositionVisualStyle>.Create(VideoCompositionVisualStyle.Unspecified);

        public EntityHeader<VideoCompositionPacing> Pacing { get; set; } = EntityHeader<VideoCompositionPacing>.Create(VideoCompositionPacing.Unspecified);

        public EntityHeader<VideoCompositionPresenterEmphasis> PresenterEmphasis { get; set; } = EntityHeader<VideoCompositionPresenterEmphasis>.Create(VideoCompositionPresenterEmphasis.Unspecified);

        public EntityHeader<VideoCompositionAudience> Audience { get; set; } = EntityHeader<VideoCompositionAudience>.Create(VideoCompositionAudience.Unspecified);

        public EntityHeader<VideoCompositionTone> Tone { get; set; } = EntityHeader<VideoCompositionTone>.Create(VideoCompositionTone.Unspecified);

        public EntityHeader<VideoCompositionInformationDensity> InformationDensity { get; set; } = EntityHeader<VideoCompositionInformationDensity>.Create(VideoCompositionInformationDensity.Unspecified);

        public string Guidance { get; set; }
    }

    [EntityDescription(MediaServicesDomain.MediaServices, MediaServicesResources.Names.VideoComposition_Title, MediaServicesResources.Names.VideoComposition_Help, MediaServicesResources.Names.VideoComposition_Description,
        EntityDescriptionAttribute.EntityTypes.CoreIoTModel, typeof(MediaServicesResources), Icon: "lago-icon://system/nuvos-semantic-icon/video-production-default",
        ListUIUrl: "/contentmanagement/videocompositions", EditUIUrl: "/contentmanagement/videocomposition/{id}", CreateUIUrl: "/contentmanagement/videocomposition/add",
        PreviewUIUrl: "/contentmanagement/videocomposition/{id}",
        GetListUrl: "/api/media/videocompositions", SaveUrl: "/api/media/videocomposition", GetUrl: "/api/media/videocomposition/{id}", FactoryUrl: "/api/media/videocomposition/factory", DeleteUrl: "/api/media/videocomposition/{id}",
        ClusterKey: "video", ModelType: EntityDescriptionAttribute.ModelTypes.Document, Shape: EntityDescriptionAttribute.EntityShapes.Entity, Lifecycle: EntityDescriptionAttribute.Lifecycles.RunTime,
        Sensitivity: EntityDescriptionAttribute.Sensitivities.Internal, IndexInclude: true, IndexTier: EntityDescriptionAttribute.IndexTiers.Primary, IndexPriority: 80, IndexTagsCsv: "media,video,composition,assembly,vimeo")]
    public class VideoComposition : EntityBase, IValidateable, IFormDescriptor, IFormDescriptorCol2, ISummaryFactory
    {
        public const string Status_Draft = "draft";
        public const string Status_Preparing = "preparing";
        public const string Status_Queued = "queued";
        public const string Status_Assembling = "assembling";
        public const string Status_Uploading = "uploading";
        public const string Status_ProcessingAtVimeo = "processing-at-vimeo";
        public const string Status_Completed = "completed";
        public const string Status_Failed = "failed";
        public const string Status_Cancelled = "cancelled";

        public const string ReviewStatus_NotReviewed = "not-reviewed";
        public const string ReviewStatus_Approved = "approved";
        public const string ReviewStatus_NeedsUpdates = "needs-updates";
        public const string ReviewStatus_Abandoned = "abandoned";

        public const string BlockRole_None = "none";
        public const string BlockRole_Intro = "intro";
        public const string BlockRole_Content = "content";
        public const string BlockRole_CallToAction = "call-to-action";

        public const string BlockType_Image = "image";
        public const string BlockType_Video = "video";
        public const string BlockType_ImageAudio = "image-audio";

        public const string TextAlignment_Left = "left";
        public const string TextAlignment_Center = "center";
        public const string TextAlignment_Right = "right";

        public const string AssemblyStage_None = "none";
        public const string AssemblyStage_Queued = "queued";
        public const string AssemblyStage_DownloadingMedia = "downloading-media";
        public const string AssemblyStage_InspectingMedia = "inspecting-media";
        public const string AssemblyStage_RenderingLabels = "rendering-labels";
        public const string AssemblyStage_NormalizingMedia = "normalizing-media";
        public const string AssemblyStage_Encoding = "encoding";
      
        public const string AssemblyStage_GeneratingThumbnail = "generating-thumbnail";
        public const string AssemblyStage_UploadingThumbnail = "uploading-thumbnail";
        public const string AssemblyStage_UploadingToAzure = "uploading-to-azure";
        public const string AssemblyStage_UploadingToVimeo = "uploading-to-vimeo";
        public const string AssemblyStage_Completed = "completed";
        public const string AssemblyStage_Failed = "failed";

        public const string DefaultLocaleCode = "en-US";

        private VideoCompositionCreativeDirection _creativeDirection = new VideoCompositionCreativeDirection();

        public VideoComposition()
        {
            Icon = "lago-icon://system/nuvos-semantic-icon/video-production-default";
            Status = EntityHeader<VideoCompositionStatus>.Create(VideoCompositionStatus.Draft);
            DefaultLocale = DefaultLocaleCode;
            AspectRatio = EntityHeader<VideoProductionAspectRatio>.Create(VideoProductionAspectRatio.Landscape16x9);
            SocialMediaPosts = new List<VideoCompositionSocialMediaPostReference>();
            StatusChangedUtc = UtcTimestamp.Now;
        }

        [FormField(LabelResource: MediaServicesResources.Names.VideoComposition_Status, FieldType: FieldTypes.Picker, EnumType: typeof(VideoCompositionStatus), ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: false)]
        public EntityHeader<VideoCompositionStatus> Status { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoProductionAspectRatio_Landscape16x9, FieldType: FieldTypes.Picker, EnumType: typeof(VideoProductionAspectRatio), ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public EntityHeader<VideoProductionAspectRatio> AspectRatio { get; set; } = EntityHeader<VideoProductionAspectRatio>.Create(VideoProductionAspectRatio.Landscape16x9);

        [FormField(LabelResource: MediaServicesResources.Names.VideoComposition_ReviewStatus, FieldType: FieldTypes.Picker, EnumType: typeof(VideoCompositionReviewStatus), ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public EntityHeader<VideoCompositionReviewStatus> ReviewStatus { get; set; } = EntityHeader<VideoCompositionReviewStatus>.Create(VideoCompositionReviewStatus.NotReviewed);

        public string DefaultLocale { get; set; }

        public string Title { get; set; }

        public string Subtitle { get; set; }

        public string CallToAction { get; set; }

        public EntityHeader Image { get; set; }
        public Dictionary<string, string> TemplateValues { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<VideoCompositionTemplateField> TemplateFields { get; set; } = new List<VideoCompositionTemplateField>();

        public void CollectTemplateFields()
        {
            TemplateValues = TemplateValues ?? new Dictionary<string, string>(StringComparer.Ordinal);
            TemplateFields = new List<VideoCompositionTemplateField>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var block in (Blocks ?? new List<VideoCompositionBlock>()).OrderBy(block => block.SortOrder))
            {
                foreach (var field in block.TemplateFields ?? new List<VideoCompositionTemplateField>())
                {
                    if (field == null || String.IsNullOrWhiteSpace(field.Key) || !keys.Add(field.Key)) continue;
                    TemplateFields.Add(field);
                    if (!TemplateValues.ContainsKey(field.Key))
                        TemplateValues[field.Key] = field.DefaultValue ?? String.Empty;
                }
            }
        }

        public string ResolveTemplateLabelText(VideoCompositionTextLabel label)
        {
            if (label == null) return String.Empty;
            if (!String.IsNullOrWhiteSpace(label.TemplateFieldKey) && TemplateValues != null &&
                TemplateValues.TryGetValue(label.TemplateFieldKey, out var value))
                return value ?? String.Empty;
            return label.Text ?? String.Empty;
        }

        public EntityHeader ResolveOverlayImage(VideoCompositionBlockImage image)
        {
            return image?.UseCompositionImage == true && !String.IsNullOrWhiteSpace(Image?.Id)
                ? Image : image?.MediaResource;
        }

        public VideoCompositionCreativeDirection CreativeDirection
        {
            get { return _creativeDirection ?? (_creativeDirection = new VideoCompositionCreativeDirection()); }
            set { _creativeDirection = value ?? new VideoCompositionCreativeDirection(); }
        }

        public EntityHeader SourceEntity { get; set; }

        public string SourceEntityType { get; set; }

        public string SourceEntityProperty { get; set; }

        public string SourceDeliverableId { get; set; }

        public EntityHeader SourceCompositionTemplate { get; set; }

        public int SourceCompositionTemplateVersion { get; set; }

        // The editor's applied template is independent of the assembled and published output.
        // Nullable versions intentionally leave legacy output provenance unknown.
        public string ExecutionTemplateId { get; set; }
        public int? ExecutionTemplateVersion { get; set; }
        public string AssembledTemplateId { get; set; }
        public int? AssembledTemplateVersion { get; set; }
        public string PublishedTemplateId { get; set; }
        public int? PublishedTemplateVersion { get; set; }

        public void CaptureAssemblyTemplate()
        {
            ExecutionTemplateId = SourceCompositionTemplate?.Id;
            ExecutionTemplateVersion = String.IsNullOrWhiteSpace(ExecutionTemplateId) ? (int?)null : SourceCompositionTemplateVersion;
        }

        public void CapturePublicationTemplate()
        {
            ExecutionTemplateId = AssembledTemplateId;
            ExecutionTemplateVersion = AssembledTemplateVersion;
        }

        public void RecordCompletedTemplate(bool publication)
        {
            if (publication)
            {
                PublishedTemplateId = ExecutionTemplateId;
                PublishedTemplateVersion = ExecutionTemplateVersion;
            }
            else
            {
                AssembledTemplateId = ExecutionTemplateId;
                AssembledTemplateVersion = ExecutionTemplateVersion;
            }
        }

        public bool IsPublishedTemplateCurrent(string templateId, int version)
        {
            return !String.IsNullOrWhiteSpace(VimeoVideoUrl) &&
                !String.IsNullOrWhiteSpace(templateId) &&
                String.Equals(PublishedTemplateId, templateId, StringComparison.OrdinalIgnoreCase) &&
                PublishedTemplateVersion.HasValue && PublishedTemplateVersion.Value == version;
        }

        // Legacy render provenance; retained for backwards-compatible stored hashes.
        public string VideoDisclosurePolicyVersion { get; set; }

        public EntityHeader SourceVideoAvatar { get; set; }
        public string SourcePresenterTitle { get; set; }
        public string SourcePresenterSubtitle { get; set; }

        public string SourceScript { get; set; }

        public string SourceContentSha256 { get; set; }

        public string NotificationRunId { get; set; }

        public bool IsReady { get; set; }

        public string CurrentInputSha256 { get; set; }

        public string ExecutionInputSha256 { get; set; }

        public string OutputInputSha256 { get; set; }

        public bool IsCurrent =>
            IsReady &&
            !String.IsNullOrWhiteSpace(CurrentInputSha256) &&
            !String.IsNullOrWhiteSpace(OutputInputSha256) &&
            String.Equals(CurrentInputSha256, OutputInputSha256, StringComparison.OrdinalIgnoreCase);

        public string StatusChangedUtc { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoComposition_BackgroundMediaResource, FieldType: FieldTypes.EntityHeaderPicker, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public EntityHeader BackgroundMediaResource { get; set; }

        public EntityHeader BackgroundAudioMediaResource { get; set; }

        public double BackgroundAudioVolume { get; set; } = 0.20;

        public double BackgroundAudioFadeInSeconds { get; set; }

        public double BackgroundAudioFadeOutSeconds { get; set; }

        public bool LoopBackgroundAudio { get; set; } = true;

        [FormField(LabelResource: MediaServicesResources.Names.VideoComposition_OutputMediaResource, FieldType: FieldTypes.EntityHeaderPicker, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: false)]
        public EntityHeader OutputMediaResource { get; set; }

        public EntityHeader OutputMediaLibrary { get; set; }

        public EntityHeader PublishedVideoMediaResource { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoComposition_SocialMediaPosts, FieldType: FieldTypes.ChildListInline, ChildListDisplayMembers: "post,locale,addedUtc", ChildListDisplayMember: nameof(VideoCompositionSocialMediaPostReference.Post), IsReferenceField: false, ResourceType: typeof(MediaServicesResources), IsUserEditable: false)]
        public List<VideoCompositionSocialMediaPostReference> SocialMediaPosts { get; set; } = new List<VideoCompositionSocialMediaPostReference>();

        [FormField(LabelResource: MediaServicesResources.Names.VideoComposition_Blocks, FieldType: FieldTypes.ChildListInline, ChildListDisplayMembers: "key,mediaResourceFileName,type,durationSeconds", ChildListDisplayMember: nameof(VideoCompositionBlock.Key), IsReferenceField: false, FactoryUrl: "/api/media/videocomposition/block/factory", ResourceType: typeof(MediaServicesResources), IsUserEditable: true)]
        public List<VideoCompositionBlock> Blocks { get; set; } = new List<VideoCompositionBlock>();

        public VideoCompositionAssemblyState AssemblyState { get; set; } = new VideoCompositionAssemblyState();

        public List<VideoCompositionOperationReference> AssemblyHistory { get; set; } = new List<VideoCompositionOperationReference>();

        public string VimeoFolderUri { get; set; }

        public string VimeoFolderAssignedUtc { get; set; }

        public string VimeoVideoId { get; set; }

        public string VimeoVideoUri { get; set; }

        public string VimeoVideoUrl { get; set; }

        public string AssemblyRequestStorageReferenceName { get; set; }

        public string AssemblyRequestBlobUrl { get; set; }

        public string AssemblyRequestUrl { get; set; }

        public string AssemblyLaunchProvider { get; set; }

        public string AssemblyLaunchId { get; set; }

        public string AssemblyLaunchNamespace { get; set; }

        public string AssemblyLaunchJobName { get; set; }

        public string AssemblyLaunchedUtc { get; set; }

        public string SubmittedUtc { get; set; }

        public string CompletedUtc { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoComposition_ErrorMessage, FieldType: FieldTypes.MultiLineText, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: false)]
        public string ErrorMessage { get; set; }

        public string CalculateCurrentInputSha256()
        {
            var content = new StringBuilder();

            content.AppendLine("version=6");
            content.AppendLine($"defaultLocale={NormalizeHashValue(DefaultLocale)}");
            content.AppendLine($"aspectRatio={NormalizeHashValue(AspectRatio?.Id)}");
            content.AppendLine($"title={NormalizeHashValue(Title)}");
            content.AppendLine($"subtitle={NormalizeHashValue(Subtitle)}");
            content.AppendLine($"callToAction={NormalizeHashValue(CallToAction)}");
            if (!String.IsNullOrWhiteSpace(Image?.Id))
                content.AppendLine($"compositionImageId={NormalizeHashValue(Image.Id)}");
            if (TemplateValues != null)
                foreach (var value in TemplateValues.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    content.AppendLine($"templateValue={Convert.ToBase64String(Encoding.UTF8.GetBytes(value.Key))}:{Convert.ToBase64String(Encoding.UTF8.GetBytes(value.Value ?? String.Empty))}");
            if (!String.IsNullOrWhiteSpace(VideoDisclosurePolicyVersion))
                content.AppendLine($"videoDisclosurePolicyVersion={NormalizeHashValue(VideoDisclosurePolicyVersion)}");

            // Existing non-Trexel composition hashes stay backward-compatible.
            // Trexel renders pin the exact source master-template version.
            if (String.Equals(SourceEntityType, "VirtualTeamMember", StringComparison.OrdinalIgnoreCase))
            {
                content.AppendLine($"sourceCompositionTemplateId={NormalizeHashValue(SourceCompositionTemplate?.Id)}");
                content.AppendLine($"sourceCompositionTemplateVersion={SourceCompositionTemplateVersion}");
            }
            content.AppendLine($"backgroundMediaResourceId={NormalizeHashValue(BackgroundMediaResource?.Id)}");
            content.AppendLine($"backgroundAudioMediaResourceId={NormalizeHashValue(BackgroundAudioMediaResource?.Id)}");
            content.AppendLine($"backgroundAudioVolume={NormalizeHashValue(BackgroundAudioVolume)}");
            content.AppendLine($"backgroundAudioFadeInSeconds={NormalizeHashValue(BackgroundAudioFadeInSeconds)}");
            content.AppendLine($"backgroundAudioFadeOutSeconds={NormalizeHashValue(BackgroundAudioFadeOutSeconds)}");
            content.AppendLine($"loopBackgroundAudio={LoopBackgroundAudio}");

            foreach (var block in (Blocks ?? new List<VideoCompositionBlock>()).OrderBy(block => block.SortOrder).ThenBy(block => block.Id, StringComparer.OrdinalIgnoreCase))
            {
                content.AppendLine("block");
                content.AppendLine($"id={NormalizeHashValue(block.Id)}");
                content.AppendLine($"sourceBlockTemplateId={NormalizeHashValue(block.SourceBlockTemplate?.Id)}");
                content.AppendLine($"key={NormalizeHashValue(block.Key)}");
                content.AppendLine($"type={block.Type}");
                content.AppendLine($"sortOrder={block.SortOrder.ToString(CultureInfo.InvariantCulture)}");
                content.AppendLine($"type={block.Type}");
                content.AppendLine($"role={block.Role}");
                content.AppendLine($"mediaResourceId={NormalizeHashValue(block.MediaResource?.Id)}");
                content.AppendLine($"backgroundMediaResourceId={NormalizeHashValue(block.BackgroundMediaResource?.Id)}");
                content.AppendLine($"backgroundAudioMediaResourceId={NormalizeHashValue(block.BackgroundAudioMediaResource?.Id)}");
                content.AppendLine($"audioMediaResourceId={NormalizeHashValue(block.AudioMediaResource?.Id)}");
                content.AppendLine($"audioVolume={NormalizeHashValue(block.AudioVolume)}");
                content.AppendLine($"audioFadeInSeconds={NormalizeHashValue(block.AudioFadeInSeconds)}");
                content.AppendLine($"audioFadeOutSeconds={NormalizeHashValue(block.AudioFadeOutSeconds)}");
                content.AppendLine($"backgroundAudioVolume={NormalizeHashValue(block.BackgroundAudioVolume)}");
                content.AppendLine($"backgroundAudioFadeInSeconds={NormalizeHashValue(block.BackgroundAudioFadeInSeconds)}");
                content.AppendLine($"backgroundAudioFadeOutSeconds={NormalizeHashValue(block.BackgroundAudioFadeOutSeconds)}");
                content.AppendLine($"loopBackgroundAudio={block.LoopBackgroundAudio}");
                content.AppendLine($"presenterScale={NormalizeHashValue(block.PresenterScale)}");
                content.AppendLine($"presenterPositionX={NormalizeHashValue(block.PresenterPositionX)}");
                content.AppendLine($"presenterPositionY={NormalizeHashValue(block.PresenterPositionY)}");
                if (block.PresenterAutoFit.HasValue || block.PresenterTargetHeightPercent.HasValue || block.PresenterBottomAnchored.HasValue || block.ShowAiGeneratedCharacter.HasValue)
                {
                    content.AppendLine($"presenterAutoFit={block.PresenterAutoFit}");
                    content.AppendLine($"presenterTargetHeightPercent={NormalizeHashValue(block.PresenterTargetHeightPercent)}");
                    content.AppendLine($"presenterBottomAnchored={block.PresenterBottomAnchored}");
                    content.AppendLine($"showAiGeneratedCharacter={block.ShowAiGeneratedCharacter}");
                }
                content.AppendLine($"durationSeconds={NormalizeHashValue(block.DurationSeconds)}");
                content.AppendLine($"fadeInSeconds={NormalizeHashValue(block.FadeInSeconds)}");
                content.AppendLine($"fadeOutSeconds={NormalizeHashValue(block.FadeOutSeconds)}");

                var imageIndex = 0;

                foreach (var image in block.OverlayImages ?? new List<VideoCompositionBlockImage>())
                {
                    content.AppendLine($"image[{imageIndex}]");
                    content.AppendLine($"id={NormalizeHashValue(image.Id)}");
                    content.AppendLine($"mediaResourceId={NormalizeHashValue(image.MediaResource?.Id)}");
                    if (image.UseCompositionImage) content.AppendLine("useCompositionImage=true");
                    content.AppendLine($"scale={NormalizeHashValue(image.Scale)}");
                    content.AppendLine($"positionX={NormalizeHashValue(image.PositionX)}");
                    content.AppendLine($"positionY={NormalizeHashValue(image.PositionY)}");
                    content.AppendLine($"opacity={NormalizeHashValue(image.Opacity)}");
                    content.AppendLine($"delaySeconds={NormalizeHashValue(image.DelaySeconds)}");
                    content.AppendLine($"visibleDurationSeconds={NormalizeHashValue(image.VisibleDurationSeconds)}");
                    content.AppendLine($"fadeInSeconds={NormalizeHashValue(image.FadeInSeconds)}");
                    content.AppendLine($"fadeOutSeconds={NormalizeHashValue(image.FadeOutSeconds)}");
                    imageIndex++;
                }

                var labelIndex = 0;

                foreach (var label in block.CompositionLabels ?? new List<VideoCompositionTextLabel>())
                {
                    content.AppendLine($"label[{labelIndex}]");
                    content.AppendLine($"id={NormalizeHashValue(label.Id)}");
                    content.AppendLine($"text={NormalizeHashValue(label.Text)}");
                    if (!String.IsNullOrWhiteSpace(label.BulletIconKey)) content.AppendLine($"icon={NormalizeHashValue(label.BulletIconKey)}");
                    content.AppendLine($"binding={label.Binding}");
                    if (!String.IsNullOrWhiteSpace(label.TemplateFieldKey))
                        content.AppendLine($"templateFieldKey={Convert.ToBase64String(Encoding.UTF8.GetBytes(label.TemplateFieldKey))}");
                    content.AppendLine($"x={label.X.ToString(CultureInfo.InvariantCulture)}");
                    content.AppendLine($"y={label.Y.ToString(CultureInfo.InvariantCulture)}");
                    content.AppendLine($"fontSize={label.FontSize.ToString(CultureInfo.InvariantCulture)}");
                    content.AppendLine($"bold={label.Bold}");
                    content.AppendLine($"color={NormalizeHashValue(label.Color)}");
                    content.AppendLine($"effect={label.Effect}");
                    content.AppendLine($"effectColor={NormalizeHashValue(label.EffectColor)}");
                    content.AppendLine($"alignment={label.Alignment}");
                    content.AppendLine($"maxWidth={NormalizeHashValue(label.MaxWidth)}");
                    if (label.MinimumFontSize.HasValue || label.MaximumLines.HasValue || label.MaximumTextHeight.HasValue)
                        content.AppendLine($"fit={label.MinimumFontSize}/{label.MaximumLines}/{label.MaximumTextHeight}");
                    content.AppendLine($"delaySeconds={NormalizeHashValue(label.DelaySeconds)}");
                    content.AppendLine($"visibleDurationSeconds={NormalizeHashValue(label.VisibleDurationSeconds)}");
                    content.AppendLine($"fadeInSeconds={NormalizeHashValue(label.FadeInSeconds)}");
                    content.AppendLine($"fadeOutSeconds={NormalizeHashValue(label.FadeOutSeconds)}");

                    labelIndex++;
                }
            }

            using (var sha256 = SHA256.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(content.ToString());
                var hash = sha256.ComputeHash(bytes);

                return BitConverter.ToString(hash).Replace("-", String.Empty).ToLowerInvariant();
            }
        }

        private static string NormalizeHashValue(string value)
        {
            return value?.Trim() ?? String.Empty;
        }

        private static string NormalizeHashValue(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string NormalizeHashValue(double? value)
        {
            return value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : String.Empty;
        }

        private static string NormalizeHashValue(int? value)
        {
            return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : String.Empty;
        }

        public List<string> GetFormFields()
        {
            return new List<string>()
            {
                nameof(Name),
                nameof(Key),
                nameof(Icon),
                nameof(Description),
                nameof(Title),
                nameof(AspectRatio),
                nameof(Subtitle),
                nameof(CallToAction),
                nameof(BackgroundMediaResource),
                nameof(BackgroundAudioMediaResource),
                nameof(BackgroundAudioVolume),
                nameof(BackgroundAudioFadeInSeconds),
                nameof(BackgroundAudioFadeOutSeconds),
                nameof(LoopBackgroundAudio),
                nameof(OutputMediaLibrary),
                nameof(Blocks),
                nameof(SocialMediaPosts)
            };
        }

        public List<string> GetFormFieldsCol2()
        {
            return new List<string>()
            {
                nameof(Status),
                nameof(ReviewStatus),
                nameof(OutputMediaResource),
                nameof(ErrorMessage)
            };
        }

        public void Validate(ValidationResult result)
        {
            if (Status == null)
            {
                result.AddUserError("Video composition status is required.");
            }

            if (BackgroundAudioVolume < 0 || BackgroundAudioVolume > 1)
            {
                result.AddUserError("Video composition background audio volume must be between zero and one.");
            }

            if (BackgroundAudioFadeInSeconds < 0 || BackgroundAudioFadeOutSeconds < 0)
            {
                result.AddUserError("Video composition background audio fade durations cannot be negative.");
            }

            if (Status?.Value != VideoCompositionStatus.Draft && (Blocks == null || Blocks.Count == 0))
            {
                result.AddUserError("At least one video composition block is required.");
                return;
            }

            if (Blocks == null || Blocks.Count == 0)
            {
                return;
            }

            var duplicateKeys = Blocks.Where(block => !String.IsNullOrWhiteSpace(block.Key)).GroupBy(block => block.Key, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
            if (duplicateKeys.Count > 0)
            {
                result.AddUserError($"Video composition block keys must be unique. Duplicate keys: {String.Join(", ", duplicateKeys)}.");
            }

            foreach (var block in Blocks)
            {
                block.Validate(result);

                if (block.SourceBlockTemplate != null && !String.IsNullOrWhiteSpace(block.SourceBlockTemplate.Id))
                {
                    continue;
                }

                var hasSource = block.MediaResource != null && !String.IsNullOrWhiteSpace(block.MediaResource.Id);
                var hasBlockBackground = block.BackgroundMediaResource != null && !String.IsNullOrWhiteSpace(block.BackgroundMediaResource.Id);
                var hasCompositionBackground = BackgroundMediaResource != null && !String.IsNullOrWhiteSpace(BackgroundMediaResource.Id);

                if (block.Role == VideoCompositionBlockRole.Content && !hasSource && !hasBlockBackground && !hasCompositionBackground)
                {
                    result.AddUserError($"Content block '{block.Key}' must reference a media resource or have an effective background media resource.");
                }
            }
        }

        public bool SetStatus(VideoCompositionStatus status)
        {
            if (Status?.Value == status)
            {
                return false;
            }

            Status = EntityHeader<VideoCompositionStatus>.Create(status);
            StatusChangedUtc = UtcTimestamp.Now;

            return true;
        }

        public VideoCompositionSummary CreateSummary()
        {
            var summary = new VideoCompositionSummary
            {
                Status = Status,
                ReviewStatus = ReviewStatus ?? EntityHeader<VideoCompositionReviewStatus>.Create(VideoCompositionReviewStatus.NotReviewed),
                OutputMediaResource = OutputMediaResource,
                BlockCount = Blocks?.Count ?? 0,
                ProductionCodes = AssemblyHistory?.Where(a => !String.IsNullOrWhiteSpace(a?.ProductionCode)).Select(a => a.ProductionCode).Distinct().ToList(),
                TotalDurationSeconds = CalculateKnownDurationSeconds(),
                VimeoVideoUrl = VimeoVideoUrl,
                SourceCompositionTemplate = SourceCompositionTemplate,
                SourceCompositionTemplateVersion = SourceCompositionTemplateVersion > 0 ? SourceCompositionTemplateVersion : (int?)null,
                AssembledTemplateId = AssembledTemplateId,
                AssembledTemplateVersion = AssembledTemplateVersion,
                AssemblyStage = AssemblyState?.Stage.ToString(),
                PublishedTemplateId = PublishedTemplateId,
                PublishedTemplateVersion = PublishedTemplateVersion,
                SubmittedUtc = SubmittedUtc,
                CompletedUtc = CompletedUtc,
                DefaultLocale = DefaultLocale,
                IsReady = IsReady,
                IsCurrent = IsCurrent,
                StatusChangedUtc = StatusChangedUtc,
            };

            summary.Populate(this);
            return summary;
        }

        ISummaryData ISummaryFactory.CreateSummary()
        {
            return CreateSummary();
        }

        private int? CalculateKnownDurationSeconds()
        {
            if (Blocks == null || Blocks.Count == 0 || Blocks.Any(block => !block.DurationSeconds.HasValue))
            {
                return null;
            }

            return Convert.ToInt32(Math.Ceiling(Blocks.Sum(block => block.DurationSeconds.Value)));
        }
    }

    [EntityDescription(MediaServicesDomain.MediaServices, MediaServicesResources.Names.VideoCompositionBlock_Title, MediaServicesResources.Names.VideoCompositionBlock_Help, MediaServicesResources.Names.VideoCompositionBlock_Description, EntityDescriptionAttribute.EntityTypes.SimpleModel, typeof(MediaServicesResources),
        Icon: "lago-icon://system/nuvos-semantic-icon/video-production-default", FactoryUrl: "/api/media/videocomposition/block/factory")]
    public sealed class VideoCompositionBlock : IFormDescriptor
    {
        public VideoCompositionBlock()
        {
            Id = Guid.NewGuid().ToId();
            PresenterScale = 1.0;
            PresenterPositionX = 0.5;
            PresenterPositionY = 0.5;
        }

        public string Id { get; set; }

        // Null for a standalone copied block; set for a live block-template reference.
        public EntityHeader SourceBlockTemplate { get; set; }
        public EntityHeader CustomizedFromTemplate { get; set; }
        public string BlockTemplateRevision { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_Key, FieldType: FieldTypes.Text, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public string Key { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_SortOrder, FieldType: FieldTypes.Integer, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public int SortOrder { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_Type, FieldType: FieldTypes.Picker, EnumType: typeof(VideoCompositionBlockType), ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public VideoCompositionBlockType Type { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_Role, FieldType: FieldTypes.Picker, EnumType: typeof(VideoCompositionBlockRole), ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public VideoCompositionBlockRole Role { get; set; }

        public string ContentIntent { get; set; }

        public EntityHeader<VideoCompositionBlockVisualFocus> VisualFocus { get; set; } = EntityHeader<VideoCompositionBlockVisualFocus>.Create(VideoCompositionBlockVisualFocus.Unspecified);

        public EntityHeader<VideoCompositionBlockEmphasis> Emphasis { get; set; } = EntityHeader<VideoCompositionBlockEmphasis>.Create(VideoCompositionBlockEmphasis.Unspecified);

        public string DesignGuidance { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_MediaResource, FieldType: FieldTypes.EntityHeaderPicker, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public EntityHeader MediaResource { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_AudioMediaResource, FieldType: FieldTypes.EntityHeaderPicker, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public EntityHeader AudioMediaResource { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_AudioVolume, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double AudioVolume { get; set; } = 1.0;

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_AudioFadeInSeconds, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double AudioFadeInSeconds { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_AudioFadeOutSeconds, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double AudioFadeOutSeconds { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_MediaResourceFileName, FieldType: FieldTypes.Text, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: false)]
        public string MediaResourceFileName { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_MediaResourceMimeType, FieldType: FieldTypes.Text, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: false)]
        public string MediaResourceMimeType { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_BackgroundMediaResource, FieldType: FieldTypes.EntityHeaderPicker, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public EntityHeader BackgroundMediaResource { get; set; }

        public EntityHeader BackgroundAudioMediaResource { get; set; }

        public double BackgroundAudioVolume { get; set; } = 0.20;

        public double BackgroundAudioFadeInSeconds { get; set; }

        public double BackgroundAudioFadeOutSeconds { get; set; }

        public bool LoopBackgroundAudio { get; set; } = true;

        public List<VideoCompositionBlockImage> OverlayImages { get; set; } = new List<VideoCompositionBlockImage>();
        public List<VideoCompositionTemplateField> TemplateFields { get; set; } = new List<VideoCompositionTemplateField>();

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_PresenterScale, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public double PresenterScale { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_PresenterPositionX, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public double PresenterPositionX { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_PresenterPositionY, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public double PresenterPositionY { get; set; }

        // Null preserves the framing behavior of existing documents.
        public bool? PresenterAutoFit { get; set; }
        public double? PresenterTargetHeightPercent { get; set; }
        public bool? PresenterBottomAnchored { get; set; }
        // Legacy render metadata; disclosure is now authored as an ordinary template label.
        public bool? ShowAiGeneratedCharacter { get; set; }

        public string ThumbnailUrl { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_DurationSeconds, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double? DurationSeconds { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_FadeInSeconds, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double FadeInSeconds { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_FadeOutSeconds, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double FadeOutSeconds { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionBlock_Labels, FieldType: FieldTypes.ChildListInline, ChildListDisplayMembers: "text,fontSize,alignment", ChildListDisplayMember: nameof(VideoCompositionTextLabel.Text), IsReferenceField: false, FactoryUrl: "/api/media/videocomposition/label/factory", ResourceType: typeof(MediaServicesResources), IsUserEditable: true)]
        public List<VideoCompositionTextLabel> CompositionLabels { get; set; } = new List<VideoCompositionTextLabel>();

        public List<string> GetFormFields()
        {
            return new List<string>()
            {
                nameof(Key),
                nameof(SortOrder),
                nameof(Type),
                nameof(Role),
                nameof(ContentIntent),
                nameof(VisualFocus),
                nameof(Emphasis),
                nameof(DesignGuidance),
                nameof(MediaResource),
                nameof(AudioMediaResource),
                nameof(AudioVolume),
                nameof(AudioFadeInSeconds),
                nameof(AudioFadeOutSeconds),
                nameof(MediaResourceFileName),
                nameof(MediaResourceMimeType),
                nameof(BackgroundMediaResource),
                nameof(BackgroundAudioMediaResource),
                nameof(BackgroundAudioVolume),
                nameof(BackgroundAudioFadeInSeconds),
                nameof(BackgroundAudioFadeOutSeconds),
                nameof(LoopBackgroundAudio),
                nameof(OverlayImages),
                nameof(PresenterScale),
                nameof(PresenterPositionX),
                nameof(PresenterPositionY),
                nameof(DurationSeconds),
                nameof(FadeInSeconds),
                nameof(FadeOutSeconds),
                nameof(CompositionLabels)
            };
        }

        public void Validate(ValidationResult result)
        {
            if (String.IsNullOrWhiteSpace(Id))
            {
                result.AddUserError("Every video composition block must have an ID.");
            }

            if (String.IsNullOrWhiteSpace(Key))
            {
                result.AddUserError("Every video composition block must have a key.");
            }

            if (SourceBlockTemplate != null && !String.IsNullOrWhiteSpace(SourceBlockTemplate.Id))
            {
                return; // Resolved template content is validated during assembly preparation.
            }

            if (Role != VideoCompositionBlockRole.Content && (MediaResource == null || String.IsNullOrWhiteSpace(MediaResource.Id)))
            {
                result.AddUserError($"Video composition block '{Key}' must reference a media resource.");
            }

            if (Role == VideoCompositionBlockRole.Content &&
                Type != VideoCompositionBlockType.Video && Type != VideoCompositionBlockType.ImageAudio)
            {
                result.AddUserError($"Content block '{Key}' must be a video or image-with-audio block.");
            }

            if (Role == VideoCompositionBlockRole.Content &&
                (MediaResource == null || String.IsNullOrWhiteSpace(MediaResource.Id)) &&
                (!DurationSeconds.HasValue || DurationSeconds.Value <= 0))
            {
                result.AddUserError($"Content block '{Key}' must have a duration greater than zero when it does not reference a source media resource.");
            }

            if (FadeInSeconds < 0 || FadeOutSeconds < 0)
            {
                result.AddUserError($"Video composition block '{Key}' cannot have negative fade durations.");
            }

            if (Type == VideoCompositionBlockType.ImageAudio)
            {
                if (MediaResource == null || String.IsNullOrWhiteSpace(MediaResource.Id))
                {
                    result.AddUserError($"Image + Audio block '{Key}' must reference an image media resource.");
                }

                if (AudioMediaResource == null || String.IsNullOrWhiteSpace(AudioMediaResource.Id))
                {
                    result.AddUserError($"Image + Audio block '{Key}' must reference a narration audio media resource.");
                }

                if (AudioVolume < 0 || AudioVolume > 1)
                {
                    result.AddUserError($"Image + Audio block '{Key}' audio volume must be between zero and one.");
                }

                if (AudioFadeInSeconds < 0 || AudioFadeOutSeconds < 0)
                {
                    result.AddUserError($"Image + Audio block '{Key}' audio fades cannot be negative.");
                }

                if (BackgroundMediaResource != null && !String.IsNullOrWhiteSpace(BackgroundMediaResource.Id))
                {
                    result.AddUserError($"Image + Audio block '{Key}' cannot configure a presenter background override.");
                }
            }

            if (BackgroundAudioVolume < 0 || BackgroundAudioVolume > 1)
            {
                result.AddUserError($"Video composition block '{Key}' background audio volume must be between zero and one.");
            }

            if (BackgroundAudioFadeInSeconds < 0 || BackgroundAudioFadeOutSeconds < 0)
            {
                result.AddUserError($"Video composition block '{Key}' cannot have negative background audio fade durations.");
            }

            foreach (var image in OverlayImages ?? new List<VideoCompositionBlockImage>())
            {
                image.Validate(result, Key);
            }

            if (PresenterTargetHeightPercent.HasValue && (PresenterTargetHeightPercent.Value <= 0 || PresenterTargetHeightPercent.Value > 100 || double.IsNaN(PresenterTargetHeightPercent.Value)))
                result.AddUserError($"Video composition block '{Key}' presenter target height must be greater than zero and at most 100 percent.");

            if (PresenterScale <= 0)
            {
                result.AddUserError($"Video composition block '{Key}' presenter scale must be greater than zero.");
            }

            if (PresenterPositionX < 0 || PresenterPositionX > 1)
            {
                result.AddUserError($"Video composition block '{Key}' presenter X position must be between zero and one.");
            }

            if (PresenterPositionY < 0 || PresenterPositionY > 1)
            {
                result.AddUserError($"Video composition block '{Key}' presenter Y position must be between zero and one.");
            }

            if (Type == VideoCompositionBlockType.Image && BackgroundMediaResource != null && !String.IsNullOrWhiteSpace(BackgroundMediaResource.Id))
            {
                result.AddUserError($"Image block '{Key}' cannot configure a presenter background override.");
            }

            if (Type == VideoCompositionBlockType.Image && (!DurationSeconds.HasValue || DurationSeconds.Value <= 0))
            {
                result.AddUserError($"Image block '{Key}' must have a duration greater than zero.");
            }

            // Image + Audio duration is derived from the narration resource during assembly
            // unless an explicit duration override is supplied.
            if (Type == VideoCompositionBlockType.ImageAudio && DurationSeconds.HasValue && DurationSeconds.Value <= 0)
            {
                result.AddUserError($"Image + Audio block '{Key}' must use a positive duration when an override is supplied.");
            }

            var templateKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in TemplateFields ?? new List<VideoCompositionTemplateField>())
            {
                if (field == null || String.IsNullOrWhiteSpace(field.Key) || String.IsNullOrWhiteSpace(field.Title))
                    result.AddUserError($"Template fields on block '{Key}' require a key and display title.");
                else if (!templateKeys.Add(field.Key))
                    result.AddUserError($"Template field '{field.Key}' is duplicated on block '{Key}'.");
            }
            foreach (var label in CompositionLabels ?? new List<VideoCompositionTextLabel>())
            {
                label.Validate(result, Key);
                if (!String.IsNullOrWhiteSpace(label.TemplateFieldKey) && !templateKeys.Contains(label.TemplateFieldKey))
                    result.AddUserError($"Label on block '{Key}' references undeclared field '{label.TemplateFieldKey}'.");
            }
        }
    }

    public sealed class VideoCompositionTemplateField
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string DefaultValue { get; set; }
    }

    public sealed class VideoCompositionBlockImage
    {
        public VideoCompositionBlockImage()
        {
            Id = Guid.NewGuid().ToId();
        }

        public string Id { get; set; }
        public EntityHeader MediaResource { get; set; }
        public bool UseCompositionImage { get; set; }
        public double Scale { get; set; } = 0.25;
        public double PositionX { get; set; } = 0.5;
        public double PositionY { get; set; } = 0.5;
        public double Opacity { get; set; } = 1.0;
        public double DelaySeconds { get; set; }
        public double? VisibleDurationSeconds { get; set; }
        public double FadeInSeconds { get; set; }
        public double FadeOutSeconds { get; set; }

        public void Validate(ValidationResult result, string blockKey)
        {
            if (!UseCompositionImage && (MediaResource == null || String.IsNullOrWhiteSpace(MediaResource.Id)))
            {
                result.AddUserError($"An image on block '{blockKey}' must reference a media resource.");
            }

            if (Scale <= 0)
            {
                result.AddUserError($"An image on block '{blockKey}' must have a scale greater than zero.");
            }

            if (PositionX < 0 || PositionX > 1 || PositionY < 0 || PositionY > 1)
            {
                result.AddUserError($"An image on block '{blockKey}' must use positions between zero and one.");
            }

            if (Opacity < 0 || Opacity > 1)
            {
                result.AddUserError($"An image on block '{blockKey}' opacity must be between zero and one.");
            }

            if (DelaySeconds < 0 || FadeInSeconds < 0 || FadeOutSeconds < 0)
            {
                result.AddUserError($"An image on block '{blockKey}' cannot have negative timing values.");
            }

            if (VisibleDurationSeconds.HasValue && VisibleDurationSeconds.Value <= 0)
            {
                result.AddUserError($"An image on block '{blockKey}' must have a visible duration greater than zero.");
            }
        }
    }

    [EntityDescription(MediaServicesDomain.MediaServices, MediaServicesResources.Names.VideoCompositionTextLabel_Title, MediaServicesResources.Names.VideoCompositionTextLabel_Help, MediaServicesResources.Names.VideoCompositionTextLabel_Description, EntityDescriptionAttribute.EntityTypes.SimpleModel, typeof(MediaServicesResources),
        Icon: "lago-icon://system/nuvos-semantic-icon/video-production-default", FactoryUrl: "/api/media/videocomposition/label/factory")]
    public sealed class VideoCompositionTextLabel : IFormDescriptor
    {
        public string BulletIconKey { get; set; }

        public VideoCompositionTextLabel()
        {
            Id = Guid.NewGuid().ToId();
        }

        public string Id { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_Text, FieldType: FieldTypes.MultiLineText, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public string Text { get; set; }

        public VideoCompositionLabelBinding Binding { get; set; }
        public string TemplateFieldKey { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_X, FieldType: FieldTypes.Integer, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public int X { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_Y, FieldType: FieldTypes.Integer, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public int Y { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_FontSize, FieldType: FieldTypes.Integer, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public int FontSize { get; set; } = 48;
        public int? MinimumFontSize { get; set; }
        public int? MaximumLines { get; set; }
        public int? MaximumTextHeight { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_Bold, FieldType: FieldTypes.CheckBox, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public bool Bold { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_Color, FieldType: FieldTypes.Text, ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public string Color { get; set; } = "#FFFFFF";

        public VideoCompositionTextEffect Effect { get; set; } = VideoCompositionTextEffect.None;

        public string EffectColor { get; set; } = "#000000";

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_Alignment, FieldType: FieldTypes.Picker, EnumType: typeof(VideoCompositionTextAlignment), ResourceType: typeof(MediaServicesResources), IsRequired: true, IsUserEditable: true)]
        public VideoCompositionTextAlignment Alignment { get; set; } = VideoCompositionTextAlignment.Left;

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_MaxWidth, FieldType: FieldTypes.Integer, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public int? MaxWidth { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_DelaySeconds, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double DelaySeconds { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_VisibleDurationSeconds, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double? VisibleDurationSeconds { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_FadeInSeconds, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double FadeInSeconds { get; set; }

        [FormField(LabelResource: MediaServicesResources.Names.VideoCompositionTextLabel_FadeOutSeconds, FieldType: FieldTypes.Decimal, ResourceType: typeof(MediaServicesResources), IsRequired: false, IsUserEditable: true)]
        public double FadeOutSeconds { get; set; }

        public List<string> GetFormFields()
        {
            return new List<string>()
            {
                nameof(Text),
                nameof(Binding),
                nameof(X),
                nameof(Y),
                nameof(FontSize),
                nameof(Bold),
                nameof(Color),
                nameof(Effect),
                nameof(EffectColor),
                nameof(Alignment),
                nameof(MaxWidth),
                nameof(DelaySeconds),
                nameof(VisibleDurationSeconds),
                nameof(FadeInSeconds),
                nameof(FadeOutSeconds)
            };
        }

        public void Validate(ValidationResult result, string blockKey)
        {
            if (String.IsNullOrWhiteSpace(Text) && String.IsNullOrWhiteSpace(TemplateFieldKey))
            {
                result.AddUserError($"A label on block '{blockKey}' does not contain text.");
            }

            if (FontSize <= 0)
            {
                result.AddUserError($"A label on block '{blockKey}' must have a font size greater than zero.");
            }

            if (DelaySeconds < 0 || FadeInSeconds < 0 || FadeOutSeconds < 0)
            {
                result.AddUserError($"A label on block '{blockKey}' cannot have negative timing values.");
            }

            if (VisibleDurationSeconds.HasValue && VisibleDurationSeconds.Value <= 0)
            {
                result.AddUserError($"A label on block '{blockKey}' must have a visible duration greater than zero.");
            }

            if (String.IsNullOrWhiteSpace(Color) || Color.Length != 7 || Color[0] != '#')
            {
                result.AddUserError($"A label on block '{blockKey}' must use a six-digit hexadecimal color such as #FFFFFF.");
            }

            if (Effect != VideoCompositionTextEffect.None &&
                (String.IsNullOrWhiteSpace(EffectColor) || EffectColor.Length != 7 || EffectColor[0] != '#'))
            {
                result.AddUserError($"A label effect on block '{blockKey}' must use a six-digit hexadecimal color such as #000000.");
            }
        }
    }

    public sealed class AssemblyBlockSnapshot
    {
        public string BlockId { get; set; }
        public string TemplateId { get; set; }
        public string TemplateName { get; set; }
        public string TemplateRevision { get; set; }
        public string TemplateHash { get; set; }
    }

    public sealed class VideoCompositionOperationReference
    {
        public string TemplateId { get; set; }
        public string TemplateName { get; set; }
        public int? TemplateVersion { get; set; }
        public string ProcessorVersion { get; set; }
        public string ProductionCode { get; set; }
        public string WorkerInstance { get; set; }
        public string StartedUtc { get; set; }
        public string RevisionId { get; set; }
        public string EngineeringOperationId { get; set; }
        public string RequestId { get; set; }
        public string AttemptId { get; set; }
        public string Kind { get; set; }
        public string RequestedUtc { get; set; }
        public string MediaResourceId { get; set; }
        public string ProviderAssetId { get; set; }
        public string Outcome { get; set; }
        public string CompletedUtc { get; set; }
        public int BlockCount { get; set; }
        public List<AssemblyBlockSnapshot> BlockSnapshots { get; set; }
    }

    public sealed class VideoCompositionAssemblyState
    {
        public string EngineeringOperationId { get; set; }
        public string RequestId { get; set; }

        public string AttemptId { get; set; }

        public string ContractVersion { get; set; }

        public VideoCompositionAssemblyStage Stage { get; set; }

        public int? PercentComplete { get; set; }

        public string Message { get; set; }

        public long LastSequence { get; set; }

        public long? BytesCompleted { get; set; }

        public long? BytesTotal { get; set; }

        public int? ProcessedDurationSeconds { get; set; }

        public int? TotalDurationSeconds { get; set; }

        public long? OutputSizeBytes { get; set; }

        public int? OutputDurationSeconds { get; set; }

        public string OutputSha256 { get; set; }

        public string StartedUtc { get; set; }

        public string LastUpdatedUtc { get; set; }

        public string CompletedUtc { get; set; }

        public string ErrorMessage { get; set; }
    }

    /// <summary>
    /// A lightweight reference from a composition to an independent Campaigns SocialMediaPost.
    /// The post owns its content and lifecycle; this record only captures provenance on the composition.
    /// </summary>
    public class VideoCompositionSocialMediaPostReference
    {
        public EntityHeader Post { get; set; }

        public string Locale { get; set; }

        public string AddedUtc { get; set; }

        public EntityHeader AddedBy { get; set; }
    }

    /// <summary>
    /// Request to create a standalone social post from a media resource.
    /// MediaServices owns the contract; a downstream module supplies the implementation.
    /// </summary>
    public class SocialMediaPostCreationRequest
    {
        public string Name { get; set; }

        public string Content { get; set; }

        public string Locale { get; set; }

        public EntityHeader Media { get; set; }
    }

    [EntityDescription(MediaServicesDomain.MediaServices, MediaServicesResources.Names.VideoCompositions_Title, MediaServicesResources.Names.VideoComposition_Help, MediaServicesResources.Names.VideoComposition_Description,
        EntityDescriptionAttribute.EntityTypes.Dto, typeof(MediaServicesResources), Icon: "lago-icon://system/nuvos-semantic-icon/video-production-default",
        ListUIUrl: "/contentmanagement/videocompositions", EditUIUrl: "/contentmanagement/videocomposition/{id}", CreateUIUrl: "/contentmanagement/videocomposition/add",
        PreviewUIUrl: "/contentmanagement/videocomposition/{id}",
        GetListUrl: "/api/media/videocompositions", SaveUrl: "/api/media/videocomposition", GetUrl: "/api/media/videocomposition/{id}", FactoryUrl: "/api/media/videocomposition/factory", DeleteUrl: "/api/media/videocomposition/{id}")]
    public class VideoCompositionSummary : SummaryData
    {
        public EntityHeader SourceCompositionTemplate { get; set; }
        public int? SourceCompositionTemplateVersion { get; set; }
        public string AssembledTemplateId { get; set; }
        public int? AssembledTemplateVersion { get; set; }
        public string AssemblyStage { get; set; }

        public List<string> ProductionCodes { get; set; }
        public string PublishedTemplateId { get; set; }
        public int? PublishedTemplateVersion { get; set; }
        public EntityHeader<VideoCompositionStatus> Status { get; set; }

        public EntityHeader<VideoCompositionReviewStatus> ReviewStatus { get; set; } = EntityHeader<VideoCompositionReviewStatus>.Create(VideoCompositionReviewStatus.NotReviewed);

        public EntityHeader OutputMediaResource { get; set; }

        public int BlockCount { get; set; }

        public string DefaultLocale { get; set; }

        public EntityHeader<VideoProductionAspectRatio> AspectRatio { get; set; }

        public bool IsReady { get; set; }

        public bool IsCurrent { get; set; }

        public string StatusChangedUtc { get; set; }

        public int? TotalDurationSeconds { get; set; }

        public string VimeoVideoUrl { get; set; }

        public string SubmittedUtc { get; set; }

        public string CompletedUtc { get; set; }
    }
}