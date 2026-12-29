using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.IRepositories.AiTeam;
using AlAmalBusiness.Domain.Models.AiTeam;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.AiTeam
{
    // Post templates (added 2026-12-26): finished-post designs جود's pictures
    // follow. The owner uploads one, or asks جود to design one from a
    // description, or to improve one (a new template; the original stays).
    // A post's picture is then made with the template as a reference image
    // (MakeImageAsync). Designing and improving are image calls: they go
    // through the same monthly budget and are logged as Task "template".
    public partial class AiTeamService
    {
        // Decoded upload limit; the console sends ~300 KB after shrinking.
        private const int TemplateMaxBytes = 3 * 1024 * 1024;

        public async Task<List<AiTemplateResponse>> GetTemplatesAsync() =>
            (await _repo.GetTemplatesAsync()).Select(ToTemplate).ToList();

        public async Task<(byte[] Bytes, string ContentType)?> GetTemplateImageAsync(int id)
        {
            var t = await _repo.GetTemplateAsync(id);
            return t == null ? null : (t.Bytes, t.ContentType);
        }

        public async Task<AiTeamResult<AiTemplateResponse>> UploadTemplateAsync(AiTemplateUploadDTO dto, string userId)
        {
            var name = dto.Name?.Trim();
            if (string.IsNullOrEmpty(name)) return AiTeamResult<AiTemplateResponse>.Fail("Give the template a name.");

            var data = dto.ImageBase64?.Trim() ?? "";
            var comma = data.IndexOf(',');
            if (data.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0) data = data[(comma + 1)..];
            byte[] bytes;
            try { bytes = Convert.FromBase64String(data); }
            catch (FormatException) { return AiTeamResult<AiTemplateResponse>.Fail("The picture didn't arrive whole. Pick the file again."); }
            if (bytes.Length == 0) return AiTeamResult<AiTemplateResponse>.Fail("Pick a picture for the template.");
            if (bytes.Length > TemplateMaxBytes) return AiTeamResult<AiTemplateResponse>.Fail("The picture is too large (3 MB at most).");

            var prepared = _images.Prepare(bytes);
            if (!prepared.Success) return AiTeamResult<AiTemplateResponse>.Fail(prepared.Error ?? "That file isn't a picture the server can read.");

            var template = new AiTemplate
            {
                Name = Clip(name, 100),
                Notes = Blank(dto.Notes, 1000),
                Bytes = prepared.Bytes,
                ContentType = prepared.ContentType,
                HasLogo = dto.HasLogo,
                IsDefault = dto.IsDefault,
                Source = AiTemplateSource.Uploaded,
                CreatedById = userId,
            };
            await _repo.AddTemplateAsync(template);
            return await TemplateResult(template.Id);
        }

        public async Task<AiTeamResult<AiTemplateResponse>> CreateTemplateAsync(AiTemplateCreateDTO dto, string userId)
        {
            var name = dto.Name?.Trim();
            var brief = dto.Brief?.Trim();
            if (string.IsNullOrEmpty(name)) return AiTeamResult<AiTemplateResponse>.Fail("Give the template a name.");
            if (string.IsNullOrEmpty(brief)) return AiTeamResult<AiTemplateResponse>.Fail("Tell Joud what the template should look like.");

            var made = await DesignTemplateAsync(name, brief, dto.IsDefault, userId);
            if (made.Template == null) return AiTeamResult<AiTemplateResponse>.Fail(made.Error!);
            return await TemplateResult(made.Template.Id);
        }

        // Joud designs a template and it joins the library (also from her
        // studio, when no template fits a post: userId null).
        private async Task<(AiTemplate? Template, string? Error)> DesignTemplateAsync(string name, string brief, bool isDefault, string? userId)
        {
            // The hospital's own templates go in as the house style, the logo
            // for its colours; the server then puts the real logo on, top
            // left, so it is never redrawn.
            var house = await HouseTemplatesAsync(null);
            var posts = _images.HouseExamples;
            var prompt = TemplateCreatePrompt(brief, house.Count, posts.Count) + "\n" + BrandEn(await _repo.GetSettingsAsync());
            var refs = new List<AiImageInput> { _images.Logo };
            refs.AddRange(house);
            refs.AddRange(posts);
            var made = await MakeTemplateImageAsync(prompt, refs);
            if (!made.Success) return (null, made.Error);

            var template = new AiTemplate
            {
                Name = Clip(name, 100),
                Notes = Clip(brief, 1000),
                Bytes = made.Bytes,
                ContentType = made.ContentType,
                HasLogo = true,
                IsDefault = isDefault,
                Source = AiTemplateSource.Generated,
                Prompt = Clip(prompt, 4000),
                CreatedById = userId,
            };
            await _repo.AddTemplateAsync(template);
            return (template, null);
        }

        public async Task<AiTeamResult<AiTemplateResponse>> EnhanceTemplateAsync(int id, AiTemplateEnhanceDTO dto, string userId)
        {
            var source = await _repo.GetTemplateAsync(id);
            if (source == null) return AiTeamResult<AiTemplateResponse>.Missing();
            var note = dto.Note?.Trim();
            if (string.IsNullOrEmpty(note)) return AiTeamResult<AiTemplateResponse>.Fail("Tell Joud what to improve.");

            var prompt = TemplateEnhancePrompt(source, note, _images.AspectOf(source.Bytes)) + "\n" + BrandEn(await _repo.GetSettingsAsync());
            var refs = new List<AiImageInput> { new() { Bytes = source.Bytes, ContentType = source.ContentType }, _images.Logo };
            refs.AddRange(_images.HouseExamples);
            // The real logo goes on afterwards, top left, whatever the source had.
            var made = await MakeTemplateImageAsync(prompt, refs, _images.AspectOf(source.Bytes));
            if (!made.Success) return AiTeamResult<AiTemplateResponse>.Fail(made.Error!);

            var template = new AiTemplate
            {
                Name = Clip($"{source.Name} (محسّن)", 100),
                Notes = source.Notes,
                Bytes = made.Bytes,
                ContentType = made.ContentType,
                HasLogo = true,
                Source = AiTemplateSource.Enhanced,
                ParentId = source.Id,
                Prompt = Clip(prompt, 4000),
                CreatedById = userId,
            };
            await _repo.AddTemplateAsync(template);
            return await TemplateResult(template.Id);
        }

        public async Task<AiTeamResult<AiTemplateResponse>> UpdateTemplateAsync(int id, AiTemplateUpdateDTO dto)
        {
            var t = await _repo.GetTemplateAsync(id);
            if (t == null) return AiTeamResult<AiTemplateResponse>.Missing();
            if (dto.Name != null)
            {
                var name = dto.Name.Trim();
                if (name.Length == 0) return AiTeamResult<AiTemplateResponse>.Fail("Give the template a name.");
                t.Name = Clip(name, 100);
            }
            if (dto.Notes != null) t.Notes = Blank(dto.Notes, 1000);
            if (dto.HasLogo != null) t.HasLogo = dto.HasLogo.Value;
            if (dto.IsActive != null) t.IsActive = dto.IsActive.Value;
            if (dto.IsDefault != null) t.IsDefault = dto.IsDefault.Value;
            // A retired template can't be the default.
            if (!t.IsActive) t.IsDefault = false;
            await _repo.SaveChangesAsync();
            if (t.IsDefault) await _repo.ClearDefaultTemplateAsync(t.Id);
            return await TemplateResult(t.Id);
        }

        public async Task<AiTeamResult<bool>> DeleteTemplateAsync(int id)
        {
            var t = await _repo.GetTemplateAsync(id);
            if (t == null) return AiTeamResult<bool>.Missing();
            // Posts that used it keep their picture; their TemplateId goes null.
            await _repo.DeleteTemplateAsync(t);
            return AiTeamResult<bool>.Ok(true);
        }

        // Up to two of the hospital's own (uploaded) templates, the default
        // first: the house style a new design follows.
        private async Task<List<AiImageInput>> HouseTemplatesAsync(int? except)
        {
            var rows = (await _repo.GetTemplatesAsync())
                .Where(r => r.IsActive && r.Source == AiTemplateSource.Uploaded && r.Id != except)
                .OrderByDescending(r => r.IsDefault).ThenByDescending(r => r.PostCount).ThenByDescending(r => r.CreatedAt)
                .Take(2)
                .ToList();
            var refs = new List<AiImageInput>();
            foreach (var r in rows)
            {
                var t = await _repo.GetTemplateAsync(r.Id);
                if (t != null) refs.Add(new AiImageInput { Bytes = t.Bytes, ContentType = t.ContentType });
            }
            return refs;
        }

        private async Task<AiImageResult> MakeTemplateImageAsync(string prompt, IReadOnlyList<AiImageInput> refs, string aspect = "4:5")
        {
            if (!_images.IsEnabled)
                return new AiImageResult { Error = "Joud can't make images yet: no Gemini API key is set (Gemini:ApiKey)." };
            var settings = await _repo.GetSettingsAsync();
            if (await _repo.SpentSinceAsync(MonthStart) >= settings.MonthlyBudgetUsd)
                return new AiImageResult { Error = $"This month's AI budget ({settings.MonthlyBudgetUsd:0.00} USD) is used up." };

            var drawn = await _images.DrawAsync(prompt, refs, aspect);
            await _repo.AddUsageAsync(new AiUsage
            {
                Member = AiMember.Designer,
                Model = drawn.Model,
                Task = "template",
                CostUsd = drawn.CostUsd,
                Failed = !drawn.Success,
            });
            if (!drawn.Success) { drawn.Error ??= "Joud couldn't make the template. Try again."; return drawn; }
            var result = _images.PlaceLogo(drawn.Bytes, aspect);
            result.CostUsd = drawn.CostUsd;
            return result;
        }

        private async Task<AiTeamResult<AiTemplateResponse>> TemplateResult(int id)
        {
            var row = (await _repo.GetTemplatesAsync()).FirstOrDefault(r => r.Id == id);
            return row == null ? AiTeamResult<AiTemplateResponse>.Missing() : AiTeamResult<AiTemplateResponse>.Ok(ToTemplate(row));
        }

        private static AiTemplateResponse ToTemplate(AiTemplateRow r) => new()
        {
            Id = r.Id,
            Name = r.Name,
            Notes = r.Notes,
            Key = r.Key,
            HasLogo = r.HasLogo,
            IsDefault = r.IsDefault,
            IsActive = r.IsActive,
            Source = r.Source,
            ParentId = r.ParentId,
            CreatedByName = r.CreatedByName,
            CreatedAt = r.CreatedAt,
            PostCount = r.PostCount,
        };

        private static string? Blank(string? value, int max)
        {
            var v = value?.Trim();
            return string.IsNullOrEmpty(v) ? null : Clip(v, max);
        }

        // What every template must leave for the server: the photo area
        // plain white (the post's photo is laid in there, full bleed), the
        // top-left corner free for the real logo, and no words drawn.
        private const string TemplateRules =
            "Rules: do NOT draw the logo or any version of it; leave the top-left corner (about the top 18% of the height and the left 40% of the width) " +
            "plain white for the real logo, which is put there afterwards. The photo area must be left PLAIN FLAT WHITE (#FFFFFF), with no placeholder " +
            "photo, pattern, texture or gradient inside it: each post's photograph is placed into it later, full bleed. " +
            "No words, letters or numbers anywhere (no fake phone numbers or addresses). Nothing graphic; modest and appropriate for Jordan.\n";

        // A new design: the hospital's look (its own templates, if there are
        // any) with the owner's description.
        private static string TemplateCreatePrompt(string brief, int houseCount, int postCount) =>
            "Design a reusable social media post TEMPLATE, vertical 4:5 (1080x1350), for Al Amal Hospital, " +
            "a women's and maternity hospital in Amman, Jordan. The first attached image is the hospital's logo: " +
            "take the brand colours from it.\n" +
            HouseColours + "\n" +
            (houseCount == 0 ? "" :
                $"The other attached image{(houseCount > 1 ? "s are" : " is")} the hospital's own post template{(houseCount > 1 ? "s" : "")}: that is the house style. " +
                "Make the new template clearly part of the same family (the same kind of flowing brand shapes, colours, finish and quality), " +
                "a fresh variation following the description below, not a copy.\n") +
            (postCount == 0 ? "" :
                $"The last {postCount} attached images are the hospital's own past posts: study their colours, glow, shapes and finish " +
                "and make the template feel like them. Their words, logo, badge and photos are not to be copied; the template has none.\n") +
            "The template is the frame every post will reuse: one large photo area, elegant brand shapes (for example flowing waves or " +
            "curved bands in the brand colours along one edge), and a calm band along the bottom where contact details can go. " +
            "Modern, premium, warm and caring; clean, crisp vector-like shapes with smooth edges; lots of breathing room; not cluttered, not clip-art.\n" +
            TemplateRules +
            $"The owner's description (follow it; it may be in Arabic): {brief}";

        private static string TemplateEnhancePrompt(AiTemplate source, string note, string aspect) =>
            "The first attached image is a social media post template of Al Amal Hospital, a women's and maternity hospital " +
            $"in Amman, Jordan. Make an improved version of this same template, in the same shape ({aspect}); keep the whole design in frame. " +
            "The second attached image is the hospital's logo, for its colours; any after it are the hospital's own past posts, " +
            "for the house colours and finish only (copy none of their words, logo or photos).\n" +
            HouseColours + "\n" +
            "Keep its idea, layout and brand shapes unless the note below says otherwise, and make it look more polished and professional.\n" +
            "If it has a logo, leave it out of the new version (its place stays plain white); if it has a photo, replace it with plain white. " +
            "Keep any text already in it exactly as written, or leave it out; add no new words.\n" +
            TemplateRules +
            (string.IsNullOrWhiteSpace(source.Notes) ? "" : $"How the template is used: {source.Notes}\n") +
            $"The marketing lead's note (follow it exactly; it may be in Arabic): {note}";
    }
}
