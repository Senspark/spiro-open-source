using System.Collections;
using System.Collections.Generic;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

public class TutorialDialogue : MonoBehaviour
{
    [SerializeField] private Button btnNext;
    [SerializeField] private Button btnSkip;
    [SerializeField] private TextMeshProUGUI tutorialText;
    [SerializeField] private string[] dialogues;

    private int _index = 0;
    private LocalizedText _tutorialLocalized;
    // Last dialogue index already reported to analytics. Deliberately NOT reset in OnEnable so that a
    // spurious second OnEnable at spawn (instantiate-then-activate calls OnEnable twice, both showing
    // line 0) does not re-log the first line. -1 = nothing reported yet.
    private int _lastReportedIndex = -1;
    // Coroutine that fires the first line's analytics event one frame late (see OnEnable / ShowDialogue).
    private Coroutine _deferredReport;

    private void Awake()
    {
        _tutorialLocalized = tutorialText != null ? tutorialText.GetComponent<LocalizedText>() : null;
        if (btnSkip == null)
        {
            // Auto-find skip button if user forgot to link it
            var allButtons = GetComponentsInChildren<Button>(true);
            foreach (var b in allButtons)
            {
                if (b.name == "BtnSkip")
                {
                    btnSkip = b;
                    break;
                }
            }
        }
    }

    private void OnEnable()
    {
        _index = 0;
        // First line: defer its analytics event by a frame. This panel is shown on the same tap that
        // switches scenes (e.g. ToInventory → InventoryScene), and that navigation's LogScreen can run
        // AFTER this panel appears depending on button-listener order — reporting immediately would
        // attribute the event to the previous screen (HomeScene). Waiting a frame lets the scene (and
        // Firebase's screen) settle first. See docs/tutorial_analytics.md.
        ShowDialogue(_index, deferReport: true);

        btnNext.onClick.AddListener(OnBtnNextClicked);
        if (btnSkip != null) btnSkip.onClick.AddListener(OnBtnSkipClicked);
    }

    private void OnDisable()
    {
        if (_deferredReport != null) { StopCoroutine(_deferredReport); _deferredReport = null; }
        btnNext.onClick.RemoveListener(OnBtnNextClicked);
        if (btnSkip != null) btnSkip.onClick.RemoveListener(OnBtnSkipClicked);
    }

    private void OnBtnSkipClicked()
    {
        LogManager.Log("[TutorialDialogue] OnBtnSkipClicked!");
        VibrationHelper.Vibrate();
        EventManager.Instance.Emit(EventKey.TutorialSkip);
    }

    private void OnBtnNextClicked()
    {
        VibrationHelper.Vibrate();
        // Advance one notch — to the next dialogue line, or (past the last line) to the next tutorial
        // step. The per-line analytics event is NOT fired here: it fires from ShowDialogue the moment
        // each line becomes visible, so the event's `content` matches the line actually on screen
        // (firing on tap would attribute the line the user is leaving, lagging the display by one).
        if (_index < dialogues.Length - 1)
        {
            _index++;
            // Later lines don't follow a scene switch, so report immediately (screen is already settled).
            ShowDialogue(_index, deferReport: false);
        }
        else
        {
            EventManager.Instance.Emit(EventKey.TutorialNext);
        }
    }

    // The `content` reported for the line currently on screen, but only for the info-dialogue steps we
    // track content for (HomePanel1, InventoryPanel1, HomePanel2, MeditatePanel, RewardPanel) — every
    // other step reports no content (returns null, so RegisterTap omits the field).
    // All tracked steps report the localization KEY of the line (DialogueKeyAt) — stable across
    // languages, so the funnel groups lines by key regardless of the active language, rather than the
    // localized text shown in the TMP component.
    private string CurrentDialogueContentForTracking()
    {
        if (UserService.Instance == null) return null;
        switch (UserService.Instance.TutorialSubState)
        {
            case TutorialSubState.HomePanel1:
            case TutorialSubState.InventoryPanel1:
            case TutorialSubState.HomePanel2:
            case TutorialSubState.MeditatePanel:
            case TutorialSubState.RewardPanel:
                return DialogueKeyAt(_index);
            default:
                return null;
        }
    }

    // The localization key of the line currently on screen (DialogueKeyAt(_index)). Exposed so the
    // ftue_v3 step tracker (TutorialPlaySessionPopup.TrackFtueStep) can attach `content` to a dialogue
    // panel's step event, the same key the legacy per-line tracking uses. Null when invalid.
    public string CurrentDialogueKey() => DialogueKeyAt(_index);

    // The localization key for the dialogue line at <paramref name="index"/>: the authored line
    // converted to key form (lowercased, spaces → underscores), matching what ShowDialogue feeds to
    // LocalizedText. Returns null when the index or line is invalid.
    private string DialogueKeyAt(int index)
    {
        if (dialogues == null || index < 0 || index >= dialogues.Length || dialogues[index] == null)
            return null;
        return dialogues[index].ToLowerInvariant().Replace(" ", "_");
    }

