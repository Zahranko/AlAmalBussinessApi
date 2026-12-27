using AlAmalBusiness.Domain.Constants;
using System;

namespace AlAmalBusiness.Domain.Models.AiTeam
{
    // One report from the analyst: CRM leads, the competitor scan or the ad
    // campaigns (Kind).
    public class AiAnalysis
    {
        public int Id { get; set; }
        public AiAnalysisKind Kind { get; set; }
        public DateTime PeriodFrom { get; set; }
        public DateTime PeriodTo { get; set; }
        // Arabic, markdown-ish plain text.
        public string Report { get; set; } = string.Empty;
        // Campaigns: the numbers Reem read and her verdict per campaign (JSON).
        // Competitors: her playbook for سلمى, دانة and جود (JSON).
        public string? DataJson { get; set; }
        // Null when the morning cycle wrote it.
        public string? CreatedById { get; set; }
        public User? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; } = AppClock.Now;
    }

    // One model call: who made it, on which model, the tokens and what it
    // cost. The monthly budget is the sum of CostUsd since the 1st.
    public class AiUsage
    {
        public int Id { get; set; }
        public AiMember Member { get; set; }
        public string Model { get; set; } = string.Empty;
        // A short code for what was done: idea, review, revise, caption, design, analysis.
        public string Task { get; set; } = string.Empty;
        public int? PostId { get; set; }
        public long InputTokens { get; set; }
        public long OutputTokens { get; set; }
        public long CacheReadTokens { get; set; }
        public long CacheWriteTokens { get; set; }
        // Web searches the call made (billed per search, included in CostUsd).
        public int WebSearches { get; set; }
        public decimal CostUsd { get; set; }
        public bool Failed { get; set; }
        public DateTime CreatedAt { get; set; } = AppClock.Now;
    }

    // The team's settings: a single row, Id = 1.
    public class AiTeamSettings
    {
        public int Id { get; set; }
        // What every member is told about the hospital: services, tone, what
        // never to say. Edited by an Admin on the AI team page.
        public string ClinicBrief { get; set; } = string.Empty;
        // The whole team's monthly cap. At 80% the Sonnet members drop to
        // Haiku; at 100% nobody runs until next month.
        public decimal MonthlyBudgetUsd { get; set; } = 5m;
        // The CRM user the WhatsApp chatbot files its leads as; the
        // receptionist's card counts that user's leads.
        public string ChatbotUserName { get; set; } = "ai-chatbot";
        // The morning cycle: on/off, the Jordan hour it starts after, how many
        // ideas Salma proposes, and how many web searches she may make.
        public bool DailyEnabled { get; set; } = true;
        public int DailyHour { get; set; } = 9;
        public int DailyIdeas { get; set; } = 2;
        public int DailyWebSearches { get; set; } = 3;
        // When لمى last searched the market for new competitors; the morning
        // cycle repeats it once a week (null = never, so the next run does).
        public DateTime? LastDiscoveryAt { get; set; }
        // The hospital's brand for جود (added 2026-12-27): three colours as
        // #RRGGBB (defaults are the logo's deep and sky blue, plus a warm
        // cream for backgrounds) and free-text rules for how posts look.
        public string BrandPrimary { get; set; } = "#00557A";
        public string BrandSecondary { get; set; } = "#1B9BD7";
        public string BrandAccent { get; set; } = "#F6EFE8";
        public string BrandGuide { get; set; } = DefaultBrandGuide;
        public DateTime UpdatedAt { get; set; } = AppClock.Now;

        public const string DefaultBrandGuide =
            "الشعار: الأم والطفل بالأزرق الداكن والأزرق السماوي، يبقى في الزاوية السفلية اليسرى على خلفية بيضاء. " +
            "الألوان: الأزرق الداكن للعناوين والأشكال الأساسية، الأزرق السماوي للمسات والتفاصيل، الكريمي الدافئ للخلفيات. " +
            "الخط: Tajawal (عريض للعناوين). " +
            "الصور: حقيقية ودافئة وفيها حنان وطمأنينة، إضاءة طبيعية ناعمة، مساحات هادئة، بدون زحمة عناصر. " +
            "الإحساس: مستشفى نساء موثوق منذ عقود، راقٍ وبسيط، غير تجاري وغير صاخب.";
    }

    // The owner's conversation with ريم about one of her analyses (added
    // 2026-12-27). FromOwner = an Admin wrote it (ActorId), otherwise ريم.
    public class AiAnalysisMessage
    {
        public int Id { get; set; }
        public int AnalysisId { get; set; }
        public AiAnalysis? Analysis { get; set; }
        public bool FromOwner { get; set; }
        public string? ActorId { get; set; }
        public User? Actor { get; set; }
        public string Text { get; set; } = string.Empty;
        // ريم's proposed decisions in that answer (JSON list of
        // {member, text}); nothing is decided until the owner agrees.
        public string? ProposalsJson { get; set; }
        public DateTime CreatedAt { get; set; } = AppClock.Now;
    }

    // A standing decision the owner agreed with ريم: every member it names
    // (Member null = the whole team) reads it in every prompt, above any
    // advice, until the owner retires it.
    public class AiDecision
    {
        public int Id { get; set; }
        public AiMember? Member { get; set; }
        public string Text { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        // Where it was agreed: the analysis, and ريم's message and which of
        // her proposals (null when the owner wrote it himself).
        public int? AnalysisId { get; set; }
        public AiAnalysis? Analysis { get; set; }
        public int? MessageId { get; set; }
        public int? ProposalIndex { get; set; }
        public string? CreatedById { get; set; }
        public User? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; } = AppClock.Now;
        public DateTime? RetiredAt { get; set; }
    }
}
