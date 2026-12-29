using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlAmalBusiness.Application.Services.Interface.PostTemplates;

namespace AlAmalBusiness.Api.PostTemplates
{
    // IPostTemplateStore on disk (2026-12-29): {root}/{key}/v{n}/ holding
    // template.html, config.json and preview.png. Root is PostTemplates:Root;
    // blank = /data/post-templates on the server (the app's data volume,
    // DATA_DIR=/data, shared by the blue and green containers), App_Data/
    // post-templates beside the app locally. Seeded with the starter
    // template (the owner's make_post.py) the first time it is empty.
    public sealed partial class FolderPostTemplateStore : IPostTemplateStore
    {
        private const string HtmlFile = "template.html", ConfigFile = "config.json", PreviewFile = "preview.png";
        private const string StarterKey = "amal-wave";

        private readonly string _root;
        private readonly ILogger<FolderPostTemplateStore> _logger;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _seeded;

        public FolderPostTemplateStore(IConfiguration config, IWebHostEnvironment env, ILogger<FolderPostTemplateStore> logger)
        {
            _logger = logger;
            var root = config["PostTemplates:Root"]?.Trim();
            _root = !string.IsNullOrEmpty(root) ? root
                : OperatingSystem.IsLinux() && Directory.Exists("/data") ? "/data/post-templates"
                : Path.Combine(env.ContentRootPath, "App_Data", "post-templates");
        }

        public async Task<List<PostTemplateSummary>> ListAsync()
        {
            await SeedAsync();
            var list = new List<PostTemplateSummary>();
            if (!Directory.Exists(_root)) return list;
            foreach (var keyDir in Directory.GetDirectories(_root))
            {
                var key = Path.GetFileName(keyDir);
                if (!KeyPattern().IsMatch(key)) continue;
                foreach (var v in Versions(key))
                    if (await ReadAsync(key, v) is { } files) list.Add(files.Summary);
            }
            return list.OrderBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => t.Key).ThenByDescending(t => t.Version).ToList();
        }

        public async Task<PostTemplateFiles?> GetAsync(string key, int? version = null)
        {
            await SeedAsync();
            if (!KeyPattern().IsMatch(key ?? "")) return null;
            var v = version ?? Versions(key!).DefaultIfEmpty(0).Max();
            return v > 0 ? await ReadAsync(key!, v) : null;
        }

        public async Task<PostTemplateFiles?> GetApprovedAsync(string? key = null)
        {
            var approved = (await ListAsync()).Where(t => t.Status == PostTemplateStatus.Approved && (key == null || t.Key == key)).ToList();
            // A key: its newest approved version; none: the latest approved anywhere.
            var pick = key != null ? approved.MaxBy(t => t.Version) : approved.OrderByDescending(t => t.UpdatedAt).ThenByDescending(t => t.Version).FirstOrDefault();
            return pick == null ? null : await ReadAsync(pick.Key, pick.Version);
        }

        public async Task<byte[]?> GetPreviewAsync(string key, int version)
        {
            if (!KeyPattern().IsMatch(key ?? "") || version < 1) return null;
            var path = Path.Combine(Dir(key!, version), PreviewFile);
            return File.Exists(path) ? await File.ReadAllBytesAsync(path) : null;
        }

        public async Task<PostTemplateResult> CreateAsync(string html, string configJson)
        {
            // The first template ever made must not keep the starter out.
            await SeedAsync();
            var (config, errors) = Check(html, configJson);
            if (config == null) return PostTemplateResult.Fail(string.Join(" ", errors));
            await _gate.WaitAsync();
            try
            {
                string key;
                do key = "t-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
                while (Directory.Exists(Path.Combine(_root, key)));
                await WriteAsync(key, 1, html, config, PostTemplateStatus.Draft);
                return Ok(key, 1);
            }
            finally { _gate.Release(); }
        }

        public async Task<PostTemplateResult> UpdateAsync(string key, int version, string? html, string? configJson, bool newVersion = false)
        {
            var current = await GetAsync(key, version);
            if (current == null) return PostTemplateResult.Missing();
            var approved = current.Summary.Status == PostTemplateStatus.Approved;
            if (approved && !newVersion)
                return PostTemplateResult.Fail($"Version {version} is approved and locked. Save the change as a new draft version instead.");
            html ??= current.Html;
            var (config, errors) = Check(html, configJson ?? current.ConfigJson);
            if (config == null) return PostTemplateResult.Fail(string.Join(" ", errors));
            await _gate.WaitAsync();
            try
            {
                if (approved || newVersion)
                {
                    var next = Versions(key).DefaultIfEmpty(0).Max() + 1;
                    await WriteAsync(key, next, html, config, PostTemplateStatus.Draft);
                    return Ok(key, next);
                }
                await WriteAsync(key, version, html, config, PostTemplateStatus.Draft);
                // The old preview no longer shows this version.
                File.Delete(Path.Combine(Dir(key, version), PreviewFile));
                return Ok(key, version);
            }
            finally { _gate.Release(); }
        }

