using AlAmalBusiness.Api.PostTemplates;
using AlAmalBusiness.Application.Services.Interface.PostTemplates;
using AlAmalBusiness.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.ComponentModel.DataAnnotations;

namespace AlAmalBusiness.Api.Area.AiTeam.Controllers
{
    // The owner's side of the HTML post templates (2026-12-29): preview,
    // approve, start a new draft version, delete. The same store and
    // renderer as the MCP server (which can only make and change drafts).
    // Answers { message } with 400 for a broken rule, 404 for an unknown
    // template or version.
    [ApiController]
    [Route("api/AiTeam/post-templates")]
    [EnableRateLimiting("PerUserLimit")]
    [Authorize(Roles = nameof(AppRoles.Admin))]
    public class PostTemplatesController : ControllerBase
    {
        private readonly IPostTemplateStore _store;
        private readonly PostTemplatePreviewer _previewer;

        public PostTemplatesController(IPostTemplateStore store, PostTemplatePreviewer previewer)
        {
            _store = store;
            _previewer = previewer;
        }

        public sealed class PreviewRequest
        {
            // Every slot filled to its letter limit (the worst case).
            public bool Longest { get; set; }
        }

        public sealed class PreviewResponse
        {
            public PostTemplateSummary? Template { get; set; }
            public bool Success { get; set; }
            public List<string> Problems { get; set; } = new();
            public List<PostSlotLayout> Layout { get; set; } = new();
            public string? PngBase64 { get; set; }
        }

        // A new draft version from this one, with what changed (null = keep).
        public sealed class NewVersionRequest
        {
            [MaxLength(200_000)] public string? Html { get; set; }
            [MaxLength(20_000)] public string? ConfigJson { get; set; }
        }

        [HttpGet]
        public async Task<ActionResult<List<PostTemplateSummary>>> List() => Ok(await _store.ListAsync());

        [HttpGet("{key}/{version:int}")]
        public async Task<IActionResult> Get(string key, int version)
        {
            var t = await _store.GetAsync(key, version);
            return t == null ? NotFound() : Ok(new { t.Summary, t.Html, t.ConfigJson });
        }

        // The saved preview.png (the default sample).
        [HttpGet("{key}/{version:int}/preview.png")]
        public async Task<IActionResult> PreviewImage(string key, int version)
        {
            var png = await _store.GetPreviewAsync(key, version);
            return png == null ? NotFound() : File(png, "image/png");
        }

        // Renders now; the default sample also becomes the saved preview.
        [HttpPost("{key}/{version:int}/preview")]
        public async Task<IActionResult> Preview(string key, int version, PreviewRequest? body, CancellationToken ct)
        {
            var p = await _previewer.RenderAsync(key, version, body?.Longest ?? false, ct: ct);
            if (p.NotFound) return NotFound();
            if (p.Render == null) return BadRequest(new { message = p.Error });
            return Ok(ToResponse(p));
        }

        // Only a version that renders cleanly with the sample words AND with
        // every slot at its limit may be approved; approved = locked.
        [HttpPost("{key}/{version:int}/approve")]
        public async Task<IActionResult> Approve(string key, int version, CancellationToken ct)
        {
            var t = await _store.GetAsync(key, version);
            if (t == null) return NotFound();
            foreach (var longest in new[] { false, true })
            {
                var p = await _previewer.RenderAsync(key, version, longest, ct: ct);
                if (p.Render is not { Success: true })
                    return BadRequest(new
                    {
                        message = (longest ? "With the longest allowed words: " : "With the sample words: ") +
                            string.Join(" ", p.Render?.Problems ?? [p.Error ?? "it doesn't render."]),
                    });
            }
            var r = await _store.ApproveAsync(key, version);
            if (r.NotFound) return NotFound();
            if (!r.Success) return BadRequest(new { message = r.Error });
            return Ok((await _store.GetAsync(key, version))?.Summary);
        }

        [HttpPost("{key}/{version:int}/new-version")]
        public async Task<IActionResult> NewVersion(string key, int version, NewVersionRequest? body)
        {
            var r = await _store.UpdateAsync(key, version, body?.Html, body?.ConfigJson, newVersion: true);
            if (r.NotFound) return NotFound();
            if (!r.Success) return BadRequest(new { message = r.Error });
            return Ok((await _store.GetAsync(r.Template!.Key, r.Template.Version))?.Summary);
        }

        // Pictures already made from it keep their image; only remakes need a template.
        [HttpDelete("{key}/{version:int}")]
        public async Task<IActionResult> Delete(string key, int version)
        {
            var r = await _store.DeleteAsync(key, version);
            if (r.NotFound) return NotFound();
            if (!r.Success) return BadRequest(new { message = r.Error });
            return NoContent();
        }

        private static PreviewResponse ToResponse(PostTemplatePreviewer.Preview p) => new()
        {
            Template = p.Template,
            Success = p.Render!.Success,
            Problems = p.Render.Problems,
            Layout = p.Render.Layout,
            PngBase64 = p.Render.Png.Length == 0 ? null : Convert.ToBase64String(p.Render.Png),
        };
    }
}
