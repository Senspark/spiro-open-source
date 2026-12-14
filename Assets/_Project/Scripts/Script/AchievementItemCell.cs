using System;
using Spiro.Shared;
using Spiro.Localization;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Utilities;

public class AchievementItemCell : MonoBehaviour
{
    [SerializeField] private GameObject newBadge;
    [SerializeField] private Image frame;
    [SerializeField] private Image mascot;
    [SerializeField] private TextMeshProUGUI countTxt;
    [SerializeField] private TextMeshProUGUI titleTxt;
    [SerializeField] private TextMeshProUGUI infoTxt;
    [SerializeField] private Button infoBtn;
    [SerializeField] private Image frameShadow;
    [SerializeField] private TextMeshProUGUI titleShadow;
    [SerializeField] private GameObject item;

    [SerializeField] private AchievementConfig config;
    [SerializeField] private AchievementFrameConfig frameConfig;
    [SerializeField] private LeaderboardConfig leaderboardConfig;
    
    private Action _onOpenInfo;
    private AchievementType _cellType;
    private bool _isReward;
    // Viewing another user's achievements: no "new" badge and no writes to the current user's
    // AchievementManager (isNew / ClearIsNew). Tapping still opens the info popup via openInfo.
    private bool _isReadOnly;

    private void OnEnable()
    {
        infoBtn.onClick.AddListener(HandleInfo);
    }

    private void OnDisable()
    {
        infoBtn.onClick.RemoveListener(HandleInfo);
    }

    public void SetData(
        PersonalBestData data,
        PersonalBestDataEntry dataEntry,
        Action<PersonalBestData, PersonalBestDataEntry> openInfo,
        bool isReadOnly = false)
    {
        _isReadOnly = isReadOnly;
        item.SetActive(true);
        if (data == null || dataEntry == null)
        {
            item.SetActive(false);
            return;
        }
        // Personal best cells display the all-time record (maxCount) + the date it was set,
        // not today's running count.
        _cellType   = data.type;
        _isReward   = false;
        _onOpenInfo = openInfo != null ? () => openInfo(data, dataEntry) : null;

        var frameEntry = frameConfig != null ? frameConfig.GetFrame(data.type) : null;
        if (frameEntry?.dataEntry?.frameImg != null) frame.sprite = frameEntry.dataEntry.frameImg;
        // SeasonRankRecord's frame is the league-tier achievement icon from LeaderboardConfig, matching
        // the tier (data.league) the record was set at — not a static AchievementFrameConfig sprite.
        if (data.type == AchievementType.SeasonRankRecord && leaderboardConfig != null)
        {
            var leagueIcon = leaderboardConfig.GetAchievementIcon((Spiro.Leaderboard.League)data.league);
            if (leagueIcon != null) frame.sprite = leagueIcon;
        }
        SetTitleText(dataEntry.name ?? "");
        SetInfoText(data.date ?? "");

        countTxt.text = data.maxCount.ToString();
        countTxt.gameObject.SetActive(data.maxCount > 0);
        if (frameEntry?.dataEntry != null)
        {
            ApplyCountMaterial(frameEntry.dataEntry.frameMat);
            countTxt.color = frameEntry.dataEntry.frameColor;
        }

        mascot.gameObject.SetActive(false);
        newBadge.SetActive(data.isNew && !isReadOnly);
    }

