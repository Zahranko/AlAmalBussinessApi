using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.IRepositories.AiTeam;
using AlAmalBusiness.Domain.Models.AiTeam;
using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.AiTeam
{
    // The AI team's workflow. Every model call goes through Run(), which
    // applies the monthly budget (at 80% Smart members drop to Fast, at 100%
    // nothing runs) and logs the call's tokens and cost in AiUsages.
    //
    // The morning cycle, the competitors and the ad campaigns are in
    // AiTeamService.Runs.cs.
    //
    // A post moves: NewIdea (creator) -> WithManager -> ManagerReview ->
    // WithOwner | ReturnedByManager; Revise (creator) takes a returned post
    // back to WithManager; the owner approves (Approved), returns
    // (ReturnedByOwner) or rejects (Rejected); Produce (copywriter +
    // designer) takes Approved to Ready. Each step checks the status it
    // starts from, so a double click can't run a step twice in a row.
    public partial class AiTeamService : IAiTeamService
    {
        private const decimal DowngradeShare = 0.8m;

        private readonly IAiTeamRepo _repo;
        private readonly IAiModelClient _model;
        private readonly IMetaClient _meta;
        private readonly IAiRunQueue _queue;
        private readonly IMemoryCache _cache;
        private readonly IAiImageClient _images;
        private readonly AlAmalBusiness.Application.Services.Interface.PostTemplates.IPostTemplateStore _templates;
        private readonly AlAmalBusiness.Application.Services.Interface.PostTemplates.IPostRenderer _renderer;

        public AiTeamService(IAiTeamRepo repo, IAiModelClient model, IMetaClient meta, IAiRunQueue queue, IMemoryCache cache, IAiImageClient images,
            AlAmalBusiness.Application.Services.Interface.PostTemplates.IPostTemplateStore templates,
            AlAmalBusiness.Application.Services.Interface.PostTemplates.IPostRenderer renderer)
        {
            _templates = templates;
            _renderer = renderer;
            _repo = repo;
            _model = model;
            _meta = meta;
            _queue = queue;
            _cache = cache;
            _images = images;
        }

        private static DateTime MonthStart => new(AppClock.Now.Year, AppClock.Now.Month, 1);

        // ---------- overview & settings ----------

        public async Task<AiTeamOverviewResponse> GetOverviewAsync()
        {
            var settings = await _repo.GetSettingsAsync();
            var spent = await _repo.SpentSinceAsync(MonthStart);
            var usage = (await _repo.UsageByMemberSinceAsync(MonthStart)).ToDictionary(u => u.Member);
            var downgraded = spent >= settings.MonthlyBudgetUsd * DowngradeShare;
            var chatbot = await _repo.GetChatbotLeadCountsAsync(settings.ChatbotUserName, AppClock.Now.Date, MonthStart);
            var analysis = await _repo.GetLatestAnalysisAsync(AiAnalysisKind.Leads);
            var latestRun = (await _repo.ListRunsAsync(AiRunKind.Daily, 1)).FirstOrDefault();

            var members = Enum.GetValues<AiMember>().Select(m =>
            {
                usage.TryGetValue(m, out var u);
                var tier = TierOf(m);
                return new AiMemberResponse
                {
                    Key = m,
                    Model = m == AiMember.Receptionist ? "Gemini"
                        : _model.DisplayName(tier == AiTier.Smart && !downgraded ? AiTier.Smart : AiTier.Fast),
                    Downgraded = tier == AiTier.Smart && downgraded,
                    CallsThisMonth = u?.Calls ?? 0,
                    CostThisMonth = u?.CostUsd ?? 0m,
                };
            }).ToList();

            return new AiTeamOverviewResponse
            {
                Enabled = _model.IsEnabled,
                BudgetUsd = settings.MonthlyBudgetUsd,
                SpentThisMonthUsd = spent,
                Members = members,
                Chatbot = new AiChatbotStats
                {
                    UserName = settings.ChatbotUserName,
                    UserFound = chatbot.UserFound,
                    LeadsToday = chatbot.Today,
                    LeadsThisMonth = chatbot.ThisMonth,
                    SuccessesThisMonth = chatbot.SuccessesThisMonth,
                },
                PostCounts = await _repo.CountPostsByStatusAsync(),
                LatestAnalysis = analysis == null ? null : ToResponse(analysis),
                LatestDailyRun = latestRun == null ? null : Fill(new AiRunListItem(), latestRun),
                RecentActivity = (await _repo.RecentUsageAsync(15)).Select(u => new AiUsageResponse
                {
                    Id = u.Id,
                    Member = u.Member,
                    Model = u.Model,
                    Task = u.Task,
                    PostId = u.PostId,
                    InputTokens = u.InputTokens,
                    OutputTokens = u.OutputTokens,
                    WebSearches = u.WebSearches,
                    CostUsd = u.CostUsd,
                    Failed = u.Failed,
                    CreatedAt = u.CreatedAt,
                }).ToList(),
            };
        }

        public async Task<AiTeamSettingsDTO> GetSettingsAsync()
        {
            var s = await _repo.GetSettingsAsync();
            return new AiTeamSettingsDTO
            {
                ClinicBrief = s.ClinicBrief,
                MonthlyBudgetUsd = s.MonthlyBudgetUsd,
                ChatbotUserName = s.ChatbotUserName,
                DailyEnabled = s.DailyEnabled,
                DailyHour = s.DailyHour,
                DailyIdeas = s.DailyIdeas,
                DailyWebSearches = s.DailyWebSearches,
                BrandPrimary = s.BrandPrimary,
                BrandSecondary = s.BrandSecondary,
                BrandAccent = s.BrandAccent,
                BrandGuide = s.BrandGuide,
            };
        }

        private static bool IsHex(string? c) =>
            c is { Length: 7 } && c[0] == '#' && c.Skip(1).All(Uri.IsHexDigit);

        public async Task<AiTeamResult<AiTeamSettingsDTO>> SaveSettingsAsync(AiTeamSettingsDTO dto)
        {
            var brief = (dto.ClinicBrief ?? "").Trim();
            var userName = (dto.ChatbotUserName ?? "").Trim();
            if (brief.Length == 0) return AiTeamResult<AiTeamSettingsDTO>.Fail("The clinic brief is required.");
            if (brief.Length > 6000) return AiTeamResult<AiTeamSettingsDTO>.Fail("The clinic brief is too long (6000 characters at most).");
            if (dto.MonthlyBudgetUsd < 0 || dto.MonthlyBudgetUsd > 1000) return AiTeamResult<AiTeamSettingsDTO>.Fail("The budget must be between 0 and 1000 USD.");
            if (userName.Length == 0 || userName.Length > 256) return AiTeamResult<AiTeamSettingsDTO>.Fail("The chatbot's CRM user name is required.");
            if (dto.DailyHour is < 5 or > 22) return AiTeamResult<AiTeamSettingsDTO>.Fail("The morning cycle's hour must be between 5 and 22.");
            if (dto.DailyIdeas is < 1 or > 3) return AiTeamResult<AiTeamSettingsDTO>.Fail("Salma proposes 1 to 3 ideas a day.");
            if (dto.DailyWebSearches is < 0 or > 5) return AiTeamResult<AiTeamSettingsDTO>.Fail("Web searches per day must be between 0 and 5.");
            foreach (var c in new[] { dto.BrandPrimary, dto.BrandSecondary, dto.BrandAccent })
                if (c != null && !IsHex(c.Trim())) return AiTeamResult<AiTeamSettingsDTO>.Fail("Brand colours are written like #00557A.");
            if (dto.BrandGuide != null && dto.BrandGuide.Trim().Length > 2000) return AiTeamResult<AiTeamSettingsDTO>.Fail("The brand rules are too long (2000 characters at most).");

            var s = await _repo.GetSettingsAsync();
            s.ClinicBrief = brief;
            s.MonthlyBudgetUsd = Math.Round(dto.MonthlyBudgetUsd, 2);
            s.ChatbotUserName = userName;
            s.DailyEnabled = dto.DailyEnabled;
            s.DailyHour = dto.DailyHour;
            s.DailyIdeas = dto.DailyIdeas;
            s.DailyWebSearches = dto.DailyWebSearches;
            if (dto.BrandPrimary != null) s.BrandPrimary = dto.BrandPrimary.Trim().ToUpperInvariant();
            if (dto.BrandSecondary != null) s.BrandSecondary = dto.BrandSecondary.Trim().ToUpperInvariant();
            if (dto.BrandAccent != null) s.BrandAccent = dto.BrandAccent.Trim().ToUpperInvariant();
            if (dto.BrandGuide != null) s.BrandGuide = dto.BrandGuide.Trim();
            await _repo.SaveSettingsAsync(s);
            return AiTeamResult<AiTeamSettingsDTO>.Ok(await GetSettingsAsync());
        }

        // ---------- posts ----------

        public async Task<List<AiPostListItem>> ListPostsAsync(AiPostStatus? status) =>
            (await _repo.ListPostsAsync(status, 200)).Select(p => Fill(new AiPostListItem(), p)).ToList();

        public async Task<AiPostResponse?> GetPostAsync(int id)
        {
            var post = await _repo.GetPostAsync(id);
            if (post == null) return null;
            var r = ToResponse(post);
            r.CanMakeImage = _images.IsEnabled;
            r.CanPublish = _meta.CanPublish;
            var imageRun = await _repo.GetLatestImageRunAsync(id);
            if (imageRun != null)
            {
                r.ImageRun = Fill(new AiRunListItem(), imageRun);
                // A run left behind by a stopped process isn't live any more.
                if (runIsStale(imageRun)) r.ImageRun.Status = AiRunStatus.Failed;
            }
            return r;
        }

        public async Task<AiTeamResult<AiPostResponse>> NewIdeaAsync(AiNewIdeaDTO dto, string userId)
        {
            if (!_model.IsEnabled) return AiTeamResult<AiPostResponse>.Off();
            var hint = string.IsNullOrWhiteSpace(dto.TopicHint) ? null : dto.TopicHint.Trim();
            if (hint?.Length > 500) return AiTeamResult<AiPostResponse>.Fail("The topic is too long (500 characters at most).");

            var analysis = await _repo.GetLatestAnalysisAsync(AiAnalysisKind.Leads);
            var scan = await _repo.GetLatestAnalysisAsync(AiAnalysisKind.Competitors);
            var recent = await _repo.RecentPostTitlesAsync(15);

            var user = new StringBuilder();
            user.AppendLine($"تاريخ اليوم: {AppClock.Now:yyyy-MM-dd}");
            user.AppendLine(hint == null ? "طلب الإدارة: لا يوجد موضوع محدد، اختاري الأنسب." : $"طلب الإدارة: {hint}");
            user.AppendLine();
            user.AppendLine(analysis == null
                ? "لا يوجد تقرير من ريم بعد."
                : $"آخر تقرير من ريم عن أرقام الـ CRM ({analysis.CreatedAt:yyyy-MM-dd}):\n{Clip(analysis.Report, 3000)}");
            user.AppendLine();
            if (scan != null)
            {
                user.AppendLine($"آخر تحليل من ريم لرصد المنافسين ({scan.CreatedAt:yyyy-MM-dd}):\n{Clip(scan.Report, 3000)}" +
                    PlaybookFor(PlaybookOf(scan), AiMember.PostCreator));
                user.AppendLine();
            }
            user.AppendLine(recent.Count == 0 ? "لا توجد منشورات سابقة." : "عناوين آخر المنشورات (لا تكرريها):\n- " + string.Join("\n- ", recent));

            var run = await Run(AiMember.PostCreator, "idea", null, AiTeamPrompts.PostCreator, user.ToString() + await DecisionsForAsync(AiMember.PostCreator), AiTeamPrompts.IdeaSchema, 2500, "low");
            if (run.Error != null) return AiTeamResult<AiPostResponse>.Fail(run.Error);
            var idea = run.Json!.Value;

            var post = new AiPost
            {
                TopicHint = hint,
                RequestedById = userId,
                Status = AiPostStatus.WithManager,
            };
            ApplyIdea(post, idea);
            post.Events.Add(new AiPostEvent { Kind = AiPostEventKind.Idea, Member = AiMember.PostCreator, Text = Str(idea, "message") });
            await _repo.AddPostAsync(post);
            await _repo.AddUsageAsync(run.Usage!.WithPost(post.Id));
            return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(post.Id))!);
        }

        public async Task<AiTeamResult<AiPostResponse>> ManagerReviewAsync(int id)
        {
            if (!_model.IsEnabled) return AiTeamResult<AiPostResponse>.Off();
            var post = await _repo.GetPostForUpdateAsync(id);
            if (post == null) return AiTeamResult<AiPostResponse>.Missing();
            if (post.Status != AiPostStatus.WithManager) return AiTeamResult<AiPostResponse>.Fail("This idea is not waiting for the manager.");

            var user = new StringBuilder();
            user.AppendLine(post.Revision == 0 ? "هذه النسخة الأولى من الفكرة." : $"هذه النسخة المعدلة رقم {post.Revision}.");
            if (!string.IsNullOrEmpty(post.TopicHint)) user.AppendLine($"طلب الإدارة الأصلي: {post.TopicHint}");
            if (!string.IsNullOrEmpty(post.OwnerNote)) user.AppendLine($"آخر ملاحظة من الإدارة: {post.OwnerNote}");
            user.AppendLine();
            user.AppendLine(DescribeIdea(post));

            var run = await Run(AiMember.Manager, "review", post.Id, AiTeamPrompts.Manager, user.ToString() + await DecisionsForAsync(AiMember.Manager), AiTeamPrompts.ReviewSchema, 2500, "low");
            if (run.Error != null) return AiTeamResult<AiPostResponse>.Fail(run.Error);
            var review = run.Json!.Value;

            var approve = Str(review, "verdict") == "approve";
            var note = Str(review, "note");
            post.ManagerNote = note;
            post.Status = approve ? AiPostStatus.WithOwner : AiPostStatus.ReturnedByManager;
            post.UpdatedAt = AppClock.Now;
            await _repo.SaveChangesAsync();
            await _repo.AddEventAsync(new AiPostEvent
            {
                PostId = post.Id,
                Kind = approve ? AiPostEventKind.ManagerApproved : AiPostEventKind.ManagerReturned,
                Member = AiMember.Manager,
                Text = note,
            });
            await _repo.AddUsageAsync(run.Usage!);
            return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(post.Id))!);
        }

        public async Task<AiTeamResult<AiPostResponse>> ReviseAsync(int id)
        {
            if (!_model.IsEnabled) return AiTeamResult<AiPostResponse>.Off();
            var post = await _repo.GetPostForUpdateAsync(id);
            if (post == null) return AiTeamResult<AiPostResponse>.Missing();
            if (post.Status is not (AiPostStatus.ReturnedByManager or AiPostStatus.ReturnedByOwner))
                return AiTeamResult<AiPostResponse>.Fail("This idea was not sent back for changes.");

            var byOwner = post.Status == AiPostStatus.ReturnedByOwner;
            var user = new StringBuilder();
            user.AppendLine("الفكرة الحالية:");
            user.AppendLine(DescribeIdea(post));
            user.AppendLine();
            user.AppendLine(byOwner
                ? $"ملاحظات الإدارة (الأهم): {post.OwnerNote}"
                : $"ملاحظات نور المديرة: {post.ManagerNote}");
            if (!string.IsNullOrEmpty(post.TopicHint)) user.AppendLine($"طلب الإدارة الأصلي: {post.TopicHint}");

            var run = await Run(AiMember.PostCreator, "revise", post.Id, AiTeamPrompts.Revise, user.ToString() + await DecisionsForAsync(AiMember.PostCreator), AiTeamPrompts.IdeaSchema, 2500, "low");
            if (run.Error != null) return AiTeamResult<AiPostResponse>.Fail(run.Error);
            var idea = run.Json!.Value;

            ApplyIdea(post, idea);
            post.Revision += 1;
            post.Status = AiPostStatus.WithManager;
            post.UpdatedAt = AppClock.Now;
            await _repo.SaveChangesAsync();
            await _repo.AddEventAsync(new AiPostEvent
            {
                PostId = post.Id,
                Kind = AiPostEventKind.Revision,
                Member = AiMember.PostCreator,
                Text = Str(idea, "message"),
            });
            await _repo.AddUsageAsync(run.Usage!);
            return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(post.Id))!);
        }

        public async Task<AiTeamResult<AiPostResponse>> OwnerDecisionAsync(int id, AiOwnerDecisionDTO dto, string userId)
        {
            var post = await _repo.GetPostForUpdateAsync(id);
            if (post == null) return AiTeamResult<AiPostResponse>.Missing();
            if (post.Status != AiPostStatus.WithOwner) return AiTeamResult<AiPostResponse>.Fail("This idea is not waiting for your decision.");

            var note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();
            if (note?.Length > 2000) return AiTeamResult<AiPostResponse>.Fail("The note is too long (2000 characters at most).");

            AiPostEventKind kind;
            switch ((dto.Decision ?? "").Trim().ToLowerInvariant())
            {
                case "approve":
                    post.Status = AiPostStatus.Approved;
                    kind = AiPostEventKind.OwnerApproved;
                    break;
                case "revise":
                    if (note == null) return AiTeamResult<AiPostResponse>.Fail("Write what should change.");
                    post.Status = AiPostStatus.ReturnedByOwner;
                    kind = AiPostEventKind.OwnerReturned;
                    break;
                case "reject":
                    post.Status = AiPostStatus.Rejected;
                    kind = AiPostEventKind.OwnerRejected;
                    break;
                default:
                    return AiTeamResult<AiPostResponse>.Fail("Unknown decision.");
            }

            if (note != null) post.OwnerNote = note;
            post.UpdatedAt = AppClock.Now;
            await _repo.SaveChangesAsync();
            await _repo.AddEventAsync(new AiPostEvent
            {
                PostId = post.Id,
                Kind = kind,
                Member = null,
                ActorId = userId,
                Text = note ?? "",
            });
            return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(post.Id))!);
        }

        public Task<AiTeamResult<AiPostResponse>> ProduceAsync(int id) => ProduceAsync(id, null);

        // A post straight from a topic (the MCP server's create_post,
        // 2026-12-29): skips Salma's idea and the reviews because the person
        // who asked is the owner; Dana's caption, then the picture on an
        // approved template. It ends Ready: waiting for the owner's review
        // on the website, never published from here.
        public async Task<AiTeamResult<AiPostResponse>> CreatePostFromTopicAsync(string topic, string? template)
        {
            topic = (topic ?? "").Trim();
            if (topic.Length < 3) return AiTeamResult<AiPostResponse>.Fail("Write the post's topic.");
            if (topic.Length > 500) return AiTeamResult<AiPostResponse>.Fail("The topic is too long (500 characters at most).");
            template = string.IsNullOrWhiteSpace(template) ? null : template.Trim();
            if (!_model.IsEnabled) return AiTeamResult<AiPostResponse>.Off();
            if (!_images.IsEnabled)
                return new AiTeamResult<AiPostResponse> { NotConfigured = true, Error = "No Gemini API key is set (Gemini:ApiKey), so no photo can be made." };
            if (await _templates.GetApprovedAsync(template) == null)
                return AiTeamResult<AiPostResponse>.Fail(template == null ? "No post template is approved yet." : "That template has no approved version.");

            var post = new AiPost
            {
                Title = Clip(topic, 300),
                Idea = topic,
                TopicHint = topic,
                Platform = "Instagram",
                Format = "Image",
                Status = AiPostStatus.Approved,
            };
            post.Events.Add(new AiPostEvent { Kind = AiPostEventKind.OwnerApproved, Text = "طلب منشور عبر Claude (MCP): " + topic });
            await _repo.AddPostAsync(post);
            return await ProduceAsync(post.Id, template);
        }

        private async Task<AiTeamResult<AiPostResponse>> ProduceAsync(int id, string? template)
        {
            if (!_model.IsEnabled) return AiTeamResult<AiPostResponse>.Off();
            var post = await _repo.GetPostForUpdateAsync(id);
            if (post == null) return AiTeamResult<AiPostResponse>.Missing();
            if (post.Status != AiPostStatus.Approved) return AiTeamResult<AiPostResponse>.Fail("This idea is not approved yet.");

            var brief = DescribeIdea(post) +
                (string.IsNullOrEmpty(post.ManagerNote) ? "" : $"\nملخص نور للإدارة: {post.ManagerNote}") +
                (string.IsNullOrEmpty(post.OwnerNote) ? "" : $"\nملاحظة الإدارة: {post.OwnerNote}");

            // The two are independent; one after the other keeps the
            // DbContext single-threaded (the model calls are a few seconds each).
            // ريم's market playbook: each one reads her own part.
            var playbook = await LatestPlaybookAsync();
            var copy = await Run(AiMember.Copywriter, "caption", post.Id, AiTeamPrompts.Copywriter, brief + PlaybookFor(playbook, AiMember.Copywriter) + await DecisionsForAsync(AiMember.Copywriter), AiTeamPrompts.CopySchema, 2500, "low");
            if (copy.Error != null) return AiTeamResult<AiPostResponse>.Fail(copy.Error);
            var c = copy.Json!.Value;
            post.Caption = Str(c, "caption");
            post.CallToAction = Clip(Str(c, "callToAction"), 400);
            post.Hashtags = Clip(string.Join(" ", StrArray(c, "hashtags").Select(h => h.Trim().TrimStart('#').Replace(' ', '_')).Where(h => h.Length > 0)), 1000);
            post.Status = AiPostStatus.Ready;
            post.UpdatedAt = AppClock.Now;
            await _repo.SaveChangesAsync();
            await _repo.AddEventAsync(new AiPostEvent { PostId = post.Id, Kind = AiPostEventKind.Caption, Member = AiMember.Copywriter, Text = Str(c, "message") });
            await _repo.AddUsageAsync(copy.Usage!);
            // جود goes straight on to the picture. If it fails the post is still
            // Ready, and the post page offers to try again.
            if (_images.IsEnabled) await MakeImageAsync(post.Id, template: template);
            return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(post.Id))!);
        }

        // ---------- analysis ----------

        public async Task<AiTeamResult<AiAnalysisResponse>> RunAnalysisAsync(string userId)
        {
            if (!_model.IsEnabled) return AiTeamResult<AiAnalysisResponse>.Off();

            var to = AppClock.Now.Date.AddDays(1);
            var from = to.AddDays(-30);
            var stats = await _repo.GetLeadStatsAsync(from, to);

            var data = JsonSerializer.Serialize(new
            {
                period = new { from = from.ToString("yyyy-MM-dd"), to = to.AddDays(-1).ToString("yyyy-MM-dd") },
                leads = stats.Total,
                successes = stats.Successes,
                closedWithoutSuccess = stats.Closed,
                stillOpen = stats.StillOpen,
                previous30Days = new { leads = stats.PreviousPeriodTotal, successes = stats.PreviousPeriodSuccesses },
                byProcedure = stats.ByProcedure.Select(b => new { name = b.Name, leads = b.Leads, successes = b.Successes }),
                bySource = stats.BySource.Select(b => new { name = b.Name, leads = b.Leads, successes = b.Successes }),
                byWeekday = stats.ByWeekday.Select(b => new { day = WeekdayAr(b.Name), leads = b.Leads, successes = b.Successes }),
                topClosedReasons = stats.ClosedReasons.Select(b => new { reason = b.Name, count = b.Leads }),
            }, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

            var user = $"أرقام الـ CRM لآخر 30 يومًا (JSON):\n{data}";
            var run = await Run(AiMember.Analyst, "analysis", null, AiTeamPrompts.Analyst, user + await DecisionsForAsync(AiMember.Analyst), null, 5000, "medium");
            if (run.Error != null) return AiTeamResult<AiAnalysisResponse>.Fail(run.Error);

            var analysis = new AiAnalysis
            {
                Kind = AiAnalysisKind.Leads,
                PeriodFrom = from,
                PeriodTo = to.AddDays(-1),
                Report = run.Text!.Trim(),
                CreatedById = userId,
            };
            await _repo.AddAnalysisAsync(analysis);
            await _repo.AddUsageAsync(run.Usage!);
            return AiTeamResult<AiAnalysisResponse>.Ok(ToResponse(analysis));
        }

        // ---------- the one way to call a model ----------

        private sealed class RunOutcome
        {
            public string? Error { get; set; }
            public string? Text { get; set; }
            public JsonElement? Json { get; set; }
            // Saved by the caller once the post exists (or right away on failure here).
            public AiUsage? Usage { get; set; }
        }

        private static AiTier TierOf(AiMember m) => m is AiMember.Analyst or AiMember.Manager ? AiTier.Smart : AiTier.Fast;

        private static bool runIsStale(AiRun r) =>
            r.Status is AiRunStatus.Queued or AiRunStatus.Running && r.CreatedAt < AppClock.Now - RunTimeout;

        private async Task<RunOutcome> Run(AiMember member, string task, int? postId, string system, string user, string? schema, int maxTokens, string effort, int webSearches = 0,
            IReadOnlyList<AiImageInput>? images = null, bool smart = false)
        {
            var settings = await _repo.GetSettingsAsync();
            var spent = await _repo.SpentSinceAsync(MonthStart);
            if (spent >= settings.MonthlyBudgetUsd)
                return new RunOutcome { Error = $"This month's AI budget ({settings.MonthlyBudgetUsd:0.00} USD) is used up. The team is paused until the 1st, or raise the budget in Settings." };

            var tier = smart ? AiTier.Smart : TierOf(member);
            if (tier == AiTier.Smart && spent >= settings.MonthlyBudgetUsd * DowngradeShare) tier = AiTier.Fast;

            var result = await _model.RunAsync(new AiModelRequest
            {
                Tier = tier,
                System = system + "\n\nمعلومات المستشفى وتعليمات الإدارة:\n" + settings.ClinicBrief,
                User = user,
                JsonSchema = schema,
                MaxTokens = maxTokens,
                Effort = effort,
                MaxWebSearches = webSearches,
                Images = images,
            });

            var usage = new AiUsage
            {
                Member = member,
                Model = result.Model,
                Task = task,
                PostId = postId,
                InputTokens = result.InputTokens,
                OutputTokens = result.OutputTokens,
                CacheReadTokens = result.CacheReadTokens,
                CacheWriteTokens = result.CacheWriteTokens,
                WebSearches = result.WebSearches,
                CostUsd = _model.CostOf(result),
                Failed = !result.Success,
            };

            if (!result.Success)
            {
                await _repo.AddUsageAsync(usage);
                return new RunOutcome { Error = result.Error ?? "The AI model did not answer." };
            }

            if (schema == null) return new RunOutcome { Text = result.Text, Usage = usage };

            try
            {
                using var doc = JsonDocument.Parse(result.Text);
                return new RunOutcome { Json = doc.RootElement.Clone(), Usage = usage };
            }
            catch (JsonException)
            {
                usage.Failed = true;
                await _repo.AddUsageAsync(usage);
                return new RunOutcome { Error = "The AI answer could not be read. Try again." };
            }
        }

        // ---------- helpers ----------

        private static void ApplyIdea(AiPost post, JsonElement idea)
        {
            post.Title = Clip(Str(idea, "title"), 300);
            post.Idea = Str(idea, "idea");
            post.Platform = Clip(Str(idea, "platform"), 40);
            post.Format = Clip(Str(idea, "format"), 40);
            post.Procedure = Clip(Str(idea, "procedure"), 200);
            post.Audience = Clip(Str(idea, "audience"), 400);
            post.Goal = Clip(Str(idea, "goal"), 400);
        }

        private static string DescribeIdea(AiPost p) =>
            $"العنوان: {p.Title}\nالفكرة: {p.Idea}\nالمنصة: {p.Platform}\nالشكل: {p.Format}\n" +
            $"الخدمة: {p.Procedure}\nالجمهور: {p.Audience}\nالهدف: {p.Goal}";

        private static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

        private static List<string> StrArray(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToList()
                : new List<string>();

        private static string Clip(string? s, int max) =>
            string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max];

        private static string WeekdayAr(string dayNumber) => dayNumber switch
        {
            "0" => "الأحد",
            "1" => "الاثنين",
            "2" => "الثلاثاء",
            "3" => "الأربعاء",
            "4" => "الخميس",
            "5" => "الجمعة",
            "6" => "السبت",
            _ => dayNumber,
        };

        private static AiAnalysisResponse ToResponse(AiAnalysis a) => new()
        {
            Id = a.Id,
            Kind = a.Kind,
            PeriodFrom = a.PeriodFrom,
            PeriodTo = a.PeriodTo,
            Report = a.Report,
            CreatedAt = a.CreatedAt,
            Playbook = PlaybookOf(a),
            Style = StyleOf(a),
        };

        private static T Fill<T>(T item, AiPost p) where T : AiPostListItem
        {
            item.Id = p.Id;
            item.Title = p.Title;
            item.Platform = p.Platform;
            item.Format = p.Format;
            item.Procedure = p.Procedure;
            item.RunId = p.RunId;
            item.Status = p.Status;
            item.Revision = p.Revision;
            item.CreatedAt = p.CreatedAt;
            item.UpdatedAt = p.UpdatedAt;
            return item;
        }

        private static AiPostResponse ToResponse(AiPost p)
        {
            var r = Fill(new AiPostResponse(), p);
            r.Idea = p.Idea;
            r.Audience = p.Audience;
            r.Goal = p.Goal;
            r.TopicHint = p.TopicHint;
            r.ManagerNote = p.ManagerNote;
            r.OwnerNote = p.OwnerNote;
            r.Caption = p.Caption;
            r.Hashtags = string.IsNullOrWhiteSpace(p.Hashtags) ? new() : p.Hashtags.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            r.CallToAction = p.CallToAction;
            r.ImageKey = p.ImageKey;
            if (WordsOf(p) is { } w)
            {
                r.Template = w.Template;
                r.TemplateVersion = w.Version;
                r.Line1 = w.Line1;
                r.Line2 = w.Line2;
                r.Category = w.Category;
                r.PhotoPrompt = w.PhotoPrompt;
            }
            r.PublishTo = p.PublishTo;
            r.ScheduledFor = p.ScheduledFor;
            r.PublishedAt = p.PublishedAt;
            r.InstagramPermalink = p.InstagramPermalink;
            r.FacebookPermalink = p.FacebookPermalink;
            r.PublishError = p.PublishError;
            r.Events = p.Events.OrderBy(e => e.Id).Select(e => new AiPostEventResponse
            {
                Id = e.Id,
                Kind = e.Kind,
                Member = e.Member,
                ActorName = e.Actor == null ? null : e.Actor.FullName ?? e.Actor.UserName,
                Text = e.Text,
                CreatedAt = e.CreatedAt,
            }).ToList();
            return r;
        }
    }

    internal static class AiUsageExtensions
    {
        public static AiUsage WithPost(this AiUsage usage, int postId)
        {
            usage.PostId = postId;
            return usage;
        }
    }
}
