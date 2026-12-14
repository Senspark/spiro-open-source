using System.Collections.Generic;
using System.Threading.Tasks;
using Spiro.Shop;

namespace Spiro.Shared
{
    /// <summary>
    /// Checks and claims the pre-registration reward once per session, but only once
    /// login has succeeded (UserService.IsAuthenticated) AND the tutorial is done
    /// (TutorialSubState.Done). If either condition isn't met yet, nothing is called
    /// and nothing is saved — the next trigger (TutorialTrigger reaching Done this
    /// session, or TryCheckAndClaim() on the next app open) checks again.
    /// See docs/pre_registration_reward.md.
    /// </summary>
    public class PreRegistrationRewardService
    {
        public static PreRegistrationRewardService Instance { get; private set; }

        // Reward composition — mirrors the meditation-pack bundle pattern in
        // ShopManager.BuyMeditationPackCoroutineAsync (box items, not raw fish/tanks).
        // Public so CheatManagerApp's preview cheat can reuse the exact same counts.
        public const int RewardBoxFishTankCount      = 50;
        public const int RewardBoxFishLandscapeCount = 75;

        private bool _checkedThisSession;

        public PreRegistrationRewardService()
        {
            Instance = this;
            EventManager.Instance.On<TutorialSubState>(EventKey.TutorialTrigger, OnTutorialTrigger);
        }

        private void OnTutorialTrigger(TutorialSubState state)
        {
            if (state == TutorialSubState.Done)
                TryCheckAndClaim();
        }

        /// <summary>
        /// Call after login is confirmed (e.g. LoadingSceneManager.LoadTabBarAndNavigateAsync)
        /// and whenever the tutorial reaches Done. Safe to call repeatedly.
        /// </summary>
        public void TryCheckAndClaim()
        {
            if (_checkedThisSession) return;
            if (SaveManager.Get<PreRegistrationRewardSaveData>().claimed) return;

            var user = UserService.Instance;
            if (user == null || !user.IsAuthenticated()) return;
            if (user.TutorialMainState != TutorialMainState.Done) return;

            _checkedThisSession = true;
            _ = RunCheckAsync();
        }

        private async Task RunCheckAsync()
        {
            var resp = await ServerApiCall.Instance.ClaimPreRegistrationReward();
            if (!resp.Success || resp.Data == null)
            {
                // Server unreachable or response could not be parsed — leave local data
                // untouched so the next trigger/app open tries again.
                return;
            }

            if (resp.Data.Success)
            {
                LogManager.Log("[PreRegistrationRewardService] Reward granted — creating items and showing popup.");

                // Grant + save the reward up front, before the popup is even shown, so the
                // items are already in the user's inventory regardless of whether/when they
                // tap Claim (Claim only dismisses the popup and shows the summary popups).
                var boxFishTanks      = ShopManager.Instance?.CreateItems(ShopItemType.BoxFishTank,      RewardBoxFishTankCount)      ?? new List<ShopItemResult>();
                var boxFishLandscapes = ShopManager.Instance?.CreateItems(ShopItemType.BoxFishLandscape, RewardBoxFishLandscapeCount) ?? new List<ShopItemResult>();

                var d = SaveManager.Get<PreRegistrationRewardSaveData>();
                d.claimed = true;
                SaveManager.Save(d);
                SaveManager.Flush();

                // Unlock the FoundingFlow achievement (one-time flag) at grant time, so every eligible
                // pre-registered user gets it regardless of whether/when they tap Claim in the popup.
                AchievementManager.Instance?.SetReward(AchievementType.FoundingFlow, 1);

                PopupManager.Instance?.ShowPreRegistrationReward(boxFishTanks, boxFishLandscapes, "pre_registration_eligible");
            }
            else
            {
                // Server says there's nothing to grant (already claimed on a previous
                // call/device, or ineligible). Mark claimed locally so we stop asking.
                LogManager.Log("[PreRegistrationRewardService] Nothing to grant — marking claimed locally.");
                var d = SaveManager.Get<PreRegistrationRewardSaveData>();
                d.claimed = true;
                SaveManager.Save(d);
            }
        }
    }
}
