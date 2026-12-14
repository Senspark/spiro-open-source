using System;
using System.Collections.Generic;
using Spiro.Inventory;
using Spiro.Localization;
using Spiro.Shared;
using Spiro.Shop;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

public class AchievementInfo : MonoBehaviour
{
    [SerializeField] private Image frame;
    [SerializeField] private Image mascot;
    [SerializeField] private TextMeshProUGUI countTxt;
    [SerializeField] private TextMeshProUGUI dateTxt;
    [SerializeField] private TextMeshProUGUI descTxt;
    [SerializeField] private Button claimBtn;
    [SerializeField] private Button backBtn;
    [SerializeField] private GameObject dateBg;
    
    [SerializeField] private AchievementConfig config;
    [SerializeField] private AchievementFrameConfig frameConfig;
    [SerializeField] private LeaderboardConfig leaderboardConfig;

    [SerializeField] private Slider unlockSlider;
    [SerializeField] private TextMeshProUGUI progressTxt;
    
    [Header("Cheat Panel")]
    [SerializeField] private GameObject cheatPanel;
    [SerializeField] private Button localizationLeftBtn;
    [SerializeField] private Button localizationRightBtn;
    [SerializeField] private TextMeshProUGUI localizationTxt;
    [SerializeField] private Button add1Btn;
    [SerializeField] private Button add5Btn;
    [SerializeField] private Button add10Btn;
    [SerializeField] private Button add50Btn;
    [SerializeField] private Button resetBtn;
    [SerializeField] private TextMeshProUGUI currentCountTxt;

    private const string lockedMascotColor = "#9A9A9A";
    private const string unlockedMascotColor = "#FFFFFF";

    private RewardData      _rewardData;
    private RewardDataEntry _rewardDataEntry;

    // The popup shows EITHER a reward OR a personal best; whichever pair is non-null is the one
    // currently on screen (see SetData overloads). The cheat panel acts on that one.
    private PersonalBestData      _personalBestData;
    private PersonalBestDataEntry _personalBestDataEntry;

    // Showing another user's achievement: the claim button and the dev cheat panel (both act on the
    // current user's AchievementManager) stay hidden. Set on every SetData, so a later own-profile
    // open always resets it.
    private bool _isReadOnly;

    private void Awake()
    {
        backBtn.onClick.AddListener(() =>
        {
            VibrationHelper.Vibrate();
            gameObject.SetActive(false);
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        });
        claimBtn.onClick.AddListener(HandleClaim);

        // ── Dev cheat panel wiring (harmless no-ops when the buttons aren't assigned) ──
        if (localizationLeftBtn  != null) localizationLeftBtn.onClick.AddListener(() => CycleLanguage(-1));
        if (localizationRightBtn != null) localizationRightBtn.onClick.AddListener(() => CycleLanguage(1));
        if (add1Btn  != null) add1Btn.onClick.AddListener(() => AddCount(1));
        if (add5Btn  != null) add5Btn.onClick.AddListener(() => AddCount(5));
        if (add10Btn != null) add10Btn.onClick.AddListener(() => AddCount(10));
        if (add50Btn != null) add50Btn.onClick.AddListener(() => AddCount(50));
        if (resetBtn != null) resetBtn.onClick.AddListener(ResetCount);
        
        EventManager.Instance.On<bool>(EventKey.CheatAchievement, ApplyCheatPanel);
    }

    private void OnDestroy()
    {
        EventManager.Instance.Off<bool>(EventKey.CheatAchievement, ApplyCheatPanel);
    }
    
    private void OnEnable()
    {
        ApplyCheatPanel(SaveManager.Get<CheatSaveData>().cheatAchievement);
        RefreshCheat();
    }

    private void ApplyCheatPanel(bool on)
    {
        if (cheatPanel != null) cheatPanel.SetActive(on && !_isReadOnly);
    }

    // ── Dev cheat panel ────────────────────────────────────────────────────────

