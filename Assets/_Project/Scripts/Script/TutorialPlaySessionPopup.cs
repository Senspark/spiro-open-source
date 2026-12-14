using System.Collections;
using Spiro.Shared;
using UnityEngine;

public class TutorialPlaySessionPopup : MonoBehaviour
{
    [SerializeField] private Panel[] tutorialPanels;
    [SerializeField] private RectTransform frame;

    private Panel _currentPanel;
    
    // Tracks the linear progress through the tutorialPanels array
    public static int CurrentStepIndex = 0;
    
    // Used by MeditateController to know when the intro dialogue is done and it should wait for the user
    // to press play (or start the countdown if it auto-starts).
    // According to the array: 0=HomePanel, 1=ToPlay, 2=MeditatePanel, 3=ToMeditate, 4=ToWaitFinish
    public bool IsIntroduceFinished => CurrentStepIndex >= 4;

    private void OnEnable()
    {
        EventManager.Instance.On(EventKey.TutorialNext, OnNextStep);
        EventManager.Instance.On(EventKey.TutorialSkip, SkipTutorial);

        GetComponent<PopupBannerOffset>()?.SetFrame(frame);

        // Re-track the panel on screen when the popup (re)opens, even if it resumed at the same index.
        _lastTrackedStepIndex = -1;
        ShowCurrentPanel();
    }

    private void OnDisable()
    {
        EventManager.Instance.Off(EventKey.TutorialNext, OnNextStep);
        EventManager.Instance.Off(EventKey.TutorialSkip, SkipTutorial);
    }

    private void ShowCurrentPanel()
    {
        if (tutorialPanels == null) return;

        foreach (var panel in tutorialPanels)
        {
            if (panel != null) panel.gameObject.SetActive(false);
        }
        
        if (CurrentStepIndex >= 0 && CurrentStepIndex < tutorialPanels.Length)
        {
            _currentPanel = tutorialPanels[CurrentStepIndex];
            if (_currentPanel != null)
            {
                _currentPanel.gameObject.SetActive(true);
                _currentPanel.ShowPanel();
            }
        }

        TrackFtueStep();

        // During ToPlay (1) and ToMeditate (3), the popup MUST NOT block raycasts,
        // so the user can click the actual game buttons underneath!
        var canvasGroup = GetComponent<CanvasGroup>();
        if (canvasGroup == null) canvasGroup = gameObject.AddComponent<CanvasGroup>();
        
        if (CurrentStepIndex == 1)
        {
            canvasGroup.blocksRaycasts = false;
            EventManager.Instance.Emit(EventKey.TutorialTrigger, Spiro.Shared.TutorialSubState.ToPlay);
        }
        else if (CurrentStepIndex == 3)
        {
            canvasGroup.blocksRaycasts = false;
            EventManager.Instance.Emit(EventKey.TutorialTrigger, Spiro.Shared.TutorialSubState.ToMeditate);
        }
        else
        {
            canvasGroup.blocksRaycasts = true;
            // Emit a state that no TutorialObject listens to, so they all RestoreRaycastTargets()
            EventManager.Instance.Emit(EventKey.TutorialTrigger, Spiro.Shared.TutorialSubState.Done);
        }
    }

    // Dedup so re-showing the same panel (e.g. a double ShowCurrentPanel) doesn't double-log.
    private static int _lastTrackedStepIndex = -1;