    public void SetData(
        RewardData data,
        RewardDataEntry dataEntry,
        Action<RewardData, RewardDataEntry> openInfo,
        bool isReadOnly = false)
    {
        if (data == null || dataEntry == null) return;
        _isReadOnly = isReadOnly;
        _cellType   = data.type;
        _isReward   = true;
        _onOpenInfo = openInfo != null ? () => openInfo(data, dataEntry) : null;

        var conditionEntry = dataEntry.conditions != null && data.progress < dataEntry.conditions.Length
            ? dataEntry.conditions[data.progress]
            : null;

        // Flag the cell as "new" (shows newBadge below) once the count reaches the current
        // progress tier's condition and that tier hasn't been claimed yet — i.e. there's a
        // reward ready to claim at this tier.
        if (!isReadOnly && conditionEntry != null && data.count >= conditionEntry.condition && !data.isClaimed)
            data.isNew = true;

        // Single-condition rewards don't show a running count — only multi-condition (tiered) ones do.
        var hasMultipleConditions = dataEntry.conditions != null && dataEntry.conditions.Length > 1;

        // Visuals (frame sprite + count color/material) are anchored on the claimed progress, NOT the raw
        // count (matching AchievementInfo): they show the tier just below the current progress
        // (progress - 1, the last claimed tier) until the count reaches the current progress tier's
        // condition, then advance to that progress tier. They never jump past it even when the count has
        // run far ahead. E.g. conditions [1,3,5,10,50,100], progress 1 (condition 3): count 2 -> condition
        // 1, count 50 -> condition 3 (never condition 50); progress 0, count 100 -> condition 1. Index
        // clamped to the valid range. The shown count number (capped at conditionEntry below), the
        // "X of N" info text, and the claim flow still use conditions[progress].
        RewardDataConditionEntry styleEntry = null;
        if (dataEntry.conditions != null && dataEntry.conditions.Length > 0)
        {
            int styleIdx = (conditionEntry != null && data.count >= conditionEntry.condition)
                ? data.progress
                : data.progress - 1;
            styleIdx = Mathf.Clamp(styleIdx, 0, dataEntry.conditions.Length - 1);
            styleEntry = dataEntry.conditions[styleIdx];
        }

        AchievementFrameEntry frameEntry = null;
        if (styleEntry != null && frameConfig != null)
        {
            frameEntry = frameConfig.GetFrame(styleEntry.frameType);
            if (frameEntry?.dataEntry?.frameImg != null)
            {
                frame.sprite = frameEntry.dataEntry.frameImg;
            }
        }
        
        if (hasMultipleConditions)
        {
            if (infoTxt != null)
            {
                // "X of N": X = how many thresholds the count has reached. The final N/N is only shown
                // once the last tier is claimed OR the count has moved strictly beyond the final
                // threshold — reaching the final threshold exactly but not yet claiming stays at (N-1)/N.
                // e.g. conditions [1,100,1000]: count 1 -> 1/3; count 100 -> 2/3; count 1000 unclaimed
                // -> 2/3, claimed -> 3/3; count > 1000 -> 3/3.
                int condCount = dataEntry.conditions.Length;
                int reached = 0;
                for (int ci = 0; ci < condCount; ci++)
                    if (data.count >= dataEntry.conditions[ci].condition)
                        reached++;
                int lastCond = dataEntry.conditions[condCount - 1].condition;
                int shown = reached < condCount
                    ? reached
                    : (data.isClaimed || data.count > lastCond) ? condCount : condCount - 1;
                infoTxt.text = LocalizationService.Format("count_of_condition", shown, condCount);
            }
            SetTitleText(dataEntry?.name ?? "");
        }
        else
        {
            SetInfoText("");
            SetTitleText(dataEntry?.name ?? "");
        }

        var firstCondition = dataEntry.conditions != null && dataEntry.conditions.Length > 0
            ? dataEntry.conditions[0]
            : null;
        var showShadow = firstCondition != null && data.count < firstCondition.condition;
        
        // Locked state
        var lockedFrame = AchievementManager.Instance != null
            ? config.GetLockedFrame(dataEntry)
            : dataEntry.lockedFrame;
        frameShadow.sprite = lockedFrame;
        frameShadow.gameObject.SetActive(showShadow);
        if (showShadow) frame.sprite = lockedFrame;
        mascot.gameObject.SetActive(!showShadow);
        
        // Info text
        if (infoTxt != null) infoTxt.gameObject.SetActive(!showShadow);

        titleShadow.gameObject.SetActive(showShadow);

        // countTxt always shows a condition milestone: firstCondition when the count is still below it,
        // otherwise the largest condition value that the count has already reached (smaller-but-nearest).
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

        var locked = firstCondition != null && data.count < firstCondition.condition;

        // Count color and frame are sourced from styleEntry (computed above): the progress-anchored tier
        // (progress - 1 until the progress tier's condition is reached, then progress).

        // count text
        countTxt.text = displayCount.ToString();
        if (locked)
        {
            ApplyCountMaterial(frameConfig.lockedMat);
            countTxt.color = frameConfig.lockedColor;
        }
        else if (frameEntry?.dataEntry != null)
        {
            ApplyCountMaterial(frameEntry.dataEntry.frameMat);
            countTxt.color = frameEntry.dataEntry.frameColor;
        }
        // Single-condition rewards don't display a running count.
        countTxt.gameObject.SetActive(hasMultipleConditions);
        
        var mascotSprite = dataEntry.mascot;
        if (mascotSprite != null) mascot.sprite = mascotSprite;
        newBadge.SetActive(data.isNew && !isReadOnly);
    }

