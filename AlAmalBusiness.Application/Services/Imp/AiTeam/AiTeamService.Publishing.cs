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

        // What the image model is asked for: the designer's picture idea, her
        // palette, and the hospital's hard rules. No text in the picture: image
        // models write Arabic badly, and the caption carries the words.
        private static string ShapeText(string aspect) => aspect switch
        {
            "1:1" => "Square 1:1 composition",
            "16:9" => "Wide 16:9 landscape composition",
            _ => "Vertical 4:5 composition",
        };

        private static string ImagePrompt(AiPost post, IReadOnlyList<string> ownerNotes, AiTemplate? template, string aspect = "4:5", IReadOnlyList<string>? market = null, IReadOnlyList<string>? decisions = null,
            AiTeamSettings? brand = null, AiStyleGuide? style = null, bool photoOnly = false)
        {
            AiDesignBrief? d = null;
            if (!string.IsNullOrEmpty(post.DesignJson))
            {
                try { d = JsonSerializer.Deserialize<AiDesignBrief>(post.DesignJson); }
                catch (JsonException) { d = null; }
            }
            var idea = string.IsNullOrWhiteSpace(d?.ImageIdea) ? post.Idea : d!.ImageIdea;
            var palette = (d?.Palette ?? "brand") switch
            {
                "warm" => "warm peach, coral and cream tones",
                "calm" => "calm soft teal, lavender and white tones",
                "fresh" => "fresh light green, mint and white tones",
                _ => brand == null ? "soft hospital blues (#1f5f9e) with white and light grey"
                    : $"the hospital's brand colours {brand.BrandPrimary} and {brand.BrandSecondary} with {brand.BrandAccent} and white",
            };
            // With a template the template comes first: the scene goes into its
            // photo area, and its own logo and text stay as they are.
            // photoOnly: the template has a photo area and the server lays it
            // over the photograph afterwards; the model draws the photo alone.
            var framed = photoOnly && template != null;
            var withTemplate = framed
                ? "Draw ONLY the photograph for this post, full bleed: it must fill the whole image edge to edge, with no frame, border, " +
                  "white margin, rounded panel, card, wave or graphic shape, and no logo or text. The hospital's own frame (its logo at the top left, " +
                  "waves and a contact bar along the bottom third) is laid over the photo afterwards, so keep the main subject in the upper and middle " +
                  "part, away from the top-left corner and the bottom third, and let the photo simply continue behind them.\n" +
                  (string.IsNullOrWhiteSpace(template!.Notes) ? "" : $"Notes on the hospital's template (for mood and content only; it may be in Arabic): {template.Notes}\n")
                : template == null ? "" :
                $"The attached image is the hospital's post template (\"{template.Name}\"). Make the finished post IN THIS TEMPLATE: " +
                "keep its layout, frame, shapes, colours" + (template.HasLogo ? " and the logo exactly where and as they are" : "") +
                "; replace only its photo / placeholder area with the scene below, matching the light and colours to the template. " +
                "Keep any text already in the template exactly as written; add no new text.\n" +
                (string.IsNullOrWhiteSpace(template.Notes) ? "" : $"How to use this template (follow it; it may be in Arabic): {template.Notes}\n");
            var corner = template?.HasLogo == true || framed ? "" : "Keep the bottom-left corner calm and uncluttered (a logo goes there). ";
            // The headline is written on afterwards by the server: leave it room.
            if (d is { ShowText: true } && !string.IsNullOrWhiteSpace(d.Headline))
                corner += "Leave a calm, uncluttered area (soft background, sky, wall or out-of-focus space) across the top or the bottom third " +
                    "where a short headline will be placed afterwards; do NOT write it or any other text yourself. ";
            return
                withTemplate +
                "A high-quality, realistic photograph for a social media post by Al Amal Hospital, " +
                "a women's and maternity hospital in Amman, Jordan.\n" +
                $"Scene: {idea}\n" +
                $"Topic of the post: {post.Title} ({post.Procedure}).\n" +
                $"Colours and mood: {palette}; natural soft light, warm, caring, professional, clean composition.\n" +
                (brand == null ? "" : BrandEn(brand) + "\n") +
                HouseStyleEn + "\n" +
                // Against the "AI look" the owner complained about.
                "Photographic style: a real editorial photograph, shot on a full-frame camera with a 50mm lens, natural window light, " +
                "true-to-life skin texture, correct anatomy and hands, candid and authentic, shallow depth of field; " +
                "not an illustration, not 3D, not CGI, not glossy or over-smoothed, no stock-photo cliché.\n" +
                (template == null || framed
                    ? "Rules: absolutely no text, letters, numbers, signs, logos or watermarks anywhere in the image. "
                    : "Rules: no new text, letters, numbers, signs, logos or watermarks beyond what the template already has. ") +
                "People, if any, are dressed modestly and appropriately for Jordan; no recognisable patient faces " +
                "(show hands, silhouettes, backs or soft focus instead); nothing graphic, no needles in skin, no blood, no nudity. " +
                corner + ShapeText(aspect) + (template == null || framed ? "." : ", the same shape as the template; show the whole template, cut nothing off.") +
                // ريم's visual advice from the market: below the template,
                // the owner's notes and the rules.
                (market == null || market.Count == 0 ? "" :
                    "\nWhat works visually in the local market (the analyst's advice, may be in Arabic; use it where it fits, " +
                    "never copy a competitor's design, and the template, the corrections below and the rules come first):\n- " +
                    string.Join("\n- ", market.Take(6))) +
                // ريم's picture study (same rank as her advice above).
                StyleEn(style) +
                // The owner's standing decisions for Joud: above the advice,
                // below the rules.
                (decisions == null || decisions.Count == 0 ? "" :
                    "\nThe hospital management's standing decisions for its designs (may be in Arabic; follow them, " +
                    "they outrank the analyst's advice but never the rules):\n- " + string.Join("\n- ", decisions)) +
                // The owner's corrections (often Arabic) outrank the scene above,
                // never the rules.
                (ownerNotes.Count == 0 ? "" :
                    "\nThe hospital's marketing lead rejected earlier versions. Follow her corrections exactly " +
                    "(they override the scene and mood above, but never the rules); the last one matters most:\n" +
                    string.Join("\n", ownerNotes.Select((n, i) => $"{i + 1}. {n}")));
        }

        private static DateTime TrimSeconds(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
    }
}