        public async Task<PostTemplateResult> SavePreviewAsync(string key, int version, byte[] png)
        {
            if (await GetAsync(key, version) == null) return PostTemplateResult.Missing();
            await File.WriteAllBytesAsync(Path.Combine(Dir(key, version), PreviewFile), png);
            return Ok(key, version);
        }

        public async Task<PostTemplateResult> ApproveAsync(string key, int version)
        {
            var current = await GetAsync(key, version);
            if (current == null) return PostTemplateResult.Missing();
            if (current.Summary.Status == PostTemplateStatus.Approved) return Ok(key, version);
            await _gate.WaitAsync();
            try
            {
                await WriteAsync(key, version, current.Html, current.Config, PostTemplateStatus.Approved, keepHtml: true);
                return Ok(key, version);
            }
            finally { _gate.Release(); }
        }

        public async Task<PostTemplateResult> DeleteAsync(string key, int version)
        {
            if (await GetAsync(key, version) == null) return PostTemplateResult.Missing();
            await _gate.WaitAsync();
            try
            {
                Directory.Delete(Dir(key, version), recursive: true);
                var keyDir = Path.Combine(_root, key);
                if (Directory.Exists(keyDir) && Directory.GetDirectories(keyDir).Length == 0) Directory.Delete(keyDir);
                return new PostTemplateResult { Success = true };
            }
            finally { _gate.Release(); }
        }

        private static (PostTemplateConfig? Config, List<string> Errors) Check(string html, string configJson)
        {
            var errors = PostTemplateRules.CheckHtml(html);
            var (config, configErrors) = PostTemplateRules.ParseConfig(configJson);
            errors.AddRange(configErrors);
            return (errors.Count == 0 ? config : null, errors);
        }

        private async Task WriteAsync(string key, int version, string html, PostTemplateConfig config, string status, bool keepHtml = false)
        {
            var dir = Dir(key, version);
            Directory.CreateDirectory(dir);
            config.Version = version;
            config.Status = status;
            if (!keepHtml) await File.WriteAllTextAsync(Path.Combine(dir, HtmlFile), html);
            await File.WriteAllTextAsync(Path.Combine(dir, ConfigFile), JsonSerializer.Serialize(config, PostTemplateRules.Json));
        }

        private async Task<PostTemplateFiles?> ReadAsync(string key, int version)
        {
            var dir = Dir(key, version);
            var htmlPath = Path.Combine(dir, HtmlFile);
            var configPath = Path.Combine(dir, ConfigFile);
            if (!File.Exists(htmlPath) || !File.Exists(configPath)) return null;
            try
            {
                var configJson = await File.ReadAllTextAsync(configPath);
                var config = JsonSerializer.Deserialize<PostTemplateConfig>(configJson);
                if (config == null) return null;
                config.Version = version;
                if (config.Status != PostTemplateStatus.Approved) config.Status = PostTemplateStatus.Draft;
                return new PostTemplateFiles
                {
                    Html = await File.ReadAllTextAsync(htmlPath),
                    Config = config,
                    ConfigJson = configJson,
                    Summary = new PostTemplateSummary
                    {
                        Key = key,
                        Version = version,
                        Name = config.Name,
                        Status = config.Status,
                        HasPreview = File.Exists(Path.Combine(dir, PreviewFile)),
                        UpdatedAt = File.GetLastWriteTimeUtc(configPath),
                    },
                };
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Template {Key} v{Version} has an unreadable config.json", key, version);
                return null;
            }
        }

        private IEnumerable<int> Versions(string key)
        {
            var keyDir = Path.Combine(_root, key);
            if (!Directory.Exists(keyDir)) return [];
            return Directory.GetDirectories(keyDir)
                .Select(d => Path.GetFileName(d))
                .Where(n => n.Length > 1 && n[0] == 'v' && int.TryParse(n[1..], out _))
                .Select(n => int.Parse(n[1..]))
                .Where(n => n > 0);
        }

        private string Dir(string key, int version) => Path.Combine(_root, key, $"v{version}");

        private static PostTemplateResult Ok(string key, int version) =>
            new() { Success = true, Template = new PostTemplateSummary { Key = key, Version = version } };

        // The starter (embedded) when the folder holds no template at all.
        private async Task SeedAsync()
        {
            if (_seeded) return;
            await _gate.WaitAsync();
            try
            {
                if (_seeded) return;
                Directory.CreateDirectory(_root);
                if (Directory.GetDirectories(_root).Length == 0)
                {
                    var html = Resource($"PostTemplates.Starter.{StarterKey}.{HtmlFile}");
                    var config = JsonSerializer.Deserialize<PostTemplateConfig>(Resource($"PostTemplates.Starter.{StarterKey}.{ConfigFile}"))!;
                    await WriteAsync(StarterKey, 1, html, config, PostTemplateStatus.Draft);
                    _logger.LogInformation("Post templates seeded with {Key} in {Root}", StarterKey, _root);
                }
                _seeded = true;
            }
            finally { _gate.Release(); }
        }

        private static string Resource(string name)
        {
            using var s = typeof(FolderPostTemplateStore).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"The embedded {name} is missing.");
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }

        [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")]
        private static partial Regex KeyPattern();
    }
}
