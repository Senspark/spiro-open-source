using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Spiro.Localization;
using Spiro.Shared;
using Spiro.Shop;
using Utilities;

/// <summary>
/// Pre-registration reward popup — shown once when PreRegistrationRewardService
/// confirms (via the server) that the account is eligible for the reward.
/// See docs/pre_registration_reward.md.
///
/// The reward items are already granted and saved by the time this popup is shown
/// (PreRegistrationRewardService does that before calling PopupManager.ShowPreRegistrationReward).
/// Tapping Claim just hides this popup and shows the same BuySummaryPopup used by the shop's
/// buy flow, once per item group (box fish tank items, then box fish/landscape items).
///
/// The 3 item slots are still visual placeholders only — not yet data-bound.
/// </summary>
public class PreRegistrationRewardPopup : MonoBehaviour
{
    [Header("UI References")]
    public TMP_Text titleText;
    public Button   claimButton;
    public TMP_Text claimButtonLabel;

    [Header("Reward Item Slots (placeholder — not yet data-bound)")]
    public Image itemIcon1;
    public Image itemIcon2;
    public Image itemIcon3;

    private List<ShopItemResult> _boxFishTankItems;
    private List<ShopItemResult> _boxFishLandscapeItems;

    private LocalizedText _titleLocalized;
    private LocalizedText _claimButtonLabelLocalized;

    private void Awake()
    {
        _titleLocalized             = titleText        != null ? titleText.GetComponent<LocalizedText>()        : null;
        _claimButtonLabelLocalized  = claimButtonLabel  != null ? claimButtonLabel.GetComponent<LocalizedText>() : null;

        if (claimButton != null)
            claimButton.onClick.AddListener(OnClaim);

        gameObject.SetActive(false);
    }

    // ── Public API ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Configure the popup with the already-granted reward items before Show().
    /// Claim later shows a BuySummaryPopup per group (boxFishTankItems, then boxFishLandscapeItems).
    /// </summary>
    public void Configure(List<ShopItemResult> boxFishTankItems, List<ShopItemResult> boxFishLandscapeItems)
    {
        _boxFishTankItems      = boxFishTankItems;
        _boxFishLandscapeItems = boxFishLandscapeItems;

        if (_titleLocalized != null) _titleLocalized.SetText("pre_registration_reward");
        else if (titleText != null) titleText.text = "Pre-registration Reward";

        if (_claimButtonLabelLocalized != null) _claimButtonLabelLocalized.SetText("claim");
        else if (claimButtonLabel != null) claimButtonLabel.text = "Claim";
    }

    public void Show()
    {
        gameObject.SetActive(true);
    }

    public void Hide()
    {
        gameObject.SetActive(false);
    }

    // ── Private handlers ───────────────────────────────────────────────────────

    // Items were already granted and saved by PreRegistrationRewardService before this popup
    // was shown — Claim just dismisses it and shows the same BuySummaryPopup the shop's buy
    // flow uses, once per item group.
    private void OnClaim()
    {
        VibrationHelper.Vibrate();

        Hide();
        ShowSummaryChainAsync().Forget();
    }

    // Runs on UniTask's own player-loop hook rather than this component's Update, so it keeps
    // running after Hide() deactivates this GameObject (a Unity coroutine on this component
    // would be killed the instant SetActive(false) runs).
    //
    // PopupManager caches a single PopupBuySummary instance and PopupBuySummary.HandleClose()
    // itself calls Hide() right after invoking our onClose callback — so showing the next group
    // synchronously from inside that callback gets immediately stomped by that trailing Hide().
    // Awaiting a frame between groups lets the first HandleClose() fully finish before the same
    // cached instance is reused for the next group.
    private async UniTaskVoid ShowSummaryChainAsync()
    {
        await ShowBuySummaryAndWaitAsync(_boxFishTankItems, "box_fish_tank");
        await ShowBuySummaryAndWaitAsync(_boxFishLandscapeItems, "box_fish_landscape");
        PopupManager.Instance?.Hide(PopupManager.BuySummary);
    }

    // Shows PopupBuySummary for one item group and waits until it's been closed. Skips
    // straight through if there's nothing to show (e.g. inventory slots were full so
    // CreateItems granted fewer/none of that type).
    private async UniTask ShowBuySummaryAndWaitAsync(List<ShopItemResult> items, string typeLocalizationKey)
    {
        if (items == null || items.Count == 0) return;

        var go = PopupManager.Instance?.GetOrLoad(PopupManager.BuySummary);
        if (go == null)
        {
            LogManager.LogWarning("[PreRegistrationRewardPopup] BuySummaryPopup prefab not found — run PopupPrefabsBuilder.");
            return;
        }

        bool closed = false;
        go.SetActive(true);
        PopupManager.Instance?.LogPopupOpen(PopupManager.BuySummary, "pre_registration_reward");
        var title = LocalizationService.Format("all_minted_x", (LocalizationService.Resolve(typeLocalizationKey) ?? typeLocalizationKey).ToUpperInvariant());
        go.GetComponent<PopupBuySummary>()?.Show(title, items, () => closed = true);

        while (!closed) await UniTask.Yield();
    }
}
