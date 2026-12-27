using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Domain.Constants;
using System;
using System.Collections.Generic;

namespace AlAmalBusiness.Application.DTOs.AiTeam
{
    public class AiMemberResponse
    {
        public AiMember Key { get; set; }
        // "Gemini (chatbot)", "Claude Haiku 5.5", "Claude Sonnet 5.5"
        public string Model { get; set; } = string.Empty;
        // True when the budget guard has moved a Sonnet member to Haiku.
        public bool Downgraded { get; set; }
        public int CallsThisMonth { get; set; }
        public decimal CostThisMonth { get; set; }
    }

    public class AiChatbotStats
    {
        public string UserName { get; set; } = string.Empty;
        public bool UserFound { get; set; }
        public int LeadsToday { get; set; }
        public int LeadsThisMonth { get; set; }
        public int SuccessesThisMonth { get; set; }
    }

    public class AiTeamOverviewResponse
    {
        public bool Enabled { get; set; }
        public decimal BudgetUsd { get; set; }
        public decimal SpentThisMonthUsd { get; set; }
        public List<AiMemberResponse> Members { get; set; } = new();
        public AiChatbotStats Chatbot { get; set; } = new();
        public Dictionary<AiPostStatus, int> PostCounts { get; set; } = new();
        // The latest CRM report (Kind = Leads).
        public AiAnalysisResponse? LatestAnalysis { get; set; }
        public AiRunListItem? LatestDailyRun { get; set; }
        public List<AiUsageResponse> RecentActivity { get; set; } = new();
    }

