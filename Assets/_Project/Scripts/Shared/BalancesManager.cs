using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Shared.UI;

namespace Spiro.Shared
{
    /// <summary>
    /// Balance data container for a single token type.
    /// </summary>
    [Serializable]
    public class BalanceData
    {
        public TokenType Type;
        public long Amount;
    }

    public enum TokenType
    {
        Token,
        StarCore,
        ZenPoint
    }

    /// <summary>
    /// Manages all player balances and fires events when values change.
    /// Singleton – placed on a persistent GameObject.
    /// </summary>
    public class BalancesManager
    {
        public static BalancesManager Instance { get; private set; }

        // Backing balances
        private long _token;
        private long _starCore;
        private long _zenPoint;

        // Events
        public event Action<BalanceData> OnBalanceChanged;

        // Debounced push state
        private CancellationTokenSource _pushCts;

        /// <summary>True only when the last push attempt failed and the current balances are still
        /// unsynced. Gates the PendingSyncCoordinator flush so it only retries a real, known-failed
        /// push (safe to resend as-is here since PushToServerAsync always sends the full current
        /// state, not a delta). Mirrored to <see cref="BalancesSaveData.hasPendingPush"/> so the
        /// retry survives the app being killed.</summary>
        private bool _hasPendingPush;

        /// <summary>Set the pending flag and persist it, so a failed push is still known about after
        /// a restart. Skips the write when the value hasn't changed — this runs on every successful
        /// push, and the common case is false → false.</summary>
        private void SetPendingPush(bool pending)
        {
            _hasPendingPush = pending;
            var d = SaveManager.Get<BalancesSaveData>();
            if (d.hasPendingPush == pending) return;
            d.hasPendingPush = pending;
            SaveManager.Save(d);
        }

        // ---- Properties with change notification ----
        public long Token
        {
            get => _token;
            set { _token = value; Notify(TokenType.Token, value); }
        }

        public long StarCore
        {
            get => _starCore;
            set { _starCore = value; Notify(TokenType.StarCore, value); }
        }

        public long ZenPoint
        {
            get => _zenPoint;
            set { _zenPoint = value; Notify(TokenType.ZenPoint, value); }
        }

        public BalancesManager()
        {
            Instance = this;
            PendingSyncCoordinator.Register(() => _hasPendingPush ? PushToServerAsync() : Task.CompletedTask);
        }

        public async UniTask InitAsync()
        {
            var d = SaveManager.Get<BalancesSaveData>();
            _token       = d.token;
            _starCore    = d.starCore;
            _zenPoint = d.zenPoint;
            // A push that failed in a previous run left this set. PendingSyncCoordinator retries it
            // once login succeeds (ServerApiCall.RunLogin notifies it), so no push is fired here —
            // at this point in boot we may not be authenticated yet.
            _hasPendingPush = d.hasPendingPush;

            // Sync loaded counts into MeditationManager so PopupProfile reads the correct values.
            if (MeditationManager.Instance != null)
            {
                MeditationManager.Instance.zenPoint = (int)_zenPoint;
                MeditationManager.Instance.starCore = (int)_starCore;
            }
        }

        private void Notify(TokenType type, long amount)
        {
            var d = SaveManager.Get<BalancesSaveData>();
            switch (type)
            {
                case TokenType.Token:       d.token       = amount; break;
                case TokenType.StarCore:    d.starCore    = amount; break;
                case TokenType.ZenPoint: d.zenPoint = amount; break;
            }
            SaveManager.Save(d);
            SaveManager.Flush();
            OnBalanceChanged?.Invoke(new BalanceData { Type = type, Amount = amount });

            // Debounce: cancel any pending push and restart the 2-second window
            _pushCts?.Cancel();
            _pushCts = new CancellationTokenSource();
            DebouncedPushAsync(_pushCts.Token).Forget();
        }

        private async UniTaskVoid DebouncedPushAsync(CancellationToken token)
        {
            try
            {
                await UniTask.Delay(2000, cancellationToken: token);
                _ = PushToServerAsync();
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer Notify() call within the debounce window.
            }
        }

        /// <summary>
        /// Push all current balances to the server.
        /// Mirrors BalancesManager.pushServerBalances() in React.
        /// Safe to call when unauthenticated — skips silently.
        /// </summary>
        public async Task PushToServerAsync()
        {
            if (ServerApiCall.Instance == null) return;
            if (UserService.Instance == null || !UserService.Instance.IsAuthenticated()) return;

            var resp = await ServerApiCall.Instance.Push<bool>("push_balance_v2", new
            {
                starCore    = _starCore,
                zenPoint = _zenPoint,
                token       = _token,
            });
            if (resp.Success)
            {
                SetPendingPush(false);
            }
            else
            {
                SetPendingPush(true);
                LogManager.LogWarning($"[BalancesManager] PushToServer failed: {resp.Error?.Message}");
            }
        }