    // The prefix every count-style material (frameMat / lockedMat in AchievementFrameConfig) is
    // authored against — the reference LiberationSans SDF font's style catalog
    // (Fonts & Materials/LiberationSans SDF - <suffix>, see LocalizationService.ResolveMaterialVariant).
    private const string CountStyleFontPrefix = "LiberationSans SDF - ";

    /// <summary>
    /// Assigns a count-style material to <see cref="countTxt"/>, but re-based onto whatever font the
    /// count text is currently using. The frameMat/lockedMat assets are authored on the reference
    /// LiberationSans SDF font; under a language whose font is swapped (e.g. NotoSansJP), LocalizedText
    /// re-fonts the count only on enable / language change — so a plain RefreshAchievement (no active
    /// toggle, no language switch) would otherwise leave the LiberationSans atlas material on the JP
    /// text and render the digits in the wrong font. Resolving the matching variant for the current
    /// font keeps the style while honoring the active localization font.
    /// </summary>
    private void ApplyCountMaterial(Material styleMaterial)
    {
        if (styleMaterial == null || countTxt == null) return;

        var font = countTxt.font;
        // No swap in effect (font missing, or still the reference LiberationSans font) → the authored
        // material is already correct, and the style name isn't a catalog suffix we can re-base.
        if (font == null || font.name == "LiberationSans SDF" || !styleMaterial.name.StartsWith(CountStyleFontPrefix))
        {
            countTxt.fontSharedMaterial = styleMaterial;
            return;
        }

        var suffix = styleMaterial.name.Substring(CountStyleFontPrefix.Length);
        var variant = LocalizationService.ResolveMaterialVariant(font, suffix);
        countTxt.fontSharedMaterial = variant != null ? variant : styleMaterial;
    }

    private void SetTitleText(string text)
    {
        // The achievement name doubles as its localization key: normalize to snake_case
        // (spaces → underscores, lowercased) and feed it to the LocalizedText components so
        // the title + its shadow are translated.
        var key = (text ?? "").Replace(" ", "_").ToLowerInvariant();
        SetLocalizedText(titleTxt, key);
        SetLocalizedText(titleShadow, key);
    }

    private static void SetLocalizedText(TextMeshProUGUI txt, string key)
    {
        if (txt == null) return;
        var localized = txt.GetComponent<LocalizedText>();
        if (localized != null) localized.SetText(key);
        else txt.text = key;
    }

    private void SetInfoText(string text)
    {
        if (infoTxt != null) infoTxt.text = text;
    }

    private void HandleInfo()
    {
        FunnelTrackingService.Instance.SetFeatureName($"achivement_info_{_cellType}");
        VibrationHelper.Vibrate();
        if (!_isReward && !_isReadOnly)
        {
            AchievementManager.Instance?.ClearIsNew(_cellType);
            newBadge.SetActive(false);
        }
        _onOpenInfo?.Invoke();
    }
}
