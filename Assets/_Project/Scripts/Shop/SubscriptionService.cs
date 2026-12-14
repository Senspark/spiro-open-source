using System;
using Cysharp.Threading.Tasks;
using Spiro.Shared;

namespace Spiro.Shop
{
    /// <summary>
    /// Raw values for what a subscription/premium benefit grants. Holds only the
    /// numbers/lists themselves — no entitlement logic. To add a new benefit:
    /// add the raw value here, then resolve it in <see cref="SubscriptionBenefits"/>.
    /// </summary>
    public static class SubscriptionBenefitConfig
    {
        /// <summary>Star core rewards are multiplied by this for subscribers (+30%).</summary>
        public const float StarCoreRewardMultiplier = 1.3f;

        /// <summary>Fish tank cooldown time is multiplied by this for subscribers. 0 = no cooldown at all.</summary>
        public const float CooldownMultiplier = 0f;

        /// <summary>Meditation modes a free (non-subscribed/non-premium) user can pick in PopupChooseMode. Subscribers/premium users can pick any of the 8 modes.</summary>
        public static readonly GameModeManager.GameMode[] FreeModes =
        {
            GameModeManager.GameMode.Calm,
            GameModeManager.GameMode.Focus,
            GameModeManager.GameMode.Sleep,
        };

        /// <summary>Mode PopupChooseMode selects by default for a free user (no active benefit).</summary>
        public const GameModeManager.GameMode FreeDefaultMode = GameModeManager.GameMode.Calm;

        /// <summary>Mode PopupChooseMode selects by default for a subscriber/premium user (unchanged from prior autoplay-by-default behavior).</summary>
        public const GameModeManager.GameMode SubscribedDefaultMode = GameModeManager.GameMode.AutoPlay;

        /// <summary>Max total meditation duration (in minutes) a free (non-subscribed/non-premium) user can select in PopupChooseMode. Subscribers/premium users can still select up to 23h59m (1439 minutes).</summary>
        public const int FreeMaxMeditateMinutes = 15;

        /// <summary>Max fish tanks a free (non-subscribed/non-premium) user can have active at the same time.</summary>
        public const int FreeMaxActiveFishTanks = 1;

        /// <summary>Max fish tanks a subscriber/premium user can have active at the same time.</summary>
        public const int SubscribedMaxActiveFishTanks = 10;
    }