        /// <summary>Get balance for a specific token type.</summary>
        public long Get(TokenType type)
        {
            return type switch
            {
                TokenType.Token => _token,
                TokenType.StarCore => _starCore,
                TokenType.ZenPoint => _zenPoint,
                _ => 0
            };
        }

        /// <summary>
        /// Apply a full balance snapshot received from the server.
        /// Called by <see cref="ServerBackup"/> after a successful Google login restore.
        /// Mirrors loadBalancesFromServer() → manuallyUpdateBalances() in BalancesManager.ts.
        /// </summary>
        public void ApplyServerData(long token, long starCore, long zenPoint)
        {
            Token       = token;
            StarCore    = starCore;
            ZenPoint = zenPoint;
            if (MeditationManager.Instance != null)
            {
                MeditationManager.Instance.zenPoint = (int)zenPoint;
                MeditationManager.Instance.starCore = (int)starCore;
            }
            // These values just came *from* the server, so nothing is owed to it — drop any pending
            // retry inherited from the previous account.
            SetPendingPush(false);
            LogManager.Log($"[BalancesManager] ApplyServerData – token={token} starCore={starCore} zenPoint={zenPoint}");
        }

        /// <summary>
        /// Reset all in-memory balances to zero without writing to PlayerPrefs or pushing
        /// to the server. Called by RestartLoginFlow so a new account starts at 0.
        /// </summary>
        public void ResetState()
        {
            _token       = 0;
            _starCore    = 0;
            _zenPoint = 0;
            // Don't carry the old account's failed push into the new one.
            _hasPendingPush = false;
            // Save files are wiped by SaveManager.DeleteAll() in RestartLoginFlow.
        }

        /// <summary>Deduct an amount; returns false if insufficient.</summary>
        /// <param name="source">Where the spend came from (e.g. "fusion", "shop_buy_fish"). Sent as
        /// the <c>source</c> param of <c>spend_currency</c> so sinks can be compared against faucets.</param>
        public bool Deduct(TokenType type, long amount, string source = "unknown")
        {
            if (Get(type) < amount)
            {
                LogManager.LogWarning($"[BalancesManager] Deduct failed – insufficient {type}: have {Get(type)}, need {amount}");
                return false;
            }
            switch (type)
            {
                case TokenType.Token:       Token       -= amount; break;
                case TokenType.StarCore:    StarCore    -= amount; break;
                case TokenType.ZenPoint: ZenPoint -= amount; break;
            }
            LogManager.Log($"[BalancesManager] Deducted {amount} {type} → new balance: {Get(type)}");
            LogCurrencyEvent(AnalyticEvent.SpendCurrency, type, amount, source);
            return true;
        }

        /// <summary>
        /// Grant an amount and log it as <c>earn_currency</c>. Prefer this over assigning the
        /// balance properties directly for anything the player actually earns — the raw setters are
        /// also used for server-snapshot syncing, so they can't tell an earn from a restore.
        /// </summary>
        /// <param name="source">Where the grant came from (e.g. "meditation_reward", "achievement").</param>
        /// <param name="holdForAnimation">Pass true when this grant is followed by an
        /// <c>ItemAnimationPopup</c> burst flying into the currency counter. The counter is then
        /// reserved before the balance moves, so it ticks up when the icons land instead of the
        /// moment the reward is credited. See <see cref="RewardFlowSequencer"/>.</param>
        public void Earn(TokenType type, long amount, string source, bool holdForAnimation = false)
        {
            if (amount <= 0) return;

            // Reserve before mutating: Get(type) is still the number on screen at this point.
            if (holdForAnimation) RewardFlowSequencer.Hold(RewardFlowSequencer.TabFor(type), Get(type));

            switch (type)
            {
                case TokenType.Token:    Token    += amount; break;
                case TokenType.StarCore: 
                    StarCore += amount; 
                    Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnStarCoreEarned(amount);
                    break;
                case TokenType.ZenPoint: 
                    ZenPoint += amount; 
                    Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnZenPointEarned(amount);
                    break;
            }
            LogManager.Log($"[BalancesManager] Earned {amount} {type} from '{source}' → new balance: {Get(type)}");
            LogCurrencyEvent(AnalyticEvent.EarnCurrency, type, amount, source);
        }

        /// <summary>
        /// Log an earn/spend that was applied elsewhere (e.g. the meditation reward, which assigns
        /// the balance from MeditationManager's own running total rather than incrementing it here).
        /// </summary>
        public void LogCurrencyDelta(AnalyticEvent analyticEvent, TokenType type, long amount, string source)
        {
            if (amount <= 0) return;
            LogCurrencyEvent(analyticEvent, type, amount, source);
        }

        private void LogCurrencyEvent(AnalyticEvent analyticEvent, TokenType type, long amount, string source)
        {
            AnalyticsManager.Instance?.LogEvent(analyticEvent, new Dictionary<string, object>
            {
                { "currency", type.ToString() },
                { "amount",   amount },
                { "balance",  Get(type) },
                { "source",   source },
            });
        }
    }
}
