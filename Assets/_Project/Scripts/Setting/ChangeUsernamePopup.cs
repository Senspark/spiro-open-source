using System.Text.RegularExpressions;
using Spiro.Home;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using Spiro.Leaderboard;
using Spiro.Localization;
using Utilities;

public class ChangeUsernamePopup : MonoBehaviour
{
    [SerializeField] private GameObject warningText;
    [SerializeField] private GameObject warningPanel;
    [SerializeField] private Button btnChange;
    [SerializeField] private Button btnClose;
    [SerializeField] private Button btnWarningClose;

    
    [SerializeField] private TMP_InputField inputField;
    [SerializeField] private Sprite spriteButtonGreen;
    [SerializeField] private Sprite spriteButtonGray;
    [SerializeField] private LocalizedText failCauseLocalized;
    private bool _isCanChange;
    private bool _isSubmitting;
    private PopupAvatar _popupAvatar;
    private System.Action _onChanged;

    // Sibling LocalizedText on the failure label, so the shown reason re-translates on a language
    // switch instead of being frozen as whatever raw string the server/ServerApiCall returned.
    

    // Max username length — must match the upper bound in NameRegex below.
    private const int MaxUsernameLength = 12;

    // Valid username: 3–12 characters, letters (a-z / A-Z) and digits only — no spaces or special characters.
    private static readonly Regex NameRegex = new Regex(@"^[a-zA-Z0-9]{3,12}$");

    private void Awake()
    {
        btnChange.onClick.AddListener(OnChangeClicked);
        btnClose.onClick.AddListener(OnCloseClicked);

        btnWarningClose.onClick.AddListener(() =>
        {
            VibrationHelper.Vibrate();
            warningPanel.SetActive(false);
        });

        // Hard-cap typing at the max length so the user can never enter an over-limit name.
        inputField.characterLimit = MaxUsernameLength;

        // Validate live while the user types: show the warning on an invalid name, hide it on a valid one.
        inputField.onValueChanged.AddListener(OnNameChanged);

        // Guarantee a visible, blinking caret while the field is focused (prefab values / the native
        // mobile overlay may otherwise leave it invisible). Shared with FindFriendSearch.
        InputFieldHelper.ConfigureVisibleCaret(inputField);

        // Hide the placeholder as soon as the field is focused (tapped into), and bring it back only if
        // the field is left empty when focus is lost — TMP itself only toggles the placeholder on text
        // change, never on focus, so an empty-but-focused field would otherwise keep showing it.
        inputField.onSelect.AddListener(OnInputSelected);
        inputField.onDeselect.AddListener(OnInputDeselected);

        warningPanel.SetActive(false);
    }

    private void OnInputSelected(string _)
    {
        // Haptic feedback when the user taps into the field to start typing.
        VibrationHelper.Vibrate();
        SetPlaceholderVisible(false);
    }
    private void OnInputDeselected(string value) => SetPlaceholderVisible(string.IsNullOrEmpty(value));

    // Toggle the placeholder GameObject (not just the Graphic's enabled flag, which TMP overwrites on
    // its own text-change pass) so focus-driven visibility isn't fought by the input field internals.
    private void SetPlaceholderVisible(bool visible)
    {
        if (inputField != null && inputField.placeholder != null)
            inputField.placeholder.gameObject.SetActive(visible);
    }

    public void Show() => gameObject.SetActive(true);
    private void Hide() => gameObject.SetActive(false);

    // Close (X) button: give the same haptic tap feedback the other popups' buttons use, then close.
    private void OnCloseClicked()
    {
        _popupAvatar.SetFeatureName();
        VibrationHelper.Vibrate();
        Hide();
    }

    /// <summary>
    /// Set the callback invoked after the name is successfully applied, so the caller can refresh
    /// any name it displays. Pass null to clear.
    /// </summary>
    public void Configure(System.Action onChanged, PopupAvatar popupAvatar)
    {
        _onChanged = onChanged;
        _popupAvatar =  popupAvatar;
    }

