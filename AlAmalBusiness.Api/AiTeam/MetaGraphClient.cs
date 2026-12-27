using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Domain.Constants;
using System.Globalization;
using System.Text.Json;

namespace AlAmalBusiness.Api.AiTeam
{
    // IMetaClient over Meta's Graph API. Reads, plus publishing the AI team's
    // approved posts (instagram_content_publish, pages_manage_posts).
    //
    // Config (Meta section): AccessToken is a system-user token from the
    // hospital's Business Manager (secret, PROD_META_ACCESS_TOKEN), with
    // instagram_basic + instagram_manage_insights + pages_read_engagement for
    // Instagram and ads_read for the campaigns. InstagramUserId is the
    // hospital's Instagram business account id, AdAccountId the ad account
    // ("act_123..." or the bare number), GraphVersion the API version.
    // Blank token = everything off; a blank id turns off only its part.
    //
    // Competitors are read with Business Discovery: Instagram's own way to
    // see another business or creator account's public posts with their like
    // and comment counts. Personal accounts and Facebook pages can't be read
    // this way (Meta offers no API for another page's posts), which is why the
    // morning scan also searches the web.
    public sealed class MetaGraphClient : IMetaClient
    {
        private static readonly TimeSpan Jordan = TimeSpan.FromHours(3);
        // Currencies Meta counts in whole units; every other is in cents.
        private static readonly HashSet<string> WholeUnitCurrencies = new(StringComparer.OrdinalIgnoreCase)
        {
            "CLP", "COP", "CRC", "HUF", "ISK", "IDR", "JPY", "KRW", "PYG", "TWD", "VND",
        };

        private const string PostFields =
            "caption,like_count,comments_count,timestamp,media_type,media_product_type,permalink,media_url,thumbnail_url";

        private readonly HttpClient _http;
        private readonly ILogger<MetaGraphClient> _logger;
        private readonly string? _igUserId;
        private readonly string? _adAccountId;

        private readonly IHttpClientFactory _factory;

        public MetaGraphClient(HttpClient http, IHttpClientFactory factory, IConfiguration config, ILogger<MetaGraphClient> logger)
        {
            _http = http;
            _factory = factory;
            _logger = logger;
            var token = config["Meta:AccessToken"]?.Trim();
            IsEnabled = !string.IsNullOrEmpty(token);
            if (IsEnabled) _http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + token);

            _igUserId = Digits(config["Meta:InstagramUserId"]);
            var account = Digits(config["Meta:AdAccountId"]?.Trim().Replace("act_", ""));
            _adAccountId = account == null ? null : "act_" + account;
        }

        public bool IsEnabled { get; }
        public bool CanReadInstagram => IsEnabled && _igUserId != null;
        public bool CanReadAds => IsEnabled && _adAccountId != null;
        public bool CanPublish => IsEnabled && _igUserId != null;

        // ---------- publishing ----------

        // Instagram's two steps: a media container (Meta downloads the image),
        // wait until it is FINISHED, then publish it.
        public async Task<MetaResult<MetaPublished>> PublishInstagramAsync(string imageUrl, string caption, CancellationToken ct = default)
        {
            if (!CanPublish) return MetaResult<MetaPublished>.Fail("Instagram is not connected.");
            var created = await SendAsync(HttpMethod.Post, $"{_igUserId}/media", new() { ["image_url"] = imageUrl, ["caption"] = caption }, null, ct);
            if (created.Error != null) return MetaResult<MetaPublished>.Fail(created.Error);
            string? containerId;
            using (var c = created.Json!) containerId = Str(c.RootElement, "id");
            if (containerId == null) return MetaResult<MetaPublished>.Fail("Instagram returned no media id.");

            for (var i = 0; ; i++)
            {
                var status = await GetAsync($"{containerId}?fields=status_code", ct);
                if (status.Error != null) return MetaResult<MetaPublished>.Fail(status.Error);
                string? code;
                using (var st = status.Json!) code = Str(st.RootElement, "status_code");
                if (code == "FINISHED") break;
                if (code is "ERROR" or "EXPIRED") return MetaResult<MetaPublished>.Fail($"Instagram couldn't take the image ({code}).");
                if (i >= 20) return MetaResult<MetaPublished>.Fail("Instagram is still processing the image. Try again in a minute.");
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }

            var published = await SendAsync(HttpMethod.Post, $"{_igUserId}/media_publish", new() { ["creation_id"] = containerId }, null, ct);
            if (published.Error != null) return MetaResult<MetaPublished>.Fail(published.Error);
            string? mediaId;
            using (var pj = published.Json!) mediaId = Str(pj.RootElement, "id");
            if (mediaId == null) return MetaResult<MetaPublished>.Fail("Instagram returned no post id.");

            string? permalink = null;
            var link = await GetAsync($"{mediaId}?fields=permalink", ct);
            if (link.Json != null) using (link.Json) permalink = Str(link.Json.RootElement, "permalink");
            return MetaResult<MetaPublished>.Ok(new MetaPublished { Id = mediaId, Permalink = permalink });
        }

