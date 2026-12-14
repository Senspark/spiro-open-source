using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Shared
{
    /// <summary>
    /// Manages logical "scene" switching using prefabs.
    /// Only one Unity scene is used; all app screens are prefabs loaded from Resources.
    ///
    /// Usage:
    ///   ScenePrefabNavigator.Instance.NavigateTo("InventoryScene");
    ///
    /// Prefab resource paths are registered in the inspector or via RegisterPrefabPath().
    /// Convention: prefab lives at  Resources/Prefabs/{sceneName}
    /// </summary>
    public class ScenePrefabNavigator
    {
        public static ScenePrefabNavigator Instance { get; private set; }

        public static event Action<string> OnSceneChanged;

        [System.Serializable]
        public struct SceneEntry
        {
            public string sceneName;
            public string resourcePath;        // path inside Resources/
            public GameObject prefabInstance;  // filled at runtime after first load
            /// <summary>
            /// When true, the TabBar bottom navigator will be hidden while this scene is active.
            /// Set this for overlay/sub-scenes (e.g. FusionScene) that should cover the full screen.
            /// The TabBar is automatically restored when navigating away from this scene.
            /// </summary>
            public bool hideTabBar;
        }

        [SerializeField]
        private List<SceneEntry> sceneRegistry = new List<SceneEntry>
        {
            new SceneEntry { sceneName = "HomeScene",          resourcePath = "Prefabs/Scene/HomeSceneContent", hideTabBar = false },
            new SceneEntry { sceneName = "InventoryScene",     resourcePath = "Prefabs/Scene/InventoryScene",   hideTabBar = false },
            new SceneEntry { sceneName = "ShopScene",          resourcePath = "Prefabs/Scene/ShopScene",        hideTabBar = false },
            new SceneEntry { sceneName = "LeaderboardScene",   resourcePath = "Prefabs/Scene/LeaderboardScene", hideTabBar = false },
            new SceneEntry { sceneName = "CommunityScene",     resourcePath = "Prefabs/Scene/CommunityScene",   hideTabBar = false },
            new SceneEntry { sceneName = "SettingScene",       resourcePath = "Prefabs/Scene/SettingScene",     hideTabBar = true  },
            // The three gameplay modes (formerly sub-nodes toggled inside a single
            // GamePlayScene prefab) are now standalone prefabs — hide the bottom TabBar
            // while playing, same as the old GamePlayScene entry did.
            new SceneEntry { sceneName = "DecorScene",         resourcePath = "Prefabs/Scene/DecorScene",          hideTabBar = true },
            new SceneEntry { sceneName = "MeditateScene",      resourcePath = "Prefabs/Scene/MeditateScene",       hideTabBar = true },
            new SceneEntry { sceneName = "RandomFishTankScene",resourcePath = "Prefabs/Scene/RandomFishTankScene", hideTabBar = true },
            new SceneEntry { sceneName = "FeedingScene",       resourcePath = "Prefabs/Scene/FeedingScene",        hideTabBar = true },
            // FusionScene is a sub-screen reached from Inventory — hide the bottom TabBar.
            new SceneEntry { sceneName = "FusionScene",        resourcePath = "Prefabs/Scene/FusionScene",      hideTabBar = true  },
            // ProfileScene is a sub-screen reached from Home — hide the bottom TabBar.
            new SceneEntry { sceneName = "ProfileScene",       resourcePath = "Prefabs/Scene/ProfileScene",     hideTabBar = true  },
            // AvatarScene is a sub-screen reached from Profile — hide the bottom TabBar.
            new SceneEntry { sceneName = "AvatarScene",        resourcePath = "Prefabs/Scene/AvatarScene",      hideTabBar = true  },
            // WalkingScene is a sub-screen reached from Home — hide the bottom TabBar.
            new SceneEntry { sceneName = "WalkingScene",       resourcePath = "Prefabs/Scene/WalkingScene",     hideTabBar = true  },
            // StarCoreScene is a sub-screen reached from Home — hide the bottom TabBar.
            new SceneEntry { sceneName = "StarCoreScene",      resourcePath = "Prefabs/Scene/StarCoreScene",    hideTabBar = true  },
            // KcalScene is a sub-screen reached from Home — hide the bottom TabBar.
            new SceneEntry { sceneName = "KcalScene",          resourcePath = "Prefabs/Scene/KcalScene",        hideTabBar = true  },
            // AchievementScene is a sub-screen reached from Profile — hide the bottom TabBar.
            new SceneEntry { sceneName = "AchievementScene",   resourcePath = "Prefabs/Scene/AchievementScene", hideTabBar = true  },
            // MonthlyBadgeScene is a sub-screen reached from Profile (Monthly Challenge See All) — hide the bottom TabBar.
            new SceneEntry { sceneName = "MonthlyBadgeScene",  resourcePath = "Prefabs/Scene/MonthlyBadgeScene", hideTabBar = true  },
            // FindFriendScene is a sub-screen reached from Profile (Add Friend button) — hide the bottom TabBar.
            new SceneEntry { sceneName = "FindFriendScene",    resourcePath = "Prefabs/Scene/FindFriendScene",  hideTabBar = true  },
            // FindFriendSeeAllScene is a sub-screen reached from FindFriend (See all button) — hide the bottom TabBar.
            new SceneEntry { sceneName = "FindFriendSeeAllScene", resourcePath = "Prefabs/Scene/FindFriendSeeAll", hideTabBar = true },
            // FindFriendSearchScene is a sub-screen reached from FindFriend (Search by name button) — hide the bottom TabBar.
            new SceneEntry { sceneName = "FindFriendSearchScene", resourcePath = "Prefabs/Scene/FindFriendSearch", hideTabBar = true },
            // FollowScene (following / follower lists) is a sub-screen reached from Profile — hide the bottom TabBar.
            new SceneEntry { sceneName = "FollowScene",        resourcePath = "Prefabs/Scene/FollowScene",      hideTabBar = true  },
            // ZenLevelScene is reached from Home (icon) or Profile (progress bar) — hide the bottom TabBar.
            new SceneEntry { sceneName = "ZenLevelScene",      resourcePath = "Prefabs/Scene/ZenLevelScene",    hideTabBar = true  },
            // QuestScene is reached from Home (Daily Quest button) — hide the bottom TabBar.
            new SceneEntry { sceneName = "QuestScene",         resourcePath = "Prefabs/Scene/QuestScene",       hideTabBar = true  },
        };

        /// The canvas/transform that scene prefabs are instantiated under.
        [SerializeField] private Transform sceneRoot;
        public void SetSceneRoot(Transform root) { sceneRoot = root; }

        public string CurrentScene => _currentScene;

        /// <summary>The scene that was active before the current one (used to resolve NavigateBack's target ahead of time).</summary>
        public string PreviousScene => _previousScene;

        /// <summary>
        /// The gameplay-mode scenes (formerly toggled sub-nodes inside a single
        /// GamePlayScene prefab, now standalone prefabs). Used by consumers that used to
        /// check <c>CurrentScene == "GamePlayScene"</c> and now need to check any of these.
        /// </summary>
        public static readonly string[] GameplayScenes = { "DecorScene", "MeditateScene", "RandomFishTankScene", "FeedingScene" };

        public static bool IsGameplayScene(string sceneName) => System.Array.IndexOf(GameplayScenes, sceneName) >= 0;

        /// <summary>
        /// Daily-feature scenes (Walking / Star Core / Kcal). They sit over the aquarium background
        /// the same way gameplay scenes do, so the background Image should stay visible on them (see
        /// <c>TabBarController.SetActiveBackground</c>) — otherwise navigating here from the daily
        /// tutorial / info popup would blank the background out.
        /// </summary>
        public static readonly string[] DailyScenes = { "WalkingScene", "StarCoreScene", "KcalScene" };

        public static bool IsDailyScene(string sceneName) => System.Array.IndexOf(DailyScenes, sceneName) >= 0;

        /// <summary>
        /// Left-to-right ordering of the main bottom-bar tabs (matches TabBar.prefab child order).
        /// Used to decide slide direction when switching between tabs.
        /// </summary>
        public static readonly string[] MainTabScenes =
        {
            "LeaderboardScene",
            "CommunityScene",
            "HomeScene",
            "ShopScene",
            "InventoryScene",
        };

        public static int GetMainTabIndex(string sceneName) =>
            string.IsNullOrEmpty(sceneName) ? -1 : System.Array.IndexOf(MainTabScenes, sceneName);

        [Tooltip("Duration in seconds of the horizontal slide transition between main tabs.")]
        public float TabSlideDuration = 0.25f;

        private string _currentScene;
        private string _previousScene;
        private readonly Dictionary<string, SceneEntry> _registry = new Dictionary<string, SceneEntry>();

        private CancellationTokenSource _slideCts;
        private GameObject _slidingOutInstance;
        private GameObject _slidingInInstance;
        private string _slidingTargetScene;

        public ScenePrefabNavigator()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
            foreach (var entry in sceneRegistry)
                _registry[entry.sceneName] = entry;
        }

        /// <summary>Register a scene name → resource path mapping at runtime.</summary>
        public void RegisterPrefabPath(string sceneName, string resourcePath, bool hideTabBar = false)
        {
            _registry[sceneName] = new SceneEntry { sceneName = sceneName, resourcePath = resourcePath, hideTabBar = hideTabBar };
        }

        /// <summary>Register an already-instantiated prefab instance (e.g., the initial home scene).</summary>
        public void RegisterInstance(string sceneName, GameObject instance)
        {
            if (!_registry.TryGetValue(sceneName, out var entry))
                entry = new SceneEntry { sceneName = sceneName };
            entry.prefabInstance = instance;
            _registry[sceneName] = entry;
        }

        /// <summary>Set which scene is currently visible without deactivating anything (call on startup).</summary>
        public void SetCurrentScene(string sceneName)
        {
            _currentScene = sceneName;
        }

        /// <summary>
        /// Instantiate the prefab for <paramref name="sceneName"/> and keep it hidden (inactive).
        /// Call this during the loading screen so first-time navigation is instant.
        /// Returns the instantiated GameObject, or null if the prefab was not found.
        /// </summary>
        public GameObject PreloadScene(string sceneName)
        {
            if (!_registry.TryGetValue(sceneName, out var entry))
            {
                LogManager.LogWarning($"[ScenePrefabNavigator] PreloadScene: scene not registered: {sceneName}");
                return null;
            }

            if (entry.prefabInstance != null)
                return entry.prefabInstance; // already loaded

            var prefab = ResourcesLoader.LoadPrefab(entry.resourcePath);
            if (prefab == null)
            {
                LogManager.LogWarning($"[ScenePrefabNavigator] PreloadScene: prefab not found at Resources/{entry.resourcePath}");
                return null;
            }

            var instance = UnityEngine.Object.Instantiate(prefab, sceneRoot);
            instance.SetActive(false);
            if (GetMainTabIndex(sceneName) >= 0)
                EnsureSlideContainer(instance);
            FitToParent(instance);
            if (TabBarController.Instance != null)
                TabBarController.Instance.transform.SetAsLastSibling();
            entry.prefabInstance = instance;
            _registry[sceneName] = entry;
            LogManager.Log($"[ScenePrefabNavigator] Pre-loaded (hidden): {sceneName}");
            return instance;
        }

        /// <summary>
        /// Deactivate every instantiated scene prefab and clear the current-scene tracking.
        /// Called by LoadingSceneManager.RestartLoginFlow() before re-showing the loading screen.
        /// </summary>
        public void DeactivateAll()
        {
            CompleteActiveSlideImmediate();
            foreach (var key in new System.Collections.Generic.List<string>(_registry.Keys))
            {
                var entry = _registry[key];
                if (entry.prefabInstance != null && entry.prefabInstance.activeSelf)
                    entry.prefabInstance.SetActive(false);
            }
            _currentScene = null;
            LogManager.Log("[ScenePrefabNavigator] All scene prefabs deactivated.");
        }

        /// <summary>
        /// Navigate back to the previous scene, or to <paramref name="fallbackScene"/> if there is no history.
        /// </summary>
        public void NavigateBack(string fallbackScene = "HomeScene")
        {
            var target = !string.IsNullOrEmpty(_previousScene) ? _previousScene : fallbackScene;
            NavigateTo(target);
        }

        /// <summary>
        /// Deactivate the current scene prefab and activate (loading if necessary) the target scene prefab.
        /// When switching between two main bottom-bar tabs, slides the outgoing and incoming tab screens horizontally.
        /// </summary>
        public void NavigateTo(string sceneName, bool vibrate = true)
        {
            if (sceneName == _currentScene)
            {
                LogManager.Log($"[ScenePrefabNavigator] Already on {sceneName}");
                return;
            }

            // Finalize any in-flight tab slide before starting a new transition.
            CompleteActiveSlideImmediate();

            string outgoingSceneName = _currentScene;
            SceneEntry current = default;
            bool hasCurrent = !string.IsNullOrEmpty(outgoingSceneName)
                              && _registry.TryGetValue(outgoingSceneName, out current)
                              && current.prefabInstance != null;
            bool hasTargetEntry = _registry.TryGetValue(sceneName, out var target);

            int fromTabIndex = GetMainTabIndex(outgoingSceneName);
            int toTabIndex   = GetMainTabIndex(sceneName);
            bool shouldSlide = hasCurrent
                               && hasTargetEntry
                               && fromTabIndex >= 0
                               && toTabIndex >= 0
                               && fromTabIndex != toTabIndex
                               && TabSlideDuration > 0f;

            if (!shouldSlide && hasCurrent)
            {
                current.prefabInstance.SetActive(false);
                FitToParent(current.prefabInstance);
                LogManager.Log($"[ScenePrefabNavigator] Deactivated {outgoingSceneName}");
            }

            // Track current scene immediately so TabBar state is always consistent,
            // even if the prefab is missing (e.g. FusionScene not yet built).
            _previousScene = outgoingSceneName;
            _currentScene = sceneName;

            // ── Tab bar: hide for sub-scenes (e.g. FusionScene), show for main tabs ──
            // IMPORTANT: this must run BEFORE any early return so the TabBar is always
            // updated when navigating to hideTabBar=true scenes (like FusionScene).
            bool shouldHideTabBar = hasTargetEntry && target.hideTabBar;
            if (TabBarController.Instance != null)
            {
                // When sliding away from HomeScene to another tab, keep the aquarium background
                // visible until HomeScene finishes sliding out so it doesn't turn black mid-slide.
                bool delayBackgroundHide = shouldSlide
                                           && NeedsActiveBackground(outgoingSceneName)
                                           && !NeedsActiveBackground(sceneName);
                if (!delayBackgroundHide)
                    TabBarController.Instance.SetActiveBackground(sceneName);

                TabBarController.Instance.SetVisible(!shouldHideTabBar);
                // Only update the visual active-tab indicator for main tab scenes
                if (!shouldHideTabBar)
                    TabBarController.Instance.SetActiveTab(sceneName, vibrate);
            }

            // Activate / load target
            if (!hasTargetEntry)
            {
                LogManager.LogError($"[ScenePrefabNavigator] Scene not registered: {sceneName}");
                return;
            }

            float slideDirection = toTabIndex > fromTabIndex ? 1f : -1f;

            if (target.prefabInstance == null)
            {
                // Load and instantiate from Resources
                var prefab = ResourcesLoader.LoadPrefab(target.resourcePath);
                if (prefab == null)
                {
                    if (shouldSlide && hasCurrent)
                    {
                        current.prefabInstance.SetActive(false);
                        FitToParent(current.prefabInstance);
                        TabBarController.Instance?.SetActiveBackground(sceneName);
                    }
                    LogManager.LogWarning($"[ScenePrefabNavigator] Prefab not found at Resources/{target.resourcePath} – " +
                                     $"build and save the '{sceneName}' prefab first.");
                    return;
                }
                var instance = UnityEngine.Object.Instantiate(prefab, sceneRoot);
                if (toTabIndex >= 0)
                    EnsureSlideContainer(instance);
                SetHorizontalNormalizedOffset(instance, shouldSlide ? slideDirection : 0f);
                target.prefabInstance = instance;
                _registry[sceneName] = target;
                LogManager.Log($"[ScenePrefabNavigator] Instantiated {sceneName} from {target.resourcePath}");
            }
            else
            {
                if (toTabIndex >= 0)
                    EnsureSlideContainer(target.prefabInstance);
                SetHorizontalNormalizedOffset(target.prefabInstance, shouldSlide ? slideDirection : 0f);
                target.prefabInstance.SetActive(true);
                LogManager.Log($"[ScenePrefabNavigator] Activated {sceneName}");
            }

            if (shouldSlide)
            {
                EnsureSlideContainer(current.prefabInstance);
                StartSlideTransition(current.prefabInstance, target.prefabInstance, slideDirection, sceneName);
            }

            if (TabBarController.Instance != null)
                TabBarController.Instance.transform.SetAsLastSibling();

            OnSceneChanged?.Invoke(sceneName);
            AnalyticsManager.Instance?.LogScreen(sceneName);
        }

        private static bool NeedsActiveBackground(string sceneName) =>
            sceneName == "HomeScene" || IsGameplayScene(sceneName) || IsDailyScene(sceneName);

        private void StartSlideTransition(GameObject outgoing, GameObject incoming, float direction, string targetSceneName)
        {
            _slidingOutInstance = outgoing;
            _slidingInInstance  = incoming;
            _slidingTargetScene = targetSceneName;

            SetRaycasterEnabled(outgoing, false);
            SetRaycasterEnabled(incoming, true);

            _slideCts = new CancellationTokenSource();
            SlideTransitionAsync(outgoing, incoming, direction, _slideCts.Token).Forget();
        }

        private async UniTaskVoid SlideTransitionAsync(GameObject outgoing, GameObject incoming, float direction, CancellationToken token)
        {
            float duration = Mathf.Max(0.01f, TabSlideDuration);
            float elapsed  = 0f;

            try
            {
                while (elapsed < duration)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                    if (token.IsCancellationRequested) return;

                    elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.033f);
                    float t = Mathf.Clamp01(elapsed / duration);
                    // Cubic ease-out for responsive start and smooth deceleration
                    float eased = 1f - Mathf.Pow(1f - t, 3f);

                    if (outgoing != null)
                        SetHorizontalNormalizedOffset(outgoing, -direction * eased);
                    if (incoming != null)
                        SetHorizontalNormalizedOffset(incoming, direction * (1f - eased));
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!token.IsCancellationRequested)
            {
                CompleteActiveSlideImmediate();
            }
        }

        private void CompleteActiveSlideImmediate()
        {
            if (_slideCts != null)
            {
                _slideCts.Cancel();
                _slideCts.Dispose();
                _slideCts = null;
            }

            if (_slidingOutInstance != null)
            {
                SetRaycasterEnabled(_slidingOutInstance, true);
                if (_slidingOutInstance != _slidingInInstance && _slidingOutInstance.activeSelf)
                {
                    _slidingOutInstance.SetActive(false);
                }
                FitToParent(_slidingOutInstance);
                _slidingOutInstance = null;
            }

            if (_slidingInInstance != null)
            {
                SetRaycasterEnabled(_slidingInInstance, true);
                FitToParent(_slidingInInstance);
                _slidingInInstance = null;
            }

            if (!string.IsNullOrEmpty(_slidingTargetScene))
            {
                TabBarController.Instance?.SetActiveBackground(_slidingTargetScene);
                _slidingTargetScene = null;
            }
        }

        private static void SetRaycasterEnabled(GameObject go, bool enabled)
        {
            if (go == null) return;
            var raycaster = go.GetComponent<GraphicRaycaster>();
            if (raycaster != null)
                raycaster.enabled = enabled;
        }

        private const string SlideContainerName = "__TabSlideContainer";

        /// <summary>
        /// Wraps the direct children of a main-tab scene root inside a child RectTransform with a
        /// <see cref="RectMask2D"/> while keeping the scene root (and its nested <see cref="Canvas"/>)
        /// stationary at (0,0). This prevents overflowing banners (such as BGSplash's TitleBar) from
        /// spilling over neighboring tabs and avoids Unity's nested-Canvas vs root-Canvas coordinate
        /// mismatch on child RectMask2D viewports when sliding.
        /// </summary>
        private static RectTransform EnsureSlideContainer(GameObject sceneInstance)
        {
            if (sceneInstance == null || sceneInstance.transform is not RectTransform rootRt)
                return null;

            ResetRectWithOffset(rootRt, 0f);

            var existing = rootRt.Find(SlideContainerName) as RectTransform;
            if (existing != null)
                return existing;

            var containerGo = new GameObject(SlideContainerName, typeof(RectTransform), typeof(RectMask2D));
            containerGo.layer = sceneInstance.layer;
            var containerRt = containerGo.GetComponent<RectTransform>();
            containerRt.SetParent(rootRt, false);
            ResetRectWithOffset(containerRt, 0f);

            int childCount = rootRt.childCount;
            var directChildren = new List<Transform>(childCount);
            for (int i = 0; i < childCount; i++)
            {
                var child = rootRt.GetChild(i);
                if (child != containerRt)
                    directChildren.Add(child);
            }

            foreach (var child in directChildren)
            {
                child.SetParent(containerRt, false);
            }

            return containerRt;
        }

        private static void FitToParent(GameObject go)
        {
            SetHorizontalNormalizedOffset(go, 0f);
        }

        private static void SetHorizontalNormalizedOffset(GameObject go, float normalizedOffsetX)
        {
            if (go == null || go.transform is not RectTransform rootRt) return;

            var slideContainer = rootRt.Find(SlideContainerName) as RectTransform;
            if (slideContainer != null)
            {
                ResetRectWithOffset(rootRt, 0f);
                ResetRectWithOffset(slideContainer, normalizedOffsetX);
            }
            else
            {
                ResetRectWithOffset(rootRt, normalizedOffsetX);
            }
        }

        private static void ResetRectWithOffset(RectTransform rt, float normalizedOffsetX)
        {
            rt.localScale = Vector3.one;
            rt.anchorMin = new Vector2(normalizedOffsetX, 0f);
            rt.anchorMax = new Vector2(1f + normalizedOffsetX, 1f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