    /// <summary>
    /// Refreshes the cheat panel's read-outs: the active language code (en, vi, …) and the live
    /// raw count of the achievement currently shown in the popup. Called from OnEnable and after
    /// every cheat action / data change.
    /// </summary>
    private void RefreshCheat()
    {
        if (localizationTxt != null) localizationTxt.text = LocalizationService.CurrentLanguage;
        if (currentCountTxt != null) currentCountTxt.text = GetCurrentCount().ToString();
    }

    // The AchievementType of whatever is currently on screen (reward takes precedence), or null
    // when nothing has been populated yet (OnEnable runs before SetData on first open).
    private AchievementType? CurrentType()
    {
        if (_rewardData != null) return _rewardData.type;
        if (_personalBestData != null) return _personalBestData.type;
        return null;
    }

    private int GetCurrentCount()
    {
        var type = CurrentType();
        if (type == null || AchievementManager.Instance == null) return 0;
        return AchievementManager.Instance.CheatGetCount(type.Value);
    }

    // Re-runs whichever display path is active so the popup reflects the new count / language,
    // then refreshes the cheat read-outs.
    private void RefreshCurrentData()
    {
        if (_rewardData != null) RefreshInfo();
        else if (_personalBestData != null) RefreshPersonalBest();
        RefreshCheat();
    }

    // Cycles the active language to the next/previous entry in the available-language list (wraps
    // around), then repopulates the popup so its localized copy updates immediately.
    private void CycleLanguage(int direction)
    {
        var langs = LocalizationService.GetAvailableLanguages();
        if (langs == null || langs.Length == 0) return;

        int idx = Array.IndexOf(langs, LocalizationService.CurrentLanguage);
        if (idx < 0) idx = 0;
        idx = ((idx + direction) % langs.Length + langs.Length) % langs.Length;

        LocalizationService.SetLanguage(langs[idx]);
        RefreshCurrentData();
    }

    private void AddCount(int delta)
    {
        var type = CurrentType();
        if (type == null || AchievementManager.Instance == null) return;
        int current = AchievementManager.Instance.CheatGetCount(type.Value);
        AchievementManager.Instance.CheatSetCountExact(type.Value, current + delta);
        RefreshCurrentData();
    }

    private void ResetCount()
    {
        var type = CurrentType();
        if (type == null || AchievementManager.Instance == null) return;
        AchievementManager.Instance.CheatReset(type.Value);
        RefreshCurrentData();
    }