        // A photo post on the page linked to our Instagram account, with that
        // page's own token (found from the system-user token, cached).
        public async Task<MetaResult<MetaPublished>> PublishFacebookAsync(string imageUrl, string caption, CancellationToken ct = default)
        {
            if (!CanPublish) return MetaResult<MetaPublished>.Fail("Facebook is not connected.");
            var page = await GetPageAsync(ct);
            if (page.Error != null) return MetaResult<MetaPublished>.Fail(page.Error);

            var posted = await SendAsync(HttpMethod.Post, $"{page.Id}/photos", new() { ["url"] = imageUrl, ["message"] = caption }, page.Token, ct);
            if (posted.Error != null) return MetaResult<MetaPublished>.Fail(posted.Error);
            string? postId;
            using (var pj = posted.Json!) postId = Str(pj.RootElement, "post_id") ?? Str(pj.RootElement, "id");
            if (postId == null) return MetaResult<MetaPublished>.Fail("Facebook returned no post id.");

            string? permalink = null;
            var link = await SendAsync(HttpMethod.Get, $"{postId}?fields=permalink_url", null, page.Token, ct);
            if (link.Json != null) using (link.Json) permalink = Str(link.Json.RootElement, "permalink_url");
            return MetaResult<MetaPublished>.Ok(new MetaPublished { Id = postId, Permalink = permalink });
        }

        private sealed record PageInfo(string? Id, string? Token, string? Error);
        private PageInfo? _page;

        private async Task<PageInfo> GetPageAsync(CancellationToken ct)
        {
            if (_page != null) return _page;
            var doc = await GetAsync("me/accounts?fields=id,name,access_token,instagram_business_account&limit=100", ct);
            if (doc.Error != null) return new(null, null, doc.Error);
            using var json = doc.Json!;
            JsonElement? pick = null;
            foreach (var p in Data(json.RootElement))
            {
                if (p.TryGetProperty("instagram_business_account", out var ig) && Str(ig, "id") == _igUserId) { pick = p; break; }
                pick ??= p;
            }
            if (pick == null) return new(null, null, "The Meta token has no Facebook page (give the system user the page).");
            var id = Str(pick.Value, "id");
            var token = Str(pick.Value, "access_token");
            if (id == null || token == null) return new(null, null, "Meta didn't give a page token (the token needs pages_manage_posts).");
            // Cached for the client's life only: the typed HttpClient is
            // transient, so a token change after a redeploy is picked up.
            return _page = new(id, token, null);
        }

        // ---------- Instagram ----------

