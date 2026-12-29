using System.Globalization;
using System.Net;
using System.Text;
using AlAmalBusiness.Application.Services.Interface.PostTemplates;
using Microsoft.Playwright;
using SkiaSharp;

namespace AlAmalBusiness.Api.PostTemplates
{
    // Renders an HTML post template to PNG in headless Chromium (2026-12-29).
    // The one renderer the website and the MCP server share.
    //
    // Safety: the slots are filled here, as escaped text, before the page is
    // loaded; the page runs with JavaScript off and every request that isn't
    // an embedded data: URL is aborted, so a template can't load or send anything.
    public sealed class PlaywrightPostRenderer : IPostRenderer, IAsyncDisposable
    {
        private readonly ILogger<PlaywrightPostRenderer> _logger;
        // One render at a time: the container has 1.5 GB and a page is ~100 MB.
        private readonly SemaphoreSlim _gate = new(1, 1);
        private IPlaywright? _playwright;
        private IBrowser? _browser;

        public PlaywrightPostRenderer(ILogger<PlaywrightPostRenderer> logger) => _logger = logger;

        public async Task<PostRenderResult> RenderAsync(string templateHtml, PostTemplateConfig config, PostSlotValues values, CancellationToken ct = default)
        {
            var problems = new List<string>();
            var texts = TextsOf(values);
            foreach (var (slot, limit) in config.Slots)
            {
                var chars = new StringInfo(texts.GetValueOrDefault(slot, "")).LengthInTextElements;
                if (chars > limit.MaxChars) problems.Add($"{slot} has {chars} letters; at most {limit.MaxChars}.");
            }
            if (problems.Count > 0) return new PostRenderResult { Problems = problems };

            var html = Fill(templateHtml, config, values);
            await _gate.WaitAsync(ct);
            try
            {
                var browser = await BrowserAsync();
                await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
                {
                    ViewportSize = new ViewportSize { Width = config.Width, Height = config.Height },
                    DeviceScaleFactor = 1,
                    JavaScriptEnabled = false,
                    Offline = true,
                });
                await context.RouteAsync("**/*", route =>
                    route.Request.Url.StartsWith("data:", StringComparison.Ordinal) ? route.ContinueAsync() : route.AbortAsync());
                var page = await context.NewPageAsync();
                await page.SetContentAsync(html, new PageSetContentOptions { WaitUntil = WaitUntilState.Load, Timeout = 20000 });
                await page.EvaluateAsync("() => document.fonts.ready.then(() => true)");

                // Fit and measure every text slot (the page's own scripts are
                // off; this runs from here, not from the template).
                var limits = config.Slots.ToDictionary(kv => kv.Key, kv => Math.Clamp(kv.Value.MinScale, 0.5, 1));
                var groups = config.Slots.Where(kv => !string.IsNullOrWhiteSpace(kv.Value.Group)).ToDictionary(kv => kv.Key, kv => kv.Value.Group!.Trim());
                var measured = await page.EvaluateAsync<Measure>(FitScript, new { limits, groups });
                var clip = new Clip { X = 0, Y = 0, Width = config.Width, Height = config.Height };
                var png = await page.ScreenshotAsync(new PageScreenshotOptions { Type = ScreenshotType.Png, Clip = clip });

                var layout = new List<PostSlotLayout>();
                foreach (var m in measured.Slots)
                {
                    if (!m.Found) { problems.Add($"The template has no element for {m.Slot}."); continue; }
                    layout.Add(new PostSlotLayout
                    {
                        Slot = m.Slot, Scale = Math.Round(m.Scale, 2), Box = m.Box, Text = m.Text,
                        Chars = new StringInfo(texts.GetValueOrDefault(m.Slot, "")).LengthInTextElements,
                    });
                    if (!m.Fits) problems.Add($"{m.Slot} doesn't fit its box, even at {limits[m.Slot]:0%} of its size.");
                    if (Outside(m.Text, config)) problems.Add($"{m.Slot} goes off the post.");
                    if (measured.Logo != null && m.Text.Width > 0 && Overlap(Inflate(m.Text, 4), measured.Logo))
                        problems.Add($"{m.Slot} touches the logo.");
                }
                if (measured.Logo == null) problems.Add("The template has no logo.");

                // Over the photo? The same page with the photo hidden: any
                // pixel under the words that changes is the photo showing.
                if (measured.HasPhoto)
                {
                    await page.EvaluateAsync("() => { document.querySelector('[data-slot=photo]').style.visibility = 'hidden'; }");
                    var bare = await page.ScreenshotAsync(new PageScreenshotOptions { Type = ScreenshotType.Png, Clip = clip });
                    foreach (var l in layout.Where(l => l.Text.Width > 0))
                    {
                        var share = Changed(png, bare, Inflate(l.Text, 2));
                        if (share > 0.002) problems.Add($"{l.Slot} sits over the photo ({share:0.#%} of its area); words must stay off the photo.");
                    }
                }
                else problems.Add("The template has no photo.");

                return new PostRenderResult { Success = problems.Count == 0, Png = png, Layout = layout, Problems = problems };
            }
            catch (Exception ex) when (ex is PlaywrightException or TimeoutException)
            {
                _logger.LogError(ex, "Couldn't render the post template");
                return new PostRenderResult { Problems = ["The post couldn't be rendered."] };
            }
            finally
            {
                _gate.Release();
            }
        }

