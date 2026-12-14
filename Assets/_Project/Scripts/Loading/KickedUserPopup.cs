using System;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using Utilities;

namespace Spiro.Login
{
    /// <summary>
    /// Shown when the session is invalidated (another device took over).
    /// The Reload button re-checks auth state. Since we bypass the server,
    /// Reload just hides this popup and shows ChooseLogin if credentials are gone.
    /// </summary>
    public class KickedUserPopup : MonoBehaviour
    {
        [SerializeField] public Button reloadButton;

        private System.Action _onReload;

        public void Configure(System.Action onReload)
        {
            _onReload = onReload;
        }

        private void Awake()
        {
            reloadButton.onClick.AddListener(HandleReload);
        }

        private void OnEnable()
        {
            reloadButton.interactable = true;
        }

        private void HandleReload()
        {
            VibrationHelper.Vibrate();
            reloadButton.interactable = false;
            PopupManager.Instance.Hide(PopupManager.KickedUser);
            _onReload?.Invoke();
        }
    }
}
