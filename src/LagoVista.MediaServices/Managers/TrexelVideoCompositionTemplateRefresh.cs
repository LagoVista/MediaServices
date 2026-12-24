using LagoVista.MediaServices.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.MediaServices.Managers
{
    /// <summary>
    /// Materializes the latest standard composition template for a Trexel without changing
    /// its costly, already-produced presenter media. This is deliberately scoped to
    /// VirtualTeamMember compositions; standalone compositions keep their local blocks.
    /// Block-template references within the master remain live at assembly time.
    /// </summary>
    public static class TrexelVideoCompositionTemplateRefresh
    {
        // Stable semantic slot: a Trexel-specific image overlaid mid-presenter.
        // It belongs to the composition, not the master scene template.
        public const string SupportingGraphicOverlaySlot = "A17E0000000000000000000000000201";

        /// <summary>
        /// Apply only the supporting graphic owned by this Trexel composition.
        /// All other artwork/overlays continue to come from the current master.
        /// Also used after live presenter block-template resolution at assembly time.
        /// </summary>
        public static void OverlaySupportingGraphic(VideoCompositionBlock target, VideoCompositionBlock existing)
        {
            if (target == null || existing == null) return;

            var graphic = existing.OverlayImages?.FirstOrDefault(image =>
                image != null && String.Equals(image.Id, SupportingGraphicOverlaySlot, StringComparison.OrdinalIgnoreCase));
            if (graphic == null) return;

            target.OverlayImages = target.OverlayImages ?? new List<VideoCompositionBlockImage>();
            target.OverlayImages.RemoveAll(image => image != null &&
                String.Equals(image.Id, SupportingGraphicOverlaySlot, StringComparison.OrdinalIgnoreCase));
            target.OverlayImages.Add(JsonConvert.DeserializeObject<VideoCompositionBlockImage>(
                JsonConvert.SerializeObject(graphic)));
        }

        /// <summary>
        /// Switch an existing Trexel composition to another approved master template,
        /// preserving its identity, presenter media, supporting graphic, and output
        /// history. The new blocks are staged in memory; reject a broken template
        /// without changing the persisted source-template binding.
        /// </summary>
        public static void PreservePresenterTimeline(VideoCompositionBlock target, VideoCompositionBlock existing)
        {
            target.MediaResource = existing.MediaResource;
            target.MediaResourceFileName = existing.MediaResourceFileName;
            target.MediaResourceMimeType = existing.MediaResourceMimeType;
            target.ThumbnailUrl = existing.ThumbnailUrl;
            target.DurationSeconds = existing.DurationSeconds;
            target.FadeInSeconds = existing.FadeInSeconds;
            target.FadeOutSeconds = existing.FadeOutSeconds;
            if (!target.PresenterAutoFit.HasValue && existing.PresenterAutoFit.HasValue) CopyPresenterLayout(target, existing);
            if (!String.IsNullOrWhiteSpace(existing.BackgroundMediaResource?.Id))
                target.BackgroundMediaResource = existing.BackgroundMediaResource;
            if (!String.IsNullOrWhiteSpace(existing.BackgroundAudioMediaResource?.Id))
            {
                target.BackgroundAudioMediaResource = existing.BackgroundAudioMediaResource;
                target.BackgroundAudioVolume = existing.BackgroundAudioVolume;
                target.BackgroundAudioFadeInSeconds = existing.BackgroundAudioFadeInSeconds;
                target.BackgroundAudioFadeOutSeconds = existing.BackgroundAudioFadeOutSeconds;
                target.LoopBackgroundAudio = existing.LoopBackgroundAudio;
            }
            if (existing.ShowAiGeneratedCharacter.HasValue) target.ShowAiGeneratedCharacter = existing.ShowAiGeneratedCharacter;
            // A manually positioned disclosure is authored content, not the automatic slot.
            var disclosure = existing.CompositionLabels?.FirstOrDefault(TrexelVideoDisclosurePolicy.IsCustomPresenterDisclosure);
            if (disclosure != null)
            {
                target.CompositionLabels = target.CompositionLabels ?? new List<VideoCompositionTextLabel>();
                target.CompositionLabels.RemoveAll(label => TrexelVideoDisclosurePolicy.IsCustomPresenterDisclosure(label) ||
                    String.Equals(label?.Id, disclosure.Id, StringComparison.OrdinalIgnoreCase));
                target.CompositionLabels.Add(JsonConvert.DeserializeObject<VideoCompositionTextLabel>(JsonConvert.SerializeObject(disclosure)));
            }
            target.OverlayImages = target.OverlayImages ?? new List<VideoCompositionBlockImage>();
            foreach (var image in existing.OverlayImages ?? new List<VideoCompositionBlockImage>())
            {
                if (image == null || !(image.Id == SupportingGraphicOverlaySlot || image.DelaySeconds > 0 ||
                    image.VisibleDurationSeconds.HasValue || image.FadeInSeconds > 0 || image.FadeOutSeconds > 0)) continue;
                target.OverlayImages.RemoveAll(item => item != null && String.Equals(item.Id, image.Id, StringComparison.OrdinalIgnoreCase));
                target.OverlayImages.Add(JsonConvert.DeserializeObject<VideoCompositionBlockImage>(JsonConvert.SerializeObject(image)));
            }
        }

        public static void CopyPresenterLayout(VideoCompositionBlock target, VideoCompositionBlock existing)
        {
            target.PresenterAutoFit = existing.PresenterAutoFit;
            target.PresenterTargetHeightPercent = existing.PresenterTargetHeightPercent;
            target.PresenterBottomAnchored = existing.PresenterBottomAnchored;
            target.PresenterScale = existing.PresenterScale;
            target.PresenterPositionX = existing.PresenterPositionX;
            target.PresenterPositionY = existing.PresenterPositionY;
            target.ShowAiGeneratedCharacter = existing.ShowAiGeneratedCharacter;
        }

        public static string ApplySelectedTemplate(VideoComposition composition, VideoCompositionTemplate template)
        {
            if (composition == null)
                return "The Trexel video composition is required.";
            if (template == null)
                return "The selected video composition template is missing.";
            if (!TrexelVideoDisclosurePolicy.AppliesTo(composition))
                return "Only Trexel compositions support changing their source master template.";

            var previousSource = composition.SourceCompositionTemplate;
            composition.SourceCompositionTemplate = LagoVista.Core.Models.EntityHeader.Create(template.Id, template.Name);
            var error = Apply(composition, template);
            if (!String.IsNullOrWhiteSpace(error))
                composition.SourceCompositionTemplate = previousSource;

            return error;
        }

        public static string Apply(VideoComposition composition, VideoCompositionTemplate template)
        {
            if (!TrexelVideoDisclosurePolicy.AppliesTo(composition))
                return null;

            if (template == null || !template.IsActive)
                return "The Trexel's source video composition template is missing or inactive.";

            if (!String.Equals(composition.SourceCompositionTemplate?.Id, template.Id, StringComparison.OrdinalIgnoreCase))
                return "The selected template does not match this Trexel video composition.";

            var blocks = template.Blocks;
            if (blocks == null || blocks.Count != 3 ||
                blocks.Count(block => block.Role == VideoCompositionBlockRole.Intro) != 1 ||
                blocks.Count(block => block.Role == VideoCompositionBlockRole.Content) != 1 ||
                blocks.Count(block => block.Role == VideoCompositionBlockRole.CallToAction) != 1)
                return "The standard Trexel video template must have exactly one opening, presenter, and closing block.";

            var currentContent = composition.Blocks?.SingleOrDefault(block => block.Role == VideoCompositionBlockRole.Content);
            if (currentContent == null)
                return "The existing Trexel composition is missing its presenter block.";

            // Fresh design, placeholders, background and closing copy from the ONE master.
            // Keep stable composition block identities and only the produced video media.
            var freshBlocks = JsonConvert.DeserializeObject<List<VideoCompositionBlock>>(
                JsonConvert.SerializeObject(blocks));
            foreach (var newBlock in freshBlocks)
            {
                var existing = composition.Blocks?.FirstOrDefault(block => block.Role == newBlock.Role);
                if (existing != null && !String.IsNullOrWhiteSpace(existing.Id))
                    newBlock.Id = existing.Id;
            }

            var newContent = freshBlocks.Single(block => block.Role == VideoCompositionBlockRole.Content);
            PreservePresenterTimeline(newContent, currentContent);

            composition.Blocks = freshBlocks;
            composition.DefaultLocale = String.IsNullOrWhiteSpace(template.DefaultLocale)
                ? VideoComposition.DefaultLocaleCode : template.DefaultLocale;
            // Reapplication does not replace composition-specific background or audio.
            if (composition.OutputMediaLibrary == null)
                composition.OutputMediaLibrary = template.OutputMediaLibrary;

            composition.SourceCompositionTemplateVersion = template.Version;
            TrexelVideoDisclosurePolicy.EnsureEditableSlots(composition);
            return null;
        }
    }
}
