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

        // The two halves of GenerateAsync, for جود's draw-check-fix loop:
        // DrawAsync answers the picture already cropped to the post size but
        // WITHOUT the logo (JPEG), which is what she checks and edits; Finish
        // adds the logo (or not) to the chosen one.
        // draft = the cheap, fast model (Gemini:DraftModel) for Joud's drafts
        // and edits; otherwise the full-quality model renders the final.
        Task<AiImageResult> DrawAsync(string prompt, IReadOnlyList<AiImageInput>? references = null, string aspect = "4:5", CancellationToken ct = default, bool draft = false);

        // True when drafts use a different (cheaper) model than the final
        // render, so a last full-quality render is worth making.
        bool HasDraftModel { get; }
        // text (optional) is written on before the logo goes on. template:
        // one with a photo area is laid over the photo first (see Frame);
        // when it brings its own logo, its footer is laid back over the
        // bottom after the words so the contact bar stays sharp.
        AiImageResult Finish(byte[] drawn, bool addLogo, string aspect, byte[]? template = null);

        // A new template's logo: the real one, top left (as on the hospital's
        // own templates), never drawn by the model. JPEG at the post size.
        AiImageResult PlaceLogo(byte[] picture, string aspect);

        // A template with a big white photo area: the image model then draws
        // only the photograph (full bleed) and Frame lays the template over
        // it, its photo area cut out, so the photo always fills it.
        bool HasPhotoArea(byte[] template);
        // The photo at the post size with the template on it (JPEG): what
        // the post will look like, before the words.
        AiImageResult Frame(byte[] photo, byte[] template, string aspect);

        // An uploaded template, decoded (so it is really an image) and shrunk
        // to fit 1350 px, in its own shape: nothing is cropped. JPEG.
        AiImageResult Prepare(byte[] upload);

        // A small JPEG copy (longest side maxSide) for a model to look at.
        AiImageResult Thumb(byte[] picture, int maxSide);

        // The post shape ("4:5", "1:1", "16:9") nearest to a picture's own,
        // so a post made from a template keeps the template's shape.
        string AspectOf(byte[] image);

        // The hospital logo (PNG), to show a model what it looks like.
        AiImageInput Logo { get; }
        // The hospital's own past posts (JPEG, ~526 px): the house look.
        IReadOnlyList<AiImageInput> HouseExamples { get; }

        // The public link Meta downloads a post image from when publishing.
        string PublicUrl(Guid key);
    }
}
