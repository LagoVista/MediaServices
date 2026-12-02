using LagoVista.MediaServices.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using System.Xml.Linq;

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
            Assert.AreEqual(expected.Contains("<break") ? "<speak>" + expected + "</speak>" : expected, prepared);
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
            Assert.AreEqual("<speak>A &amp; B are connected. <break time=\"0.5s\"/>  &lt;tag&gt; Next.</speak>", result);
            Assert.AreEqual("A & B", HeyGenSpeechScript.Prepare("A &amp; B", out ssml));
            Assert.IsFalse(ssml);
        }

        [TestMethod]
        public void TracyNarrationProducesCompleteSsmlWithFivePauses()
        {
            const string source = "Hi, I'm Tracy Ledger, your Bookkeeping Transaction Review Specialist. I'm a Trexel, an AI-powered member of your team. Posted transactions can seem complete yet be assigned to the wrong account or accounting period, leaving questions for your team. I compare available details, supporting documents, mappings, and cutoff guidance to flag likely account or period issues, explain the evidence and uncertainty, and identify what human review needs. I don't change or approve postings. Visit my Trexel page to chat with me, ask questions, and explore how I can help validate transaction postings.";
            var prepared = HeyGenSpeechScript.Prepare(source, out var ssml);
            Assert.IsTrue(ssml);
            var root = XElement.Parse(prepared);
            Assert.AreEqual("speak", root.Name.LocalName);
            Assert.AreEqual(5, root.Elements("break").Count());
            Assert.IsTrue(root.Elements("break").All(p => (string)p.Attribute("time") == "0.5s"));
            Assert.IsTrue(prepared.Contains("I'm Tracy"));
            Assert.IsTrue(prepared.Contains("I don't"));
            Assert.IsFalse(prepared.Contains("&apos;"));

            var withMarkers = source.Replace(". ", ". \U0001F553 ");
            var marked = XElement.Parse(HeyGenSpeechScript.Prepare(withMarkers, out ssml));
            Assert.IsTrue(ssml);
            Assert.AreEqual(5, marked.Elements("break").Count());
            Assert.IsFalse(marked.Value.Contains("\U0001F553"));
        }
    }
}
