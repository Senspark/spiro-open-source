using System;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

public class DailyTutorialPopup : MonoBehaviour
{
    [SerializeField] private Panel dailyWalking;
    [SerializeField] private Panel starCoreCollecting;
    [SerializeField] private Panel kcalCollecting;
    [SerializeField] private Button[] continueBtn;

    private InformationType _type;

    private void OnEnable()
    {
        foreach (var btn in continueBtn)
            if (btn != null) btn.onClick.AddListener(OnContinue);
    }

    private void OnDisable()
    {
        foreach (var btn in continueBtn)
            if (btn != null) btn.onClick.RemoveListener(OnContinue);
    }

    public void Show(InformationType type)
    {
        VibrationHelper.Vibrate();
        _type = type;
        gameObject.SetActive(true);
        dailyWalking.gameObject.SetActive(type == InformationType.Walking);
        starCoreCollecting.gameObject.SetActive(type == InformationType.StarCore);
        kcalCollecting.gameObject.SetActive(type == InformationType.Kcal);
        ShowPopup();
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
        }
    }
    
    private void OnContinue()
    {
        VibrationHelper.Vibrate();
        HidePopup(() =>
        {
            PopupManager.Instance?.Hide(PopupManager.Information);
            
            switch (_type)
            {
                case InformationType.Walking:
                    if (UserService.Instance.WalkingTutorialState < WalkingTutorialState.Done)
                    {
                        var go = PopupManager.Instance?.GetOrLoad(PopupManager.Information);
                        if (go == null) return;
                        go.GetComponent<InformationPopup>()?.Show(InformationType.Walking);
                        PopupManager.Instance?.LogPopupOpen(PopupManager.Information, "daily_tutorial_flow");
                        UserService.Instance.WalkingTutorialState = WalkingTutorialState.Done;
                    }
                    GameNavigationService.Instance.LoadScene("WalkingScene");
                    break;
                case InformationType.StarCore:
                    if (UserService.Instance.StarCoreTutorialState < StarCoreTutorialState.Done)
                    {
                        var go = PopupManager.Instance?.GetOrLoad(PopupManager.Information);
                        if (go == null) return;
                        go.GetComponent<InformationPopup>()?.Show(InformationType.StarCore);
                        PopupManager.Instance?.LogPopupOpen(PopupManager.Information, "daily_tutorial_flow");
                        UserService.Instance.StarCoreTutorialState = StarCoreTutorialState.Done;
                    }
                    GameNavigationService.Instance.LoadScene("StarCoreScene");
                    break;
                case InformationType.Kcal:
                    if (UserService.Instance.KcalTutorialState < KcalTutorialState.Done)
                    {
                        var go = PopupManager.Instance?.GetOrLoad(PopupManager.Information);
                        if (go == null) return;
                        go.GetComponent<InformationPopup>()?.Show(InformationType.Kcal);
                        PopupManager.Instance?.LogPopupOpen(PopupManager.Information, "daily_tutorial_flow");
                        UserService.Instance.KcalTutorialState = KcalTutorialState.Done;
                    }
                    GameNavigationService.Instance.LoadScene("KcalScene");
                    break;
            }
        });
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
            default:
                onComplete?.Invoke();
                break;
        }
    }
}