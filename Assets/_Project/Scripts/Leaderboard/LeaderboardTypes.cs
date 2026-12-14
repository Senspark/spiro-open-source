using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Spiro.Leaderboard
{
    // ── Server response DTOs ─────────────────────────────────────────────────
    // These mirror the JSON shapes returned by /api/leaderboard and
    // /api/leaderboard_lifetime (TypeScript src/Types/Leaderboard.ts).

    public class ServerRankingListItem
    {
        [JsonProperty("userName")]   public string UserName       { get; set; }
        [JsonProperty("guestName")]  public string GuestName      { get; set; }
        [JsonProperty("guest_name")] public string GuestNameSnake { get; set; }
        [JsonProperty("starCore")]   public long   StarCore       { get; set; }
        [JsonProperty("avatar")]     public string Avatar         { get; set; }

        [JsonIgnore]
        public string ResolvedGuestName => !string.IsNullOrEmpty(GuestName) ? GuestName : GuestNameSnake;
    }

    public class ServerUserRankingInfo
    {
        [JsonProperty("starCore")] public long StarCore { get; set; }
        [JsonProperty("rank")]     public int  Rank     { get; set; }
    }

    public class ServerCurrentSeason
    {
        [JsonProperty("season")]    public int    Season    { get; set; }
        [JsonProperty("startDate")] public string StartDate { get; set; }
        [JsonProperty("endDate")]   public string EndDate   { get; set; }
        [JsonProperty("isStarted")] public bool   IsStarted { get; set; }
    }

    /// <summary>Mirrors LeaderboardSeason in TypeScript.</summary>
    public class ServerLeaderboardSeason
    {
        [JsonProperty("rankingList")]   public List<ServerRankingListItem> RankingList   { get; set; }
        [JsonProperty("myData")]        public ServerUserRankingInfo       MyData        { get; set; }
        [JsonProperty("currentSeason")] public ServerCurrentSeason        CurrentSeason { get; set; }
    }

    /// <summary>Mirrors LeaderboardLifetime in TypeScript.</summary>
    public class ServerLeaderboardLifetime
    {
        [JsonProperty("rankingList")] public List<ServerRankingListItem> RankingList { get; set; }
        [JsonProperty("myData")]      public ServerUserRankingInfo       MyData      { get; set; }
    }


    /// <summary>
    /// Mirrors the League type from src/Types/Leaderboard.ts.
    /// Order matches leagueOrder in LeaderBoardSeason.tsx: Bronze=0 … Mega=5.
    /// </summary>
    public enum League
    {
        Bronze   = 0,
        Silver   = 1,
        Gold     = 2,
        Platinum = 3,
        Diamond  = 4,
        Mega     = 5,
    }

    /// <summary>
    /// The current user's season ranking entry.
    /// Mirrors RankingUserInfo from src/Types/Leaderboard.ts.
    /// </summary>
    [Serializable]
    public class RankingUserInfo
    {
        public string userId;
        public string userName;
        public int    rank;       // ≤0 means unranked (displayed as "-")
        public long   starCore;
        public League league;
        // Avatar data omitted – resolved at runtime via AvatarRenderer
    }

    /// <summary>
    /// One row in the public ranking list.
    /// Mirrors RankingListInfo from src/Types/Leaderboard.ts.
    /// </summary>
    [Serializable]
    public class RankingListInfo
    {
        public string userId;
        public string userName;
        public string guestName;
        public int    rank;
        public long   starCore;

        /// <summary>
        /// Server-encoded avatar string.
        /// Format: "body-glasses-beard-emotion-hair-hat-clothesColor-skinColor-beardColor-hairColor-hatColor-glassesColor-backgroundColor"
        /// Parse with UserAvatarData.ParseFromServer(avatar) — mirrors serverToStorage() in AvatarData.ts.
        /// </summary>
        public string avatar;
    }

    /// <summary>
    /// Season metadata.
    /// Mirrors CurrentSeason from src/Types/Leaderboard.ts.
    /// </summary>
    [Serializable]
    public class CurrentSeason
    {
        public string   seasonId;
        public DateTime startDate;
        public DateTime endDate;
        public bool     isStarted;  // true while season is live (countdown to end); false = upcoming (countdown to start)
    }
}

