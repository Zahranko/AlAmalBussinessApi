using AlAmalBusiness.Application.Services.Interface.AiTeam;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlAmalBusiness.Api.AiTeam
{
    // IAiModelClient over Google's Gemini (REST generateContent), the team's
    // stand-in while there is no Anthropic key (added 2026-12-26 for testing,
    // the user's call). Program.cs picks it when AiTeam:Provider = "gemini",
    // or when Provider is blank, Anthropic:ApiKey is blank and Gemini:ApiKey
    // is set: one key then runs every member and جود's pictures.
    //
    // Fast = Gemini:FastModel (default gemini-flash-lite-latest), Smart =
    // Gemini:SmartModel (default gemini-flash-latest). Structured answers use
    // responseJsonSchema with the same schemas Claude gets; web search is
    // Google Search grounding (free text only, as with Claude). Gemini thinks
    // inside maxOutputTokens, so the limit is raised well above what the
    // answer itself needs. Prices are config (per million tokens), counted in
    // the same monthly budget.
    public sealed class GeminiModelClient : IAiModelClient
    {
        private readonly HttpClient _http;
        private readonly ILogger<GeminiModelClient> _logger;
        private readonly string? _key;
        private readonly string _fast;
        private readonly string _smart;
        private readonly (decimal In, decimal Out) _fastPrice;
        private readonly (decimal In, decimal Out) _smartPrice;
        private readonly decimal _searchPrice;

        public GeminiModelClient(HttpClient http, IConfiguration config, ILogger<GeminiModelClient> logger)
        {
            _http = http;
            _logger = logger;
            _key = config["Gemini:ApiKey"]?.Trim();
            if (string.IsNullOrEmpty(_key)) _key = null;
            _fast = Or(config["Gemini:FastModel"], "gemini-flash-lite-latest");
            _smart = Or(config["Gemini:SmartModel"], "gemini-flash-latest");
            _fastPrice = (Dec(config["Gemini:FastInputUsd"], 0.10m), Dec(config["Gemini:FastOutputUsd"], 0.40m));
            _smartPrice = (Dec(config["Gemini:SmartInputUsd"], 0.50m), Dec(config["Gemini:SmartOutputUsd"], 3.00m));
            // Grounding with Google Search, per call that searched.
            _searchPrice = Dec(config["Gemini:SearchCallUsd"], 0.035m);
        }

        public bool IsEnabled => _key != null;

        public string DisplayName(AiTier tier) => "Gemini " + (tier == AiTier.Smart ? _smart : _fast).Replace("gemini-", "");

        public async Task<AiModelResult> RunAsync(AiModelRequest request, CancellationToken ct = default)
        {
            var model = request.Tier == AiTier.Smart ? _smart : _fast;
            var fail = (string error) => new AiModelResult { Model = model, Error = error };
            if (_key == null) return fail("The AI team is not configured.");
            if (request.MaxWebSearches > 0 && request.JsonSchema != null)
                throw new ArgumentException("Web search and a JSON schema can't be combined.", nameof(request));

            var generation = new JsonObject
            {
                // Thinking tokens come out of this budget too.
                ["maxOutputTokens"] = Math.Max(request.MaxTokens * 4, 8192),
            };
            if (request.JsonSchema != null)
            {
                generation["responseMimeType"] = "application/json";
                generation["responseJsonSchema"] = JsonNode.Parse(request.JsonSchema);
            }
            var body = new JsonObject
            {
                ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = request.System }) },
                ["contents"] = new JsonArray(new JsonObject
                {
                    ["role"] = "user",
                    ["parts"] = Parts(request),
                }),
                ["generationConfig"] = generation,
            };
            if (request.MaxWebSearches > 0)
                body["tools"] = new JsonArray(new JsonObject { ["google_search"] = new JsonObject() });

            string text;
            try
            {
                using var http = new HttpRequestMessage(HttpMethod.Post, $"v1beta/models/{Uri.EscapeDataString(model)}:generateContent")
                {
                    Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                };
                http.Headers.TryAddWithoutValidation("x-goog-api-key", _key);
                using var response = await _http.SendAsync(http, ct);
                text = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Gemini {Model} {Status}: {Body}", model, (int)response.StatusCode, text.Length > 500 ? text[..500] : text);
                    return fail((int)response.StatusCode == 429
                        ? "The AI service is busy right now. Try again in a minute."
                        : "The AI service answered with an error. Try again later.");
                }
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Gemini unreachable");
                return fail("The AI service could not be reached.");
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return fail("The AI service did not answer in time. Try again.");
            }

            try
            {
                using var json = JsonDocument.Parse(text);
                var root = json.RootElement;
                var result = new AiModelResult { Model = Str(root, "modelVersion") ?? model };
                if (root.TryGetProperty("usageMetadata", out var u))
                {
                    result.InputTokens = Long(u, "promptTokenCount");
                    // Thinking is billed as output.
                    result.OutputTokens = Long(u, "candidatesTokenCount") + Long(u, "thoughtsTokenCount");
                    result.CacheReadTokens = Long(u, "cachedContentTokenCount");
                }

                if (!root.TryGetProperty("candidates", out var cands) || cands.GetArrayLength() == 0)
                {
                    result.Error = "The AI declined this request. Change the topic or the clinic brief and try again.";
                    return result;
                }
                var cand = cands[0];
                var finish = Str(cand, "finishReason");
                if (cand.TryGetProperty("groundingMetadata", out var g) && g.TryGetProperty("webSearchQueries", out var q) && q.ValueKind == JsonValueKind.Array)
                    result.WebSearches = q.GetArrayLength();

                var sb = new StringBuilder();
                if (cand.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
                    foreach (var p in parts.EnumerateArray())
                    {
                        if (p.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True) continue;
                        if (p.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString());
                    }
                result.Text = sb.ToString();

                if (finish == "MAX_TOKENS") { result.Error = "The AI answer was cut off. Try again."; return result; }
                if (finish is "SAFETY" or "RECITATION" or "PROHIBITED_CONTENT" or "BLOCKLIST" or "SPII")
                {
                    result.Error = "The AI declined this request. Change the topic or the clinic brief and try again.";
                    return result;
                }
                result.Success = result.Text.Length > 0;
                if (!result.Success) result.Error = "The AI gave an empty answer. Try again.";
                return result;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "Gemini answer unreadable");
                return fail("The AI answer could not be read. Try again.");
            }
        }

        public decimal CostOf(AiModelResult r)
        {
            var p = r.Model.Contains("lite", StringComparison.OrdinalIgnoreCase) ? _fastPrice : _smartPrice;
            return (r.InputTokens * p.In + r.OutputTokens * p.Out) / 1_000_000m + (r.WebSearches > 0 ? _searchPrice : 0m);
        }

        // The pictures to look at (if any), then the text.
        private static JsonArray Parts(AiModelRequest request)
        {
            var parts = new JsonArray();
            foreach (var img in request.Images ?? [])
                parts.Add(new JsonObject
                {
                    ["inline_data"] = new JsonObject { ["mime_type"] = img.ContentType, ["data"] = Convert.ToBase64String(img.Bytes) },
                });
            parts.Add(new JsonObject { ["text"] = request.User });
            return parts;
        }

        private static string Or(string? v, string fallback) => string.IsNullOrWhiteSpace(v) ? fallback : v.Trim();

        private static decimal Dec(string? v, decimal fallback) =>
            decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : fallback;

        private static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static long Long(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
    }
}
