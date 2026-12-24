using LagoVista.MediaServices.Models;

namespace LagoVista.MediaServices.Rest.Controllers
{
    // Do not return worker requests, callback credentials or signed upload URLs.
    public sealed class VideoMcpJobReceipt
    {
        public string Id { get; set; }
        public string Status { get; set; }
        public string RequestId { get; set; }
        public string AttemptId { get; set; }
        public string OutputMediaResourceId { get; set; }
        public string ProviderVideoId { get; set; }
        public string Stage { get; set; }
        public int? PercentComplete { get; set; }

        public static VideoMcpJobReceipt FromComposition(VideoComposition composition) => new VideoMcpJobReceipt
        {
            Id = composition.Id,
            Status = composition.Status?.Value.ToString(),
            RequestId = composition.AssemblyState?.RequestId,
            AttemptId = composition.AssemblyState?.AttemptId,
            OutputMediaResourceId = composition.OutputMediaResource?.Id,
            Stage = composition.AssemblyState?.Stage.ToString(),
            PercentComplete = composition.AssemblyState?.PercentComplete
        };

        public static VideoMcpJobReceipt FromProduction(VideoProduction production) => new VideoMcpJobReceipt
        {
            Id = production.Id,
            Status = production.Status?.Value.ToString(),
            RequestId = production.ProviderVideoImportRequestId,
            AttemptId = production.ProviderVideoImportAttemptId,
            OutputMediaResourceId = production.FinalVideoMediaResource?.Id,
            ProviderVideoId = production.ProviderVideoId
        };
    }
}
