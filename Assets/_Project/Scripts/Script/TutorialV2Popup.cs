using System.Collections;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class TutorialV2Popup : MonoBehaviour
{
    [SerializeField] private GameObject cooldown;
    [SerializeField] private Image cooldownImg;
    [SerializeField] private TextMeshProUGUI cooldownTxt;
    [SerializeField] private Panel[] tutorialPanels;
    // The current V2 substep is the single source of truth in UserService.TutorialV2SubState (mirrors
    // the free tutorial's UserService.TutorialSubState). Panel order matches the enum
    // (Introduce → ToWaitFinish → EndSession), so (int)substep is the index into tutorialPanels and
    // Done == tutorialPanels.Length. TutorialDialogue reads the same property to attribute premium taps.

    public bool IsIntroduceFinished =>
        UserService.Instance != null && UserService.Instance.TutorialV2SubState >= TutorialV2SubState.ToPremiumMediate;

    private Coroutine _cooldownRoutine;
    private float _totalDuration;
    private System.DateTime _targetEndTime;
    // Last whole-second value written to cooldownTxt, so the per-frame refresh only touches TMP when
    // the displayed number actually changes. -1 = nothing shown yet.
    private int _lastShownSeconds = -1;

    private void Awake()
    {
        // Cooldown UI starts hidden until StartCooldown is called
        if (cooldown != null) cooldown.SetActive(false);

        // Force assignment to avoid garbage from duplicated prefabs in the Inspector
        tutorialPanels = new Panel[3];
        tutorialPanels[0] = FindChildRecursively(transform, "Introduce")?.GetComponent<Panel>();
        tutorialPanels[1] = FindChildRecursively(transform, "ToWaitFinish")?.GetComponent<Panel>();
        tutorialPanels[2] = FindChildRecursively(transform, "EndSession")?.GetComponent<Panel>();

        // Dynamically attach analytics observers to all dialogues in this popup
        for (int i = 0; i < tutorialPanels.Length; i++)
        {
            if (tutorialPanels[i] != null)
            {
                var dialogues = tutorialPanels[i].GetComponentsInChildren<TutorialDialogue>(true);
                foreach (var dialogue in dialogues)
                {
                    var observer = dialogue.gameObject.AddComponent<TutorialDialogueAnalyticsObserver>();
                    observer.PanelIndex = i;
                }
            }
        }
    }

    private void OnEnable()
    {
        EventManager.Instance.On(EventKey.TutorialNext, OnNextStep);
        EventManager.Instance.On(EventKey.TutorialSkip, SkipTutorialV2);

        // This popup fully covers MeditateScene for the duration of the premium tutorial —
        // log a dedicated screen so its taps/events are attributed here instead of inheriting
        // "MeditateScene" (or "(not set)" if MeditateScene's own screen_view hasn't fired yet).
        AnalyticsManager.Instance?.LogScreen("PremiumTutorialScreen");

        if (UserService.Instance != null)
            UserService.Instance.TutorialV2SubState = TutorialV2SubState.Introduce;
        ShowCurrentPanel();
    }

    private void OnDisable()
    {
        EventManager.Instance.Off(EventKey.TutorialNext, OnNextStep);
        EventManager.Instance.Off(EventKey.TutorialSkip, SkipTutorialV2);

        // Restore screen tracking to whatever scene is actually behind this popup — GoBack()/
        // ContinueLoginFlow() (called right after Hide()) will normally overwrite this almost
        // immediately, but this closes the gap for the brief window until they do.
        AnalyticsManager.Instance?.LogScreen(ScenePrefabNavigator.Instance?.CurrentScene);
    }

    private void ShowCurrentPanel()
    {
        if (tutorialPanels == null || UserService.Instance == null) return;

        foreach (var panel in tutorialPanels)
        {
            if (panel != null) panel.gameObject.SetActive(false);
        }

        var subState = UserService.Instance.TutorialV2SubState;
        int index = (int)subState;
        if (index >= 0 && index < tutorialPanels.Length)
        {
            var panel = tutorialPanels[index];
            if (panel != null)
            {
                panel.gameObject.SetActive(true);
                panel.ShowPanel();
            }
        }

        // The ToWaitFinish step is the "wait for the meditation to finish" phase — start the
        // cooldown countdown for the tutorial meditate duration (1 min = 60s in Tutorial V2).
        if (subState == TutorialV2SubState.ToPremiumMediate)
        {
            float seconds = MeditationManager.Instance != null
                ? MeditationManager.Instance.meditateTime * 60f
                : 60f;
            StartCooldown(seconds);
        }
    }

    public void OnNextStep()
    {
        if (UserService.Instance == null) return;

        // Ignore user clicks if we are in the waiting phase (meditation running)
        if (UserService.Instance.TutorialV2SubState == TutorialV2SubState.ToPremiumMediate) return;

        UserService.Instance.TutorialV2SubState++;
        var subState = UserService.Instance.TutorialV2SubState;

        if (subState == TutorialV2SubState.ToPremiumMediate)
        {
            // ToWaitFinish is entered automatically when the meditation starts — it has no button/tap,
            // so it is fired here as an auto-step, not as a tap, carrying the minutes.
            TutorialStepAnalytics.RegisterPremiumAutoStep(new System.Collections.Generic.Dictionary<string, object>
            {
                { "minute", MeditationManager.Instance != null ? MeditationManager.Instance.meditateTime : 0f }
            });
        }

        if (subState >= TutorialV2SubState.Done)
        {
            // Terminal substep step event (Done) — carries only the substep.
            TutorialStepAnalytics.RegisterPremiumStepDone();

            // Real completion only (SkipTutorialV2 deliberately doesn't fire this). Mirrored to AppsFlyer.
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.TutorialFirstPremiumComplete);

            PopupManager.Instance.Hide(PopupManager.TutorialV2);

            if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
            {
                Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: false);
                
                string guestName = SaveManager.Get<UserCredentialsSaveData>().guestName ?? "";
                if (Spiro.Loading.LoadingSceneManager.Instance != null && string.IsNullOrEmpty(guestName))
                {
                    Spiro.Loading.LoadingSceneManager.Instance.ContinueLoginFlow();
                }
                else
                {
                    GameNavigationService.Instance?.GoBack();
                }
                return;
            }

            if (NewTutorialManager.ShouldRunModuleA())
            {
                // Finished Module A: 30s session. Mark it and return to login.
                NewTutorialManager.MarkModuleACompleted();
                string guestName = SaveManager.Get<UserCredentialsSaveData>().guestName ?? "";
                

                if (Spiro.Loading.LoadingSceneManager.Instance != null)
                {
                    Spiro.Loading.LoadingSceneManager.Instance.ContinueLoginFlow();
                }
                else
                {
                    GameNavigationService.Instance?.GoBack();
                }
            }
            else
            {
                // Finished Module BCD: 30s session. Advance to ShowOffer state and go back to Home.
                Spiro.Shared.NewTutorialManager.CurrentModule = Spiro.Shared.NewTutorialModule.ShowOffer;
                
                
                GameNavigationService.Instance?.GoBack();
            }
            
            return;
        }
        
        ShowCurrentPanel();
    }
    
    // Called by MeditateController when the timer ends
    public void ShowEndSession()
    {
        StopCooldownUI();
        if (UserService.Instance == null) return;
        if (UserService.Instance.TutorialV2SubState < TutorialV2SubState.EndSession)
        {
            UserService.Instance.TutorialV2SubState = TutorialV2SubState.EndSession;
            ShowCurrentPanel();
        }
    }

    public void SkipTutorialV2()
    {

        LogManager.Log("[TutorialV2Popup] SkipTutorialV2 called.");
        if (UserService.Instance == null) return;

        // Track the skip BEFORE mutating so step_index = the substep the user bailed from (Introduce /
        // ToWaitFinish / EndSession). Literal step_name so it can be filtered from step-advance events.
        TutorialStepAnalytics.TrackPremiumInteraction("SkipTutorial");

        UserService.Instance.TutorialV2SubState = TutorialV2SubState.Done;
        TutorialStepAnalytics.RegisterPremiumStepDone();

        PopupManager.Instance.Hide(PopupManager.TutorialV2);

        if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
        {
            Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: false);
            
            string guestName = SaveManager.Get<UserCredentialsSaveData>().guestName ?? "";
            if (Spiro.Loading.LoadingSceneManager.Instance != null && string.IsNullOrEmpty(guestName))
            {
                Spiro.Loading.LoadingSceneManager.Instance.ContinueLoginFlow();
            }
            else
            {
                GameNavigationService.Instance?.GoBack();
            }
            return;
        }

        if (NewTutorialManager.ShouldRunModuleA())
        {
            NewTutorialManager.MarkModuleACompleted();
            
            string guestName = SaveManager.Get<UserCredentialsSaveData>().guestName ?? "";
            

            if (Spiro.Loading.LoadingSceneManager.Instance != null)
            {
                Spiro.Loading.LoadingSceneManager.Instance.ContinueLoginFlow();
            }
            else
            {
                GameNavigationService.Instance?.GoBack();
            }
        }
        else
        {
            // If they skip Module BCD, we just mark flow completed and go back
            NewTutorialManager.MarkFlowCompleted();
            string guestName = SaveManager.Get<UserCredentialsSaveData>().guestName ?? "";
            

            if (string.IsNullOrEmpty(guestName) && Spiro.Loading.LoadingSceneManager.Instance != null)
            {
                Spiro.Loading.LoadingSceneManager.Instance.ContinueLoginFlow();
            }
            else
            {
                GameNavigationService.Instance?.GoBack();
            }
        }
    }

    public void StopCooldownUI()
    {
        if (_cooldownRoutine != null)
        {
            StopCoroutine(_cooldownRoutine);
            _cooldownRoutine = null;
        }
        if (cooldown != null) cooldown.SetActive(false);
    }

    // Shows the cooldown UI and counts down from `seconds` to 0, ticking every second.
    // While running: cooldownImg fills from 1 → 0 and cooldownTxt shows the remaining whole seconds.
    // When it reaches 0 the cooldown GameObject is hidden again.
    public void StartCooldown(float seconds)
    {
        StopCooldownUI();

        _totalDuration = seconds;
        _targetEndTime = System.DateTime.Now.AddSeconds(seconds);
        _lastShownSeconds = -1;

        if (cooldown != null) cooldown.SetActive(true);

        UpdateCooldownUI();

        _cooldownRoutine = StartCoroutine(CooldownRoutine());
    }

    private void UpdateCooldownUI()
    {
        float remaining = (float)(_targetEndTime - System.DateTime.Now).TotalSeconds;
        if (remaining < 0f) remaining = 0f;

        if (cooldownImg != null && _totalDuration > 0f)
            cooldownImg.fillAmount = remaining / _totalDuration;

        if (cooldownTxt != null)
        {
            // Only rewrite TMP when the whole-second value changes — UpdateCooldownUI now runs every
            // frame, and reassigning the same string would trigger a needless TMP mesh regen each frame.
            int wholeSeconds = Mathf.CeilToInt(remaining);
            if (wholeSeconds != _lastShownSeconds)
            {
                _lastShownSeconds = wholeSeconds;
                cooldownTxt.text = wholeSeconds.ToString();
            }
        }
    }

    private IEnumerator CooldownRoutine()
    {
        // Refresh every frame off the wall clock rather than once per WaitForSeconds(1f) tick. That tick
        // runs in scaled game time and resumes only on the next frame, so on slow or hitching devices it
        // drifts past a real second — producing fewer UI updates than seconds elapsed, which skipped
        // numbers in the countdown. A per-frame refresh renders every integer second as time passes it
        // (UpdateCooldownUI itself only touches TMP when the number actually changes).
        while ((_targetEndTime - System.DateTime.Now).TotalSeconds > 0f)
        {
            UpdateCooldownUI();
            yield return null;
        }

        UpdateCooldownUI();
        StopCooldownUI();
    }

    private void OnApplicationPause(bool isPaused)
    {
        if (!isPaused && _cooldownRoutine != null)
        {
            float realRemaining = (float)(_targetEndTime - System.DateTime.Now).TotalSeconds;
            if (realRemaining > 0)
            {
                StopCoroutine(_cooldownRoutine);
                UpdateCooldownUI();
                _cooldownRoutine = StartCoroutine(CooldownRoutine());
            }
            else
            {
                StopCooldownUI();
            }
        }
    }

    private Transform FindChildRecursively(Transform parent, string name)
    {
        if (parent.name == name) return parent;
        foreach (Transform child in parent)
        {
            Transform result = FindChildRecursively(child, name);
            if (result != null) return result;
        }
        return null;
    }
}

