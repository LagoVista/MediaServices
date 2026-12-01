using LagoVista.MediaServices.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class HeyGenSpeechScriptTests
    {
        [DataTestMethod]
        [DataRow("Dr. Fred works at aptix.ai. Next step.", "Dr. Fred works at aptix.ai. <break time=\"0.5s\"/>  Next step.")]
        [DataRow("Version 7.0.9 costs $3.50. Continue.", "Version 7.0.9 costs $3.50. <break time=\"0.5s\"/>  Continue.")]
        [DataRow("Mr. A. Smith uses the U.S. office.", "Mr. A. Smith uses the U.S. office.")]
        [DataRow("One. [pause=1.25] Two.", "One.  <break time=\"1.25s\"/>  Two.")]
        [DataRow("Ready? Yes! Go.", "Ready? <break time=\"0.5s\"/>  Yes! <break time=\"0.5s\"/>  Go.")]
        [DataRow("Wait... Okay.", "Wait... Okay.")]
        [DataRow("A. Smith is ready.", "A. Smith is ready.")]
        public void InsertsOnlyExpectedPauses(string source, string expected)
        {
            var prepared = HeyGenSpeechScript.Prepare(source, out var ssml);
            Assert.AreEqual(expected, prepared);
            Assert.AreEqual(expected.Contains("<break"), ssml);
        }

        [TestMethod]
        public void CleansEntitiesButPreservesLocalizedLetters()
        {
            Assert.AreEqual("I'm happy. Café, für, niño.", HeyGenSpeechScript.Sanitize("I&146;m happy. Caf&eacute;, f&uuml;r, ni&ntilde;o."));
            Assert.AreEqual("bad text", HeyGenSpeechScript.Sanitize("bad&134; text"));
            Assert.AreEqual("a b", HeyGenSpeechScript.Sanitize("a\u0000\u200B b"));
        }

        [TestMethod]
        public void EscapesLiteralMarkupOnlyWhenUsingSsml()
        {
            var result = HeyGenSpeechScript.Prepare("A & B are connected. <tag> Next.", out var ssml);
            Assert.IsTrue(ssml);
            Assert.AreEqual("A &amp; B are connected. <break time=\"0.5s\"/>  &lt;tag&gt; Next.", result);
            Assert.AreEqual("A & B", HeyGenSpeechScript.Prepare("A &amp; B", out ssml));
            Assert.IsFalse(ssml);
        }
    }
}
