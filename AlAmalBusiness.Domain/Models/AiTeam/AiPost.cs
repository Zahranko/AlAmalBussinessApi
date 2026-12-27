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

        // The post image جود made (AiPostImage.Key): public, unguessable,
        // because Meta downloads it from that link when publishing.
        public Guid? ImageKey { get; set; }
        // The template جود's picture follows; null = none.
        public int? TemplateId { get; set; }
        public AiTemplate? Template { get; set; }

        // Where it goes: Instagram | Facebook | Both (the owner's pick).
        public string? PublishTo { get; set; }
        // Jordan time; set while Scheduled.
        public DateTime? ScheduledFor { get; set; }
        public DateTime? PublishedAt { get; set; }
        public string? InstagramMediaId { get; set; }
        public string? InstagramPermalink { get; set; }
        public string? FacebookPostId { get; set; }
        public string? FacebookPermalink { get; set; }
        // Meta's words from the last failed (or half-failed) publish.
        public string? PublishError { get; set; }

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

    // The finished post image (JPEG, logo on it), one per post: a new one
    // replaces the old. In the database because the API container has no
    // persistent disk, and the nightly SQL backup then covers it too.
    public class AiPostImage
    {
        public int Id { get; set; }
        public Guid Key { get; set; } = Guid.NewGuid();
        public int PostId { get; set; }
        public AiPost? Post { get; set; }
        public string ContentType { get; set; } = "image/jpeg";
        public byte[] Bytes { get; set; } = Array.Empty<byte>();
        // The same picture without the logo the server adds (JPEG, post
        // size): what an owner's note edits next time, so a fix changes this
        // picture instead of starting over. Null on images before 2026-12-27.
        public byte[]? SourceBytes { get; set; }
        // What the image model was asked for.
        public string Prompt { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = AppClock.Now;
    }

    // A post template: a finished-post design (frame, colours, layout) that
    // جود's pictures follow, sent to the image model as a reference. Uploaded
    // by the owner, or designed / improved by جود. 1080x1350 JPEG.
    public class AiTemplate
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        // How to use it, for جود: "the photo goes in the circle", "keep the
        // phone number", "write the headline in the top band"...
        public string? Notes { get; set; }
        public Guid Key { get; set; } = Guid.NewGuid();
        public string ContentType { get; set; } = "image/jpeg";
        public byte[] Bytes { get; set; } = Array.Empty<byte>();
        // The design already shows the logo: no second one is added.
        public bool HasLogo { get; set; }
        // Used when a post is finished without one being picked. At most one.
        public bool IsDefault { get; set; }
        public bool IsActive { get; set; } = true;
        public AiTemplateSource Source { get; set; }
        public int? ParentId { get; set; }
        // What جود was asked for (generated / enhanced ones).
        public string? Prompt { get; set; }
        public string? CreatedById { get; set; }
        public User? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; } = AppClock.Now;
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