    /// <summary>
    /// Single source of truth for resolving <see cref="SubscriptionBenefitConfig"/>'s raw
    /// values against one entitlement flag. This is the only place "hasBenefit ? X : default"
    /// is written — consumers never re-check entitlement or hardcode a value themselves.
    ///
    /// Get an instance via <see cref="SubscriptionService.Current"/>, never construct it
    /// directly, so entitlement is always read the same way.
    ///
    /// To add a new benefit: add the raw value to <see cref="SubscriptionBenefitConfig"/>,
    /// then add one resolved property/method here. Nothing else needs to change.
    /// </summary>
    public readonly struct SubscriptionBenefits
    {
        private readonly bool _hasBenefit;

        public SubscriptionBenefits(bool hasBenefit)
        {
            _hasBenefit = hasBenefit;
        }

        /// <summary>Star core reward multiplier for the current user (1x if no active benefit).</summary>
        public float StarCoreRewardMultiplier =>
            _hasBenefit ? SubscriptionBenefitConfig.StarCoreRewardMultiplier : 1f;

        /// <summary>Fish tank cooldown multiplier for the current user (1x = normal cooldown if no active benefit).</summary>
        public float CooldownMultiplier =>
            _hasBenefit ? SubscriptionBenefitConfig.CooldownMultiplier : 1f;

        /// <summary>True if the current user is allowed to select the given meditation mode in PopupChooseMode (all 8 modes if subscribed/premium, only <see cref="SubscriptionBenefitConfig.FreeModes"/> otherwise, or the temporarily unlocked mode if active).</summary>
        public bool IsModeAllowed(GameModeManager.GameMode mode) =>
            _hasBenefit 
            || Array.IndexOf(SubscriptionBenefitConfig.FreeModes, mode) >= 0
            || (SubscriptionService.TemporaryUnlockedMode != GameModeManager.GameMode.None && mode == SubscriptionService.TemporaryUnlockedMode);

        /// <summary>Mode PopupChooseMode should fall back to when there is no valid, currently-allowed saved selection for this user.</summary>
        public GameModeManager.GameMode DefaultMode =>
            _hasBenefit ? SubscriptionBenefitConfig.SubscribedDefaultMode : SubscriptionBenefitConfig.FreeDefaultMode;

        /// <summary>True if the current user can filter/play downloaded (non-built-in) music tracks. Free users are restricted to the built-in track list; subscribers/premium users can use all music (built-in + downloaded).</summary>
        public bool CanUseDownloadMusic => _hasBenefit;

        /// <summary>True if the current user's meditation music keeps playing when the app is backgrounded and shows the OS media control panel (lock-screen/notification). Free users get home-like behavior instead: meditation music pauses on background and shows no media panel.</summary>
        public bool AllowPlayMusicOnBackground => _hasBenefit;

        /// <summary>True if the current user can interact with an equipped landscape (tap to call fish home via <see cref="FishHomeBehavior.MoveToHome"/>). Free users can still equip/unequip landscapes, they just can't trigger this interaction.</summary>
        public bool AllowInteractLandscape => _hasBenefit;

        /// <summary>True if the current user gets FeedButton's double-tap (feed all fish) and hold (repeat feed) gestures. Free users can still feed via a plain single tap.</summary>
        public bool AllowPremiumFeed => _hasBenefit;

        /// <summary>Max total meditation duration (minutes) the current user can select in PopupChooseMode's hour/minute pickers. 1439 (23h59m) if subscribed/premium, <see cref="SubscriptionBenefitConfig.FreeMaxMeditateMinutes"/> otherwise.</summary>
        public int MaxMeditateMinutes =>
            _hasBenefit ? 23 * 60 + 59 : SubscriptionBenefitConfig.FreeMaxMeditateMinutes;

        /// <summary>Max fish tanks the current user can have active at the same time. <see cref="SubscriptionBenefitConfig.SubscribedMaxActiveFishTanks"/> if subscribed/premium, <see cref="SubscriptionBenefitConfig.FreeMaxActiveFishTanks"/> otherwise.</summary>
        public int MaxActiveFishTanks =>
            _hasBenefit ? SubscriptionBenefitConfig.SubscribedMaxActiveFishTanks : SubscriptionBenefitConfig.FreeMaxActiveFishTanks;
    }

    /// <summary>
    /// Single owner of the "does this user get subscription benefits" question.
    ///
    /// There are two independent, OR'd sources of the same benefit:
    ///   • IAP subscription  – bought via PurchaseManager, reconciled against the
    ///                          store and verified with the server (KEY_HAS_ACTIVE_SUBS).
    ///   • Premium           – a server-only flag from /api/premium/is_premium
    ///                          (KEY_USER_IS_PREMIUM).
    ///
    /// SubscriptionService centralizes the reconciliation/verification *logic* for
    /// both sources and exposes a single static <see cref="HasBenefit"/> query and a
    /// single <see cref="OnSubscriptionChanged"/> event, so consumers (PopupSubscription,
    /// ShopManager, HomeSceneManager, ...) never need to hand-combine the two flags
    /// or remember to push updates to both UserService and AdsManager.
    ///
    /// The cheat menu can force the combined result for the current session via
    /// <see cref="CheatSetBenefitSessionOnly"/>, which wins over both real sources —
    /// see that method for why.
    ///
    /// Persistence stays in UserService (KEY_HAS_ACTIVE_SUBS / KEY_USER_IS_PREMIUM);
    /// this class is a facade over UserService + PurchaseManager + ServerApiCall.
    /// </summary>
    public class SubscriptionService
    {
        public static SubscriptionService Instance { get; private set; }

        /// <summary>Fired whenever the combined <see cref="HasBenefit"/> value changes. bool = new value.</summary>
        public event Action<bool> OnSubscriptionChanged;

        private bool _lastBenefit;

        /// <summary>True while <see cref="PendingVerifyRetryLoopAsync"/> is running. Guards against starting a second, redundant loop.</summary>
        private bool _pendingVerifyLoopRunning;

        /// <summary>
        /// Cheat-only, session-only override of the combined benefit result. When set, it wins
        /// over both real sources (<see cref="HasActiveSubs"/> and <see cref="IsPremium"/>) so a
        /// genuinely purchased subscription can no longer make "Become Free User" a no-op. Never
        /// persisted — null means no override (use the real OR of both sources).
        /// </summary>
        private bool? _cheatBenefitOverride;

