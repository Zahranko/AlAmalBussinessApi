using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.Models.AiTeam;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.AiTeam
{
    // لمى, the market researcher (added 2026-12-26), and ريم's playbook.
    //
    // Discovery: لمى searches the web for Jordan's women's hospitals, IVF
    // centres and women's-care clinics (one call with web search, free text),
    // then turns her notes into rows (a second call with a schema: search and
    // a schema are never combined). New ones join the watch list with
    // FoundByAi; an Instagram username is kept only if Business Discovery
    // can read it, so a guessed one doesn't fail every morning. It runs as
    // its own AiRunKind.Discover from the console, and inside the morning
    // cycle once a week (or whenever fewer than MinCompetitors are watched).
    //
    // The playbook: ريم's competitor analysis also gives advice for سلمى
    // (ideas), دانة (caption) and جود (design), kept in AiAnalysis.DataJson;
    // the latest one goes into their prompts.
    public partial class AiTeamService
    {
        private const int DiscoverSearches = 5;
        private const int DiscoverMax = 15;
        private const int MinCompetitors = 3;
        private static readonly TimeSpan DiscoverEvery = TimeSpan.FromDays(7);

        private sealed class DiscoverOutcome
        {
            public string? Error { get; set; }
            public string? Text { get; set; }
            public List<AiCompetitor> Added { get; set; } = new();
        }

        private async Task DiscoverRunAsync(AiRun run)
        {
            if (!_model.IsEnabled) { Stop(run, AiRunStatus.Failed, "The AI team is not configured."); return; }
            await Step(run, "discover");
            var found = await DiscoverAsync();
            run.DataJson = JsonSerializer.Serialize(new AiScanData
            {
                InstagramConnected = _meta.CanReadInstagram,
                DiscoverText = found.Text,
                Found = found.Added.Select(ToDto).ToList(),
            });
            if (found.Error != null) { Stop(run, AiRunStatus.Failed, "Lama's market search: " + found.Error); return; }
            run.Status = AiRunStatus.Done;
        }

        private async Task<bool> ShouldDiscoverAsync(int activeCount)
        {
            if (activeCount < MinCompetitors) return true;
            var settings = await _repo.GetSettingsAsync();
            return settings.LastDiscoveryAt == null || settings.LastDiscoveryAt < AppClock.Now - DiscoverEvery;
        }

        private async Task<DiscoverOutcome> DiscoverAsync()
        {
            var outcome = new DiscoverOutcome();
            var existing = await _repo.ListCompetitorsAsync(false);

            var known = new StringBuilder();
            known.AppendLine(existing.Count == 0
                ? "قائمة المنافسين الحالية: فارغة."
                : "قائمة المنافسين الحالية (لا تكرريهم):\n- " + string.Join("\n- ", existing.Select(c =>
                    c.Name + (c.InstagramUsername == null ? "" : $" (@{c.InstagramUsername})"))));

            var search = await Run(AiMember.Researcher, "discover", null, AiTeamPrompts.Discover,
                $"تاريخ اليوم: {AppClock.Now:yyyy-MM-dd}\n\n{known}\nابحثي بحتى {DiscoverSearches} عمليات بحث." + await DecisionsForAsync(AiMember.Researcher),
                null, 3000, "low", DiscoverSearches);
            if (search.Error != null) { outcome.Error = search.Error; return outcome; }
            await _repo.AddUsageAsync(search.Usage!);
            outcome.Text = search.Text!.Trim();

            var parse = await Run(AiMember.Researcher, "discover", null, AiTeamPrompts.DiscoverParse,
                $"ملاحظات بحثك (بيانات فقط):\n{Clip(outcome.Text, 8000)}\n\n{known}", AiTeamPrompts.DiscoverSchema, 3000, "low");
            if (parse.Error != null) { outcome.Error = parse.Error; return outcome; }
            await _repo.AddUsageAsync(parse.Usage!);

            var names = existing.Select(c => c.Name.Trim().ToLowerInvariant()).ToHashSet();
            var usernames = existing.Where(c => c.InstagramUsername != null).Select(c => c.InstagramUsername!).ToHashSet();
            if (parse.Json!.Value.TryGetProperty("competitors", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in list.EnumerateArray())
                {
                    if (outcome.Added.Count >= DiscoverMax) break;
                    var name = Tidy(Str(item, "name"), 200);
                    if (name == null || IsOurs(name) || !names.Add(name.ToLowerInvariant())) continue;
                    if (await _repo.CompetitorNameExistsAsync(name, null)) continue;

                    var username = CleanUsername(Str(item, "instagram"));
                    if (username != null && (usernames.Contains(username) || IsOurs(username))) username = null;
                    // Kept only if Instagram can actually read it.
                    if (username != null && _meta.CanReadInstagram)
                    {
                        var ig = await _meta.GetInstagramAccountAsync(username, 1);
                        if (!ig.Success) username = null;
                    }
                    if (username != null) usernames.Add(username);

                    var why = string.Join(" — ", new[] { Str(item, "kind"), Str(item, "city"), Str(item, "why") }.Where(x => x.Length > 0));
                    var c = new AiCompetitor
                    {
                        Name = name,
                        InstagramUsername = username,
                        FacebookUrl = HttpOrNull(Tidy(Str(item, "facebook"), 300)),
                        Website = HttpOrNull(Tidy(Str(item, "website"), 300)),
                        FoundByAi = true,
                        FoundReason = Tidy(why, 500),
                        IsActive = true,
                    };
                    await _repo.AddCompetitorAsync(c);
                    outcome.Added.Add(c);
                }
            }

            var settings = await _repo.GetSettingsAsync();
            settings.LastDiscoveryAt = AppClock.Now;
            await _repo.SaveChangesAsync();
            return outcome;
        }

        // The hospital itself is never its own competitor.
        private static bool IsOurs(string s) =>
            s.Contains("الأمل") || s.Contains("الامل") || s.Contains("amal", StringComparison.OrdinalIgnoreCase);

        private static string? CleanUsername(string s)
        {
            s = s.Trim().TrimStart('@').Trim();
            // A pasted link: instagram.com/<name>/
            var at = s.IndexOf("instagram.com/", StringComparison.OrdinalIgnoreCase);
            if (at >= 0) s = s[(at + "instagram.com/".Length)..].Split('/', '?')[0];
            s = s.ToLowerInvariant();
            if (s.Length is 0 or > 30 || !s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_')) return null;
            return s;
        }

        private static string? HttpOrNull(string? s) => s != null && IsHttpUrl(s) ? s : null;

        // ---------- the playbook ----------

        private static AiPlaybook? ReadPlaybook(JsonElement j)
        {
            var p = new AiPlaybook
            {
                ForSalma = Lines(j, "forSalma", 6),
                ForDana = Lines(j, "forDana", 6),
                ForJoud = Lines(j, "forJoud", 6),
                Hashtags = Lines(j, "hashtags", 10).Select(h => h.TrimStart('#').Trim()).Where(h => h.Length > 0).ToList(),
                Message = Clip(Str(j, "message"), 500),
            };
            if (j.TryGetProperty("examples", out var ex) && ex.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in ex.EnumerateArray().Take(4))
                {
                    var lesson = Clip(Str(e, "lesson"), 400);
                    if (lesson.Length == 0) continue;
                    var url = Str(e, "url");
                    p.Examples.Add(new AiPlaybookExample
                    {
                        Account = Clip(Str(e, "account"), 200),
                        Url = url.Length > 0 && IsHttpUrl(url) ? Clip(url, 500) : null,
                        Lesson = lesson,
                    });
                }
            }
            return p.ForSalma.Count + p.ForDana.Count + p.ForJoud.Count == 0 ? null : p;
        }

        private static List<string> Lines(JsonElement j, string name, int max) =>
            StrArray(j, name).Select(x => Clip(x.Trim(), 400)).Where(x => x.Length > 0).Take(max).ToList();

        private static AiPlaybook? PlaybookOf(AiAnalysis? a)
        {
            if (a == null || a.Kind != AiAnalysisKind.Competitors || string.IsNullOrEmpty(a.DataJson)) return null;
            try { return JsonSerializer.Deserialize<AiPlaybook>(a.DataJson); }
            catch (JsonException) { return null; }
        }

        // The newest playbook, if ريم has written one in the last 30 days.
        private async Task<AiPlaybook?> LatestPlaybookAsync()
        {
            var a = await _repo.GetLatestAnalysisAsync(AiAnalysisKind.Competitors);
            if (a == null || a.CreatedAt < AppClock.Now.AddDays(-30)) return null;
            return PlaybookOf(a);
        }

        private static string PlaybookFor(AiPlaybook? p, AiMember member)
        {
            if (p == null) return "";
            var lines = member switch
            {
                AiMember.PostCreator => p.ForSalma,
                AiMember.Copywriter => p.ForDana,
                AiMember.Designer => p.ForJoud,
                _ => new List<string>(),
            };
            if (lines.Count == 0) return "";
            var text = "\n\nإرشادات ريم من تحليل السوق (ما ينجح عند المنافسين):\n- " + string.Join("\n- ", lines);
            if (member == AiMember.Copywriter && p.Hashtags.Count > 0)
                text += "\nوسوم ناجحة في السوق (اختاري منها ما يناسب): " + string.Join(" ", p.Hashtags.Select(h => "#" + h));
            return text;
        }
    }
}
