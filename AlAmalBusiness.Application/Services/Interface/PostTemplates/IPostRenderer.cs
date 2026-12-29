using System.Text.Json.Serialization;

namespace AlAmalBusiness.Application.Services.Interface.PostTemplates
{
    // An HTML post template's config.json (2026-12-29). The image model makes
    // only the photo; everything else on a post (logo, Arabic text, colours,
    // frame) is this HTML, rendered to PNG by IPostRenderer.
    public sealed class PostTemplateConfig
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("version")] public int Version { get; set; } = 1;
        // "draft" or "approved". Approved templates are locked.
        [JsonPropertyName("status")] public string Status { get; set; } = PostTemplateStatus.Draft;
        [JsonPropertyName("width")] public int Width { get; set; } = 1080;
        [JsonPropertyName("height")] public int Height { get; set; } = 1350;
        [JsonPropertyName("photo")] public PostPhotoBox Photo { get; set; } = new();
        // The text slots (line1, line2, category) and their limits.
        [JsonPropertyName("slots")] public Dictionary<string, PostTextSlot> Slots { get; set; } = new();
    }

    public static class PostTemplateStatus
    {
        public const string Draft = "draft";
        public const string Approved = "approved";
    }

    // Where the photo sits, in px of the post; focus is the % point kept in
    // view when the photo is cropped to the box (object-fit: cover).
    public sealed class PostPhotoBox
    {
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("width")] public int Width { get; set; } = 1080;
        [JsonPropertyName("height")] public int Height { get; set; } = 1350;
        [JsonPropertyName("focusX")] public int FocusX { get; set; } = 50;
        [JsonPropertyName("focusY")] public int FocusY { get; set; } = 50;
    }

    public sealed class PostTextSlot
    {
        // Counted in letters as a reader sees them (a letter and its marks are one).
        [JsonPropertyName("maxChars")] public int MaxChars { get; set; } = 30;
        // Text that is too wide shrinks down to this share of its size, then is refused.
        [JsonPropertyName("minScale")] public double MinScale { get; set; } = 0.8;
        // Slots with the same group always end at the same size (the headline's two lines).
        [JsonPropertyName("group")] public string? Group { get; set; }
    }

    // What goes into the slots: the photo and the words. The logo is always
    // the hospital's own file.
    public sealed class PostSlotValues
    {
        public byte[] Photo { get; set; } = [];
        public string PhotoContentType { get; set; } = "image/jpeg";
        public string Line1 { get; set; } = "";
        public string Line2 { get; set; } = "";
        public string Category { get; set; } = "";
    }

    public sealed class PostRenderResult
    {
        public bool Success { get; set; }
        // The post, also when refused (so the preview shows what is wrong).
        public byte[] Png { get; set; } = [];
        // Each text slot as laid out: its box, its text and the size it ended at.
        public List<PostSlotLayout> Layout { get; set; } = [];
        // Why the render was refused (text out of its box, over the logo...).
        public List<string> Problems { get; set; } = [];
    }

    public sealed class PostSlotLayout
    {
        public string Slot { get; set; } = "";
        public int Chars { get; set; }
        public double Scale { get; set; } = 1;
        public PostRect Box { get; set; } = new();
        public PostRect Text { get; set; } = new();
    }

    public sealed class PostRect
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public override string ToString() => $"{X:0},{Y:0} {Width:0}x{Height:0}";
    }

    public interface IPostRenderer
    {
        Task<PostRenderResult> RenderAsync(string templateHtml, PostTemplateConfig config, PostSlotValues values, CancellationToken ct = default);
    }
}