    private async void OnChangeClicked()
    {
        // Ignore taps on an invalid name or while a previous submit is still in flight.
        if (!_isCanChange || _isSubmitting) return;

        // Haptic feedback on an actionable tap only (guard above already filtered invalid/in-flight taps).
        VibrationHelper.Vibrate();

        var newName = inputField.text.Trim();
        var oldName = UserService.Instance?.GetUserName() ?? "";

        // Same name — nothing to change; just close.
        if (newName == oldName)
        {
            Hide();
            return;
        }

        _isSubmitting = true;
        btnChange.interactable = false;
        
        _popupAvatar.SetFeatureName();

        try
        {

            // No server available — apply locally so the UI still reflects the new name.
            if (ServerApiCall.Instance == null)
            {
                ApplyNameLocally(oldName, newName);
                Hide();
                return;
            }

            var response = await ServerApiCall.Instance.ChangeName(newName);
            if (response.Success)
            {
                ApplyNameLocally(oldName, newName);
                Hide();
            }
            else
            {
                // Show the warning popup with a *localized* reason. The server/ServerApiCall message is
                // hardcoded English, so map its stable error code to an existing localization key and
                // resolve that instead — falling back to the raw message only for an unmapped code.
                Debug.LogError($"[CHANGE NAME FALSE] code={response.Error.Code} msg={response.Error.Message}");
                ShowFailCause(response.Error);
                warningPanel.SetActive(true);
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[CHANGE NAME FALSE] code={ex.Message}");
        }
        finally
        {
            _isSubmitting = false;
            btnChange.interactable = true;
        }
    }

    private void ApplyNameLocally(string oldName, string newName)
    {
        LeaderboardManager.Instance?.SetUserName(oldName, newName);
        UserService.Instance?.SetUserName(newName);
        _onChanged?.Invoke();
    }

    /// <summary>
    /// Display a localized reason for a failed name change. Resolves the localization key mapped from
    /// the error code (via the sibling <see cref="LocalizedText"/> so it re-translates on a language
    /// switch); if the code is unmapped or its key can't resolve, falls back to the raw server message.
    /// </summary>
    private void ShowFailCause(ApiError error)
    {
        string key = MapErrorCodeToKey(error?.Code);
        string fallback = error?.Message ?? "";
        failCauseLocalized.SetText(key);
    }

    /// <summary>
    /// Map a <see cref="ErrorCodes"/> value from <see cref="ServerApiCall.ChangeName"/> to an existing
    /// localization key. All keys below already exist in every language JSON — no new keys were added.
    /// </summary>
    private static string MapErrorCodeToKey(string code)
    {
        switch (code)
        {
            case ErrorCodes.UsernameExists:
                return "this_username_is_already_in_use_please_use_a_different_one";

            case ErrorCodes.ClientError:
                return "new_name_invalid_must_be_3_12_letters_or_digits";

            case ErrorCodes.NotAuthenticated:
            case ErrorCodes.Kick:
            case ErrorCodes.AuthError:
                return "this_account_is_currently_logged_in_on_another_device_to_log_in_close_the_app_or_log_out_of_the_account_from_the_device_currently_using_it";

            // ServerError / UnknownError / InvalidResponse / anything else → generic connection failure.
            default:
                return "failed_to_connect_to_the_server_please_try_again_later";
        }
    }

    private void OnEnable()
    {
        // Seed the warning/button state from whatever the field currently holds when the popup opens.
        warningPanel.SetActive(false);
        OnNameChanged(inputField.text);

        // Restore the placeholder to the correct resting state on (re)open: a focus-loss on close may
        // not fire onDeselect, so a field hidden by the last focus could otherwise stay hidden.
        SetPlaceholderVisible(string.IsNullOrEmpty(inputField.text));
    }
    
    private void OnDisable()
    {
        // Clear the input whenever the popup closes so a previously-typed (possibly invalid or
        // abandoned) name is never left behind for the next open. Runs on every close path
        // (btnClose, successful change, same-name/no-server early-out) since they all deactivate
        // this GameObject. OnEnable re-seeds the warning/button/placeholder state from the now-empty
        // field on the next open.
        if (inputField != null)
            inputField.text = string.Empty;
    }

    private void OnNameChanged(string value)
    {
        // Validate the RAW value, not a trimmed copy: NameRegex forbids spaces entirely, so a name
        // must be flagged the same way whether the space is leading, trailing, or between characters.
        // Trimming first would silently accept trailing/leading spaces (e.g. "abcd  ") and only warn
        // on an inner space (e.g. "ab cd") — an inconsistency the user could see.
        bool isValid = IsValidName(value);
        _isCanChange = isValid;
        if (warningText != null)
        {
            // Only warn on an actually-invalid entry — an empty field (nothing typed yet, or right
            // after the popup opens) is not "wrong", so keep the warning hidden until the user types.
            // Whitespace-only still counts as "not typed yet" here, so the field stays quiet until
            // there is real content.
            bool isEmpty = value.Trim().Length == 0;
            warningText.SetActive(!isValid && !isEmpty);
        }

        btnChange.GetComponent<Image>().sprite = isValid ? spriteButtonGreen : spriteButtonGray;
    }

    /// <summary>
    /// True when <paramref name="username"/> is 3–12 characters long and contains only
    /// letters (a-z / A-Z) and digits (0-9) — no spaces or special characters.
    /// </summary>
    private bool IsValidName(string username)
    {
        return username != null && NameRegex.IsMatch(username);
    }
}
