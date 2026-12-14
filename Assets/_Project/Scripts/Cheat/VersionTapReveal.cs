using UnityEngine;
using UnityEngine.EventSystems;
using Spiro.Shared;

namespace Spiro.Cheat
{
    /// <summary>
    /// Attach to the version text GameObject in the Settings screen.
    /// Tapping it 15 times restores the hidden cheat FAB — directly when
    /// AppConfig.IsProd is false, or behind a password prompt
    /// (CheatPasswordPanel, configured via AppSecrets.CheatUnlockPassword) when AppConfig.IsProd is true.
    /// A wrong password just closes the prompt; since the tap counter already
    /// reset on reaching 15, the user needs another 15 taps to try again.
    /// Requires a GraphicRaycaster on the Canvas and an EventSystem in the scene.
    /// </summary>
    public class VersionTapReveal : MonoBehaviour, IPointerClickHandler
    {
        private const int TapsRequired = 15;
        private int _tapCount;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!CheatManagerApp.CheatsEnabled) return;

            _tapCount++;
            if (_tapCount >= TapsRequired)
            {
                _tapCount = 0;

                if (AppConfig.IsProd)
                {
                    if (string.IsNullOrEmpty(AppSecrets.CheatUnlockPassword)) return;
                    CheatPasswordPanel.Show(onCorrect: RevealFab, onWrong: null);
                }
                else
                {
                    RevealFab();
                }
            }
        }

        private static void RevealFab()
        {
            if (CheatManagerApp.Instance != null)
            {
                CheatManagerApp.Instance.FabVisible = true;
            }
        }
    }
}
