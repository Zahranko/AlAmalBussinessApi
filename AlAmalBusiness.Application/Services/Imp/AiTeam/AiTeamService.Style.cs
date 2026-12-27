using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.Models.AiTeam;
using AlAmalBusiness.Application.Services.Interface.AiTeam;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.AiTeam
{
    // ريم trains جود (added 2026-12-27, the owner: "let Reem train Joud from
    // the competitors' and the market's successful posts, and let Joud know
    // our branding and colours").
    //
    // The study: the competitors' best Instagram posts by engagement (at most
    // 2 per account, StudyPictures in all, plus our own best 2 to compare) are
    // downloaded from Instagram's CDN WITHOUT the token, shrunk, and ريم LOOKS
    // at them (vision, smart tier) and writes جود's style guide: Arabic lessons
    // for her brief, English rules and things to avoid for the picture model,
    // and what each strong post teaches. Saved as an AiAnalysis of Kind Style
    // (so the owner can talk it through with ريم like any analysis). Run on
    // demand (AiRunKind.Study) and inside the morning run once StudyEvery.
    //
    // The brand: AiTeamSettings.Brand* (three colours and free-text rules),
    // given to جود's brief, every picture prompt, her check, the template
    // prompts, and the colours of the words the server writes on a picture.
    public partial class AiTeamService
    {
        private const int StudyPictures = 8;
        private static readonly TimeSpan StudyEvery = TimeSpan.FromDays(7);
        private static readonly TimeSpan StyleFresh = TimeSpan.FromDays(45);

        private async Task StudyRunAsync(AiRun run)
        {
            if (!_meta.CanReadInstagram) { Stop(run, AiRunStatus.Skipped, "Instagram isn't connected: Reem needs the competitors' post pictures."); return; }
            var competitors = await _repo.ListCompetitorsAsync(true);
            if (!competitors.Any(c => c.InstagramUsername != null)) { Stop(run, AiRunStatus.Skipped, "No competitor has an Instagram account on the watch list."); return; }

            await Step(run, "gather");
            var data = new AiScanData { InstagramConnected = true };
            await GatherAsync(competitors, data);
            run.DataJson = JsonSerializer.Serialize(data);

            await Step(run, "study");
            var (analysis, error) = await StudyAsync(data, run.TriggeredById);
            if (analysis == null) { Stop(run, AiRunStatus.Failed, error ?? "Reem's study failed."); return; }
            run.AnalysisId = analysis.Id;
            run.Status = AiRunStatus.Done;
        }

        // Each competitor's last posts, and ours, from Instagram.
        private async Task GatherAsync(IEnumerable<AiCompetitor> competitors, AiScanData data)
        {
            foreach (var c in competitors)
            {
                var account = new AiScanAccount { CompetitorId = c.Id, Name = c.Name, Username = c.InstagramUsername };
                if (_meta.CanReadInstagram && c.InstagramUsername != null)
                {
                    var ig = await _meta.GetInstagramAccountAsync(c.InstagramUsername, PostsPerAccount);
                    if (ig.Success) FillAccount(account, ig.Item!);
                    else account.Error = ig.Error;
                }
                data.Competitors.Add(account);
            }
            if (_meta.CanReadInstagram)
            {
                var own = await _meta.GetOwnInstagramAsync(PostsPerAccount);
                data.Own = new AiScanAccount { Name = "مستشفى الأمل" };
                if (own.Success) FillAccount(data.Own, own.Item!);
                else data.Own.Error = own.Error;
            }
        }

        private async Task<bool> ShouldStudyAsync()
        {
            var last = await _repo.GetLatestAnalysisAsync(AiAnalysisKind.Style);
            return last == null || last.CreatedAt < AppClock.Now - StudyEvery;
        }

        private sealed record StudyPicture(string Account, AiScanPost Post, bool Ours, byte[] Bytes);

        private async Task<(AiAnalysis? Analysis, string? Error)> StudyAsync(AiScanData data, string? userId)
        {
            var theirs = data.Competitors
                .Where(a => a.Posts.Count > 0)
                .SelectMany(a => a.Posts.Where(p => p.ImageUrl != null).Take(2).Select(p => (a.Name, Post: p)))
                .OrderByDescending(x => x.Post.EngagementRate ?? -1)
                .ThenByDescending(x => (x.Post.Likes ?? 0) + (x.Post.Comments ?? 0))
                .Take(StudyPictures)
                .ToList();
            var ours = (data.Own?.Posts ?? new()).Where(p => p.ImageUrl != null).Take(2).ToList();

            var pictures = new List<StudyPicture>();
            foreach (var (name, post) in theirs)
                if (await FetchAsync(post) is { } bytes) pictures.Add(new StudyPicture(name, post, false, bytes));
            if (pictures.Count < 3)
                return (null, $"Not enough competitor pictures to study: Instagram gave {pictures.Count} (3 are needed).");
            foreach (var post in ours)
                if (await FetchAsync(post) is { } bytes) pictures.Add(new StudyPicture("مستشفى الأمل (منشوراتنا)", post, true, bytes));

            var settings = await _repo.GetSettingsAsync();
            var text = new StringBuilder();
            text.AppendLine(BrandAr(settings));
            text.AppendLine();
            text.AppendLine("الصور المرفقة بالترتيب:");
            for (var i = 0; i < pictures.Count; i++)
            {
                var p = pictures[i];
                text.AppendLine($"{i + 1}. {(p.Ours ? "منشورنا" : "منافس")}: {p.Account}، النوع {p.Post.Type}، " +
                    $"التفاعل {(p.Post.EngagementRate == null ? "غير معروف" : p.Post.EngagementRate + "%")}، " +
                    $"إعجابات {p.Post.Likes?.ToString() ?? "?"}، تعليقات {p.Post.Comments?.ToString() ?? "?"}" +
                    (string.IsNullOrWhiteSpace(p.Post.Caption) ? "" : $"، الوصف: {Clip(p.Post.Caption, 200)}"));
            }

            var reem = await Run(AiMember.Analyst, "style", null, AiTeamPrompts.StyleStudy, text + await DecisionsForAsync(AiMember.Analyst),
                AiTeamPrompts.StyleSchema, 5000, "medium", images: pictures.Select(p => new AiImageInput { Bytes = p.Bytes, ContentType = "image/jpeg" }).ToList());
            if (reem.Error != null) return (null, "Reem's study: " + reem.Error);
            await _repo.AddUsageAsync(reem.Usage!);
            var j = reem.Json!.Value;
            var report = Str(j, "report");
            if (report.Length == 0) return (null, "Reem's study held no report.");

            var guide = new AiStyleGuide
            {
                ForJoud = Lines(j, "forJoud", 8).Select(l => Clip(l, 300)).ToList(),
                ImageRules = Lines(j, "imageRules", 8).Select(l => Clip(l, 300)).ToList(),
                Avoid = Lines(j, "avoid", 5).Select(l => Clip(l, 200)).ToList(),
                Message = Clip(Str(j, "message"), 300),
            };
            if (j.TryGetProperty("examples", out var ex) && ex.ValueKind == JsonValueKind.Array)
                foreach (var e in ex.EnumerateArray().Take(10))
                {
                    if (!e.TryGetProperty("index", out var ix) || !ix.TryGetInt32(out var n) || n < 1 || n > pictures.Count) continue;
                    var p = pictures[n - 1];
                    guide.Examples.Add(new AiStyleExample
                    {
                        Account = p.Account,
                        Url = IsHttpUrl(p.Post.Url) ? p.Post.Url : null,
                        EngagementRate = p.Post.EngagementRate,
                        Lesson = Clip(Str(e, "lesson"), 300),
                    });
                }

            var analysis = new AiAnalysis
            {
                Kind = AiAnalysisKind.Style,
                PeriodFrom = AppClock.Now.Date.AddDays(-30),
                PeriodTo = AppClock.Now.Date,
                Report = report,
                DataJson = JsonSerializer.Serialize(guide),
                CreatedById = userId,
            };
            await _repo.AddAnalysisAsync(analysis);
            return (analysis, null);
        }

        private async Task<byte[]?> FetchAsync(AiScanPost post)
        {
            var got = await _meta.DownloadImageAsync(post.ImageUrl!);
            if (!got.Success) return null;
            var thumb = _images.Thumb(got.Item!, 640);
            return thumb.Success ? thumb.Bytes : null;
        }

        private async Task<AiStyleGuide?> LatestStyleGuideAsync()
        {
            var a = await _repo.GetLatestAnalysisAsync(AiAnalysisKind.Style);
            if (a == null || a.CreatedAt < AppClock.Now - StyleFresh || string.IsNullOrEmpty(a.DataJson)) return null;
            try { return JsonSerializer.Deserialize<AiStyleGuide>(a.DataJson); }
            catch (JsonException) { return null; }
        }

        private static AiStyleGuide? StyleOf(AiAnalysis a)
        {
            if (a.Kind != AiAnalysisKind.Style || string.IsNullOrEmpty(a.DataJson)) return null;
            try { return JsonSerializer.Deserialize<AiStyleGuide>(a.DataJson); }
            catch (JsonException) { return null; }
        }

        // ---------- the brand ----------

        private static string BrandAr(AiTeamSettings s) =>
            $"هوية مستشفى الأمل البصرية: اللون الأساسي {s.BrandPrimary}، اللون الثانوي {s.BrandSecondary}، لون الخلفيات {s.BrandAccent}، والخط Tajawal.\n" +
            (string.IsNullOrWhiteSpace(s.BrandGuide) ? "" : $"قواعد الهوية: {s.BrandGuide}\n");

        private static string BrandEn(AiTeamSettings s) =>
            $"The hospital's brand colours: primary {s.BrandPrimary}, secondary {s.BrandSecondary}, background/accent {s.BrandAccent}, plus white. " +
            "Use them for any designed shapes, frames, props and the colour grading, so the post is clearly on-brand." +
            (string.IsNullOrWhiteSpace(s.BrandGuide) ? "" : $" Brand rules (may be in Arabic): {s.BrandGuide}");

        // What جود reads before her design brief: the brand and ريم's lessons.
        private async Task<string> JoudContextAsync()
        {
            var settings = await _repo.GetSettingsAsync();
            var guide = await LatestStyleGuideAsync();
            var sb = new StringBuilder("\n\n").Append(BrandAr(settings)).AppendLine(HouseStyleAr);
            if (guide?.ForJoud.Count > 0)
                sb.AppendLine("دروس ريم لكِ من أنجح صور السوق (طبّقيها بما يناسب هويتنا، دون تقليد أحد):\n- " + string.Join("\n- ", guide.ForJoud));
            return sb.ToString();
        }

        // The picture model's style lines: ريم's rules and what to avoid.
        private static string StyleEn(AiStyleGuide? g)
        {
            if (g == null || g.ImageRules.Count + g.Avoid.Count == 0) return "";
            return "\nWhat the best-performing posts in the local market look like (the analyst's study; apply it within the brand, copy no one): " +
                string.Join("; ", g.ImageRules) +
                (g.Avoid.Count == 0 ? "." : ". Avoid: " + string.Join("; ", g.Avoid) + ".");
        }
    }
}
