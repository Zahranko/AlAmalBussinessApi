namespace AlAmalBusiness.Domain.Constants
{
    // The AI social-media team (added 2026-12-15). Each member is a fixed
    // role with a fixed persona; names, avatars and models are defined in
    // code (AiTeamMembers in Application, the console's ai-team.ts), not in
    // the database. Stored as int: append new values, never reorder.
    public enum AiMember
    {
        // ليان — the existing chatbot (the separate chatbot service, on
        // Gemini) on WhatsApp, Messenger and Instagram. Nothing here calls a model for her; her card
        // counts the CRM leads her user created.
        Receptionist = 0,
        // ريم — reads the CRM's last 30 days, the competitors' scan and the
        // ad campaigns, and writes reports.
        Analyst = 1,
        // سلمى — scans the competitors every morning, proposes post ideas and
        // revises them.
        PostCreator = 2,
        // نور — reviews every idea before the owner sees it.
        Manager = 3,
        // دانة — writes the final caption once the owner approves.
        Copywriter = 4,
        // جود — writes the design brief the console draws as a preview.
        Designer = 5,
        // لمى — the market researcher (added 2026-12-26): finds the women's
        // hospitals, IVF centres and clinics in Jordan on the web, adds them
        // to the watch list, and reads their posts every morning for ريم.
        Researcher = 6,
    }

    // Where a post idea is in the chain: creator -> manager -> owner -> copy
    // and design. Stored as int: append, never reorder.
    public enum AiPostStatus
    {
        // Waiting for the manager's review.
        WithManager = 0,
        // The manager sent it back to the creator with notes.
        ReturnedByManager = 1,
        // The manager approved it; waiting for the owner.
        WithOwner = 2,
        // The owner asked for changes; back to the creator.
        ReturnedByOwner = 3,
        // The owner approved it; caption and design not written yet.
        Approved = 4,
        // Caption and design are written.
        Ready = 5,
        // The owner turned it down. Final.
        Rejected = 6,
        // Waiting for its publish time (AiPost.ScheduledFor); the worker posts it.
        Scheduled = 7,
        // Being sent to Meta right now (claimed, so it can't go out twice).
        Publishing = 8,
        // Live on Instagram and/or Facebook. Final.
        Published = 9,
    }

    // One line of a post's thread. Stored as int: append, never reorder.
    public enum AiPostEventKind
    {
        Idea = 0,
        Revision = 1,
        ManagerApproved = 2,
        ManagerReturned = 3,
        OwnerApproved = 4,
        OwnerReturned = 5,
        OwnerRejected = 6,
        Caption = 7,
        Design = 8,
        // جود made the post image (Gemini, with the logo).
        Image = 9,
        // The owner picked a publish time / took it back.
        Scheduled = 10,
        Unscheduled = 11,
        // سلمى posted it, or Meta refused (Text says why).
        Published = 12,
        PublishFailed = 13,
        // The owner's note on جود's picture; the next picture follows it.
        ImageFeedback = 14,
        // The owner changed the words written on the picture (2026-12-27).
        ImageText = 15,
    }

    // What an analysis read. Stored as int: append, never reorder.
    public enum AiAnalysisKind
    {
        // The CRM's leads over 30 days (the "ask Reem for a report" button).
        Leads = 0,
        // The morning competitor scan.
        Competitors = 1,
        // The hospital's own Facebook / Instagram ad campaigns.
        Campaigns = 2,
        // ريم studies the market's best-performing post pictures and writes
        // جود's style guide (added 2026-12-27).
        Style = 3,
    }

    // A job that runs in the background, because it takes longer than a
    // request should wait. Stored as int: append, never reorder.
    public enum AiRunKind
    {
        // سلمى scans the competitors -> ريم analyses -> سلمى proposes ideas -> نور reviews them.
        Daily = 0,
        // ريم reads the ad campaigns and suggests what to change.
        Campaigns = 1,
        // لمى searches the market for women's-care competitors in Jordan and
        // adds the new ones to the watch list (also weekly inside Daily).
        Discover = 2,
        // جود makes a post's picture in the background (added 2026-12-27):
        // draw, look at it, fix it, up to MaxImageFixes times (AiRun.PostId).
        Image = 3,
        // ريم looks at the competitors' best post pictures and teaches جود
        // (the style guide); also weekly inside Daily (added 2026-12-27).
        Study = 4,
    }

    public enum AiRunStatus
    {
        Queued = 0,
        Running = 1,
        Done = 2,
        Failed = 3,
        // Nothing to do (no competitors, the morning cycle switched off...).
        Skipped = 4,
    }

    // Where a post template came from (int, append only).
    public enum AiTemplateSource
    {
        Uploaded = 0,
        // جود designed it from the owner's description.
        Generated = 1,
        // جود's improved copy of another template (ParentId).
        Enhanced = 2,
    }
}
