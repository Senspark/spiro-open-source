using System;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using Spiro.Inventory;
using Spiro.Shop;
using Utilities;

/// <summary>
/// Shown when the user doesn't have enough diamonds (tokens) for an action.
/// Three buttons:
///   • okBtn        → close the popup and run the caller-supplied action (added later).
///   • laterBtn     → close the popup only.
///   • goToShopBtn  → close the popup and navigate to the Shop scene.
/// The ok action is supplied per-open via <see cref="Configure"/> so this popup stays a
/// dumb dialog; the caller keeps ownership of what "ok" does.
/// </summary>
public class BuyDiamondPopup : MonoBehaviour
{
    [SerializeField] private Button okBtn;
    [SerializeField] private Button laterBtn;
    [SerializeField] private Button goToShopBtn;

    // Supplied per-open by PopupManager.ShowBuyDiamond.
    private Action _onOk;

    private void Awake()
    {
        if (okBtn) okBtn.onClick.AddListener(OnOkClicked);
        if (laterBtn) laterBtn.onClick.AddListener(OnLaterClicked);
        if (goToShopBtn) goToShopBtn.onClick.AddListener(OnGoToShopClicked);
    }

    private void OnDestroy()
    {
        if (okBtn) okBtn.onClick.RemoveListener(OnOkClicked);
        if (laterBtn) laterBtn.onClick.RemoveListener(OnLaterClicked);
        if (goToShopBtn) goToShopBtn.onClick.RemoveListener(OnGoToShopClicked);
    }

    /// <summary>
    /// Set the ok action and button layout for this open. Called by PopupManager before the popup
    /// is shown. When <paramref name="source"/> contains "shop" the user is already in the shop, so
    /// only the OK button is shown (Later / Go To Shop are hidden); otherwise OK is hidden and the
    /// Later / Go To Shop buttons are shown so the user can navigate to the shop.
    /// </summary>
    public void Configure(Action onOk, string source)
    {
        _onOk = onOk;

        bool fromShop = !string.IsNullOrEmpty(source) &&
                        source.IndexOf("shop", StringComparison.OrdinalIgnoreCase) >= 0;

        if (okBtn) okBtn.gameObject.SetActive(fromShop);
        if (laterBtn) laterBtn.gameObject.SetActive(!fromShop);
        if (goToShopBtn) goToShopBtn.gameObject.SetActive(!fromShop);
    }

    private void OnOkClicked()
    {
        VibrationHelper.Vibrate();
        PopupManager.Instance?.Hide(PopupManager.BuyDiamond);
        ShopSceneManager.RequestScrollToDiamond();
        _onOk?.Invoke();
    }

    private void OnLaterClicked()
    {
        VibrationHelper.Vibrate();
        PopupManager.Instance?.Hide(PopupManager.BuyDiamond);
    }

    private void OnGoToShopClicked()
    {
        // VibrationHelper.Vibrate();
        PopupManager.Instance?.Hide(PopupManager.BuyDiamond);
        GameNavigationService.Instance?.GoToShop(AquariumTab.FishTank);
        ShopSceneManager.RequestScrollToDiamond();
    }
}