        public async Task<MetaResult<MetaIgAccount>> GetInstagramAccountAsync(string username, int posts, CancellationToken ct = default)
        {
            if (!CanReadInstagram) return MetaResult<MetaIgAccount>.Fail("Instagram is not connected.");
            var name = username.Trim().TrimStart('@');
            // Instagram usernames: letters, digits, dot and underscore. Anything
            // else would break out of the field expression below.
            if (name.Length == 0 || name.Length > 30 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_'))
                return MetaResult<MetaIgAccount>.Fail("Not a valid Instagram username.");

            var fields = $"business_discovery.username({name}){{username,name,followers_count,media_count,media.limit({posts}){{{PostFields}}}}}";
            var doc = await GetAsync($"{_igUserId}?fields={Uri.EscapeDataString(fields)}", ct);
            if (doc.Error != null) return MetaResult<MetaIgAccount>.Fail(doc.Error);
            using var json = doc.Json!;
            if (!json.RootElement.TryGetProperty("business_discovery", out var bd))
                return MetaResult<MetaIgAccount>.Fail("Instagram returned no account.");
            return MetaResult<MetaIgAccount>.Ok(ReadAccount(bd, name));
        }

        public async Task<MetaResult<MetaIgAccount>> GetOwnInstagramAsync(int posts, CancellationToken ct = default)
        {
            if (!CanReadInstagram) return MetaResult<MetaIgAccount>.Fail("Instagram is not connected.");
            var fields = $"username,name,followers_count,media_count,media.limit({posts}){{{PostFields}}}";
            var doc = await GetAsync($"{_igUserId}?fields={Uri.EscapeDataString(fields)}", ct);
            if (doc.Error != null) return MetaResult<MetaIgAccount>.Fail(doc.Error);
            using var json = doc.Json!;
            return MetaResult<MetaIgAccount>.Ok(ReadAccount(json.RootElement, ""));
        }

        private static MetaIgAccount ReadAccount(JsonElement e, string fallbackName)
        {
            var account = new MetaIgAccount
            {
                Username = Str(e, "username") ?? fallbackName,
                Name = Str(e, "name"),
                Followers = Long(e, "followers_count"),
                MediaCount = Long(e, "media_count"),
            };
            if (e.TryGetProperty("media", out var media) && media.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in data.EnumerateArray())
                {
                    account.Posts.Add(new MetaIgPost
                    {
                        Caption = Str(m, "caption"),
                        Likes = Long(m, "like_count"),
                        Comments = Long(m, "comments_count"),
                        PostedAt = Time(m, "timestamp"),
                        MediaType = Str(m, "media_type"),
                        ProductType = Str(m, "media_product_type"),
                        Permalink = Str(m, "permalink"),
                        ImageUrl = Str(m, "media_type") == "VIDEO" ? Str(m, "thumbnail_url") ?? Str(m, "media_url") : Str(m, "media_url") ?? Str(m, "thumbnail_url"),
                    });
                }
            }
            return account;
        }