        private static Dictionary<string, string> TextsOf(PostSlotValues v) => new()
        {
            ["line1"] = v.Line1.Trim(),
            ["line2"] = v.Line2.Trim(),
            ["category"] = v.Category.Trim(),
        };

        // For each slot: shrink its text (the first <span>, or the element)
        // in 2% steps until it sits inside the element's content box, down to
        // its minimum scale. Returns the boxes, the logo and whether there's a photo.
        private const string FitScript = """
            ({ limits, groups }) => {
              const r = (e) => { const b = e.getBoundingClientRect(); return { x: b.x, y: b.y, width: b.width, height: b.height }; };
              const fits = (el, t) => {
                const s = getComputedStyle(el), b = el.getBoundingClientRect(), x = t.getBoundingClientRect();
                const l = b.left + parseFloat(s.paddingLeft) + parseFloat(s.borderLeftWidth) - 0.5;
                const rt = b.right - parseFloat(s.paddingRight) - parseFloat(s.borderRightWidth) + 0.5;
                const tp = b.top + parseFloat(s.borderTopWidth) - 0.5, bt = b.bottom - parseFloat(s.borderBottomWidth) + 0.5;
                // Width overflow too; not scrollHeight: the font's content area
                // (room for stacked Arabic marks) is taller than its line.
                return x.left >= l && x.right <= rt && x.top >= tp && x.bottom <= bt
                  && el.scrollWidth <= el.clientWidth + 1;
              };
              const fitted = Object.keys(limits).map((slot) => {
                const el = document.querySelector(`[data-slot="${slot}"]`);
                if (!el) return { slot, found: false };
                const t = el.querySelector('span') || el;
                const base = parseFloat(getComputedStyle(t).fontSize);
                let scale = 1, ok = fits(el, t);
                while (!ok && scale - 0.02 >= limits[slot] - 1e-9) {
                  scale = Math.round((scale - 0.02) * 100) / 100;
                  t.style.fontSize = (base * scale) + 'px';
                  ok = fits(el, t);
                }
                return { slot, found: true, el, t, base, scale, ok };
              });
              // A group (the two headline lines) ends at its smallest member's size.
              for (const f of fitted) {
                const g = groups[f.slot];
                if (!f.found || !g) continue;
                const min = Math.min(...fitted.filter((o) => o.found && groups[o.slot] === g).map((o) => o.scale));
                if (min < f.scale) { f.scale = min; f.t.style.fontSize = (f.base * min) + 'px'; f.ok = fits(f.el, f.t); }
              }
              const slots = fitted.map((f) => {
                if (!f.found) return { slot: f.slot, found: false, fits: false, scale: 1, box: {}, text: {} };
                const empty = !f.t.textContent.trim();
                return { slot: f.slot, found: true, fits: f.ok, scale: f.scale, box: r(f.el), text: empty ? { x: 0, y: 0, width: 0, height: 0 } : r(f.t) };
              });
              const logo = document.querySelector('[data-slot="logo"]');
              return { slots, logo: logo ? r(logo) : null, hasPhoto: !!document.querySelector('[data-slot="photo"]') };
            }
            """;

