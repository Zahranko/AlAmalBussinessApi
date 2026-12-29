using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Application.Services.Interface.PostTemplates;
using AlAmalBusiness.Domain.Constants;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text;
using System.Text.Json;

namespace AlAmalBusiness.Api.PostTemplates
{
    // The MCP server's tools (2026-12-29): Claude makes and edits post
    // templates and asks for posts. On purpose there is NO tool to approve,
    // publish or delete: the owner does those on the website. Templates made
    // here are always drafts; posts end Ready, waiting for review.
    [McpServerToolType]
    public sealed class PostTemplateMcpTools
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private const string Rules =
            "Template rules: a full HTML document, 1080x1350 by default, Arabic, dir=\"rtl\". Use font-family: Amal (IBM Plex Sans Arabic, weights 500 and 700; it is injected for you). " +
            "Required: <img data-slot=\"photo\" src=\"{{photo}}\">, <img data-slot=\"logo\" src=\"{{logo}}\">, and elements with data-slot=\"line1\", \"line2\", \"category\" " +
            "containing {{line1}}, {{line2}}, {{category}} (put each placeholder in an inner <span>, the renderer shrinks that span to fit). " +
            "The photo box can be positioned with the CSS variables --photo-x, --photo-y, --photo-w, --photo-h, --photo-focus-x, --photo-focus-y set from config.json. " +
            "Not allowed: scripts, event handlers (on...=), iframes, forms, <link>, @import, and any external URL: every src/href/url() must be empty, #..., data:..., {{photo}} or {{logo}}. " +
            "config.json: {\"name\", \"width\", \"height\", \"photo\": {\"x\",\"y\",\"width\",\"height\",\"focusX\",\"focusY\"}, " +
            "\"slots\": {\"line1\": {\"maxChars\", \"minScale\"?, \"group\"?}, \"line2\": {...}, \"category\": {...}}}. Slots sharing a group shrink together. " +
            "The image model makes only the photo: logo, words, colours and frame are this HTML. Text must stay inside its box, off the logo and off the photo.";

