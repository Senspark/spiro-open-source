using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Spiro.Home;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared.UI;
using Spiro.Shop;

namespace Spiro.Shared
{
    /// <summary>
    /// Singleton that shows and hides named popups throughout the app.
    ///
    /// ── How it works ──────────────────────────────────────────────────────────
    /// The first time <see cref="Show"/> (or any semantic helper) is called for a
    /// popup, PopupManager loads the prefab from
    ///   Resources/Prefabs/Popups/&lt;popupName&gt;
    /// instantiates it once into a persistent overlay Canvas, and caches the
    /// instance.  On every subsequent call it simply calls SetActive(true) —
    /// no Resources.Load is performed again.
    ///
    /// Hide() calls SetActive(false).
    /// HideAll() hides every cached popup except the persistent DropPopup toast host.
    ///
    /// ── Manual Registration ────────────────────────────────────────────────────
    /// <see cref="Register"/> is still available for popups that are built/placed
    /// at runtime (e.g. in editor build scripts) rather than loaded from disk.
    ///
    /// ── Popup Prefab Location ─────────────────────────────────────────────────
    /// All popup prefabs must live at:
    ///   Assets/Resources/Prefabs/Popups/&lt;PopupName&gt;.prefab
    /// The name must match the constant defined below
    /// (e.g. PopupManager.Notification == "NotificationPopup").
    ///
    /// ── Semantic Helpers ──────────────────────────────────────────────────────
    /// Use typed methods (ShowNotification, ShowConfirmLogout, …) rather than
    /// calling Show(name) directly — they configure the popup before showing.
    /// </summary>
    public class PopupManager
    {
        // ── Popup name constants ───────────────────────────────────────────────
        // These must match the prefab file names under Resources/Prefabs/Popups/

        public const string Notification         = "NotificationPopup";
        // NOTE: unused — ShowConfirmLogout() reuses the Notification popup (Configure/Show), it
        // never GetOrLoad(ConfirmLogout). No prefab load ever targets this constant (verified via grep).
        public const string ConfirmLogout        = "ConfirmLogoutPopup";
        public const string DeletionWarning      = "DeletionWarningPopup";
        public const string ConfirmDeletion      = "ConfirmDeletionPopup";
        public const string GoogleConflict       = "GoogleConflictPopup";
        public const string ChooseLogin          = "ChooseLoginPopup";
        public const string KickedUser           = "KickedUserPopup";
        public const string LoginAccount         = "LoginAccountPopup";
        public const string Language             = "LanguagePopup";
        public const string ChangeUsername       = "ChangeUsernamePopup";
        public const string PreRegistrationReward = "PreRegistrationRewardPopup";
        // ── Shop popup name constants ──────────────────────────────────────────
        public const string BuySuccess       = "BuySuccessPopup";
        public const string BuySummary       = "BuySummaryPopup";
        public const string BuyDiamond       = "BuyDiamondPopup";
        public const string Subscription     = "SubscriptionPopup";
        public const string OfferPremium     = "OfferPremiumPopup";
        // ── Inventory popup name constants ─────────────────────────────────────
        /// <summary>Unified item-detail popup (replaces the 3 separate Fish/FishTank/Landscape popups).</summary>
        public const string InventoryPopup       = "InventoryPopup";
        // Legacy constants kept for reference; the prefab is no longer built by PopupInventoryBuilder.
        public const string InventoryDropIn      = "InventoryDropInPopup";
        public const string InventoryInformation = "InventoryInformationPopup";

        // ── Main menu popup name constants ────────────────────────────────────
        public const string ChooseMode  = "ChooseModePopup";
        public const string ConfirmEndSession = "ConfirmEndSessionPopup";
        public const string MusicPopup  = "MusicPopup";
        public const string Effect      = "EffectPopup";
        public const string ManualPopup = "ManualPopup";
        public const string SportPopup  = "SportPopup";

        // ── Fusion popup name constants ────────────────────────────────────────
        public const string FusionInventoryMain = "FusionInventoryMainPopup";
        public const string FusionInventorySub  = "FusionInventorySubPopup";
        public const string LoadingOverlay      = "LoadingOverlay";
        
        // ── Tutorial popup name constants ──────────────────────────────────────
        public const string FusionTutorial       = "FusionTutorialPopup";
        public const string DailyTutorial        = "DailyTutorialPopup";
        public const string Tutorial             = "TutorialPopup";
        public const string TutorialV2           = "TutorialV2Popup";
        public const string TutorialPlaySession = "TutorialPlaySessionPopup";
        public const string QuestionFTUE         = "QuestionFTUEPopup";
        public const string KeepYourStreak      = "KeepYourStreakPopup";
        public const string NotificationPrePrompt = "NotificationPrePromptPopup";
        public const string TutorialInventory   = "TutorialInventoryPopup";
        public const string KeepYourProgress    = "KeepYourProgressPopup";
        public const string ConfirmationPopup   = "ConfirmationPopup";
        
        // ── Others popup name constants ────────────────────────────────────────
        public const string Drop = "DropPopup";
        public const string ItemAnimation = "ItemAnimationPopup";
        public const string Information = "InformationPopup";

