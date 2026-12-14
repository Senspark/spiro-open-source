using System;
using System.Collections.Generic;
using UnityEngine;
using Spiro.Shared;
using Spiro.Shop;
using Utilities;

public class ToggleMeditate : MonoBehaviour
{
    [SerializeField] private GameObject onNode;
    [SerializeField] private GameObject offNode;
    
    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private GameObject meditateUI;
    [SerializeField] private CanvasGroup swapBg;

    private bool isOn = true;

    private void Awake()
    {
        isOn = MeditationManager.Instance.toggleState;
        UpdateNodeStates();
    }

    private void OnEnable()
    {
        SetState(true);
    }

    public void Toggle()
    {
        // Zen view is a premium feature — block it for users without an active subscription benefit.
        if (!SubscriptionService.HasBenefit()) return;
        VibrationHelper.Vibrate();
        isOn = !isOn;
        UpdateNodeStates();
        MeditationManager.Instance.toggleState = isOn;
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ToggleZenView,
            new Dictionary<string, object> { { "state", isOn } });
    }

    public void SetState(bool state)
    {
        if (isOn == state) return;
        isOn = state;
        UpdateNodeStates();
    }

    public bool GetState() => isOn;

    private void UpdateNodeStates()
    {
        if (onNode) onNode.SetActive(isOn);
        if (offNode) offNode.SetActive(!isOn);

        meditateUI.SetActive(isOn);
        EventManager.Instance.Emit(EventKey.ToggleMeditateChanged, isOn);
        canvasGroup.alpha = isOn ? 1f : 0.39f;
        swapBg.alpha = isOn ? 1f : 0f;
    }
}
