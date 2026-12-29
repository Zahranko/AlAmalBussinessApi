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
    // جود's studio method (2026-12-29, the owner's recipe), for a new picture:
    //   1. brief  — the team's model turns the post's idea into a detailed
    //               photo brief plus DraftCount different takes;
    //   2. drafts — DraftCount quick pictures on the cheap image model
    //               (Gemini:DraftModel), drawn side by side;
    //   3. pick   — one vision call compares every draft with the brief
    //               (hands, faces, text, composition, template) and picks one;
    //   4. edit   — ONE change at a time on that draft (cheap model), checked
    //               after each, at most MaxImageFixes rounds; an edit that
    //               scores lower is dropped and the editing stops;
    //   5. render — the chosen draft re-rendered on the full-quality model
    //               (Gemini:ImageModel, 2K on Pro), checked once; kept unless
    //               clearly worse than the draft. Skipped when both models
    //               are the same.
    // About $0.30-0.40 a picture with Pro as the final model.
    public partial class AiTeamService
    {
        // The owner's budget call (2026-12-29): up to ~$0.40 a picture.
        private const int DraftCount = 4;
        private const int DraftEdits = 3;
        private const int PlanTemplates = 6;

        // Joud's plan for a picture: the brief, a take per draft, and (when
        // the owner left it to her) the template.
        private sealed class ImagePlan
        {
            public string Scene { get; set; } = string.Empty;
            public List<string> Takes { get; set; } = new();
            public int? TemplateId { get; set; }
            public (string Name, string Brief)? NewTemplate { get; set; }
            public string? TemplateWhy { get; set; }
            public bool Chose { get; set; }
            public bool MadeTemplate { get; set; }
            public string? TemplateNote { get; set; }
        }

        // One call with vision: she reads the post and its rules, looks at
        // the templates (when offered), and plans the picture. Null when the
        // call failed; the drafts then use the rules prompt alone.
        private async Task<ImagePlan?> PlanAsync(AiPost post, IReadOnlyList<string> notes, IReadOnlyList<string>? market, IReadOnlyList<string>? decisions,
            AiTeamSettings brand, AiStyleGuide? style, bool offerTemplates, string? request = null)
        {
            var text = new StringBuilder($"Drafts needed: {DraftCount}.\n");
            var images = new List<AiImageInput>();
            var offered = new List<int>();
            if (offerTemplates)
            {
                var rows = (await _repo.GetTemplatesAsync()).Where(r => r.IsActive)
                    .OrderByDescending(r => r.IsDefault).ThenByDescending(r => r.PostCount).ThenByDescending(r => r.CreatedAt)
                    .Take(PlanTemplates).ToList();
                foreach (var r in rows)
                {
                    var t = await _repo.GetTemplateAsync(r.Id);
                    if (t == null) continue;
                    var thumb = _images.Thumb(t.Bytes, 512);
                    if (!thumb.Success) continue;
                    images.Add(new AiImageInput { Bytes = thumb.Bytes, ContentType = thumb.ContentType });
                    offered.Add(t.Id);
                    text.AppendLine($"T{offered.Count}: \"{t.Name}\" ({_images.AspectOf(t.Bytes)}" +
                        (_images.HasPhotoArea(t.Bytes) ? ", a frame with an open photo area: your picture fills it" : ", a full design: your picture is drawn inside it") +
                        (t.IsDefault ? ", the default" : "") + ")" +
                        (string.IsNullOrWhiteSpace(t.Notes) ? "" : $": {Clip(t.Notes, 300)}"));
                }
                text.AppendLine(offered.Count == 0
                    ? "Templates offered: none exist yet (answer \"none\", or \"new\" to design one)."
                    : $"Templates offered: the {offered.Count} above, attached in that order; or \"none\", or \"new\".");
            }
            else text.AppendLine("Templates offered: none (the template, if any, is already chosen: answer \"keep\").");
            text.AppendLine("The picture request:");
            text.Append(request ?? ImagePrompt(post, notes, null, "4:5", market, decisions, brand, style));

            var call = await Run(AiMember.Designer, "image-plan", post.Id, AiTeamPrompts.ImagePlan, text.ToString(), AiTeamPrompts.ImagePlanSchema, 3000, "medium",
                images: images.Count > 0 ? images : null, smart: true);
            if (call.Error != null) return null;
            await _repo.AddUsageAsync(call.Usage!);
            var j = call.Json!.Value;
            var plan = new ImagePlan
            {
                Scene = Clip(Str(j, "scene"), 1500),
                Takes = Lines(j, "takes", DraftCount),
                TemplateWhy = Clip(Str(j, "templateWhy"), 300),
                Chose = offerTemplates,
            };
            var pick = Str(j, "template").Trim().ToLowerInvariant();
            if (offerTemplates && pick.StartsWith("t") && int.TryParse(pick[1..], out var n) && n >= 1 && n <= offered.Count)
                plan.TemplateId = offered[n - 1];
            else if (offerTemplates && pick == "new")
            {
                var name = Clip(Str(j, "newTemplateName"), 80);
                var brief = Clip(Str(j, "newTemplateBrief"), 1000);
                if (brief.Length > 0) plan.NewTemplate = (name.Length > 0 ? name : "قالب جود: " + Clip(post.Title, 60), brief);
            }
            return plan;
        }

        private sealed class StudioOutcome
        {
            public Candidate? Best { get; set; }
            public string? StopNote { get; set; }
            public string? Error { get; set; }
            public bool Rendered { get; set; }
        }

        private async Task<StudioOutcome> DraftStudioAsync(AiRun run, AiPost post, IReadOnlyList<string> notes, AiTemplate? template, AiImageInput? templateRef,
            AiTeamSettings brand, AiStyleGuide? style, string aspect, bool framed, AiTemplate? drawTemplate, AiImageInput? drawRef, string scenePrompt,
            AiTeamSettings settings, List<Candidate> candidates, ImagePlan? plan, IReadOnlyList<string>? market, IReadOnlyList<string>? decisions)
        {
            var outcome = new StudioOutcome();
            var overBudget = async () => await _repo.SpentSinceAsync(MonthStart) >= settings.MonthlyBudgetUsd;

            // 1. The plan (already made when Joud chose the template). Without
            // it the drafts still come from the rules prompt.
            if (plan == null)
            {
                await Step(run, "brief");
                plan = await PlanAsync(post, notes, market, decisions, brand, style, offerTemplates: false, request: scenePrompt);
            }
            var prompts = Enumerable.Repeat(scenePrompt, DraftCount).ToList();
            if (plan != null && plan.Scene.Length > 0)
                prompts = Enumerable.Range(0, DraftCount)
                    .Select(i => DraftPrompt(scenePrompt, plan.Scene, i < plan.Takes.Count ? plan.Takes[i] : null))
                    .ToList();

            // 2. The drafts, side by side; usage logged after, one at a time.
            await Step(run, "drafts");
            var refs = Refs(null, drawRef);
            var drawn = await Task.WhenAll(prompts.Select(p => _images.DrawAsync(p, refs, aspect, draft: true)));
            string? lastError = null;
            for (var i = 0; i < drawn.Length; i++)
            {
                await LogDrawAsync(drawn[i], post.Id);
                if (drawn[i].Success) candidates.Add(NewCandidate(drawn[i].Bytes, prompts[i], framed, template, aspect));
                else lastError = drawn[i].Error;
            }
            if (candidates.Count == 0) { outcome.Error = lastError ?? "The image could not be made. Try again."; return outcome; }
            var drafts = candidates.ToList();

            // 3. Pick the best draft (one look at all of them).
            await Step(run, "pick");
            var (best, fix) = await PickAsync(drafts, post, notes, template, templateRef, brand, style);

            // 4. One change at a time.
            for (var round = 0; round < DraftEdits && !best.Pass && fix != null; round++)
            {
                if (await overBudget()) { outcome.StopNote = "budget"; break; }
                await Step(run, $"edit{round + 1}");
                var prompt = FixPrompt(best.Prompt, fix, drawTemplate, framed);
                var edited = await DrawLoggedAsync(prompt, Refs(best.Raw, drawRef), aspect, post.Id, draft: true);
                if (!edited.Success) { outcome.StopNote = edited.Error; break; }
                var c = NewCandidate(edited.Bytes, best.Prompt, framed, template, aspect);
                c.Edit = fix;
                candidates.Add(c);
                await Step(run, $"check{round + 2}");
                var next = await CheckAsync(c, post, notes, template, templateRef, brand, style);
                // An edit that made it worse is dropped, and so is the rest.
                if (c.Checked && best.Checked && c.Score < best.Score && !c.Pass) { c.Dropped = true; break; }
                best = c;
                fix = next;
            }

            // 5. The final render on the full-quality model.
            if (_images.HasDraftModel && !await overBudget())
            {
                await Step(run, "render");
                var rendered = await DrawLoggedAsync(RenderPrompt(best.Prompt, drawTemplate, framed), Refs(best.Raw, drawRef), aspect, post.Id);
                if (rendered.Success)
                {
                    var final = NewCandidate(rendered.Bytes, best.Prompt, framed, template, aspect);
                    final.Final = true;
                    candidates.Add(final);
                    await Step(run, "final");
                    await CheckAsync(final, post, notes, template, templateRef, brand, style);
                    // The render is kept unless it came out clearly worse.
                    if (!final.Checked || !best.Checked || final.Pass || final.Score >= best.Score - 1)
                    {
                        best = final;
                        outcome.Rendered = true;
                    }
                    else final.Dropped = true;
                }
                else outcome.StopNote ??= rendered.Error;
            }

            outcome.Best = best;
            return outcome;
        }

        // Joud compares the drafts with the brief. Fills each draft's score
        // and problems, and the chosen one's verdict; answers it and its fix.
        private async Task<(Candidate Best, string? Fix)> PickAsync(List<Candidate> drafts, AiPost post, IReadOnlyList<string> notes, AiTemplate? template,
            AiImageInput? templateRef, AiTeamSettings brand, AiStyleGuide? style)
        {
            if (drafts.Count == 1)
                return (drafts[0], await CheckAsync(drafts[0], post, notes, template, templateRef, brand, style));

            var images = drafts.Select(d => new AiImageInput { Bytes = d.Bytes, ContentType = "image/jpeg" }).ToList();
            if (templateRef != null) images.Add(templateRef);
            var text = $"{drafts.Count} drafts are attached (draft 1 first)" + (templateRef != null ? ", then the template as the last image" : "") + ".\n" +
                CheckBrief(post, notes, template, brand, style);
            var pick = await Run(AiMember.Designer, "image-pick", post.Id, AiTeamPrompts.ImagePick, text, AiTeamPrompts.ImagePickSchema, 2500, "medium",
                images: images, smart: true);
            // Couldn't compare: the first draft, checked on its own.
            if (pick.Error != null)
                return (drafts[0], await CheckAsync(drafts[0], post, notes, template, templateRef, brand, style));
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

        private static string DraftPrompt(string scenePrompt, string scene, string? take) =>
            scenePrompt +
            "\nThe art director's detailed brief for this picture (follow it; the template, the rules and the marketing lead's corrections above always win):\n" +
            scene +
            (string.IsNullOrWhiteSpace(take) ? "" : "\nThis draft's own take (its composition): " + take);

        // The final render: the chosen draft, same picture, full quality.
        private static string RenderPrompt(string scenePrompt, AiTemplate? template, bool framed) =>
            "Re-render the first attached image (the approved draft of this post picture) as the final, high-quality version, in the same style. " +
            "Keep EXACTLY the same idea, composition, framing, people, poses, objects, colours and light; change nothing about what is in it. " +
            "Only raise the quality: sharp clean detail, correct hands and fingers, natural faces and eyes, no artefacts. " +
            "Add nothing and remove nothing; no text, letters or logo.\n" +
            (framed ? "It is the bare picture (the hospital's frame is laid over it afterwards): keep it full bleed, with no frame, border, margin, text or logo.\n" : "") +
            (template == null ? "" : "The second attached image is the hospital's template: the result must still match it exactly (layout, frame, colours, logo, its text), not cropped.\n") +
            "For reference, the full brief of the picture:\n" + scenePrompt;

        // What Joud tells the thread after the studio method.
        private static string DraftReport(List<Candidate> all, Candidate best, bool fromNote, string? stopNote, ImagePlan? plan, AiTemplate? template)
        {
            var drafts = all.Count(c => c.Edit == null && !c.Final);
            var edits = all.Count(c => c.Edit != null && !c.Dropped);
            var sb = new StringBuilder();
            sb.Append(fromNote ? "رسمتُ صورة جديدة حسب ملاحظتك: " : "جهّزتُ صورة المنشور: ");
            sb.Append(drafts > 1 ? $"رسمتُ {drafts} مسودات وقارنتُها بالمطلوب واخترتُ أفضلها" : "رسمتُ مسودة وراجعتُها");
            if (edits > 0) sb.Append(edits == 1 ? "، ثم عدّلتُها تعديلًا واحدًا" : $"، ثم عدّلتُها {edits} مرات، تعديلًا واحدًا في كل مرة");
            if (best.Final) sb.Append("، ثم رسمتُها بالجودة الكاملة");
            sb.Append(".");
            if (plan?.Chose == true)
            {
                sb.Append('\n').Append(plan.MadeTemplate && template != null ? $"صمّمتُ لها قالبًا جديدًا «{template.Name}» وأضفتُه إلى القوالب"
                    : template != null ? $"اخترتُ لها قالب «{template.Name}»"
                    : "رأيتُ أنها أقوى بلا قالب");
                if (!string.IsNullOrWhiteSpace(plan.TemplateWhy)) sb.Append(": ").Append(plan.TemplateWhy.TrimEnd('.', '،'));
                sb.Append('.');
                if (plan.TemplateNote != null) sb.Append(" (لم أستطع تصميم القالب الجديد، فرسمتُها بلا قالب.)");
            }
            var changes = all.Where(c => c.Edit != null && !c.Dropped).Select(c => c.Edit!).ToList();
            var picked = all.FirstOrDefault(c => c.Picked);
            var fixedOnes = picked == null ? new List<string>() : picked.Problems.Except(best.Problems).Take(3).ToList();
            if (changes.Count > 0 && fixedOnes.Count > 0) sb.Append("\nما صحّحتُه: " + string.Join("؛ ", fixedOnes));
            if (all.Any(c => c.Edit != null && c.Dropped)) sb.Append("\nجرّبتُ تعديلًا لكنه جعلها أسوأ، فتركتُه.");
            if (all.Any(c => c.Final && c.Dropped)) sb.Append("\nالنسخة النهائية خرجت أسوأ من المسودة، فأبقيتُ المسودة.");
            if (!best.Checked) sb.Append("\nلم أستطع مراجعتها هذه المرة، انظر إليها جيدًا.");
            else if (!best.Pass && best.Problems.Count > 0) sb.Append("\nما زال غير مثالي: " + string.Join("؛ ", best.Problems.Take(3)) + ". اكتب لي ملاحظة لأعدّلها.");
            else if (!string.IsNullOrEmpty(best.Message)) sb.Append("\n" + best.Message);
            if (stopNote == "budget") sb.Append("\nتوقفتُ قبل الانتهاء لأن ميزانية الشهر انتهت.");
            return sb.ToString();
        }
    }
}
