namespace AlAmalBusiness.Application.Services.Interface.PostTemplates
{
    // The HTML post templates (2026-12-29), one folder per version:
    //   {root}/{key}/v{n}/template.html, config.json, preview.png
    // The website and the MCP server read and write them through this one
    // store. An approved version is locked: a change makes a new draft
    // version beside it.
    public sealed class PostTemplateSummary
    {
        public string Key { get; set; } = "";
        public int Version { get; set; }
        public string Name { get; set; } = "";
        public string Status { get; set; } = PostTemplateStatus.Draft;
        public bool HasPreview { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public sealed class PostTemplateFiles
    {
        public PostTemplateSummary Summary { get; set; } = new();
        public string Html { get; set; } = "";
        public PostTemplateConfig Config { get; set; } = new();
        // config.json exactly as saved (what get_template hands back).
        public string ConfigJson { get; set; } = "";
    }

    public sealed class PostTemplateResult
    {
        public bool Success { get; set; }
        public string? Error { get; set; }
        public bool NotFound { get; set; }
        public PostTemplateSummary? Template { get; set; }

        public static PostTemplateResult Fail(string error) => new() { Error = error };
        public static PostTemplateResult Missing() => new() { NotFound = true, Error = "No such template." };
    }

    public interface IPostTemplateStore
    {
        // Every version of every template, newest version first within a key.
        Task<List<PostTemplateSummary>> ListAsync();
        // One version (null = the newest).
        Task<PostTemplateFiles?> GetAsync(string key, int? version = null);
        // The newest approved version of a template, or of any template when
        // key is null (the default for a post).
        Task<PostTemplateFiles?> GetApprovedAsync(string? key = null);
        Task<byte[]?> GetPreviewAsync(string key, int version);

        // A new template: version 1, always a draft.
        Task<PostTemplateResult> CreateAsync(string html, string configJson);
        // Changes a draft in place; an approved version is never changed:
        // the change is saved as a new draft version (newVersion = true).
        Task<PostTemplateResult> UpdateAsync(string key, int version, string? html, string? configJson, bool newVersion = false);
        Task<PostTemplateResult> SavePreviewAsync(string key, int version, byte[] png);

        // The website only (no MCP tool does these).
        Task<PostTemplateResult> ApproveAsync(string key, int version);
        Task<PostTemplateResult> DeleteAsync(string key, int version);
    }
}
