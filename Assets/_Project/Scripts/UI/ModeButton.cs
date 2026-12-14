using UnityEngine;
using UnityEngine.UI;
using Utilities;
using Spiro.Shop;
using Spiro.Shared;

// Attach to each of the 8 mode buttons inside ChooseModePopup. Set `mode` in the
// inspector to the GameMode this button represents, and assign `frame` to its own
// selection-highlight frame child. On click it dispatches EventKey.PlayModeButtonSelected
// so PopupChooseMode (and every other ModeButton) can react without holding a direct
// reference to this button.
//
// Free (non-subscribed/non-premium) users can only pick SubscriptionBenefitConfig.FreeModes
// (Calm/Focus) — every other button is shown as locked (lockIcon shown) via
// RefreshInteractable(), re-evaluated on enable and whenever
// SubscriptionService.OnSubscriptionChanged fires. The button always stays interactable:
// clicking a locked mode opens the SubscriptionPopup instead of selecting the mode.
public class ModeButton : MonoBehaviour
{
    [SerializeField] private GameModeManager.GameMode mode;
    [SerializeField] private Button button;
    [SerializeField] private GameObject frame;
    [SerializeField] private GameObject lockIcon;

    private bool locked;

    private void Awake()
    {
        if (button == null) button = GetComponent<Button>();
        if (button != null) button.onClick.AddListener(OnButtonClicked);
    }

    private void OnDestroy()
    {
        if (button != null) button.onClick.RemoveListener(OnButtonClicked);
    }

    private void OnEnable()
    {
        EventManager.Instance.On<GameModeManager.GameMode>(EventKey.PlayModeButtonSelected, OnPlayModeButtonSelected);
        if (SubscriptionService.Instance != null)
            SubscriptionService.Instance.OnSubscriptionChanged += OnSubscriptionChanged;
        RefreshInteractable();
        RefreshFrame();
    }

    private void OnDisable()
    {
        EventManager.Instance.Off<GameModeManager.GameMode>(EventKey.PlayModeButtonSelected, OnPlayModeButtonSelected);
        if (SubscriptionService.Instance != null)
            SubscriptionService.Instance.OnSubscriptionChanged -= OnSubscriptionChanged;
    }

    private void OnSubscriptionChanged(bool hasBenefit)
    {
        RefreshInteractable();
    }

    // Marks the button locked (lockIcon shown) if the current user's subscription tier
    // does not allow this mode. The button stays interactable regardless — a locked click
    // opens the SubscriptionPopup (see OnButtonClicked). Called on enable and whenever
    // the subscription/premium benefit changes while the popup is open.
    private void RefreshInteractable()
    {
        locked = !SubscriptionService.Current.IsModeAllowed(mode);
        if (lockIcon != null) lockIcon.SetActive(locked);
    }

    // Sets the frame directly from GameModeManager.Instance.UserIntent instead of relying
    // solely on receiving PlayModeButtonSelected: on the popup's very first OnEnable,
    // PopupChooseMode (parent) applies/emits the restored mode before this button's own
    // OnEnable has run and subscribed, so that first broadcast would otherwise be missed
    // and the frame would keep showing whatever state the prefab was authored with.
    private void RefreshFrame()
    {
        if (frame != null) frame.SetActive(GameModeManager.Instance.UserIntent == mode);
    }

    private void OnButtonClicked()
    {
        if (locked)
        {
            // don't leave the running session to navigate to the subscription scene.
            if (PopupChooseMode.CurrentState == ChooseModeState.Pause)
                return;

            // Block mode selection until the main onboarding tutorial is finished.
            if (UserService.Instance != null && UserService.Instance.TutorialMainState != TutorialMainState.Done)
                return;

            VibrationHelper.Vibrate();
            PopupManager.Instance?.HideChooseMode();
            PopupManager.Instance?.ShowSubscription("locked_mode_button");
            return;
        }

        // Unlocked mode tap (Calm/Focus during onboarding). ftue_v3 premium session → step_index 8;
        // otherwise legacy / no-op outside the old tutorial.
        FtueV3StepAnalytics.TrackMeditationSessionInteraction("ChooseMode" + mode);
        VibrationHelper.Vibrate();
        EventManager.Instance.Emit(EventKey.PlayModeButtonSelected, mode);
    }

    // Every ModeButton listens to every selection so it can show/hide its own frame
    // without PopupChooseMode needing a reference to any button.
    private void OnPlayModeButtonSelected(GameModeManager.GameMode selectedMode)
    {
        if (frame != null) frame.SetActive(selectedMode == mode);
    }
}
