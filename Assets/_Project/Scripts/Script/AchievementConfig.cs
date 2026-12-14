using System;
using System.Collections.Generic;
using UnityEngine;

public enum AchievementType
{
    // 8 Personal Records - DiplomacyGod not using
    MeditationRecord,
    StreakRecord,
    StarCoreRecord,
    QualitySession,
    PlaytimeRecord,
    ZenRecord,
    FusionRecord,
    MasterCollector,
    DiplomacyGod,
    
    // 8 Meditation
    FirstSplash, FocusChampion, RelaxGuru, CalmTitan, WalkGuru, SleepAngel, AutoplayTitan, ZenHarmony,
    // 2 Session Quality
    QualityMeditator, MeditationAdept,
    // 2 Streak
    StreakGuru, StreakRecover,
    // 1 Zen Level
    ZenMaster,
    // 2 Fusion Mastery
    Fusion, RareSeeker,
    // 1 Star Core
    CoreHunter,
    // 1 League
    SilverAscendant,
    // 3 Aquarium
    AquariumCurator, MarineCollector, LandscapeCurator,
    // 3 Community
    OceanElite, OceanResonance, CommunityBuilder,
    // 4 Prestige & Rare
    LoyalVoyager, FoundingFlow, ZenGrandmaster, UltimateCurator,
    
    // 2 Meditation - Added 20260715
    ManualEngineer, SportChampion,
    // 4 Fusion Mastery - Added 20260715
    TreasureHunter, EpicCollector, LegendChaser, MythicAscendant,
    // 4 League - Added 20260715
    GoldenChampion, PlatinumElite, DiamondMaster, MegaLegend,
    // 3 Community - Added 20260715
    AbyssMonarch, OceanSovereign, LeviathanKing,
    // 3 Personal Records - Added 20260727
    MeditationRecordDay, StarCoreRecordDay, PlaytimeRecordDay,
    // 2 Personal Records - Added 20260828
    HighestRankRecord, SeasonRankRecord,
    // 5 Daily Habits - Added 20260921
    DawnGuardian, MoonDreamer, MasterOfConsistency, EarlyBird, NightOwl,
}

[CreateAssetMenu(fileName = "AchievementConfig", menuName = "Config/Achievement Config")]
public class AchievementConfig : ScriptableObject
{
    [Header("Personal Bests")]
    [SerializeField]
    private List<PersonalBestEntry> personalBests = new();

    [Header("Rewards")]
    [SerializeField]
    private List<RewardEntry> entries = new();

    private Dictionary<AchievementType, PersonalBestEntry> _personalBestDict;
    private Dictionary<AchievementType, RewardEntry> _rewardDict;

    private void EnsureDictionaries()
    {
        if (_personalBestDict != null && _rewardDict != null) return;

        _personalBestDict = new Dictionary<AchievementType, PersonalBestEntry>();
        foreach (var entry in personalBests)
            _personalBestDict[entry.type] = entry;

        _rewardDict = new Dictionary<AchievementType, RewardEntry>();
        foreach (var entry in entries)
            _rewardDict[entry.type] = entry;
    }

    public PersonalBestEntry GetPersonalBest(AchievementType type)
    {
        EnsureDictionaries();
        return _personalBestDict.TryGetValue(type, out var entry) ? entry : null;
    }

    public RewardEntry GetReward(AchievementType type)
    {
        EnsureDictionaries();
        return _rewardDict.TryGetValue(type, out var entry) ? entry : null;
    }
    
    public Sprite GetLockedFrame(RewardDataEntry dataEntry) => dataEntry?.lockedFrame;

    public Sprite GetLockedFrameInfo(RewardDataEntry dataEntry) => dataEntry?.lockedFrameInfo;
}

[Serializable]
public class PersonalBestEntry
{
    public AchievementType type;
    public PersonalBestDataEntry dataEntry;
}

[Serializable]
public class PersonalBestDataEntry
{
    public string name;
    public string desc;
}

[Serializable]
public class RewardEntry
{
    public AchievementType type;
    public RewardDataEntry dataEntry;
}

[Serializable]
public class RewardDataEntry
{
    public Sprite mascot;
    public Sprite mascotInfo;
    public string name;
    public Sprite lockedFrame;
    public Sprite lockedFrameInfo;
    public RewardDataConditionEntry[] conditions;
    public string completeText;
}

[Serializable]
public class RewardDataConditionEntry
{
    public int condition;
    public string desc;
    public AchievementFrameType frameType;
    public string rewards;
}