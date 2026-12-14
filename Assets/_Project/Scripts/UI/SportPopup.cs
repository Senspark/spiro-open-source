using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using Utilities;

/// <summary>
/// Sport mode picker popup. Scans the direct children of <see cref="sportButtonsContainer"/>
/// (one per sport — e.g. "Running", "Cycling", …) and uses each child's own GameObject name
/// as the sport identifier, so no per-button script/component is required.
///
/// Clicking a sport button only previews the selection (moves <see cref="selectorFrame"/> onto
/// it); the choice is committed to <see cref="MeditationManager.sportMode"/> (and PlayerPrefs)
/// only when Play() is called — mirroring ManualPopup's slider-preview / Apply-commits pattern.
///
/// OK/Play button calls Play(); the close button calls Close(). If this popup was auto-opened
/// by MeditateController.Init() (Sport mode session start), Close() behaves like Play() instead
/// of just discarding — see SetOpenedFromInit().
///
/// Prefab: Resources/Prefabs/Popups/SportPopup.prefab
///   Inspector: assign sportButtonsContainer (the "Mode" node whose direct children are the
///              16 sport buttons), selectorFrame (the "frameCalm" node).
///              Wire the Play/confirm button → Play(), the close button → Close().
/// </summary>
public class SportPopup : MonoBehaviour
{
    [SerializeField] private GameObject sportButtonsContainer;
    [SerializeField] private RectTransform selectorFrame;

    private readonly Dictionary<string, Button> _buttonsByName = new();

    private string _selectedSport;

    // True when this popup was auto-opened by MeditateController.Init() (Sport mode session
    // start). False when opened any other way (e.g. the in-session config button). Set via
    // SetOpenedFromInit() by PopupManager.ShowSportPopup() before the popup is shown.
    private bool _openedFromInit;

    private void Awake()
    {
        if (!sportButtonsContainer) return;

        foreach (Transform child in sportButtonsContainer.transform)
        {
            var button = child.GetComponent<Button>();
            if (!button) continue;

            string sportName = child.name;
            _buttonsByName[sportName] = button;
            button.onClick.AddListener(() => OnSportButtonClicked(sportName));
        }
    }

    private void OnEnable()
    {
        Refresh();
    }

    /// <summary>
    /// Marks whether this show came from MeditateController's init flow. When true, Close()
    /// behaves like Play() (so the session actually commits a sport instead of leaving the
    /// user stuck with nothing chosen); when false, Close() just discards and closes.
    /// </summary>
    public void SetOpenedFromInit(bool openedFromInit)
    {
        _openedFromInit = openedFromInit;
    }

    /// <summary>Sync the selection/selector frame to the currently saved sport (called on open).</summary>
    private void Refresh()
    {
        _selectedSport = MeditationManager.Instance.sportMode;
        MoveSelectorToSport(_selectedSport);
    }

    private void OnSportButtonClicked(string sportName)
    {
        VibrationHelper.Vibrate();
        _selectedSport = sportName;
        MoveSelectorToSport(sportName);
    }

    private void MoveSelectorToSport(string sportName)
    {
        if (!selectorFrame) return;
        if (string.IsNullOrEmpty(sportName)) return;
        if (!_buttonsByName.TryGetValue(sportName, out var button)) return;

        selectorFrame.SetParent(button.transform, false);
        selectorFrame.anchoredPosition = Vector2.zero;
        selectorFrame.SetAsFirstSibling();
    }

    // ── Public UI actions ──────────────────────────────────────────────────────

    /// <summary>Wired to the Play/confirm button. Commits the current selection and closes.</summary>
    public void Play()
    {
        VibrationHelper.Vibrate();
        PlayCore();
    }

    /// <summary>
    /// Wired to the close/cancel button. If this popup was auto-opened from
    /// MeditateController's init flow, Close() behaves like Play() — otherwise it just
    /// discards the unsaved selection and closes.
    /// </summary>
    public void Close()
    {
        VibrationHelper.Vibrate();

        if (_openedFromInit)
            PlayCore();
        else
            PopupManager.Instance?.HideSportPopup();
    }

    /// <summary>Saves the current selection and closes the popup. Shared by Play() and Close().</summary>
    private void PlayCore()
    {
        MeditationManager.Instance.sportMode = _selectedSport;
        var d = SaveManager.Get<MeditationSaveData>();
        d.sportMode = _selectedSport;
        SaveManager.Save(d);
        SaveManager.Flush();

        // Tracking cho AI (đánh dấu chủ động chọn môn thể thao)
        Spiro.Meditation.AiMeditationService.Instance.MarkSportActivelySelected(_selectedSport);

        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ChooseSport,
            new Dictionary<string, object> { { "sport", _selectedSport } });

        PopupManager.Instance?.HideSportPopup();
    }
}
