// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 9ee3a93c1ba9ffc8e17d6f0c93df05118123c020531a3d1eb1397c1e1333fa3f
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Models;

namespace LagoVista.MediaServices.Models
{
    // Retained for historical media and revision metadata only.
    public class TextToSpeechRequest
    {
        public string Name { get; set; }

        public EntityHeader Library { get; set; }
        public EntityHeader ParentFolder { get; set; }
        public string Key { get; set; }
        public string Text { get; set; }
        public string Ssml { get; set; }
        public string Language { get; set; }
        public string Gender { get; set; }
        public string Voice { get; set; }
    }
}
