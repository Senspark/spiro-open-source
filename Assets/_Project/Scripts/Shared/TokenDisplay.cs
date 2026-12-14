using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared.UI;

namespace Spiro.Shared
{
    /// <summary>
    /// Displays a single token balance.
    /// Subscribes to BalancesManager.OnBalanceChanged and rolls its TextMeshPro label to the new
    /// value, popping a "+N" on a gain.
    ///
    /// The count-up is sequenced against the reward icons flying at this counter: the granting side
    /// reserves the tab through <see cref="RewardFlowSequencer"/> before it touches the balance, so
    /// this display keeps showing the pre-reward number and only ticks up when the burst lands.
    /// See <c>docs/currency_text_animation.md</c>.
    /// </summary>
    public class TokenDisplay : MonoBehaviour
    {
        [Tooltip("Which balance type this display represents.")]
        public TokenType TokenType;

        [Tooltip("The TMP label that shows the amount.")]
        public TMP_Text AmountLabel;

        [Tooltip("Optional icon Image to set at runtime.")]
        public Image IconImage;

        [Header("Animation")]
        [Tooltip("Roll the number to its new value instead of snapping to it.")]
        [SerializeField] private bool animateChanges = true;

        [Tooltip("Pop a \"+N\" off the counter when the balance goes up.")]
        [SerializeField] private bool showFloatingGain = true;

        [Tooltip("Hold the count-up until the reward icons flying towards this counter have landed " +
                 "(see ItemAnimationPopup). Off = react the moment the balance changes.")]
        [SerializeField] private bool waitForRewardAnimation = true;

        [Tooltip("Extra pause before the count-up starts, in seconds.")]
        [SerializeField, Min(0f)] private float changeDelay;

        // Last amount handed to the label; the "+N" is the difference against it.
        private long _shownAmount;
        private bool _hasShownAmount;

        // Set when a balance change arrived while its reward burst was still pending — applied
        // when the sequencer releases the tab.
        private long _pendingAmount;
        private bool _hasPendingAmount;

        // The reward-icon burst that feeds this counter.
        private IconTab Tab => RewardFlowSequencer.TabFor(TokenType);

        private void OnEnable()
        {
            RewardFlowSequencer.OnReleased += HandleHoldReleased;

            // If BalancesManager isn't up yet (component order during scene build), Start() below
            // catches it once all Awake()s have finished.
            TrySubscribe();
        }

        private void Start()
        {
            // Fallback: subscribe if OnEnable missed BalancesManager (it wasn't ready yet).
            if (TrySubscribe()) return;

            LogManager.LogWarning("[TokenDisplay] BalancesManager.Instance is null in Start(). " +
                "Ensure BalancesManager is present in the scene (add it to Singletons via ShopSceneBuilder).");
        }

        private void OnDisable()
        {
            RewardFlowSequencer.OnReleased -= HandleHoldReleased;

            if (BalancesManager.Instance != null)
                BalancesManager.Instance.OnBalanceChanged -= HandleBalanceChanged;

            // A parked value is re-derived from the sequencer on the next OnEnable.
            _hasPendingAmount = false;

            // Whatever this label showed is gone with the screen: the next OnEnable is a fresh
            // opening and must show the balance outright. Without this a preloaded tab (Instantiate
            // runs OnEnable once, then it is hidden until first visited) rolls from the number it
            // saw at boot and pops a "+N" for every balance change that happened while it was hidden.
            _hasShownAmount = false;
        }

        /// <summary>
        /// Subscribe (idempotently) and seed the label. Returns false while BalancesManager is
        /// still missing, so the caller can decide whether that is worth warning about yet.
        /// </summary>
        private bool TrySubscribe()
        {
            if (BalancesManager.Instance == null) return false;

            // Remove first so the OnEnable + Start double call can't double-subscribe.
            BalancesManager.Instance.OnBalanceChanged -= HandleBalanceChanged;
            BalancesManager.Instance.OnBalanceChanged += HandleBalanceChanged;
            ApplyCurrentBalance();
            return true;
        }

        /// <summary>
        /// Seed the label when the display appears. When a reward burst for this tab is still
        /// pending — granted on another screen, e.g. the meditation reward on the way back to
        /// Home — the pre-reward number is shown and the real one waits for the landing.
        ///
        /// A burst that has already taken off is flying at the counter of the screen it started
        /// on (diamonds bought in the Shop, then the user taps Home mid-flight). Nothing will land
        /// here, so this display shows the current balance outright instead of waiting for a
        /// landing it never sees and popping a "+N" for it.
        /// </summary>
        private void ApplyCurrentBalance()
        {
            var current = BalancesManager.Instance.Get(TokenType);

            if (ShouldWaitForBurst() &&
                !RewardFlowSequencer.IsFlying(Tab) &&
                RewardFlowSequencer.TryGetBaseline(Tab, out var baseline) &&
                baseline != current)
            {
                Refresh(baseline);
                _pendingAmount = current;
                _hasPendingAmount = true;
                return;
            }

            Refresh(current);
        }

        private void HandleBalanceChanged(BalanceData data)
        {
            if (data.Type != TokenType) return;

            // Hold the change while its reward burst is still pending, so the number ticks up as
            // the icons hit the counter rather than before they set off.
            if (ShouldWaitForBurst() && RewardFlowSequencer.IsHeld(Tab))
            {
                _pendingAmount = data.Amount;
                _hasPendingAmount = true;
                return;
            }

            Refresh(data.Amount);
        }

        // Applies a change that was waiting on its reward burst. Only a burst that really landed
        // earns the "+N": a hold that was abandoned — the burst played on a screen since hidden,
        // was cancelled, or timed out — just corrects the number.
        private void HandleHoldReleased(IconTab tab, bool landed)
        {
            if (!_hasPendingAmount || tab != Tab) return;

            _hasPendingAmount = false;
            Refresh(_pendingAmount, showGain: landed);
        }

        private bool ShouldWaitForBurst() => animateChanges && waitForRewardAnimation;

        private void Refresh(long amount, bool showGain = true)
        {
            
            if (AmountLabel == null) return;

            var gain = _hasShownAmount ? amount - _shownAmount : 0;
            _shownAmount = amount;
            _hasShownAmount = true;

            if (!animateChanges)
            {
                AmountLabel.SetNumberInstant(amount);
                return;
            }

            AmountLabel.SetNumber(amount, delay: changeDelay);

            if (showGain && showFloatingGain && gain > 0)
            {
                FloatingRewardText.Spawn(AmountLabel.rectTransform, $"+{gain:N0}", AmountLabel, delay: changeDelay);
            }
        }
    }
}
