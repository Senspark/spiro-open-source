using System;
using System.Collections.Generic;
using Spiro.Leaderboard;
using UnityEngine;

[Serializable]
public class LeagueData
{
    public string Desc;
    public Sprite CrownIcon;
    public long MinStarCore;
    public Sprite achievementIcon;
}

[CreateAssetMenu(fileName = "LeaderboardConfig", menuName = "Config/Leaderboard Config")]
public class LeaderboardConfig : ScriptableObject
{
    [SerializeField] private List<LeagueEntry> _entries = new();

    public Dictionary<League, LeagueData> Data { get; private set; }

    private void OnEnable()
    {
        Data = new Dictionary<League, LeagueData>();
        foreach (var entry in _entries)
            Data[entry.League] = entry.Data;
    }

    public LeagueData Get(League league) =>
        Data.TryGetValue(league, out var data) ? data : null;
    
    public string GetDesc(League league) =>
        Data.TryGetValue(league, out var data) ? data.Desc : string.Empty;

    public Sprite GetCrownIcon(League league) =>
        Data.TryGetValue(league, out var data) ? data.CrownIcon : null;

    public Sprite GetAchievementIcon(League league) =>
        Data.TryGetValue(league, out var data) ? data.achievementIcon : null;

    public long GetMinStarScore(League league) =>
        Data.TryGetValue(league, out var data) ? data.MinStarCore : 0L;

    // The upper bound of a league's star-core range: the MinStarCore of the next-higher league.
    // Ranges are contiguous — a league spans [GetMinStarScore(league), GetMaxStarScore(league)] — so
    // Bronze (min 0) runs up to Silver's min (1000), Silver up to Gold's min (5000), and so on. The
    // highest league has no next tier, so its range is open-ended → long.MaxValue.
    public long GetMaxStarScore(League league)
    {
        var next = league + 1;
        return Data.ContainsKey(next) ? GetMinStarScore(next) : long.MaxValue;
    }

    // Both bounds of a league's star-core range at once (min inclusive, max = next league's min).
    public (long min, long max) GetStarCoreRange(League league) =>
        (GetMinStarScore(league), GetMaxStarScore(league));

    [Serializable]
    private class LeagueEntry
    {
        public League League;
        public LeagueData Data;
    }
}