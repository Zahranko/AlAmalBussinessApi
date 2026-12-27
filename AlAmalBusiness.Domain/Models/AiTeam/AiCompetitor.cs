using AlAmalBusiness.Domain.Constants;
using System;

namespace AlAmalBusiness.Domain.Models.AiTeam
{
    // A hospital or clinic the team watches. Kept by an Admin on the
    // competitors page; retired with IsActive, never deleted, so old scans
    // still name it.
    public class AiCompetitor
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        // Without the @. Read through Instagram's Business Discovery, which
        // only sees business and creator accounts.
        public string? InstagramUsername { get; set; }
        // Searched on the web; Meta has no API for another page's posts.
        public string? FacebookUrl { get; set; }
        public string? Website { get; set; }
        // What the team should know: their strong departments, offers...
        public string? Notes { get; set; }
        public bool IsActive { get; set; } = true;
        // Added by لمى's market search rather than by an admin, with her
        // reason (what kind of place it is and why it competes with us).
        public bool FoundByAi { get; set; }
        public string? FoundReason { get; set; }
        public DateTime CreatedAt { get; set; } = AppClock.Now;
        public DateTime UpdatedAt { get; set; } = AppClock.Now;
    }

    // One background job (AiRunKind). The morning cycle claims its day with a
    // unique (Day) index over the scheduled runs, so two app instances during
    // a blue/green deploy can't both run it; a run started from the console
    // is a row of its own.
    public class AiRun
    {
        public int Id { get; set; }
        public AiRunKind Kind { get; set; }
        // Jordan date the run belongs to.
        public DateTime Day { get; set; }
        public bool IsScheduled { get; set; }
        public AiRunStatus Status { get; set; } = AiRunStatus.Queued;
        // What is happening now, for the console ("salma-scan", "reem", ...).
        public string? Step { get; set; }
        public string? Error { get; set; }
        public string? TriggeredById { get; set; }
        public User? TriggeredBy { get; set; }
        public DateTime CreatedAt { get; set; } = AppClock.Now;
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }

        // Daily: Salma's scan in her words, and what was read for it (JSON:
        // the competitors' Instagram posts with likes and comments, our own
        // posts, errors per competitor).
        public string? ScanText { get; set; }
        public string? DataJson { get; set; }
        public int? AnalysisId { get; set; }
        public AiAnalysis? Analysis { get; set; }
        public int IdeasCreated { get; set; }
        // Image: the post whose picture this run makes.
        public int? PostId { get; set; }
    }
}
