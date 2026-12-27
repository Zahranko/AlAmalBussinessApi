using AlAmalBusiness.Application.Services.Interface.AiTeam;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace AlAmalBusiness.Api.AiTeam
{
    // The words on a post picture (added 2026-12-27, the owner: "it's just a
    // template with a photo, it feels dead"). The image model can't write
    // Arabic (garbled letters were the first complaint), so it draws no text
    // and this writes the brief's badge, headline and sub-line on top:
    // HarfBuzz shapes the Arabic (joined letters, right to left), Tajawal is
    // embedded (the chiseled container has no fonts; OFL, licence beside it).
    //
    // Place: top / bottom get a soft shade fading in from that edge, middle a
    // rounded panel; tone light = white words on dark, dark = navy on light.
    // Arabic lines are right-aligned (centred in the middle); the bottom block
    // stops above the logo plate so the two never touch.
    internal static class PostText
    {
        private static readonly Lazy<SKTypeface> Heavy = new(() => Load("AiTeam.Tajawal-ExtraBold.ttf"));
        private static readonly Lazy<SKTypeface> Regular = new(() => Load("AiTeam.Tajawal-Medium.ttf"));

        private static readonly SKColor Navy = new(0x00, 0x55, 0x7a);

        private static SKColor Color(string? hex, SKColor fallback) =>
            hex != null && SKColor.TryParse(hex, out var c) ? c.WithAlpha(255) : fallback;

        private static SKColor Mix(SKColor a, SKColor b, float t) => new(
            (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

        private static SKTypeface Load(string name)
        {
            using var s = typeof(PostText).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"The embedded font {name} is missing.");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            ms.Position = 0;
            return SKTypeface.FromStream(ms) ?? throw new InvalidOperationException($"The font {name} could not be read.");
        }

        private sealed record Line(string Text, SKFont Font, SKShaper Shaper, float Width);

        // bottomLimit: the lowest y the words may reach (the logo plate's top).
        public static void Draw(SKCanvas canvas, int width, int height, AiImageText text, float bottomLimit)
        {
            var headline = Tidy(text.Headline, 80);
            if (headline.Length == 0) return;
            var subline = Tidy(text.Subline, 160);
            var badge = Tidy(text.Badge, 24);
            var place = text.Place is "top" or "middle" ? text.Place : "bottom";
            var light = text.Tone != "dark";
            var wide = width > height * 1.4f; // 16:9: less room, smaller words
            var navy = Color(text.Primary, Navy);
            var brand = navy;
            var cream = Color(text.Accent, SKColors.White);

            const float side = 72;
            var maxWidth = width - side * 2 - (place == "middle" ? 48 : 0);
            using var heavyShaper = new SKShaper(Heavy.Value);
            using var regularShaper = new SKShaper(Regular.Value);

            // The headline as big as fits in two lines (three only if it must).
            var size = wide ? 58f : 84f;
            List<Line> head;
            while (true)
            {
                var font = new SKFont(Heavy.Value, size);
                head = Wrap(headline, font, heavyShaper, maxWidth);
                if (head.Count <= 2 || size <= (wide ? 40 : 54)) break;
                size -= 6;
            }
            head = Balance(headline, head, heavyShaper, maxWidth);
            var subSize = Math.Max(wide ? 26f : 32f, size * 0.5f);
            var sub = new List<Line>();
            if (subline.Length > 0)
            {
                var subFont = new SKFont(Regular.Value, subSize);
                sub = Balance(subline, Wrap(subline, subFont, regularShaper, maxWidth), regularShaper, maxWidth).Take(3).ToList();
            }
            var headGap = size * 1.18f;
            var subGap = subSize * 1.4f;
            var badgeSize = wide ? 24f : 30f;
            var badgeH = badge.Length == 0 ? 0 : badgeSize * 1.9f;

            var blockH = (badgeH > 0 ? badgeH + 22 : 0) + head.Count * headGap + (sub.Count > 0 ? 14 + sub.Count * subGap : 0);
            var top = place switch
            {
                "top" => wide ? 48f : 84f,
                "middle" => (height - blockH) / 2,
                _ => Math.Max(40f, bottomLimit - 40 - blockH),
            };

            // The shade or panel first, so the words always read.
            // The shade: the brand colour taken very dark, or the cream.
            var ink = light ? Mix(navy, SKColors.Black, 0.72f) : cream;
            if (place == "middle")
            {
                using var panel = new SKPaint { Color = ink.WithAlpha(light ? (byte)150 : (byte)215), IsAntialias = true };
                canvas.DrawRoundRect(SKRect.Create(side - 8, top - 40, width - (side - 8) * 2, blockH + 80), 36, 36, panel);
            }
            else
            {
                var from = place == "top" ? 0f : Math.Max(0, top - 200);
                var to = place == "top" ? top + blockH + 200 : height;
                var strong = ink.WithAlpha(light ? (byte)175 : (byte)225);
                var clear = ink.WithAlpha(0);
                using var shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, from), new SKPoint(0, to),
                    place == "top" ? new[] { strong, strong.WithAlpha((byte)(strong.Alpha * 0.75)), clear } : new[] { clear, strong.WithAlpha((byte)(strong.Alpha * 0.75)), strong },
                    new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp);
                using var shade = new SKPaint { Shader = shader };
                canvas.DrawRect(SKRect.Create(0, from, width, to - from), shade);
            }

            var rtl = HasArabic(headline);
            var align = place == "middle" ? SKTextAlign.Center : rtl ? SKTextAlign.Right : SKTextAlign.Left;
            var x = align switch { SKTextAlign.Center => width / 2f, SKTextAlign.Right => width - side, _ => side };
            var color = light ? SKColors.White : navy;
            var y = top;

            if (badgeH > 0)
            {
                var font = new SKFont(Regular.Value, badgeSize);
                var w = Measure(badge, font, regularShaper) + badgeSize * 1.3f;
                var left = align switch { SKTextAlign.Center => x - w / 2, SKTextAlign.Right => x - w, _ => x };
                using (var pill = new SKPaint { Color = light ? SKColors.White : brand, IsAntialias = true })
                    canvas.DrawRoundRect(SKRect.Create(left, y, w, badgeH), badgeH / 2, badgeH / 2, pill);
                using var bp = new SKPaint { Color = light ? brand : SKColors.White, IsAntialias = true };
                DrawLine(canvas, new Line(badge, font, regularShaper, w - badgeSize * 1.3f), left + w / 2, y + badgeH / 2 + Middle(font), SKTextAlign.Center, bp);
                y += badgeH + 22;
            }

            using var shadow = light ? SKImageFilter.CreateDropShadow(0, 3, 6, 6, new SKColor(0, 0, 0, 110)) : null;
            using (var hp = new SKPaint { Color = color, IsAntialias = true, ImageFilter = shadow })
                foreach (var line in head)
                {
                    DrawLine(canvas, line, x, y + headGap * 0.82f, align, hp);
                    y += headGap;
                }
            if (sub.Count > 0)
            {
                y += 14;
                using var sp = new SKPaint { Color = color.WithAlpha(235), IsAntialias = true, ImageFilter = shadow };
                foreach (var line in sub)
                {
                    DrawLine(canvas, line, x, y + subGap * 0.75f, align, sp);
                    y += subGap;
                }
            }
        }

        // Greedy word wrap, measured on the shaped text (Arabic letters change
        // width once joined, so counting characters would be wrong).
        private static List<Line> Wrap(string text, SKFont font, SKShaper shaper, float maxWidth)
        {
            var lines = new List<Line>();
            var current = "";
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var next = current.Length == 0 ? word : current + " " + word;
                if (current.Length > 0 && Measure(next, font, shaper) > maxWidth)
                {
                    lines.Add(new Line(current, font, shaper, Measure(current, font, shaper)));
                    current = word;
                }
                else current = next;
            }
            if (current.Length > 0) lines.Add(new Line(current, font, shaper, Measure(current, font, shaper)));
            return lines;
        }

        // Greedy wrapping fills the first lines and can leave one word alone on
        // the last ("... في وحدة أطفال / الأنابيب"). Keep the same number of
        // lines but find the narrowest width that still fits them, so the
        // lines come out about even.
        private static List<Line> Balance(string text, List<Line> lines, SKShaper shaper, float maxWidth)
        {
            if (lines.Count < 2) return lines;
            var font = lines[0].Font;
            float lo = lines.Max(l => l.Width) / lines.Count, hi = maxWidth;
            var best = lines;
            for (var i = 0; i < 12 && hi - lo > 2; i++)
            {
                var mid = (lo + hi) / 2;
                var tryLines = Wrap(text, font, shaper, mid);
                if (tryLines.Count <= lines.Count && tryLines.All(l => l.Width <= maxWidth)) { best = tryLines; hi = mid; }
                else lo = mid;
            }
            return best;
        }

        // HarfBuzz shapes one direction at a time and does no bidi, so a line
        // is cut into direction runs: in an Arabic line, numbers and English
        // words run left to right inside it (١٩٩٤, IVF), and the runs are laid
        // out from the right. A run of Arabic-Indic digits would be guessed
        // right-to-left (they are Arabic script), so it is shaped reversed.
        private static List<(string Text, bool Ltr)> Runs(string text)
        {
            var runs = new List<(string, bool)>();
            if (!HasArabic(text)) { runs.Add((text, true)); return runs; }
            int Strong(char c) => char.IsAsciiLetterOrDigit(c) || c is >= '\u0660' and <= '\u0669' or >= '\u06F0' and <= '\u06F9' ? 1
                : char.IsLetter(c) ? -1 : 0;
            var kind = text.Select(Strong).ToArray();
            // A neutral (space, %, -) between two left-to-right characters joins them.
            for (var i = 0; i < kind.Length; i++)
            {
                if (kind[i] != 0) continue;
                var prev = Array.FindLastIndex(kind, i, k => k != 0);
                var next = Array.FindIndex(kind, i, k => k != 0);
                // % + - . , : / stuck to a digit stay with the number (20%, 1994-2026).
                var digitBeside = "%+-.,:/".Contains(text[i]) &&
                    (i > 0 && char.IsDigit(text[i - 1]) || i + 1 < text.Length && char.IsDigit(text[i + 1]));
                kind[i] = digitBeside || prev >= 0 && next >= 0 && kind[prev] == 1 && kind[next] == 1 ? 1 : -1;
            }
            var start = 0;
            for (var i = 1; i <= text.Length; i++)
            {
                if (i < text.Length && kind[i] == kind[start]) continue;
                runs.Add((text[start..i], kind[start] == 1));
                start = i;
            }
            return runs;
        }

        private static string ForShaping((string Text, bool Ltr) run) =>
            run.Ltr && HasArabic(run.Text) ? new string(run.Text.Reverse().ToArray()) : run.Text;

        private static float Measure(string text, SKFont font, SKShaper shaper) =>
            Runs(text).Sum(r => shaper.Shape(ForShaping(r), font).Width);

        private static void DrawLine(SKCanvas canvas, Line line, float x, float y, SKTextAlign align, SKPaint paint)
        {
            var runs = Runs(line.Text);
            var width = runs.Sum(r => line.Shaper.Shape(ForShaping(r), line.Font).Width);
            var left = align switch { SKTextAlign.Center => x - width / 2, SKTextAlign.Right => x - width, _ => x };
            if (runs.Count == 1 && runs[0].Ltr && !HasArabic(line.Text))
            {
                canvas.DrawShapedText(line.Shaper, line.Text, left, y, SKTextAlign.Left, line.Font, paint);
                return;
            }
            var cursor = left + width; // an Arabic line: runs from the right
            foreach (var run in runs)
            {
                var t = ForShaping(run);
                var w = line.Shaper.Shape(t, line.Font).Width;
                cursor -= w;
                canvas.DrawShapedText(line.Shaper, t, cursor, y, SKTextAlign.Left, line.Font, paint);
            }
        }

        // From a box's vertical centre to the baseline that centres the letters.
        private static float Middle(SKFont font)
        {
            var m = font.Metrics;
            return -(m.Ascent + m.Descent) / 2;
        }

        private static bool HasArabic(string s) => s.Any(c => c is >= '\u0600' and <= '\u06FF' or >= '\u0750' and <= '\u077F' or >= '\uFB50' and <= '\uFEFF');

        private static string Tidy(string? s, int max)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var one = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return one.Length <= max ? one : one[..max].TrimEnd();
        }
    }
}
