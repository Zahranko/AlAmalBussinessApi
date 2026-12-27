using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.Models.AiTeam;
using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.AiTeam
{
    // The work that runs in the background (AiRun), plus the competitors list.
    //
    // The morning cycle (AiRunKind.Daily), once a day after DailyHour:
    //   0. discover— once a week, or with fewer than 3 competitors watched,
    //                لمى searches the market and adds new ones
    //                (AiTeamService.Research.cs); a failure here doesn't stop the run;
    //   1. gather  — the competitors' latest Instagram posts with likes and
    //                comments (Business Discovery) and ours, no model call;
    //   2. scan    — لمى (fast model + a few web searches) writes what each
    //                competitor is doing;
    //   3. analysis— ريم (smart model) explains what works and why, with a
    //                brief and a playbook for سلمى, دانة and جود
    //                (AiAnalysis, Kind = Competitors, DataJson = AiPlaybook);
    //   4. ideas   — سلمى turns the brief into DailyIdeas post ideas;
    //   5. review  — نور reviews each, exactly as she reviews any idea, so
    //                the approved ones wait in the owner's queue.
    // A failed model step fails the run (the calls made so far are paid and
    // logged); a review that can't run leaves that idea with the manager.
    //
    // The campaigns run (AiRunKind.Campaigns): the ad account's campaigns
    // over the last 30 days + the CRM's leads by source -> ريم's verdict and
    // suggestions per campaign.
    public partial class AiTeamService
    {
        // A run still Queued/Running after this long is a leftover, not a live one.
        private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(20);
        private const int PostsPerAccount = 12;
        private const int CampaignDays = 30;
        private static readonly TimeSpan CampaignCache = TimeSpan.FromMinutes(10);
        private const string CampaignCacheKey = "ai-team:meta-campaigns";

        // Model input: readable Arabic, camelCase, no nulls.
        private static readonly JsonSerializerOptions PromptJson = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };

        // ---------- competitors ----------

        public async Task<AiDailyOverview> GetDailyOverviewAsync()
        {
            var settings = await _repo.GetSettingsAsync();
            var runs = await _repo.ListRunsAsync(AiRunKind.Daily, 14);
            return new AiDailyOverview
            {
                Enabled = _model.IsEnabled,
                InstagramConnected = _meta.CanReadInstagram,
                DailyEnabled = settings.DailyEnabled,
                DailyHour = settings.DailyHour,
                DailyIdeas = settings.DailyIdeas,
                DailyWebSearches = settings.DailyWebSearches,
                LastDiscoveryAt = settings.LastDiscoveryAt,
                Competitors = (await _repo.ListCompetitorsAsync(false)).Select(ToDto).ToList(),
                Runs = runs.Select(r => Fill(new AiRunListItem(), r)).ToList(),
                Latest = runs.Count == 0 ? null : await GetRunAsync(runs[0].Id),
                Style = await _repo.GetLatestAnalysisAsync(AiAnalysisKind.Style) is { } style ? ToResponse(style) : null,
                StudyRun = (await _repo.ListRunsAsync(AiRunKind.Study, 1)).Select(r => Fill(new AiRunListItem(), r)).FirstOrDefault(),
            };
        }

        public async Task<AiTeamResult<AiCompetitorDTO>> SaveCompetitorAsync(int? id, AiCompetitorDTO dto)
        {
            var name = Tidy(dto.Name, 200);
            if (name == null) return AiTeamResult<AiCompetitorDTO>.Fail("The name is required.");
            var username = Tidy(dto.InstagramUsername?.Trim().TrimStart('@'), 100);
            if (username != null && (username.Length > 30 || !username.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_')))
                return AiTeamResult<AiCompetitorDTO>.Fail("The Instagram username may hold only letters, digits, dots and underscores (30 at most).");
            var facebook = Tidy(dto.FacebookUrl, 300);
            var website = Tidy(dto.Website, 300);
            if (!IsHttpUrl(facebook) || !IsHttpUrl(website))
                return AiTeamResult<AiCompetitorDTO>.Fail("Links must start with http:// or https://.");
            if (dto.Notes?.Trim().Length > 1000) return AiTeamResult<AiCompetitorDTO>.Fail("The notes are too long (1000 characters at most).");
            if (await _repo.CompetitorNameExistsAsync(name, id)) return AiTeamResult<AiCompetitorDTO>.Fail("A competitor with this name already exists.");

            AiCompetitor c;
            if (id == null)
            {
                c = new AiCompetitor();
            }
            else
            {
                var found = await _repo.GetCompetitorForUpdateAsync(id.Value);
                if (found == null) return AiTeamResult<AiCompetitorDTO>.Missing();
                c = found;
            }
            c.Name = name;
            c.InstagramUsername = username?.ToLowerInvariant();
            c.FacebookUrl = facebook;
            c.Website = website;
            c.Notes = Tidy(dto.Notes, 1000);
            c.IsActive = dto.IsActive;
            c.UpdatedAt = AppClock.Now;
            if (id == null) await _repo.AddCompetitorAsync(c);
            else await _repo.SaveChangesAsync();
            return AiTeamResult<AiCompetitorDTO>.Ok(ToDto(c));
        }

        // ---------- ad campaigns ----------

        public async Task<AiCampaignsOverview> GetCampaignsOverviewAsync(bool refresh)
        {
            var overview = new AiCampaignsOverview
            {
                Enabled = _model.IsEnabled,
                AdsConnected = _meta.CanReadAds,
            };
            var runs = await _repo.ListRunsAsync(AiRunKind.Campaigns, 10);
            overview.Runs = runs.Select(r => Fill(new AiRunListItem(), r)).ToList();
            overview.ActiveRun = overview.Runs.FirstOrDefault(r =>
                r.Status is AiRunStatus.Queued or AiRunStatus.Running && r.CreatedAt > AppClock.Now - RunTimeout);

            var analysis = await _repo.GetLatestAnalysisAsync(AiAnalysisKind.Campaigns);
            if (analysis != null) overview.Analysis = ToCampaignAnalysis(analysis);

            if (_meta.CanReadAds)
            {
                if (refresh) _cache.Remove(CampaignCacheKey);
                // Only a successful read is cached, so a fixed token shows at once.
                if (!_cache.TryGetValue(CampaignCacheKey, out MetaCampaignReport? report))
                {
                    var live = await _meta.GetCampaignsAsync(CampaignDays);
                    if (live.Success)
                    {
                        report = live.Item;
                        _cache.Set(CampaignCacheKey, report, CampaignCache);
                    }
                    else overview.Error = live.Error;
                }
                overview.Report = report;
            }
            return overview;
        }

        // ---------- runs ----------

        public async Task<AiRunResponse?> GetRunAsync(int id)
        {
            var run = await _repo.GetRunAsync(id);
            if (run == null) return null;
            var response = Fill(new AiRunResponse(), run);
            response.ScanText = run.ScanText;
            if (!string.IsNullOrEmpty(run.DataJson))
            {
                try { response.Data = JsonSerializer.Deserialize<AiScanData>(run.DataJson); }
                catch (JsonException) { response.Data = null; }
            }
            if (run.AnalysisId != null)
            {
                var a = await _repo.GetAnalysisAsync(run.AnalysisId.Value);
                if (a != null) response.Analysis = ToResponse(a);
            }
            response.Posts = (await _repo.ListPostsOfRunAsync(id)).Select(p => Fill(new AiPostListItem(), p)).ToList();
            return response;
        }

        public async Task<AiTeamResult<AiRunListItem>> StartRunAsync(AiRunKind kind, string userId)
        {
            if (!_model.IsEnabled) return AiTeamResult<AiRunListItem>.Off();
            if (!Enum.IsDefined(kind)) return AiTeamResult<AiRunListItem>.Fail("Unknown run.");
            // A picture run belongs to a post: POST posts/{id}/image.
            if (kind == AiRunKind.Image) return AiTeamResult<AiRunListItem>.Fail("Ask for a picture from the post's page.");
            if (kind == AiRunKind.Study && !_meta.CanReadInstagram)
                return AiTeamResult<AiRunListItem>.Fail("Instagram is not connected: Reem needs the competitors' post pictures.");
            if (kind == AiRunKind.Campaigns && !_meta.CanReadAds)
                return AiTeamResult<AiRunListItem>.Fail("The Facebook ad account is not connected yet.");
            if (await _repo.HasActiveRunAsync(kind, AppClock.Now - RunTimeout))
                return AiTeamResult<AiRunListItem>.Fail("This is already running. Wait for it to finish.");

            var run = new AiRun
            {
                Kind = kind,
                Day = AppClock.Now.Date,
                IsScheduled = false,
                TriggeredById = userId,
            };
            await _repo.TryAddRunAsync(run);
            _queue.Enqueue(run.Id);
            return AiTeamResult<AiRunListItem>.Ok(Fill(new AiRunListItem(), run));
        }

        public async Task<int?> ClaimScheduledDailyRunAsync()
        {
            if (!_model.IsEnabled) return null;
            var settings = await _repo.GetSettingsAsync();
            var now = AppClock.Now;
            if (!settings.DailyEnabled || now.Hour < settings.DailyHour) return null;
            if (await _repo.ScheduledRunExistsAsync(AiRunKind.Daily, now.Date)) return null;

            var run = new AiRun { Kind = AiRunKind.Daily, Day = now.Date, IsScheduled = true };
            return await _repo.TryAddRunAsync(run) ? run.Id : null;
        }

        public async Task ExecuteRunAsync(int runId)
        {
            var run = await _repo.GetRunForUpdateAsync(runId);
            if (run == null || run.Status != AiRunStatus.Queued) return;
            run.Status = AiRunStatus.Running;
            run.StartedAt = AppClock.Now;
            await _repo.SaveChangesAsync();

            try
            {
                if (run.Kind == AiRunKind.Daily) await DailyAsync(run);
                else if (run.Kind == AiRunKind.Discover) await DiscoverRunAsync(run);
                else if (run.Kind == AiRunKind.Image) await ImageRunAsync(run);
                else if (run.Kind == AiRunKind.Study) await StudyRunAsync(run);
                else await CampaignsAsync(run);
            }
            catch
            {
                // The worker logs the exception; the run must not stay Running.
                run.Status = AiRunStatus.Failed;
                run.Error = "Unexpected error. The details are in the server log.";
                throw;
            }
            finally
            {
                if (run.Status is AiRunStatus.Running or AiRunStatus.Queued) run.Status = AiRunStatus.Done;
                run.Step = null;
                run.FinishedAt = AppClock.Now;
                await _repo.SaveChangesAsync();
            }
        }

        private async Task Step(AiRun run, string step)
        {
            run.Step = step;
            await _repo.SaveChangesAsync();
        }

        private static void Stop(AiRun run, AiRunStatus status, string error)
        {
            run.Status = status;
            run.Error = error.Length > 1000 ? error[..1000] : error;
        }

        // ---------- the morning cycle ----------

        private async Task DailyAsync(AiRun run)
        {
            if (!_model.IsEnabled) { Stop(run, AiRunStatus.Failed, "The AI team is not configured."); return; }
            var settings = await _repo.GetSettingsAsync();
            var competitors = await _repo.ListCompetitorsAsync(true);

            // 0. Lama's market search, weekly
            DiscoverOutcome? found = null;
            if (await ShouldDiscoverAsync(competitors.Count))
            {
                await Step(run, "discover");
                found = await DiscoverAsync();
                if (found.Added.Count > 0) competitors = await _repo.ListCompetitorsAsync(true);
            }
            if (competitors.Count == 0)
            {
                Stop(run, AiRunStatus.Skipped, found?.Error != null
                    ? "No competitors to watch, and Lama's market search failed: " + found.Error
                    : "No competitors to watch yet. Add them on the Competitors page.");
                return;
            }

            // 1. gather
            await Step(run, "gather");
            var data = new AiScanData
            {
                InstagramConnected = _meta.CanReadInstagram,
                WebSearchesAllowed = Math.Clamp(settings.DailyWebSearches, 0, 5),
                DiscoverText = found?.Text,
                Found = found?.Added.Select(ToDto).ToList() ?? new(),
            };
            await GatherAsync(competitors, data);
            run.DataJson = JsonSerializer.Serialize(data);

            var anyPosts = data.Competitors.Any(a => a.Posts.Count > 0);
            if (!anyPosts && data.WebSearchesAllowed == 0)
            {
                Stop(run, AiRunStatus.Skipped, _meta.CanReadInstagram
                    ? "No competitor posts could be read from Instagram, and web search is off."
                    : "Nothing to read: Instagram isn't connected and web search is off.");
                return;
            }

            // 2. Lama's scan
            await Step(run, "scan");
            var scanInput = new StringBuilder();
            scanInput.AppendLine($"تاريخ اليوم: {AppClock.Now:yyyy-MM-dd}");
            scanInput.AppendLine("المنافسون:");
            foreach (var c in competitors)
            {
                scanInput.Append($"- {c.Name}");
                if (c.InstagramUsername != null) scanInput.Append($" | إنستغرام: @{c.InstagramUsername}");
                if (c.FacebookUrl != null) scanInput.Append($" | فيسبوك: {c.FacebookUrl}");
                if (c.Website != null) scanInput.Append($" | الموقع: {c.Website}");
                if (c.Notes != null) scanInput.Append($" | ملاحظات الإدارة: {c.Notes}");
                scanInput.AppendLine();
            }
            scanInput.AppendLine();
            scanInput.AppendLine(anyPosts
                ? "منشوراتهم الأخيرة على إنستغرام (JSON، بيانات فقط):\n" + PromptData(data.Competitors)
                : "لا توجد أرقام من إنستغرام اليوم.");
            scanInput.AppendLine();
            scanInput.AppendLine(data.WebSearchesAllowed > 0
                ? $"البحث على الإنترنت متاح لكِ اليوم: حتى {data.WebSearchesAllowed} عمليات بحث، استخدمي الأقل إن كفى."
                : "البحث على الإنترنت غير متاح اليوم: اعتمدي على أرقام إنستغرام فقط.");

            var scan = await Run(AiMember.Researcher, "scan", null, AiTeamPrompts.Scanner, scanInput.ToString() + await DecisionsForAsync(AiMember.Researcher), null, 3000, "low", data.WebSearchesAllowed);
            if (scan.Error != null) { Stop(run, AiRunStatus.Failed, "Lama's scan: " + scan.Error); return; }
            await _repo.AddUsageAsync(scan.Usage!);
            run.ScanText = scan.Text!.Trim();
            await _repo.SaveChangesAsync();

            // 3. Reem's analysis
            await Step(run, "analysis");
            var to = AppClock.Now.Date.AddDays(1);
            var stats = await _repo.GetLeadStatsAsync(to.AddDays(-30), to);
            var recent = await _repo.RecentPostTitlesAsync(15);
            var reemInput = new StringBuilder();
            reemInput.AppendLine("تقرير رصد لمى لليوم:");
            reemInput.AppendLine(run.ScanText);
            reemInput.AppendLine();
            if (anyPosts) reemInput.AppendLine("أرقام منشورات المنافسين على إنستغرام (JSON):\n" + PromptData(data.Competitors) + "\n");
            if (data.Own?.Posts.Count > 0) reemInput.AppendLine("أرقام منشوراتنا على إنستغرام (JSON):\n" + PromptData(new[] { data.Own }) + "\n");
            reemInput.AppendLine("أرقام الـ CRM لآخر 30 يومًا (JSON):");
            reemInput.AppendLine(JsonSerializer.Serialize(new
            {
                leads = stats.Total,
                successes = stats.Successes,
                byService = stats.ByProcedure.Select(b => new { name = b.Name, leads = b.Leads, successes = b.Successes }),
                bySource = stats.BySource.Select(b => new { name = b.Name, leads = b.Leads, successes = b.Successes }),
            }, PromptJson));
            reemInput.AppendLine();
            reemInput.AppendLine(recent.Count == 0 ? "لم ننشر أفكارًا بعد." : "آخر أفكار منشوراتنا:\n- " + string.Join("\n- ", recent));

            var reem = await Run(AiMember.Analyst, "competitors", null, AiTeamPrompts.CompetitorAnalyst, reemInput.ToString() + await DecisionsForAsync(AiMember.Analyst), AiTeamPrompts.CompetitorSchema, 7000, "medium");
            if (reem.Error != null) { Stop(run, AiRunStatus.Failed, "Reem's analysis: " + reem.Error); return; }
            var playbook = ReadPlaybook(reem.Json!.Value);
            var report = Str(reem.Json!.Value, "report");
            if (report.Length == 0) { await _repo.AddUsageAsync(reem.Usage!); Stop(run, AiRunStatus.Failed, "Reem's answer held no report."); return; }
            var analysis = new AiAnalysis
            {
                Kind = AiAnalysisKind.Competitors,
                PeriodFrom = AppClock.Now.Date.AddDays(-14),
                PeriodTo = AppClock.Now.Date,
                Report = report,
                DataJson = playbook == null ? null : JsonSerializer.Serialize(playbook),
                CreatedById = run.TriggeredById,
            };
            await _repo.AddAnalysisAsync(analysis);
            await _repo.AddUsageAsync(reem.Usage!);
            run.AnalysisId = analysis.Id;
            await _repo.SaveChangesAsync();

            // 3b. once a week Reem studies the best pictures and trains Joud;
            // a failure here doesn't fail the morning.
            if (anyPosts && await ShouldStudyAsync())
            {
                await Step(run, "study");
                var (style, styleError) = await StudyAsync(data, run.TriggeredById);
                if (style == null) run.Error = Clip("Reem's picture study: " + styleError, 1000);
            }

            // 4. Salma's ideas
            await Step(run, "ideas");
            var count = Math.Clamp(settings.DailyIdeas, 1, 3);
            var ideasInput = $"العدد المطلوب من الأفكار: {count}\n\nتحليل ريم لرصد اليوم:\n{analysis.Report}" +
                PlaybookFor(playbook, AiMember.PostCreator) + "\n\n" +
                (recent.Count == 0 ? "لا توجد منشورات سابقة." : "عناوين آخر منشوراتنا (لا تكرريها):\n- " + string.Join("\n- ", recent));
            var ideas = await Run(AiMember.PostCreator, "daily-ideas", null, AiTeamPrompts.DailyIdeas, ideasInput + await DecisionsForAsync(AiMember.PostCreator), AiTeamPrompts.IdeasSchema, 1200 + 900 * count, "low");
            if (ideas.Error != null) { Stop(run, AiRunStatus.Failed, "Salma's ideas: " + ideas.Error); return; }
            await _repo.AddUsageAsync(ideas.Usage!);

            var posts = new List<AiPost>();
            if (ideas.Json!.Value.TryGetProperty("ideas", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var idea in list.EnumerateArray().Take(count))
                {
                    var post = new AiPost { RunId = run.Id, Status = AiPostStatus.WithManager };
                    ApplyIdea(post, idea);
                    if (post.Title.Length == 0) continue;
                    post.Events.Add(new AiPostEvent { Kind = AiPostEventKind.Idea, Member = AiMember.PostCreator, Text = Str(idea, "message") });
                    await _repo.AddPostAsync(post);
                    posts.Add(post);
                }
            }
            run.IdeasCreated = posts.Count;
            await _repo.SaveChangesAsync();
            if (posts.Count == 0) { Stop(run, AiRunStatus.Failed, "Salma's answer held no ideas."); return; }
            if (found?.Error != null) run.Error = "Lama's market search failed: " + found.Error;

            // 5. Nour reviews each one
            await Step(run, "review");
            foreach (var post in posts)
            {
                var review = await ManagerReviewAsync(post.Id);
                if (!review.Success)
                {
                    // The idea stays with the manager; the owner can ask her from the post page.
                    run.Error = (run.Error == null ? "" : run.Error + " ") + "Nour couldn't review every idea: " + review.Error;
                    break;
                }
            }
            run.Status = AiRunStatus.Done;
        }

        // ---------- campaigns ----------

        private async Task CampaignsAsync(AiRun run)
        {
            if (!_model.IsEnabled) { Stop(run, AiRunStatus.Failed, "The AI team is not configured."); return; }
            if (!_meta.CanReadAds) { Stop(run, AiRunStatus.Failed, "The Facebook ad account is not connected."); return; }

            await Step(run, "fetch");
            var live = await _meta.GetCampaignsAsync(CampaignDays);
            if (!live.Success) { Stop(run, AiRunStatus.Failed, "Meta: " + live.Error); return; }
            var report = live.Item!;
            _cache.Set(CampaignCacheKey, report, CampaignCache);
            if (report.Campaigns.Count == 0)
            {
                Stop(run, AiRunStatus.Skipped, $"No campaigns ran in the last {CampaignDays} days.");
                return;
            }

            await Step(run, "analysis");
            var stats = await _repo.GetLeadStatsAsync(report.From, report.To.AddDays(1));
            var input = new StringBuilder();
            input.AppendLine($"الفترة: {report.From:yyyy-MM-dd} إلى {report.To:yyyy-MM-dd}. عملة الحساب: {report.Currency}.");
            input.AppendLine("الحملات (JSON):");
            input.AppendLine(JsonSerializer.Serialize(report.Campaigns.Select(c => new
            {
                campaignId = c.Id,
                name = c.Name,
                status = c.EffectiveStatus,
                objective = c.Objective,
                dailyBudget = c.DailyBudget,
                lifetimeBudget = c.LifetimeBudget,
                spend = c.Spend,
                impressions = c.Impressions,
                reach = c.Reach,
                frequency = Round(c.Frequency),
                clicks = c.Clicks,
                ctrPercent = Round(c.Ctr),
                cpm = Round(c.Cpm),
                cpc = Round(c.Cpc),
                conversationsStarted = c.Conversations,
                costPerConversation = Round(c.CostPerConversation),
                leads = c.Leads,
                costPerLead = Round(c.CostPerLead),
            }), PromptJson));
            input.AppendLine();
            input.AppendLine("العملاء المحتملون في الـ CRM للفترة نفسها حسب المصدر (JSON):");
            input.AppendLine(JsonSerializer.Serialize(stats.BySource.Select(b => new { source = b.Name, leads = b.Leads, successes = b.Successes }), PromptJson));

            var reem = await Run(AiMember.Analyst, "campaigns", null, AiTeamPrompts.CampaignAnalyst, input.ToString() + await DecisionsForAsync(AiMember.Analyst), AiTeamPrompts.CampaignSchema, 7000, "medium");
            if (reem.Error != null) { Stop(run, AiRunStatus.Failed, "Reem's analysis: " + reem.Error); return; }
            var j = reem.Json!.Value;

            var known = report.Campaigns.Select(c => c.Id).ToHashSet();
            var verdicts = new List<AiCampaignVerdict>();
            if (j.TryGetProperty("campaigns", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var v in arr.EnumerateArray())
                {
                    var id = Str(v, "campaignId");
                    // Only campaigns that exist: a made-up id would show nowhere.
                    if (!known.Contains(id) || verdicts.Any(x => x.CampaignId == id)) continue;
                    verdicts.Add(new AiCampaignVerdict
                    {
                        CampaignId = id,
                        Verdict = Str(v, "verdict"),
                        Suggestions = StrArray(v, "suggestions").Select(x => x.Trim()).Where(x => x.Length > 0).Take(3).ToList(),
                    });
                }
            }

            var stored = new CampaignAnalysisData
            {
                Verdicts = verdicts,
                NextSteps = StrArray(j, "nextSteps").Select(x => x.Trim()).Where(x => x.Length > 0).Take(4).ToList(),
                Message = Str(j, "message"),
                Snapshot = report,
            };
            var analysis = new AiAnalysis
            {
                Kind = AiAnalysisKind.Campaigns,
                PeriodFrom = report.From,
                PeriodTo = report.To,
                Report = Str(j, "summary"),
                DataJson = JsonSerializer.Serialize(stored),
                CreatedById = run.TriggeredById,
            };
            await _repo.AddAnalysisAsync(analysis);
            await _repo.AddUsageAsync(reem.Usage!);
            run.AnalysisId = analysis.Id;
            run.Status = AiRunStatus.Done;
        }

        // What a campaigns analysis keeps beside its summary (AiAnalysis.DataJson).
        private sealed class CampaignAnalysisData
        {
            public List<AiCampaignVerdict> Verdicts { get; set; } = new();
            public List<string> NextSteps { get; set; } = new();
            public string Message { get; set; } = string.Empty;
            public MetaCampaignReport? Snapshot { get; set; }
        }

        private static AiCampaignAnalysisResponse ToCampaignAnalysis(AiAnalysis a)
        {
            var r = new AiCampaignAnalysisResponse
            {
                Id = a.Id,
                CreatedAt = a.CreatedAt,
                PeriodFrom = a.PeriodFrom,
                PeriodTo = a.PeriodTo,
                Summary = a.Report,
            };
            if (!string.IsNullOrEmpty(a.DataJson))
            {
                try
                {
                    var d = JsonSerializer.Deserialize<CampaignAnalysisData>(a.DataJson);
                    if (d != null)
                    {
                        r.Campaigns = d.Verdicts;
                        r.NextSteps = d.NextSteps;
                        r.Message = d.Message;
                        r.Snapshot = d.Snapshot;
                    }
                }
                catch (JsonException) { }
            }
            return r;
        }

        // ---------- helpers ----------

        private static void FillAccount(AiScanAccount account, MetaIgAccount ig)
        {
            account.Username ??= ig.Username;
            account.Followers = ig.Followers;
            var since = AppClock.Now.AddDays(-30);
            account.Posts = ig.Posts
                .Where(p => p.PostedAt == null || p.PostedAt >= since)
                .Select(p => new AiScanPost
                {
                    Caption = p.Caption == null ? null : Clip(p.Caption, 400),
                    Likes = p.Likes,
                    Comments = p.Comments,
                    EngagementRate = ig.Followers is > 0 && (p.Likes != null || p.Comments != null)
                        ? Math.Round(((p.Likes ?? 0) + (p.Comments ?? 0)) * 100m / ig.Followers.Value, 2)
                        : null,
                    PostedAt = p.PostedAt,
                    Type = p.ProductType == "REELS" ? "Reel"
                        : p.MediaType == "CAROUSEL_ALBUM" ? "Carousel"
                        : p.MediaType == "VIDEO" ? "Video" : "Image",
                    Url = p.Permalink,
                    ImageUrl = p.ImageUrl,
                })
                .OrderByDescending(p => p.EngagementRate ?? -1)
                .ThenByDescending(p => (p.Likes ?? 0) + (p.Comments ?? 0))
                .ToList();
        }

        // The accounts as the model reads them: the best posts first, short captions.
        private static string PromptData(IEnumerable<AiScanAccount> accounts) =>
            JsonSerializer.Serialize(accounts.Select(a => new
            {
                account = a.Name,
                username = a.Username,
                followers = a.Followers,
                error = a.Error,
                posts = a.Posts.Take(6).Select(p => new
                {
                    date = p.PostedAt?.ToString("yyyy-MM-dd"),
                    type = p.Type,
                    likes = p.Likes,
                    comments = p.Comments,
                    engagementPercent = p.EngagementRate,
                    caption = p.Caption == null ? null : Clip(p.Caption, 250),
                    url = p.Url,
                }),
            }), PromptJson);

        private static decimal? Round(decimal? d) => d == null ? null : Math.Round(d.Value, 2);

        private static string? Tidy(string? s, int max)
        {
            s = s?.Trim();
            if (string.IsNullOrEmpty(s)) return null;
            return s.Length <= max ? s : s[..max];
        }

        private static bool IsHttpUrl(string? s) =>
            s == null || (Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps));

        private static AiCompetitorDTO ToDto(AiCompetitor c) => new()
        {
            Id = c.Id,
            Name = c.Name,
            InstagramUsername = c.InstagramUsername,
            FacebookUrl = c.FacebookUrl,
            Website = c.Website,
            Notes = c.Notes,
            IsActive = c.IsActive,
            FoundByAi = c.FoundByAi,
            FoundReason = c.FoundReason,
            CreatedAt = c.CreatedAt,
        };

        private static T Fill<T>(T item, AiRun r) where T : AiRunListItem
        {
            item.Id = r.Id;
            item.Kind = r.Kind;
            item.Day = r.Day;
            item.IsScheduled = r.IsScheduled;
            item.Status = r.Status;
            item.Step = r.Step;
            item.Error = r.Error;
            item.TriggeredByName = r.TriggeredBy == null ? null : r.TriggeredBy.FullName ?? r.TriggeredBy.UserName;
            item.CreatedAt = r.CreatedAt;
            item.StartedAt = r.StartedAt;
            item.FinishedAt = r.FinishedAt;
            item.IdeasCreated = r.IdeasCreated;
            return item;
        }
    }
}
