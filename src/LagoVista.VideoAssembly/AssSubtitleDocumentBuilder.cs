using LagoVista.VideoAssembly.Contracts;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LagoVista.VideoAssembly
{
    public sealed class AssSubtitleDocumentBuilder
    {
        private readonly VideoAssemblyOptions _options;

        public AssSubtitleDocumentBuilder(VideoAssemblyOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public string Build(VideoAssemblyBlock block, double blockDurationSeconds, DateTime? producedUtc = null, bool includeProductionStamp = false)
            => Build(block, blockDurationSeconds, 1920, 1080, producedUtc, includeProductionStamp);

        public string Build(VideoAssemblyBlock block, double blockDurationSeconds, int frameWidth, int frameHeight, DateTime? producedUtc = null, bool includeProductionStamp = false)
            => BuildMeasured(block, blockDurationSeconds, frameWidth, frameHeight, producedUtc, includeProductionStamp, null);

        public static int FitFontSize(VideoAssemblyTextLabel label, int frameWidth, int measuredWidth)
        {
            var available = label.Alignment == VideoAssemblyTextAlignment.Center
                ? 2 * Math.Min(label.X, frameWidth - label.X)
                : label.Alignment == VideoAssemblyTextAlignment.Right ? label.X : frameWidth - label.X;
            var limit = Math.Min(available, frameWidth * 0.9);
            if (label.MaxWidth > 0) limit = Math.Min(limit, label.MaxWidth.Value);
            if (measuredWidth <= limit || measuredWidth <= 0) return label.FontSize;
            var minimum = (int)Math.Ceiling(label.FontSize * 0.6);
            var fitted = (int)Math.Floor(label.FontSize * (limit - 2) / measuredWidth);
            if (measuredWidth * (double)minimum > limit * label.FontSize)
                Console.Error.WriteLine($"Video label at ({label.X},{label.Y}) may overflow at minimum font size {minimum}.");
            return Math.Max(minimum, fitted);
        }

        internal string BuildMeasured(VideoAssemblyBlock block, double blockDurationSeconds, int frameWidth, int frameHeight, DateTime? producedUtc, bool includeProductionStamp, Dictionary<VideoAssemblyTextLabel, int> widths)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));

            var document = new StringBuilder();
            document.AppendLine("[Script Info]");
            document.AppendLine("ScriptType: v4.00+");
            document.AppendLine($"PlayResX: {frameWidth}");
            document.AppendLine($"PlayResY: {frameHeight}");
            document.AppendLine("ScaledBorderAndShadow: yes");
            document.AppendLine("WrapStyle: 2");
            document.AppendLine();
            document.AppendLine("[V4+ Styles]");
            document.AppendLine("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding");
            document.AppendLine($"Style: Default,{_options.FontFamily},48,&H00FFFFFF,&H00FFFFFF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,0,0,7,0,0,0,1");
            document.AppendLine();
            document.AppendLine("[Events]");
            document.AppendLine("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");

            if (!AppendCapabilityCards(document, block, blockDurationSeconds, frameWidth, frameHeight))
            {
                foreach (var label in block.Labels ?? new List<VideoAssemblyTextLabel>())
                {
                    if (String.IsNullOrWhiteSpace(label?.Text)) continue;

                    var startSeconds = Math.Min(blockDurationSeconds, Math.Max(0, label.DelaySeconds));
                    var requestedEndSeconds = label.VisibleDurationSeconds.HasValue ? startSeconds + label.VisibleDurationSeconds.Value : blockDurationSeconds;
                    var endSeconds = Math.Min(blockDurationSeconds, Math.Max(startSeconds + 0.01, requestedEndSeconds));
                    if (startSeconds >= blockDurationSeconds) continue;

                    var weight = label.Bold ? 800 : 400;
                    var color = ConvertColor(label.Color);
                    var effectColor = ConvertColor(label.EffectColor);
                    var alignment = ResolveAlignment(label.Alignment);
                    var fadeInMilliseconds = (int)Math.Round(label.FadeInSeconds * 1000);
                    var fadeOutMilliseconds = (int)Math.Round(label.FadeOutSeconds * 1000);
                    var fade = fadeInMilliseconds > 0 || fadeOutMilliseconds > 0 ? $"\\fad({fadeInMilliseconds},{fadeOutMilliseconds})" : String.Empty;
                    var text = EscapeText(WrapText(label.Text, label.FontSize, label.MaxWidth));
                    var size = widths != null && widths.TryGetValue(label, out var measured)
                        ? FitFontSize(label, frameWidth, measured) : label.FontSize;
                    var baseOverrides = $"\\an{alignment}\\pos({label.X},{label.Y})\\fn{EscapeOverride(_options.FontFamily)}\\b{weight}\\fs{size}";

                    switch (label.Effect)
                    {
                        case VideoAssemblyTextEffect.DropShadow:
                        {
                            var overrides = $"{{{baseOverrides}\\c{color}\\4c{effectColor}\\bord0\\shad3{fade}}}";
                            document.AppendLine($"Dialogue: 0,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,0,0,0,,{overrides}{text}");
                            break;
                        }

                        case VideoAssemblyTextEffect.Glow:
                        {
                            var wideGlow = $"{{{baseOverrides}\\1a&HFF&\\3c{effectColor}\\3a&HBF&\\bord8\\blur6\\shad0{fade}}}";
                            var innerGlow = $"{{{baseOverrides}\\1a&HFF&\\3c{effectColor}\\3a&H73&\\bord4\\blur3\\shad0{fade}}}";
                            var foreground = $"{{{baseOverrides}\\c{color}\\bord0\\shad0\\blur0{fade}}}";

                            document.AppendLine($"Dialogue: 0,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,0,0,0,,{wideGlow}{text}");
                            document.AppendLine($"Dialogue: 1,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,0,0,0,,{innerGlow}{text}");
                            document.AppendLine($"Dialogue: 2,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,0,0,0,,{foreground}{text}");
                            break;
                        }

                        default:
                        {
                            var overrides = $"{{{baseOverrides}\\c{color}\\bord0\\shad0{fade}}}";
                            document.AppendLine($"Dialogue: 0,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,0,0,0,,{overrides}{text}");
                            break;
                        }
                    }
                }
            }

            if (includeProductionStamp && producedUtc.HasValue && blockDurationSeconds > 0)
            {
                var stampStartSeconds = Math.Max(0, blockDurationSeconds - 5.0);
                var stampEndSeconds = blockDurationSeconds;
                var stampText = $"© {producedUtc.Value.Year}   Produced {producedUtc.Value:yyyy-MM-dd HH:mm} UTC";
                var stampOverrides = $"{{\\an3\\pos({frameWidth - 40},{frameHeight - 32})\\fn{EscapeOverride(_options.FontFamily)}\\b400\\fs22\\c&H000000&\\1a&H66&\\4c&HFFFFFF&\\4a&H99&\\bord0\\shad1}}";

                document.AppendLine($"Dialogue: 10,{FormatTime(stampStartSeconds)},{FormatTime(stampEndSeconds)},Default,,0,0,0,,{stampOverrides}{EscapeText(stampText)}");
            }

            return document.ToString();
        }

        private static bool AppendCapabilityCards(StringBuilder document, VideoAssemblyBlock block, double duration, int w, int h)
        {
            if (block.Key?.StartsWith("capability-slide-", StringComparison.Ordinal) != true || block.Labels == null) return false;
            var points = new List<string>();
            string title = null;
            foreach (var label in block.Labels)
            {
                var value = label?.Text?.TrimStart();
                if (String.IsNullOrWhiteSpace(value)) continue;
                if (value.StartsWith("•", StringComparison.Ordinal))
                {
                    var point = value.Substring(1).Trim();
                    if (point.Length > 0) points.Add(point);
                }
                else if (title == null && points.Count == 0) title = value.Trim();
                else return false;
            }
            if (points.Count == 0) return false;

            // All coordinates use the output's ASS PlayRes. Keep the bottom clear for controls.
            bool portrait = h > w;
            int unit = Math.Min(w, h);
            int left = w * (portrait ? 6 : 12) / 100;
            int top = h * (portrait ? 10 : 7) / 100;
            int pad = unit / 16;
            int x = left + pad;
            int width = w - 2 * x;
            int bottom = h * (portrait ? 82 : 86) / 100;
            int gap = Math.Min(unit / 45, (bottom - top) / (points.Count * 6));
            const string gold = "42CAFF";

            void Draw(int layer, double start, double end, int px, int py, string tags, string content)
            {
                int ms = (int)Math.Min(260, duration / points.Count * 400);
                string position = start == 0 || ms == 0
                    ? $@"\pos({px},{py})"
                    : $@"\move({px},{py + unit / 55},{px},{py},0,{ms})\fad({ms},0)";
                document.AppendLine($"Dialogue: {layer},{FormatTime(start)},{FormatTime(end)},Default,,0,0,0,,{{{position}{tags}}}{content}");
            }

            void Box(int layer, double start, double end, int px, int py, int dx, int dy, int r, string color, string alpha, string effect = "")
            {
                int k = r * 45 / 100;
                string path = $"m {r} 0 l {dx-r} 0 b {dx-k} 0 {dx} {k} {dx} {r} l {dx} {dy-r} b {dx} {dy-k} {dx-k} {dy} {dx-r} {dy} " +
                    $"l {r} {dy} b {k} {dy} 0 {dy-k} 0 {dy-r} l 0 {r} b 0 {k} {k} 0 {r} 0";
                Draw(layer, start, end, px, py, $@"\an7\p1\c&H{color}&\1a&H{alpha}&{effect}", path);
            }

            (string text, int size, int height) Fit(string value, int maxWidth, int maxHeight, int size)
            {
                while (true)
                {
                    string wrapped = WrapText(value, size, maxWidth * 7 / 6);
                    var lines = wrapped.Split('\n');
                    int longest = 0;
                    foreach (var line in lines) longest = Math.Max(longest, line.Length);
                    int height = lines.Length * size;
                    if (size <= 1 || (height <= maxHeight && longest * size * 0.48 <= maxWidth))
                        return (EscapeText(wrapped), size, height);
                    size -= Math.Min(2, size - 1);
                }
            }

            void Caption(string text, int size, double start, int px, int cy) =>
                Draw(4, start, duration, px, cy, $@"\an4\b800\fs{size}\c&HFFFFFF&\shad1\4a&H88&", text);

            int rim = Math.Max(1, unit / 440);
            int radius = unit / 22;
            Box(0, 0, duration, left, top, w - 2 * left, bottom - top, radius, "3D210D", "23",
                $@"\bord{rim}\3c&HF5DBBC&\3a&H66&\shad{rim*3}\4a&H90&");
            int first = top + pad;
            if (title != null)
            {
                var heading = Fit(title, width, h * (portrait ? 17 : 20) / 100, unit / 10);
                Caption(heading.text, heading.size, 0, x, top + pad * 2 / 3 + heading.height / 2);
                int rule = top + pad + heading.height;
                Box(1, 0, duration, x, rule, unit / 5, unit / 72, unit / 144, gold, "00");
                first = rule + pad;
            }

            int pitch = (bottom - pad * 2 / 3 + gap - first) / points.Count;
            int row = pitch - gap;
            int tick = Math.Min(unit / 11, row * 3 / 5);
            int tx = x + pad * 3 / 2 + tick;
            int available = w - x - tx - pad / 2;
            int font = unit / 13;
            foreach (var point in points)
                font = Fit(point, available, row * 9 / 10, font).size;

            for (int i = 0; i < points.Count; i++)
            {
                double start = duration * i / points.Count;
                double next = duration * (i + 1) / points.Count;
                int y = first + i * pitch;
                int r = Math.Min(unit / 32, row / 4);
                int edge = Math.Max(2, unit / 175);
                // Keep the blue halo behind the card, then draw a crisp outline on top.
                Box(1, start, next, x, y, width, row, r, "FFB716", "24", $@"\bord{edge}\3c&HFFAB00&\blur{edge*3}");
                Box(2, start, duration, x, y, width, row, r, "55351E", "08",
                    $@"\bord{rim}\3c&HAA8160&\3a&H65&");
                Box(3, start, next, x, y, width, row, r, "462508", "44",
                    $@"\bord{edge}\3c&HFFBD27&");
                Draw(3, start, duration, x + pad * 3 / 4, y + row / 2,
                    $@"\an4\p1\c&H{gold}&", $"m 0 {tick/2} l {tick/8} {tick*3/8} {tick*3/8} {tick*5/8} {tick*7/8} {tick/8} {tick} {tick/4} {tick*3/8} {tick*7/8}");
                var body = Fit(points[i], available, row * 9 / 10, font);
                Caption(body.text, body.size, start, tx, y + row / 2);
            }
            return true;
        }

        private static int ResolveAlignment(VideoAssemblyTextAlignment alignment)
        {
            switch (alignment)
            {
                case VideoAssemblyTextAlignment.Center:
                    return 8;
                case VideoAssemblyTextAlignment.Right:
                    return 9;
                default:
                    return 7;
            }
        }

        private static string WrapText(string text, int fontSize, int? maxWidth)
        {
            if (!maxWidth.HasValue || maxWidth.Value <= 0 || String.IsNullOrWhiteSpace(text)) return text;

            var approximateCharactersPerLine = Math.Max(1, (int)Math.Floor(maxWidth.Value / Math.Max(1, fontSize * 0.56)));
            var words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var lines = new List<string>();
            var currentLine = new StringBuilder();

            foreach (var word in words)
            {
                if (currentLine.Length > 0 && currentLine.Length + 1 + word.Length > approximateCharactersPerLine)
                {
                    lines.Add(currentLine.ToString());
                    currentLine.Clear();
                }

                if (currentLine.Length > 0) currentLine.Append(' ');
                currentLine.Append(word);
            }

            if (currentLine.Length > 0) lines.Add(currentLine.ToString());
            return String.Join("\n", lines);
        }

        private static string EscapeText(string value)
        {
            return value.Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}").Replace("\r\n", "\\N").Replace("\n", "\\N").Replace("\r", "\\N");
        }

        private static string EscapeOverride(string value)
        {
            return (value ?? String.Empty).Replace("\\", "\\\\").Replace("{", String.Empty).Replace("}", String.Empty);
        }

        private static string ConvertColor(string htmlColor)
        {
            var value = (htmlColor ?? "#FFFFFF").TrimStart('#');
            var red = value.Substring(0, 2);
            var green = value.Substring(2, 2);
            var blue = value.Substring(4, 2);
            return $"&H00{blue}{green}{red}&";
        }

        private static string FormatTime(double seconds)
        {
            var value = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return String.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}.{3:00}", (int)value.TotalHours, value.Minutes, value.Seconds, value.Milliseconds / 10);
        }
    }
}
