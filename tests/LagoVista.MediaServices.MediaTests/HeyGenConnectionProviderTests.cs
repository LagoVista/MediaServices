using LagoVista.MediaServices.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.MediaTests
{
    internal sealed class FixtureHeyGenExecution : IHeyGenExecution
    {
        private readonly HeyGenConnectionProviderConnector connector;
        public FixtureHeyGenExecution(IHttpClientFactory factory) => connector = new HeyGenConnectionProviderConnector(factory);
        public Task<LagoVista.Core.Validation.InvokeResult<HttpResponseMessage>> SendAsync(string key, HttpRequestMessage request, CancellationToken ct, System.Action<string> captureProduct = null)
            => connector.ExecuteAsync<HttpResponseMessage, HttpRequestMessage>("test-key", request, ct);
    }

    [TestClass]
    public class HeyGenConnectionProviderTests
    {
        private sealed class Handler : HttpMessageHandler
        {
            public string Uri, Method, Key;
            public int Status;
            public bool Throw;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Uri = request.RequestUri.AbsoluteUri;
                Method = request.Method.Method;
                Key = request.Headers.GetValues("x-api-key").Single();
                if (Throw) throw new HttpRequestException("fixture-secret vendor exception");
                return Task.FromResult(new HttpResponseMessage((HttpStatusCode)Status) { Content = new StringContent("fixture-secret vendor body") });
            }
        }

        [TestMethod]
        public async Task ExecutionRestrictsDestinationAndRemovesCredential()
        {
            var handler = new Handler { Status = 200 };
            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(x => x.CreateClient("connection-provider-heygen")).Returns(() => new HttpClient(handler, false));
            var connector = new HeyGenConnectionProviderConnector(factory.Object);
            using var external = new HttpRequestMessage(HttpMethod.Get, "https://example.org/v3/voices");
            var denied = await connector.ExecuteAsync<HttpResponseMessage, HttpRequestMessage>("fixture-secret", external, default);
            Assert.IsFalse(denied.Successful);
            Assert.IsNull(handler.Uri);
            using var local = new HttpRequestMessage(HttpMethod.Get, "v3/voices");
            var sent = await connector.ExecuteAsync<HttpResponseMessage, HttpRequestMessage>("fixture-secret", local, default);
            using var response = sent.Result;
            Assert.IsTrue(sent.Successful);
            Assert.AreEqual("fixture-secret", handler.Key);
            Assert.IsFalse(local.Headers.Contains("x-api-key"));
        }

        [DataTestMethod]
        [DataRow(200, false)]
        [DataRow(401, false)]
        [DataRow(500, true)]
        public async Task TestUsesLocalKeyAndSanitizesFailures(int status, bool transportFailure)
        {
            var handler = new Handler { Status = status, Throw = transportFailure };
            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(new HttpClient(handler));
            var connector = new HeyGenConnectionProviderConnector(factory.Object);
            var result = await connector.TestAsync("fixture-secret", default);
            Assert.AreEqual("heygen", connector.ConnectorType);
            Assert.AreEqual("HeyGen", connector.DisplayName);
            Assert.AreEqual("https://api.heygen.com/v3/voices", handler.Uri);
            Assert.AreEqual("GET", handler.Method);
            Assert.AreEqual("fixture-secret", handler.Key);
            Assert.AreEqual(status == 200, result.Successful);
            if (!result.Successful)
            {
                var message = String.Join(" ", result.Errors.Select(x => x.Message));
                Assert.IsFalse(message.Contains("fixture-secret"));
                Assert.IsFalse(message.Contains("vendor body"));
                if (!transportFailure) Assert.IsTrue(message.Contains(status.ToString()));
            }
            Assert.IsFalse((await connector.ExecuteAsync<string, string>("fixture-secret", "request", default)).Successful);
        }
    }
}