    // Fires the ftue_v3 step-advance event (tutorial_legacy_step) for the panel now on screen and records the
    // substate in UserService. This replaces the dead legacy dialogue path (RegisterPremiumTap no-ops
    // here because TutorialV2SubState is already Done). CurrentStepIndex → FtueV3SubState:
    // 0..4 = HomePanel(3)/ToPlay(4)/MeditatePanel(5)/ToMeditate(6)/ToWaitFinish(7); the last panel is
    // RewardPanel(9). Index 8 (the meditation session itself) has no panel and is tracked separately
    // via the GamePlayIsTutorialV2 branch.
    private void TrackFtueStep()
    {
        if (CurrentStepIndex == _lastTrackedStepIndex) return;

        FtueV3SubState? stage = CurrentStepIndex switch
        {
            0 => FtueV3SubState.HomePanel,
            1 => FtueV3SubState.ToPlay,
            2 => FtueV3SubState.MeditatePanel,
            3 => FtueV3SubState.ToMeditate,
            4 => FtueV3SubState.ToWaitFinish,
            _ => (tutorialPanels != null && CurrentStepIndex == tutorialPanels.Length - 1)
                    ? FtueV3SubState.RewardPanel
                    : (FtueV3SubState?)null
        };

        if (stage == null) return;
        _lastTrackedStepIndex = CurrentStepIndex;

        if (UserService.Instance != null)
            UserService.Instance.FtueV3SubState = stage.Value;

        // Dialogue panels (HomePanel / MeditatePanel / RewardPanel) fire per-line — each with its own
        // `content` — from TutorialDialogue.ReportLineShown, which reads the substate we just set. So
        // only fire the single step event here for action panels (no TutorialDialogue, no content).
        var dialogue = _currentPanel != null ? _currentPanel.GetComponentInChildren<TutorialDialogue>(true) : null;
        if (dialogue == null)
            FtueV3StepAnalytics.TrackInteraction(stage.Value, stage.Value.ToString());
    }

    public void OnNextStep()
    {
        CurrentStepIndex++;
        Debug.Log($"[TutorialPlaySessionPopup] OnNextStep called! CurrentStepIndex is now {CurrentStepIndex}");
        
        if (CurrentStepIndex >= tutorialPanels.Length)
        {
            PopupManager.Instance.Hide("TutorialPlaySessionPopup");
            PopupManager.Instance?.HideChooseMode();
            
            if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
            {
                Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: false);
                GameNavigationService.Instance?.GoBack();
                return;
            }

            // End of tutorial flow (Module D). Advance to ShowOffer and return to Home.
            Spiro.Shared.NewTutorialManager.CurrentModule = Spiro.Shared.NewTutorialModule.ShowOffer;
            GameNavigationService.Instance?.GoBack();
            return;
        }
        
        ShowCurrentPanel();
        StartCoroutine(SetLastSiblingNextFrame());
    }

    private IEnumerator SetLastSiblingNextFrame()
    {
        yield return null;
        gameObject.transform.SetAsLastSibling();
    }

    public void SkipTutorial()
    {
        LogManager.Log("[TutorialPlaySessionPopup] Skip called.");

        // Record the skip against the panel the user bailed from (index 3 HomePanel when skipping at
        // the start), matching the legacy skip-tracking. Fire before resetting CurrentStepIndex below.
        if (UserService.Instance != null)
            FtueV3StepAnalytics.TrackInteraction(UserService.Instance.FtueV3SubState, FtueV3Interaction.SkipTutorial);

        CurrentStepIndex = tutorialPanels.Length;
        PopupManager.Instance.Hide("TutorialPlaySessionPopup");
        PopupManager.Instance?.HideChooseMode();
        
        if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
        {
            bool inMeditateScene = ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene == "MeditateScene";
            Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: !inMeditateScene);
            
            if (inMeditateScene)
            {
                GameNavigationService.Instance?.GoBack();
            }
            return;
        }

        Spiro.Shared.NewTutorialManager.CurrentModule = Spiro.Shared.NewTutorialModule.ShowOffer;

        if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene == "MeditateScene")
        {
            GameNavigationService.Instance?.GoBack();
        }
        else
        {
            Spiro.Shared.NewTutorialManager.ContinueFTUEFlow();
        }
    }
    
    public void ShowEndSession()
    {
        // When the 3 minute countdown finishes, jump to the last panel (RewardPanel)
        if (tutorialPanels != null && tutorialPanels.Length > 0)
        {
            CurrentStepIndex = tutorialPanels.Length - 1;
            ShowCurrentPanel();
        }
    }
}
