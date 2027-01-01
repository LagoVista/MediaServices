using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.PlatformSupport;
using LagoVista.Core.Managers;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Managers;
using LagoVista.MediaServices.Models;
using LagoVista.MediaServices.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    [DoNotParallelize]
    public class VideoAvatarBackgroundScopeTests
    {
        public sealed class ScopeMarker : IDisposable
        {
            public bool Disposed { get; private set; }
            public void Dispose() => Disposed = true;
        }

        [DataTestMethod]
        [DataRow("QueueProviderAvatarReconciliation", false)]
        [DataRow("QueueProviderAvatarStatusPolling", false)]
        [DataRow("QueueProviderAvatarReconciliation", true)]
        [DataRow("QueueProviderAvatarStatusPolling", true)]
        public async Task CallbackUsesFreshScopeAfterRequestDisposal(string method, bool cancelled)
        {
            var org = EntityHeader.Create("22222222222222222222222222222222", "Test org");
            var user = EntityHeader.Create("33333333333333333333333333333333", "Test user");
            var avatar = new VideoAvatar { Id = "11111111111111111111111111111111", OwnerOrganization = org, Name = "Fixture" };
            var queue = new Mock<IBackgroundServiceTaskQueue>(MockBehavior.Strict);
            Func<CancellationToken, Task> callback = null;
            queue.Setup(x => x.TryQueueBackgroundWorkItem(It.IsAny<Func<CancellationToken, Task>>()))
                .Callback<Func<CancellationToken, Task>>(work => callback = work).Returns(true);

            var core = new Mock<ICoreAppServices> { DefaultValue = DefaultValue.Mock };
            var heyGen = new Mock<IHeyGenVideoService>(MockBehavior.Strict);
            var billing = new Mock<IBillingEventRecorder>(MockBehavior.Strict);
            var services = new ServiceCollection();
            services.AddScoped<ScopeMarker>();
            var read = new TaskCompletionSource<VideoAvatar>(TaskCreationOptions.RunContinuationsAsynchronously);
            ScopeMarker workerMarker = null;
            int reads = 0, writes = 0;
            services.AddScoped<IVideoAvatarRepo>(provider =>
            {
                var repo = new Mock<IVideoAvatarRepo>(MockBehavior.Strict);
                repo.Setup(x => x.GetVideoAvatarAsync(avatar.Id)).Returns(() =>
                {
                    // The old callback accesses this disposed request provider.
                    workerMarker = provider.GetRequiredService<ScopeMarker>();
                    reads++;
                    return read.Task;
                });
                repo.Setup(x => x.UpdateVideoAvatarProviderLifecycleAsync(avatar)).ReturnsAsync(() =>
                {
                    writes++;
                    return avatar;
                });
                return repo.Object;
            });
            services.AddTransient<IVideoAvatarManager>(provider => new VideoAvatarManager(
                provider.GetRequiredService<IVideoAvatarRepo>(), Mock.Of<IMediaServicesManager>(),
                billing.Object, heyGen.Object, core.Object, provider.GetRequiredService<IServiceScopeFactory>()));

            var originalQueue = BackgroundServiceTaskQueueProvider.Instance;
            try
            {
                BackgroundServiceTaskQueueProvider.Instance = queue.Object;
                using var root = services.BuildServiceProvider();
                ScopeMarker requestMarker;
                using (var request = root.CreateScope())
                {
                    requestMarker = request.ServiceProvider.GetRequiredService<ScopeMarker>();
                    var manager = request.ServiceProvider.GetRequiredService<IVideoAvatarManager>();
                    typeof(VideoAvatarManager).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(manager, new object[] { avatar.Id.ToString(), org, user });
                    Assert.AreEqual(0, reads);
                }

                Assert.IsTrue(requestMarker.Disposed);
                Assert.IsNotNull(callback);
                using var cancellation = new CancellationTokenSource();
                if (cancelled) cancellation.Cancel();
                var execution = callback(cancellation.Token);
                if (cancelled)
                {
                    await execution;
                    Assert.AreEqual(0, reads);
                    Assert.IsNull(workerMarker);
                }
                else
                {
                    Assert.AreEqual(1, reads);
                    Assert.IsNotNull(workerMarker);
                    Assert.AreNotSame(requestMarker, workerMarker);
                    Assert.IsFalse(workerMarker.Disposed);
                    Assert.IsFalse(execution.IsCompleted);
                    read.SetResult(avatar);
                    await execution;
                    Assert.IsTrue(workerMarker.Disposed);
                    var authorization = Mock.Get(core.Object.Security).Invocations.Single(x => x.Method.Name == "AuthorizeAsync");
                    Assert.AreEqual(user.Id, ((EntityHeader)authorization.Arguments[2]).Id);
                    Assert.AreEqual(org.Id, ((EntityHeader)authorization.Arguments[3]).Id);
                    Assert.AreEqual(method == "QueueProviderAvatarReconciliation" ? 1 : 0, writes);
                }

                queue.Verify(x => x.TryQueueBackgroundWorkItem(It.IsAny<Func<CancellationToken, Task>>()), Times.Once);
                Assert.AreEqual(0, heyGen.Invocations.Count);
                Assert.AreEqual(0, billing.Invocations.Count);
                Assert.IsFalse(Mock.Get(core.Object.Logger).Invocations.Any(x => x.Method.Name == "AddException"));
            }
            finally
            {
                BackgroundServiceTaskQueueProvider.Instance = originalQueue;
            }
        }
    }
}
