using System;
using System.Threading;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Interface.AiTeam
{
    public class AiImageResult
    {
        public bool Success { get; set; }
        public string? Error { get; set; }
        // The finished post image: 1080x1350 JPEG with the hospital logo on it.
        public byte[] Bytes { get; set; } = Array.Empty<byte>();
        public string ContentType { get; set; } = "image/jpeg";
        public string Model { get; set; } = string.Empty;
        public decimal CostUsd { get; set; }
    }

    // جود's pictures (Api/AiTeam/GeminiImageClient): Claude makes no images,
    // so the photo comes from Google's Gemini image model and the server puts
    // the logo on it. Blank Gemini:ApiKey = off; the rest of the team works.
    public interface IAiImageClient
    {
        bool IsEnabled { get; }

        Task<AiImageResult> GenerateAsync(string prompt, CancellationToken ct = default);

        // The public link Meta downloads a post image from when publishing.
        string PublicUrl(Guid key);
    }
}