        // ── News Feed popup name constants ─────────────────────────────────────
        public const string CommentPopup = "PopupComment";
        public const string SharePopup   = "PopupShare";

        // ── Quest popup ────────────────────────────────────────────────────────
        public const string QuestScene   = "QuestScene";
        public const string Quest        = "QuestScene";
        public const string QuestPopup   = "QuestScene";
        public const string ChestOpenAnimation = "ChestOpenAnimationPopup";

        // ── Resource path prefix ───────────────────────────────────────────────
        /// <summary>
        /// All popup prefabs are expected here: Resources/<see cref="PopupsResourcePath"/>&lt;name&gt;
        /// </summary>
        public const string PopupsResourcePath = ResourcesPath.Prefab.PopupsRoot;

        // ── Singleton ──────────────────────────────────────────────────────────
        public static PopupManager Instance { get; private set; }

        // ── Popup canvas (persistent overlay, sortingOrder = 99) ──────────────
        private Canvas _popupCanvas;

        // ── Instance cache: popupName → instantiated GameObject ───────────────
        private readonly Dictionary<string, GameObject> _popups = new();

        public event Action<string> OnPopupShown;
        public event Action<string> OnPopupHidden;

        // Popups that aren't a real user-perceived modal — excluded from popup_open tracking.
        // LoadingOverlay is a spinner shown constantly; Drop is the persistent toast host shown
        // once at boot (its individual toasts don't go through PopupManager.Show at all).
        private static readonly HashSet<string> AnalyticsExcludedPopups = new()
        {
            LoadingOverlay,
            Drop,
        };

        /// <summary>
        /// Fires the generic <see cref="AnalyticEvent.PopupOpen"/> event (popup_name + source).
        /// Called from every Show*/GetOrLoad+Show call site in this file, and publicly from
        /// callers that show a popup via GetOrLoad + their own component API instead of Show().
        /// No-op for <see cref="AnalyticsExcludedPopups"/>.
        /// </summary>
        public void LogPopupOpen(string popupName, string source)
        {
            if (AnalyticsExcludedPopups.Contains(popupName)) return;
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.PopupOpen, new Dictionary<string, object>
            {
                { "popup_name", popupName },
                { "source", source },
            });
        }

        // ── Unity lifecycle ────────────────────────────────────────────────────

