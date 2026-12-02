using LagoVista.Core.Interfaces;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class HeyGenSpeechLocaleTests
    {
        private const string LocaleRejection = @"{""error"":{""code"":""invalid_parameter"",""message"":""ElevenLabs speech does not support locale selection. Omit locale and specify a base language instead."",""request_id"":""first-request""}}";
        private const string Success = @"{""data"":{""audio_url"":""https://example.com/audio.mp3"",""duration_seconds"":12}}";

        private sealed class TestHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _respond;
            public TestHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) { _respond = respond; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return _respond(request);
            }
        }

        private static HeyGenVideoService CreateService(List<HeyGenSpeechPreviewApiRequest> requests, Func<int, HttpResponseMessage> respond)
        {
            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(client => client.CreateClient(It.IsAny<string>()))
                .Returns(new HttpClient(new TestHandler(async request =>
                {
                    Assert.AreEqual("/v3/voices/speech", request.RequestUri.AbsolutePath);
                    requests.Add(JsonConvert.DeserializeObject<HeyGenSpeechPreviewApiRequest>(await request.Content.ReadAsStringAsync()));
                    return respond(requests.Count);
                })));
            var settings = new Mock<IMediaServicesConnectionSettings>();
            settings.SetupGet(s => s.HeyGenApiKey).Returns("test-key");
            return new HeyGenVideoService(factory.Object, new Mock<IAdminLogger>().Object,
                settings.Object, new Mock<ISecureStorage>().Object, new Mock<ICacheProvider>().Object);
        }

        private static HttpResponseMessage Response(HttpStatusCode status, string body)
        {
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }

        private static HeyGenSpeechPreviewRequest MakeRequest()
        {
            return new HeyGenSpeechPreviewRequest
            {
                VoiceId = "selected-voice",
                Text = "<speak>Hello. <break time=\"0.5s\"/> Welcome.</speak>",
                Locale = "pt-BR",
                Language = "PT_br",
                Speed = 0.9m,
                InputType = "ssml",
                ForceRegenerate = true
            };
        }

        [TestMethod]
        public async Task CorrectsExplicitElevenLabsLocaleRejectionExactlyOnce()
        {
            var requests = new List<HeyGenSpeechPreviewApiRequest>();
            var service = CreateService(requests, n => n == 1
                ? Response(HttpStatusCode.BadRequest, LocaleRejection)
                : Response(HttpStatusCode.OK, Success));
            var input = MakeRequest();
            var result = await service.GenerateSpeechPreviewAsync(input);

            Assert.IsTrue(result.Successful);
            Assert.AreEqual(2, requests.Count);
            Assert.AreEqual("pt-BR", requests[0].Locale);
            Assert.IsNull(requests[1].Locale);
            Assert.AreEqual("pt", requests[1].Language);
            Assert.AreEqual(input.VoiceId, requests[1].VoiceId);
            Assert.AreEqual(input.Text, requests[1].Text);
            Assert.AreEqual(input.Speed, requests[1].Speed);
            Assert.AreEqual(input.InputType, requests[1].InputType);
            Assert.AreEqual(input.ForceRegenerate, requests[1].ForceRegenerate);
            Assert.AreEqual("pt-BR", input.Locale);
        }

        [TestMethod]
        public async Task PreservesLocaleWhenProviderAcceptsIt()
        {
            var requests = new List<HeyGenSpeechPreviewApiRequest>();
            var service = CreateService(requests, n => Response(HttpStatusCode.OK, Success));
            var result = await service.GenerateSpeechPreviewAsync(MakeRequest());

            Assert.IsTrue(result.Successful);
            Assert.AreEqual(1, requests.Count);
            Assert.AreEqual("pt-BR", requests[0].Locale);
            Assert.AreEqual("pt", requests[0].Language);
        }

        [TestMethod]
        public async Task CorrectedFailureReturnsBothProviderErrorsAndStops()
        {
            var requests = new List<HeyGenSpeechPreviewApiRequest>();
            var service = CreateService(requests, n => n == 1
                ? Response(HttpStatusCode.BadRequest, LocaleRejection)
                : Response(HttpStatusCode.BadRequest, "second-request-failed"));
            var result = await service.GenerateSpeechPreviewAsync(MakeRequest());

            Assert.IsFalse(result.Successful);
            Assert.AreEqual(2, requests.Count);
            StringAssert.Contains(result.Errors[0].Message, "first-request");
            StringAssert.Contains(result.Errors[0].Message, "second-request-failed");
        }

        [DataTestMethod]
        [DataRow(400, "{\"error\":{\"code\":\"invalid_parameter\",\"message\":\"Invalid SSML format\"}}")]
        [DataRow(400, "{\"error\":\"unexpected error shape\"}")]
        [DataRow(400, "not JSON")]
        [DataRow(503, LocaleRejection)]
        public async Task DoesNotRetryOtherProviderFailures(int status, string body)
        {
            var requests = new List<HeyGenSpeechPreviewApiRequest>();
            var service = CreateService(requests, n => Response((HttpStatusCode)status, body));
            var result = await service.GenerateSpeechPreviewAsync(MakeRequest());

            Assert.IsFalse(result.Successful);
            Assert.AreEqual(1, requests.Count);
            StringAssert.Contains(result.Errors[0].Message, body);
        }
    }
}