        // ── Queries ──────────────────────────────────────────────────────────

        /// <summary>True if the user has an active IAP subscription (reconciled store/server/cache value).</summary>
        public bool HasActiveSubs => UserService.Instance?.GetHasActiveSubs() ?? false;

        /// <summary>True if the server-side premium flag is set.</summary>
        public bool IsPremium => UserService.Instance?.GetIsPremium() ?? false;

        /// <summary>True if the user is entitled to subscription benefits via either source, unless overridden by the cheat menu.</summary>
        private bool CurrentHasBenefit => _cheatBenefitOverride ?? (HasActiveSubs || IsPremium);

        /// <summary>
        /// True if the user is entitled to subscription benefits via either source
        /// (active IAP subscription or server-side premium flag). Safe to call from
        /// anywhere, even before the singleton exists.
        /// </summary>
        public static bool HasBenefit() => Instance != null && Instance.CurrentHasBenefit;

        /// <summary>Resolved benefit values for the current user. Single entry point for every consumer that needs a benefit value (multiplier, allowed mode, default mode, feature gate, ...) — see <see cref="SubscriptionBenefits"/>.</summary>
        public static SubscriptionBenefits Current => new SubscriptionBenefits(HasBenefit());

        /// <summary>
        /// A mode temporarily unlocked for a single meditation session (e.g. from the FTUE questionnaire).
        /// GameMode.None when no temporary unlock is active.
        /// </summary>
        public static GameModeManager.GameMode TemporaryUnlockedMode { get; private set; } = GameModeManager.GameMode.None;

        public static void SetTemporaryUnlockedMode(GameModeManager.GameMode mode)
        {
            if (TemporaryUnlockedMode == mode) return;
            TemporaryUnlockedMode = mode;
            LogManager.Log($"[SubscriptionService] TemporaryUnlockedMode set to: {mode}");
            Instance?.NotifySubscriptionChanged();
        }

        public static void ClearTemporaryUnlockedMode()
        {
            if (TemporaryUnlockedMode == GameModeManager.GameMode.None) return;
            var clearedMode = TemporaryUnlockedMode;
            TemporaryUnlockedMode = GameModeManager.GameMode.None;
            LogManager.Log($"[SubscriptionService] ClearTemporaryUnlockedMode: was {clearedMode}");

            // If the current UserIntent was the temporary mode and user doesn't have a subscription, reset back to default
            if (!HasBenefit() && GameModeManager.Instance != null && !Current.IsModeAllowed(GameModeManager.Instance.UserIntent))
            {
                GameModeManager.Instance.SetMode(Current.DefaultMode);
            }

            Instance?.NotifySubscriptionChanged();
        }

        public void NotifySubscriptionChanged()
        {
            OnSubscriptionChanged?.Invoke(CurrentHasBenefit);
        }

        public SubscriptionService()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
            _lastBenefit = CurrentHasBenefit;

            PurchaseManager.OnInitialized += HandlePurchaseManagerInitialized;
            if (PurchaseManager.IsInitialized)
            {
                // Initialize() may have already completed and fired OnInitialized
                // before this singleton was created — cover that race.
                _ = RefreshSubscriptionAsync();
                _ = RetryPendingVerifyAsync();
            }

            EventManager.Instance.On(EventKey.UserLogin, HandleUserLogin);

            StartPendingVerifyLoopIfNeeded();
        }

        private void HandlePurchaseManagerInitialized()
        {
            _ = RefreshSubscriptionAsync();
            // App-open retry: the store (and therefore GetPurchaseToken) is only usable
            // once PurchaseManager finishes initializing, so this is the earliest point
            // a leftover pending verification (from a previous session) can be retried.
            _ = RetryPendingVerifyAsync();
        }

        private void HandleUserLogin()
        {
            LogManager.Log("[SubscriptionService] UserLogin – re-syncing both sources.");
            RefreshAllAsync().Forget();
        }

        // ── Reconciliation ───────────────────────────────────────────────────

        /// <summary>Refresh both the IAP subscription and premium state.</summary>
        public async UniTask RefreshAllAsync()
        {
            await UniTask.WhenAll(RefreshSubscriptionAsync(), RefreshPremiumAsync());
        }

