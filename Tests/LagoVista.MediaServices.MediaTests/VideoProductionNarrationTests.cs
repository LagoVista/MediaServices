using LagoVista.Core.Models;
using LagoVista.MediaServices.Managers;
using LagoVista.MediaServices.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Reflection;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class VideoProductionNarrationTests
    {
        [TestMethod]
        public void SpeechFingerprintOnlyTracksSpeechInputs()
        {
            var production = new VideoProduction { Script = "Hello", VoiceId = "voice", Locale = "en-US" };
            var original = production.CalculateSpeechInputSha256();
            production.VideoName = "Different title";
            production.ProviderAvatarId = "other-avatar";
            Assert.AreEqual(original, production.CalculateSpeechInputSha256());
            production.Settings.VoiceSpeed = 1.2m;
            Assert.AreNotEqual(original, production.CalculateSpeechInputSha256());
            production.Settings.VoiceSpeed = 1m;
            Assert.AreEqual(original, production.CalculateSpeechInputSha256());
            production.Locale = "en-GB";
            Assert.AreNotEqual(original, production.CalculateSpeechInputSha256());
        }

        [TestMethod]
        public void OnlyCurrentGeneratedAudioRevisionIsReusable()
        {
            var production = new VideoProduction { Id = "production", Script = "Hello", VoiceId = "voice" };
            production.PreviewAudioMediaResource = EntityHeader.Create("audio", "Audio");
            production.PreviewAudioRevisionId = "revision";
            production.PreviewAudioInputSha256 = production.CalculateSpeechInputSha256();
            var resource = new MediaResource
            {
                Id = "audio",
                SourceEntityType = nameof(VideoProduction),
                SourceEntity = EntityHeader.Create(production.Id, "Production"),
                CurrentRevision = "revision",
                History = new List<MediaResourceHistory>
                {
                    new MediaResourceHistory
                    {
                        Id = "revision",
                        ContentSha256 = "content-hash",
                        Status = EntityHeader<MediaResourceStatus>.Create(MediaResourceStatus.Ready),
                        AudioGenerationReceipt = new AudioGenerationReceipt
                        {
                            Provider = "HeyGen",
                            SpeechInputSha256 = production.PreviewAudioInputSha256
                        }
                    }
                }
            };
            Assert.IsTrue(production.HasCurrentPreviewAudio(resource));
            production.Script = "Changed";
            Assert.IsFalse(production.HasCurrentPreviewAudio(resource));
            production.Script = "Hello";
            resource.History[0].AudioGenerationReceipt.SpeechInputSha256 = null;
            Assert.IsFalse(production.HasCurrentPreviewAudio(resource));
        }

        [TestMethod]
        public void LocaleAudioKeepsIndependentResourcesAndRestoresOriginal()
        {
            var production = new VideoProduction { Script = "Hello", VoiceId = "voice", Locale = "en-US" };
            production.PreviewAudioMediaResource = EntityHeader.Create("english", "English");
            production.PreviewAudioRevisionId = "english-revision";
            production.PreviewAudioInputSha256 = production.CalculateSpeechInputSha256();
            production.RememberCurrentLocaleAudio();

            production.Locale = "fr-FR";
            production.SelectLocaleAudio();
            Assert.IsNull(production.PreviewAudioMediaResource);
            production.Script = "Bonjour";
            production.PreviewAudioMediaResource = EntityHeader.Create("french", "French");
            production.PreviewAudioRevisionId = "french-revision";
            production.PreviewAudioInputSha256 = production.CalculateSpeechInputSha256();
            production.RememberCurrentLocaleAudio();

            production.Locale = "en-US";
            production.Script = "Hello";
            production.SelectLocaleAudio();
            Assert.AreEqual("english", production.PreviewAudioMediaResource.Id);
            Assert.AreEqual("english-revision", production.PreviewAudioRevisionId);
            Assert.AreEqual(production.CalculateSpeechInputSha256(), production.PreviewAudioInputSha256);
            Assert.AreEqual(2, production.LocaleAudio.Count);
        }

        [TestMethod]
        public void RenderRequestUsesOnlyTheAudioAsset()
        {
            var method = typeof(VideoProductionManager).GetMethod("BuildHeyGenRequest", BindingFlags.NonPublic | BindingFlags.Static);
            var production = new VideoProduction { Script = "Hello", VoiceId = "voice", ProviderAvatarId = "avatar" };
            var request = (HeyGenVideoRequest)method.Invoke(null, new object[] { production, "audio-asset" });
            var json = JObject.Parse(JsonConvert.SerializeObject(request, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
            Assert.AreEqual("audio-asset", (string)json["audio_asset_id"]);
            Assert.IsNull(json["script"]);
            Assert.IsNull(json["voice_id"]);
            Assert.IsNull(json["voice_settings"]);
        }
    }
}
