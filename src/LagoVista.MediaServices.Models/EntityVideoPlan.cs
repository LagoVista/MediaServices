using System;
using System.Linq;

namespace LagoVista.MediaServices.Models
{
    public enum EntityVideoStep { Done, PreparePresenter, ApplyTemplate, Assemble, Publish, UpdateUrl, NeedsPresenter }

    public sealed class EntityVideoPlan
    {
        public const int MaximumConcurrentAssemblies = 2;
        public const string AssemblyCapacityWaitMessage = "Waiting for assembly capacity (maximum two assemblies).";
        // The final callback stamps the attempt's CompletedUtc. Applying a newer template
        // deliberately resets composition status/readiness, but preserves that terminal attempt.
        // Freshness is evaluated separately using the current and produced input fingerprints.
        public static bool ProcessorCompletionRecorded(VideoComposition composition) =>
            composition?.AssemblyState?.Stage == VideoCompositionAssemblyStage.Completed &&
            (composition.Status?.Value == VideoCompositionStatus.Completed ||
             !String.IsNullOrWhiteSpace(composition.AssemblyState.CompletedUtc));

        public static bool PresenterReady(VideoProductionStatus? status, string mediaId) =>
            (status == VideoProductionStatus.ProviderVideoReady || status == VideoProductionStatus.Completed) &&
            !String.IsNullOrWhiteSpace(mediaId);

        public static EntityVideoCompositionDeliverable CapabilityDeliverable(EntityVideoCompositionInfo info, bool portrait) =>
            info?.Deliverables?.LastOrDefault(d => d.Key?.StartsWith(
                "capability-" + (portrait ? "portrait" : "landscape") + "-", StringComparison.OrdinalIgnoreCase) == true);

        public static bool CapabilityMediaReady(EntityVideoCompositionDeliverable binding) =>
            binding != null && (binding.Composition?.Id != null ||
                (binding.VideoProduction?.Id != null && binding.NarrationState == "Completed"));

        public static bool PreparedCapability(VideoComposition composition) =>
            composition?.SourceEntityType == "BusinessCapability" &&
            composition.Blocks?.Count(b => b.Role == VideoCompositionBlockRole.Content &&
                b.Type == VideoCompositionBlockType.Video && !String.IsNullOrWhiteSpace(b.MediaResource?.Id)) == 1 &&
            composition.Blocks.Any(b => b.Type == VideoCompositionBlockType.ImageAudio &&
                b.Key?.StartsWith("capability-slide-", StringComparison.Ordinal) == true) &&
            composition.Blocks.Where(b => b.Type == VideoCompositionBlockType.ImageAudio &&
                b.Key?.StartsWith("capability-slide-", StringComparison.Ordinal) == true)
                .All(b => !String.IsNullOrWhiteSpace(b.AudioMediaResource?.Id));

        public bool Complete { get; private set; }
        public bool Current { get; private set; }
        public EntityVideoStep Next { get; private set; }

        public static string VimeoId(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                !uri.IsDefaultPort || uri.UserInfo.Length != 0) return null;
            var pattern = uri.Host == "player.vimeo.com" ? @"^/video/([0-9]+)/?$" :
                uri.Host == "vimeo.com" || uri.Host == "www.vimeo.com" ? @"^/([0-9]+)(?:/[a-zA-Z0-9]+)?/?$" : null;
            if (pattern == null) return null;
            var match = System.Text.RegularExpressions.Regex.Match(uri.AbsolutePath, pattern);
            return match.Success ? match.Groups[1].Value : null;
        }

        public static string TemplateKey(string type, bool portrait) => type switch
        {
            "VirtualTeamMember" => portrait ? "vct6359860906d743bc90b972303de6c5bd" : "vctc761408159194bf79c0e352862eb83d2",
            "BusinessCapability" => portrait ? "vct9ff77078eb0945b1b695e11aba6de27d" : "vct9fc01c198cd8433283383cfded5f75f0",
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };

        public static VideoAvatarLook ResolveLook(VideoAvatar avatar, string selectedId)
        {
            var matches = avatar?.Looks?.Where(x => x.IsActive &&
                (String.IsNullOrWhiteSpace(selectedId) ? x.IsPrimary : x.Id == selectedId)).Take(2).ToArray();
            return matches?.Length == 1 ? matches[0] : null;
        }

        public static EntityVideoPlan EvaluatePostPresenter(string url, VideoComposition composition, string templateId,
            int version, bool presenterReady, bool outputReady)
        {
            var plan = Evaluate(url, composition, templateId, version, presenterReady, outputReady, false);
            if (plan.Next == EntityVideoStep.PreparePresenter) plan.Next = EntityVideoStep.NeedsPresenter;
            return plan;
        }

        public static bool RequiresReview(VideoComposition composition, string templateId) =>
            composition != null &&
            ((!String.IsNullOrWhiteSpace(composition.SourceCompositionTemplate?.Id) && composition.SourceCompositionTemplate.Id != templateId) ||
            (VimeoId(composition.VimeoVideoUrl) != null && (String.IsNullOrWhiteSpace(composition.PublishedTemplateId) || !(composition.PublishedTemplateVersion > 0))));

        public static EntityVideoPlan Evaluate(string url, VideoComposition composition, string templateId,
            int version, bool presenterReady, bool outputReady, bool templatesOnly)
        {
            if (String.IsNullOrWhiteSpace(templateId)) throw new ArgumentException("Template is required.", nameof(templateId));
            var plan = new EntityVideoPlan { Complete = VimeoId(url) != null && url == composition?.VimeoVideoUrl };
            var published = VimeoId(composition?.VimeoVideoUrl) != null && composition.IsPublishedTemplateCurrent(templateId, version);
            plan.Current = published && String.Equals(url, composition.VimeoVideoUrl, StringComparison.Ordinal);
            if (plan.Current || (templatesOnly && composition == null)) return plan;
            if (published) plan.Next = EntityVideoStep.UpdateUrl;
            else if (outputReady && composition?.AssembledTemplateId == templateId && composition.AssembledTemplateVersion == version)
                plan.Next = EntityVideoStep.Publish;
            else if (composition?.SourceCompositionTemplate?.Id == templateId && composition.SourceCompositionTemplateVersion == version && presenterReady)
                plan.Next = EntityVideoStep.Assemble;
            else if (presenterReady) plan.Next = EntityVideoStep.ApplyTemplate;
            else plan.Next = templatesOnly ? EntityVideoStep.NeedsPresenter : EntityVideoStep.PreparePresenter;
            return plan;
        }
    }
}
