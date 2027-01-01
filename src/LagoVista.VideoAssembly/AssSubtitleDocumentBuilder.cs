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
            if (UsesMultilineLayout(label)) return label.FontSize;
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

        internal static bool UsesMultilineLayout(VideoAssemblyTextLabel label)
            => label.MaxWidth > 0 || (label.Text?.IndexOfAny(new[] { '\r', '\n' }) ?? -1) >= 0;

        internal string BuildMeasured(VideoAssemblyBlock block, double blockDurationSeconds, int frameWidth, int frameHeight, DateTime? producedUtc, bool includeProductionStamp, Dictionary<VideoAssemblyTextLabel, int> widths)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));

            var document = new StringBuilder();
            document.AppendLine("[Script Info]");
            document.AppendLine("ScriptType: v4.00+");
            document.AppendLine("Kerning: yes");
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

                    var lato = String.Equals(_options.FontFamily, "Lato", StringComparison.OrdinalIgnoreCase);
                    var weight = label.Bold ? (lato ? 700 : 800) : 400;
                    var color = ConvertColor(label.Color);
                    var effectColor = ConvertColor(label.EffectColor);
                    var alignment = ResolveAlignment(label.Alignment);
                    var fadeInMilliseconds = (int)Math.Round(label.FadeInSeconds * 1000);
                    var fadeOutMilliseconds = (int)Math.Round(label.FadeOutSeconds * 1000);
                    var fade = fadeInMilliseconds > 0 || fadeOutMilliseconds > 0 ? $"\\fad({fadeInMilliseconds},{fadeOutMilliseconds})" : String.Empty;
                    // Use libass glyph metrics and greedy word wrapping, not estimated character counts.
                    // Explicit line breaks remain hard breaks. A max-width label is a multiline text box.
                    var text = EscapeText(label.Text);
                    var wrap = label.MaxWidth > 0;
                    var margin = wrap ? Math.Max(0, (frameWidth - Math.Min(frameWidth, label.MaxWidth.Value)) / 2) : 0;
                    var rightMargin = wrap ? Math.Max(0, frameWidth - Math.Min(frameWidth, label.MaxWidth.Value) - margin) : 0;
                    var eventMargins = $"{margin},{rightMargin},0";
                    var size = widths != null && widths.TryGetValue(label, out var measured)
                        ? FitFontSize(label, frameWidth, measured) : label.FontSize;
                    // libass sizes by ascent + descent. Lato's 2400 design units span 2000 units/em.
                    // Apply once to both measurement and final output, leaving the authored CSS size intact.
                    var assSize = (lato ? size * 1.2 : size).ToString("0.###", CultureInfo.InvariantCulture);
                    var baseOverrides = $"\\an{alignment}\\pos({label.X},{label.Y})\\fn{EscapeOverride(_options.FontFamily)}\\b{weight}\\fs{assSize}\\q{(wrap ? 1 : 2)}";

                    switch (label.Effect)
                    {
                        case VideoAssemblyTextEffect.DropShadow:
                        {
                            var overrides = $"{{{baseOverrides}\\c{color}\\4c{effectColor}\\bord0\\shad3{fade}}}";
                            document.AppendLine($"Dialogue: 0,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,{eventMargins},,{overrides}{text}");
                            break;
                        }

                        case VideoAssemblyTextEffect.Glow:
                        {
                            var wideGlow = $"{{{baseOverrides}\\1a&HFF&\\3c{effectColor}\\3a&HBF&\\bord8\\blur6\\shad0{fade}}}";
                            var innerGlow = $"{{{baseOverrides}\\1a&HFF&\\3c{effectColor}\\3a&H73&\\bord4\\blur3\\shad0{fade}}}";
                            var foreground = $"{{{baseOverrides}\\c{color}\\bord0\\shad0\\blur0{fade}}}";

                            document.AppendLine($"Dialogue: 0,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,{eventMargins},,{wideGlow}{text}");
                            document.AppendLine($"Dialogue: 1,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,{eventMargins},,{innerGlow}{text}");
                            document.AppendLine($"Dialogue: 2,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,{eventMargins},,{foreground}{text}");
                            break;
                        }

                        default:
                        {
                            var overrides = $"{{{baseOverrides}\\c{color}\\bord0\\shad0{fade}}}";
                            document.AppendLine($"Dialogue: 0,{FormatTime(startSeconds)},{FormatTime(endSeconds)},Default,,{eventMargins},,{overrides}{text}");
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

        public string BuildAssemblyStamp(double durationSeconds, int frameWidth, int frameHeight, string productionCode, double followingSeconds = 0)
        {
            var document = new StringBuilder(Build(new VideoAssemblyBlock(), durationSeconds, frameWidth, frameHeight));
            var size = Math.Max(18, Math.Min(frameWidth, frameHeight) / 18);
            var pad = Math.Max(3, size / 6);
            var style = $"Style: Production,{_options.FontFamily},{size},&H00FFFFFF,&H00FFFFFF,&H28101010,&H28101010,-1,0,0,0,100,100,0,0,3,{pad},0,3,0,0,0,1";
            document.Replace("[Events]", style + Environment.NewLine + "[Events]");
            var position = $"{{\\an3\\pos({frameWidth * 94 / 100},{frameHeight * 91 / 100})}}";
            document.AppendLine($"Dialogue: 10,{FormatTime(Math.Max(0, durationSeconds + followingSeconds - 3))},{FormatTime(durationSeconds + 1)},Production,,0,0,0,,{position}{EscapeText(productionCode)}");
            return document.ToString();
        }


        private static bool AppendCapabilityCards(StringBuilder document, VideoAssemblyBlock block, double duration, int w, int h)
        {
            if (block.Key?.StartsWith("capability-slide-", StringComparison.Ordinal) != true || block.Labels == null) return false;
            var points = new List<string>();
            var icons = new List<string>();
            string title = null;
            foreach (var label in block.Labels)
            {
                var value = label?.Text?.TrimStart();
                if (String.IsNullOrWhiteSpace(value)) continue;
                if (value.StartsWith("•", StringComparison.Ordinal))
                {
                    var point = value.Substring(1).Trim();
                    if (point.Length > 0)
                    {
                        points.Add(point);
                        icons.Add(IconPath(label.BulletIconKey));
                    }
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
                if (icons[i] != null)
                {
                    int scale = tick * 100 / 22;
                    Draw(3, start, duration, x + pad * 3 / 4 + tick / 2, y + row / 2,
                        $@"\an5\p1\fscx{scale}\fscy{scale}\bord{Math.Max(1, tick / 24)}\3c&H{gold}&\c&H{gold}&", icons[i]);
                }
                else
                {
                    Draw(3, start, duration, x + pad * 3 / 4, y + row / 2,
                        $@"\an4\p1\c&H{gold}&", $"m 0 {tick/2} l {tick/8} {tick*3/8} {tick*3/8} {tick*5/8} {tick*7/8} {tick/8} {tick} {tick/4} {tick*3/8} {tick*7/8}");
                }
                var body = Fit(points[i], available, row * 9 / 10, font);
                Caption(body.text, body.size, start, tx, y + row / 2);
            }
            return true;
        }

        // Outline paths in a 24-unit square. Retrace each stroke so libass draws
        // only its rounded border, without filling the inside of the symbol.
        private static string IconPath(string key)
        {
            string strokes = key?.Trim().ToLowerInvariant() switch
            {
                "shield-check" => "12 2 21 6 21 13 18 18 12 22 6 18 3 13 3 6 12 2|8 12 11 15 16 9",
                "laptop-check" => "4 17 4 4 20 4 20 17 4 17|1 20 23 20|8 10 11 13 16 8",
                "layers" => "2 7 12 2 22 7 12 12 2 7|2 12 12 17 22 12|2 17 12 22 22 17",
                "target" => "22 12 21 16 19 19 16 21 12 22 8 21 5 19 3 16 2 12 3 8 5 5 8 3 12 2 16 3 19 5 21 8 22 12|18 12 18 14 16 16 14 18 12 18 10 18 8 16 6 14 6 12 6 10 8 8 10 6 12 6 14 6 16 8 18 10 18 12|14 12 14 13 13 13 13 14 12 14 11 14 11 13 10 13 10 12 10 11 11 11 11 10 12 10 13 10 13 11 14 11 14 12",
                "clipboard-check" => "8 4 4 4 4 22 20 22 20 4 16 4|8 2 16 2 16 6 8 6 8 2|8 13 11 16 16 10",
                "user" => "16 7 16 9 15 10 14 11 12 11 10 11 9 10 8 9 8 7 8 5 9 4 10 3 12 3 14 3 15 4 16 5 16 7|4 21 4 19 6 16 9 15 15 15 18 16 20 19 20 21",
                "users" => "13 7 13 9 12 10 11 11 9 11 7 11 6 10 5 9 5 7 5 5 6 4 7 3 9 3 11 3 12 4 13 5 13 7|2 21 2 18 5 15 13 15 16 18 16 21|16 3 19 5 19 9 16 11|19 15 22 18 22 21",
                "inbox" => "2 13 6 4 18 4 22 13 22 20 2 20 2 13 8 13 10 16 14 16 16 13 22 13",
                "send" => "2 10 22 2 14 22 10 14 2 10|10 14 22 2",
                "package" => "2 7 12 2 22 7 12 12 2 7|2 7 2 17 12 22 22 17 22 7|12 12 12 22|7 5 17 10",
                "file-text" => "5 2 15 2 20 7 20 22 5 22 5 2|15 2 15 7 20 7|9 12 16 12|9 16 16 16",
                "search" => "18 10 17 13 16 16 13 17 10 18 7 17 4 16 3 13 2 10 3 7 4 4 7 3 10 2 13 3 16 4 17 7 18 10|16 16 22 22",
                "chart" => "3 3 3 21 22 21|8 16 8 11|14 16 14 5|20 16 20 8",
                "calendar" => "3 5 21 5 21 21 3 21 3 5|3 10 21 10|8 2 8 7|16 2 16 7|8 15 11 18 16 13",
                "clock" => "22 12 21 16 19 19 16 21 12 22 8 21 5 19 3 16 2 12 3 8 5 5 8 3 12 2 16 3 19 5 21 8 22 12|12 6 12 12 16 14",
                "lock" => "4 10 20 10 20 22 4 22 4 10|7 10 7 6 9 3 12 2 15 3 17 6 17 10|12 15 12 17",
                "key" => "22 8 22 10 20 12 18 14 16 14 14 14 12 12 10 10 10 8 10 6 12 4 14 2 16 2 18 2 20 4 22 6 22 8|12 12 2 22|5 19 8 22|8 16 10 18",
                "settings" => "16 12 16 14 15 15 14 16 12 16 10 16 9 15 8 14 8 12 8 10 9 9 10 8 12 8 14 8 15 9 16 10 16 12|10 2 14 2 15 5 18 6 21 6 23 10 20 12 20 14 22 17 19 20 16 19 14 20 14 22 10 22 9 19 6 18 3 19 1 15 4 12 4 10 2 7 5 4 8 5 10 2",
                "workflow" => "2 2 10 2 10 10 2 10 2 2|14 14 22 14 22 22 14 22 14 14|6 10 6 16 8 18 14 18",
                "link" => "9 14 15 8|8 9 4 13 2 17 4 21 8 22 11 20 15 16|9 8 14 3 18 2 22 6 21 10 17 14",
                "database" => "3 6 5 4 12 3 19 4 21 6 19 8 12 9 5 8 3 6 3 18 6 20 12 21 18 20 21 18 21 6|3 12 6 14 12 15 18 14 21 12",
                "cloud" => "6 19 3 18 1 14 2 11 5 9 7 5 11 4 15 5 18 10 21 11 23 14 22 17 19 19 6 19",
                "globe" => "22 12 21 16 19 19 16 21 12 22 8 21 5 19 3 16 2 12 3 8 5 5 8 3 12 2 16 3 19 5 21 8 22 12|2 12 22 12|12 2 9 6 8 12 9 18 12 22 15 18 16 12 15 6 12 2",
                "mail" => "2 5 22 5 22 19 2 19 2 5|2 6 12 13 22 6",
                "message" => "3 3 21 3 21 17 9 17 3 22 3 3|8 8 16 8|8 12 13 12",
                "lightbulb" => "9 17 8 14 5 10 5 7 7 4 12 2 17 4 19 7 19 10 16 14 15 17 9 17|10 21 14 21",
                "flag" => "4 22 4 3 10 2 16 5 21 4 21 15 16 16 10 13 4 14",
                "star" => "12 2 15 9 22 9 17 14 18 21 12 18 6 21 7 14 2 9 9 9 12 2",
                "heart" => "12 21 3 12 2 7 5 4 9 4 12 7 15 4 19 4 22 7 21 12 12 21",
                "alert" => "12 2 23 21 1 21 12 2|12 9 12 13|12 17 12 18",
                "wrench" => "15 2 10 6 10 11 2 19 5 22 13 14 18 14 22 9 22 6 18 10 14 6 18 2 15 2",
                "code" => "7 6 1 12 7 18|17 6 23 12 17 18|14 3 10 21",
                "refresh" => "3 10 5 6 9 3 15 3 21 9 15 9|21 9 21 3|21 14 19 18 15 21 9 21 3 15 9 15|3 15 3 21",
                "eye" => "1 12 6 6 12 4 18 6 23 12 18 18 12 20 6 18 1 12|16 12 16 14 15 15 14 16 12 16 10 16 9 15 8 14 8 12 8 10 9 9 10 8 12 8 14 8 15 9 16 10 16 12",
                "list" => "3 5 4 5|9 5 21 5|3 12 4 12|9 12 21 12|3 19 4 19|9 19 21 19",
                "folder" => "2 4 9 4 12 7 22 7 22 20 2 20 2 4",
                "briefcase" => "2 7 22 7 22 21 2 21 2 7|8 7 8 3 16 3 16 7|2 12 22 12|12 12 12 15",
                "truck" => "2 17 2 5 15 5 15 17 8 17|15 8 19 8 22 12 22 17 21 17|15 12 22 12|7 18 7 19 6 19 6 20 5 20 4 20 4 19 3 19 3 18 3 17 4 17 4 16 5 16 6 16 6 17 7 17 7 18|20 18 20 19 19 19 19 20 18 20 17 20 17 19 16 19 16 18 16 17 17 17 17 16 18 16 19 16 19 17 20 17 20 18",
                "receipt" => "5 2 8 4 12 2 16 4 19 2 19 22 16 20 12 22 8 20 5 22 5 2|9 9 15 9|9 14 15 14",
                _ => null
            };
            if (strokes == null) return null;
            var path = new StringBuilder();
            foreach (var stroke in strokes.Split('|'))
            {
                var coords = stroke.Split(' ');
                path.Append($"m {coords[0]} {coords[1]} l ");
                for (int j = 2; j < coords.Length; j += 2)
                    path.Append($"{coords[j]} {coords[j + 1]} ");
                for (int j = coords.Length - 4; j >= 0; j -= 2)
                    path.Append($"{coords[j]} {coords[j + 1]} ");
            }
            return path.ToString().TrimEnd();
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
