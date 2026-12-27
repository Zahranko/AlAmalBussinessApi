using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Interface.AiTeam
{
    // Which kind of model a member runs on. The client maps it to a real
    // model id (Api/AiTeam/AnthropicModelClient): Fast = Claude Haiku 5.5,
    // Smart = Claude Sonnet 5.5.
    public enum AiTier
    {
        Fast,
        Smart,
    }

    public class AiModelRequest
    {
        public AiTier Tier { get; set; }
        public string System { get; set; } = string.Empty;
        public string User { get; set; } = string.Empty;
        // A JSON schema (as JSON text) the answer must follow; null = free text.
        public string? JsonSchema { get; set; }
        public int MaxTokens { get; set; } = 2000;
        // "low" | "medium" | "high"
        public string Effort { get; set; } = "low";
        // How many web searches the model may make (0 = no web access). Only
        // with free text: search results carry citations, which structured
        // outputs don't take, so a request never has both.
        public int MaxWebSearches { get; set; }
        // Pictures the model looks at, before the user text (جود's check).
        public IReadOnlyList<AiImageInput>? Images { get; set; }
    }

    public class AiModelResult
    {
        public bool Success { get; set; }
        public string? Error { get; set; }
        public string Text { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public long InputTokens { get; set; }
        public long OutputTokens { get; set; }
        public long CacheReadTokens { get; set; }
        public long CacheWriteTokens { get; set; }
        public int WebSearches { get; set; }
    }

    // The Application side of the model provider, so Application needs no
    // SDK reference (same pattern as IWhatsAppSender).
    public interface IAiModelClient
    {
        // False when no API key is configured: the team page still opens,
        // and every action answers that the team is not configured.
        bool IsEnabled { get; }

        Task<AiModelResult> RunAsync(AiModelRequest request, CancellationToken ct = default);

        // USD for one call on the model the result names, web searches included.
        decimal CostOf(AiModelResult result);

        // What a member's card says she runs on, e.g. "Claude Haiku 5.5".
        string DisplayName(AiTier tier);
    }
}
