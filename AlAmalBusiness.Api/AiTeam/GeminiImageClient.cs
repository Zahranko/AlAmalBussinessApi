using AlAmalBusiness.Application.Services.Interface.AiTeam;
using SkiaSharp;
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
        private const int Height = 1350;

        private readonly HttpClient _http;
        private readonly ILogger<GeminiImageClient> _logger;
        private readonly string? _key;
        private readonly string _model;
        private readonly decimal _cost;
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
            var baseUrl = config["AiTeam:PublicBaseUrl"]?.Trim().TrimEnd('/');
            _publicBase = string.IsNullOrEmpty(baseUrl) ? "https://businessapi.alamalhospitaljo.com" : baseUrl;
        }

        public bool IsEnabled => _key != null;

        public string PublicUrl(Guid key) => $"{_publicBase}/api/public/ai-images/{key:N}.jpg";

        public AiImageInput Logo => new() { Bytes = LogoBytes.Value, ContentType = "image/png" };

        public AiImageResult Prepare(byte[] upload)
        {
            try
            {
                return new AiImageResult { Success = true, Bytes = Compose(upload, addLogo: false), ContentType = "image/jpeg" };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Uploaded template unreadable");
                return new AiImageResult { Error = "That file isn't a picture the server can read. Use a JPG or PNG." };
            }
        }

        public async Task<AiImageResult> GenerateAsync(string prompt, IReadOnlyList<AiImageInput>? references = null, bool addLogo = true, CancellationToken ct = default)
        {
            var fail = (string error) => new AiImageResult { Error = error, Model = _model };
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
                    imageConfig = new { aspectRatio = "4:5" },
                },
            });

            byte[] raw;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"v1beta/models/{Uri.EscapeDataString(_model)}:generateContent")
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

            try
            {
                return new AiImageResult { Success = true, Bytes = Compose(raw, addLogo), ContentType = "image/jpeg", Model = _model, CostUsd = _cost };
            }
            catch (Exception ex)
            {
                // A missing native SkiaSharp library lands here too, not in a crash.
                _logger.LogError(ex, "Couldn't put the logo on the AI image");
                return new AiImageResult { Error = "The picture was made but the logo couldn't be added.", Model = _model, CostUsd = _cost };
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
        internal static byte[] Compose(byte[] picture, bool addLogo = true)
        {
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

            if (!addLogo)
            {
                using var plain = surface.Snapshot();
                using var plainJpeg = plain.Encode(SKEncodedImageFormat.Jpeg, 90);
                return plainJpeg.ToArray();
            }

            const float margin = 40, pad = 18, logoHeight = 130;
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