    public class AiUsageResponse
    {
        public int Id { get; set; }
        public AiMember Member { get; set; }
        public string Model { get; set; } = string.Empty;
        public string Task { get; set; } = string.Empty;
        public int? PostId { get; set; }
        public long InputTokens { get; set; }
        public long OutputTokens { get; set; }
        public int WebSearches { get; set; }
        public decimal CostUsd { get; set; }
        public bool Failed { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class AiAnalysisResponse
    {
        public int Id { get; set; }
        public AiAnalysisKind Kind { get; set; }
        public DateTime PeriodFrom { get; set; }
        public DateTime PeriodTo { get; set; }
        public string Report { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        // Competitors: ريم's advice per member, null on older reports.
        public AiPlaybook? Playbook { get; set; }
        // Style: ريم's lessons for جود from the market's best pictures.
        public AiStyleGuide? Style { get; set; }
    }

    // ---------- talking with Reem, decisions (2026-12-27) ----------

    public class AiChatMessageDTO
    {
        [System.ComponentModel.DataAnnotations.Required]
        [System.ComponentModel.DataAnnotations.MaxLength(2000)]
        public string Text { get; set; } = string.Empty;
    }

    public class AiProposal
    {
        // Researcher | Analyst | PostCreator | Manager | Copywriter | Designer | All
        public string Member { get; set; } = "All";
        public string Text { get; set; } = string.Empty;
    }

    public class AiChatMessageResponse
    {
        public int Id { get; set; }
        public bool FromOwner { get; set; }
        public string? ActorName { get; set; }
        public string Text { get; set; } = string.Empty;
        public List<AiProposal> Proposals { get; set; } = new();
        public DateTime CreatedAt { get; set; }
    }

    public class AiDecisionResponse
    {
        public int Id { get; set; }
        // null = the whole team
        public AiMember? Member { get; set; }
        public string Text { get; set; } = string.Empty;
        public int? AnalysisId { get; set; }
        public int? MessageId { get; set; }
        public int? ProposalIndex { get; set; }
        public string? CreatedByName { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class AiAnalysisChatResponse
    {
        public int AnalysisId { get; set; }
        public List<AiChatMessageResponse> Messages { get; set; } = new();
        // Every standing decision (not only this analysis's).
        public List<AiDecisionResponse> Decisions { get; set; } = new();
    }

    // Agree to one of Reem's proposals (MessageId + ProposalIndex), or write
    // a decision directly (Member null = the whole team).
    public class AiDecisionDTO
    {
        public int? AnalysisId { get; set; }
        public int? MessageId { get; set; }
        public int? ProposalIndex { get; set; }
        public AiMember? Member { get; set; }
        public string? Text { get; set; }
    }

    // What ريم tells سلمى, دانة and جود from the market (kept in
    // AiAnalysis.DataJson and read into their prompts).
    public class AiPlaybook
    {
        public List<string> ForSalma { get; set; } = new();
        public List<string> ForDana { get; set; } = new();
        public List<string> ForJoud { get; set; } = new();
        public List<string> Hashtags { get; set; } = new();
        public List<AiPlaybookExample> Examples { get; set; } = new();
        public string? Message { get; set; }
    }

    public class AiPlaybookExample
    {
        public string Account { get; set; } = string.Empty;
        public string? Url { get; set; }
        public string Lesson { get; set; } = string.Empty;
    }

    public class AiTeamSettingsDTO
    {
        public string ClinicBrief { get; set; } = string.Empty;
        public decimal MonthlyBudgetUsd { get; set; }
        public string ChatbotUserName { get; set; } = string.Empty;
        public bool DailyEnabled { get; set; }
        // 5-22, Jordan time.
        public int DailyHour { get; set; }
        // 1-3
        public int DailyIdeas { get; set; }
        // 0-5; 0 = no web search (Instagram only).
        public int DailyWebSearches { get; set; }
        // The brand (#RRGGBB and rules); null on save = keep.
        public string? BrandPrimary { get; set; }
        public string? BrandSecondary { get; set; }
        public string? BrandAccent { get; set; }
        public string? BrandGuide { get; set; }
    }

    // ريم's lesson for جود from the market's best post pictures (an
    // AiAnalysis of Kind Style; DataJson). ForJoud is Arabic for her brief;
    // ImageRules / Avoid are English, for the picture model and her check.
    public class AiStyleGuide
    {
        public List<string> ForJoud { get; set; } = new();
        public List<string> ImageRules { get; set; } = new();
        public List<string> Avoid { get; set; } = new();
        public List<AiStyleExample> Examples { get; set; } = new();
        public string? Message { get; set; }
    }

    public class AiStyleExample
    {
        public string Account { get; set; } = string.Empty;
        public string? Url { get; set; }
        public decimal? EngagementRate { get; set; }
        public string Lesson { get; set; } = string.Empty;
    }

    public class AiPostListItem
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Platform { get; set; } = string.Empty;
        public string Format { get; set; } = string.Empty;
        public string? Procedure { get; set; }
        // The morning cycle that proposed it; null when the owner asked.
        public int? RunId { get; set; }
        public AiPostStatus Status { get; set; }
        public int Revision { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class AiPostEventResponse
    {
        public int Id { get; set; }
        public AiPostEventKind Kind { get; set; }
        // Null = the owner.
        public AiMember? Member { get; set; }
        public string? ActorName { get; set; }
        public string Text { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class AiDesignBrief
    {
        public string Headline { get; set; } = string.Empty;
        public string Subline { get; set; } = string.Empty;
        // photo-top | full-bleed | split | quote
        public string Layout { get; set; } = "photo-top";
        // brand | warm | calm | fresh
        public string Palette { get; set; } = "brand";
        public string ImageIdea { get; set; } = string.Empty;
        public string Badge { get; set; } = string.Empty;

        // The words on the picture (2026-12-27): badge, headline and subline
        // are written on it by the server. ShowText = false leaves it bare.
        // TextPlace / TextTone are the owner's choice: auto (Joud decides),
        // or top|middle|bottom and light|dark. AutoPlace / AutoTone are what
        // Joud picked when she last looked at the picture.
        public bool ShowText { get; set; } = true;
        public string TextPlace { get; set; } = "auto";
        public string TextTone { get; set; } = "auto";
        public string? AutoPlace { get; set; }
        public string? AutoTone { get; set; }
    }

    // POST posts/{id}/image-text: the owner changes the words on the picture.
    // It is redrawn from the picture kept without its logo: no new picture,
    // nothing spent. Null = keep.
    public class AiImageTextDTO
    {
        [System.ComponentModel.DataAnnotations.MaxLength(80)]
        public string? Headline { get; set; }
        [System.ComponentModel.DataAnnotations.MaxLength(160)]
        public string? Subline { get; set; }
        [System.ComponentModel.DataAnnotations.MaxLength(24)]
        public string? Badge { get; set; }
        public bool? ShowText { get; set; }
        // auto | top | middle | bottom
        public string? Place { get; set; }
        // auto | light | dark
        public string? Tone { get; set; }
    }

    public class AiPostResponse : AiPostListItem
    {
        // Joud's newest picture run for this post (live, or how the last ended).
        public AiRunListItem? ImageRun { get; set; }
        public string Idea { get; set; } = string.Empty;
        public string? Audience { get; set; }
        public string? Goal { get; set; }
        public string? TopicHint { get; set; }
        public string? ManagerNote { get; set; }
        public string? OwnerNote { get; set; }
        public string? Caption { get; set; }
        public List<string> Hashtags { get; set; } = new();
        public string? CallToAction { get; set; }
        public AiDesignBrief? Design { get; set; }
        public List<AiPostEventResponse> Events { get; set; } = new();

        // جود's image (the console shows it through its own proxy); null = none yet.
        public Guid? ImageKey { get; set; }
        public int? TemplateId { get; set; }
        // Instagram | Facebook | Both
        public string? PublishTo { get; set; }
        public DateTime? ScheduledFor { get; set; }
        public DateTime? PublishedAt { get; set; }
        public string? InstagramPermalink { get; set; }
        public string? FacebookPermalink { get; set; }
        public string? PublishError { get; set; }
        // What the server can do right now (keys and ids configured).
        public bool CanMakeImage { get; set; }
        public bool CanPublish { get; set; }
    }

    // A new picture for a Ready post, optionally with what to change.
    public class AiImageRequestDTO
    {
        [System.ComponentModel.DataAnnotations.MaxLength(1000)]
        public string? Note { get; set; }
        // null = keep the post's template, 0 = none, else that template.
        public int? TemplateId { get; set; }
    }

    // ---------- post templates ----------

    public class AiTemplateResponse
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

    // The owner's own design. The picture as base64 (the console shrinks it
    // to 1080x1350 first), JPG or PNG, at most 3 MB decoded.
    public class AiTemplateUploadDTO
    {
        [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MaxLength(100)]
        public string Name { get; set; } = string.Empty;
        [System.ComponentModel.DataAnnotations.MaxLength(1000)]
        public string? Notes { get; set; }
        [System.ComponentModel.DataAnnotations.Required]
        public string ImageBase64 { get; set; } = string.Empty;
        public bool HasLogo { get; set; }
        public bool IsDefault { get; set; }
    }

    // جود designs a template from a description.
    public class AiTemplateCreateDTO
    {
        [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MaxLength(100)]
        public string Name { get; set; } = string.Empty;
        [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MaxLength(2000)]
        public string Brief { get; set; } = string.Empty;
        public bool IsDefault { get; set; }
    }

    // جود improves a template; the result is a new template, the old stays.
    public class AiTemplateEnhanceDTO
    {
        [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MaxLength(1000)]
        public string Note { get; set; } = string.Empty;
    }

    // Null fields are left as they are.
    public class AiTemplateUpdateDTO
    {
        [System.ComponentModel.DataAnnotations.MaxLength(100)]
        public string? Name { get; set; }
        [System.ComponentModel.DataAnnotations.MaxLength(1000)]
        public string? Notes { get; set; }
        public bool? HasLogo { get; set; }
        public bool? IsDefault { get; set; }
        public bool? IsActive { get; set; }
    }

    // Post now (PublishAt null or past) or at a Jordan time.
    public class AiPublishDTO
    {
        // Instagram | Facebook | Both
        public string Target { get; set; } = string.Empty;
        public DateTime? PublishAt { get; set; }
    }

    public class AiNewIdeaDTO
    {
        // Optional: what the owner wants the post to be about.
        public string? TopicHint { get; set; }
    }

    public class AiOwnerDecisionDTO
    {
        // approve | revise | reject
        public string Decision { get; set; } = string.Empty;
        public string? Note { get; set; }
    }

    // { Success, Error, NotFound, Item } — the controller turns it into
    // 200 / 400 / 404 (503 when the team is not configured).
    public class AiTeamResult<T>
    {
        public bool Success { get; set; }
        public bool NotFound { get; set; }
        public bool NotConfigured { get; set; }
        public string? Error { get; set; }
        public T? Item { get; set; }

        public static AiTeamResult<T> Ok(T item) => new() { Success = true, Item = item };
        public static AiTeamResult<T> Fail(string error) => new() { Error = error };
        public static AiTeamResult<T> Missing() => new() { NotFound = true };
        public static AiTeamResult<T> Off() => new() { NotConfigured = true, Error = "The AI team is not configured (no AI model key: Gemini__ApiKey or Anthropic__ApiKey)." };
    }

    // ---------- competitors and the morning cycle ----------

    public class AiStartRunDTO
    {
        public AiRunKind Kind { get; set; }
    }

    public class AiCompetitorDTO
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? InstagramUsername { get; set; }
        public string? FacebookUrl { get; set; }
        public string? Website { get; set; }
        public string? Notes { get; set; }
        public bool IsActive { get; set; } = true;
        // Read only: set when لمى's market search added it.
        public bool FoundByAi { get; set; }
        public string? FoundReason { get; set; }
        public DateTime? CreatedAt { get; set; }
    }

    public class AiRunListItem
    {
        public int Id { get; set; }
        public AiRunKind Kind { get; set; }
        public DateTime Day { get; set; }
        public bool IsScheduled { get; set; }
        public AiRunStatus Status { get; set; }
        // gather | scan | analysis | ideas | review | fetch | discover
        // | draw | check1..3 | fix1..2 (Image)
        public string? Step { get; set; }
        public string? Error { get; set; }
        public string? TriggeredByName { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public int IdeasCreated { get; set; }
    }

    public class AiScanPost
    {
        public string? Caption { get; set; }
        public long? Likes { get; set; }
        public long? Comments { get; set; }
        // (likes + comments) / followers, in percent; null without both.
        public decimal? EngagementRate { get; set; }
        public DateTime? PostedAt { get; set; }
        // Reel / Carousel / Image / Video
        public string? Type { get; set; }
        public string? Url { get; set; }
        // The picture (or a video's cover) on Instagram's CDN: expires, used
        // only by ريم's study in the same run.
        public string? ImageUrl { get; set; }
    }

    public class AiScanAccount
    {
        public int? CompetitorId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Username { get; set; }
        public long? Followers { get; set; }
        // Why it couldn't be read (not a business account, not found...).
        public string? Error { get; set; }
        public List<AiScanPost> Posts { get; set; } = new();
    }

    // What the morning scan read, kept with the run (AiRun.DataJson).
    public class AiScanData
    {
        public bool InstagramConnected { get; set; }
        public int WebSearchesAllowed { get; set; }
        public List<AiScanAccount> Competitors { get; set; } = new();
        public AiScanAccount? Own { get; set; }
        // لمى's market search, when this run made one: her notes and the
        // competitors it added to the watch list.
        public string? DiscoverText { get; set; }
        public List<AiCompetitorDTO> Found { get; set; } = new();
    }

    public class AiRunResponse : AiRunListItem
    {
        public string? ScanText { get; set; }
        public AiScanData? Data { get; set; }
        public AiAnalysisResponse? Analysis { get; set; }
        public List<AiPostListItem> Posts { get; set; } = new();
    }

    // The competitors page.
    public class AiDailyOverview
    {
        public bool Enabled { get; set; }
        public bool InstagramConnected { get; set; }
        public bool DailyEnabled { get; set; }
        public int DailyHour { get; set; }
        public int DailyIdeas { get; set; }
        public int DailyWebSearches { get; set; }
        public DateTime? LastDiscoveryAt { get; set; }
        public List<AiCompetitorDTO> Competitors { get; set; } = new();
        public List<AiRunListItem> Runs { get; set; } = new();
        // The newest run in full (even a failed one, so the page says why).
        public AiRunResponse? Latest { get; set; }
        // ريم's latest picture study for جود, and her newest study run.
        public AiAnalysisResponse? Style { get; set; }
        public AiRunListItem? StudyRun { get; set; }
    }

    // ---------- ad campaigns ----------

    public class AiCampaignVerdict
    {
        public string CampaignId { get; set; } = string.Empty;
        // scale | keep | fix | pause
        public string Verdict { get; set; } = string.Empty;
        public List<string> Suggestions { get; set; } = new();
    }

    public class AiCampaignAnalysisResponse
    {
        public int Id { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime PeriodFrom { get; set; }
        public DateTime PeriodTo { get; set; }
        public string Summary { get; set; } = string.Empty;
        public List<AiCampaignVerdict> Campaigns { get; set; } = new();
        public List<string> NextSteps { get; set; } = new();
        public string Message { get; set; } = string.Empty;
        // What Reem read, so her verdicts can be shown beside the numbers they were about.
        public MetaCampaignReport? Snapshot { get; set; }
    }

    public class AiCampaignsOverview
    {
        public bool Enabled { get; set; }
        public bool AdsConnected { get; set; }
        // Meta's own words when the live read failed.
        public string? Error { get; set; }
        // Live from Meta (cached 10 minutes), last 30 days.
        public MetaCampaignReport? Report { get; set; }
        public AiCampaignAnalysisResponse? Analysis { get; set; }
        // A Campaigns run queued or running right now.
        public AiRunListItem? ActiveRun { get; set; }
        public List<AiRunListItem> Runs { get; set; } = new();
    }
}
