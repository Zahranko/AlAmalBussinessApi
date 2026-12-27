using AlAmalBusiness.Application.Services.Interface.AiTeam;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using System.Text.Json;

namespace AlAmalBusiness.Api.AiTeam
{
    // IAiModelClient over Claude (official Anthropic SDK). Fast = Claude
    // Haiku 5.5, Smart = Claude Sonnet 5.5. The key is Anthropic:ApiKey
    // (blank = the team is off), injected like the other secrets.
    //
    // Answers that need fields use structured outputs (a JSON schema), so the
    // service always gets parseable JSON. Sonnet calls carry the server-side
    // refusal fallback ("default"): if a safety classifier declines, the API
    // re-serves the request on its recommended fallback model in the same
    // call. Haiku has no server-side fallback; a refusal there is an error.
    public sealed class AnthropicModelClient : IAiModelClient
    {
        public const string FastModel = "claude-haiku-5-5";
        public const string SmartModel = "claude-sonnet-5-5";

        // USD per million tokens: input, output, cache read, cache write (5 min).
        private static readonly Dictionary<string, (decimal In, decimal Out, decimal CacheRead, decimal CacheWrite)> Prices = new()
        {
            [FastModel] = (0.10m, 0.50m, 0.01m, 0.125m),
            [SmartModel] = (2.00m, 10.00m, 0.10m, 2.50m),
        };

        // USD per web search ($10 per 1,000).
        private const decimal WebSearchPrice = 0.01m;

        private readonly AnthropicClient? _client;
        private readonly ILogger<AnthropicModelClient> _logger;

        public AnthropicModelClient(IConfiguration config, ILogger<AnthropicModelClient> logger)
        {
            _logger = logger;
            // Trimmed: a secret pasted with a trailing newline breaks the header.
            var key = config["Anthropic:ApiKey"]?.Trim();
            if (!string.IsNullOrEmpty(key)) _client = new AnthropicClient { ApiKey = key };
        }

        public bool IsEnabled => _client != null;

        public string DisplayName(AiTier tier) => tier == AiTier.Smart ? "Claude Sonnet 5.5" : "Claude Haiku 5.5";

        public async Task<AiModelResult> RunAsync(AiModelRequest request, CancellationToken ct = default)
        {
            var model = request.Tier == AiTier.Smart ? SmartModel : FastModel;
            if (_client == null) return new AiModelResult { Model = model, Error = "The AI team is not configured." };

            var parameters = new MessageCreateParams
            {
                Model = model,
                MaxTokens = request.MaxTokens,
                System = request.System,
                Messages = [request.Images is { Count: > 0 }
                    ? new BetaUserMessageParam { Content = Blocks(request) }
                    : new BetaUserMessageParam { Content = request.User }],
                OutputConfig = new BetaOutputConfig
                {
                    Effort = request.Effort switch
                    {
                        "high" => Effort.High,
                        "medium" => Effort.Medium,
                        _ => Effort.Low,
                    },
                    Format = request.JsonSchema == null ? null : new BetaJsonOutputFormat
                    {
                        Schema = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(request.JsonSchema)!,
                    },
                },
            };
            if (request.MaxWebSearches > 0)
            {
                if (request.JsonSchema != null)
                    throw new ArgumentException("Web search and a JSON schema can't be combined.", nameof(request));
                parameters = parameters with
                {
                    Tools =
                    [
                        new BetaWebSearchTool20260318
                        {
                            MaxUses = request.MaxWebSearches,
                            // Results as a searcher in Amman would see them.
                            UserLocation = new BetaUserLocation
                            {
                                City = "Amman",
                                Country = "JO",
                                Timezone = "Asia/Amman",
                            },
                        },
                    ],
                };
            }
            if (request.Tier == AiTier.Smart)
            {
                parameters = parameters with
                {
                    Betas = ["server-side-fallback-2026-07-01"],
                    Fallbacks = new Default(),
                };
            }

            BetaMessage response;
            try
            {
                response = await _client.Beta.Messages.Create(parameters, ct);
            }
            catch (AnthropicRateLimitException)
            {
                return new AiModelResult { Model = model, Error = "The AI service is busy right now. Try again in a minute." };
            }
            catch (AnthropicApiException ex)
            {
                _logger.LogWarning(ex, "Anthropic call failed on {Model}", model);
                return new AiModelResult { Model = model, Error = "The AI service answered with an error. Try again later." };
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Anthropic unreachable");
                return new AiModelResult { Model = model, Error = "The AI service could not be reached." };
            }

            var result = new AiModelResult
            {
                // The model that actually served it (a fallback may differ).
                Model = response.Model.ToString() ?? model,
                InputTokens = response.Usage.InputTokens,
                OutputTokens = response.Usage.OutputTokens,
                CacheReadTokens = response.Usage.CacheReadInputTokens ?? 0,
                CacheWriteTokens = response.Usage.CacheCreationInputTokens ?? 0,
                WebSearches = (int)(response.Usage.ServerToolUse?.WebSearchRequests ?? 0),
            };

            var stop = response.StopReason?.ToString();
            if (stop == "refusal")
            {
                result.Error = "The AI declined this request. Change the topic or the clinic brief and try again.";
                return result;
            }
            if (stop == "max_tokens")
            {
                result.Error = "The AI answer was cut off. Try again.";
                return result;
            }
            if (stop == "pause_turn")
            {
                // The server-side search loop hit its own limit. MaxUses is kept
                // low enough that this shouldn't happen; treat it as a failure
                // rather than keep a half-written report.
                result.Error = "The web search took too long. Try again.";
                return result;
            }

            result.Text = string.Concat(response.Content
                .Select(b => b.TryPickText(out BetaTextBlock? t) ? t.Text : null)
                .Where(t => t != null));
            result.Success = result.Text.Length > 0;
            if (!result.Success) result.Error = "The AI gave an empty answer. Try again.";
            return result;
        }

        public decimal CostOf(AiModelResult r)
        {
            // An unknown model (a fallback) is priced as Sonnet, the dearer of the two.
            var key = Prices.Keys.FirstOrDefault(k => r.Model.StartsWith(k, StringComparison.Ordinal)) ?? SmartModel;
            var p = Prices[key];
            return (r.InputTokens * p.In + r.OutputTokens * p.Out + r.CacheReadTokens * p.CacheRead + r.CacheWriteTokens * p.CacheWrite) / 1_000_000m
                + r.WebSearches * WebSearchPrice;
        }

        // جود's check: the pictures first, then the text.
        private static List<BetaContentBlockParam> Blocks(AiModelRequest request)
        {
            var blocks = new List<BetaContentBlockParam>();
            foreach (var img in request.Images!)
                blocks.Add(new BetaImageBlockParam
                {
                    Source = new BetaBase64ImageSource
                    {
                        Data = Convert.ToBase64String(img.Bytes),
                        MediaType = img.ContentType == "image/png" ? MediaType.ImagePng : MediaType.ImageJpeg,
                    },
                });
            blocks.Add(new BetaTextBlockParam { Text = request.User });
            return blocks;
        }
    }
}