public class TutorialDialogueAnalyticsObserver : MonoBehaviour
{
    private TutorialDialogue _dialogue;
    private System.Reflection.FieldInfo _indexField;
    private System.Reflection.FieldInfo _tutorialTextField;
    private int _lastReportedIndex = -1;
    public int PanelIndex;

    private void Awake()
    {
        _dialogue = GetComponent<TutorialDialogue>();
        if (_dialogue != null)
        {
            _indexField = typeof(TutorialDialogue).GetField("_index", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            _tutorialTextField = typeof(TutorialDialogue).GetField("tutorialText", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        }
    }

    private void OnEnable()
    {
        // Reset so if the same panel opens again, it re-fires from step 0
        _lastReportedIndex = -1;
    }

    private void Update()
    {
        if (_dialogue != null && _indexField != null)
        {
            int currentIndex = (int)_indexField.GetValue(_dialogue);
            
            if (currentIndex != _lastReportedIndex)
            {
                // We use a short delay to ensure LocalizedText has finished updating the TMP component
                StartCoroutine(LogAfterFrame(currentIndex));
                _lastReportedIndex = currentIndex;
            }
        }
    }

    private IEnumerator LogAfterFrame(int indexToLog)
    {
        // Wait until end of frame
        yield return new WaitForEndOfFrame();

        string rawAuthoredText = "";
        var dialoguesField = typeof(TutorialDialogue).GetField("dialogues", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (dialoguesField != null && dialoguesField.GetValue(_dialogue) is string[] dialoguesArray)
        {
            if (indexToLog >= 0 && indexToLog < dialoguesArray.Length)
            {
                rawAuthoredText = dialoguesArray[indexToLog] ?? "";
            }
        }
    }
}
