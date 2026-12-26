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
        // aspect: one of the post shapes Instagram takes, "4:5" (1080x1350),
        // "1:1" (1080x1080) or "16:9" (1080x608); the result has that size.
        Task<AiImageResult> GenerateAsync(string prompt, IReadOnlyList<AiImageInput>? references = null, bool addLogo = true, string aspect = "4:5", CancellationToken ct = default);

        // An uploaded template, decoded (so it is really an image) and shrunk
        // to fit 1350 px, in its own shape: nothing is cropped. JPEG.
        AiImageResult Prepare(byte[] upload);

        // The post shape ("4:5", "1:1", "16:9") nearest to a picture's own,
        // so a post made from a template keeps the template's shape.
        string AspectOf(byte[] image);

        // The hospital logo (PNG), to show a model what it looks like.
        AiImageInput Logo { get; }

        // The public link Meta downloads a post image from when publishing.
        string PublicUrl(Guid key);
    }
}
