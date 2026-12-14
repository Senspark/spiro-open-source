using Spiro.Shared;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

public class FusionTutorialPopup : MonoBehaviour
{
    [SerializeField] private RectTransform frame;

    [Header("Home Panel")]
    [SerializeField] private Panel homePanel;
    [SerializeField] private Button btnContinue;
    [SerializeField] private Button btnClose;

    [Header("Inventory Panel")]
    [SerializeField] private Panel inventoryPanel;
    [SerializeField] private Button btnFusion;

    private Panel _currentPanel;

    private void Awake()
    {
        btnContinue.onClick.AddListener(OnBtnContinueClicked);
        btnClose.onClick.AddListener(OnBtnContinueClicked);
        btnFusion.onClick.AddListener(OnBtnFusionClicked);
    }

    private void OnDestroy()
    {
        btnContinue.onClick.RemoveListener(OnBtnContinueClicked);
        btnClose.onClick.RemoveListener(OnBtnContinueClicked);
        btnFusion.onClick.RemoveListener(OnBtnFusionClicked);
    }

    private void OnEnable()
    {
        // Hide the banner ad while the fusion tutorial is on screen; it's restored when the tutorial
        // completes (FusionSceneManager.HideTutorialPanel). This popup only ever enables during the
        // fusion tutorial flow (Home/Inventory steps).
        AdsManager.Instance?.ToggleBanner(false);

        // Point the shared banner-offset component (auto-attached by PopupManager) at this popup's
        // frame. Harmless while the banner is hidden — the offset just resets to baseline.
        GetComponent<PopupBannerOffset>()?.SetFrame(frame);

        if (UserService.Instance == null) return;

        homePanel.gameObject.SetActive(false);
        inventoryPanel.gameObject.SetActive(false);
        if (UserService.Instance.FusionTutorialMainState == FusionTutorialMainState.ReadyToShow &&
            UserService.Instance.FusionTutorialSubState == FusionTutorialSubState.ReadyToShowHome)
        {
            _currentPanel = homePanel;
        }
        else if (UserService.Instance.FusionTutorialMainState == FusionTutorialMainState.ReadyToShow &&
            UserService.Instance.FusionTutorialSubState == FusionTutorialSubState.ReadyToShowInventory)
        {
            _currentPanel = inventoryPanel;
        }
        _currentPanel.gameObject.SetActive(true);
        _currentPanel.ShowPanel();
    }

    private void OnBtnContinueClicked()
    {
        VibrationHelper.Vibrate();
        if (UserService.Instance != null)
            UserService.Instance.FusionTutorialSubState = FusionTutorialSubState.ReadyToShowInventory;
        PopupManager.Instance.Hide(PopupManager.FusionTutorial);
        GameNavigationService.Instance.LoadScene("InventoryScene");
    }
    
    private void OnBtnFusionClicked()
    {
        VibrationHelper.Vibrate();
        if (UserService.Instance != null)
            UserService.Instance.FusionTutorialSubState = FusionTutorialSubState.ReadyToShowFusion;
        PopupManager.Instance.Hide(PopupManager.FusionTutorial);
        GameNavigationService.Instance.LoadScene("FusionScene");
    }
}