    // Premium (Tutorial V2) analog: for the V2 dialogue substeps we track content for (Introduce,
    // EndSession) returns a { "content": <line key> } extra merged into the premium step event;
    // null for any other substep so no content is attached. Reports the localization KEY of the line
    // (like the free tutorial's HomePanel1) so the funnel groups lines by key regardless of the
    // active language, rather than the localized text shown in the TMP component.
    private Dictionary<string, object> PremiumDialogueContentForTracking()
    {
        if (UserService.Instance == null) return null;
        switch (UserService.Instance.TutorialV2SubState)
        {
            case TutorialV2SubState.Introduce:
            case TutorialV2SubState.EndSession:
                string key = DialogueKeyAt(_index);
                return key != null ? new Dictionary<string, object> { { "content", key } } : null;
            default:
                return null;
        }
    }

    // Route the dialogue line through LocalizedText.SetText so it's resolved to the active language
    // (and re-resolves on a language switch). tutorialText.SetText(...) alone is TMP's own method and
    // would bypass localization entirely — see docs/localization.md.
    private void ShowDialogue(int index, bool deferReport)
    {
        if (dialogues == null || index < 0 || index >= dialogues.Length) return;
        // Dialogue lines are authored as display text; convert to the localization key form
        // (lowercased, spaces → underscores) so LocalizedText resolves it against the JSON keys.
        string key = DialogueKeyAt(index);
        
        // --- TỐI ƯU: Tự động lấy số phút thiền thực tế ---
        object[] argsToPass = null;
        if (key == "tutorial_20")
        {
            string timeStr = MeditationManager.Instance != null ? MeditationManager.Instance.meditateTime.ToString("0") : "3";
            argsToPass = new object[] { timeStr };
        }
        
        if (_tutorialLocalized != null)
        {
            if (argsToPass != null)
                _tutorialLocalized.SetText(key, argsToPass);
            else
                _tutorialLocalized.SetText(key);
        }
        else if (tutorialText != null) 
        {
            if (argsToPass != null)
                tutorialText.text = string.Format(dialogues[index], argsToPass);
            else
                tutorialText.text = dialogues[index];
        }

        if (btnSkip != null)
        {
            btnSkip.gameObject.SetActive(index == 0);
        }

        // Fire the per-line analytics event now that this line is the one on screen. When deferReport
        // is set (the first line, shown together with a scene switch) wait one frame so the tap's
        // navigation + LogScreen land first and the event carries the correct `screen`; otherwise
        // (later lines, no scene change) report immediately.
        if (deferReport)
        {
            if (_deferredReport != null) StopCoroutine(_deferredReport);
            _deferredReport = StartCoroutine(ReportLineShownNextFrame(index));
        }
        else
        {
            ReportLineShown(index);
        }
    }

    // Reports the shown line one frame later — see ShowDialogue's deferReport branch. The GameObject
    // being disabled cancels this coroutine (Unity stops coroutines on the panel that is hidden), so a
    // panel that closes before the frame ends simply doesn't log, which is fine.
    private IEnumerator ReportLineShownNextFrame(int index)
    {
        yield return null;
        _deferredReport = null;
        ReportLineShown(index);
    }

    // Fires the per-line step event for the line just shown. Routed to the premium (V2) or free
    // tracker depending on whether Tutorial V2 has been completed, mirroring the old on-tap split.
    // Each tracker reads its own substep from UserService and attaches `content` only for the
    // dialogue substeps we track (see the *ForTracking helpers). Deduped on the shown index so a
    // double OnEnable at spawn does not log the first line twice.
    private void ReportLineShown(int index)
    {
        if (index == _lastReportedIndex) return;
        _lastReportedIndex = index;

        // ftue_v4 has no premium dialogue: its only dialogues are the decorate tutorial's (HomePanel1 /
        // InventoryPanel1), which RegisterTap maps to v4 indices 12/14. GamePlayIsTutorialV2 can still
        // be true here (left over from the pure-meditation session), so check v4 first.
        if (FtueV4StepAnalytics.IsActive)
        {
            TutorialStepAnalytics.RegisterTap(CurrentDialogueContentForTracking());
            return;
        }

        bool isPremiumFlow = Spiro.Shared.GameNavigationService.Instance != null && Spiro.Shared.GameNavigationService.Instance.GamePlayIsTutorialV2;

        // ftue_v3 play session (Module BCD / TutorialPlaySessionPopup): the premium intro is already
        // Done, so RegisterPremiumTap would no-op. Fire the live FtueV3SubState (set per panel by
        // TutorialPlaySessionPopup.TrackFtueStep) once per dialogue line, carrying this line's key as
        // content — this is the per-line granularity the legacy flow had.
        if (isPremiumFlow && UserService.Instance != null
            && UserService.Instance.TutorialV2SubState >= TutorialV2SubState.Done)
        {
            var key = CurrentDialogueKey();
            var extra = string.IsNullOrEmpty(key) ? null : new Dictionary<string, object> { { "content", key } };
            FtueV3StepAnalytics.TrackInteraction(UserService.Instance.FtueV3SubState,
                UserService.Instance.FtueV3SubState.ToString(), extra);
            return;
        }

        if (isPremiumFlow)
            TutorialStepAnalytics.RegisterPremiumTap(PremiumDialogueContentForTracking());
        else
            TutorialStepAnalytics.RegisterTap(CurrentDialogueContentForTracking());
    }
}