        /// <summary>
        /// IAP subscription reconciliation:
        ///   Store active   → call server; server wins unless it errors, then trust store.
        ///   Store inactive → ask server; if server fails, fall back to PlayerPrefs cache.
        /// </summary>
        public async UniTask RefreshSubscriptionAsync()
        {
            bool cachedSubs = SaveManager.Get<SubscriptionSaveData>().hasActiveSubs;
            bool storeSubscribed = PurchaseManager.IsStoreSubscribed();
            LogManager.Log($"[SubscriptionService] RefreshSubscription START – store={storeSubscribed}, cached KEY_HAS_ACTIVE_SUBS={cachedSubs}");

            if (storeSubscribed)
            {
                // Library says active: confirm with server; fall back to library on server error.
                if (ServerApiCall.Instance != null)
                {
                    LogManager.Log("[SubscriptionService] RefreshSubscription – store active, confirming with server…");
                    ApiResponse<SubscriptionStatusResult> resp = null;
                    try { resp = await ServerApiCall.Instance.CheckSubscriptionStatus(); }
                    catch (Exception ex) { LogManager.LogWarning($"[SubscriptionService] CheckSubscriptionStatus threw: {ex.Message}"); }

                    if (resp != null && resp.Success)
                    {
                        bool serverSubscribed = resp.Data?.IsSubscribed ?? false;
                        LogManager.Log($"[SubscriptionService] RefreshSubscription – server replied: isSubscribed={serverSubscribed} status={resp.Data?.Status}");
                        SetHasActiveSubs(serverSubscribed);
                        return;
                    }

                    LogManager.LogWarning("[SubscriptionService] RefreshSubscription – server check failed, trusting store.");
                }
                else
                {
                    LogManager.LogWarning("[SubscriptionService] RefreshSubscription – ServerApiCall.Instance is null, trusting store.");
                }

                SetHasActiveSubs(true);
                return;
            }

            // Store inactive → ask server
            if (ServerApiCall.Instance != null)
            {
                LogManager.Log("[SubscriptionService] RefreshSubscription – store inactive, asking server…");
                ApiResponse<SubscriptionStatusResult> resp = null;
                try { resp = await ServerApiCall.Instance.CheckSubscriptionStatus(); }
                catch (Exception ex) { LogManager.LogWarning($"[SubscriptionService] CheckSubscriptionStatus threw: {ex.Message}"); }

                if (resp != null && resp.Success)
                {
                    bool serverSubscribed = resp.Data?.IsSubscribed ?? false;
                    LogManager.Log($"[SubscriptionService] RefreshSubscription – server replied: isSubscribed={serverSubscribed} status={resp.Data?.Status}");
                    SetHasActiveSubs(serverSubscribed);
                    return;
                }

                LogManager.LogWarning("[SubscriptionService] RefreshSubscription – server check failed or returned error, falling back to locally saved state.");
            }
            else
            {
                LogManager.LogWarning("[SubscriptionService] RefreshSubscription – ServerApiCall.Instance is null, skipping server check.");
            }

            // Server unavailable – use cached PlayerPrefs value
            bool fallback = SaveManager.Get<SubscriptionSaveData>().hasActiveSubs;
            LogManager.Log($"[SubscriptionService] RefreshSubscription FALLBACK – playerPrefs={fallback}");
            SetHasActiveSubs(fallback);
        }

        /// <summary>
        /// Fetches premium status from the server and applies it.
        /// Mirrors React Home.tsx useEffect checkPremium().
        /// </summary>
        public async UniTask RefreshPremiumAsync()
        {
            try
            {
                var isPremium = await ServerApiCall.Instance?.CheckIsPremium();
                if (isPremium.HasValue)
                {
                    SetIsPremium(isPremium.Value);
                    return;
                }
            }
            catch (Exception ex)
            {
                LogManager.Log($"[SubscriptionService] Failed to check isPremium, falling back to cached value. {ex.Message}");
            }

            // Server unavailable/unknown – re-apply the cached premium flag rather than leaving the
            // state as-is. AdsManager does NOT persist IsPremium (it only restores it at boot), so a
            // no-op here could leave AdsManager thinking a premium user is not ad-free → the banner and
            // its canvas/popup offset would show with no ad. Re-applying keeps AdsManager in sync with
            // the persisted account state. Mirrors RefreshSubscriptionAsync's PlayerPrefs fallback.
            bool fallback = SaveManager.Get<SubscriptionSaveData>().isPremium;
            LogManager.Log($"[SubscriptionService] RefreshPremium FALLBACK – cached isPremium={fallback}");
            SetIsPremium(fallback);
        }

