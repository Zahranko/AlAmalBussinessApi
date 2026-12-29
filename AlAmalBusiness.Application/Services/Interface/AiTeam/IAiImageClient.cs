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
        // A picture from the image model (the photo only), or the JPEG of a rendered post.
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

    // جود's photos (Api/AiTeam/GeminiImageClient). Since 2026-12-29 the
    // image model makes ONLY the photo: the logo, the words and the frame are
    // an HTML template (IPostRenderer). Blank Gemini:ApiKey = off.
    public interface IAiImageClient
    {
        bool IsEnabled { get; }

        // One photo, cropped to the post shape ("4:5" = 1080x1350, "1:1",
        // "16:9"), JPEG. references (an earlier photo to edit) go before the
        // prompt. draft = the cheap model (Gemini:DraftModel) for Joud's drafts
        // and edits; otherwise the full-quality model renders the final.
        Task<AiImageResult> DrawAsync(string prompt, IReadOnlyList<AiImageInput>? references = null, string aspect = "4:5", CancellationToken ct = default, bool draft = false);

        // True when drafts use a different (cheaper) model than the final
        // render, so a last full-quality render is worth making.
        bool HasDraftModel { get; }

        // A small JPEG copy (longest side maxSide) for a model to look at.
        AiImageResult Thumb(byte[] picture, int maxSide);

        // The rendered post (PNG) as the JPEG Instagram takes.
        AiImageResult Jpeg(byte[] picture);

        // The public link Meta downloads a post image from when publishing.
        string PublicUrl(Guid key);
    }
}
