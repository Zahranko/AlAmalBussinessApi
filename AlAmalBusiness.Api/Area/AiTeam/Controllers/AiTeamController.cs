using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace AlAmalBusiness.Api.Area.AiTeam.Controllers
{
    // The AI social-media team (added 2026-12-15). Admin only: the owner is
    // the one who approves posts, and every action that calls a model spends
    // the shared monthly budget.
    //
    // Answers: the object on success, { message } with 400 for a broken rule
    // or a model failure, 404 for an unknown post, 503 when no API key is set.
    [ApiController]
    [Route("api/[controller]")]
    [EnableRateLimiting("PerUserLimit")]
    [Authorize(Roles = nameof(AppRoles.Admin))]
    public class AiTeamController : ControllerBase
    {
        private readonly IAiTeamService _team;

        public AiTeamController(IAiTeamService team)
        {
            _team = team;
        }

        private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

        // Members, budget, the chatbot's lead counts, post counts, the latest
        // analysis and the last calls.
        [HttpGet("overview")]
        public async Task<ActionResult<AiTeamOverviewResponse>> Overview() => Ok(await _team.GetOverviewAsync());

        [HttpGet("settings")]
        public async Task<ActionResult<AiTeamSettingsDTO>> GetSettings() => Ok(await _team.GetSettingsAsync());

        [HttpPut("settings")]
        public async Task<IActionResult> SaveSettings(AiTeamSettingsDTO dto) => Answer(await _team.SaveSettingsAsync(dto));

        [HttpGet("posts")]
        public async Task<ActionResult<List<AiPostListItem>>> ListPosts([FromQuery] AiPostStatus? status) =>
            Ok(await _team.ListPostsAsync(status));

        [HttpGet("posts/{id:int}")]
        public async Task<IActionResult> GetPost(int id)
        {
            var post = await _team.GetPostAsync(id);
            return post == null ? NotFound() : Ok(post);
        }

        // The calls below wait on the model (a few seconds each). They are
        // not cancelled when the browser goes away: the call is paid for
        // either way, so its result is kept.

        [HttpPost("posts")]
        public async Task<IActionResult> NewIdea(AiNewIdeaDTO dto) => Answer(await _team.NewIdeaAsync(dto, UserId));

        [HttpPost("posts/{id:int}/manager-review")]
        public async Task<IActionResult> ManagerReview(int id) => Answer(await _team.ManagerReviewAsync(id));

        [HttpPost("posts/{id:int}/revise")]
        public async Task<IActionResult> Revise(int id) => Answer(await _team.ReviseAsync(id));

        [HttpPost("posts/{id:int}/decision")]
        public async Task<IActionResult> Decide(int id, AiOwnerDecisionDTO dto) => Answer(await _team.OwnerDecisionAsync(id, dto, UserId));

        [HttpPost("posts/{id:int}/produce")]
        public async Task<IActionResult> Produce(int id) => Answer(await _team.ProduceAsync(id));

        // جود makes (or remakes) a Ready post's picture (Gemini, ~10-20 s).
        // Optional body { note }: what the owner wants changed.
        [HttpPost("posts/{id:int}/image")]
        public async Task<IActionResult> MakeImage(int id, [FromBody] AiImageRequestDTO? dto) =>
            Answer(await _team.MakeImageAsync(id, dto?.Note, UserId, dto?.TemplateId));

        // The owner changes the words on the picture (no new picture, free).
        [HttpPost("posts/{id:int}/image-text")]
        public async Task<IActionResult> ImageText(int id, [FromBody] AiImageTextDTO dto) =>
            Answer(await _team.SetImageTextAsync(id, dto, UserId));

        // ---------- post templates ----------

        [HttpGet("templates")]
        public async Task<ActionResult<List<AiTemplateResponse>>> Templates() => Ok(await _team.GetTemplatesAsync());

        // The template's picture (Admin only, through the console's proxy).
        [HttpGet("templates/{id:int}/image")]
        public async Task<IActionResult> TemplateImage(int id)
        {
            var image = await _team.GetTemplateImageAsync(id);
            return image == null ? NotFound() : File(image.Value.Bytes, image.Value.ContentType);
        }

        // { name, notes?, imageBase64, hasLogo, isDefault }: the owner's design.
        [HttpPost("templates")]
        public async Task<IActionResult> UploadTemplate(AiTemplateUploadDTO dto) => Answer(await _team.UploadTemplateAsync(dto, UserId));

        // { name, brief, isDefault }: جود designs one (Gemini, ~20-40 s).
        [HttpPost("templates/create")]
        public async Task<IActionResult> CreateTemplate(AiTemplateCreateDTO dto) => Answer(await _team.CreateTemplateAsync(dto, UserId));

        // { note }: جود's improved copy, saved as a new template.
        [HttpPost("templates/{id:int}/enhance")]
        public async Task<IActionResult> EnhanceTemplate(int id, AiTemplateEnhanceDTO dto) => Answer(await _team.EnhanceTemplateAsync(id, dto, UserId));

        [HttpPut("templates/{id:int}")]
        public async Task<IActionResult> UpdateTemplate(int id, AiTemplateUpdateDTO dto) => Answer(await _team.UpdateTemplateAsync(id, dto));

        [HttpDelete("templates/{id:int}")]
        public async Task<IActionResult> DeleteTemplate(int id) => Answer(await _team.DeleteTemplateAsync(id));

        // { target: Instagram|Facebook|Both, publishAt?: Jordan time }. No time
        // (or a past one) posts it now, during this request (~10-30 s).
        [HttpPost("posts/{id:int}/publish")]
        public async Task<IActionResult> Publish(int id, AiPublishDTO dto) => Answer(await _team.PublishAsync(id, dto, UserId));

        [HttpPost("posts/{id:int}/unschedule")]
        public async Task<IActionResult> Unschedule(int id) => Answer(await _team.UnscheduleAsync(id, UserId));

        [HttpPost("analysis")]
        public async Task<IActionResult> RunAnalysis() => Answer(await _team.RunAnalysisAsync(UserId));

        // ---------- competitors and the morning cycle ----------

        // The competitors, the last two weeks of morning runs and the newest one in full.
        [HttpGet("daily")]
        public async Task<ActionResult<AiDailyOverview>> Daily() => Ok(await _team.GetDailyOverviewAsync());

        [HttpPost("competitors")]
        public async Task<IActionResult> AddCompetitor(AiCompetitorDTO dto) => Answer(await _team.SaveCompetitorAsync(null, dto));

        [HttpPut("competitors/{id:int}")]
        public async Task<IActionResult> UpdateCompetitor(int id, AiCompetitorDTO dto) => Answer(await _team.SaveCompetitorAsync(id, dto));

        // ---------- ad campaigns ----------

        // The ad account's campaigns, live from Meta (cached 10 minutes;
        // refresh=true reads again), and Reem's latest verdicts.
        [HttpGet("campaigns")]
        public async Task<ActionResult<AiCampaignsOverview>> Campaigns([FromQuery] bool refresh = false) =>
            Ok(await _team.GetCampaignsOverviewAsync(refresh));

        // ---------- talking with Reem, decisions ----------

        [HttpGet("analyses/{id:int}/chat")]
        public async Task<IActionResult> GetChat(int id) => Answer(await _team.GetAnalysisChatAsync(id));

        // Waits for Reem's answer (a few seconds) and returns the whole chat.
        [HttpPost("analyses/{id:int}/chat")]
        public async Task<IActionResult> SendChat(int id, AiChatMessageDTO dto) => Answer(await _team.SendAnalysisChatAsync(id, dto.Text, UserId));

        [HttpGet("decisions")]
        public async Task<ActionResult<List<AiDecisionResponse>>> Decisions() => Ok(await _team.GetDecisionsAsync());

        [HttpPost("decisions")]
        public async Task<IActionResult> AddDecision(AiDecisionDTO dto) => Answer(await _team.AddDecisionAsync(dto, UserId));

        [HttpDelete("decisions/{id:int}")]
        public async Task<IActionResult> RetireDecision(int id) => Answer(await _team.RetireDecisionAsync(id));

        // ---------- background runs ----------

        // Queues a run (Daily or Campaigns) and answers at once; the console
        // polls GET runs/{id} until it is Done, Failed or Skipped.
        [HttpPost("runs")]
        public async Task<IActionResult> StartRun(AiStartRunDTO dto) => Answer(await _team.StartRunAsync(dto.Kind, UserId));

        [HttpGet("runs/{id:int}")]
        public async Task<IActionResult> GetRun(int id)
        {
            var run = await _team.GetRunAsync(id);
            return run == null ? NotFound() : Ok(run);
        }

        private IActionResult Answer<T>(AiTeamResult<T> result)
        {
            if (result.NotFound) return NotFound();
            if (result.NotConfigured) return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = result.Error });
            if (!result.Success) return BadRequest(new { message = result.Error });
            return Ok(result.Item);
        }
    }
}