        // ── Post-purchase flow ───────────────────────────────────────────────

        /// <summary>
        /// Call after a successful IAP subscription purchase. Applies the
        /// entitlement immediately and verifies the purchase with the server
        /// in the background (fire-and-forget — the subscription is already
        /// applied locally by the time verification completes).
        /// </summary>
        public UniTask HandleSubscriptionPurchased(string productId)
        {
            _ = VerifyPurchaseAsync(productId);
            SetHasActiveSubs(true);
            return UniTask.CompletedTask;
        }

        /// <summary>Retry interval for a pending (not-yet-server-confirmed) purchase verification.</summary>
        private const int PendingVerifyRetryIntervalMs = 60_000;

        /// <summary>
        /// Registers the purchase token with the backend so store webhooks can
        /// update subscription status going forward. Success is defined strictly as
        /// <c>resp.Success == true</c> — if the server doesn't respond, errors, or throws,
        /// <paramref name="productId"/> is saved as pending (<see cref="SubscriptionSaveData.pendingVerifyProductId"/>)
        /// and retried by <see cref="PendingVerifyRetryLoopAsync"/> (every minute, only while
        /// something is actually pending — see <see cref="StartPendingVerifyLoopIfNeeded"/>) and
        /// <see cref="HandlePurchaseManagerInitialized"/> (next app open).
        /// </summary>
        public async UniTask VerifyPurchaseAsync(string productId)
        {
            if (ServerApiCall.Instance == null)
            {
                LogManager.LogWarning("[SubscriptionService] VerifyPurchaseAsync – ServerApiCall.Instance is null, queuing for retry.");
                SavePendingVerify(productId);
                return;
            }

            var token = PurchaseManager.GetPurchaseToken(productId);
            if (string.IsNullOrEmpty(token))
            {
                LogManager.LogWarning("[SubscriptionService] VerifyPurchaseAsync – purchase token not available, queuing for retry.");
                SavePendingVerify(productId);
                return;
            }

            ApiResponse<SubscriptionStatusResult> resp = null;
            try
            {
                resp = await ServerApiCall.Instance.VerifySubscription(token, productId);
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[SubscriptionService] VerifySubscription threw: {ex.Message}");
            }

            if (resp != null && resp.Success)
            {
                LogManager.Log($"[SubscriptionService] VerifySubscription – success isSubscribed={resp.Data?.IsSubscribed} status={resp.Data?.Status}");
                ClearPendingVerify(productId);
                return;
            }

            LogManager.LogWarning($"[SubscriptionService] VerifySubscription – server did not confirm (success={resp?.Success}), queuing {productId} for retry.");
            SavePendingVerify(productId);
        }

        /// <summary>Marks <paramref name="productId"/> as awaiting server verification, persisted so it survives an app restart.</summary>
        private void SavePendingVerify(string productId)
        {
            var data = SaveManager.Get<SubscriptionSaveData>();
            data.pendingVerifyProductId = productId;
            SaveManager.Save(data);

            // Something is now pending (fresh purchase whose verify failed, or a retry that
            // failed again) — make sure the retry loop is running to pick it up.
            StartPendingVerifyLoopIfNeeded();
        }

        /// <summary>Clears the pending flag once verification for <paramref name="productId"/> has actually succeeded.</summary>
        private void ClearPendingVerify(string productId)
        {
            var data = SaveManager.Get<SubscriptionSaveData>();
            if (data.pendingVerifyProductId != productId) return;
            data.pendingVerifyProductId = null;
            SaveManager.Save(data);
        }

        /// <summary>If a purchase is still awaiting server verification, retries it. No-op (no network call) when nothing is pending.</summary>
        private async UniTask RetryPendingVerifyAsync()
        {
            var pendingProductId = SaveManager.Get<SubscriptionSaveData>().pendingVerifyProductId;
            if (string.IsNullOrEmpty(pendingProductId)) return;

            LogManager.Log($"[SubscriptionService] Retrying pending purchase verification for {pendingProductId}…");
            await VerifyPurchaseAsync(pendingProductId);
        }