    private void HandleClaim()
    {
        if (_isReadOnly || _rewardData == null || _rewardDataEntry == null) return;

        VibrationHelper.Vibrate();

        var conditionEntry = _rewardDataEntry.conditions != null && _rewardData.progress < _rewardDataEntry.conditions.Length
            ? _rewardDataEntry.conditions[_rewardData.progress]
            : null;

        // The tier's non-diamond rewards (fish tanks / fish / landscapes) each take an inventory
        // slot; diamonds go to the balance and don't. Block the claim if granting them would push
        // the combined inventory past MAX_SLOT — the user must fuse to free slots first.
        int rewardSlotCount = CountNonDiamondRewards(conditionEntry?.rewards);
        int emptySlots = Mathf.Max(0, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
        if (rewardSlotCount > emptySlots)
        {
            HandleNotification("notification", "not_enough_slot_please_fusion_first");
            return;
        }

        // Grant the rewards for the tier being claimed, then show the granted items
        // in the shared buy-summary popup.
        var granted = GrantRewards(conditionEntry?.rewards);
        ShowRewardSummary(granted);

        int nextProgress = _rewardData.progress + 1;
        if (_rewardDataEntry.conditions != null && nextProgress < _rewardDataEntry.conditions.Length)
        {
            _rewardData.progress  = nextProgress;
            _rewardData.isClaimed = false;
        }
        else
        {
            _rewardData.isClaimed = true;
        }

        AchievementManager.Instance?.ClearIsNew(_rewardData.type);
        RefreshInfo();
    }

    /// <summary>
    /// Sums the quantity of inventory-consuming rewards (fish tanks, fish, landscapes) in the
    /// reward string, excluding diamonds which are granted to the balance rather than a slot.
    /// Mirrors the segment parsing in <see cref="GrantRewards"/>.
    /// </summary>
    private static int CountNonDiamondRewards(string rewardsStr)
    {
        if (string.IsNullOrEmpty(rewardsStr)) return 0;

        int total = 0;
        foreach (var segment in rewardsStr.Split(','))
        {
            var parts = segment.Trim().Split('-');
            if (parts.Length < 2) continue;
            if (!int.TryParse(parts[0], out int quantity) || quantity <= 0) continue;
            if (parts[1].Contains("Diamond")) continue;
            total += quantity;
        }
        return total;
    }

    private void HandleNotification(string title, string message)
    {
        if (PopupManager.Instance == null) return;

        var go = PopupManager.Instance.GetOrLoad(PopupManager.Notification);
        if (go == null)
        {
            LogManager.LogWarning("[AchievementInfo] NotificationPopup prefab not found — run PopupPrefabsBuilder.");
            return;
        }
        PopupManager.Instance.ShowNotification(title, message, "achievement_notification");
    }

    private void ShowRewardSummary(List<ShopItemResult> items)
    {
        if (items == null || items.Count == 0) return;

        var go = PopupManager.Instance?.GetOrLoad(PopupManager.BuySummary);
        if (go == null) return;
        go.SetActive(true);
        PopupManager.Instance?.LogPopupOpen(PopupManager.BuySummary, "achievement_reward");
        go.GetComponent<PopupBuySummary>()?.Show(
            "congratulations",
            items,
            () => PopupManager.Instance?.Hide(PopupManager.BuySummary));
    }

    /// <summary>
    /// Parses the reward string, creates the corresponding inventory items / grants the
    /// currency, and returns the created items as <see cref="ShopItemResult"/> ready for
    /// display in <see cref="PopupBuySummary"/>. Diamonds are granted to the balance but
    /// also returned as a summary card; when diamonds are present they are ordered first.
    /// </summary>
    private static List<ShopItemResult> GrantRewards(string rewardsStr)
    {
        var results = new List<ShopItemResult>();
        if (string.IsNullOrEmpty(rewardsStr)) return results;

        bool fishTankCreated  = false;
        bool fishCreated      = false;
        bool landscapeCreated = false;

        foreach (var segment in rewardsStr.Split(','))
        {
            var parts = segment.Trim().Split('-');
            if (parts.Length < 2) continue;
            if (!int.TryParse(parts[0], out int quantity) || quantity <= 0) continue;
            string type = parts[1];
            // parts[2] is a Rarity enum name (Common, Rare, SuperRare, Epic, Legend,
            // SuperLegend); CreateWithRarity expects the snake_case key.
            string rarity = parts.Length >= 3 && Enum.TryParse<Rarity>(parts[2], true, out var parsedRarity)
                ? RarityHelper.ToSnakeCase(parsedRarity)
                : "common";

            // NOTE: "FishTank" must be tested before "Fish" — it also contains "Fish".
            if (type.Contains("FishTank"))
            {
                var created = FishTankManager.Instance?.CreateFishTankWithRarity(quantity, rarity, save: false);
                if (created == null) continue;
                fishTankCreated = true;
                foreach (var t in created)
                {
                    var cfg = FishTankManager.GetConfig(t.rarity);
                    results.Add(new ShopItemResult
                    {
                        id          = t.id.ToString(),
                        type        = ShopItemType.FishTank,
                        rarity      = RarityHelper.Parse(t.rarity),
                        name        = "fish tank",
                        displayName = t.name,
                        firstStat   = t.starCoreCapacity,
                        secondStat  = cfg.decorSlot,
                        containId   = -1,
                    });
                }
            }
            else if (type.Contains("Fish"))
            {
                var created = FishManager.Instance?.CreateFishWithRarity(quantity, rarity, save: false);
                if (created == null) continue;
                fishCreated = true;
                foreach (var f in created)
                {
                    var cfg = FishManager.GetConfig(f.rarity);
                    results.Add(new ShopItemResult
                    {
                        id          = f.id.ToString(),
                        type        = ShopItemType.Fish,
                        rarity      = RarityHelper.Parse(f.rarity),
                        name        = f.name,
                        displayName = f.displayName,
                        firstStat   = cfg.bonusRate,
                        secondStat  = f.weight,
                        containId   = f.fishTankId,
                        fishSize    = f.fishSize,
                    });
                }
            }
            else if (type.Contains("Landscape"))
            {
                var created = LandscapeManager.Instance?.CreateLandscapeWithRarity(quantity, rarity, save: false);
                if (created == null) continue;
                landscapeCreated = true;
                foreach (var l in created)
                {
                    var cfg = LandscapeManager.GetConfig(l.rarity);
                    results.Add(new ShopItemResult
                    {
                        id           = l.id.ToString(),
                        type         = ShopItemType.Landscape,
                        rarity       = RarityHelper.Parse(l.rarity),
                        name         = l.name,
                        displayName  = l.displayName,
                        firstStat    = cfg.bonusRate,
                        secondStat   = l.weight,
                        containId    = l.fishTankId,
                        creatureName = l.creature?.name,
                    });
                }
            }
            else if (type.Contains("Diamond") && BalancesManager.Instance != null)
            {
                results.Add(new ShopItemResult
                {
                    id          = "",
                    type        = ShopItemType.Diamond,
                    rarity      = RarityHelper.Parse(rarity),
                    name        = "diamond",
                    displayName = "Diamond",
                    firstStat   = quantity,
                    secondStat  = quantity,
                });
                // PopupBuySummary flies the granted diamonds into the counter when it is closed,
                // so hold the count-up until they land.
                BalancesManager.Instance.Earn(TokenType.Token, quantity, "achievement_reward",
                    holdForAnimation: true);
            }
        }

        // Save + push once per manager for the whole reward grant, instead of once per segment.
        if (fishTankCreated) FishTankManager.Instance?.Save();
        if (fishCreated) FishManager.Instance?.Save();
        if (landscapeCreated) LandscapeManager.Instance?.Save();

        // Show diamonds first in the reward summary (if the reward includes any), keeping the
        // relative order of the remaining item cards. Stable partition — no LINQ dependency.
        if (results.Exists(r => r.type == ShopItemType.Diamond) &&
            results.Exists(r => r.type != ShopItemType.Diamond))
        {
            var ordered = new List<ShopItemResult>(results.Count);
            ordered.AddRange(results.FindAll(r => r.type == ShopItemType.Diamond));
            ordered.AddRange(results.FindAll(r => r.type != ShopItemType.Diamond));
            results = ordered;
        }

        return results;
    }

    /// <summary>
    /// The achievement description doubles as its localization key: normalize to snake_case
    /// (spaces → underscores, lowercased) and feed it to the description's LocalizedText so it
    /// gets translated. Falls back to the raw key on the text when no LocalizedText is present.
    /// </summary>
    private void SetLocalizedDesc(string text)
    {
        if (descTxt == null) return;
        var key = ToLocalizationKey(text);
        var localized = descTxt.GetComponent<LocalizedText>();
        if (localized != null) localized.SetText(key);
        else descTxt.text = key;
    }

    /// <summary>
    /// Personal-best descriptions embed runtime values via positional "{0}", "{1}", … tokens (e.g.
    /// "You've earned {0} Star Cores!", or the SeasonRankRecord's "You've reached Rank #{0} on the {1}
    /// Leaderboard!"). Each token is kept verbatim in both the localization key and the translated
    /// value; we resolve the localized copy first, then substitute each "{i}" with <paramref
    /// name="values"/>[i] so the runtime data lands inside the translation. The "(s)" plural token
    /// (e.g. "Star Core(s)") is resolved against the first value: "" for a count of exactly 1 and "s"
    /// for any other count, so the noun reads singular or plural to match the number.
    /// </summary>
    private void SetLocalizedDescFormat(string template, params object[] values)
    {
        if (descTxt == null) return;
        var key = ToLocalizationKey(template);
        var localized = descTxt.GetComponent<LocalizedText>();
        if (localized != null) localized.SetText(key);
        else descTxt.text = template ?? "";
        // SetText resolves the {i}-carrying translation into descTxt.text; swap each token for its value.
        var text = descTxt.text ?? "";
        if (values != null)
        {
            for (int i = 0; i < values.Length; i++)
                text = text.Replace("{" + i + "}", values[i]?.ToString() ?? "");
        }
        // Pluralize any "(s)" token against the first value: drop it for exactly 1, expand to "s" otherwise.
        if (text.Contains("(s)"))
        {
            long.TryParse(values != null && values.Length > 0 ? values[0]?.ToString() : null, out var count);
            text = text.Replace("(s)", count == 1 ? "" : "s");
        }
        descTxt.text = text;
    }

    private static string ToLocalizationKey(string text) =>
        (text ?? "").Replace(" ", "_").ToLowerInvariant();

    public void SetData(PersonalBestData data, PersonalBestDataEntry dataEntry, bool isReadOnly = false)
    {
        if (data == null || dataEntry == null) return;
        SetReadOnly(isReadOnly);
        _personalBestData      = data;
        _personalBestDataEntry = dataEntry;
        _rewardData      = null;
        _rewardDataEntry = null;

        RefreshPersonalBest();
        RefreshCheat();
    }

    private void SetReadOnly(bool isReadOnly)
    {
        _isReadOnly = isReadOnly;
        ApplyCheatPanel(SaveManager.Get<CheatSaveData>().cheatAchievement);
    }

    private void RefreshPersonalBest()
    {
        if (_personalBestData == null || _personalBestDataEntry == null) return;
        var data      = _personalBestData;
        var dataEntry = _personalBestDataEntry;

        // Show the all-time record (maxCount) + the date it was set, not today's running count.
        countTxt.text = data.maxCount.ToString();
        countTxt.gameObject.SetActive(data.maxCount > 0);
        var frameEntry = frameConfig != null ? frameConfig.GetFrame(data.type) : null;
        if (frameEntry?.dataEntry?.frameImg != null) frame.sprite = frameEntry.dataEntry.frameImg;
        // SeasonRankRecord's frame is the league-tier achievement icon from LeaderboardConfig, matching
        // the tier (data.league) the record was set at — not a static AchievementFrameConfig sprite.
        if (data.type == AchievementType.SeasonRankRecord && leaderboardConfig != null)
        {
            var leagueIcon = leaderboardConfig.GetAchievementIcon((Spiro.Leaderboard.League)data.league);
            if (leagueIcon != null) frame.sprite = leagueIcon;
        }
        // Count styling from the frame entry; no record yet falls back to the locked mat/color.
        if (frameConfig != null)
        {
            if (data.maxCount < 1)
            {
                countTxt.fontSharedMaterial = frameConfig.lockedMat;
                countTxt.color = frameConfig.lockedColor;
            }
            else if (frameEntry?.dataEntry != null)
            {
                countTxt.fontSharedMaterial = frameEntry.dataEntry.frameMat;
                countTxt.color = frameEntry.dataEntry.frameColor;
            }
        }
        frame.gameObject.SetActive(true);
        mascot.gameObject.SetActive(false);

        // Personal-best records don't use the unlock progress bar.
        if (unlockSlider != null) unlockSlider.gameObject.SetActive(false);

        dateBg.SetActive(data.maxCount > 0 && !string.IsNullOrEmpty(data.date));
        dateTxt.text = data.date ?? "";
        // SeasonRankRecord's desc takes a second arg ({1}) — the league tier name (Bronze, Silver, …)
        // the record was set at, localized first (key = lowercased enum name); every other record only
        // substitutes the number ({0}).
        if (data.type == AchievementType.SeasonRankRecord)
        {
            var leagueName = LocalizationService.Resolve(
                ((Spiro.Leaderboard.League)data.league).ToString().ToLowerInvariant());
            SetLocalizedDescFormat(dataEntry.desc, data.maxCount, leagueName);
        }
        else
            SetLocalizedDescFormat(dataEntry.desc, data.maxCount);
        claimBtn.gameObject.SetActive(false);
    }

    public void SetData(RewardData data, RewardDataEntry dataEntry, bool isReadOnly = false)
    {
        if (data == null || dataEntry == null) return;
        SetReadOnly(isReadOnly);
        _rewardData      = data;
        _rewardDataEntry = dataEntry;
        _personalBestData      = null;
        _personalBestDataEntry = null;

        RefreshInfo();
        RefreshCheat();
    }

    private void RefreshInfo()
    {
        if (_rewardData == null || _rewardDataEntry == null) return;
        var data      = _rewardData;
        var dataEntry = _rewardDataEntry;

        var conditionEntry = dataEntry.conditions != null && data.progress < dataEntry.conditions.Length
            ? dataEntry.conditions[data.progress]
            : null;
        var firstCondition = dataEntry.conditions != null && dataEntry.conditions.Length > 0
            ? dataEntry.conditions[0]
            : null;
        var locked = firstCondition != null && data.count < firstCondition.condition;

        // countTxt shows a condition milestone: firstCondition while still below it, otherwise the
        // largest condition value already reached (smaller-but-nearest).
        var displayCount = data.count;
        if (firstCondition != null)
        {
            if (data.count < firstCondition.condition)
            {
                displayCount = firstCondition.condition;
            }
            else
            {
                displayCount = firstCondition.condition;
                foreach (var c in dataEntry.conditions)
                {
                    if (c != null && c.condition <= data.count && c.condition > displayCount)
                        displayCount = c.condition;
                }
            }
        }

        // Never display beyond the current tier's threshold — the raw count can run far past it
        // (progress only advances on claim), so cap the shown milestone at the active condition.
        if (conditionEntry != null && displayCount > conditionEntry.condition)
            displayCount = conditionEntry.condition;

        // The DESCRIPTION advances to the NEXT tier once the current tier's threshold is met (the
        // progress-anchored goal to work toward next); falls back to conditionEntry when there is no
        // next tier.
        var displayEntry = conditionEntry;
        if (conditionEntry != null && data.count >= conditionEntry.condition
            && dataEntry.conditions != null && data.progress + 1 < dataEntry.conditions.Length
            && dataEntry.conditions[data.progress + 1] != null)
        {
            displayEntry = dataEntry.conditions[data.progress + 1];
        }

        // VISUALS (frame sprite + count color/material) are anchored on the claimed progress, NOT the raw
        // count: they show the tier just below the current progress (progress - 1, the last claimed tier)
        // until the count reaches the current progress tier's condition, then advance to that progress
        // tier. They never jump past it even when the count has run far ahead. E.g. conditions
        // [1,3,5,10,50,100], progress 1 (condition 3): count 2 -> condition 1, count 50 -> condition 3
        // (never condition 50); progress 0, count 100 -> condition 1. Index clamped to the valid range.
        RewardDataConditionEntry styleEntry = null;
        if (dataEntry.conditions != null && dataEntry.conditions.Length > 0)
        {
            int styleIdx = (conditionEntry != null && data.count >= conditionEntry.condition)
                ? data.progress
                : data.progress - 1;
            styleIdx = Mathf.Clamp(styleIdx, 0, dataEntry.conditions.Length - 1);
            styleEntry = dataEntry.conditions[styleIdx];
        }

        countTxt.text = displayCount.ToString();
        var frameEntry = styleEntry != null && frameConfig != null
            ? frameConfig.GetFrame(styleEntry.frameType)
            : null;
        if (locked)
        {
            countTxt.fontSharedMaterial = frameConfig.lockedMat;
            Color lockedCountColor = frameConfig.lockedColor;
            lockedCountColor.a = 1f;
            countTxt.color = lockedCountColor;
        }
        else if (frameEntry?.dataEntry != null)
        {
            countTxt.fontSharedMaterial = frameEntry.dataEntry.frameMat;
            Color frameCountColor = frameEntry.dataEntry.frameColor;
            frameCountColor.a = 1f;
            countTxt.color = frameCountColor;
        }
        // Single-condition rewards don't display a running count.
        var hasMultipleConditions = dataEntry.conditions != null && dataEntry.conditions.Length > 1;
        countTxt.gameObject.SetActive(hasMultipleConditions);

        // Locked (below first condition) → show lockedFrameInfo and hide the mascot; otherwise show the mascot.
        var mascotSprite = dataEntry.mascotInfo;
        if (mascotSprite != null) mascot.sprite = mascotSprite;
        if (ColorUtility.TryParseHtmlString(locked ? lockedMascotColor : unlockedMascotColor, out var mascotColor))
            mascot.color = mascotColor;
        if (locked)
        {
            mascot.sprite = config != null ? config.GetLockedFrameInfo(dataEntry) : dataEntry.lockedFrameInfo;
            mascot.gameObject.SetActive(true);
            frame.gameObject.SetActive(false);
        }
        else
        {
            frame.gameObject.SetActive(false);
            mascot.gameObject.SetActive(true);
        }

        // The unlock bar tracks progress toward the first tier and lives only until that tier is claimed.
        // Once ANY tier has been claimed (progress advanced past 0, or a single-tier reward marked claimed)
        // the bar is retired for good and the date takes its place from then on.
        bool everClaimed = data.progress > 0 || data.isClaimed;

        // Date is shown only after the first claim; before that the unlock bar occupies its place.
        // On another user's profile (read-only) the unlock bar is always hidden (like the claim
        // button), so the date shows when the server sent one — but only once they've actually
        // reached the unlocked state (count past the first tier). A date on a still-locked
        // achievement (e.g. a stale/partial server value) must not surface a date background.
        bool hasDate = !string.IsNullOrEmpty(data.date);
        dateBg.SetActive(_isReadOnly ? (hasDate && !locked) : (everClaimed && firstCondition != null));

        dateTxt.text = data.date ?? "";
        // Once the final tier has been claimed (max progress), show the completion message instead of
        // the next-tier description. A single-condition reward has no progress tiers to advance through
        // (progress-based logic would read as complete from the start), so it's complete purely once its
        // count reaches that one condition.
        bool isComplete;
        if (dataEntry.conditions == null || dataEntry.conditions.Length == 0)
            isComplete = false;
        else if (dataEntry.conditions.Length == 1)
            isComplete = firstCondition != null && data.count >= firstCondition.condition;
        else
            isComplete = data.progress >= dataEntry.conditions.Length - 1
                         && conditionEntry != null
                         && data.count >= conditionEntry.condition;
        var rewardDesc = isComplete ? (dataEntry.completeText ?? "") : (displayEntry?.desc ?? "");
        SetLocalizedDesc(rewardDesc);
        claimBtn.gameObject.SetActive(!_isReadOnly && conditionEntry != null && data.count >= conditionEntry.condition && !data.isClaimed);

        // Unlock progress bar: fills toward the first tier's threshold. Shown only before the first claim
        // (partial while working toward it, full once reached and awaiting claim). After the first claim
        // it stays hidden and the date is shown instead.
        bool showSlider = !_isReadOnly && !everClaimed && conditionEntry != null;
        if (unlockSlider != null) unlockSlider.gameObject.SetActive(showSlider);
        if (showSlider)
        {
            int cur = Mathf.Min(data.count, conditionEntry.condition);
            if (progressTxt != null) progressTxt.text = $"{cur}/{conditionEntry.condition}";
            if (unlockSlider != null)
            {
                float rawProgress = conditionEntry.condition > 0
                    ? Mathf.Clamp01((float)data.count / conditionEntry.condition)
                    : 0f;
                unlockSlider.value = SliderHelper.GetDisplayProgress(rawProgress);
            }
        }
    }
}