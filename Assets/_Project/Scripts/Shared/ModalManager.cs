using UnityEngine;
using System;
using System.Collections.Generic;

/// <summary>
/// Manages full-screen modals (e.g. AudioDemoModal) that slide in/out like sheets.
/// Uses the same registry pattern as PopupManager.
///
/// Register modals by name in Awake of the modal script, or via the Inspector.
/// </summary>
public class ModalManager : MonoBehaviour
{
    // ── Modal name constants ───────────────────────────────────────────────────
    public const string AudioDemo = "AudioDemoModal";

    public static ModalManager Instance { get; private set; }

    private readonly Dictionary<string, GameObject> _modals = new();

    public event Action<string> OnModalShown;
    public event Action<string> OnModalHidden;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    // ── Registry API ──────────────────────────────────────────────────────────

    public void Register(string modalName, GameObject modalObject)
    {
        if (modalObject == null) return;
        _modals[modalName] = modalObject;
        modalObject.SetActive(false);
    }

    public void Show(string modalName)
    {
        if (_modals.TryGetValue(modalName, out var modal))
        {
            modal.SetActive(true);
            OnModalShown?.Invoke(modalName);
        }
        else LogManager.LogWarning($"[ModalManager] Modal '{modalName}' not registered.");
    }

    public void Hide(string modalName)
    {
        if (_modals.TryGetValue(modalName, out var modal))
        {
            modal.SetActive(false);
            OnModalHidden?.Invoke(modalName);
        }
    }

    public void HideAll()
    {
        foreach (var kvp in _modals)
            kvp.Value.SetActive(false);
    }

    // ── Semantic helpers ──────────────────────────────────────────────────────

    /// <summary>Show the Audio Demo modal (maps to React's setShowAudioDemo(true)).</summary>
    public void ShowAudioDemo() => Show(AudioDemo);

    /// <summary>Hide the Audio Demo modal.</summary>
    public void HideAudioDemo() => Hide(AudioDemo);
}