        /// <summary>
        /// Starts <see cref="PendingVerifyRetryLoopAsync"/> if a purchase is currently awaiting
        /// server verification and the loop isn't already running. No-op otherwise, so the app
        /// never has an idle loop ticking once a minute with nothing to retry.
        /// </summary>
        private void StartPendingVerifyLoopIfNeeded()
        {
            if (_pendingVerifyLoopRunning) return;

            var pendingProductId = SaveManager.Get<SubscriptionSaveData>().pendingVerifyProductId;
            if (string.IsNullOrEmpty(pendingProductId)) return;

            _pendingVerifyLoopRunning = true;
            _ = PendingVerifyRetryLoopAsync();
        }

        /// <summary>
        /// Retries the pending purchase verification once per minute for as long as something
        /// is actually pending, stopping itself (clearing <see cref="_pendingVerifyLoopRunning"/>)
        /// as soon as verification succeeds or nothing is left to retry. Restarted on demand by
        /// <see cref="StartPendingVerifyLoopIfNeeded"/> whenever a new item becomes pending.
        /// </summary>
        private async UniTask PendingVerifyRetryLoopAsync()
        {
            while (true)
            {
                await UniTask.Delay(PendingVerifyRetryIntervalMs);

                var pendingProductId = SaveManager.Get<SubscriptionSaveData>().pendingVerifyProductId;
                if (string.IsNullOrEmpty(pendingProductId)) break;

                await VerifyPurchaseAsync(pendingProductId);

                var stillPending = SaveManager.Get<SubscriptionSaveData>().pendingVerifyProductId;
                if (string.IsNullOrEmpty(stillPending)) break;
            }

            _pendingVerifyLoopRunning = false;
        }

        // ── Mutation funnel ──────────────────────────────────────────────────
        // The only place that writes either flag; keeps UserService (persistence)
        // and AdsManager (ad gating) in sync and fires OnSubscriptionChanged when
        // the combined HasBenefit value actually changes.

        private void SetHasActiveSubs(bool value)
        {
            UserService.Instance?.SetHasActiveSubs(value);
            AdsManager.Instance?.UpdateSubscription(value);
            NotifyIfChanged();
        }

        private void SetIsPremium(bool value)
        {
            UserService.Instance?.SetIsPremium(value);
            AdsManager.Instance?.UpdateIsPremium(value);
            NotifyIfChanged();
        }

        /// <summary>
        /// Cheat-only: forces the combined benefit result (<see cref="HasBenefit"/>) for this app
        /// session, without touching PlayerPrefs, the server, or the real <see cref="HasActiveSubs"/>/
        /// <see cref="IsPremium"/> flags. Wins over both real sources, so a genuinely active IAP
        /// subscription can no longer keep the user "premium" after "Become Free User" is used.
        /// Also pushes the override into <see cref="AdsManager"/> (both HasSubscription and
        /// IsPremium) so ad gating matches immediately. Nothing here is persisted — the next app
        /// launch always re-derives the real value from PlayerPrefs/server.
        /// </summary>
        public void CheatSetBenefitSessionOnly(bool enabled)
        {
            _cheatBenefitOverride = enabled;
            AdsManager.Instance?.UpdateSubscription(enabled);
            AdsManager.Instance?.UpdateIsPremium(enabled);
            NotifyIfChanged();
        }

        /// <summary>
        /// Cheat-only: clears <see cref="CheatSetBenefitSessionOnly"/>'s override and restores
        /// <see cref="AdsManager"/> to the real, persisted <see cref="HasActiveSubs"/>/<see cref="IsPremium"/> values.
        /// </summary>
        public void CheatClearBenefitOverride()
        {
            _cheatBenefitOverride = null;
            AdsManager.Instance?.UpdateSubscription(HasActiveSubs);
            AdsManager.Instance?.UpdateIsPremium(IsPremium);
            NotifyIfChanged();
        }

        private void NotifyIfChanged()
        {
            bool current = CurrentHasBenefit;
            if (current == _lastBenefit) return;
            _lastBenefit = current;
            LogManager.Log($"[SubscriptionService] HasBenefit changed → {current}");
            OnSubscriptionChanged?.Invoke(current);
        }
    }
}