        [McpServerTool(Name = "list_templates", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Lists every post template version: key, version, name, status (draft or approved), whether it has a preview, last change.")]
        public static async Task<string> ListTemplates(IPostTemplateStore store)
        {
            var list = await store.ListAsync();
            return JsonSerializer.Serialize(list, Json);
        }

        [McpServerTool(Name = "get_template", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Returns one template version's template.html and config.json. Without a version, the newest one.")]
        public static async Task<string> GetTemplate(IPostTemplateStore store,
            [Description("The template key, e.g. amal-wave.")] string key,
            [Description("The version number; leave out for the newest.")] int? version = null)
        {
            var t = await store.GetAsync(key, version) ?? throw new McpException("No such template or version.");
            return JsonSerializer.Serialize(new { t.Summary, configJson = t.ConfigJson, html = t.Html }, Json);
        }

        [McpServerTool(Name = "create_template", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [Description("Creates a new post template as version 1, always a DRAFT (the owner approves it on the website). Answers its key; then call preview_template to see it. " + Rules)]
        public static async Task<string> CreateTemplate(IPostTemplateStore store,
            [Description("The whole template.html.")] string html,
            [Description("config.json as a JSON string.")] string config_json)
        {
            var r = await store.CreateAsync(html, config_json);
            if (!r.Success) throw new McpException(r.Error ?? "The template was refused.");
            var saved = (await store.GetAsync(r.Template!.Key, r.Template.Version))?.Summary ?? r.Template;
            return JsonSerializer.Serialize(new { created = saved, next = "Call preview_template with this key to render it." }, Json);
        }

        [McpServerTool(Name = "update_template", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Changes a DRAFT template version in place (approved versions are locked: create a new template, or ask the owner to make a new draft version on the website). Leave out html or config_json to keep it. " + Rules)]
        public static async Task<string> UpdateTemplate(IPostTemplateStore store,
            [Description("The template key.")] string key,
            [Description("The draft version to change.")] int version,
            [Description("The new template.html, or leave out to keep it.")] string? html = null,
            [Description("The new config.json as a JSON string, or leave out to keep it.")] string? config_json = null)
        {
            if (html == null && config_json == null) throw new McpException("Send html, config_json or both.");
            var current = await store.GetAsync(key, version) ?? throw new McpException("No such template or version.");
            if (current.Summary.Status != PostTemplateStatus.Draft)
                throw new McpException($"Version {version} is approved and locked; only drafts can be changed here.");
            var r = await store.UpdateAsync(key, version, html, config_json, newVersion: false);
            if (!r.Success) throw new McpException(r.Error ?? "The change was refused.");
            var saved = (await store.GetAsync(r.Template!.Key, r.Template.Version))?.Summary ?? r.Template;
            return JsonSerializer.Serialize(new { updated = saved, next = "Call preview_template to see it." }, Json);
        }

        [McpServerTool(Name = "preview_template", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Renders a template with sample Arabic words and a stand-in photo and returns the PNG, the layout of each text slot (box, letters, shrink scale) and any problems " +
            "(text off its box, over the photo, touching the logo). The default sample is saved as the template's preview. longest=true fills every slot to its maxChars to test the worst case; " +
            "or pass your own line1/line2/category.")]
        public static async Task<CallToolResult> PreviewTemplate(PostTemplatePreviewer previewer,
            [Description("The template key.")] string key,
            [Description("The version; leave out for the newest.")] int? version = null,
            [Description("Fill every slot to its maximum length.")] bool longest = false,
            [Description("Your own headline line 1.")] string? line1 = null,
            [Description("Your own headline line 2.")] string? line2 = null,
            [Description("Your own category text.")] string? category = null,
            CancellationToken ct = default)
        {
            var p = await previewer.RenderAsync(key, version, longest, line1, line2, category, ct);
            if (p.Render == null) throw new McpException(p.Error ?? "Couldn't render.");
            var r = p.Render;
            var text = new StringBuilder();
            text.AppendLine($"{p.Template?.Key} v{p.Template?.Version} ({p.Template?.Status}): {(r.Success ? "renders cleanly" : "HAS PROBLEMS")}");
            foreach (var problem in r.Problems) text.AppendLine("- problem: " + problem);
            foreach (var s in r.Layout) text.AppendLine($"- {s.Slot}: {s.Chars} letters, scale {s.Scale:0.00}, box {s.Box}, text {s.Text}");
            var content = new List<ContentBlock> { new TextContentBlock { Text = text.ToString() } };
            if (r.Png.Length > 0) content.Add(ImageContentBlock.FromBytes(r.Png, "image/png"));
            return new CallToolResult { Content = content, IsError = r.Png.Length == 0 };
        }

        [McpServerTool(Name = "create_post", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
        [Description("Makes a post from a topic: Dana writes the caption and the words on the picture, Joud makes the photo (Gemini), and an APPROVED template is rendered around it. " +
            "The post is saved as 'waiting for review' and is NEVER published here: the owner reviews and publishes it on the website. Takes about 1-3 minutes and costs about $0.25 of the team's monthly AI budget. " +
            "Answers the finished picture, or the post number if it is still being made.")]
        public static async Task<CallToolResult> CreatePost(IAiTeamService team, IServiceScopeFactory scopes,
            [Description("What the post is about, e.g. 'IVF success stories for women over 35'. Arabic or English.")] string topic,
            [Description("An approved template's key; leave out for the newest approved template.")] string? template = null,
            CancellationToken ct = default)
        {
            var made = await team.CreatePostFromTopicAsync(topic, template);
            if (!made.Success || made.Item == null) throw new McpException(made.Error ?? "The post couldn't be made.");
            var id = made.Item.Id;

            // The picture is a background run: wait for it, reading in a
            // fresh scope each time (no stale tracked entities).
            var deadline = DateTime.UtcNow.AddMinutes(4);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
                using var scope = scopes.CreateScope();
                var fresh = scope.ServiceProvider.GetRequiredService<IAiTeamService>();
                var post = await fresh.GetPostAsync(id);
                var run = post?.ImageRun;
                if (post == null || run == null) continue;
                if (run.Status == AiRunStatus.Failed || run.Status == AiRunStatus.Skipped)
                    return new CallToolResult
                    {
                        IsError = true,
                        Content = [new TextContentBlock { Text = $"Post #{id} was saved with its caption, but the picture failed: {run.Error}" }],
                    };
                if (run.Status != AiRunStatus.Done || post.ImageKey == null) continue;
                var image = await fresh.GetImageAsync(post.ImageKey.Value);
                var text = new StringBuilder();
                text.AppendLine($"Post #{id} is ready and WAITING FOR REVIEW on the website (not published).");
                text.AppendLine($"Template: {post.Template} v{post.TemplateVersion}");
                text.AppendLine($"On the picture: {post.Line1} / {post.Line2} / {post.Category}");
                text.AppendLine($"Caption: {post.Caption}");
                if (post.Hashtags.Count > 0) text.AppendLine("Hashtags: #" + string.Join(" #", post.Hashtags));
                var content = new List<ContentBlock> { new TextContentBlock { Text = text.ToString() } };
                if (image != null) content.Add(ImageContentBlock.FromBytes(image.Value.Bytes, image.Value.ContentType));
                return new CallToolResult { Content = content };
            }
            return new CallToolResult
            {
                Content = [new TextContentBlock { Text = $"Post #{id} is saved; Joud is still making its picture. It will be waiting for review on the website." }],
            };
        }
    }
}
