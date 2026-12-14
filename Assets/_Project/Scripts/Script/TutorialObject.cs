using System;
using System.Collections.Generic;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class TutorialObject : MonoBehaviour, ICanvasRaycastFilter
{
    [SerializeField] private TutorialSubState[] triggerStates;
    public TutorialSubState[] TriggerStates => triggerStates;
    
    private Button _button;
    private Toggle _toggle;
    private readonly List<Graphic> _disabledRaycastGraphics = new();
    private static TutorialObject _activeTarget;
    private static bool _warnedMissingVisionController;

    private void Awake()
    {
        _button = GetComponentInChildren<Button>(true);
        _toggle = GetComponentInChildren<Toggle>(true);
    }

    private void OnEnable()
    {
        EventManager.Instance.On<TutorialSubState>(EventKey.TutorialTrigger, OnTutorialTrigger);
        EventManager.Instance.On(EventKey.TutorialSkip, RestoreRaycastTargets);
        if (_button != null) _button.onClick.AddListener(OnButtonClicked);
        if (_toggle != null) _toggle.onValueChanged.AddListener(OnToggleChanged);
    }

    private void OnDisable()
    {
        EventManager.Instance.Off<TutorialSubState>(EventKey.TutorialTrigger, OnTutorialTrigger);
        EventManager.Instance.Off(EventKey.TutorialSkip, RestoreRaycastTargets);
        if (_button != null) _button.onClick.RemoveListener(OnButtonClicked);
        if (_toggle != null) _toggle.onValueChanged.RemoveListener(OnToggleChanged);
        
        RestoreRaycastTargets();
    }

    private void OnDestroy()
    {
        RestoreRaycastTargets();
    }

    private void OnTutorialTrigger(TutorialSubState state)
    {
        if (triggerStates == null || Array.IndexOf(triggerStates, state) < 0)
        {
            RestoreRaycastTargets();
            return;
        }

        SetActiveTarget(this);
    }

    public static void SetActiveTarget(TutorialObject target)
    {
        if (target == null) return;

        if (_activeTarget != null && _activeTarget != target)
        {
            _activeTarget.RestoreRaycastTargets();
        }

        target.RestoreRaycastTargets();
        _activeTarget = target;
        target.BlockAllOtherUI();
        target.EnableCurrentTargetOnly();
    }

    private void BlockAllOtherUI()
    {
        var graphics = FindObjectsByType<Graphic>(FindObjectsInactive.Exclude);
        foreach (var g in graphics)
        {
            if (g == null) continue;
            if (g.gameObject == gameObject || g.transform.IsChildOf(transform)) continue;
            if (!g.raycastTarget) continue;
            _disabledRaycastGraphics.Add(g);
            g.raycastTarget = false;
        }
    }

    private void EnableCurrentTargetOnly()
    {
        foreach (var g in GetComponentsInChildren<Graphic>(true))
        {
            if (g != null) g.raycastTarget = true;
        }
    }

    public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
    {
        if (_activeTarget != this || UserService.Instance == null ||
            UserService.Instance.TutorialSubState != TutorialSubState.ToFishTankSelect)
        {
            return true;
        }

        var vision = CircleVisionController.ActiveController;
        if (vision == null)
        {
            if (!_warnedMissingVisionController)
            {
                LogManager.LogWarning("[TutorialObject] Cannot validate the fish-tank tutorial target because its vision mask is missing.");
                _warnedMissingVisionController = true;
            }

            return false;
        }

        _warnedMissingVisionController = false;
        return vision.IsScreenPointInClearArea(screenPoint);
    }
    
    private void OnButtonClicked() => TryAdvanceTutorial();

    private void OnToggleChanged(bool isOn)
    {
        if (isOn) TryAdvanceTutorial();
    }

    private void TryAdvanceTutorial()
    {
        // Support for new Module BCD tutorial
        if (Spiro.Shared.NewTutorialManager.ShouldRunModuleBCD())
        {
            // If waiting for user to click Play on HomeScene (index 1) or Start on PopupChooseMode (index 3)
            if (TutorialPlaySessionPopup.CurrentStepIndex == 1 || TutorialPlaySessionPopup.CurrentStepIndex == 3)
            {
                TutorialStepAnalytics.RegisterTap();
                EventManager.Instance.Emit(EventKey.TutorialNext);
                // Don't return here, let it process the actual button click if needed,
                // but for tutorial advancement this emit is enough.
                return;
            }
        }

        if (UserService.Instance == null) return;

        var current = UserService.Instance.TutorialSubState;
        if (current >= TutorialSubState.Done) return;

        if (triggerStates != null && Array.Exists(triggerStates, s => current <= s))
        {
            TutorialStepAnalytics.RegisterTap();
            EventManager.Instance.Emit(EventKey.TutorialNext);
        }
    }

    private void RestoreRaycastTargets()
    {
        if (_activeTarget == this)
        {
            _activeTarget = null;
        }

        foreach (var g in _disabledRaycastGraphics)
        {
            if (g != null) g.raycastTarget = true;
        }
        _disabledRaycastGraphics.Clear();
    }
}