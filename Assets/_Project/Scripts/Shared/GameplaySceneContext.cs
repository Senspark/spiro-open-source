using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Shared lifecycle hooks for the gameplay-mode scenes (DecorScene, MeditateScene,
    /// RandomFishTankScene, FeedingScene). These used to be sub-nodes toggled active/inactive
    /// inside a single GamePlayScene prefab by SceneController; now each mode is its own prefab
    /// loaded through ScenePrefabNavigator, so there is no single controller left to host this
    /// logic.
    ///
    /// Call <see cref="EnterScene"/> from each mode's scene-manager OnEnable (Decor,
    /// MeditateController, RandomFishTank, FeedingScene) and <see cref="ExitScene"/> from its
    /// OnDisable.
    /// </summary>
    public static class GameplaySceneContext
    {
        // Guards the one-time bootstrap below so it still runs exactly once per app session,
        // matching the old SceneController.Awake() semantics — Awake only ever ran once because
        // the single GamePlayScene prefab instance was reused for the whole session. Now that
        // OnEnable can fire multiple times (preload + every real entry, across three prefabs),
        // this flag keeps DataManager's test-data seed from re-running and wiping progress.
        private static bool _bootstrapped;

        // Separate guard from _bootstrapped: LoadingSceneManager calls EnsureDataSeeded() at boot
        // (so AudioController has song data before the first HomeScene visit, instead of only
        // getting it the first time a gameplay scene is entered), while _bootstrapped/CreateBackground
        // still only run on the first real gameplay-scene OnEnable, same as before.
        private static bool _dataSeeded;

        /// <summary>Seeds DataManager's test data exactly once per app session, whether called from
        /// boot or from the first gameplay-scene entry — whichever happens first.</summary>
        public static void EnsureDataSeeded()
        {
            if (_dataSeeded) return;
            _dataSeeded = true;

            DataManager.Instance.Initialize();
        }

        /// <summary>Runs once-per-session gameplay bootstrap, then is a no-op on later calls.</summary>
        public static void EnterScene()
        {
            if (_bootstrapped) return;
            _bootstrapped = true;

            EnsureDataSeeded();
            CreateBackground();
        }

        private static void CreateBackground()
        {
            var bgAnim = Object.FindFirstObjectByType<BackgroundAnimation>(FindObjectsInactive.Include);
            if (bgAnim == null)
            {
                LogManager.LogWarning("[GameplaySceneContext] No BackgroundAnimation found in scene.");
                return;
            }

            var bgGO = bgAnim.gameObject;
            bgGO.SetActive(false);
            bgGO.transform.position = Vector3.zero;

            var sr = bgGO.GetComponent<SpriteRenderer>();
            sr.sortingOrder = ZIndexConfig.BACKGROUND_IMAGE;
            bgAnim.SetSpriteRenderer(sr);

            bgGO.SetActive(true);
        }

        /// <summary>
        /// Clears per-entry gameplay registries. Runs on every gameplay-scene exit — previously
        /// this only ran from SceneController.OnDestroy, which effectively never fired because the
        /// single GamePlayScene prefab lived for the whole app session. Now that Decor/Meditate/
        /// RandomFishTank are separate prefabs entered fresh from Home each time, clearing on every
        /// exit is the correct per-entry reset point.
        ///
        /// Deliberately does NOT reset <see cref="WorldLayerProvider"/> or <see cref="CameraBounds"/>:
        /// both are session-lifetime infrastructure set once in
        /// <c>LoadingSceneManager.CreateSceneInfrastructure()</c> and tied to session-persistent
        /// objects (the gameplay canvas / Camera.main). Nothing re-establishes them on re-entry, so
        /// resetting them here left the cache null after the first exit — causing
        /// "WorldLayer not available" errors (and zeroed CameraBounds) on every subsequent entry.
        /// </summary>
        public static void ExitScene()
        {
            RepulsionAnchorRegistry.Clear();
            SceneElementRegistry.Clear();
            FishBandRerollManager.Clear();
            FishLayerRegistry.Clear();
        }
    }
}
