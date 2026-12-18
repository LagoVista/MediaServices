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
            var production = new VideoProduction { Id = "11111111111111111111111111111111", Script = "Hello", VoiceId = "voice" };
            production.PreviewAudioMediaResource = EntityHeader.Create("22222222222222222222222222222222", "Audio");
            production.PreviewAudioRevisionId = "revision";
            production.PreviewAudioInputSha256 = production.CalculateSpeechInputSha256();
            var resource = new MediaResource
            {
                Id = "22222222222222222222222222222222",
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
        public void SecondaryProductionsDoNotChangePrimaryNarration()
        {
            var production = new VideoProduction { Script = "Hello", VoiceId = "voice", Locale = "en-US" };
            production.PreviewAudioMediaResource = EntityHeader.Create("english", "English");
            var primaryHash = production.CalculateSpeechInputSha256();
            var videoHash = production.CalculateCurrentInputSha256();
            production.SecondaryProductions.Add(new VideoProductionFlavor
            {
                Locale = "fr-FR", Script = "Bonjour",
                Audio = EntityHeader.Create("french-audio", "French Audio"),
                Video = EntityHeader.Create("french-video", "French Video")
            });
            Assert.AreEqual(primaryHash, production.CalculateSpeechInputSha256());
            Assert.AreEqual(videoHash, production.CalculateCurrentInputSha256());
            Assert.AreEqual("english", production.PreviewAudioMediaResource.Id);
            var restored = JsonConvert.DeserializeObject<VideoProduction>(JsonConvert.SerializeObject(production));
            Assert.AreEqual("Bonjour", restored.SecondaryProductions[0].Script);
            Assert.AreEqual("french-audio", restored.SecondaryProductions[0].Audio.Id);
            Assert.AreEqual("french-video", restored.SecondaryProductions[0].Video.Id);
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
