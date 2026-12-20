using AlAmalBusiness.Domain.Constants;
using System;
using System.Collections.Generic;

namespace AlAmalBusiness.Domain.Models.AiTeam
{
    // A social-media post idea moving through the AI team: the creator
    // proposes it, the manager reviews it, the owner (an Admin) decides,
    // then the copywriter and designer finish it. The fields hold the
    // idea's current version; AiPostEvent keeps every step as a thread.
    public class AiPost
    {
        public int Id { get; set; }

        public string Title { get; set; } = string.Empty;
        public string Idea { get; set; } = string.Empty;
        // Facebook / Instagram / Both
        public string Platform { get; set; } = string.Empty;
        // Image / Carousel / Reel / Story
        public string Format { get; set; } = string.Empty;
        public string? Procedure { get; set; }
        public string? Audience { get; set; }
        public string? Goal { get; set; }

        // What the owner typed when asking for an idea, if anything.
        public string? TopicHint { get; set; }

        public AiPostStatus Status { get; set; } = AiPostStatus.WithManager;
        // 0 for the first version, +1 for each revision.
        public int Revision { get; set; }

        // The latest manager and owner notes, so a revision knows what to fix.
        public string? ManagerNote { get; set; }
        public string? OwnerNote { get; set; }

        // Written after the owner approves.
        public string? Caption { get; set; }
        public string? Hashtags { get; set; }
        public string? CallToAction { get; set; }
        // The designer's brief as JSON (headline, subline, layout, palette,
        // imageIdea, badge); the console draws the preview from it.
        public string? DesignJson { get; set; }

        // Who asked for it; null when Salma proposed it in the morning cycle
        // (RunId says which).
        public string? RequestedById { get; set; }
        public User? RequestedBy { get; set; }
        public int? RunId { get; set; }
        public AiRun? Run { get; set; }

        // Jordan time.
        public DateTime CreatedAt { get; set; } = AppClock.Now;
        public DateTime UpdatedAt { get; set; } = AppClock.Now;

        public List<AiPostEvent> Events { get; set; } = new();
    }

    // One step in a post's thread. Member is who spoke; null means the owner
    // (ActorId says which Admin).
    public class AiPostEvent
    {
        public int Id { get; set; }
        public int PostId { get; set; }
        public AiPost? Post { get; set; }

        public AiPostEventKind Kind { get; set; }
        public AiMember? Member { get; set; }
        public string? ActorId { get; set; }
        public User? Actor { get; set; }

        public string Text { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = AppClock.Now;
    }
}
