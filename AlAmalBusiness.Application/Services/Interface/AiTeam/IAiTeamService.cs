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

        // ريم reads the last 30 days of CRM leads.
        Task<AiTeamResult<AiAnalysisResponse>> RunAnalysisAsync(string userId);

        // ---------- competitors and the morning cycle ----------

        Task<AiDailyOverview> GetDailyOverviewAsync();
        Task<AiTeamResult<AiCompetitorDTO>> SaveCompetitorAsync(int? id, AiCompetitorDTO dto);

        // ---------- ad campaigns ----------

        Task<AiCampaignsOverview> GetCampaignsOverviewAsync(bool refresh);

        // ---------- background runs ----------

        Task<AiRunResponse?> GetRunAsync(int id);
        // From the console: queues a run now (the worker picks it up).
        Task<AiTeamResult<AiRunListItem>> StartRunAsync(AiRunKind kind, string userId);
        // From the scheduler: today's morning run if it is due and nobody has
        // claimed it yet; null otherwise.
        Task<int?> ClaimScheduledDailyRunAsync();
        // From the worker.
        Task ExecuteRunAsync(int runId);
    }
}
