using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.Models.AiTeam;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AlAmalBusiness.Domain.IRepositories.AiTeam
{
    // A name with how many leads it had and how many succeeded.
    public record AiLeadBucket(string Name, int Leads, int Successes);

    // The CRM numbers the analyst reads: one period, counted in SQL.
    public class AiLeadStats
    {
        public int Total { get; set; }
        public int Successes { get; set; }
        public int Closed { get; set; }
        public int StillOpen { get; set; }
        public int PreviousPeriodTotal { get; set; }
        public int PreviousPeriodSuccesses { get; set; }
        public List<AiLeadBucket> ByProcedure { get; set; } = new();
        public List<AiLeadBucket> BySource { get; set; } = new();
        // 0 = Sunday ... 6 = Saturday.
        public List<AiLeadBucket> ByWeekday { get; set; } = new();
        public List<AiLeadBucket> ClosedReasons { get; set; } = new();
    }

    public record AiChatbotLeadCounts(bool UserFound, int Today, int ThisMonth, int SuccessesThisMonth);

    public record AiMemberUsageRow(AiMember Member, int Calls, decimal CostUsd);

    public interface IAiTeamRepo
    {
        Task<AiTeamSettings> GetSettingsAsync();
        Task SaveSettingsAsync(AiTeamSettings settings);

        Task<List<AiPost>> ListPostsAsync(AiPostStatus? status, int take);
        // With its events (oldest first) and their actors.
        Task<AiPost?> GetPostAsync(int id);
        // A tracked post without events, for changing it.
        Task<AiPost?> GetPostForUpdateAsync(int id);
        Task<Dictionary<AiPostStatus, int>> CountPostsByStatusAsync();
        // "title (service)" of the latest posts, so Salma doesn't repeat herself.
        Task<List<string>> RecentPostTitlesAsync(int take);
        Task<List<AiPost>> ListPostsOfRunAsync(int runId);
        Task AddPostAsync(AiPost post);

        // ---------- publishing ----------

        // One conditional UPDATE: true only for the caller that moved it, so
        // two clicks or both blue/green instances can't publish a post twice.
        Task<bool> TryMovePostStatusAsync(int id, AiPostStatus from, AiPostStatus to);
        // Scheduled posts whose time has come, oldest first.
        Task<List<int>> DuePostIdsAsync(DateTime now, int take);
        // Posts left Publishing by a process that stopped: back to Ready with a
        // warning to check Instagram/Facebook first (it may already be live).
        Task<int> ResetStalePublishingAsync(DateTime updatedBefore);
        // Replaces the post's image (one per post).
        Task SavePostImageAsync(AiPostImage image);
        Task<AiPostImage?> GetPostImageAsync(Guid key);
        // The newest Image run of a post (Joud's picture loop), if any.
        Task<AiRun?> GetLatestImageRunAsync(int postId);

        // ---------- post templates ----------
        // Every template without its picture bytes, default first, then newest.
        Task<List<AiTemplateRow>> GetTemplatesAsync();
        // Tracked, with the bytes.
        Task<AiTemplate?> GetTemplateAsync(int id);
        Task<AiTemplate?> GetDefaultTemplateAsync();
        // Saves; with IsDefault set, every other template stops being default.
        Task AddTemplateAsync(AiTemplate template);
        Task ClearDefaultTemplateAsync(int exceptId);
        Task DeleteTemplateAsync(AiTemplate template);
        Task AddEventAsync(AiPostEvent evt);
        Task SaveChangesAsync();

        Task<AiAnalysis?> GetLatestAnalysisAsync(AiAnalysisKind kind);
        Task<AiAnalysis?> GetAnalysisAsync(int id);
        Task AddAnalysisAsync(AiAnalysis analysis);

        // ---------- talking with Reem, decisions ----------
        Task<List<AiAnalysisMessageRow>> GetAnalysisMessagesAsync(int analysisId);
        Task AddAnalysisMessageAsync(AiAnalysisMessage message);
        Task<AiRun?> GetRunOfAnalysisAsync(int analysisId);
        Task<List<AiDecisionRow>> ListActiveDecisionsAsync();
        Task<AiDecision?> GetDecisionForUpdateAsync(int id);
        Task AddDecisionAsync(AiDecision decision);

        Task<List<AiCompetitor>> ListCompetitorsAsync(bool activeOnly);
        Task<AiCompetitor?> GetCompetitorForUpdateAsync(int id);
        Task<bool> CompetitorNameExistsAsync(string name, int? exceptId);
        Task AddCompetitorAsync(AiCompetitor competitor);

        // False when the scheduled run of that kind for that day already exists
        // (the unique index refused it): another instance has claimed the day.
        Task<bool> TryAddRunAsync(AiRun run);
        Task<AiRun?> GetRunAsync(int id);
        Task<AiRun?> GetRunForUpdateAsync(int id);
        Task<List<AiRun>> ListRunsAsync(AiRunKind kind, int take);
        // A run of that kind is queued or running (and isn't a leftover from a crash).
        Task<bool> HasActiveRunAsync(AiRunKind kind, DateTime startedAfter);
        Task<bool> ScheduledRunExistsAsync(AiRunKind kind, DateTime day);
        // Runs left Queued/Running by a process that stopped: marked Failed.
        Task<int> FailStaleRunsAsync(DateTime createdBefore);

        Task AddUsageAsync(AiUsage usage);
        Task<decimal> SpentSinceAsync(DateTime from);
        Task<List<AiMemberUsageRow>> UsageByMemberSinceAsync(DateTime from);
        Task<List<AiUsage>> RecentUsageAsync(int take);

        Task<AiLeadStats> GetLeadStatsAsync(DateTime from, DateTime toExclusive);
        Task<AiChatbotLeadCounts> GetChatbotLeadCountsAsync(string userName, DateTime today, DateTime monthStart);
    }

    public class AiAnalysisMessageRow
    {
        public int Id { get; set; }
        public bool FromOwner { get; set; }
        public string? ActorName { get; set; }
        public string Text { get; set; } = string.Empty;
        public string? ProposalsJson { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class AiDecisionRow
    {
        public int Id { get; set; }
        public AiMember? Member { get; set; }
        public string Text { get; set; } = string.Empty;
        public int? AnalysisId { get; set; }
        public int? MessageId { get; set; }
        public int? ProposalIndex { get; set; }
        public string? CreatedByName { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    // A template for lists: everything but the picture.
    public class AiTemplateRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public Guid Key { get; set; }
        public bool HasLogo { get; set; }
        public bool IsDefault { get; set; }
        public bool IsActive { get; set; }
        public AiTemplateSource Source { get; set; }
        public int? ParentId { get; set; }
        public string? CreatedByName { get; set; }
        public DateTime CreatedAt { get; set; }
        public int PostCount { get; set; }
    }
}
