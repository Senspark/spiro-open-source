using System;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

public enum InformationType
{
    Walking,
    StarCore,
    Feeding,
    Fusion,
    Kcal
}

public class InformationPopup : MonoBehaviour
{
    [SerializeField] private InformationPanel dailyWalking;
    [SerializeField] private InformationPanel starCoreCollecting;
    [SerializeField] private InformationPanel kcalCollecting;
    [SerializeField] private InformationPanel fishFeeding;
    [SerializeField] private InformationPanel fusion;
    [SerializeField] private Button closeBtn;

    private InformationType _type;
    private bool _bannerWasVisible;

    private void OnEnable()
    {
        if (closeBtn != null) closeBtn.onClick.AddListener(OnClose);

        // Always hide the banner ad while this popup is open so its content uses the full screen — no
        // banner-offset detection (it's excluded from PopupBannerOffset in PopupManager). Remember the
        // banner's prior state so it's only restored on close if it was actually showing.
        _bannerWasVisible = AdsManager.Instance?.IsBannerVisible ?? false;
        AdsManager.Instance?.ToggleBanner(false);
    }

    private void OnDisable()
    {
        if (closeBtn != null) closeBtn.onClick.RemoveListener(OnClose);

        // Show the banner again when the popup closes (only if it was visible before it opened).
        if (_bannerWasVisible) AdsManager.Instance?.ToggleBanner(true);
    }

    public void Show(InformationType type)
    {
        VibrationHelper.Vibrate();
        _type = type;
        gameObject.SetActive(true);
        dailyWalking.gameObject.SetActive(type == InformationType.Walking);
        starCoreCollecting.gameObject.SetActive(type == InformationType.StarCore);
        kcalCollecting.gameObject.SetActive(type == InformationType.Kcal);
        fishFeeding.gameObject.SetActive(type == InformationType.Feeding);
        fusion.gameObject.SetActive(type == InformationType.Fusion);
        ShowPopup();
    }
    
    private void OnClose()
    {
        VibrationHelper.Vibrate();
        HidePopup(() => PopupManager.Instance?.Hide(PopupManager.Information));
    }

    private void ShowPopup()
    {
        switch (_type)
        {
            case InformationType.Walking:
                dailyWalking.ShowPanel();
                break;
            case InformationType.StarCore:
                starCoreCollecting.ShowPanel();
                break;
            case InformationType.Kcal:
                kcalCollecting.ShowPanel();
                break;
            case InformationType.Feeding:
                fishFeeding.ShowPanel();
                break;
            case InformationType.Fusion:
                fusion.ShowPanel();
                break;
        }
    }

    private void HidePopup(Action onComplete = null)
    {
        switch (_type)
        {
            case InformationType.Walking:
                dailyWalking.HidePanel(onComplete);
                break;
            case InformationType.StarCore:
                starCoreCollecting.HidePanel(onComplete);
                break;
            case InformationType.Kcal:
                kcalCollecting.HidePanel(onComplete);
                break;
            case InformationType.Feeding:
                fishFeeding.HidePanel(onComplete);
                break;
            case InformationType.Fusion:
                fusion.HidePanel(onComplete);
                if (UserService.Instance != null)
                {
                    UserService.Instance.FusionTutorialMainState = FusionTutorialMainState.Done;
                    UserService.Instance.FusionTutorialSubState = FusionTutorialSubState.Done;
                }
                break;
            default:
                onComplete?.Invoke();
                break;
        }
    }
}