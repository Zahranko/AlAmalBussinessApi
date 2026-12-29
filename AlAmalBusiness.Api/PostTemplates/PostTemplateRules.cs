using System.Text.Json;
using System.Text.RegularExpressions;
using AlAmalBusiness.Application.Services.Interface.PostTemplates;

namespace AlAmalBusiness.Api.PostTemplates
{
    // What a template must be before it is saved (2026-12-29). The renderer
    // also runs every page with scripts off and the network blocked; these
    // rules make sure nothing in a template even asks for either, and that
    // it has every slot a post fills.
    internal static partial class PostTemplateRules
    {
        public const int MaxHtmlChars = 200_000;
        public const int MaxConfigChars = 20_000;
        public static readonly string[] TextSlots = ["line1", "line2", "category"];

        public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public static List<string> CheckHtml(string html)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(html)) { errors.Add("The template HTML is empty."); return errors; }
            if (html.Length > MaxHtmlChars) errors.Add($"The template HTML is over {MaxHtmlChars} characters.");

            foreach (var tag in ForbiddenTag().Matches(html).Select(m => m.Groups[1].Value.ToLowerInvariant()).Distinct())
                errors.Add($"<{tag}> is not allowed in a template.");
            if (EventAttribute().IsMatch(html)) errors.Add("Event attributes (onload=, onclick=...) are not allowed.");
            if (html.Contains("javascript:", StringComparison.OrdinalIgnoreCase) || html.Contains("vbscript:", StringComparison.OrdinalIgnoreCase))
                errors.Add("javascript: links are not allowed.");
            if (html.Contains("@import", StringComparison.OrdinalIgnoreCase)) errors.Add("@import is not allowed.");
            if (html.Contains("http-equiv", StringComparison.OrdinalIgnoreCase)) errors.Add("<meta http-equiv> is not allowed.");

            // Every url(...) and src/href/srcset/poster must be a slot, an
            // embedded data: URL or a #fragment: nothing from outside.
            foreach (Match m in CssUrl().Matches(html))
                if (!Allowed(m.Groups[1].Value)) errors.Add($"url({Short(m.Groups[1].Value)}) points outside the template; only data: URLs are allowed.");
            foreach (Match m in LinkAttribute().Matches(html))
                if (!Allowed(m.Groups[2].Value)) errors.Add($"{m.Groups[1].Value}=\"{Short(m.Groups[2].Value)}\" points outside the template; use {{{{photo}}}}, {{{{logo}}}}, a data: URL or #.");

            if (!html.Contains("{{photo}}", StringComparison.Ordinal)) errors.Add("The template has no {{photo}} slot.");
            if (!html.Contains("{{logo}}", StringComparison.Ordinal)) errors.Add("The template has no {{logo}} slot (the hospital's logo is on every post).");
            foreach (var slot in new[] { "photo", "logo" }.Concat(TextSlots))
                if (!html.Contains($"data-slot=\"{slot}\"", StringComparison.Ordinal)) errors.Add($"No element has data-slot=\"{slot}\".");
            foreach (var slot in TextSlots)
                if (!html.Contains("{{" + slot + "}}", StringComparison.Ordinal)) errors.Add($"The template has no {{{{{slot}}}}} slot.");
            return errors.Distinct().ToList();
        }

        // Parses and checks config.json. The store sets status and version
        // itself, whatever the caller sent.
        public static (PostTemplateConfig? Config, List<string> Errors) ParseConfig(string json)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(json)) return (null, ["config.json is empty."]);
            if (json.Length > MaxConfigChars) return (null, [$"config.json is over {MaxConfigChars} characters."]);
            PostTemplateConfig? c;
            try { c = JsonSerializer.Deserialize<PostTemplateConfig>(json); }
            catch (JsonException ex) { return (null, [$"config.json is not valid JSON: {ex.Message}"]); }
            if (c == null) return (null, ["config.json is empty."]);

            c.Name = (c.Name ?? "").Trim();
            if (c.Name.Length is 0 or > 80) errors.Add("config.json needs a name (at most 80 characters).");
            if (c.Width is < 320 or > 2160 || c.Height is < 320 or > 2700) errors.Add("width/height must be 320-2160 by 320-2700 px.");
            var p = c.Photo;
            if (p == null) errors.Add("config.json needs a photo box.");
            else
            {
                if (p.Width < 50 || p.Height < 50 || p.X < -c.Width || p.Y < -c.Height || p.X + p.Width > c.Width * 2 || p.Y + p.Height > c.Height * 2)
                    errors.Add("The photo box is out of range.");
                if (p.FocusX is < 0 or > 100 || p.FocusY is < 0 or > 100) errors.Add("photo.focusX/focusY are percentages (0-100).");
            }
            c.Slots ??= new();
            foreach (var slot in TextSlots)
                if (!c.Slots.ContainsKey(slot)) errors.Add($"config.json has no slot \"{slot}\".");
            foreach (var (name, s) in c.Slots)
            {
                if (!TextSlots.Contains(name)) { errors.Add($"\"{name}\" is not a slot (line1, line2, category)."); continue; }
                if (s.MaxChars is < 1 or > 80) errors.Add($"{name}.maxChars must be 1-80.");
                if (s.MinScale is < 0.5 or > 1) errors.Add($"{name}.minScale must be 0.5-1.");
                if (s.Group is { Length: > 40 }) errors.Add($"{name}.group is too long.");
            }
            return (errors.Count == 0 ? c : null, errors);
        }

        private static bool Allowed(string value)
        {
            var v = value.Trim().Trim('"', '\'').Trim();
            return v.Length == 0 || v.StartsWith('#') || v.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || v is "{{photo}}" or "{{logo}}";
        }

        private static string Short(string v) => v.Length > 60 ? v[..60] + "…" : v;

        [GeneratedRegex(@"<\s*(script|iframe|frame|frameset|object|embed|applet|link|base|form|input|button|textarea|select|video|audio|source|track|portal|template|slot|noscript)\b", RegexOptions.IgnoreCase)]
        private static partial Regex ForbiddenTag();

        [GeneratedRegex(@"\son[a-z]+\s*=", RegexOptions.IgnoreCase)]
        private static partial Regex EventAttribute();

        [GeneratedRegex(@"url\(\s*([^)]*)\)", RegexOptions.IgnoreCase)]
        private static partial Regex CssUrl();

        [GeneratedRegex(@"\b(src|href|srcset|poster|xlink:href|action|formaction|background|data)\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.IgnoreCase)]
        private static partial Regex LinkAttribute();
    }
}