        // The CDN client ("meta-cdn" in Program.cs) has no Authorization
        // header: _http carries the access token on every request.
        public async Task<MetaResult<byte[]>> DownloadImageAsync(string url, CancellationToken ct = default)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !(uri.Host.EndsWith(".cdninstagram.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".fbcdn.net", StringComparison.OrdinalIgnoreCase)))
                return MetaResult<byte[]>.Fail("Not an Instagram picture link.");
            try
            {
                var http = _factory.CreateClient("meta-cdn");
                using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!response.IsSuccessStatusCode) return MetaResult<byte[]>.Fail($"Instagram's picture server answered {(int)response.StatusCode}.");
                var type = response.Content.Headers.ContentType?.MediaType ?? "";
                if (!type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return MetaResult<byte[]>.Fail("That link is not a picture.");
                if (response.Content.Headers.ContentLength > MaxPicture) return MetaResult<byte[]>.Fail("The picture is too big.");
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var ms = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer, ct)) > 0)
                {
                    ms.Write(buffer, 0, read);
                    if (ms.Length > MaxPicture) return MetaResult<byte[]>.Fail("The picture is too big.");
                }
                return MetaResult<byte[]>.Ok(ms.ToArray());
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning(ex, "Couldn't download an Instagram picture");
                return MetaResult<byte[]>.Fail("Instagram's picture server couldn't be reached.");
            }
        }

        private const long MaxPicture = 8 * 1024 * 1024;

        // ---------- ad campaigns ----------

        public async Task<MetaResult<MetaCampaignReport>> GetCampaignsAsync(int days, CancellationToken ct = default)
        {
            if (!CanReadAds) return MetaResult<MetaCampaignReport>.Fail("The ad account is not connected.");

            var accountDoc = await GetAsync($"{_adAccountId}?fields=name,currency", ct);
            if (accountDoc.Error != null) return MetaResult<MetaCampaignReport>.Fail(accountDoc.Error);
            string accountName, currency;
            using (var a = accountDoc.Json!)
            {
                accountName = Str(a.RootElement, "name") ?? "";
                currency = Str(a.RootElement, "currency") ?? "";
            }
            var divisor = WholeUnitCurrencies.Contains(currency) ? 1m : 100m;

            var until = AppClock.Now.Date;
            var since = until.AddDays(-(days - 1));
            var report = new MetaCampaignReport { AccountName = accountName, Currency = currency, From = since, To = until };

            // The campaigns that exist now (budgets, status)...
            var statuses = Uri.EscapeDataString("[\"ACTIVE\",\"PAUSED\",\"IN_PROCESS\",\"WITH_ISSUES\"]");
            var list = await GetAsync($"{_adAccountId}/campaigns?fields=id,name,status,effective_status,objective,daily_budget,lifetime_budget,start_time,stop_time&effective_status={statuses}&limit=200", ct);
            if (list.Error != null) return MetaResult<MetaCampaignReport>.Fail(list.Error);
            var byId = new Dictionary<string, MetaCampaign>();
            using (var l = list.Json!)
            {
                foreach (var c in Data(l.RootElement))
                {
                    var id = Str(c, "id");
                    if (id == null) continue;
                    byId[id] = new MetaCampaign
                    {
                        Id = id,
                        Name = Str(c, "name") ?? id,
                        Status = Str(c, "status"),
                        EffectiveStatus = Str(c, "effective_status"),
                        Objective = Str(c, "objective"),
                        DailyBudget = Dec(c, "daily_budget") / divisor,
                        LifetimeBudget = Dec(c, "lifetime_budget") / divisor,
                        StartTime = Time(c, "start_time"),
                        StopTime = Time(c, "stop_time"),
                    };
                }
            }

            // ...and the numbers of every campaign that ran in the period (a
            // finished one still counts for what it spent).
            var range = Uri.EscapeDataString($"{{\"since\":\"{since:yyyy-MM-dd}\",\"until\":\"{until:yyyy-MM-dd}\"}}");
            var insights = await GetAsync($"{_adAccountId}/insights?level=campaign&fields=campaign_id,campaign_name,objective,spend,impressions,reach,frequency,clicks,ctr,cpc,cpm,actions,cost_per_action_type&time_range={range}&limit=200", ct);
            if (insights.Error != null) return MetaResult<MetaCampaignReport>.Fail(insights.Error);
            using (var i = insights.Json!)
            {
                foreach (var row in Data(i.RootElement))
                {
                    var id = Str(row, "campaign_id");
                    if (id == null) continue;
                    if (!byId.TryGetValue(id, out var c))
                        byId[id] = c = new MetaCampaign { Id = id, Name = Str(row, "campaign_name") ?? id, Objective = Str(row, "objective"), EffectiveStatus = "ENDED" };
                    c.Spend = Dec(row, "spend") ?? 0;
                    c.Impressions = Long(row, "impressions") ?? 0;
                    c.Reach = Long(row, "reach") ?? 0;
                    c.Frequency = Dec(row, "frequency");
                    c.Clicks = Long(row, "clicks") ?? 0;
                    c.Ctr = Dec(row, "ctr");
                    c.Cpc = Dec(row, "cpc");
                    c.Cpm = Dec(row, "cpm");
                    var actions = Actions(row, "actions");
                    var costs = Actions(row, "cost_per_action_type");
                    c.Conversations = (long)(Pick(actions, ConversationActions) ?? 0);
                    c.Leads = (long)(Pick(actions, LeadActions) ?? 0);
                    c.LinkClicks = (long)(Pick(actions, ["link_click"]) ?? 0);
                    c.CostPerConversation = Pick(costs, ConversationActions);
                    c.CostPerLead = Pick(costs, LeadActions);
                }
            }

            report.Campaigns = byId.Values
                .OrderByDescending(c => c.Spend)
                .ThenBy(c => c.Name, StringComparer.Ordinal)
                .ToList();
            return MetaResult<MetaCampaignReport>.Ok(report);
        }

        private static readonly string[] ConversationActions =
            ["onsite_conversion.messaging_conversation_started_7d", "onsite_conversion.total_messaging_connection"];
        private static readonly string[] LeadActions =
            ["lead", "onsite_conversion.lead_grouped", "offsite_conversion.fb_pixel_lead"];

        private static Dictionary<string, decimal> Actions(JsonElement row, string name)
        {
            var map = new Dictionary<string, decimal>();
            if (!row.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return map;
            foreach (var a in arr.EnumerateArray())
            {
                var type = Str(a, "action_type");
                var value = Dec(a, "value");
                if (type != null && value != null) map[type] = value.Value;
            }
            return map;
        }

        // The first of the given action types that Meta reported.
        private static decimal? Pick(Dictionary<string, decimal> map, string[] types)
        {
            foreach (var t in types)
                if (map.TryGetValue(t, out var v)) return v;
            return null;
        }

        // ---------- HTTP ----------

        private sealed record GraphDoc(JsonDocument? Json, string? Error);

        private Task<GraphDoc> GetAsync(string path, CancellationToken ct) => SendAsync(HttpMethod.Get, path, null, null, ct);

        // form = a POST body; token = a page token instead of the system user's.
        private async Task<GraphDoc> SendAsync(HttpMethod method, string path, Dictionary<string, string>? form, string? token, CancellationToken ct)
        {
            try
            {
                using var request = new HttpRequestMessage(method, path);
                if (form != null) request.Content = new FormUrlEncodedContent(form);
                if (token != null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                using var response = await _http.SendAsync(request, ct);
                var body = await response.Content.ReadAsStringAsync(ct);
                JsonDocument json;
                try { json = JsonDocument.Parse(body); }
                catch (JsonException) { return new(null, $"Meta answered {(int)response.StatusCode} without JSON."); }

                if (json.RootElement.TryGetProperty("error", out var err))
                {
                    // Meta's own words ("Invalid user id", "(#10) ... permission"),
                    // which is what an admin needs to fix the connection.
                    var message = Str(err, "error_user_msg") ?? Str(err, "message") ?? "Meta answered with an error.";
                    _logger.LogWarning("Meta Graph error on {Path}: {Message}", path.Split('?')[0], message);
                    json.Dispose();
                    return new(null, message.Length > 300 ? message[..300] : message);
                }
                return new(json, null);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Meta Graph unreachable");
                return new(null, "Meta could not be reached.");
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return new(null, "Meta did not answer in time.");
            }
        }

        // ---------- JSON ----------

        private static IEnumerable<JsonElement> Data(JsonElement root) =>
            root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d.EnumerateArray() : [];

        private static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        // Meta sends most numbers as strings ("12.34").
        private static decimal? Dec(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var n)) return n;
            if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) return s;
            return null;
        }

        private static long? Long(JsonElement e, string name)
        {
            var d = Dec(e, name);
            return d == null ? null : (long)d.Value;
        }

        // Meta's times carry an offset ("2026-12-14T08:12:00+0000"); kept as Jordan wall time like every other time here.
        private static DateTime? Time(JsonElement e, string name)
        {
            var s = Str(e, name);
            if (s == null) return null;
            if (s.Length > 5 && (s[^5] == '+' || s[^5] == '-') && s[^3] != ':') s = s[..^2] + ":" + s[^2..];
            return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
                ? t.ToOffset(Jordan).DateTime
                : null;
        }

        private static string? Digits(string? s)
        {
            s = s?.Trim();
            return string.IsNullOrEmpty(s) || !s.All(char.IsAsciiDigit) ? null : s;
        }
    }
}
