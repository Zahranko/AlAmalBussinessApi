using System;
using System.Collections.Generic;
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

    // A picture sent along with the prompt (a template, the logo).
    public class AiImageInput
    {
        public byte[] Bytes { get; set; } = Array.Empty<byte>();
        public string ContentType { get; set; } = "image/jpeg";
    }

    // جود's pictures (Api/AiTeam/GeminiImageClient): Claude makes no images,
    // so the photo comes from Google's Gemini image model and the server puts
    // the logo on it. Blank Gemini:ApiKey = off; the rest of the team works.
    public interface IAiImageClient
    {
        bool IsEnabled { get; }

        // references go to the model before the prompt; addLogo = false when
        // the picture already carries the logo (a template that has it).
        Task<AiImageResult> GenerateAsync(string prompt, IReadOnlyList<AiImageInput>? references = null, bool addLogo = true, CancellationToken ct = default);

        // An uploaded template made post-shaped: decoded (so it is really an
        // image), cover-cropped to 1080x1350, JPEG. No model call, no cost.
        AiImageResult Prepare(byte[] upload);

        // The hospital logo (PNG), to show a model what it looks like.
        AiImageInput Logo { get; }

        // The public link Meta downloads a post image from when publishing.
        string PublicUrl(Guid key);
    }
}
