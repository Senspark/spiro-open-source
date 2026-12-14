using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Shared
{
    /// <summary>
    /// Attach to a tab GameObject alongside a Button component.
    /// Set <see cref="sceneName"/> in the Inspector (or via the builder) and this component
    /// self-wires the Button.onClick on Start() — no builder script is needed at runtime.
    ///
    /// The prefab is fully self-contained: after HomeSceneBuilder creates and saves the
    /// TabBar prefab, this script handles all navigation without any external help.
    /// </summary>F
    [RequireComponent(typeof(Button))]
    public class TabButton : MonoBehaviour
    {
        [Tooltip("The logical scene name passed to ScenePrefabNavigator.NavigateTo().")]
        public string sceneName;

        private void Start()
        {
            if (string.IsNullOrEmpty(sceneName))
            {
                LogManager.LogWarning($"[TabButton] '{name}': sceneName is empty. Tab will not navigate.");
                return;
            }

            var btn = GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.AddListener(OnTabClicked);
                LogManager.Log($"[TabButton] '{name}' ready — navigates to '{sceneName}'");
            }
            else
            {
                LogManager.LogWarning($"[TabButton] '{name}': no Button component found.");
            }
        }

        private void OnTabClicked()
        {
            LogManager.Log($"[TabButton] '{name}' clicked → NavigateTo('{sceneName}')");
            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo(sceneName);
            else
                LogManager.LogWarning($"[TabButton] NavigateTo('{sceneName}'): ScenePrefabNavigator.Instance is null.");
        }
    }
}

