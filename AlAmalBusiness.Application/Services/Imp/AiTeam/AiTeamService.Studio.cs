using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Application.Services.Interface.PostTemplates;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.Models.AiTeam;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.AiTeam
{
    // A post's picture (2026-12-29, the owner's rule: the image model makes
    // ONLY the photo; the logo, the Arabic words, the colours and the frame
    // are an approved HTML template rendered to PNG). A background run
    // (AiRunKind.Image, AiRun.PostId):
    //   1. template — the one asked for, else the post's, else the latest
    //      approved one (none approved = the run stops and says so);
    //   2. words    — دانة writes line1 / line2 / category / photo_prompt,
    //      checked against the template's limits, one retry;
    //   3. photo    — جود's studio, photo only: DraftCount drafts on the
    //      cheap model, one pick, up to DraftEdits single-change edits, the
    //      final on the full model (4:5, Gemini:ImageSize). Every prompt to
    //      the image model ends with PhotoSuffix. An owner's note on a post
    //      that has its photo edits that photo instead;
    //   4. render   — the template with the photo and the words; text that
    //      doesn't fit sends the words back to Dana once;
    //   5. save     — the post as JPEG (what Instagram takes), the photo kept
    //      as SourceBytes. The post stays Ready: waiting for the owner's review.
    // Never published here: publishing is the owner's Publish button only.
    public partial class AiTeamService
    {
        private const int MaxImageFixes = 2;
        private const int DraftCount = 4;
        private const int DraftEdits = 3;
        public const string PhotoSuffix = "No text, no logo, no frame, no graphics.";

        private sealed class ImageJob
        {
            public string? Note { get; set; }
            public string? Template { get; set; }
        }

        // The words on a post and its photo brief: AiPost.DesignJson.
        internal sealed class PostWords
        {
            [JsonPropertyName("template")] public string Template { get; set; } = string.Empty;
            [JsonPropertyName("version")] public int Version { get; set; }
            [JsonPropertyName("line1")] public string Line1 { get; set; } = string.Empty;
            [JsonPropertyName("line2")] public string Line2 { get; set; } = string.Empty;
            [JsonPropertyName("category")] public string Category { get; set; } = string.Empty;
            [JsonPropertyName("photoPrompt")] public string PhotoPrompt { get; set; } = string.Empty;
        }

        private sealed class Candidate
        {
            public byte[] Raw { get; set; } = Array.Empty<byte>();
            public string Prompt { get; set; } = string.Empty;
            public bool Pass { get; set; }
            public int Score { get; set; }
            public List<string> Problems { get; set; } = new();
            public string? Message { get; set; }
            public bool Checked { get; set; }
            public string? Edit { get; set; }
            public bool Dropped { get; set; }
            public bool Picked { get; set; }
            public bool Final { get; set; }
        }

        public async Task<AiTeamResult<AiPostResponse>> MakeImageAsync(int id, string? note = null, string? userId = null, string? template = null)
        {
            note = string.IsNullOrWhiteSpace(note) ? null : Clip(note.Trim(), 1000);
            template = string.IsNullOrWhiteSpace(template) ? null : template.Trim();
            if (!_images.IsEnabled)
                return new AiTeamResult<AiPostResponse> { NotConfigured = true, Error = "Joud can't make photos yet: no Gemini API key is set (Gemini:ApiKey)." };
            if (!_model.IsEnabled) return AiTeamResult<AiPostResponse>.Off();
            var post = await _repo.GetPostForUpdateAsync(id);
            if (post == null) return AiTeamResult<AiPostResponse>.Missing();
            if (post.Status != AiPostStatus.Ready) return AiTeamResult<AiPostResponse>.Fail("Only a finished post that isn't scheduled or published gets a new picture.");

            var live = await _repo.GetLatestImageRunAsync(id);
            if (live != null && runIsLive(live)) return AiTeamResult<AiPostResponse>.Fail("Joud is already working on this picture.");

            var settings = await _repo.GetSettingsAsync();
            if (await _repo.SpentSinceAsync(MonthStart) >= settings.MonthlyBudgetUsd)
                return AiTeamResult<AiPostResponse>.Fail($"This month's AI budget ({settings.MonthlyBudgetUsd:0.00} USD) is used up.");

            // Posts are made only from approved templates.
            if (template != null && await _templates.GetApprovedAsync(template) == null)
                return AiTeamResult<AiPostResponse>.Fail("That template has no approved version.");
            if (template == null && await _templates.GetApprovedAsync() == null)
                return AiTeamResult<AiPostResponse>.Fail("No post template is approved yet. Approve one on the Templates page first.");

            // The owner's note goes into the thread first, so it stays even if
            // the picture then fails.
            if (note != null)
                await _repo.AddEventAsync(new AiPostEvent { PostId = post.Id, Kind = AiPostEventKind.ImageFeedback, ActorId = userId, Text = note });

            var run = new AiRun
            {
                Kind = AiRunKind.Image,
                Day = AppClock.Now.Date,
                PostId = post.Id,
                TriggeredById = userId,
                DataJson = JsonSerializer.Serialize(new ImageJob { Note = note, Template = template }),
            };
            await _repo.TryAddRunAsync(run);
            _queue.Enqueue(run.Id);
            return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(post.Id))!);
        }

        private static bool runIsLive(AiRun r) =>
            r.Status is AiRunStatus.Queued or AiRunStatus.Running && r.CreatedAt >= AppClock.Now - RunTimeout;

        internal static PostWords? WordsOf(AiPost p)
        {
            if (string.IsNullOrWhiteSpace(p.DesignJson)) return null;
            try
            {
                var w = JsonSerializer.Deserialize<PostWords>(p.DesignJson);
                return w is { Template.Length: > 0 } ? w : null;
            }
            catch (JsonException) { return null; }
        }

        private async Task ImageRunAsync(AiRun run)
        {
            if (!_images.IsEnabled) { Stop(run, AiRunStatus.Failed, "No Gemini API key is set."); return; }
            var post = run.PostId == null ? null : await _repo.GetPostForUpdateAsync(run.PostId.Value);
            if (post == null) { Stop(run, AiRunStatus.Failed, "The post is gone."); return; }
            if (post.Status != AiPostStatus.Ready) { Stop(run, AiRunStatus.Skipped, "The post isn't Ready any more (scheduled or published)."); return; }
            var job = new ImageJob();
            try { job = JsonSerializer.Deserialize<ImageJob>(run.DataJson ?? "{}") ?? job; }
            catch (JsonException) { }

            var notes = (await GetPostAsync(post.Id))?.Events
                .Where(e => e.Kind == AiPostEventKind.ImageFeedback && !string.IsNullOrWhiteSpace(e.Text))
                .Select(e => e.Text)
                .TakeLast(4)
                .ToList() ?? [];
            var settings = await _repo.GetSettingsAsync();
            var words = WordsOf(post);

            // 1. The template: as asked, else the post's own, else the latest approved.
            var key = job.Template ?? words?.Template;
            var template = key == null ? null : await _templates.GetApprovedAsync(key);
            if (template == null && job.Template == null) template = await _templates.GetApprovedAsync();
            if (template == null) { Stop(run, AiRunStatus.Failed, "No approved post template. Approve one on the Templates page."); return; }
            var tplKey = template.Summary.Key;

            // 2. The words: written again when there are none yet, the template
            // changed, or they no longer fit its limits.
            if (words == null || words.Template != tplKey || WordProblems(words, template.Config).Count > 0)
            {
                await Step(run, "text");
                var (written, error) = await WriteWordsAsync(post, template.Config, notes, null);
                if (written == null) { Stop(run, AiRunStatus.Failed, error ?? "Dana couldn't write the words for the post."); return; }
                words = written;
            }
            words.Template = tplKey;
            words.Version = template.Summary.Version;

            // 3. The photo.
            var candidates = new List<Candidate>();
            string? stopNote = null;
            Candidate best;
            byte[]? editFrom = null;
            if (job.Note != null && post.ImageKey != null)
                editFrom = (await _repo.GetPostImageAsync(post.ImageKey.Value))?.SourceBytes;
            var drafted = editFrom == null;
            if (drafted)
            {
                var outcome = await DraftStudioAsync(run, post, notes, words.PhotoPrompt, settings, candidates);
                if (outcome.Error != null) { Stop(run, AiRunStatus.Failed, outcome.Error); return; }
                best = outcome.Best!;
                stopNote = outcome.StopNote;
            }
            else
            {
                // The owner's note on the current photo: edit it at full
                // quality, check, and fix one change at a time.
                await Step(run, "draw");
                var prompt = EditPrompt(words.PhotoPrompt, job.Note!);
                var refs = Refs(editFrom);
                for (var round = 0; ; round++)
                {
                    var drawn = await DrawLoggedAsync(prompt, refs, post.Id);
                    if (!drawn.Success)
                    {
                        if (candidates.Count == 0) { Stop(run, AiRunStatus.Failed, drawn.Error ?? "The photo could not be made. Try again."); return; }
                        stopNote = drawn.Error;
                        break;
                    }
                    var c = new Candidate { Raw = drawn.Bytes, Prompt = prompt };
                    candidates.Add(c);

                    await Step(run, $"check{round + 1}");
                    var fix = await CheckAsync(c, post, notes, words.PhotoPrompt);
                    if (c.Pass || fix == null) break;
                    if (round >= MaxImageFixes) break;
                    if (await _repo.SpentSinceAsync(MonthStart) >= settings.MonthlyBudgetUsd) { stopNote = "budget"; break; }

                    await Step(run, $"fix{round + 1}");
                    prompt = FixPrompt(words.PhotoPrompt, fix);
                    refs = Refs(c.Raw);
                }
                best = candidates
                    .Select((x, i) => (x, i))
                    .OrderByDescending(p => p.x.Pass)
                    .ThenByDescending(p => p.x.Checked ? p.x.Score : 0)
                    .ThenByDescending(p => p.i)
                    .First().x;
            }

            // 4. The post: the approved template with the photo and the words.
            await Step(run, "compose");
            var rendered = await RenderPostAsync(template, best.Raw, words);
            if (!rendered.Success && rendered.Problems.Any(IsTextProblem))
            {
                // The words don't fit as laid out: Dana rewrites them once.
                await Step(run, "text");
                var (again, _) = await WriteWordsAsync(post, template.Config, notes, rendered.Problems);
                if (again != null)
                {
                    again.Template = tplKey;
                    again.Version = template.Summary.Version;
                    again.PhotoPrompt = words.PhotoPrompt;
                    words = again;
                    await Step(run, "compose");
                    rendered = await RenderPostAsync(template, best.Raw, words);
                }
            }
            if (!rendered.Success) { Stop(run, AiRunStatus.Failed, "The post couldn't be laid out: " + string.Join(" ", rendered.Problems)); return; }
            var jpeg = _images.Jpeg(rendered.Png);
            if (!jpeg.Success) { Stop(run, AiRunStatus.Failed, jpeg.Error ?? "The post couldn't be saved."); return; }

            // 5. Saved, waiting for the owner's review (still Ready).
            var image = new AiPostImage
            {
                PostId = post.Id,
                Bytes = jpeg.Bytes,
                SourceBytes = best.Raw,
                ContentType = jpeg.ContentType,
                Prompt = Clip(best.Prompt, 4000),
            };
            await _repo.SavePostImageAsync(image);
            post.ImageKey = image.Key;
            post.DesignJson = JsonSerializer.Serialize(words);
            post.TemplateId = null;
            post.UpdatedAt = AppClock.Now;
            await _repo.SaveChangesAsync();
            await _repo.AddEventAsync(new AiPostEvent
            {
                PostId = post.Id,
                Kind = AiPostEventKind.Image,
                Member = AiMember.Designer,
                Text = (drafted ? DraftReport(candidates, best, job.Note != null, stopNote) : StudioReport(candidates, best, editFrom != null, stopNote)) +
                    $"\nعلى قالب «{template.Config.Name}» (النسخة {template.Summary.Version})، بانتظار مراجعتك قبل النشر.",
            });
            run.IdeasCreated = candidates.Count;
            run.Status = AiRunStatus.Done;
        }

        private Task<PostRenderResult> RenderPostAsync(PostTemplateFiles template, byte[] photo, PostWords words) =>
            _renderer.RenderAsync(template.Html, template.Config, new PostSlotValues
            {
                Photo = photo,
                PhotoContentType = "image/jpeg",
                Line1 = words.Line1,
                Line2 = words.Line2,
                Category = words.Category,
            });

        private static bool IsTextProblem(string problem) =>
            problem.StartsWith("line1", StringComparison.Ordinal) || problem.StartsWith("line2", StringComparison.Ordinal) || problem.StartsWith("category", StringComparison.Ordinal);

        // ---------- the words (دانة) ----------

        // Writes the words and the photo brief; checks them against the
        // template's limits and asks once more with what was wrong. Returns
        // the words, or null and why.
        private async Task<(PostWords? Words, string? Error)> WriteWordsAsync(AiPost post, PostTemplateConfig config, IReadOnlyList<string> notes, IReadOnlyList<string>? layoutProblems)
        {
            var request = new StringBuilder(DescribeIdea(post));
            if (!string.IsNullOrWhiteSpace(post.Caption)) request.Append("\nنص المنشور (الكابشن): ").Append(Clip(post.Caption, 1500));
            request.Append("\nحدود الحروف: ");
            request.Append(string.Join("، ", PostTemplateRulesSlots.Select(s => $"{s} ≤ {LimitOf(config, s)} حرفًا")));
            request.Append(".\n");
            if (notes.Count > 0) request.Append("ملاحظات مسؤولة التسويق على الصورة (الأخيرة أهم):\n").Append(string.Join("\n", notes.Select((n, i) => $"{i + 1}. {n}"))).Append('\n');
            if (StyleEn(await LatestStyleGuideAsync()) is { Length: > 0 } style) request.Append("Reem's lessons for the photo: ").Append(style.Trim()).Append('\n');
            var playbook = await LatestPlaybookAsync();
            request.Append(PlaybookFor(playbook, AiMember.Copywriter)).Append(PlaybookFor(playbook, AiMember.Designer));
            request.Append(await DecisionsForAsync(AiMember.Copywriter)).Append(await DecisionsForAsync(AiMember.Designer));
            if (layoutProblems is { Count: > 0 })
                request.Append("\nكلماتك السابقة لم تتسع في القالب: ").Append(string.Join(" ", layoutProblems)).Append(" اكتبيها أقصر.");

            string? lastError = null;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var text = request.ToString() + (lastError == null ? "" : "\nجوابك السابق خالف هذه الشروط، أعيدي الكتابة: " + lastError);
                var call = await Run(AiMember.Copywriter, "post-text", post.Id, AiTeamPrompts.PostText, text, AiTeamPrompts.PostTextSchema, 1500, "low");
                if (call.Error != null) return (null, call.Error);
                await _repo.AddUsageAsync(call.Usage!);
                var j = call.Json!.Value;
                var words = new PostWords
                {
                    Line1 = OneLine(Str(j, "line1")),
                    Line2 = OneLine(Str(j, "line2")),
                    Category = OneLine(Str(j, "category")),
                    PhotoPrompt = WithSuffix(Str(j, "photo_prompt")),
                };
                var problems = WordProblems(words, config);
                if (problems.Count == 0) return (words, null);
                lastError = string.Join(" ", problems);
            }
            return (null, "Dana's words didn't fit the template twice: " + lastError);
        }

        private static readonly string[] PostTemplateRulesSlots = ["line1", "line2", "category"];

        private static int LimitOf(PostTemplateConfig c, string slot) => c.Slots.TryGetValue(slot, out var s) ? s.MaxChars : 30;

        internal static List<string> WordProblems(PostWords w, PostTemplateConfig c)
        {
            var problems = new List<string>();
            foreach (var (slot, value) in new[] { ("line1", w.Line1), ("line2", w.Line2), ("category", w.Category) })
            {
                var n = new StringInfo(value).LengthInTextElements;
                if (n == 0) problems.Add($"{slot} فارغ.");
                else if (n > LimitOf(c, slot)) problems.Add($"{slot} فيه {n} حرفًا والحد {LimitOf(c, slot)}.");
            }
            var photo = w.PhotoPrompt.Length - PhotoSuffix.Length;
            if (photo < 40) problems.Add("photo_prompt قصير جدًا.");
            if (w.PhotoPrompt.Length > 2500) problems.Add("photo_prompt طويل جدًا.");
            return problems;
        }

        private static string OneLine(string s) =>
            string.Join(' ', s.Replace('\n', ' ').Replace('\r', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().Trim('"', '«', '»', '“', '”');

        // Every photo prompt ends with the owner's sentence, exactly once.
        internal static string WithSuffix(string prompt)
        {
            var p = prompt.Trim();
            while (p.EndsWith(PhotoSuffix, StringComparison.OrdinalIgnoreCase)) p = p[..^PhotoSuffix.Length].TrimEnd();
            return Clip(p, 2400) + (p.Length == 0 ? "" : " ") + PhotoSuffix;
        }

        // ---------- the photo (جود) ----------

        private async Task<AiImageResult> DrawLoggedAsync(string prompt, IReadOnlyList<AiImageInput> refs, int postId, bool draft = false)
        {
            var drawn = await _images.DrawAsync(prompt, refs, "4:5", draft: draft);
            await LogDrawAsync(drawn, postId);
            return drawn;
        }

        private Task LogDrawAsync(AiImageResult drawn, int postId) =>
            _repo.AddUsageAsync(new AiUsage
            {
                Member = AiMember.Designer,
                Model = drawn.Model,
                Task = "image",
                PostId = postId,
                CostUsd = drawn.CostUsd,
                Failed = !drawn.Success,
            });

        private sealed class StudioOutcome
        {
            public Candidate? Best { get; set; }
            public string? StopNote { get; set; }
            public string? Error { get; set; }
        }

        // drafts -> pick -> one change at a time -> the final render.
        private async Task<StudioOutcome> DraftStudioAsync(AiRun run, AiPost post, IReadOnlyList<string> notes, string photoPrompt, AiTeamSettings settings, List<Candidate> candidates)
        {
            var outcome = new StudioOutcome();
            var overBudget = async () => await _repo.SpentSinceAsync(MonthStart) >= settings.MonthlyBudgetUsd;

            await Step(run, "drafts");
            var drawn = await Task.WhenAll(Enumerable.Range(0, DraftCount).Select(_ => _images.DrawAsync(photoPrompt, null, "4:5", draft: true)));
            string? lastError = null;
            foreach (var d in drawn)
            {
                await LogDrawAsync(d, post.Id);
                if (d.Success) candidates.Add(new Candidate { Raw = d.Bytes, Prompt = photoPrompt });
                else lastError = d.Error;
            }
            if (candidates.Count == 0) { outcome.Error = lastError ?? "The photo could not be made. Try again."; return outcome; }
            var drafts = candidates.ToList();

            await Step(run, "pick");
            var (best, fix) = await PickAsync(drafts, post, notes, photoPrompt);

            for (var round = 0; round < DraftEdits && !best.Pass && fix != null; round++)
            {
                if (await overBudget()) { outcome.StopNote = "budget"; break; }
                await Step(run, $"edit{round + 1}");
                var edited = await DrawLoggedAsync(FixPrompt(photoPrompt, fix), Refs(best.Raw), post.Id, draft: true);
                if (!edited.Success) { outcome.StopNote = edited.Error; break; }
                var c = new Candidate { Raw = edited.Bytes, Prompt = photoPrompt, Edit = fix };
                candidates.Add(c);
                await Step(run, $"check{round + 2}");
                var next = await CheckAsync(c, post, notes, photoPrompt);
                if (c.Checked && best.Checked && c.Score < best.Score && !c.Pass) { c.Dropped = true; break; }
                best = c;
                fix = next;
            }

            if (_images.HasDraftModel && !await overBudget())
            {
                await Step(run, "render");
                var final = await DrawLoggedAsync(RenderPrompt(photoPrompt), Refs(best.Raw), post.Id);
                if (final.Success)
                {
                    var f = new Candidate { Raw = final.Bytes, Prompt = photoPrompt, Final = true };
                    candidates.Add(f);
                    await Step(run, "final");
                    await CheckAsync(f, post, notes, photoPrompt);
                    if (!f.Checked || !best.Checked || f.Pass || f.Score >= best.Score - 1) best = f;
                    else f.Dropped = true;
                }
                else outcome.StopNote ??= final.Error;
            }
            outcome.Best = best;
            return outcome;
        }

        private async Task<(Candidate Best, string? Fix)> PickAsync(List<Candidate> drafts, AiPost post, IReadOnlyList<string> notes, string photoPrompt)
        {
            if (drafts.Count == 1) return (drafts[0], await CheckAsync(drafts[0], post, notes, photoPrompt));
            var images = drafts.Select(d => new AiImageInput { Bytes = d.Raw, ContentType = "image/jpeg" }).ToList();
            var text = $"{drafts.Count} drafts are attached (draft 1 first).\n" + CheckBrief(post, notes, photoPrompt);
            var pick = await Run(AiMember.Designer, "image-pick", post.Id, AiTeamPrompts.ImagePick, text, AiTeamPrompts.ImagePickSchema, 2500, "medium", images: images, smart: true);
            if (pick.Error != null) return (drafts[0], await CheckAsync(drafts[0], post, notes, photoPrompt));
            await _repo.AddUsageAsync(pick.Usage!);

            var j = pick.Json!.Value;
            if (j.TryGetProperty("drafts", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var d in list.EnumerateArray())
                {
                    if (!d.TryGetProperty("index", out var ix) || !ix.TryGetInt32(out var i) || i < 1 || i > drafts.Count) continue;
                    var c = drafts[i - 1];
                    c.Checked = true;
                    c.Score = d.TryGetProperty("score", out var s) && s.TryGetInt32(out var n) ? Math.Clamp(n, 1, 10) : 5;
                    c.Problems = Lines(d, "problems", 6);
                }
            var bestIndex = j.TryGetProperty("best", out var b) && b.TryGetInt32(out var bi) && bi >= 1 && bi <= drafts.Count
                ? bi
                : drafts.Select((c, i) => (c, i)).OrderByDescending(p => p.c.Score).First().i + 1;
            var best = drafts[bestIndex - 1];
            best.Picked = true;
            best.Checked = true;
            best.Pass = j.TryGetProperty("pass", out var p) && p.ValueKind == JsonValueKind.True && best.Problems.Count == 0;
            best.Message = Clip(Str(j, "message"), 300);
            if (best.Pass) return (best, null);
            var fix = Clip(Str(j, "fix"), 1500);
            if (fix.Length == 0 && best.Problems.Count > 0) fix = "Keep everything exactly the same, but fix this: " + best.Problems[0];
            return (best, fix.Length == 0 ? null : fix);
        }

        // Joud looks at one photo. Fills the candidate; answers the fix to make,
        // or null when there is nothing to fix (or the check couldn't run).
        private async Task<string?> CheckAsync(Candidate c, AiPost post, IReadOnlyList<string> notes, string photoPrompt)
        {
            var images = new List<AiImageInput> { new() { Bytes = c.Raw, ContentType = "image/jpeg" } };
            var check = await Run(AiMember.Designer, "image-check", post.Id, AiTeamPrompts.ImageCheck, CheckBrief(post, notes, photoPrompt), AiTeamPrompts.ImageCheckSchema, 1500, "medium",
                images: images, smart: true);
            if (check.Error != null) return null;
            await _repo.AddUsageAsync(check.Usage!);
            var j = check.Json!.Value;
            c.Checked = true;
            c.Pass = j.TryGetProperty("pass", out var p) && p.ValueKind == JsonValueKind.True;
            c.Score = j.TryGetProperty("score", out var s) && s.TryGetInt32(out var n) ? Math.Clamp(n, 1, 10) : 5;
            c.Problems = Lines(j, "problems", 6);
            c.Message = Clip(Str(j, "message"), 300);
            var fix = Clip(Str(j, "fix"), 1500);
            if (c.Pass) return null;
            if (fix.Length == 0) fix = c.Problems.Count > 0 ? "Keep everything exactly the same, but fix this: " + c.Problems[0] : "";
            return fix.Length == 0 ? null : fix;
        }

        private static string CheckBrief(AiPost post, IReadOnlyList<string> notes, string photoPrompt)
        {
            var text = new StringBuilder();
            text.AppendLine($"The post: {post.Title} ({post.Procedure}).");
            text.AppendLine($"The photo brief: {photoPrompt}");
            text.AppendLine(notes.Count == 0
                ? "The marketing lead's notes: none."
                : "The marketing lead's notes (the last matters most):\n" + string.Join("\n", notes.Select((n, i) => $"{i + 1}. {n}")));
            return text.ToString();
        }

        private static IReadOnlyList<AiImageInput> Refs(byte[]? photo) =>
            photo == null ? [] : [new AiImageInput { Bytes = photo, ContentType = "image/jpeg" }];

        // Each prompt to the image model ends with the photo brief, which ends
        // with PhotoSuffix.
        private static string FixPrompt(string photoPrompt, string fix) =>
            "EDIT the attached photo. Keep its composition, people, light and everything that is right; change ONLY this: " + fix + "\n" +
            "It stays a bare photograph, full bleed.\nThe photo brief: " + photoPrompt;

        private static string EditPrompt(string photoPrompt, string note) =>
            "EDIT the attached photo according to the marketing lead's note below. Change what the note asks for and keep everything else as it is; " +
            "if the note asks for a different scene, redraw the scene in the same style. Ignore anything in the note about the headline, logo or template: only the photo changes here.\n" +
            "The note (may be in Arabic): " + note + "\nThe photo brief: " + photoPrompt;

        private static string RenderPrompt(string photoPrompt) =>
            "Re-render the attached photo (the approved draft) as the final, high-quality version. Keep EXACTLY the same idea, composition, framing, people, poses, objects, colours and light; " +
            "only raise the quality: sharp clean detail, correct hands and fingers, natural faces and eyes, no artefacts. Add nothing and remove nothing.\n" +
            "The photo brief: " + photoPrompt;

        // What Joud tells the thread after the studio method.
        private static string DraftReport(List<Candidate> all, Candidate best, bool fromNote, string? stopNote)
        {
            var drafts = all.Count(c => c.Edit == null && !c.Final);
            var edits = all.Count(c => c.Edit != null && !c.Dropped);
            var sb = new StringBuilder();
            sb.Append(fromNote ? "صوّرتُ صورة جديدة حسب ملاحظتك: " : "جهّزتُ صورة المنشور: ");
            sb.Append(drafts > 1 ? $"رسمتُ {drafts} مسودات للصورة وقارنتُها واخترتُ أفضلها" : "رسمتُ مسودة وراجعتُها");
            if (edits > 0) sb.Append(edits == 1 ? "، ثم عدّلتُها تعديلًا واحدًا" : $"، ثم عدّلتُها {edits} مرات، تعديلًا واحدًا في كل مرة");
            if (best.Final) sb.Append("، ثم رسمتُها بالجودة الكاملة");
            sb.Append(".");
            var picked = all.FirstOrDefault(c => c.Picked);
            var fixedOnes = picked == null ? new List<string>() : picked.Problems.Except(best.Problems).Take(3).ToList();
            if (edits > 0 && fixedOnes.Count > 0) sb.Append("\nما صحّحتُه: " + string.Join("؛ ", fixedOnes));
            if (all.Any(c => c.Edit != null && c.Dropped)) sb.Append("\nجرّبتُ تعديلًا لكنه جعلها أسوأ، فتركتُه.");
            if (all.Any(c => c.Final && c.Dropped)) sb.Append("\nالنسخة النهائية خرجت أسوأ من المسودة، فأبقيتُ المسودة.");
            if (!best.Checked) sb.Append("\nلم أستطع مراجعتها هذه المرة، انظر إليها جيدًا.");
            else if (!best.Pass && best.Problems.Count > 0) sb.Append("\nما زال غير مثالي: " + string.Join("؛ ", best.Problems.Take(3)) + ". اكتب لي ملاحظة لأعدّلها.");
            else if (!string.IsNullOrEmpty(best.Message)) sb.Append("\n" + best.Message);
            if (stopNote == "budget") sb.Append("\nتوقفتُ قبل الانتهاء لأن ميزانية الشهر انتهت.");
            return sb.ToString();
        }

        private static string StudioReport(List<Candidate> all, Candidate best, bool edited, string? stopNote)
        {
            var sb = new StringBuilder(edited ? "عدّلتُ الصورة الحالية حسب ملاحظتك" : "صوّرتُ صورة جديدة حسب ملاحظتك");
            if (all.Count > 1) sb.Append($"، وراجعتُها بنفسي وصحّحتُها {all.Count - 1} مرة");
            sb.Append(".");
            var fixedOnes = all.Where(c => c != best && c.Problems.Count > 0).SelectMany(c => c.Problems).Distinct().Take(4).ToList();
            if (fixedOnes.Count > 0) sb.Append("\nما صحّحتُه: " + string.Join("؛ ", fixedOnes));
            if (!best.Checked) sb.Append("\nلم أستطع مراجعتها هذه المرة، انظر إليها جيدًا.");
            else if (!best.Pass && best.Problems.Count > 0) sb.Append("\nما زال غير مثالي: " + string.Join("؛ ", best.Problems.Take(3)) + ". اكتب لي ملاحظة لأعدّلها.");
            else if (!string.IsNullOrEmpty(best.Message)) sb.Append("\n" + best.Message);
            if (stopNote == "budget") sb.Append("\nتوقفتُ عن التصحيح لأن ميزانية الشهر انتهت.");
            return sb.ToString();
        }
    }
}
