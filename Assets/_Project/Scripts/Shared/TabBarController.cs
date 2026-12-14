using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Utilities;

namespace Spiro.Shared
{
    /// <summary>
    /// Attached to the TabBar root Canvas prefab.
    /// Inactive tabs: label hidden, icon at 1×.
    /// Active tab: label shown, icon scales to 1.8× and shifts up smoothly.
    /// SelectBg is always hidden.
    /// </summary>
    public class TabBarController : MonoBehaviour
    {
        public static TabBarController Instance { get; private set; }

        [Tooltip("Duration of the scale/position animation in seconds.")]
        public float AnimationDuration = 0.2f;

        [Tooltip("Target scale for the active tab's icon.")]
        public float ActiveScale = 1.8f;

        [Tooltip("Pixels the icon moves UP when active.")]
        public float IconActiveOffsetY = 6f;

        private Transform _barTransform;

        private static readonly Dictionary<string, string> SceneForTab = new Dictionary<string, string>
        {
            { "Tab_Leaderboard", "LeaderboardScene" },
            { "Tab_Community",   "CommunityScene"   },
            { "Tab_Home",        "HomeScene"         },
            { "Tab_Shop",        "ShopScene"         },
            { "Tab_Inventory",   "InventoryScene"    },
        };

        // key = "Tab_X/Icon" → original anchoredPosition
        private readonly Dictionary<string, Vector2> _originalPositions = new Dictionary<string, Vector2>();
        private readonly Dictionary<string, Coroutine> _runningCoroutines = new Dictionary<string, Coroutine>();

        private string _activeTabScene;

        [Header("Red Dots")]
        [SerializeField] private GameObject _shopRedDot;
        [SerializeField] private GameObject _inventoryRedDot;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;

            var barChild = transform.Find("Bar");
            if (barChild != null)
                _barTransform = barChild;
            else
                LogManager.LogWarning("[TabBarController] 'Bar' child not found on TabBar.");

            // Cache icon positions here in Awake so they are ready before any
            // SetActiveTab call (which may arrive from another scene's Awake).
            if (_barTransform != null)
            {
                foreach (Transform child in _barTransform)
                {
                    if (!SceneForTab.ContainsKey(child.name)) continue;
                    CachePosition(child, "Icon");
                }
            }
        }

        private void OnEnable()
        {
            EventManager.Instance.On(EventKey.RefreshShopRedDot, RefreshShopRedDot);
            EventManager.Instance.On(EventKey.RefreshInventoryRedDot, RefreshInventoryRedDot);
            EventManager.Instance.On(EventKey.ReturnForeground, RefreshShopRedDot);
            EventManager.Instance.On(EventKey.ReturnForeground, RefreshInventoryRedDot);
            RefreshShopRedDot();
            RefreshInventoryRedDot();
        }

        private void OnDisable()
        {
            if (EventManager.Instance != null)
            {
                EventManager.Instance.Off(EventKey.RefreshShopRedDot, RefreshShopRedDot);
                EventManager.Instance.Off(EventKey.RefreshInventoryRedDot, RefreshInventoryRedDot);
                EventManager.Instance.Off(EventKey.ReturnForeground, RefreshShopRedDot);
                EventManager.Instance.Off(EventKey.ReturnForeground, RefreshInventoryRedDot);
            }
        }

        private void RefreshShopRedDot()
        {
            if (_shopRedDot == null) return;
            if (_activeTabScene == "ShopScene")
            {
                _shopRedDot.SetActive(false);
                return;
            }
            var remainAds = Spiro.Shop.ShopAdsManager.Instance?.GetShopAdsData("diamond") ?? 0;
            _shopRedDot.SetActive(remainAds > 0);
        }

        private void RefreshInventoryRedDot()
        {
            if (_inventoryRedDot == null) return;
            if (_activeTabScene == "InventoryScene")
            {
                _inventoryRedDot.SetActive(false);
                return;
            }
            bool hasNewItems = false;
            if (Spiro.Inventory.FishTankManager.Instance?.GetFishTanks().Exists(x => x.isNew || x.hasCooldownRedDot) == true) hasNewItems = true;
            if (Spiro.Inventory.FishManager.Instance?.GetFishes().Exists(x => x.isNew) == true) hasNewItems = true;
            if (Spiro.Inventory.LandscapeManager.Instance?.GetLandscapes().Exists(x => x.isNew) == true) hasNewItems = true;
            _inventoryRedDot.SetActive(hasNewItems);
        }

        private void Start()
        {
            // Positions are already cached in Awake; nothing extra needed here.
        }

