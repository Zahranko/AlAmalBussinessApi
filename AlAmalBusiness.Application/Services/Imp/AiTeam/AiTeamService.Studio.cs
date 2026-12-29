using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Application.Services.Interface.AiTeam;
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
    // جود's studio (added 2026-12-27, replacing the one-shot picture): a
    // post's picture is a background run (AiRunKind.Image, AiRun.PostId) that
    //   1. draws it (Gemini's image model) — or, for an owner's note on a
    //      picture that has its logo-free source, EDITS that picture;
    //   2. looks at it (the team's model with vision, smart tier, the
    //      ImageCheck checklist: text, template, realism, the owner's notes,
    //      the rules) and scores it;
    //   3. if it fails, edits that same picture with her precise fix, and
    //      checks again — at most MaxImageFixes fixes (the owner's call:
    //      2, so at most 3 pictures, ~$0.40);
    // then keeps the best-scored picture, adds the logo and tells the thread
    // what she fixed and anything still not right. Each picture and check is
    // logged in the budget; the loop stops early when the budget runs out
    // and keeps the best so far. It runs in the background because three Pro
    // pictures take 1-2 minutes, longer than a request should wait.
    public partial class AiTeamService
    {
        private const int MaxImageFixes = 2;

        private sealed class ImageJob
        {
            public string? Note { get; set; }
            public int? TemplateId { get; set; }
        }

        // Starts the stored prompt of a picture kept as the bare photograph
        // (a template with a photo area goes on it at Finish), so a later
        // edit knows it can work on the photo alone.
        private const string PhotoMark = "[photo] ";

        private sealed class Candidate
        {
            // What the post looks like (with the template on, if framed): checked.
            public byte[] Bytes { get; set; } = Array.Empty<byte>();
            // What the image model drew: kept, edited, finished.
            public byte[] Raw { get; set; } = Array.Empty<byte>();
            public string Prompt { get; set; } = string.Empty;
            public bool Pass { get; set; }
            public int Score { get; set; }
            public List<string> Problems { get; set; } = new();
            public string? Message { get; set; }
            public bool Checked { get; set; }
            // The studio method: the one change this edit made, whether it was
            // dropped (scored lower), the chosen draft, the full-quality render.
            public string? Edit { get; set; }
            public bool Dropped { get; set; }
            public bool Picked { get; set; }
            public bool Final { get; set; }
        }

        public async Task<AiTeamResult<AiPostResponse>> MakeImageAsync(int id, string? note = null, string? userId = null, int? templateId = null)
        {
            note = string.IsNullOrWhiteSpace(note) ? null : Clip(note.Trim(), 1000);
            if (!_images.IsEnabled)
                return new AiTeamResult<AiPostResponse> { NotConfigured = true, Error = "Joud can't make images yet: no Gemini API key is set (Gemini:ApiKey)." };
            var post = await _repo.GetPostForUpdateAsync(id);
            if (post == null) return AiTeamResult<AiPostResponse>.Missing();
            if (post.Status != AiPostStatus.Ready) return AiTeamResult<AiPostResponse>.Fail("Only a finished post that isn't scheduled or published gets a new image.");

            var live = await _repo.GetLatestImageRunAsync(id);
            if (live != null && runIsLive(live)) return AiTeamResult<AiPostResponse>.Fail("Joud is already working on this picture.");

            var settings = await _repo.GetSettingsAsync();
            if (await _repo.SpentSinceAsync(MonthStart) >= settings.MonthlyBudgetUsd)
                return AiTeamResult<AiPostResponse>.Fail($"This month's AI budget ({settings.MonthlyBudgetUsd:0.00} USD) is used up.");

            if (templateId > 0)
            {
                var t = await _repo.GetTemplateAsync(templateId.Value);
                if (t == null || !t.IsActive) return AiTeamResult<AiPostResponse>.Fail("That template isn't available any more.");
            }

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
                DataJson = JsonSerializer.Serialize(new ImageJob { Note = note, TemplateId = templateId }),
            };
            await _repo.TryAddRunAsync(run);
            _queue.Enqueue(run.Id);
            return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(post.Id))!);
        }

        private static bool runIsLive(AiRun r) =>
            r.Status is AiRunStatus.Queued or AiRunStatus.Running && r.CreatedAt >= AppClock.Now - RunTimeout;

        private async Task ImageRunAsync(AiRun run)
        {
            if (!_images.IsEnabled) { Stop(run, AiRunStatus.Failed, "No Gemini API key is set."); return; }
            var post = run.PostId == null ? null : await _repo.GetPostForUpdateAsync(run.PostId.Value);
            if (post == null) { Stop(run, AiRunStatus.Failed, "The post is gone."); return; }
            if (post.Status != AiPostStatus.Ready) { Stop(run, AiRunStatus.Skipped, "The post isn't Ready any more (scheduled or published)."); return; }
            var job = new ImageJob();
            try { job = JsonSerializer.Deserialize<ImageJob>(run.DataJson ?? "{}") ?? job; }
            catch (JsonException) { }

            // The owner's last notes: corrections the picture must follow.
            var notes = (await GetPostAsync(post.Id))?.Events
                .Where(e => e.Kind == AiPostEventKind.ImageFeedback && !string.IsNullOrWhiteSpace(e.Text))
                .Select(e => e.Text)
                .TakeLast(4)
                .ToList() ?? [];
            var market = (await LatestPlaybookAsync())?.ForJoud;
            var decisions = await DecisionLinesAsync(AiMember.Designer);
            var brand = await _repo.GetSettingsAsync();
            var style = await LatestStyleGuideAsync();

            // Which template: as asked (0 = none). Not asked (2026-12-29): a
            // note keeps the post's own, so it edits the same picture; a new
            // picture lets Joud decide while she plans it — one of the
            // templates, none, or a new one she designs for this post.
            AiTemplate? template = null;
            ImagePlan? plan = null;
            if (job.TemplateId > 0)
            {
                template = await _repo.GetTemplateAsync(job.TemplateId.Value);
                if (template == null || !template.IsActive) { Stop(run, AiRunStatus.Failed, "That template isn't available any more."); return; }
            }
            else if (job.TemplateId == null && job.Note != null && post.TemplateId != null)
            {
                template = await _repo.GetTemplateAsync(post.TemplateId.Value);
            }
            else if (job.TemplateId == null)
            {
                await Step(run, "brief");
                plan = await PlanAsync(post, notes, market, decisions, brand, style, offerTemplates: true);
                if (plan?.TemplateId > 0) template = await _repo.GetTemplateAsync(plan.TemplateId.Value);
                else if (plan?.NewTemplate is { } want)
                {
                    await Step(run, "template");
                    var made = await DesignTemplateAsync(want.Name, want.Brief, false, null);
                    if (made.Template != null) { template = made.Template; plan.MadeTemplate = true; }
                    else plan.TemplateNote = made.Error;
                }
            }
            var sameTemplate = template?.Id == post.TemplateId;
            post.TemplateId = template?.Id;

            var aspect = template == null ? "4:5" : _images.AspectOf(template.Bytes);
            var templateRef = template == null ? null : new AiImageInput { Bytes = template.Bytes, ContentType = template.ContentType };
            // A template with a photo area: the model draws the photo alone and
            // the template goes on over it, so the photo always fills it.
            var framed = template != null && _images.HasPhotoArea(template.Bytes);
            var drawTemplate = framed ? null : template;
            var drawRef = framed ? null : templateRef;
            var scenePrompt = ImagePrompt(post, notes, template, aspect, market, decisions, brand, style, photoOnly: framed);

            // A note on a picture we still have without its logo edits that
            // picture; anything else draws a new one.
            byte[]? editFrom = null;
            if (job.Note != null && post.ImageKey != null && sameTemplate)
            {
                var current = await _repo.GetPostImageAsync(post.ImageKey.Value);
                // A picture drawn in the template before (not a bare photo)
                // is drawn anew instead, as a photo.
                if (!framed || current?.Prompt?.StartsWith(PhotoMark) == true) editFrom = current?.SourceBytes;
            }

            var candidates = new List<Candidate>();
            string? stopNote = null;
            var settings = await _repo.GetSettingsAsync();
            Candidate best;
            var drafted = editFrom == null;
            if (drafted)
            {
                // The studio method (2026-12-29): brief -> drafts -> pick ->
                // one change at a time -> the final render.
                var outcome = await DraftStudioAsync(run, post, notes, template, templateRef, brand, style, aspect, framed, drawTemplate, drawRef, scenePrompt, settings, candidates,
                    plan, market, decisions);
                if (outcome.Error != null) { Stop(run, AiRunStatus.Failed, outcome.Error); return; }
                best = outcome.Best!;
                stopNote = outcome.StopNote;
            }
            else
            {
                // The owner's note on the current picture: edit that picture
                // at full quality, check, and fix (one change at a time).
                await Step(run, "draw");
                var prompt = EditPrompt(scenePrompt, job.Note!, drawTemplate);
                var refs = Refs(editFrom, drawRef);
                for (var round = 0; ; round++)
                {
                    var drawn = await DrawLoggedAsync(prompt, refs, aspect, post.Id);
                    if (!drawn.Success)
                    {
                        if (candidates.Count == 0) { Stop(run, AiRunStatus.Failed, drawn.Error ?? "The image could not be made. Try again."); return; }
                        stopNote = drawn.Error;
                        break;
                    }
                    var c = NewCandidate(drawn.Bytes, prompt, framed, template, aspect);
                    candidates.Add(c);

                    await Step(run, $"check{round + 1}");
                    var fix = await CheckAsync(c, post, notes, template, templateRef, brand, style);
                    if (c.Pass || fix == null) break;
                    if (round >= MaxImageFixes) break;
                    if (await _repo.SpentSinceAsync(MonthStart) >= settings.MonthlyBudgetUsd) { stopNote = "budget"; break; }

                    await Step(run, $"fix{round + 1}");
                    prompt = FixPrompt(scenePrompt, fix, drawTemplate, framed);
                    refs = Refs(c.Raw, drawRef);
                }

                // A passing picture first, then the highest score, then the
                // later (more fixed) one.
                best = candidates
                    .Select((x, i) => (x, i))
                    .OrderByDescending(p => p.x.Pass)
                    .ThenByDescending(p => p.x.Checked ? p.x.Score : 0)
                    .ThenByDescending(p => p.i)
                    .First().x;
            }

            // No words and no logo of ours (2026-12-29, the owner's call): the
            // picture is what Joud made; a template with a photo area still
            // goes on over it.
            var finished = _images.Finish(best.Raw, false, aspect, framed ? template!.Bytes : null);
            if (!finished.Success) { Stop(run, AiRunStatus.Failed, finished.Error ?? "The picture couldn't be finished."); return; }
            // Every template carries the hospital's logo (the owner, 2026-12-29):
            // one without its own gets it at the top left, sized to the post.
            if (template is { HasLogo: false })
            {
                var stamped = _images.PlaceLogo(finished.Bytes, aspect);
                if (stamped.Success) finished.Bytes = stamped.Bytes;
            }

            var image = new AiPostImage
            {
                PostId = post.Id,
                Bytes = finished.Bytes,
                SourceBytes = best.Raw,
                ContentType = finished.ContentType,
                Prompt = Clip((framed ? PhotoMark : "") + best.Prompt, 4000),
            };
            await _repo.SavePostImageAsync(image);
            post.ImageKey = image.Key;
            post.UpdatedAt = AppClock.Now;
            await _repo.SaveChangesAsync();
            await _repo.AddEventAsync(new AiPostEvent
            {
                PostId = post.Id,
                Kind = AiPostEventKind.Image,
                Member = AiMember.Designer,
                Text = drafted ? DraftReport(candidates, best, job.Note != null, stopNote, plan, template) : StudioReport(candidates, best, job.Note != null, editFrom != null, stopNote),
            });
            run.IdeasCreated = candidates.Count;
            run.Status = AiRunStatus.Done;
        }

        private async Task<AiImageResult> DrawLoggedAsync(string prompt, IReadOnlyList<AiImageInput> refs, string aspect, int postId, bool draft = false)
        {
            var drawn = await _images.DrawAsync(prompt, refs, aspect, draft: draft);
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

        private Candidate NewCandidate(byte[] raw, string prompt, bool framed, AiTemplate? template, string aspect)
        {
            var c = new Candidate { Bytes = raw, Raw = raw, Prompt = prompt };
            if (framed)
            {
                var look = _images.Frame(raw, template!.Bytes, aspect);
                if (look.Success) c.Bytes = look.Bytes;
            }
            return c;
        }

        // Joud looks at the picture. Fills the candidate; answers the fix to
        // make, or null when there is nothing to fix (or the check couldn't run,
        // in which case the picture is kept as it is).
        private async Task<string?> CheckAsync(Candidate c, AiPost post, IReadOnlyList<string> notes, AiTemplate? template, AiImageInput? templateRef,
            AiTeamSettings brand, AiStyleGuide? style)
        {
            var images = new List<AiImageInput> { new() { Bytes = c.Bytes, ContentType = "image/jpeg" } };
            if (templateRef != null) images.Add(templateRef);

            var check = await Run(AiMember.Designer, "image-check", post.Id, AiTeamPrompts.ImageCheck, CheckBrief(post, notes, template, brand, style), AiTeamPrompts.ImageCheckSchema, 1500, "medium",
                images: images, smart: true);
            if (check.Error != null) return null;
            await _repo.AddUsageAsync(check.Usage!);
            return ReadCheck(c, check.Json!.Value);
        }

        // What Joud checks a picture against: the brief, the template, the
        // owner's notes, the brand and Reem's lessons.
        private static string CheckBrief(AiPost post, IReadOnlyList<string> notes, AiTemplate? template, AiTeamSettings brand, AiStyleGuide? style)
        {
            var text = new StringBuilder();
            text.AppendLine($"The post: {post.Title} ({post.Procedure}).");
            text.AppendLine($"The post's idea: {Clip(post.Idea, 1200)}");
            text.AppendLine(template == null
                ? "No template: the picture must contain no text and no logo."
                : $"Template \"{template.Name}\"" + (template.HasLogo ? " (it has the hospital logo; keep it)" : " (no logo in it; none may be added)") +
                  (string.IsNullOrWhiteSpace(template.Notes) ? "." : $". How to use it: {Clip(template.Notes, 600)}"));
            text.AppendLine(notes.Count == 0
                ? "The marketing lead's notes: none."
                : "The marketing lead's notes (the last matters most):\n" + string.Join("\n", notes.Select((n, i) => $"{i + 1}. {n}")));
            text.AppendLine("Brand: " + BrandEn(brand));
            if (StyleEn(style) is { Length: > 0 } styleLine) text.AppendLine(styleLine.Trim());
            return text.ToString();
        }

        // Fills the candidate from a check answer; returns the fix, or null.
        private static string? ReadCheck(Candidate c, JsonElement j)
        {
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

        private static IReadOnlyList<AiImageInput> Refs(byte[]? picture, AiImageInput? template)
        {
            var refs = new List<AiImageInput>();
            if (picture != null) refs.Add(new AiImageInput { Bytes = picture, ContentType = "image/jpeg" });
            if (template != null) refs.Add(template);
            return refs;
        }

        // Joud's fix: edit THIS picture (the first image), change only what she found.
        private static string FixPrompt(string scenePrompt, string fix, AiTemplate? template, bool framed = false) =>
            "EDIT the first attached image (the current version of this post picture). Keep its composition, people, light and everything that is right; " +
            "change ONLY this: " + fix + "\n" +
            (framed ? "The attached image is the bare photograph: the hospital's frame (logo, waves, contact bar) is laid over it afterwards. " +
                "Fix only the photograph and keep it full bleed, with no frame, border, white margin, text or logo; ignore anything about the frame itself.\n" : "") +
            (template == null ? "" : "The second attached image is the hospital's template: the result must still match it exactly (layout, frame, colours, logo, its text), not cropped.\n") +
            "For reference, the full brief of the picture:\n" + scenePrompt;

        // The owner's note on the current picture: edit it, don't start over.
        private static string EditPrompt(string scenePrompt, string note, AiTemplate? template) =>
            "EDIT the first attached image (the current post picture) according to the marketing lead's note below. " +
            "Change what the note asks for and keep everything else as it is; if the note asks for a different scene, redraw the scene " +
            "but keep the same style" + (template == null ? "" : " and the template (the second attached image) exactly") + ".\n" +
            "The note (may be in Arabic): " + note + "\n" +
            "For reference, the full brief of the picture:\n" + scenePrompt;

        // What Joud tells the thread: how many versions, what she fixed, what's left.
        private static string StudioReport(List<Candidate> all, Candidate best, bool fromNote, bool edited, string? stopNote)
        {
            var sb = new StringBuilder();
            sb.Append(fromNote
                ? (edited ? "عدّلتُ الصورة الحالية حسب ملاحظتك" : "رسمتُ صورة جديدة حسب ملاحظتك")
                : "جهّزتُ صورة المنشور");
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
