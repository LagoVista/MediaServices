using LagoVista.MediaServices.Models;
using LagoVista.VideoAssembly.Contracts;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Interfaces
{
    // Media owns the integration contract; the platform owns operation journal persistence.
    public interface IEntityVideoOperationJournal
    {
        Task RecordRunAsync(string organizationId, string entityName, EntityVideoRun run,
            string step, long sequence, CancellationToken cancellationToken);
    }

    public interface IVideoAssemblyOperationJournal
    {
        Task StartAsync(string organizationId, string compositionId, string operationId, string kind, CancellationToken cancellationToken);
        Task FailDispatchAsync(string organizationId, string operationId, string error, CancellationToken cancellationToken);
        Task RecordCallbackAsync(VideoProcessorCallbackRegistration registration, VideoProcessorJobCallback callback, bool stageChanged, bool isVimeoPublish, CancellationToken cancellationToken);
    }
}
