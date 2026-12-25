// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: dc66818772547b0e8d30a7319e617809ea3976a8e376e1d9f068221b45fe07b0
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Interfaces;
using LagoVista.MediaServices.Interfaces;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    [TestCategory("Integration")]
    public class TextToSpeachTest
    {
        [TestMethod]
        public async Task TextToSpeach()
        {

            var tts = new TextToSpeechRequest();
            tts.Text = "Hi there, let's see how this works.  At some point we can upload some SAML, but not today.";
            tts.Ssml = null;
            tts.Gender = "MALE";
            tts.Language = "en-US";
            tts.Voice = "en-US-Casual-K";

            var textService = new LagoVista.MediaServices.Services.TextToSpeechService(new Settings());
            var result = await textService.GenerateAudio(tts);
            Assert.IsTrue(result.Successful);

            System.IO.File.WriteAllBytes(@$"X:\Output{DateTime.Now.Ticks}.mp3", result.Result);
        }

        [TestMethod]
        public async Task GetAvailableVoices()
        {
            var textService = new LagoVista.MediaServices.Services.TextToSpeechService(new Settings());
            var response = await textService.GetVoicesForLanguageAsync("en-US");

            Assert.IsTrue(response.Successful, response.ErrorMessage);

            foreach (var voice in response.Result)
            {
                Console.WriteLine($"Voice: {voice.Text} - {voice.Id}");
            }
        }
    }

    class Settings : IMediaServicesConnectionSettings
    {
        public IConnectionSettings MediaLibraryConnection => throw new NotImplementedException();

        public IConnectionSettings MediaStorageConnection => throw new NotImplementedException();

        public string ImageSearchUri => throw new NotImplementedException();

        public string ImageSearchClientId => throw new NotImplementedException();

        public string ImageSearchClientSecret => throw new NotImplementedException();

        public string GoogleTextToSpeechAPIKey => System.Environment.GetEnvironmentVariable("GOOGLE_API_SPEECH_TO_TEXT");

        public bool ShouldConsolidateCollections => throw new NotImplementedException();

        public string HeyGenApiKey => throw new NotImplementedException();

        public IConnectionSettings IconStorageConnection => throw new NotImplementedException();
        public string AuthorizedMcpStorageAccount => null;
    }
}
