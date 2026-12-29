using AlAmalBusiness.Application.Services.Interface.PostTemplates;
using SkiaSharp;
using System.Globalization;

namespace AlAmalBusiness.Api.PostTemplates
{
    // A template rendered with sample Arabic words and a stand-in photo, and
    // the PNG saved as its preview.png. One code path for the website and the
    // MCP server (2026-12-29).
    public sealed class PostTemplatePreviewer
    {
        public const string SampleLine1 = "رحلتكِ نحو الأمومة تبدأ هنا";
        public const string SampleLine2 = "معكِ خطوة بخطوة";
        public const string SampleCategory = "وحدة أطفال الأنابيب";
        // Wide letters, for the longest-text test.
        private const string Wide = "مستشفى الأمل للنساء والولادة والأطفال ";

        private static readonly Lazy<byte[]> Photo = new(MakePhoto);
        private readonly IPostTemplateStore _store;
        private readonly IPostRenderer _renderer;

        public PostTemplatePreviewer(IPostTemplateStore store, IPostRenderer renderer)
        {
            _store = store;
            _renderer = renderer;
        }

        public sealed class Preview
        {
            public PostTemplateSummary? Template { get; set; }
            public PostRenderResult? Render { get; set; }
            public string? Error { get; set; }
            public bool NotFound { get; set; }
        }

        // longest = every slot filled to its maxChars with wide letters.
        public async Task<Preview> RenderAsync(string key, int? version, bool longest = false,
            string? line1 = null, string? line2 = null, string? category = null, CancellationToken ct = default)
        {
            var template = await _store.GetAsync(key, version);
            if (template == null) return new Preview { NotFound = true, Error = "No such template or version." };
            var c = template.Config;
            var values = new PostSlotValues
            {
                Photo = Photo.Value,
                PhotoContentType = "image/jpeg",
                Line1 = Pick(line1, longest, SampleLine1, Limit(c, "line1")),
                Line2 = Pick(line2, longest, SampleLine2, Limit(c, "line2")),
                Category = Pick(category, longest, SampleCategory, Limit(c, "category")),
            };
            var render = await _renderer.RenderAsync(template.Html, c, values, ct);
            // Only the default sample is the template's preview picture.
            if (render.Png.Length > 0 && !longest && line1 == null && line2 == null && category == null)
                await _store.SavePreviewAsync(template.Summary.Key, template.Summary.Version, render.Png);
            return new Preview { Template = (await _store.GetAsync(key, template.Summary.Version))?.Summary ?? template.Summary, Render = render };
        }

        private static int Limit(PostTemplateConfig c, string slot) => c.Slots.TryGetValue(slot, out var s) ? s.MaxChars : 30;

        private static string Pick(string? given, bool longest, string sample, int max)
        {
            if (!string.IsNullOrWhiteSpace(given)) return given.Trim();
            return longest ? Cut(string.Concat(Enumerable.Repeat(Wide, 8)), max) : Cut(sample, max);
        }

        // At most max letters, never ending on a space.
        private static string Cut(string s, int max)
        {
            var info = new StringInfo(s);
            return info.LengthInTextElements <= max ? s : info.SubstringByTextElements(0, max).TrimEnd();
        }

        // A soft stand-in photo with detail, so the "text over the photo"
        // check has pixels to see (no real picture shipped).
        private static byte[] MakePhoto()
        {
            using var bmp = new SKBitmap(1080, 1350);
            using (var canvas = new SKCanvas(bmp))
            {
                using var bg = new SKPaint
                {
                    Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(1080, 1350),
                        [new SKColor(0xD9, 0xC6, 0xB3), new SKColor(0x9F, 0xB8, 0xC4)], SKShaderTileMode.Clamp),
                };
                canvas.DrawRect(0, 0, 1080, 1350, bg);
                using var blob = new SKPaint { Color = new SKColor(255, 255, 255, 70), IsAntialias = true };
                canvas.DrawCircle(700, 520, 300, blob);
                blob.Color = new SKColor(60, 80, 100, 60);
                canvas.DrawCircle(330, 900, 240, blob);
                using var line = new SKPaint { Color = new SKColor(255, 255, 255, 40), StrokeWidth = 6, IsAntialias = true };
                for (var x = -1350; x < 1080; x += 60) canvas.DrawLine(x, 1350, x + 1350, 0, line);
            }
            using var img = SKImage.FromBitmap(bmp);
            return img.Encode(SKEncodedImageFormat.Jpeg, 88).ToArray();
        }
    }
}