        public PopupManager()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
            EnsurePopupCanvas();
        }

        // ── Canvas setup ──────────────────────────────────────────────────────

        /// <summary>
        /// Creates (or reuses) a persistent overlay Canvas.
        /// sortingOrder = 99 so popups always render above every scene canvas.
        /// </summary>
        private void EnsurePopupCanvas()
        {
            // Reuse if already present
            if (_popupCanvas != null) return;

            var go = new GameObject("PopupCanvas",
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            UnityEngine.Object.DontDestroyOnLoad(go);

            _popupCanvas = go.GetComponent<Canvas>();
            _popupCanvas.renderMode   = RenderMode.ScreenSpaceOverlay;
            _popupCanvas.sortingOrder = 99;

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight  = 0f;
        }

        // ── Core API ──────────────────────────────────────────────────────────

        /// <summary>
        /// Returns the cached popup instance, loading and instantiating it from
        /// Resources the first time it is requested.
        /// Returns null if the prefab is not found.
        /// </summary>
        public GameObject GetOrLoad(string popupName)
        {
            if (_popups.TryGetValue(popupName, out var cached) && cached != null)
                return cached;

            var prefab = ResourcesLoader.LoadPrefab(PopupsResourcePath + popupName)
                         ?? ResourcesLoader.LoadPrefab("Prefabs/Scene/" + popupName);
            if (prefab == null)
            {
                LogManager.LogWarning(
                    $"[PopupManager] Popup prefab not found at " +
                    $"Resources/{PopupsResourcePath}{popupName} or Resources/Prefabs/Scene/{popupName} " +
                    $"— create the prefab at that path.");
                return null;
            }

            var instance = UnityEngine.Object.Instantiate(prefab, _popupCanvas.transform);
            instance.name = popupName;

            // Pre-trigger Awake/Start for prefabs that were saved as inactive.
            // Without this, the first Show() activates the GO → Awake() fires &
            // calls popupRoot.SetActive(false) inside the popup, immediately hiding
            // the popup before it is ever visible. Activating here runs Awake first,
            // then we hide so it starts in the correct hidden state.
            if (!instance.activeSelf)
                instance.SetActive(true);
            instance.SetActive(false);   // always start hidden

            _popups[popupName] = instance;
            if (popupName != ChestOpenAnimation)
                instance.AddComponent<PopupAnimator>();

            // Lift the popup's content above the bottom banner ad. Skipped for the overlays that must
            // fill the screen / render at a fixed spot (loading spinner, item-fly animation, toast host).
            if (!BannerOffsetExcluded.Contains(popupName))
                instance.AddComponent<PopupBannerOffset>();

            return instance;
        }

        // Popups that must NOT be lifted above the banner: LoadingOverlay covers the whole screen,
        // and Drop is the persistent toast host.
        private static readonly HashSet<string> BannerOffsetExcluded = new()
        {
            LoadingOverlay,
            Drop,
            CommentPopup,
            // InformationPopup hides the banner entirely while open (see InformationPopup.OnEnable)
            // and uses the full screen, so it must not be lifted above a banner.
            Information,
            ChestOpenAnimation,
        };

        /// <summary>
        /// Popups whose first OnEnable does heavy work (building rows at runtime,
        /// loading per-item fonts, etc.) and are therefore worth preloading during
        /// boot instead of paying that cost on the user's first tap. To preload
        /// another popup, just add its name constant here — callers of
        /// <see cref="PreloadHeavyPopups"/> (e.g. LoadingSceneManager) don't need
        /// to know which popups are heavy or be changed.
        /// </summary>
        private static readonly string[] HeavyPopups =
        {
            Language,
        };

        /// <summary>
        /// Preloads every popup listed in <see cref="HeavyPopups"/>. Called once
        /// from LoadingSceneManager during boot, after localization/other
        /// dependencies those popups need are ready.
        /// </summary>
        public void PreloadHeavyPopups()
        {
            foreach (var popupName in HeavyPopups)
                PreOpenHeavyPopup(popupName);
        }

        /// <summary>
        /// Preloads a single popup whose first OnEnable does heavy work. Just
        /// delegates to <see cref="GetOrLoad"/>, which already instantiates,
        /// cycles Awake/OnEnable once, then hides — this only gives that call a
        /// clear, purpose-specific name. Safe to call more than once; a no-op
        /// after the first call since GetOrLoad returns the cached instance.
        /// </summary>
        private void PreOpenHeavyPopup(string popupName)
        {
            GetOrLoad(popupName);
        }

        /// <summary>
        /// Show a popup by name.
        /// Loads and instantiates the prefab the first time; subsequent calls
        /// simply call SetActive(true) on the cached instance.
        /// </summary>
        public void Show(string popupName, string source)
        {
            var popup = GetOrLoad(popupName);
            if (popup != null)
            {
                popup.transform.SetAsLastSibling();
                popup.SetActive(true);
                OnPopupShown?.Invoke(popupName);
                LogPopupOpen(popupName, source);
            }
            else LogManager.LogWarning($"[PopupManager] Could not show popup '{popupName}'.");
        }

        /// <summary>Hide a popup by name (SetActive false).</summary>
        public void Hide(string popupName)
        {
            if (_popups.TryGetValue(popupName, out var popup) && popup != null)
            {
                popup.SetActive(false);
                OnPopupHidden?.Invoke(popupName);
            }
        }

        /// <summary>True if the named popup is currently instantiated and active.</summary>
        public bool IsPopupOpen(string popupName) =>
            _popups.TryGetValue(popupName, out var popup) && popup != null && popup.activeSelf;

        /// <summary>
        /// True if any user-facing modal popup (excluding persistent/non-modal overlays such as
        /// <see cref="Drop"/>, <see cref="LoadingOverlay"/>, and <see cref="ItemAnimation"/>) is
        /// currently active.
        /// </summary>
        public bool IsAnyModalPopupOpen()
        {
            foreach (var kvp in _popups)
            {
                if (kvp.Key == Drop || kvp.Key == LoadingOverlay || kvp.Key == ItemAnimation)
                    continue;
                if (kvp.Value != null && kvp.Value.activeSelf)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Hide every cached popup except the persistent toast host (<see cref="Drop"/>).
        /// DropPopup is shown once at boot (LoadingSceneManager) and must stay active for the
        /// whole session so it can keep displaying toast messages (ShowPopupFull/HidePopupFull);
        /// deactivating it here would fire PopupDrop.OnDisable and break later toasts until the
        /// next boot. Its own inner toast node still hides itself normally.
        /// </summary>
        public void HideAll()
        {
            foreach (var kvp in _popups)
            {
                if (kvp.Key == Drop) continue;
                if (kvp.Value != null) kvp.Value.SetActive(false);
            }
        }

        /// <summary>
        /// Manually register a pre-existing popup GameObject under a given name.
        /// Use this when the popup is built/placed at runtime rather than
        /// loaded from Resources (e.g. in editor build scripts or tests).
        /// </summary>
        public void Register(string popupName, GameObject popupObject)
        {
            if (popupObject == null) return;
            _popups[popupName] = popupObject;
            popupObject.SetActive(false);
        }

        // ── Semantic helpers for Setting scene ────────────────────────────────

        /// <summary>
        /// Simple info/error notification (no confirm button).
        /// Maps to React's PopupOverlayStore.showNotificationPopup without onConfirm.
        /// </summary>
        public void ShowNotification(string title, string message, string source, Action onClose = null)
        {
            var go = GetOrLoad(Notification);
            if (go == null) return;
            var popup = go.GetComponent<NotificationPopup>();
            go.transform.SetAsLastSibling();
            if (popup != null)
            {
                popup.Configure(title, message, onConfirm: null, onClose: onClose);
                popup.Show();
            }
            else go.SetActive(true);
            OnPopupShown?.Invoke(Notification);
            LogPopupOpen(Notification, source);
        }

        /// <summary>
        /// Notification with a confirm button.
        /// Maps to React's PopupOverlayStore.showNotificationPopup with onConfirm.
        /// </summary>
        public void ShowConfirmNotification(string title, string message, string source,
            Action onConfirm, Action onClose = null, string confirmLabel = "ok")
        {
            var go = GetOrLoad(Notification);
            if (go == null) return;
            var popup = go.GetComponent<NotificationPopup>();
            go.transform.SetAsLastSibling();
            if (popup != null)
            {
                popup.Configure(title, message,
                    onConfirm: onConfirm, onClose: onClose, confirmLabel: confirmLabel);
                popup.Show();
            }
            else go.SetActive(true);
            OnPopupShown?.Invoke(Notification);
            LogPopupOpen(Notification, source);
        }

        /// <summary>
        /// Step 1 of account deletion: warn user.
        /// Maps to React's PopupOverlayStore.showDeletionNotificationPopup.
        /// onConfirm → proceed to ConfirmDeletion.
        /// </summary>
        public void ShowDeletionWarning(Action onConfirm, Action onClose = null)
        {
            var go = GetOrLoad(DeletionWarning);
            if (go == null) return;

            // Prefer the dedicated DeletionWarningPopup; fall back to ConfirmDeletionPopup
            // (the simple variant built by PopupShopBuilder before PopupLoginBuilder ran).
            var warning = go.GetComponent<DeletionWarningPopup>();
            if (warning != null)
            {
                warning.Configure(onConfirm, onClose);
                warning.Show();
            }
            else
            {
                var fallback = go.GetComponent<ConfirmDeletionPopup>();
                if (fallback != null) { fallback.ConfigureWarning(onConfirm, onClose); fallback.Show(); }
                else go.SetActive(true);
            }
            OnPopupShown?.Invoke(DeletionWarning);
            const string source = "setting_delete_account_step1";
            LogPopupOpen(DeletionWarning, source);
            // Top of the account-deletion funnel — closes with delete_account on success.
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ViewDeleteAccountWarning);
        }

        /// <summary>
        /// Step 2 of account deletion: final confirmation.
        /// Maps to React's PopupOverlayStore.showConfirmDeletionPopup.
        /// </summary>
        public void ShowConfirmDeletion(Action onConfirm, Action onCancel = null)
        {
            var go = GetOrLoad(ConfirmDeletion);
            if (go == null) return;
            var popup = go.GetComponent<ConfirmDeletionPopup>();
            if (popup != null)
            {
                popup.ConfigureFinalConfirm(onConfirm, onCancel);
                popup.Show();
            }
            else go.SetActive(true);
            OnPopupShown?.Invoke(ConfirmDeletion);
            LogPopupOpen(ConfirmDeletion, "setting_delete_account_step2");
        }

        /// <summary>
        /// "Account deleted" success notification.
        /// Maps to React's PopupOverlayStore.showBeingDeletedNotificationPopup.
        /// </summary>
        public void ShowBeingDeletedNotification(Action onClose = null)
        {
            var go = GetOrLoad(Notification);
            if (go == null) return;
            var popup = go.GetComponent<NotificationPopup>();
            if (popup != null)
            {
                popup.Configure(
                    title:   "account_deleted",
                    message: "your_account_has_been_successfully_deleted_you_will_be_taken_back_to_the_login_screen",
                    onClose: onClose
                );
                popup.Show();
            }
            else go.SetActive(true);
            OnPopupShown?.Invoke(Notification);
            LogPopupOpen(Notification, "setting_delete_account_result");
        }

        /// <summary>
        /// Sign-out confirmation dialog.
        /// Maps to React's PopupOverlayStore.showNotificationPopup with onConfirm = confirmLogout.
        /// </summary>
        public void ShowConfirmLogout(Action onConfirm)
        {
            ShowConfirmNotification(
                title:        "confirm",
                message:      "you_will_lose_your_progress_if_you_sign_out_do_you_want_to_continue",
                source:       "setting_logout_button",
                onConfirm:    onConfirm,
                confirmLabel: "yes"   // React shows "Yes" (green) / "No" (orange)
            );
        }

        private bool _isLoadingLanguagePopup;

        /// <summary>
        /// Language picker. Every option button in the popup calls
        /// LanguagePopupController.SetLanguage (just stores the pending choice);
        /// the popup's own Apply button commits it via LocalizationService.SetLanguage.
        /// </summary>
        public void ShowLanguagePopup()
        {
            if (_popups.TryGetValue(Language, out var cached) && cached != null)
            {
                var controller = cached.GetComponent<global::LanguagePopupController>();
                if (controller == null || controller.IsBuilt)
                {
                    cached.transform.SetAsLastSibling();
                    cached.SetActive(true);
                    OnPopupShown?.Invoke(Language);
                    LogPopupOpen(Language, "setting_language_button");
                    return;
                }
            }

            if (_isLoadingLanguagePopup) return;
            ShowLanguagePopupWithLoadingAsync().Forget();
        }

        private async UniTaskVoid ShowLanguagePopupWithLoadingAsync()
        {
            _isLoadingLanguagePopup = true;
            try
            {
                ShowLoading(true);
                // Yield one frame so Unity renders the loading overlay before loading the popup & fonts.
                await UniTask.Yield();
                var go = GetOrLoad(Language);
                if (go == null) return;
                var controller = go.GetComponent<global::LanguagePopupController>();
                if (controller != null)
                    await controller.EnsureBuiltAsync();
                ShowLoading(false);
                go.transform.SetAsLastSibling();
                go.SetActive(true);
                OnPopupShown?.Invoke(Language);
                LogPopupOpen(Language, "setting_language_button");
            }
            finally
            {
                _isLoadingLanguagePopup = false;
                ShowLoading(false);
            }
        }

        /// <summary>Hide the language picker popup.</summary>
        public void HideLanguagePopup() => Hide(Language);

        /// <summary>
        /// Show the change-username popup. The popup validates + submits the new name itself
        /// (via ServerApiCall.ChangeName); <paramref name="onChanged"/> fires after the name is
        /// applied so the caller can refresh any name it displays behind the popup.
        /// </summary>
        public void ShowChangeUsername(System.Action onChanged = null, PopupAvatar popupAvatar = null)
        {
            var go = GetOrLoad(ChangeUsername);
            if (go == null) return;
            var popup = go.GetComponent<global::ChangeUsernamePopup>();
            popup?.Configure(onChanged, popupAvatar);
            go.transform.SetAsLastSibling();
            go.SetActive(true);
            OnPopupShown?.Invoke(ChangeUsername);
            LogPopupOpen(ChangeUsername, "avatar_edit_name");
        }

        /// <summary>
        /// Shown once by PreRegistrationRewardService when the server confirms the
        /// account is eligible for the pre-registration reward. The reward items have
        /// already been granted and saved by the time this is called — Claim in the
        /// popup only dismisses it and shows the BuySummary popups for each item group.
        /// See docs/pre_registration_reward.md.
        /// </summary>
        public void ShowPreRegistrationReward(List<ShopItemResult> boxFishTankItems, List<ShopItemResult> boxFishLandscapeItems, string source)
        {
            var go = GetOrLoad(PreRegistrationReward);
            if (go == null) return;
            var popup = go.GetComponent<PreRegistrationRewardPopup>();
            go.transform.SetAsLastSibling();
            if (popup != null)
            {
                popup.Configure(boxFishTankItems, boxFishLandscapeItems);
                popup.Show();
            }
            else go.SetActive(true);
            OnPopupShown?.Invoke(PreRegistrationReward);
            LogPopupOpen(PreRegistrationReward, source);
        }

        // ── Loading overlay ────────────────────────────────────────────────────

        /// <summary>
        /// Show or hide the loading overlay.
        /// Mirrors: PopupOverlayStore.showLoadingPopup(true/false) in React.
        /// </summary>
        public void ShowLoading(bool visible)
        {
            if (visible) Show(LoadingOverlay, "loading");
            else         Hide(LoadingOverlay);
        }

        // ── Fusion helpers ─────────────────────────────────────────────────────

        /// <summary>Open the choose mode popup (shown when main menu is active).</summary>
        public void ShowChooseMode(ChooseModeState state = ChooseModeState.Start, float meditateTime = 0f, string source = "home_play_button")
        {
            var go = GetOrLoad(ChooseMode);
            if (go != null)
            {
                go.transform.SetAsLastSibling();
                go.SetActive(true);
                var popup = go.GetComponent<PopupChooseMode>();
                popup.SetState(state);
                popup.SetMeditateTime(meditateTime);
                if (UserService.Instance.TutorialSubState < TutorialSubState.Done && state == ChooseModeState.Start)
                {
                    EventManager.Instance.Emit(EventKey.PlayModeButtonSelected, GameModeManager.GameMode.Calm);
                }
                OnPopupShown?.Invoke(ChooseMode);
                LogPopupOpen(ChooseMode, source);
            }
            else LogManager.LogWarning($"[PopupManager] Could not show popup '{ChooseMode}'.");
        }

        /// <summary>Hide the choose mode popup.</summary>
        public void HideChooseMode() => Hide(ChooseMode);

        /// <summary>
        /// Show the "confirm end session" dialog (opened from PopupChooseMode's End button).
        /// <paramref name="onEnd"/> runs when the user confirms (ends the session);
        /// <paramref name="onCancel"/> runs when they back out (re-show PopupChooseMode).
        /// The caller is expected to hide PopupChooseMode before calling this.
        /// </summary>
        public void ShowConfirmEndSession(Action onEnd, Action onCancel)
        {
            var go = GetOrLoad(ConfirmEndSession);
            if (go == null) return;
            var popup = go.GetComponent<global::ConfirmEndSessionPopup>();
            popup?.Configure(onEnd, onCancel);
            go.transform.SetAsLastSibling();
            go.SetActive(true);
            OnPopupShown?.Invoke(ConfirmEndSession);
            LogPopupOpen(ConfirmEndSession, "choose_mode_end_button");
        }

        /// <summary>Hide the confirm-end-session dialog.</summary>
        public void HideConfirmEndSession() => Hide(ConfirmEndSession);

        public void ShowConfirmationPopup(string title, string message, string confirmText, string cancelText, Action onConfirm, Action onCancel, string source)
        {
            var go = GetOrLoad(ConfirmationPopup);
            if (go != null)
            {
                var popup = go.GetComponent<global::ConfirmationPopup>();
                if (popup != null)
                {
                    popup.Configure(title, message, confirmText, cancelText, onConfirm, onCancel);
                    go.SetActive(true);
                    go.transform.SetAsLastSibling();
                    OnPopupShown?.Invoke(ConfirmationPopup);
                    LogPopupOpen(ConfirmationPopup, source);
                }
            }
        }

        /// <summary>Show the music popup (production track picker/downloader).</summary>
        public void ShowMusicPopup(MusicPopupState state, string source)
        {
            var go = GetOrLoad(MusicPopup);
            if (go != null)
            {
                go.transform.SetAsLastSibling();
                go.SetActive(true);
                var popup = go.GetComponent<global::MusicPopup>();
                popup.SetState(state);
                OnPopupShown?.Invoke(MusicPopup);
                LogPopupOpen(MusicPopup, source);
            }
            else LogManager.LogWarning($"[PopupManager] Could not show popup '{MusicPopup}'.");
        }

        /// <summary>Hide the music popup.</summary>
        public void HideMusicPopup() => Hide(MusicPopup);

        /// <summary>Show the effect (color tone preset) popup.</summary>
        public void ShowEffect() => Show(Effect, "meditate_effect_button");

        /// <summary>Hide the effect (color tone preset) popup.</summary>
        public void HideEffect() => Hide(Effect);

        /// <summary>
        /// Show the subscription popup (uses SubscriptionSceneManager on the
        /// SubscriptionPopup prefab). Replaces the old GameNavigationService.LoadScene("SubscriptionScene") navigation.
        /// </summary>
        public void ShowSubscription(string source)
        {
            var go = GetOrLoad(Subscription);
            if (go != null)
            {
                var manager = go.GetComponentInChildren<SubscriptionSceneManager>(true);
                if (manager != null)
                {
                    manager.SetSource(source);
                }
            }
            Show(Subscription, source);
        }

        /// <summary>Hide the subscription popup (called from SubscriptionSceneManager's back button).</summary>
        public void HideSubscription() => Hide(Subscription);

        /// <summary>
        /// Show the "not enough diamonds" popup. Displayed when the user tries an action they
        /// can't afford. <paramref name="onOk"/> runs when the user taps OK (in addition to the
        /// popup closing); the Later button just closes it and Go To Shop closes it and navigates
        /// to the Shop scene (both handled inside <see cref="BuyDiamondPopup"/>).
        /// </summary>
        public void ShowBuyDiamond(string source, Action onOk = null)
        {
            var go = GetOrLoad(BuyDiamond);
            if (go == null) return;
            var popup = go.GetComponent<BuyDiamondPopup>();
            popup?.Configure(onOk, source);
            go.transform.SetAsLastSibling();
            go.SetActive(true);
            OnPopupShown?.Invoke(BuyDiamond);
            LogPopupOpen(BuyDiamond, source);
        }

        /// <summary>Hide the "not enough diamonds" popup.</summary>
        public void HideBuyDiamond() => Hide(BuyDiamond);

        /// <summary>
        /// Show the Manual meditation mode configuration popup.
        /// <paramref name="openedFromInit"/> marks that this open came from
        /// <c>MeditateController.Init()</c> auto-opening the popup at session start
        /// (as opposed to the user tapping the in-session config button) — see
        /// <see cref="global::ManualPopup.SetOpenedFromInit"/>.
        /// </summary>
        public void ShowManualPopup(bool openedFromInit = false)
        {
            var go = GetOrLoad(ManualPopup);
            if (go == null) return;
            go.transform.SetAsLastSibling();
            var popup = go.GetComponent<global::ManualPopup>();
            if (popup != null) popup.SetOpenedFromInit(openedFromInit);
            go.SetActive(true);
            OnPopupShown?.Invoke(ManualPopup);
            LogPopupOpen(ManualPopup, openedFromInit ? "meditate_session_start" : "meditate_config_button");
        }

        /// <summary>Hide the Manual meditation mode configuration popup.</summary>
        public void HideManualPopup() => Hide(ManualPopup);

        /// <summary>
        /// Show the Sport mode picker popup.
        /// <paramref name="openedFromInit"/> marks that this open came from
        /// <c>MeditateController.Init()</c> auto-opening the popup at session start
        /// (as opposed to the user tapping the in-session config button) — see
        /// <see cref="global::SportPopup.SetOpenedFromInit"/>.
        /// </summary>
        public void ShowSportPopup(bool openedFromInit = false)
        {
            var go = GetOrLoad(SportPopup);
            if (go == null) return;
            go.transform.SetAsLastSibling();
            var popup = go.GetComponent<global::SportPopup>();
            if (popup != null) popup.SetOpenedFromInit(openedFromInit);
            go.SetActive(true);
            OnPopupShown?.Invoke(SportPopup);
            LogPopupOpen(SportPopup, openedFromInit ? "meditate_session_start" : "meditate_config_button");
        }

        /// <summary>Hide the Sport mode picker popup.</summary>
        public void HideSportPopup() => Hide(SportPopup);

        // ── Item reward animation ──────────────────────────────────────────────

        /// <summary>
        /// Show the item-reward "fly" animation for the given icon tab, spawning
        /// <paramref name="quantity"/> icons (see <see cref="global::ItemAnimationPopup"/>).
        /// Pass <paramref name="endOverride"/> to override the fly-to target for this call;
        /// when null the popup uses its own per-tab target.
        /// </summary>
        public void ShowItemAnimation(IconTab tab, int quantity, string source, RectTransform endOverride = null)
        {
            var go = GetOrLoad(ItemAnimation);
            if (go == null)
            {
                // No burst will land, so let any counter reserved for this tab show its real
                // balance now instead of waiting out the hold timeout.
                RewardFlowSequencer.Release(tab);
                return;
            }
            go.transform.SetAsLastSibling();
            go.SetActive(true);
            go.GetComponent<ItemAnimationPopup>()?.Play(tab, quantity, endOverride);
            OnPopupShown?.Invoke(ItemAnimation);
            LogPopupOpen(ItemAnimation, source);
        }

        /// <summary>
        /// Hiển thị ItemAnimationPopup ở chế độ mở rương:
        /// Các item bung lên từ rương, sau đó tự động bay vào holder (đối với vật phẩm) hoặc diamond target (đối với kim cương).
        /// </summary>
        public void ShowChestItemAnimation(
            List<Spiro.Shop.ShopItemResult> results,
            string source,
            RectTransform chestAnchor = null,
            Vector2? customOffset = null,
            RectTransform diamondTarget = null,
            Action onComplete = null)
        {
            var go = GetOrLoad(ItemAnimation);
            if (go == null)
            {
                onComplete?.Invoke();
                return;
            }
            go.transform.SetAsLastSibling();
            go.SetActive(true);
            var popup = go.GetComponent<ItemAnimationPopup>();
            if (popup != null)
            {
                popup.PlayChestRewards(results, chestAnchor, customOffset, diamondTarget, onComplete);
                OnPopupShown?.Invoke(ItemAnimation);
                LogPopupOpen(ItemAnimation, source);
            }
            else
            {
                onComplete?.Invoke();
            }
        }

        /// <summary>Overload tương thích ngược</summary>
        public void ShowItemAnimationWaitForClick(
            List<Spiro.Shop.ShopItemResult> results,
            string source,
            RectTransform chestAnchor = null,
            Vector2? customOffset = null,
            RectTransform diamondTarget = null,
            Action onComplete = null)
        {
            ShowChestItemAnimation(results, source, chestAnchor, customOffset, diamondTarget, onComplete);
        }

        public void ShowItemAnimationWaitForClick(
            List<Spiro.Shop.ShopItemResult> results,
            string source,
            RectTransform chestAnchor,
            Vector2? customOffset,
            Action onComplete)
        {
            ShowChestItemAnimation(results, source, chestAnchor, customOffset, null, onComplete);
        }

        /// <summary>
        /// Open the main fusion material inventory popup.
        /// NOTE: unused — FusionRowRenderer opens FusionInventoryMain via GetOrLoad directly
        /// instead of this helper (verified via grep). Not wired for popup_open analytics here;
        /// see FusionRowRenderer.OpenMainInventoryPopup for the real call site's logging.
        /// </summary>
        public void ShowFusionInventoryMain() => Show(FusionInventoryMain, "fusion_select_main_material");

        /// <summary>
        /// Open the sub fusion material inventory popup.
        /// NOTE: unused — see <see cref="ShowFusionInventoryMain"/>.
        /// </summary>
        public void ShowFusionInventorySub()  => Show(FusionInventorySub, "fusion_select_sub_material");

        // ── Show animation ─────────────────────────────────────────────────────

        /// <summary>
        /// Attached automatically to every popup in GetOrLoad.
        /// Plays a scale-up (ease-out-back) animation each time the popup is enabled.
        /// Hide is always instant — no OnDisable animation.
        /// </summary>
        private class PopupAnimator : MonoBehaviour
        {
            private Coroutine _anim;

            private const string DimChildName = "Dim";

            private void OnEnable()
            {
                if (gameObject.name == ChestOpenAnimation) return;

                var panel = transform;
                if (transform.childCount > 0)
                {
                    panel = transform.GetChild(0);
                    if (panel.name == DimChildName && transform.childCount > 1)
                    {
                        panel = transform.GetChild(1);
                    }
                }

                // Loading overlay must appear instantly — no scale animation.
                if (gameObject.name == LoadingOverlay || 
                    gameObject.name == ChooseMode || 
                    gameObject.name == FusionTutorial ||
                    gameObject.name == DailyTutorial ||
                    gameObject.name == Tutorial ||
                    gameObject.name == TutorialV2 ||
                    gameObject.name == QuestionFTUE ||
                    gameObject.name == Subscription ||
                    gameObject.name == MusicPopup ||
                    gameObject.name == ItemAnimation ||
                    gameObject.name == Information ||
                    gameObject.name == InventoryInformation ||
                    gameObject.name == TutorialPlaySession ||
                    gameObject.name == OfferPremium ||
                    gameObject.name == CommentPopup ||
                    gameObject.name == QuestScene)
                {
                    panel.localScale = Vector3.one;
                    return;
                }

                if (_anim != null) StopCoroutine(_anim);
                _anim = StartCoroutine(ScaleUp(panel));
            }

            private IEnumerator ScaleUp(Transform panel)
            {
                const float duration = 0.25f;
                float elapsed = 0f;
                panel.localScale = Vector3.zero;
                while (elapsed < duration)
                {
                    elapsed += Time.deltaTime;
                    float p = Mathf.Clamp01(elapsed / duration);
                    panel.localScale = Vector3.one * EaseOutCubic(p);
                    yield return null;
                }
                panel.localScale = Vector3.one;
                _anim = null;
            }

            private static float EaseOutCubic(float t) => 1f - Mathf.Pow(1f - t, 3f);
        }

        // ── Google conflict ────────────────────────────────────────────────────

        /// <summary>
        /// Google account already linked (HTTP 409 conflict).
        /// Optional callbacks let callers override the default button behavior
        /// (e.g. the Setting scene retry loop vs the Loading scene ChooseLogin flow).
        /// </summary>
        public void ShowGoogleConflict(System.Action onUseAnother = null, System.Action onKeepAsGuest = null)
            => ShowAccountConflict("Google", onUseAnother, onKeepAsGuest);

        /// <summary>Apple account already linked elsewhere. Reuses the same (provider-agnostic) popup as ShowGoogleConflict.</summary>
        public void ShowAppleConflict(System.Action onUseAnother = null, System.Action onKeepAsGuest = null)
            => ShowAccountConflict("Apple", onUseAnother, onKeepAsGuest);

        /// <summary>
        /// Shared implementation for ShowGoogleConflict/ShowAppleConflict. The popup
        /// component itself (GoogleConflictPopup) has no provider-specific text — only
        /// the no-prefab fallback notification string below mentions the provider name.
        /// </summary>
        private void ShowAccountConflict(string providerLabel, System.Action onUseAnother, System.Action onKeepAsGuest)
        {
            var source = providerLabel == "Apple" ? "setting_link_apple_conflict" : "setting_link_google_conflict";
            var go = GetOrLoad(GoogleConflict);
            if (go != null)
            {
                var popup = go.GetComponent<Spiro.Login.GoogleConflictPopup>();
                popup?.Configure(onUseAnother, onKeepAsGuest, $"Login another\n{providerLabel} account");
                go.transform.SetAsLastSibling();
                go.SetActive(true);
                OnPopupShown?.Invoke(GoogleConflict);
                LogPopupOpen(GoogleConflict, source);
                return;
            }
            // Fallback: reuse notification popup (callbacks not supported in fallback path)
            string conflictMessageKey = providerLabel == "Apple"
                ? "this_apple_account_is_already_linked_to_another_spiro_account"
                : "this_google_account_is_already_linked_to_another_spiro_account";
            ShowNotification("account_conflict", conflictMessageKey, source);
        }

        // ── Login popups ───────────────────────────────────────────────────────

        /// <summary>
        /// First-launch login choice (Google account vs. guest).
        /// Callbacks are invoked after the user picks an option and auth completes.
        /// </summary>
        public void ShowChooseLogin(System.Action onAccountChosen, System.Action onGuestChosen, string source, bool showCloseButton = false, System.Action onClose = null, bool performGuestLogin = true)
        {
            var go = GetOrLoad(ChooseLogin);
            if (go == null) return;
            var popup = go.GetComponent<Spiro.Login.ChooseLoginPopup>();
            popup?.Configure(onAccountChosen, onGuestChosen, showCloseButton, onClose, performGuestLogin);
            go.transform.SetAsLastSibling();
            go.SetActive(true);
            OnPopupShown?.Invoke(ChooseLogin);
            LogPopupOpen(ChooseLogin, source);
        }

        /// <summary>
        /// Session kicked by another device (server 401 KICK).
        /// onReload is invoked when the user taps Reload.
        /// </summary>
        public void ShowKickedUser(System.Action onReload)
        {
            var go = GetOrLoad(KickedUser);
            if (go == null) return;
            var popup = go.GetComponent<Spiro.Login.KickedUserPopup>();
            popup?.Configure(onReload);
            go.transform.SetAsLastSibling();
            go.SetActive(true);
            OnPopupShown?.Invoke(KickedUser);
            LogPopupOpen(KickedUser, "server_kick");
        }

        /// <summary>
        /// Google/Apple chooser shown after "Continue with Account" (Loading) or
        /// "Save Progress" (Setting). Callbacks contain the actual login/link logic.
        /// onClosed (optional) fires if the user dismisses the popup without picking
        /// either provider — the caller's own buttons are never touched by this popup,
        /// so callers typically don't need to pass onClosed at all.
        /// </summary>
        public void ShowLoginAccount(System.Action onGoogleChosen, System.Action onAppleChosen, string source, System.Action onClosed = null)
        {
            var go = GetOrLoad(LoginAccount);
            if (go == null) return;
            var popup = go.GetComponent<Spiro.Login.LoginAccountPopup>();
            popup?.Configure(onGoogleChosen, onAppleChosen, onClosed);
            go.transform.SetAsLastSibling();
            go.SetActive(true);
            OnPopupShown?.Invoke(LoginAccount);
            LogPopupOpen(LoginAccount, source);
        }

        public void ShowQuestPopup(string source = "home_quest_button") => Show(QuestScene, source);
        public void HideQuestPopup() => Hide(QuestScene);
        public void ShowQuest(string source = "home_quest_button") => Show(QuestScene, source);
        public void HideQuest() => Hide(QuestScene);
    }
}
