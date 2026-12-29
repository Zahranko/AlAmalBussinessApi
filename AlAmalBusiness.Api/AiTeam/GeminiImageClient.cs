using AlAmalBusiness.Application.Services.Interface.AiTeam;
using SkiaSharp;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AlAmalBusiness.Api.AiTeam
{
    // IAiImageClient over Google's Gemini image models (REST generateContent,
    // imageConfig aspectRatio + imageSize, checked against Google's API
    // reference 2026-12-29). Since 2026-12-29 it makes ONLY the photo: the
    // logo, the words and the frame of a post are an HTML template rendered by
    // PostTemplates/PlaywrightPostRenderer. SkiaSharp only crops the photo to
    // the post shape and converts the rendered post to JPEG for Instagram.
    //
    // Config (Gemini section): ApiKey (secret, PROD_GEMINI_API_KEY; blank =
    // off), ImageModel / ImageSize / ImageCostUsd (the final photo),
    // DraftModel / DraftImageSize / DraftCostUsd (Joud's drafts and edits).
    // AiTeam:PublicBaseUrl is where Meta downloads the finished posts from.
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

            // Cropped to the post shape: the photo Joud checks, edits and keeps.
            try
            {
                return new AiImageResult { Success = true, Bytes = Crop(raw, HeightFor(aspect)), ContentType = "image/jpeg", Model = model, CostUsd = cost };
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

        // A small JPEG copy (longest side maxSide) for a model to look at.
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

        // The rendered post (PNG) as the JPEG Instagram takes.
        public AiImageResult Jpeg(byte[] picture)
        {
            try
            {
                using var source = SKBitmap.Decode(picture) ?? throw new InvalidOperationException("The picture could not be decoded.");
                using var surface = SKSurface.Create(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
                surface.Canvas.Clear(SKColors.White);
                using (var src = SKImage.FromBitmap(source)) surface.Canvas.DrawImage(src, 0, 0);
                using var image = surface.Snapshot();
                using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 92);
                return new AiImageResult { Success = true, Bytes = jpeg.ToArray(), ContentType = "image/jpeg", Model = _model };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Couldn't convert the post to JPEG");
                return new AiImageResult { Error = "The post was made but couldn't be saved.", Model = _model };
            }
        }

        // Cover-crop to 1080 wide at the post shape. JPEG.
        internal static byte[] Crop(byte[] picture, int height = 1350)
        {
            using var source = SKBitmap.Decode(picture) ?? throw new InvalidOperationException("The image model's picture could not be decoded.");
            using var surface = SKSurface.Create(new SKImageInfo(Width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.White);
            var scale = Math.Max((float)Width / source.Width, (float)height / source.Height);
            var w = source.Width * scale;
            var h = source.Height * scale;
            using (var src = SKImage.FromBitmap(source))
                canvas.DrawImage(src, SKRect.Create((Width - w) / 2, (height - h) / 2, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
            using var image = surface.Snapshot();
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 92);
            return jpeg.ToArray();
        }
    }
}
