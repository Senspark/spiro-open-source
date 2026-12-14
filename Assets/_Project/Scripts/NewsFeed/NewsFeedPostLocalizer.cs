using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Spiro.Localization;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Localize nội dung post trên News Feed theo key = type của post.
    /// Hỗ trợ 2 dạng dữ liệu server trả về:
    ///  1. data là JSON placeholder ({"y":"10","mode":"Focus"}) -> lấy args trực tiếp.
    ///  2. data là câu tiếng Anh đã ghép sẵn -> tách args bằng regex theo template tiếng Anh của từng type.
    /// Nếu không tách được args thì trả về null để caller hiển thị nguyên văn như cũ.
    /// </summary>
    public static class NewsFeedPostLocalizer
    {
        public const string KeyMilestone1 = "newsfeed_post_milestone1";
        public const string KeyMilestone2 = "newsfeed_post_milestone2";
        public const string KeyAchievement = "newsfeed_post_achievement";
        public const string KeyStreak = "newsfeed_post_streak";
        public const string KeyFollow = "newsfeed_post_follow";
        public const string KeyShareItem = "newsfeed_post_share_item";
        public const string KeyRanking1 = "newsfeed_post_ranking1";
        public const string KeyRanking2 = "newsfeed_post_ranking2";
        public const string KeyMilestone3 = "newsfeed_post_milestone3";
        public const string KeyMilestone4 = "newsfeed_post_milestone4";

        private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        // Template tiếng Anh gốc của từng type (khớp bảng Data_new_feed) -> regex tách args.
        private static readonly Dictionary<NewsFeedType, Regex> Patterns = new Dictionary<NewsFeedType, Regex>
        {
            { NewsFeedType.Milestone1, new Regex(@"^(?<x>.+?) completed (?<y>\d+) (?<mode>.+?) sessions!?$", Opts) },
            { NewsFeedType.Milestone2, new Regex(@"^Completed a total of (?<y>\d+) quality sessions!?$", Opts) },
            { NewsFeedType.Achievement, new Regex(@"^(?<x>.+?) completed (?<ach>.+?)!?$", Opts) },
            { NewsFeedType.Streak, new Regex(@"^(?<x>.+?) has reached an? (?<y>\d+)-day streak!?$", Opts) },
            { NewsFeedType.Follow, new Regex(@"^(?:<b>)?(?<x>.+?)(?:</b>)? (?:is )?started following you!?$", Opts) },
            { NewsFeedType.ShareItem, new Regex(@"^(?<x>.+?) got an? (?<rarity>.+?) (?<item>Fish Tank|Fishtank|Fish|Decor|Landscape)!?$", Opts) },
            { NewsFeedType.Ranking1, new Regex(@"^(?<x>.+?) finished #(?<y>\d+) in the (?<league>.+?) of the Star Core Leaderboard this Season!?$", Opts) },
            { NewsFeedType.Ranking2, new Regex(@"^(?<x>.+?) reached #(?<y>\d+) in the (?<league>.+?) of the (?<lb>.+?)!?$", Opts) },
            { NewsFeedType.Milestone3, new Regex(@"^(?<x>.+?) earned (?<y>[\d,.]+) Star Cores?!?$", Opts) },
            { NewsFeedType.Milestone4, new Regex(@"^(?<x>.+?) earned (?<y>[\d,.]+) Zen Points?!?$", Opts) },
        };

        // Alias giá trị server -> key localization có sẵn.
        private static readonly Dictionary<string, string> RarityAlias = new Dictionary<string, string>
        {
            { "legendary", "legend" },
            { "super_legendary", "super_legend" },
            { "superrare", "super_rare" },
        };

        private static readonly Dictionary<string, string> ItemTypeAlias = new Dictionary<string, string>
        {
            { "fish_tank", "fishtank" },
            { "decor", "landscape" },
            { "decoration", "landscape" },
        };

        private static readonly Dictionary<string, string> BoardAlias = new Dictionary<string, string>
        {
            { "overall", "lifetime" },
        };

        public static bool TryGetKey(NewsFeedType type, out string key)
        {
            switch (type)
            {
                case NewsFeedType.Milestone1: key = KeyMilestone1; return true;
                case NewsFeedType.Milestone2: key = KeyMilestone2; return true;
                case NewsFeedType.Achievement: key = KeyAchievement; return true;
                case NewsFeedType.Streak: key = KeyStreak; return true;
                case NewsFeedType.Follow: key = KeyFollow; return true;
                case NewsFeedType.ShareItem: key = KeyShareItem; return true;
                case NewsFeedType.Ranking1: key = KeyRanking1; return true;
                case NewsFeedType.Ranking2: key = KeyRanking2; return true;
                case NewsFeedType.Milestone3: key = KeyMilestone3; return true;
                case NewsFeedType.Milestone4: key = KeyMilestone4; return true;
                default: key = null; return false;
            }
        }

        /// <summary>
        /// Trả về nội dung post đã localize, hoặc null nếu không thể (caller tự fallback).
        /// </summary>
        /// <param name="authorName">Tên tác giả đã rút gọn, dùng cho placeholder {x}.</param>
        public static string TryLocalize(FeedItemDto item, string authorName)
        {
            if (item == null || !TryGetKey(item.type, out var key)) return null;

            var type = item.type;
            string data = item.data;
            bool hasData = !string.IsNullOrEmpty(data);
            bool isJson = hasData && data.TrimStart().StartsWith("{");

            // Follow luôn có data rỗng -> chỉ cần tên tác giả.
            if (type == NewsFeedType.Follow)
                return LocalizationService.Format(key, TextCaseOption.UpperFirst, authorName);

            if (!hasData) return null;

            string y, mode, ach, rarity, itemType, league, lb;
            if (isJson)
            {
                y = item.GetPlaceholder("y", "0");
                mode = item.GetPlaceholder("mode", "");
                ach = item.GetPlaceholder("achievement_name", item.GetPlaceholder("Achievement name", ""));
                rarity = item.GetPlaceholder("rarity", "");
                itemType = item.GetPlaceholder("item_type", "");
                league = item.GetPlaceholder("league", item.GetPlaceholder("League", ""));
                lb = item.GetPlaceholder("leaderboard", item.GetPlaceholder("Leaderboard", "Star Core"));
            }
            else
            {
                if (!Patterns.TryGetValue(type, out var regex)) return null;
                var m = regex.Match(data.Trim());
                if (!m.Success) return null;

                y = Group(m, "y", "0");
                mode = Group(m, "mode");
                ach = Group(m, "ach");
                rarity = Group(m, "rarity");
                itemType = Group(m, "item");
                league = Group(m, "league");
                lb = Group(m, "lb", "Star Core");
            }

            switch (type)
            {
                case NewsFeedType.Milestone1:
                    return LocalizationService.Format(key, TextCaseOption.UpperFirst, authorName, y, LocalizeValue(mode));
                case NewsFeedType.Milestone2:
                    return LocalizationService.Format(key, TextCaseOption.UpperFirst, y);
                case NewsFeedType.Achievement:
                    return LocalizationService.Format(key, TextCaseOption.UpperFirst, authorName, LocalizeValue(ach));
                case NewsFeedType.Streak:
                    return LocalizationService.Format(key, TextCaseOption.UpperFirst, authorName, y);
                case NewsFeedType.ShareItem:
                    return LocalizationService.Format(key, TextCaseOption.UpperFirst, authorName,
                        LocalizeValue(rarity, RarityAlias), LocalizeValue(itemType, ItemTypeAlias));
                case NewsFeedType.Ranking1:
                    return LocalizationService.Format(key, TextCaseOption.UpperFirst, authorName, y, LocalizeValue(league));
                case NewsFeedType.Ranking2:
                    return LocalizationService.Format(key, TextCaseOption.UpperFirst, authorName, y,
                        LocalizeValue(league), LocalizeValue(lb, BoardAlias));
                case NewsFeedType.Milestone3:
                case NewsFeedType.Milestone4:
                    return LocalizationService.Format(key, TextCaseOption.UpperFirst, authorName, y);
                default:
                    return null;
            }
        }

        private static string Group(Match m, string name, string fallback = "")
        {
            var g = m.Groups[name];
            return g.Success && !string.IsNullOrEmpty(g.Value) ? g.Value : fallback;
        }

        /// <summary>
        /// Dịch giá trị placeholder (mode, rarity, league...) bằng key slug của nó
        /// ("Super Rare" -> "super_rare"). Không có key thì giữ nguyên giá trị gốc.
        /// </summary>
        private static string LocalizeValue(string value, Dictionary<string, string> alias = null)
        {
            if (string.IsNullOrEmpty(value)) return value;

            string slug = Slugify(value);
            if (string.IsNullOrEmpty(slug)) return value;
            if (alias != null && alias.TryGetValue(slug, out var mapped)) slug = mapped;

            var resolved = LocalizationService.Resolve(slug, TextCaseOption.UpperFirst);
            return string.IsNullOrEmpty(resolved) ? value : resolved;
        }

        private static string Slugify(string value)
        {
            var sb = new StringBuilder(value.Length);
            foreach (char c in value.Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c)) sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
            }
            return sb.ToString().Trim('_');
        }
    }
}