        private sealed class Measure
        {
            public List<SlotMeasure> Slots { get; set; } = [];
            public PostRect? Logo { get; set; }
            public bool HasPhoto { get; set; }
        }

        private sealed class SlotMeasure
        {
            public string Slot { get; set; } = "";
            public bool Found { get; set; }
            public bool Fits { get; set; }
            public double Scale { get; set; } = 1;
            public PostRect Box { get; set; } = new();
            public PostRect Text { get; set; } = new();
        }

        private static PostRect Inflate(PostRect r, double by) =>
            new() { X = r.X - by, Y = r.Y - by, Width = r.Width + by * 2, Height = r.Height + by * 2 };

        private static bool Overlap(PostRect a, PostRect b) =>
            a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

        private static bool Outside(PostRect t, PostTemplateConfig c) =>
            t.Width > 0 && (t.X < -0.5 || t.Y < -0.5 || t.X + t.Width > c.Width + 0.5 || t.Y + t.Height > c.Height + 0.5);

        // The share of pixels inside the rectangle that differ between the two
        // renders (any channel by more than 8 of 255).
        private static double Changed(byte[] a, byte[] b, PostRect area)
        {
            using var x = SKBitmap.Decode(a);
            using var y = SKBitmap.Decode(b);
            var x0 = Math.Max(0, (int)Math.Floor(area.X)); var y0 = Math.Max(0, (int)Math.Floor(area.Y));
            var x1 = Math.Min(x.Width, (int)Math.Ceiling(area.X + area.Width)); var y1 = Math.Min(x.Height, (int)Math.Ceiling(area.Y + area.Height));
            long all = 0, changed = 0;
            for (var j = y0; j < y1; j++)
                for (var i = x0; i < x1; i++)
                {
                    all++;
                    SKColor p = x.GetPixel(i, j), q = y.GetPixel(i, j);
                    if (Math.Abs(p.Red - q.Red) > 8 || Math.Abs(p.Green - q.Green) > 8 || Math.Abs(p.Blue - q.Blue) > 8) changed++;
                }
            return all == 0 ? 0 : (double)changed / all;
        }

        // The slots filled in: text HTML-escaped, the photo and logo as data:
        // URLs, the fonts and the photo box as a style block at the top.
        internal static string Fill(string html, PostTemplateConfig config, PostSlotValues values)
        {
            var p = config.Photo;
            var head = new StringBuilder("<style>")
                .Append(PostAssets.FontFaces)
                .Append(":root{")
                .Append($"--photo-x:{p.X}px;--photo-y:{p.Y}px;--photo-w:{p.Width}px;--photo-h:{p.Height}px;")
                .Append($"--photo-focus-x:{p.FocusX}%;--photo-focus-y:{p.FocusY}%")
                .Append("}</style>")
                .ToString();
            var filled = html
                .Replace("{{photo}}", DataUrl(values.PhotoContentType, values.Photo), StringComparison.Ordinal)
                .Replace("{{logo}}", PostAssets.LogoDataUrl, StringComparison.Ordinal)
                .Replace("{{line1}}", WebUtility.HtmlEncode(values.Line1), StringComparison.Ordinal)
                .Replace("{{line2}}", WebUtility.HtmlEncode(values.Line2), StringComparison.Ordinal)
                .Replace("{{category}}", WebUtility.HtmlEncode(values.Category), StringComparison.Ordinal);
            var at = filled.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
            return at >= 0 ? filled.Insert(at + "<head>".Length, head) : head + filled;
        }

        private static string DataUrl(string type, byte[] bytes) => $"data:{type};base64,{Convert.ToBase64String(bytes)}";

        private async Task<IBrowser> BrowserAsync()
        {
            if (_browser is { IsConnected: true }) return _browser;
            _playwright ??= await Playwright.CreateAsync();
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
                // The container drops every capability, which Chromium's own
                // sandbox needs; the page is already script-free and offline.
                ChromiumSandbox = !OperatingSystem.IsLinux(),
                // /dev/shm is 64 MB in Docker; /tmp is the container's tmpfs.
                Args = ["--disable-dev-shm-usage", "--disable-gpu", "--font-render-hinting=none"],
            });
            return _browser;
        }

        public async ValueTask DisposeAsync()
        {
            if (_browser != null) await _browser.DisposeAsync();
            _playwright?.Dispose();
        }
    }
}
