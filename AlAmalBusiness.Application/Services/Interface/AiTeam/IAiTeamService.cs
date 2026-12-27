using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Domain.Constants;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Interface.AiTeam
{
    public interface IAiTeamService
    {
        Task<AiTeamOverviewResponse> GetOverviewAsync();
        Task<AiTeamSettingsDTO> GetSettingsAsync();
        Task<AiTeamResult<AiTeamSettingsDTO>> SaveSettingsAsync(AiTeamSettingsDTO dto);

        Task<List<AiPostListItem>> ListPostsAsync(AiPostStatus? status);
        Task<AiPostResponse?> GetPostAsync(int id);

        // سلمى proposes a new idea (status WithManager).
        Task<AiTeamResult<AiPostResponse>> NewIdeaAsync(AiNewIdeaDTO dto, string userId);
        // نور reviews a WithManager post: WithOwner or ReturnedByManager.
        Task<AiTeamResult<AiPostResponse>> ManagerReviewAsync(int id);
        // سلمى revises a returned post (by the manager or the owner): back to WithManager.
        Task<AiTeamResult<AiPostResponse>> ReviseAsync(int id);
        // The owner's call on a WithOwner post.
        Task<AiTeamResult<AiPostResponse>> OwnerDecisionAsync(int id, AiOwnerDecisionDTO dto, string userId);
        // دانة and جود finish an Approved post: Ready.
        Task<AiTeamResult<AiPostResponse>> ProduceAsync(int id);

        // ---------- the image and publishing ----------

        // جود makes (or remakes) a Ready post's image.
        Task<AiTeamResult<AiPostResponse>> MakeImageAsync(int id, string? note = null, string? userId = null, int? templateId = null);
        Task<AiTeamResult<AiPostResponse>> SetImageTextAsync(int id, AiImageTextDTO dto, string? userId);
        // The owner sends a Ready post: now (سلمى posts it during the request)
        // or at a time (Scheduled; the worker posts it).
        Task<AiTeamResult<AiPostResponse>> PublishAsync(int id, AiPublishDTO dto, string userId);
        // A Scheduled post back to Ready.
        Task<AiTeamResult<AiPostResponse>> UnscheduleAsync(int id, string userId);
        // From the worker: posts every Scheduled post whose time has come.
        Task<int> PublishDueAsync();
        // The public image endpoint Meta downloads from.
        Task<(byte[] Bytes, string ContentType)?> GetImageAsync(Guid key);

        // Post templates (AiTeamService.Templates.cs).
        Task<List<AiTemplateResponse>> GetTemplatesAsync();
        Task<(byte[] Bytes, string ContentType)?> GetTemplateImageAsync(int id);
        Task<AiTeamResult<AiTemplateResponse>> UploadTemplateAsync(AiTemplateUploadDTO dto, string userId);
        Task<AiTeamResult<AiTemplateResponse>> CreateTemplateAsync(AiTemplateCreateDTO dto, string userId);
        Task<AiTeamResult<AiTemplateResponse>> EnhanceTemplateAsync(int id, AiTemplateEnhanceDTO dto, string userId);
        Task<AiTeamResult<AiTemplateResponse>> UpdateTemplateAsync(int id, AiTemplateUpdateDTO dto);
        Task<AiTeamResult<bool>> DeleteTemplateAsync(int id);

        // ريم reads the last 30 days of CRM leads.
        Task<AiTeamResult<AiAnalysisResponse>> RunAnalysisAsync(string userId);

        // ---------- competitors and the morning cycle ----------

        Task<AiDailyOverview> GetDailyOverviewAsync();
        Task<AiTeamResult<AiCompetitorDTO>> SaveCompetitorAsync(int? id, AiCompetitorDTO dto);

        // ---------- ad campaigns ----------

        Task<AiCampaignsOverview> GetCampaignsOverviewAsync(bool refresh);

        // ---------- background runs ----------

        Task<AiRunResponse?> GetRunAsync(int id);

        // Talking with Reem about an analysis, and the standing decisions.
        Task<AiTeamResult<AiAnalysisChatResponse>> GetAnalysisChatAsync(int analysisId);
        Task<AiTeamResult<AiAnalysisChatResponse>> SendAnalysisChatAsync(int analysisId, string text, string userId);
        Task<List<AiDecisionResponse>> GetDecisionsAsync();
        Task<AiTeamResult<AiDecisionResponse>> AddDecisionAsync(AiDecisionDTO dto, string userId);
        Task<AiTeamResult<bool>> RetireDecisionAsync(int id);
        // From the console: queues a run now (the worker picks it up).
        Task<AiTeamResult<AiRunListItem>> StartRunAsync(AiRunKind kind, string userId);
        // From the scheduler: today's morning run if it is due and nobody has
        // claimed it yet; null otherwise.
        Task<int?> ClaimScheduledDailyRunAsync();
        // From the worker.
        Task ExecuteRunAsync(int runId);
    }
}