        private void CachePosition(Transform parent, string childName)
        {
            var t = parent.Find(childName);
            if (t == null) return;
            var rt = t.GetComponent<RectTransform>();
            if (rt == null) return;
            string key = $"{parent.name}/{childName}";
            if (!_originalPositions.ContainsKey(key))
                _originalPositions[key] = rt.anchoredPosition;
        }

        /// <summary>
        /// The tab button's RectTransform for the given scene (e.g. "InventoryScene"), or null if the
        /// bar isn't built or has no such tab. Used as a fly-to target for reward animations.
        /// </summary>
        public RectTransform GetTabRect(string scene)
        {
            if (_barTransform == null) return null;
            foreach (Transform child in _barTransform)
            {
                if (SceneForTab.TryGetValue(child.name, out var tabScene) && tabScene == scene)
                    return child as RectTransform;
            }
            return null;
        }

        /// <summary>Show or hide the entire TabBar canvas.</summary>
        public void SetVisible(bool visible)
        {
            if (visible)
                transform.SetAsLastSibling();
            gameObject.SetActive(visible);
            LogManager.Log($"[TabBarController] SetVisible({visible})");
        }

        /// <summary>
        /// Active tab: show label, scale icon to 1.8× and shift it up.
        /// Inactive tabs: hide label, return icon to 1× at original position.
        /// </summary>
        public void SetActiveTab(string activeScene, bool vibrate)
        {
            if (_barTransform == null) return;

            _activeTabScene = activeScene;

            if (vibrate) VibrationHelper.Vibrate();
            foreach (Transform child in _barTransform)
            {
                if (!SceneForTab.TryGetValue(child.name, out var tabScene)) continue;
                bool isActive = (tabScene == activeScene);

                // Always hide SelectBg
                var selBg = child.Find("SelectBg");
                if (selBg != null)
                    selBg.gameObject.SetActive(false);

                // Show label only when active
                var labelTr = child.Find("Label");
                if (labelTr != null)
                    labelTr.gameObject.SetActive(isActive);

                // Animate icon scale + position only
                string iconKey   = $"{child.name}/Icon";
                Vector2 iconOrigin = _originalPositions.TryGetValue(iconKey, out var ip) ? ip : Vector2.zero;
                Vector2 iconTarget = isActive ? iconOrigin + Vector2.up * IconActiveOffsetY : iconOrigin;
                float   iconScale  = isActive ? ActiveScale : 1f;

                AnimateChild(child, "Icon", iconScale, iconTarget);
                EventManager.Instance.Emit(EventKey.HidePopupFull);
            }
            
            RefreshShopRedDot();
            RefreshInventoryRedDot();
        }

        public void SetActiveBackground(string activeScene)
        {
            // Show the background in HomeScene, a gameplay scene (Decor/Meditate/RandomFishTank/Feeding),
            // or a daily-feature scene (Walking/StarCore/Kcal) — the daily scenes sit over the aquarium
            // background too, so navigating to them from the daily tutorial/info popup must not blank it.
            var isShow = activeScene == "HomeScene"
                || ScenePrefabNavigator.IsGameplayScene(activeScene)
                || ScenePrefabNavigator.IsDailyScene(activeScene);
            EventManager.Instance.Emit(EventKey.ActiveBackground, isShow);
        }

        // ── helpers ──────────────────────────────────────────────────────────────

        private void AnimateChild(Transform parent, string childName, float targetScale, Vector2 targetPos)
        {
            var target = parent.Find(childName);
            if (target == null) return;

            string key = $"{parent.name}/{childName}";
            if (_runningCoroutines.TryGetValue(key, out var existing) && existing != null)
                StopCoroutine(existing);

            _runningCoroutines[key] = StartCoroutine(AnimateTo(target, targetScale, targetPos));
        }

        private IEnumerator AnimateTo(Transform t, float targetScale, Vector2 targetPos)
        {
            var rt = t.GetComponent<RectTransform>();

            Vector3 fromScale = t.localScale;
            Vector3 toScale   = Vector3.one * targetScale;
            Vector2 fromPos   = rt != null ? rt.anchoredPosition : Vector2.zero;
            float   elapsed   = 0f;

            while (elapsed < AnimationDuration)
            {
                elapsed += Time.deltaTime;
                float p = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / AnimationDuration));
                t.localScale = Vector3.Lerp(fromScale, toScale, p);
                if (rt != null)
                    rt.anchoredPosition = Vector2.Lerp(fromPos, targetPos, p);
                yield return null;
            }

            t.localScale = toScale;
            if (rt != null)
                rt.anchoredPosition = targetPos;
        }
    }
}
