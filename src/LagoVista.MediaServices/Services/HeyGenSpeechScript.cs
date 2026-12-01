using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LagoVista.MediaServices.Services
{
    public static class HeyGenSpeechScript
    {
        private static readonly Regex NumericEntity = new Regex(@"&(?:#(?<decimal>\d+)|#[xX](?<hex>[0-9a-fA-F]+)|(?<legacy>\d+));", RegexOptions.CultureInvariant);
        private static readonly Regex ManualPause = new Regex(@"\[pause\s*=\s*(?<seconds>\d+(?:\.\d+)?)\s*\]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex Boundaries = new Regex(@"\[pause\s*=\s*(?<seconds>\d+(?:\.\d+)?)\s*\]|(?<end>[.!?]+[""')\]]*)(?=\s+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex Abbreviation = new Regex(@"(?:^|[^\p{L}\p{N}])(?:(?:dr|mr|mrs|ms|prof|rev|st|sr|jr|vs|etc|fig|no|approx|dept|inc|ltd|corp|mme|mlle|m|herr|fr|dott|sig|sra|srta|dra|ud|uds)\.|(?:\p{L}\.){2,})$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex Initial = new Regex(@"(?:^|[^\p{L}\p{N}])\p{Lu}\.$", RegexOptions.CultureInvariant);
        private static readonly Dictionary<int, string> LegacyPunctuation = new Dictionary<int, string>
        {
            [128] = "€", [130] = ",", [133] = "...", [145] = "'", [146] = "'",
            [147] = "\"", [148] = "\"", [149] = "-", [150] = "-", [151] = "-"
        };

        public static string Prepare(string script, out bool isSsml)
        {
            var text = Sanitize(script);
            isSsml = false;
            if (String.IsNullOrWhiteSpace(text)) return text;

            var result = new StringBuilder();
            var sourceIndex = 0;
            foreach (Match match in Boundaries.Matches(text))
            {
                if (match.Groups["seconds"].Success)
                {
                    if (!TryPause(match, out var seconds)) continue;
                    result.Append(Escape(text.Substring(sourceIndex, match.Index - sourceIndex)));
                    AppendBreak(result, seconds);
                    sourceIndex = match.Index + match.Length;
                    isSsml = true;
                    continue;
                }

                var after = match.Index + match.Length;
                var next = after;
                while (next < text.Length && Char.IsWhiteSpace(text[next])) next++;
                if (next == text.Length) continue;

                // Do not add an automatic pause when the author supplied one.
                var explicitPause = ManualPause.Match(text, next);
                if (explicitPause.Success && explicitPause.Index == next && TryPause(explicitPause, out _)) continue;

                var end = match.Groups["end"].Value;
                // Ellipses already have their own prosody. Internal dots (URLs,
                // decimals and versions) cannot match the whitespace boundary.
                if (end.StartsWith("...", StringComparison.Ordinal)) continue;
                if (end[0] == '.')
                {
                    var prefix = text.Substring(0, match.Index + 1);
                    // Titles, dotted acronyms and initials are intentionally conservative.
                    if (Abbreviation.IsMatch(prefix) || Initial.IsMatch(prefix)) continue;
                }

                result.Append(Escape(text.Substring(sourceIndex, after - sourceIndex)));
                AppendBreak(result, 0.5m);
                sourceIndex = after;
                isSsml = true;
            }

            if (!isSsml) return text;
            result.Append(Escape(text.Substring(sourceIndex)));
            return result.ToString();
        }

        private static bool TryPause(Match match, out decimal seconds)
        {
            return Decimal.TryParse(match.Groups["seconds"].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out seconds) && seconds > 0 && seconds <= 10;
        }

        private static void AppendBreak(StringBuilder result, decimal seconds)
        {
            result.Append(" <break time=\"");
            result.Append(seconds.ToString("0.###", CultureInfo.InvariantCulture));
            result.Append("s\"/> ");
        }

        public static string Sanitize(string script)
        {
            if (script == null) return null;

            // Repair numeric entities, including legacy Windows-1252 punctuation,
            // before decoding standard named entities. Unknown C1 controls are dropped.
            var text = NumericEntity.Replace(script, match =>
            {
                var hex = match.Groups["hex"];
                var legacy = match.Groups["legacy"];
                var digits = hex.Success ? hex.Value : legacy.Success ? legacy.Value : match.Groups["decimal"].Value;
                if (!Int32.TryParse(digits, hex.Success ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
                    CultureInfo.InvariantCulture, out var code)) return String.Empty;
                if (LegacyPunctuation.TryGetValue(code, out var punctuation)) return punctuation;
                if (code < 32 && code != 9 && code != 10 && code != 13 ||
                    code >= 127 && code <= 159 || code < 0 || code > 0x10FFFF ||
                    code >= 0xD800 && code <= 0xDFFF || code == 0xFFFE || code == 0xFFFF)
                    return String.Empty;
                // Bare &number; is a nonstandard legacy encoding only for non-ASCII.
                if (legacy.Success && code < 128) return match.Value;
                return Char.ConvertFromUtf32(code);
            });
            text = WebUtility.HtmlDecode(text);
            text = text.Replace("\r\n", "\n").Replace('\r', '\n')
                .Replace('\u2018', '\'').Replace('\u2019', '\'')
                .Replace('\u201C', '"').Replace('\u201D', '"')
                .Replace('\u2013', '-').Replace('\u2014', '-')
                .Replace("\u2026", "...").Replace('\u00A0', ' ').Replace('\u202F', ' ');
            var clean = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (Char.IsHighSurrogate(ch) && i + 1 < text.Length && Char.IsLowSurrogate(text[i + 1]))
                {
                    clean.Append(ch).Append(text[++i]);
                    continue;
                }
                if (Char.IsSurrogate(ch) || ch == '\uFFFE' || ch == '\uFFFF' || ch == '\uFFFD') continue;
                if (ch == '\t' || ch == '\n' || (!Char.IsControl(ch) && Char.GetUnicodeCategory(ch) != UnicodeCategory.Format))
                    clean.Append(ch);
            }
            return clean.ToString();
        }

        private static string Escape(string value)
        {
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                .Replace("\"", "&quot;").Replace("'", "&apos;");
        }
    }
}
