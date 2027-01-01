using LagoVista.Core;
using LagoVista.Core.Attributes;
using LagoVista.Core.Models;
using System;

namespace LagoVista.MediaServices.Models
{
    // One record per organization. References select template identity, not a version.
    [CollectionName("EntityVideoTemplateDefaults")]
    public sealed class EntityVideoTemplateDefaults : EntityBase
    {
        public string TrexelLandscapeTemplateId { get; set; }
        public string TrexelPortraitTemplateId { get; set; }
        public string BusinessCapabilityLandscapeTemplateId { get; set; }
        public string BusinessCapabilityPortraitTemplateId { get; set; }

        public string DefaultFor(string entityType, bool portrait) => entityType switch
        {
            "VirtualTeamMember" => portrait ? TrexelPortraitTemplateId : TrexelLandscapeTemplateId,
            "BusinessCapability" => portrait ? BusinessCapabilityPortraitTemplateId : BusinessCapabilityLandscapeTemplateId,
            _ => throw new ArgumentOutOfRangeException(nameof(entityType))
        };

        public string Resolve(string entityType, bool portrait, EntityVideoCompositionInfo info)
        {
            var selected = portrait ? info?.PortraitTemplateOverrideId : info?.LandscapeTemplateOverrideId;
            return String.IsNullOrWhiteSpace(selected) ? DefaultFor(entityType, portrait) : selected;
        }

        public static bool IsValidSelection(VideoCompositionTemplate template, bool portrait)
            => template?.IsActive == true && template.AspectRatio?.Value ==
                (portrait ? VideoProductionAspectRatio.Portrait9x16 : VideoProductionAspectRatio.Landscape16x9);
    }

    public sealed class EntityVideoTemplateOverrides
    {
        public string LandscapeTemplateOverrideId { get; set; }
        public string PortraitTemplateOverrideId { get; set; }
    }
}
