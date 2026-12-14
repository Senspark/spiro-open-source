using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Spiro.Shared
{
    public class AdsManager
    {
        public static AdsManager Instance { get; private set; }

        public static event Action<bool, float> OnBannerVisibilityChanged;

        public float BannerHeightInPixels
        {
            get
            {
                if (!_sdkInitialized || string.IsNullOrEmpty(ActiveBannerAdUnitId)) return 0f;
                var layout = GetBannerLayout();
                float density = MaxSdkUtils.GetScreenDensity();
                float dpHeight = layout.height > 0f ? layout.height : 50f;
                return dpHeight * (density > 0f ? density : 1f);
            }
        }

        private static string ActiveBannerAdUnitId =>
#if UNITY_IOS
            AppSecrets.BannerIos;
#else
            AppSecrets.BannerAndroid;
#endif

        private static string ActiveInterstitialAdUnitId =>
#if UNITY_IOS
            AppSecrets.InterstitialIos;
#else
            AppSecrets.InterstitialAndroid;
#endif

        private static string ActiveRewardedAdUnitId =>
#if UNITY_IOS
            AppSecrets.RewardedIos;
#else
            AppSecrets.RewardedAndroid;
#endif

        public Rect GetBannerLayout()
        {
            if (!_sdkInitialized || string.IsNullOrEmpty(ActiveBannerAdUnitId)) return Rect.zero;
            return MaxSdk.GetBannerLayout(ActiveBannerAdUnitId);
        }

        public bool IsBannerVisible { get; private set; }

        // 3-minute cooldown between interstitials
        private const float InterstitialCooldown = 180f;

        // Interstitials stay off for the first N completed meditation sessions after install
        private const int MeditateDoneCountBeforeInterstitial = 5;

        private const int MaxRetryPower = 6;

        private bool _sdkInitialized;
        private bool _callbacksRegistered;
        private bool _bannerCreated;
        private bool _bannerLoaded;
        private bool _nativeBannerVisible;
        private float _lastInterstitialTime = float.MinValue;
        private bool _readyToShowBanner;
        private bool? _pendingBannerToggle;
        private readonly SemaphoreSlim _adLock = new SemaphoreSlim(1, 1);

        private int _interstitialRetryAttempt;
        private int _rewardedRetryAttempt;

        private UniTaskCompletionSource<bool> _sdkInitTcs;
        private UniTaskCompletionSource<bool> _interstitialShowTcs;
        private UniTaskCompletionSource<bool> _rewardedShowTcs;
        private bool _rewardedEarned;

        public bool InterstitialEnable { get; set; } = false;
        public bool RewardedEnable     { get; set; } = true;

        public bool HasSubscription { get; set; } = false;
        public bool IsPremium       { get; set; } = false;

        private bool IsAdFree => HasSubscription || IsPremium;

        public AdsManager()
        {
            Instance = this;
        }

        public UniTask InitAsync()
        {
            InitializeAsync().Forget();
            return UniTask.CompletedTask;
        }

        private async UniTaskVoid InitializeAsync()
        {
            var adsData = SaveManager.Get<ShopAdsSaveData>();
            RewardedEnable = adsData.adsRewardedEnabled;

            var subscriptionData = SaveManager.Get<SubscriptionSaveData>();
            HasSubscription = subscriptionData.hasActiveSubs;
            IsPremium = subscriptionData.isPremium;

            LogManager.Log($"[AdsManager] Init flags — RewardedEnable={RewardedEnable} HasSubscription={HasSubscription} IsPremium={IsPremium} IsAdFree={IsAdFree}");

            var sdkKey = AppSecrets.AppLovinSdkKey;
            if (string.IsNullOrEmpty(sdkKey))
            {
                LogManager.Log("[AdsManager] AppLovinSdkKey is not configured in AppSecrets.json — ads disabled (no-op mode).");
                return;
            }

            var bannerId = ActiveBannerAdUnitId;
            var interId  = ActiveInterstitialAdUnitId;
            var rewardId = ActiveRewardedAdUnitId;
            LogManager.Log($"[AdsManager] BannerID={bannerId} InterstitialID={interId} RewardedID={rewardId}");

            if (adsData.adsTestMode)
            {
                var deviceId = await GetTestDeviceIdAsync();
                MaxSdk.SetTestDeviceAdvertisingIdentifiers(new[] { deviceId });
                LogManager.Log($"[AdsManager] Test ads mode ON — device id: {deviceId}");
            }

            RegisterCallbacks();

            _sdkInitTcs = new UniTaskCompletionSource<bool>();
            MaxSdk.SetSdkKey(sdkKey);
            MaxSdk.InitializeSdk();

            await UniTask.WhenAny(_sdkInitTcs.Task, UniTask.Delay(TimeSpan.FromSeconds(30f)));
            await UniTask.SwitchToMainThread();

            if (!_sdkInitialized)
            {
                LogManager.LogWarning("[AdsManager] SDK init timed out or did not complete. Ads may not work.");
                return;
            }

            InitializeAdUnits(bannerId, interId, rewardId);

            if (_pendingBannerToggle.HasValue && _readyToShowBanner)
            {
                var pending = _pendingBannerToggle.Value;
                _pendingBannerToggle = null;
                LogManager.Log($"[AdsManager] Applying queued ToggleBanner({pending}) after SDK init");
                ToggleBanner(pending);
            }
        }

        private void RegisterCallbacks()
        {
            if (_callbacksRegistered) return;
            _callbacksRegistered = true;

            MaxSdkCallbacks.OnSdkInitializedEvent += OnSdkInitialized;

            MaxSdkCallbacks.Banner.OnAdLoadedEvent += OnBannerAdLoaded;
            MaxSdkCallbacks.Banner.OnAdLoadFailedEvent += OnBannerAdLoadFailed;
            MaxSdkCallbacks.Banner.OnAdClickedEvent += OnBannerClicked;
            MaxSdkCallbacks.Banner.OnAdRevenuePaidEvent += OnBannerRevenuePaid;

            MaxSdkCallbacks.Interstitial.OnAdLoadedEvent += OnInterstitialLoaded;
            MaxSdkCallbacks.Interstitial.OnAdLoadFailedEvent += OnInterstitialLoadFailed;
            MaxSdkCallbacks.Interstitial.OnAdDisplayFailedEvent += OnInterstitialDisplayFailed;
            MaxSdkCallbacks.Interstitial.OnAdHiddenEvent += OnInterstitialHidden;
            MaxSdkCallbacks.Interstitial.OnAdRevenuePaidEvent += OnInterstitialRevenuePaid;

            MaxSdkCallbacks.Rewarded.OnAdLoadedEvent += OnRewardedLoaded;
            MaxSdkCallbacks.Rewarded.OnAdLoadFailedEvent += OnRewardedLoadFailed;
            MaxSdkCallbacks.Rewarded.OnAdDisplayFailedEvent += OnRewardedDisplayFailed;
            MaxSdkCallbacks.Rewarded.OnAdReceivedRewardEvent += OnRewardedReceivedReward;
            MaxSdkCallbacks.Rewarded.OnAdHiddenEvent += OnRewardedHidden;
            MaxSdkCallbacks.Rewarded.OnAdRevenuePaidEvent += OnRewardedRevenuePaid;
        }

        private void OnSdkInitialized(MaxSdkBase.SdkConfiguration config)
        {
            _sdkInitialized = true;
            LogManager.Log("[AdsManager] AppLovin MAX SDK initialized.");
            _sdkInitTcs?.TrySetResult(true);
        }

        private void InitializeAdUnits(string bannerId, string interId, string rewardId)
        {
            if (!string.IsNullOrEmpty(bannerId) && !_bannerCreated)
            {
                MaxSdk.CreateBanner(bannerId, MaxSdkBase.BannerPosition.BottomCenter);
                MaxSdk.SetBannerExtraParameter(bannerId, "adaptive_banner", "false");
                MaxSdk.SetBannerWidth(bannerId, 320);
                _bannerCreated = true;
            }

            if (!string.IsNullOrEmpty(interId))
                MaxSdk.LoadInterstitial(interId);

            if (!string.IsNullOrEmpty(rewardId))
                MaxSdk.LoadRewardedAd(rewardId);
        }

        // ── Banner Callbacks ─────────────────────────────────────────────────

        private void OnBannerAdLoaded(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            if (adUnitId != ActiveBannerAdUnitId) return;
            _bannerLoaded = true;
            OnBannerLoadedAsync().Forget();
        }

        private void OnBannerAdLoadFailed(string adUnitId, MaxSdkBase.ErrorInfo errorInfo)
        {
            if (adUnitId != ActiveBannerAdUnitId) return;
            LogManager.LogWarning($"[AdsManager] Banner FAILED to load: {errorInfo?.Message}");
        }

        private async UniTaskVoid OnBannerLoadedAsync()
        {
            await UniTask.SwitchToMainThread();
            bool shouldShow = !IsAdFree;
            LogManager.Log($"[AdsManager] Banner loaded — IsAdFree={IsAdFree}(HasSubscription={HasSubscription} IsPremium={IsPremium}) => ToggleBanner({shouldShow})");
            ToggleBanner(shouldShow);
        }

        private void OnBannerClicked(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            if (adUnitId != ActiveBannerAdUnitId) return;
            OnBannerClickedAsync().Forget();
        }

        private async UniTaskVoid OnBannerClickedAsync()
        {
            await UniTask.SwitchToMainThread();
            LogManager.Log("[AdsManager] Banner clicked");
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.BannerClicked);
        }

        // ── Interstitial Callbacks ───────────────────────────────────────────

        private void OnInterstitialLoaded(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            if (adUnitId != ActiveInterstitialAdUnitId) return;
            _interstitialRetryAttempt = 0;
            LogManager.Log("[AdsManager] Interstitial loaded.");
        }

        private void OnInterstitialLoadFailed(string adUnitId, MaxSdkBase.ErrorInfo errorInfo)
        {
            if (adUnitId != ActiveInterstitialAdUnitId) return;
            LogManager.LogWarning($"[AdsManager] Interstitial FAILED to load: {errorInfo?.Message}");
            _interstitialRetryAttempt = Math.Min(_interstitialRetryAttempt + 1, MaxRetryPower);
            RetryLoadInterstitialAsync(_interstitialRetryAttempt).Forget();
        }

        private async UniTaskVoid RetryLoadInterstitialAsync(int attempt)
        {
            await UniTask.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)));
            await UniTask.SwitchToMainThread();
            var id = ActiveInterstitialAdUnitId;
            if (_sdkInitialized && !string.IsNullOrEmpty(id))
                MaxSdk.LoadInterstitial(id);
        }

        private void OnInterstitialDisplayFailed(string adUnitId, MaxSdkBase.ErrorInfo errorInfo, MaxSdkBase.AdInfo adInfo)
        {
            if (adUnitId != ActiveInterstitialAdUnitId) return;
            LogManager.LogWarning($"[AdsManager] Interstitial display failed: {errorInfo?.Message}");
            _interstitialShowTcs?.TrySetResult(false);
            MaxSdk.LoadInterstitial(adUnitId);
        }

        private void OnInterstitialHidden(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            if (adUnitId != ActiveInterstitialAdUnitId) return;
            _interstitialShowTcs?.TrySetResult(true);
            MaxSdk.LoadInterstitial(adUnitId);
        }

        // ── Rewarded Callbacks ───────────────────────────────────────────────

        private void OnRewardedLoaded(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            if (adUnitId != ActiveRewardedAdUnitId) return;
            _rewardedRetryAttempt = 0;
            LogManager.Log("[AdsManager] Rewarded loaded.");
        }

        private void OnRewardedLoadFailed(string adUnitId, MaxSdkBase.ErrorInfo errorInfo)
        {
            if (adUnitId != ActiveRewardedAdUnitId) return;
            LogManager.LogWarning($"[AdsManager] Rewarded FAILED to load: {errorInfo?.Message}");
            _rewardedRetryAttempt = Math.Min(_rewardedRetryAttempt + 1, MaxRetryPower);
            RetryLoadRewardedAsync(_rewardedRetryAttempt).Forget();
        }

        private async UniTaskVoid RetryLoadRewardedAsync(int attempt)
        {
            await UniTask.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)));
            await UniTask.SwitchToMainThread();
            var id = ActiveRewardedAdUnitId;
            if (_sdkInitialized && !string.IsNullOrEmpty(id))
                MaxSdk.LoadRewardedAd(id);
        }

        private void OnRewardedDisplayFailed(string adUnitId, MaxSdkBase.ErrorInfo errorInfo, MaxSdkBase.AdInfo adInfo)
        {
            if (adUnitId != ActiveRewardedAdUnitId) return;
            LogManager.LogWarning($"[AdsManager] Rewarded display failed: {errorInfo?.Message}");
            _rewardedShowTcs?.TrySetResult(false);
            MaxSdk.LoadRewardedAd(adUnitId);
        }

        private void OnRewardedReceivedReward(string adUnitId, MaxSdkBase.Reward reward, MaxSdkBase.AdInfo adInfo)
        {
            if (adUnitId != ActiveRewardedAdUnitId) return;
            _rewardedEarned = true;
        }

        private void OnRewardedHidden(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            if (adUnitId != ActiveRewardedAdUnitId) return;
            _rewardedShowTcs?.TrySetResult(_rewardedEarned);
            MaxSdk.LoadRewardedAd(adUnitId);
        }

        // ── Revenue Callbacks ────────────────────────────────────────────────

        private void OnBannerRevenuePaid(string adUnitId, MaxSdkBase.AdInfo adInfo) =>
            ForwardAdRevenue("BANNER", adUnitId, adInfo);

        private void OnInterstitialRevenuePaid(string adUnitId, MaxSdkBase.AdInfo adInfo) =>
            ForwardAdRevenue("INTER", adUnitId, adInfo);

        private void OnRewardedRevenuePaid(string adUnitId, MaxSdkBase.AdInfo adInfo) =>
            ForwardAdRevenue("REWARDED", adUnitId, adInfo);

        private static void ForwardAdRevenue(string adFormat, string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            if (adInfo == null) return;
            AnalyticsManager.Instance?.Attribution?.LogAdRevenue(
                adInfo.NetworkName,
                adUnitId,
                adFormat,
                adInfo.Placement,
                adInfo.Revenue,
                "USD");
        }

        // ── Show Interstitial ────────────────────────────────────────────────

        public UniTask<bool> ShowInterstitial(string placement = "unknown")
        {
            if (!InterstitialEnable) { LogManager.Log("[AdsManager] ShowInterstitial skipped: InterstitialEnable=false"); return UniTask.FromResult(true); }
            if (IsAdFree)            { LogManager.Log($"[AdsManager] ShowInterstitial skipped: IsAdFree=true (HasSubscription={HasSubscription} IsPremium={IsPremium})"); return UniTask.FromResult(true); }

            int meditateDoneCount = SaveManager.Get<MiscSaveData>().meditateDoneCount;
            if (meditateDoneCount <= MeditateDoneCountBeforeInterstitial)
            {
                LogManager.Log($"[AdsManager] ShowInterstitial skipped: meditateDoneCount={meditateDoneCount} <= {MeditateDoneCountBeforeInterstitial}");
                return UniTask.FromResult(true);
            }

            return Enqueue(async () =>
            {
                var interId = ActiveInterstitialAdUnitId;
                if (!_sdkInitialized || string.IsNullOrEmpty(interId))
                {
                    LogManager.LogWarning("[AdsManager] ShowInterstitial: SDK not initialized or ad unit empty");
                    return false;
                }

                float now = Time.realtimeSinceStartup;
                float remaining = InterstitialCooldown - (now - _lastInterstitialTime);
                if (remaining > 0)
                {
                    LogManager.Log($"[AdsManager] Interstitial cooldown active, {remaining:F1}s remaining");
                    return false;
                }

                bool loaded = MaxSdk.IsInterstitialReady(interId);
                LogManager.Log($"[AdsManager] Interstitial IsLoaded={loaded}");
                if (!loaded)
                {
                    LogAdResult(AnalyticEvent.InterstitialAds, placement, false, "not_loaded");
                    MaxSdk.LoadInterstitial(interId);
                    return false;
                }

                _lastInterstitialTime = now;
                _interstitialShowTcs = new UniTaskCompletionSource<bool>();
                LogAdStart(AnalyticEvent.StartInterstitialAds, placement);
                MaxSdk.ShowInterstitial(interId, placement);

                bool shown = await _interstitialShowTcs.Task;
                await UniTask.SwitchToMainThread();
                LogManager.Log($"[AdsManager] Interstitial result: Success={shown}");
                LogAdResult(AnalyticEvent.InterstitialAds, placement, shown, shown ? "shown" : "failed");
                return shown;
            });
        }

        // ── Show Rewarded ────────────────────────────────────────────────────

        public UniTask<bool> ShowRewarded(string placement = "unknown")
        {
            if (!RewardedEnable) { LogManager.Log("[AdsManager] ShowRewarded skipped: RewardedEnable=false"); return UniTask.FromResult(true); }

            return Enqueue(async () =>
            {
                var rewardId = ActiveRewardedAdUnitId;
                if (!_sdkInitialized || string.IsNullOrEmpty(rewardId))
                {
                    LogManager.LogWarning("[AdsManager] ShowRewarded: SDK not initialized or ad unit empty");
                    return false;
                }

                bool loaded = MaxSdk.IsRewardedAdReady(rewardId);
                LogManager.Log($"[AdsManager] Rewarded IsLoaded={loaded}");
                if (!loaded)
                {
                    LogAdResult(AnalyticEvent.RewardAds, placement, false, "not_loaded");
                    MaxSdk.LoadRewardedAd(rewardId);
                    return false;
                }

                _rewardedEarned = false;
                _rewardedShowTcs = new UniTaskCompletionSource<bool>();
                LogAdStart(AnalyticEvent.StartRewardAds, placement);
                MaxSdk.ShowRewardedAd(rewardId, placement);

                bool completed = await _rewardedShowTcs.Task;
                await UniTask.SwitchToMainThread();
                LogManager.Log($"[AdsManager] Rewarded result: Completed={completed}");
                LogAdResult(AnalyticEvent.RewardAds, placement, completed, completed ? "completed" : "canceled");
                return completed;
            });
        }

        private static void LogAdStart(AnalyticEvent analyticEvent, string placement)
        {
            AnalyticsManager.Instance?.LogEvent(analyticEvent, new Dictionary<string, object>
            {
                { "placement", placement },
            });
        }

        private static void LogAdResult(AnalyticEvent analyticEvent, string placement, bool success, string reason)
        {
            AnalyticsManager.Instance?.LogEvent(analyticEvent, new Dictionary<string, object>
            {
                { "success",   success },
                { "placement", placement },
                { "reason",    reason },
            });
        }

        // ── Banner ───────────────────────────────────────────────────────────

        public void SetReadyToShowBanner(bool ready)
        {
            _readyToShowBanner = ready;
            LogManager.Log($"[AdsManager] SetReadyToShowBanner({ready})");
            if (ready && _pendingBannerToggle.HasValue)
            {
                var pending = _pendingBannerToggle.Value;
                _pendingBannerToggle = null;
                ToggleBanner(pending);
            }
        }

        public void ToggleBanner(bool visible)
        {
            if (!_sdkInitialized || !_bannerCreated)
            {
                LogManager.Log($"[AdsManager] SDK not built yet, pending ToggleBanner({visible})");
                _pendingBannerToggle = visible;
                return;
            }

            if (!_readyToShowBanner)
            {
                LogManager.Log($"[AdsManager] Banner not ready yet, pending ToggleBanner({visible})");
                _pendingBannerToggle = visible;
                return;
            }

            if (IsAdFree)
            {
                LogManager.Log($"[AdsManager] ToggleBanner → hidden: IsAdFree=true (HasSubscription={HasSubscription} IsPremium={IsPremium})");
                SetBannerVisible(false);
                return;
            }

            LogManager.Log($"[AdsManager] ToggleBanner → SetBannerVisible({visible}) BannerLoaded={_bannerLoaded}");
            SetBannerVisible(visible);
        }

        private void SetBannerVisible(bool visible)
        {
            var bannerId = ActiveBannerAdUnitId;
            if (_sdkInitialized && _bannerCreated && !string.IsNullOrEmpty(bannerId) && _nativeBannerVisible != visible)
            {
                _nativeBannerVisible = visible;
                if (visible) MaxSdk.ShowBanner(bannerId);
                else MaxSdk.HideBanner(bannerId);
            }

            if (IsBannerVisible == visible) return;
            IsBannerVisible = visible;
            var heightPx = visible ? BannerHeightInPixels : 0f;
            OnBannerVisibilityChanged?.Invoke(visible, heightPx);
        }

        public void HideBannerOnLogout()
        {
            LogManager.Log("[AdsManager] HideBannerOnLogout – hiding banner and resetting ready state.");
            _readyToShowBanner = false;
            _pendingBannerToggle = null;
            if (_sdkInitialized)
                SetBannerVisible(false);
        }

        public void HideBannerForOnboarding()
        {
            var revealAfter = !IsAdFree;
            LogManager.Log($"[AdsManager] HideBannerForOnboarding – hiding for tutorial, queued reveal={revealAfter}.");
            _readyToShowBanner = false;
            _pendingBannerToggle = revealAfter;
            if (_sdkInitialized)
                SetBannerVisible(false);
        }

        public void RefreshBannerForNewLogin()
        {
            var adsData = SaveManager.Get<ShopAdsSaveData>();
            var subscriptionData = SaveManager.Get<SubscriptionSaveData>();
            RewardedEnable   = adsData.adsRewardedEnabled;
            HasSubscription  = subscriptionData.hasActiveSubs;
            IsPremium        = subscriptionData.isPremium;
            bool shouldShow = !IsAdFree;
            LogManager.Log($"[AdsManager] RefreshBannerForNewLogin — InterstitialEnable={InterstitialEnable} RewardedEnable={RewardedEnable} HasSubscription={HasSubscription} IsPremium={IsPremium} IsAdFree={IsAdFree} => ToggleBanner({shouldShow})");
            ToggleBanner(shouldShow);
        }

        public void UpdateSubscription(bool hasActiveSubs)
        {
            HasSubscription = hasActiveSubs;
            LogManager.Log($"[AdsManager] Subscription updated: {hasActiveSubs}");
            ToggleBanner(!IsAdFree);
        }

        public void UpdateIsPremium(bool isPremium)
        {
            IsPremium = isPremium;
            LogManager.Log($"[AdsManager] IsPremium updated: {isPremium}");
            ToggleBanner(!IsAdFree);
        }

        // ── Queue ────────────────────────────────────────────────────────────

        private static async UniTask<string> GetTestDeviceIdAsync()
        {
#if UNITY_IOS
            return UnityEngine.iOS.Device.advertisingIdentifier;
#elif UNITY_ANDROID && !UNITY_EDITOR
            AndroidJavaObject activity = null;
            try
            {
                activity = new AndroidJavaClass("com.unity3d.player.UnityPlayer")
                    .GetStatic<AndroidJavaObject>("currentActivity");
            }
            catch (Exception e)
            {
                LogManager.LogWarning($"[AdsManager] Could not get current activity: {e.Message}");
                return SystemInfo.deviceUniqueIdentifier;
            }

            var gaid = await UniTask.RunOnThreadPool(() =>
            {
                AndroidJNI.AttachCurrentThread();
                try
                {
                    var client = new AndroidJavaClass("com.google.android.gms.ads.identifier.AdvertisingIdClient");
                    var adInfo = client.CallStatic<AndroidJavaObject>("getAdvertisingIdInfo", activity);
                    return adInfo.Call<string>("getId");
                }
                catch (Exception e)
                {
                    LogManager.LogError($"[AdsManager] GAID exception: {e.GetType().Name}: {e.Message}");
                    return null;
                }
                finally
                {
                    AndroidJNI.DetachCurrentThread();
                }
            });
            if (gaid == null)
                LogManager.LogWarning("[AdsManager] GAID fetch failed — falling back to deviceUniqueIdentifier. Test ads may not work.");
            return gaid ?? SystemInfo.deviceUniqueIdentifier;
#else
            return await UniTask.FromResult(SystemInfo.deviceUniqueIdentifier);
#endif
        }

        private async UniTask<bool> Enqueue(Func<UniTask<bool>> operation)
        {
            await _adLock.WaitAsync();
            bool result;
            try
            {
                await UniTask.SwitchToMainThread();
                result = await operation();
            }
            catch (Exception e)
            {
                LogManager.LogError($"[AdsManager] Ad operation failed: {e}");
                result = false;
            }
            finally
            {
                _adLock.Release();
            }

            await UniTask.SwitchToMainThread();
            return result;
        }
    }
}
