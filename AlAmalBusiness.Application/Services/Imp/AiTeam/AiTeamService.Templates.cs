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

            var prompt = TemplateCreatePrompt(brief) + "\n" + BrandEn(await _repo.GetSettingsAsync());
            // The logo goes in as a picture so the design matches its colours;
            // the server then puts the real logo on, so it is never redrawn.
            var made = await MakeTemplateImageAsync(prompt, [_images.Logo], addLogo: true);
            if (!made.Success) return AiTeamResult<AiTemplateResponse>.Fail(made.Error!);

            var template = new AiTemplate
            {
                Name = Clip(name, 100),
                Notes = Clip(brief, 1000),
                Bytes = made.Bytes,
                ContentType = made.ContentType,
                HasLogo = true,
                IsDefault = dto.IsDefault,
                Source = AiTemplateSource.Generated,
                Prompt = Clip(prompt, 4000),
                CreatedById = userId,
            };
            await _repo.AddTemplateAsync(template);
            return await TemplateResult(template.Id);
        }

        public async Task<AiTeamResult<AiTemplateResponse>> EnhanceTemplateAsync(int id, AiTemplateEnhanceDTO dto, string userId)
        {
            var source = await _repo.GetTemplateAsync(id);
            if (source == null) return AiTeamResult<AiTemplateResponse>.Missing();
            var note = dto.Note?.Trim();
            if (string.IsNullOrEmpty(note)) return AiTeamResult<AiTemplateResponse>.Fail("Tell Joud what to improve.");

            var prompt = TemplateEnhancePrompt(source, note, _images.AspectOf(source.Bytes)) + "\n" + BrandEn(await _repo.GetSettingsAsync());
            var refs = new List<AiImageInput> { new() { Bytes = source.Bytes, ContentType = source.ContentType } };
            // A template without the logo gets the real one added afterwards.
            var made = await MakeTemplateImageAsync(prompt, refs, addLogo: !source.HasLogo, aspect: _images.AspectOf(source.Bytes));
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

        private async Task<AiImageResult> MakeTemplateImageAsync(string prompt, IReadOnlyList<AiImageInput> refs, bool addLogo, string aspect = "4:5")
        {
            if (!_images.IsEnabled)
                return new AiImageResult { Error = "Joud can't make images yet: no Gemini API key is set (Gemini:ApiKey)." };
            var settings = await _repo.GetSettingsAsync();
            if (await _repo.SpentSinceAsync(MonthStart) >= settings.MonthlyBudgetUsd)
                return new AiImageResult { Error = $"This month's AI budget ({settings.MonthlyBudgetUsd:0.00} USD) is used up." };

            var result = await _images.GenerateAsync(prompt, refs, addLogo, aspect);
            await _repo.AddUsageAsync(new AiUsage
            {
                Member = AiMember.Designer,
                Model = result.Model,
                Task = "template",
                CostUsd = result.CostUsd,
                Failed = !result.Success,
            });
            if (!result.Success) result.Error ??= "Joud couldn't make the template. Try again.";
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

        // A new design. The logo is attached for its colours only; words are
        // left out (the post's words are the caption's job, and image models
        // misspell Arabic), and the bottom-left stays free for the real logo.
        private static string TemplateCreatePrompt(string brief) =>
            "Design a reusable social media post TEMPLATE, vertical 4:5 (1080x1350), for Al Amal Hospital, " +
            "a women's and maternity hospital in Amman, Jordan. The attached image is the hospital's logo: " +
            "take the brand colours from it, but do not draw the logo itself anywhere.\n" +
            "The template is a branded layout every post will reuse: one large photo area (fill it with a soft, " +
            "tasteful placeholder photo that suits a women's hospital, no recognisable faces), clean decorative brand " +
            "shapes or a frame, and calm empty bands where a headline would sit. Modern, elegant, premium, warm and caring; " +
            "lots of breathing room; not cluttered, not clip-art.\n" +
            "Rules: no words, letters or numbers anywhere. Leave the bottom-left corner empty (the logo is added there). " +
            "Nothing graphic, modest and appropriate for Jordan.\n" +
            $"The owner's description (follow it; it may be in Arabic): {brief}";

        private static string TemplateEnhancePrompt(AiTemplate source, string note, string aspect) =>
            "The attached image is a social media post template of Al Amal Hospital, a women's and maternity hospital " +
            $"in Amman, Jordan. Make an improved version of this same template, in the same shape ({aspect}); keep the whole design in frame.\n" +
            "Keep its idea, layout and brand colours unless the note below says otherwise, and make it look more " +
            "polished and professional.\n" +
            (source.HasLogo
                ? "Keep the hospital logo exactly as it is and where it is; do not redraw or change it.\n"
                : "Leave the bottom-left corner empty (the logo is added there afterwards).\n") +
            "Keep any text already in it exactly as written, or leave it out; add no new words. Nothing graphic.\n" +
            (string.IsNullOrWhiteSpace(source.Notes) ? "" : $"How the template is used: {source.Notes}\n") +
            $"The marketing lead's note (follow it exactly; it may be in Arabic): {note}";
    }
}
