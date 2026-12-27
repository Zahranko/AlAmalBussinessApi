using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Interface.AiTeam
{
    // One Instagram post as Meta reports it. Likes are null when the account
    // hides its like counts.
    public class MetaIgPost
    {
        public string? Caption { get; set; }
        public long? Likes { get; set; }
        public long? Comments { get; set; }
        // Jordan time.
        public DateTime? PostedAt { get; set; }
        // IMAGE / VIDEO / CAROUSEL_ALBUM; ProductType says FEED / REELS.
        public string? MediaType { get; set; }
        public string? ProductType { get; set; }
        public string? Permalink { get; set; }
        // media_url, or a video's thumbnail_url (may be missing).
        public string? ImageUrl { get; set; }
    }

    public class MetaIgAccount
    {
        public string Username { get; set; } = string.Empty;
        public string? Name { get; set; }
        public long? Followers { get; set; }
        public long? MediaCount { get; set; }
        public List<MetaIgPost> Posts { get; set; } = new();
    }

    // One ad campaign with its numbers over the period. Money is in the ad
    // account's currency (MetaCampaignReport.Currency).
    public class MetaCampaign
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        // ACTIVE / PAUSED / ...; EffectiveStatus also says why it isn't running.
        public string? Status { get; set; }
        public string? EffectiveStatus { get; set; }
        public string? Objective { get; set; }
        public decimal? DailyBudget { get; set; }
        public decimal? LifetimeBudget { get; set; }
        public DateTime? StartTime { get; set; }
        public DateTime? StopTime { get; set; }

        public decimal Spend { get; set; }
        public long Impressions { get; set; }
        public long Reach { get; set; }
        public decimal? Frequency { get; set; }
        public long Clicks { get; set; }
        public decimal? Ctr { get; set; }
        public decimal? Cpm { get; set; }
        public decimal? Cpc { get; set; }
        // Messaging conversations started (WhatsApp / Messenger / Instagram ads).
        public long Conversations { get; set; }
        public long Leads { get; set; }
        public long LinkClicks { get; set; }
        public decimal? CostPerConversation { get; set; }
        public decimal? CostPerLead { get; set; }
    }

    public class MetaCampaignReport
    {
        public string AccountName { get; set; } = string.Empty;
        public string Currency { get; set; } = string.Empty;
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public List<MetaCampaign> Campaigns { get; set; } = new();
    }

    // A post that went live: Meta's id and its public link.
    public class MetaPublished
    {
        public string Id { get; set; } = string.Empty;
        public string? Permalink { get; set; }
    }

    public class MetaResult<T>
    {
        public bool Success { get; set; }
        public string? Error { get; set; }
        public T? Item { get; set; }

        public static MetaResult<T> Ok(T item) => new() { Success = true, Item = item };
        public static MetaResult<T> Fail(string error) => new() { Error = error };
    }

    // Facebook / Instagram through Meta's Graph API (Api/AiTeam/MetaGraphClient).
    // One system-user token (Meta:AccessToken); each part also needs its id:
    // Meta:InstagramUserId for Instagram, Meta:AdAccountId for the campaigns.
    public interface IMetaClient
    {
        // A token is set.
        bool IsEnabled { get; }
        bool CanReadInstagram { get; }
        bool CanReadAds { get; }

        // Another business/creator account's latest posts (Business Discovery).
        Task<MetaResult<MetaIgAccount>> GetInstagramAccountAsync(string username, int posts, CancellationToken ct = default);
        // Our own account's latest posts.
        Task<MetaResult<MetaIgAccount>> GetOwnInstagramAsync(int posts, CancellationToken ct = default);

        // A post picture from Instagram's / Facebook's CDN (only those hosts,
        // https, images up to 8 MB), fetched WITHOUT the access token.
        Task<MetaResult<byte[]>> DownloadImageAsync(string url, CancellationToken ct = default);
        // Active and paused campaigns with their numbers over the last `days` days.
        Task<MetaResult<MetaCampaignReport>> GetCampaignsAsync(int days, CancellationToken ct = default);

        // ---------- publishing (the token also needs instagram_content_publish
        // and pages_manage_posts) ----------

        // A token and the Instagram account id are set (the Facebook page is
        // found from the token: the page linked to that Instagram account).
        bool CanPublish { get; }
        // One image post on the hospital's Instagram; Meta downloads imageUrl itself.
        Task<MetaResult<MetaPublished>> PublishInstagramAsync(string imageUrl, string caption, CancellationToken ct = default);
        // One photo post on the hospital's Facebook page.
        Task<MetaResult<MetaPublished>> PublishFacebookAsync(string imageUrl, string caption, CancellationToken ct = default);
    }
}
