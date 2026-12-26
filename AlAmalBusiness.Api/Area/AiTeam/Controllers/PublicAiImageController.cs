using AlAmalBusiness.Application.Services.Interface.AiTeam;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AlAmalBusiness.Api.Area.AiTeam.Controllers
{
    // The AI team's post images, anonymous because Meta downloads them from
    // this link when publishing (and the console shows them through it). The
    // key is a random GUID, one per image: nothing here lists or guesses
    // images, and an image is only ever a post that is about to go public.
    // Its own controller so [AllowAnonymous] can't spread to the team's
    // Admin-only endpoints.
    [ApiController]
    [AllowAnonymous]
    [Route("api/public/ai-images")]
    public class PublicAiImageController : ControllerBase
    {
        private readonly IAiTeamService _team;

        public PublicAiImageController(IAiTeamService team)
        {
            _team = team;
        }

        // GET api/public/ai-images/{key}.jpg
        [HttpGet("{key:guid}.jpg")]
        [HttpGet("{key:guid}")]
        public async Task<IActionResult> Get(Guid key)
        {
            var image = await _team.GetImageAsync(key);
            if (image == null) return NotFound();
            // An image never changes under its key (a new image gets a new key).
            Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return File(image.Value.Bytes, image.Value.ContentType);
        }
    }
}
