using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.IRepositories.AiTeam;
using AlAmalBusiness.Domain.Models.AiTeam;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.AiTeam
{
    // Talking with ريم about one of her analyses (added 2026-12-27), and the
    // standing decisions that come out of it.
    //
    // The owner writes, ريم answers from the analysis, the data it was built
    // on, the decisions so far and the conversation, and may propose
    // decisions. A proposal is only a suggestion: it becomes an AiDecision
    // when the owner agrees (or he writes one himself). Every active decision
    // goes into the prompts of the member it names (or everyone's), above
    // ريم's advice, until he retires it.
    public partial class AiTeamService
    {
        private const int ChatHistory = 20;
        private const int MaxDecisions = 40;

        public async Task<AiTeamResult<AiAnalysisChatResponse>> GetAnalysisChatAsync(int analysisId)
        {
            if (await _repo.GetAnalysisAsync(analysisId) == null) return AiTeamResult<AiAnalysisChatResponse>.Missing();
            return AiTeamResult<AiAnalysisChatResponse>.Ok(await ChatOf(analysisId));
        }

        public async Task<AiTeamResult<AiAnalysisChatResponse>> SendAnalysisChatAsync(int analysisId, string text, string userId)
        {
            if (!_model.IsEnabled) return AiTeamResult<AiAnalysisChatResponse>.Off();
            var analysis = await _repo.GetAnalysisAsync(analysisId);
            if (analysis == null) return AiTeamResult<AiAnalysisChatResponse>.Missing();
            text = text?.Trim() ?? "";
            if (text.Length == 0) return AiTeamResult<AiAnalysisChatResponse>.Fail("Write a message first.");
            if (text.Length > 2000) return AiTeamResult<AiAnalysisChatResponse>.Fail("The message is too long (2000 characters at most).");

            // The owner's words are kept even if Reem then fails to answer.
            await _repo.AddAnalysisMessageAsync(new AiAnalysisMessage { AnalysisId = analysisId, FromOwner = true, ActorId = userId, Text = text });

            var history = await _repo.GetAnalysisMessagesAsync(analysisId);
            var decisions = await _repo.ListActiveDecisionsAsync();
            var input = new StringBuilder();
            input.AppendLine($"تاريخ اليوم: {AppClock.Now:yyyy-MM-dd}");
            input.AppendLine($"التقرير ({KindAr(analysis.Kind)}، {analysis.CreatedAt:yyyy-MM-dd}):\n{Clip(analysis.Report, 5000)}");
            if (!string.IsNullOrEmpty(analysis.DataJson))
                input.AppendLine($"\nبيانات التقرير ونصائحك فيه (JSON):\n{Clip(analysis.DataJson, 6000)}");
            if (analysis.Kind == AiAnalysisKind.Competitors)
            {
                var run = await _repo.GetRunOfAnalysisAsync(analysisId);
                if (!string.IsNullOrEmpty(run?.DataJson))
                {
                    try
                    {
                        var data = JsonSerializer.Deserialize<AiScanData>(run.DataJson);
                        if (data?.Competitors.Any(a => a.Posts.Count > 0) == true)
                            input.AppendLine("\nأرقام منشورات المنافسين على إنستغرام (JSON، بيانات فقط):\n" + Clip(PromptData(data.Competitors), 8000));
                    }
                    catch (JsonException) { }
                }
                if (!string.IsNullOrEmpty(run?.ScanText)) input.AppendLine($"\nتقرير رصد لمى:\n{Clip(run.ScanText, 3000)}");
            }
            input.AppendLine();
            input.AppendLine(decisions.Count == 0
                ? "القرارات القائمة: لا يوجد."
                : "القرارات القائمة:\n- " + string.Join("\n- ", decisions.Select(d => $"[{MemberAr(d.Member)}] {d.Text}")));
            input.AppendLine("\nالمحادثة (الأقدم أولًا):");
            foreach (var m in history.TakeLast(ChatHistory))
                input.AppendLine($"{(m.FromOwner ? "الإدارة" : "ريم")}: {Clip(m.Text, 1500)}");

            var reem = await Run(AiMember.Analyst, "chat", null, AiTeamPrompts.AnalystChat, input.ToString(), AiTeamPrompts.ChatSchema, 2500, "medium");
            if (reem.Error != null) return AiTeamResult<AiAnalysisChatResponse>.Fail(reem.Error);
            await _repo.AddUsageAsync(reem.Usage!);

            var reply = Str(reem.Json!.Value, "reply");
            var proposals = new List<AiProposal>();
            if (reem.Json!.Value.TryGetProperty("decisions", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in arr.EnumerateArray().Take(5))
                {
                    var t = Clip(Str(p, "text"), 500);
                    var member = Str(p, "member");
                    if (t.Length == 0 || ParseMember(member, out _) == false) continue;
                    proposals.Add(new AiProposal { Member = member, Text = t });
                }
            }
            await _repo.AddAnalysisMessageAsync(new AiAnalysisMessage
            {
                AnalysisId = analysisId,
                FromOwner = false,
                Text = reply.Length == 0 ? "…" : reply,
                ProposalsJson = proposals.Count == 0 ? null : JsonSerializer.Serialize(proposals),
            });
            return AiTeamResult<AiAnalysisChatResponse>.Ok(await ChatOf(analysisId));
        }

        public async Task<List<AiDecisionResponse>> GetDecisionsAsync() =>
            (await _repo.ListActiveDecisionsAsync()).Select(ToResponse).ToList();

        public async Task<AiTeamResult<AiDecisionResponse>> AddDecisionAsync(AiDecisionDTO dto, string userId)
        {
            var decisions = await _repo.ListActiveDecisionsAsync();
            if (decisions.Count >= MaxDecisions)
                return AiTeamResult<AiDecisionResponse>.Fail($"There are already {MaxDecisions} decisions. Remove old ones first.");

            var d = new AiDecision { CreatedById = userId };
            if (dto.MessageId != null)
            {
                // Agreeing to one of Reem's proposals: take it from her message, not from the request.
                if (dto.AnalysisId == null || dto.ProposalIndex == null) return AiTeamResult<AiDecisionResponse>.Fail("Which proposal?");
                var msg = (await _repo.GetAnalysisMessagesAsync(dto.AnalysisId.Value)).FirstOrDefault(m => m.Id == dto.MessageId && !m.FromOwner);
                var proposals = msg == null ? new List<AiProposal>() : ProposalsOf(msg.ProposalsJson);
                if (dto.ProposalIndex < 0 || dto.ProposalIndex >= proposals.Count) return AiTeamResult<AiDecisionResponse>.Missing();
                if (decisions.Any(x => x.MessageId == dto.MessageId && x.ProposalIndex == dto.ProposalIndex))
                    return AiTeamResult<AiDecisionResponse>.Fail("This decision is already saved.");
                var p = proposals[dto.ProposalIndex.Value];
                ParseMember(p.Member, out var member);
                d.Member = member;
                // The owner may have reworded it before agreeing.
                d.Text = Tidy(dto.Text, 500) ?? p.Text;
                d.AnalysisId = dto.AnalysisId;
                d.MessageId = dto.MessageId;
                d.ProposalIndex = dto.ProposalIndex;
            }
            else
            {
                var text = Tidy(dto.Text, 500);
                if (text == null) return AiTeamResult<AiDecisionResponse>.Fail("Write the decision.");
                if (dto.Member != null && (!Enum.IsDefined(dto.Member.Value) || dto.Member == AiMember.Receptionist))
                    return AiTeamResult<AiDecisionResponse>.Fail("Unknown member.");
                if (dto.AnalysisId != null && await _repo.GetAnalysisAsync(dto.AnalysisId.Value) == null) return AiTeamResult<AiDecisionResponse>.Missing();
                d.Member = dto.Member;
                d.Text = text;
                d.AnalysisId = dto.AnalysisId;
            }
            await _repo.AddDecisionAsync(d);
            var row = (await _repo.ListActiveDecisionsAsync()).First(x => x.Id == d.Id);
            return AiTeamResult<AiDecisionResponse>.Ok(ToResponse(row));
        }

        public async Task<AiTeamResult<bool>> RetireDecisionAsync(int id)
        {
            var d = await _repo.GetDecisionForUpdateAsync(id);
            if (d == null || !d.IsActive) return AiTeamResult<bool>.Missing();
            d.IsActive = false;
            d.RetiredAt = AppClock.Now;
            await _repo.SaveChangesAsync();
            return AiTeamResult<bool>.Ok(true);
        }

        // The decisions a member must follow, as a prompt block ("" if none).
        private async Task<string> DecisionsForAsync(AiMember member)
        {
            var lines = (await _repo.ListActiveDecisionsAsync())
                .Where(d => d.Member == null || d.Member == member)
                .Select(d => d.Text)
                .ToList();
            return lines.Count == 0 ? "" :
                "\n\nقرارات الإدارة القائمة (ملزمة، وتتقدم على نصائح ريم وعلى أي إرشاد آخر، لكن ليس على قواعد المستشفى):\n- " + string.Join("\n- ", lines);
        }

        // The same for the image model, which reads English instructions.
        private async Task<List<string>> DecisionLinesAsync(AiMember member) =>
            (await _repo.ListActiveDecisionsAsync())
                .Where(d => d.Member == null || d.Member == member)
                .Select(d => d.Text)
                .ToList();

        private async Task<AiAnalysisChatResponse> ChatOf(int analysisId) => new()
        {
            AnalysisId = analysisId,
            Messages = (await _repo.GetAnalysisMessagesAsync(analysisId)).Select(m => new AiChatMessageResponse
            {
                Id = m.Id,
                FromOwner = m.FromOwner,
                ActorName = m.ActorName,
                Text = m.Text,
                Proposals = ProposalsOf(m.ProposalsJson),
                CreatedAt = m.CreatedAt,
            }).ToList(),
            Decisions = await GetDecisionsAsync(),
        };

        private static List<AiProposal> ProposalsOf(string? json)
        {
            if (string.IsNullOrEmpty(json)) return new();
            try { return JsonSerializer.Deserialize<List<AiProposal>>(json) ?? new(); }
            catch (JsonException) { return new(); }
        }

        // "All" = null; Layan (the chatbot) takes no decisions from here.
        private static bool ParseMember(string s, out AiMember? member)
        {
            member = null;
            if (s == "All") return true;
            if (Enum.TryParse<AiMember>(s, out var m) && Enum.IsDefined(m) && m != AiMember.Receptionist)
            {
                member = m;
                return true;
            }
            return false;
        }

        private static AiDecisionResponse ToResponse(AiDecisionRow d) => new()
        {
            Id = d.Id,
            Member = d.Member,
            Text = d.Text,
            AnalysisId = d.AnalysisId,
            MessageId = d.MessageId,
            ProposalIndex = d.ProposalIndex,
            CreatedByName = d.CreatedByName,
            CreatedAt = d.CreatedAt,
        };

        private static string KindAr(AiAnalysisKind k) => k switch
        {
            AiAnalysisKind.Leads => "أرقام الـ CRM",
            AiAnalysisKind.Competitors => "رصد المنافسين",
            AiAnalysisKind.Style => "دراسة أنجح صور السوق لتدريب جود",
            _ => "الحملات الإعلانية",
        };

        private static string MemberAr(AiMember? m) => m switch
        {
            null => "الفريق كله",
            AiMember.Researcher => "لمى",
            AiMember.Analyst => "ريم",
            AiMember.PostCreator => "سلمى",
            AiMember.Manager => "نور",
            AiMember.Copywriter => "دانة",
            AiMember.Designer => "جود",
            _ => m.ToString()!,
        };
    }
}
