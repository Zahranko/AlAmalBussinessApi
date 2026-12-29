using AlAmalBusiness.Application.DTOs.AiTeam;
using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.Models.AiTeam;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.AiTeam
{
    // جود's image and سلمى's publishing (added 2026-12-26).
    //
    // A Ready post gets an image from جود (Gemini, with the logo, also made
    // automatically at the end of Produce). The owner then posts it now or
    // at a time: Ready -> Scheduled -> Publishing -> Published, or straight
    // Ready -> Publishing. Every move into Publishing is a conditional UPDATE
    // (TryMovePostStatusAsync), so two clicks, the worker and the second
    // blue/green instance can never post the same thing twice. When every
    // target fails the post goes back to Ready with Meta's words in
    // PublishError; when one of two fails it is still Published (it is live
    // somewhere, and posting again would duplicate it) and the error says
    // which side is missing.
    public partial class AiTeamService
    {
        private static readonly string[] Targets = ["Instagram", "Facebook", "Both"];
        // Instagram's caption limit and hashtag cap.
        private const int CaptionMax = 2200;
        private const int HashtagMax = 30;
        private static readonly TimeSpan ScheduleAhead = TimeSpan.FromDays(60);

        public async Task<AiTeamResult<AiPostResponse>> PublishAsync(int id, AiPublishDTO dto, string userId)
        {
            var target = Targets.FirstOrDefault(t => string.Equals(t, dto.Target?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target == null) return AiTeamResult<AiPostResponse>.Fail("Pick where to post: Instagram, Facebook or both.");
            if (!_meta.CanPublish) return AiTeamResult<AiPostResponse>.Fail("Instagram and Facebook are not connected (Meta token and Instagram account id).");

            var check = await _repo.GetPostAsync(id);
            if (check == null) return AiTeamResult<AiPostResponse>.Missing();
            if (check.Status != AiPostStatus.Ready) return AiTeamResult<AiPostResponse>.Fail("Only a finished post can be published (this one is " + check.Status + ").");
            if (check.ImageKey == null) return AiTeamResult<AiPostResponse>.Fail("This post has no image yet: ask Joud for one first.");
            if (string.IsNullOrWhiteSpace(check.Caption)) return AiTeamResult<AiPostResponse>.Fail("This post has no caption.");

            var now = AppClock.Now;
            var later = dto.PublishAt != null && dto.PublishAt.Value > now.AddMinutes(2);
            if (later && dto.PublishAt!.Value > now + ScheduleAhead) return AiTeamResult<AiPostResponse>.Fail("Pick a time within the next 60 days.");

            if (later)
            {
                if (!await _repo.TryMovePostStatusAsync(id, AiPostStatus.Ready, AiPostStatus.Scheduled))
                    return AiTeamResult<AiPostResponse>.Fail("This post just changed. Reload it.");
                var post = (await _repo.GetPostForUpdateAsync(id))!;
                post.PublishTo = target;
                post.ScheduledFor = TrimSeconds(dto.PublishAt!.Value);
                post.PublishError = null;
                post.UpdatedAt = now;
                await _repo.SaveChangesAsync();
                await _repo.AddEventAsync(new AiPostEvent
                {
                    PostId = id,
                    Kind = AiPostEventKind.Scheduled,
                    ActorId = userId,
                    Text = $"{post.ScheduledFor:yyyy-MM-dd HH:mm} · {target}",
                });
                return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(id))!);
            }

            if (!await _repo.TryMovePostStatusAsync(id, AiPostStatus.Ready, AiPostStatus.Publishing))
                return AiTeamResult<AiPostResponse>.Fail("This post is already being published.");
            var live = (await _repo.GetPostForUpdateAsync(id))!;
            live.PublishTo = target;
            await DoPublishAsync(live);
            return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(id))!);
        }

        public async Task<AiTeamResult<AiPostResponse>> UnscheduleAsync(int id, string userId)
        {
            if (!await _repo.TryMovePostStatusAsync(id, AiPostStatus.Scheduled, AiPostStatus.Ready))
            {
                var exists = await _repo.GetPostAsync(id);
                return exists == null ? AiTeamResult<AiPostResponse>.Missing() : AiTeamResult<AiPostResponse>.Fail("This post is not scheduled any more.");
            }
            var post = (await _repo.GetPostForUpdateAsync(id))!;
            post.ScheduledFor = null;
            post.UpdatedAt = AppClock.Now;
            await _repo.SaveChangesAsync();
            await _repo.AddEventAsync(new AiPostEvent { PostId = id, Kind = AiPostEventKind.Unscheduled, ActorId = userId, Text = "" });
            return AiTeamResult<AiPostResponse>.Ok((await GetPostAsync(id))!);
        }

        public async Task<int> PublishDueAsync()
        {
            if (!_meta.CanPublish) return 0;
            var sent = 0;
            foreach (var id in await _repo.DuePostIdsAsync(AppClock.Now, 5))
            {
                if (!await _repo.TryMovePostStatusAsync(id, AiPostStatus.Scheduled, AiPostStatus.Publishing)) continue;
                var post = await _repo.GetPostForUpdateAsync(id);
                if (post == null) continue;
                await DoPublishAsync(post);
                sent++;
            }
            return sent;
        }

        public async Task<(byte[] Bytes, string ContentType)?> GetImageAsync(Guid key)
        {
            var image = await _repo.GetPostImageAsync(key);
            return image == null ? null : (image.Bytes, image.ContentType);
        }

        // The post is Publishing (claimed by the caller) and tracked.
        private async Task DoPublishAsync(AiPost post)
        {
            var now = AppClock.Now;
            var events = new List<AiPostEvent>();
            if (post.ImageKey == null)
            {
                post.Status = AiPostStatus.Ready;
                post.PublishError = "The post has no image any more.";
            }
            else
            {
                var url = _images.PublicUrl(post.ImageKey.Value);
                var caption = CaptionFor(post);
                var toInstagram = post.PublishTo is "Instagram" or "Both";
                var toFacebook = post.PublishTo is "Facebook" or "Both";
                var errors = new List<string>();
                var live = new List<string>();

                if (toInstagram)
                {
                    var r = await _meta.PublishInstagramAsync(url, caption);
                    if (r.Success) { post.InstagramMediaId = r.Item!.Id; post.InstagramPermalink = r.Item.Permalink; live.Add("إنستغرام"); }
                    else errors.Add("Instagram: " + r.Error);
                }
                if (toFacebook)
                {
                    var r = await _meta.PublishFacebookAsync(url, caption);
                    if (r.Success) { post.FacebookPostId = r.Item!.Id; post.FacebookPermalink = r.Item.Permalink; live.Add("فيسبوك"); }
                    else errors.Add("Facebook: " + r.Error);
                }

                post.PublishError = errors.Count == 0 ? null : Clip(string.Join(" | ", errors), 1000);
                if (live.Count > 0)
                {
                    post.Status = AiPostStatus.Published;
                    post.PublishedAt = now;
                    events.Add(new AiPostEvent
                    {
                        PostId = post.Id,
                        Kind = AiPostEventKind.Published,
                        Member = AiMember.PostCreator,
                        Text = $"نشرتُ المنشور على {string.Join(" و", live)}.",
                    });
                }
                else post.Status = AiPostStatus.Ready;
                if (errors.Count > 0)
                    events.Add(new AiPostEvent { PostId = post.Id, Kind = AiPostEventKind.PublishFailed, Member = AiMember.PostCreator, Text = post.PublishError! });
            }

            post.ScheduledFor = null;
            post.UpdatedAt = now;
            await _repo.SaveChangesAsync();
            foreach (var e in events) await _repo.AddEventAsync(e);
        }

        // Caption, call to action, then the hashtags (Instagram takes 30 at most).
        private static string CaptionFor(AiPost p)
        {
            var sb = new StringBuilder((p.Caption ?? "").Trim());
            if (!string.IsNullOrWhiteSpace(p.CallToAction)) sb.Append("\n\n").Append(p.CallToAction.Trim());
            var tags = (p.Hashtags ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(HashtagMax).Select(t => "#" + t.TrimStart('#'));
            var tagLine = string.Join(" ", tags);
            if (tagLine.Length > 0) sb.Append("\n\n").Append(tagLine);
            var text = sb.ToString();
            return text.Length <= CaptionMax ? text : text[..CaptionMax];
        }

        private static DateTime TrimSeconds(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
    }
}
