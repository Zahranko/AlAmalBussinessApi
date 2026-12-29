using AlAmalBusiness.Application.Services.Interface.AiTeam;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AlAmalBusiness.Api.AiTeam
{
    // IAiImageClient over Google's Gemini image model (REST generateContent),
    // then SkiaSharp crops the picture to Instagram's 4:5 portrait
    // (1080x1350) and puts the hospital logo (embedded AiTeam/Assets/logo.png)
    // on a white plate in the bottom-left corner.
    //
    // Config (Gemini section): ApiKey (secret, PROD_GEMINI_API_KEY; blank =
    // off), ImageModel (default gemini-2.5-flash-image), ImageCostUsd (what
    // one picture costs, counted in the team's monthly budget).
    // AiTeam:PublicBaseUrl is where Meta downloads the finished images from.
    public sealed class GeminiImageClient : IAiImageClient
    {
        private const int Width = 1080;
        // Instagram's post shapes, all 1080 wide.
        private static int HeightFor(string aspect) => aspect switch
        {
            "1:1" => 1080,
            "16:9" => 608,
            _ => 1350,
        };

        private readonly HttpClient _http;
        private readonly ILogger<GeminiImageClient> _logger;
        private readonly string? _key;
        private readonly string _model;
        private readonly decimal _cost;
        private readonly string _draftModel;
        private readonly decimal _draftCost;
        private readonly string? _size;
        private readonly string? _draftSize;
        private readonly string _publicBase;

        public GeminiImageClient(HttpClient http, IConfiguration config, ILogger<GeminiImageClient> logger)
        {
            _http = http;
            _logger = logger;
            _key = config["Gemini:ApiKey"]?.Trim();
            if (string.IsNullOrEmpty(_key)) _key = null;
            var model = config["Gemini:ImageModel"]?.Trim();
            _model = string.IsNullOrEmpty(model) ? "gemini-2.5-flash-image" : model;
            _cost = decimal.TryParse(config["Gemini:ImageCostUsd"], NumberStyles.Number, CultureInfo.InvariantCulture, out var c) ? c : 0.039m;
            // Drafts: the cheap image model (blank = the same as the final).
            var draft = config["Gemini:DraftModel"]?.Trim();
            _draftModel = string.IsNullOrEmpty(draft) ? _model : draft;
            // imageSize per model ("1K", "2K", "4K"; blank = the model's own);
            // the original Nano Banana (gemini-2.5-flash-image) takes none.
            _size = SizeFor(config["Gemini:ImageSize"], _model);
            _draftSize = _draftModel == _model ? _size : SizeFor(config["Gemini:DraftImageSize"], _draftModel);
            _draftCost = _draftModel == _model ? _cost
                : decimal.TryParse(config["Gemini:DraftCostUsd"], NumberStyles.Number, CultureInfo.InvariantCulture, out var dc) ? dc : 0.039m;
            var baseUrl = config["AiTeam:PublicBaseUrl"]?.Trim().TrimEnd('/');
            _publicBase = string.IsNullOrEmpty(baseUrl) ? "https://businessapi.alamalhospitaljo.com" : baseUrl;
        }

        private static string? SizeFor(string? size, string model)
        {
            size = size?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(size) || model.StartsWith("gemini-2.5-flash-image", StringComparison.OrdinalIgnoreCase)) return null;
            return size is "1K" or "2K" or "4K" ? size : null;
        }

        public bool IsEnabled => _key != null;
        public bool HasDraftModel => _draftModel != _model;

        public string PublicUrl(Guid key) => $"{_publicBase}/api/public/ai-images/{key:N}.jpg";

        public AiImageInput Logo => new() { Bytes = LogoBytes.Value, ContentType = "image/png" };

        public IReadOnlyList<AiImageInput> HouseExamples => HouseBytes.Value
            .Select(b => new AiImageInput { Bytes = b, ContentType = "image/jpeg" }).ToList();

        // Every embedded AiTeam.house.*.jpg, in name order.
        private static readonly Lazy<List<byte[]>> HouseBytes = new(() =>
        {
            var asm = typeof(GeminiImageClient).Assembly;
            return asm.GetManifestResourceNames()
                .Where(n => n.StartsWith("AiTeam.house.", StringComparison.Ordinal) && n.EndsWith(".jpg", StringComparison.Ordinal))
                .OrderBy(n => n, StringComparer.Ordinal)
                .Select(n =>
                {
                    using var s = asm.GetManifestResourceStream(n)!;
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    return ms.ToArray();
                })
                .ToList();
        });

        public AiImageResult Prepare(byte[] upload)
        {
            try
            {
                return new AiImageResult { Success = true, Bytes = Shrink(upload), ContentType = "image/jpeg" };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Uploaded template unreadable");
                return new AiImageResult { Error = "That file isn't a picture the server can read. Use a JPG or PNG." };
            }
        }

        public AiImageResult PlaceLogo(byte[] picture, string aspect)
        {
            if (aspect is not ("4:5" or "1:1" or "16:9")) aspect = "4:5";
            try
            {
                return new AiImageResult { Success = true, Bytes = WithLogoTopLeft(picture, HeightFor(aspect)), ContentType = "image/jpeg", Model = _model };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Couldn't put the logo on the template");
                return new AiImageResult { Error = "The template was made but the logo couldn't be added.", Model = _model };
            }
        }

        // A template's logo: the real one, top left, at its own size, as the
        // hospital's own templates have it. Straight on a light background;
        // on a dark or busy one, on a soft white plate so it still reads.
        internal static byte[] WithLogoTopLeft(byte[] picture, int height)
        {
            using var source = SKBitmap.Decode(picture) ?? throw new InvalidOperationException("The picture could not be decoded.");
            using var logo = SKBitmap.Decode(LogoBytes.Value) ?? throw new InvalidOperationException("The logo could not be decoded.");
            using var surface = SKSurface.Create(new SKImageInfo(Width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.White);
            var sampling = new SKSamplingOptions(SKCubicResampler.Mitchell);
            var scale = Math.Max((float)Width / source.Width, (float)height / source.Height);
            var w = source.Width * scale;
            var h = source.Height * scale;
            using (var src = SKImage.FromBitmap(source))
                canvas.DrawImage(src, SKRect.Create((Width - w) / 2, (height - h) / 2, w, h), sampling);

            // About 30% of the width, as on the hospital's template.
            var logoWidth = Width * 0.3f;
            var logoHeight = logo.Height * (logoWidth / logo.Width);
            var box = SKRect.Create(50, 44, logoWidth, logoHeight);
            if (!LightBehind(surface, SKRectI.Round(SKRect.Inflate(box, 12, 12))))
            {
                const float pad = 16;
                var plate = SKRect.Inflate(box, pad, pad);
                using var white = new SKPaint { Color = new SKColor(255, 255, 255, 248), IsAntialias = true };
                canvas.DrawRoundRect(plate, 22, 22, white);
            }
            using (var logoImage = SKImage.FromBitmap(logo))
                canvas.DrawImage(logoImage, box, sampling);

            using var image = surface.Snapshot();
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 92);
            return jpeg.ToArray();
        }

        // Light and calm enough for the navy and grey logo: bright on
        // average and without much going on.
        private static bool LightBehind(SKSurface surface, SKRectI area)
        {
            area.Intersect(SKRectI.Create(0, 0, surface.Canvas.DeviceClipBounds.Width, surface.Canvas.DeviceClipBounds.Height));
            if (area.IsEmpty) return true;
            using var bmp = new SKBitmap(new SKImageInfo(area.Width, area.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
            if (!surface.ReadPixels(bmp.Info, bmp.GetPixels(), bmp.RowBytes, area.Left, area.Top)) return true;
            var px = bmp.GetPixelSpan();
            double sum = 0, sq = 0; var n = 0;
            for (var y = 0; y < bmp.Height; y += 2)
                for (var x = 0; x < bmp.Width; x += 2)
                {
                    var o = y * bmp.RowBytes + x * 4;
                    var l = 0.299 * px[o] + 0.587 * px[o + 1] + 0.114 * px[o + 2];
                    sum += l; sq += l * l; n++;
                }
            var mean = sum / n;
            var sd = Math.Sqrt(Math.Max(0, sq / n - mean * mean));
            return mean >= 215 && sd <= 22;
        }

        public bool HasPhotoArea(byte[] template)
        {
            try
            {
                return TemplateFrame.HasPhotoArea(template, Width, HeightFor(AspectOf(template)));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Couldn't read the template's photo area");
                return false;
            }
        }

        public AiImageResult Frame(byte[] photo, byte[] template, string aspect)
        {
            if (aspect is not ("4:5" or "1:1" or "16:9")) aspect = "4:5";
            try
            {
                return new AiImageResult { Success = true, Bytes = Compose(photo, false, HeightFor(aspect), null, template), ContentType = "image/jpeg", Model = _model };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Couldn't put the template on the photo");
                return new AiImageResult { Error = "The template couldn't be put on the picture.", Model = _model };
            }
        }

        public string AspectOf(byte[] image)
        {
            try
            {
                using var codec = SKCodec.Create(new MemoryStream(image));
                if (codec == null) return "4:5";
                var r = (double)codec.Info.Width / codec.Info.Height;
                // Between the shapes' ratios (0.8, 1, 1.78).
                return r < 0.9 ? "4:5" : r < 1.35 ? "1:1" : "16:9";
            }
            catch
            {
                return "4:5";
            }
        }

        public async Task<AiImageResult> GenerateAsync(string prompt, IReadOnlyList<AiImageInput>? references = null, bool addLogo = true, string aspect = "4:5", CancellationToken ct = default)
        {
            var drawn = await DrawAsync(prompt, references, aspect, ct);
            if (!drawn.Success) return drawn;
            var done = Finish(drawn.Bytes, addLogo, aspect);
            done.CostUsd = drawn.CostUsd;
            return done;
        }

        public AiImageResult Finish(byte[] drawn, bool addLogo, string aspect, AiImageText? text = null, byte[]? template = null)
        {
            if (aspect is not ("4:5" or "1:1" or "16:9")) aspect = "4:5";
            if (string.IsNullOrWhiteSpace(text?.Headline)) text = null;
            if (text != null)
            {
                try
                {
                    return new AiImageResult { Success = true, Bytes = Compose(drawn, addLogo, HeightFor(aspect), text, template), ContentType = "image/jpeg", Model = _model };
                }
                catch (Exception ex)
                {
                    // A missing HarfBuzz native library lands here: keep the picture, without words.
                    _logger.LogError(ex, "Couldn't write the text on the AI image");
                }
            }
            try
            {
                return new AiImageResult { Success = true, Bytes = Compose(drawn, addLogo, HeightFor(aspect), null, template), ContentType = "image/jpeg", Model = _model, TextSkipped = text != null };
            }
            catch (Exception ex)
            {
                // A missing native SkiaSharp library lands here too, not in a crash.
                _logger.LogError(ex, "Couldn't put the logo on the AI image");
                return new AiImageResult { Error = "The picture was made but the logo couldn't be added.", Model = _model };
            }
        }

        public async Task<AiImageResult> DrawAsync(string prompt, IReadOnlyList<AiImageInput>? references = null, string aspect = "4:5", CancellationToken ct = default, bool draft = false)
        {
            if (aspect is not ("4:5" or "1:1" or "16:9")) aspect = "4:5";
            var model = draft ? _draftModel : _model;
            var cost = draft ? _draftCost : _cost;
            var size = draft ? _draftSize : _size;
            var fail = (string error) => new AiImageResult { Error = error, Model = model };
            if (_key == null) return fail("No Gemini API key is set.");

            var parts = new List<object>();
            foreach (var r in references ?? [])
                parts.Add(new { inline_data = new { mime_type = r.ContentType, data = Convert.ToBase64String(r.Bytes) } });
            parts.Add(new { text = prompt });
            var body = JsonSerializer.Serialize(new
            {
                contents = new[] { new { parts } },
                generationConfig = new
                {
                    responseModalities = new[] { "IMAGE" },
                    // The final at 2K is sharper once shrunk to the post size.
                    imageConfig = size != null
                        ? (object)new { aspectRatio = aspect, imageSize = size }
                        : new { aspectRatio = aspect },
                },
            });

            byte[] raw;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"v1beta/models/{Uri.EscapeDataString(model)}:generateContent")
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                };
                request.Headers.TryAddWithoutValidation("x-goog-api-key", _key);
                using var response = await _http.SendAsync(request, ct);
                var text = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Gemini image {Status}: {Body}", (int)response.StatusCode, text.Length > 500 ? text[..500] : text);
                    return fail((int)response.StatusCode == 429
                        ? "The image service is busy right now. Try again in a minute."
                        : "The image service answered with an error. Try again later.");
                }
                using var json = JsonDocument.Parse(text);
                var data = FindImage(json.RootElement);
                if (data == null)
                {
                    // Usually a safety block: the reason is in promptFeedback / finishReason.
                    _logger.LogWarning("Gemini returned no image: {Body}", text.Length > 500 ? text[..500] : text);
                    return fail("Joud couldn't make a picture for this idea (the image model declined). Try again, or change the image idea.");
                }
                raw = Convert.FromBase64String(data);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Gemini unreachable");
                return fail("The image service could not be reached.");
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return fail("The image service did not answer in time. Try again.");
            }
            catch (Exception ex) when (ex is JsonException or FormatException)
            {
                _logger.LogWarning(ex, "Gemini answer unreadable");
                return fail("The image service's answer could not be read.");
            }

            // Cropped to the post size, no logo yet: what جود checks and edits.
            try
            {
                return new AiImageResult { Success = true, Bytes = Compose(raw, false, HeightFor(aspect)), ContentType = "image/jpeg", Model = model, CostUsd = cost };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Couldn't read the AI image");
                return new AiImageResult { Error = "The picture was made but couldn't be read.", Model = model, CostUsd = cost };
            }
        }

        // candidates[0].content.parts[*].inlineData.data (base64). The Gemini 3
        // image models think in draft images first, marked "thought": true;
        // the last image that isn't a thought is the answer.
        private static string? FindImage(JsonElement root)
        {
            string? found = null;
            if (!root.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array) return null;
            foreach (var cand in candidates.EnumerateArray())
            {
                if (!cand.TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts)) continue;
                foreach (var part in parts.EnumerateArray())
                {
                    if (part.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True) continue;
                    if ((part.TryGetProperty("inlineData", out var inline) || part.TryGetProperty("inline_data", out inline))
                        && inline.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.String)
                        found = d.GetString();
                }
                if (found != null) return found;
            }
            return null;
        }

        private static readonly Lazy<byte[]> LogoBytes = new(() =>
        {
            using var s = typeof(GeminiImageClient).Assembly.GetManifestResourceStream("AiTeam.logo.png")
                ?? throw new InvalidOperationException("The embedded logo AiTeam.logo.png is missing.");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        });

        // Cover-crop to 1080x1350, then (addLogo) the logo on a white rounded
        // plate, bottom-left, 40px in from the edges.
        // A template as uploaded: its own shape, longest side at most 1350.
        public AiImageResult Thumb(byte[] picture, int maxSide)
        {
            try
            {
                return new AiImageResult { Success = true, Bytes = Shrink(picture, Math.Clamp(maxSide, 64, 1350)), ContentType = "image/jpeg", Model = _model };
            }
            catch (Exception)
            {
                return new AiImageResult { Error = "That is not a picture.", Model = _model };
            }
        }

        internal static byte[] Shrink(byte[] picture, int maxSide = 1350)
        {
            using var source = SKBitmap.Decode(picture) ?? throw new InvalidOperationException("The picture could not be decoded.");
            var scale = Math.Min(1f, (float)maxSide / Math.Max(source.Width, source.Height));
            var w = Math.Max(1, (int)Math.Round(source.Width * scale));
            var h = Math.Max(1, (int)Math.Round(source.Height * scale));
            using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            // White under a transparent PNG, as it would show on Instagram.
            surface.Canvas.Clear(SKColors.White);
            using (var src = SKImage.FromBitmap(source))
                surface.Canvas.DrawImage(src, SKRect.Create(0, 0, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
            using var image = surface.Snapshot();
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 92);
            return jpeg.ToArray();
        }

        internal static byte[] Compose(byte[] picture, bool addLogo = true, int height = 1350, AiImageText? text = null, byte[]? template = null)
        {
            var Height = height;
            using var source = SKBitmap.Decode(picture) ?? throw new InvalidOperationException("The image model's picture could not be decoded.");
            using var logo = SKBitmap.Decode(LogoBytes.Value) ?? throw new InvalidOperationException("The logo could not be decoded.");

            using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.White);
            var sampling = new SKSamplingOptions(SKCubicResampler.Mitchell);

            var scale = Math.Max((float)Width / source.Width, (float)Height / source.Height);
            var w = source.Width * scale;
            var h = source.Height * scale;
            using (var src = SKImage.FromBitmap(source))
                canvas.DrawImage(src, SKRect.Create((Width - w) / 2, (Height - h) / 2, w, h), sampling);

            // A template with a photo area goes on over the photograph,
            // exactly as uploaded, its photo area left open.
            if (template != null)
                using (var frame = TemplateFrame.Build(template, Width, Height))
                    if (frame != null) TemplateFrame.Draw(canvas, frame);

            const float margin = 40, pad = 18, logoHeight = 92;
            var logoTop = Height - margin - logoHeight - pad * 2;
            // No plate means the template brings the logo, and with it its own
            // footer (the contact bar with phone, address, website) along the
            // bottom. The words must end above it: they used to run down to
            // Height - 40 and sat on the bar. Its band is about the bottom 10%.
            var templateFooter = Height * 0.12f;
            if (text != null) PostText.Draw(canvas, Width, Height, text, addLogo ? logoTop : Height - templateFooter);
            // The template's own contact bar back on top, sharp: the image
            // model's copy of it is soft, and the words' shade dims it.
            if (!addLogo && template != null) TemplateFooter.Restore(canvas, template, Width, Height, Height - templateFooter);

            if (!addLogo)
            {
                using var plain = surface.Snapshot();
                using var plainJpeg = plain.Encode(SKEncodedImageFormat.Jpeg, 90);
                return plainJpeg.ToArray();
            }

            var logoWidth = logo.Width * (logoHeight / logo.Height);
            var plate = SKRect.Create(margin, Height - margin - logoHeight - pad * 2, logoWidth + pad * 2, logoHeight + pad * 2);
            using (var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 40), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8) })
                canvas.DrawRoundRect(SKRect.Create(plate.Left, plate.Top + 4, plate.Width, plate.Height), 26, 26, shadow);
            using (var white = new SKPaint { Color = new SKColor(255, 255, 255, 240), IsAntialias = true })
                canvas.DrawRoundRect(plate, 26, 26, white);
            using (var logoImage = SKImage.FromBitmap(logo))
                canvas.DrawImage(logoImage, SKRect.Create(plate.Left + pad, plate.Top + pad, logoWidth, logoHeight), sampling);

            using var image = surface.Snapshot();
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            return jpeg.ToArray();
        }
    }
}
