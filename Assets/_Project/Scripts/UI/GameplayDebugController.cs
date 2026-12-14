using Spiro.Shared;
using UnityEngine;

/// <summary>
/// Debug panel for the Gameplay scene.
/// Provides Inspector context menu actions to trigger UI screens and popups,
/// and fields to set mock data for testing.
/// Attach to any GameObject in the Gameplay scene.
/// </summary>
public class GameplayDebugController : MonoBehaviour
{
    // ─── Popup References ─────────────────────────────────────────────────────

    [Header("References")]
    [SerializeField] private PopupChooseMode popupChooseMode;
    [SerializeField] private StreakPopupController streakPopupController;
    [SerializeField] private RewardPopupController rewardPopupController;
    [SerializeField] private StreakRewardController streakRewardController;

    // ─── Mock Data ────────────────────────────────────────────────────────────

    [Header("Mock Data")]
    [SerializeField, Range(0, 100), Tooltip("Streak")]
    private int mockStreak = 3;

    [SerializeField, Range(0, 99999), Tooltip("Spirit Point")]
    private int mockZenPoint = 500;

    [SerializeField, Range(0, 99999), Tooltip("Star Core")]
    private int mockStarCore = 100;

    [SerializeField, Range(1, 60), Tooltip("Meditate Time (min)")]
    private int mockMeditateTime = 5;

    [ContextMenu("Apply Mock Data")]
    private void ApplyMockData()
    {
        var mgr = MeditationManager.Instance;
        mgr.streak = mockStreak;
        mgr.zenPoint = mockZenPoint;
        mgr.starCore = mockStarCore;
        mgr.meditateTime = mockMeditateTime;
        LogManager.Log($"[GameplayDebug] Applied: streak={mockStreak}, zenPoint={mockZenPoint}, starCore={mockStarCore}, meditateTime={mockMeditateTime}min");
    }

    // ─── Scene Switching ──────────────────────────────────────────────────────

    [ContextMenu("Scenes/Meditate")]
    private void ShowMeditate()
    {
        ScenePrefabNavigator.Instance?.NavigateTo("MeditateScene");
    }

    [ContextMenu("Scenes/Decor")]
    private void ShowDecor()
    {
        ScenePrefabNavigator.Instance?.NavigateTo("DecorScene");
    }

    [ContextMenu("Scenes/RandomFishTank")]
    private void ShowRandomFishTank()
    {
        ScenePrefabNavigator.Instance?.NavigateTo("RandomFishTankScene");
    }

    // ─── Popups ───────────────────────────────────────────────────────────────

    [ContextMenu("Popups/Choose Mode")]
    private void ShowChooseMode()
    {
        if (!popupChooseMode) { LogManager.LogWarning("[GameplayDebug] PopupChooseMode not assigned"); return; }
        popupChooseMode.gameObject.SetActive(true);
    }

    [ContextMenu("Popups/Streak Popup")]
    private void ShowStreakPopup()
    {
        if (!streakPopupController) { LogManager.LogWarning("[GameplayDebug] StreakPopupController not assigned"); return; }
        streakPopupController.ShowStreakPopup();
    }

    [ContextMenu("Popups/Reward Popup")]
    private void ShowRewardPopup()
    {
        if (!rewardPopupController) { LogManager.LogWarning("[GameplayDebug] RewardPopupController not assigned"); return; }
        var mgr = MeditationManager.Instance;
        float meditateSeconds = mgr.meditateTime * 60f;
        rewardPopupController.SetMeditationTimes(meditateSeconds, meditateSeconds);
        rewardPopupController.ShowRewardPopup();
    }

    [ContextMenu("Popups/Streak Reward (5-day)")]
    private void ShowStreakReward()
    {
        if (!streakRewardController) { LogManager.LogWarning("[GameplayDebug] StreakRewardController not assigned"); return; }
        streakRewardController.ShowStreakReward();
    }

    [Header("Popups")]
    [SerializeField, Tooltip("Drop Message")]
    private string dropMessage = "Test notification!";

    [ContextMenu("Popups/Drop Popup")]
    private void ShowDropPopup()
    {
        EventManager.Instance.Emit(EventKey.ShowPopupFull, dropMessage);
    }

    // ─── Close All ────────────────────────────────────────────────────────────

    [ContextMenu("Close All Popups")]
    private void CloseAllPopups()
    {
        if (popupChooseMode) popupChooseMode.gameObject.SetActive(false);
        if (streakPopupController) streakPopupController.gameObject.SetActive(false);
        if (rewardPopupController) rewardPopupController.gameObject.SetActive(false);
        if (streakRewardController) streakRewardController.gameObject.SetActive(false);
    }
}
