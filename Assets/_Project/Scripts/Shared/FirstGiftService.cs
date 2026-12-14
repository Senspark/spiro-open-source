using Cysharp.Threading.Tasks;
using Spiro.Inventory;
using Spiro.Shared.UI;

namespace Spiro.Shared
{
    /// <summary>
    /// Mirrors FirstGiftService.ts — gives new users a welcome bundle on their first login:
    ///   • 1 common fish tank
    ///   • 2 common fish
    ///   • 2 common landscapes
    ///   • 100 diamonds (Token)
    /// Uses FirstGiftSaveData.firstGiftGiven to ensure it runs exactly once per account.
    /// </summary>
    public class FirstGiftService
    {
        private const int FirstGiftDiamonds = 100;

        public static FirstGiftService Instance { get; private set; }

        public FirstGiftService()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
        }

        /// <summary>
        /// Check whether the first gift has already been given.
        /// If not, and the user has no fish tanks, distribute the full welcome bundle.
        /// Cleared on sign-out by SaveManager.DeleteAll() in RestartLoginFlow().
        /// </summary>
        public void TryGiveFirstGift()
        {
            if (SaveManager.Get<FirstGiftSaveData>().firstGiftGiven)
            {
                LogManager.Log("[FirstGiftService] First gift already given – skipping.");
                return;
            }

            if (FishTankManager.Instance != null && FishTankManager.Instance.GetFishTanks().Count == 0)
            {
                LogManager.Log("[FirstGiftService] Giving first gift bundle.");

                // 1 common fish tank
                FishTankManager.Instance.CreateFishTankWithRarity(1, "common");

                // 2 common fish with different names. CreateDistinctFishWithRarity picks distinct names
                // up front and creates each exactly once — no create-then-discard, so the gift ids stay
                // consecutive and MarineCollector isn't over-credited (see FishManager for details).
                FishManager.Instance?.CreateDistinctFishWithRarity(2, "common", 1.0f);

                // 2 common landscapes with different names (same distinct-batch create as the fish above).
                LandscapeManager.Instance?.CreateDistinctLandscapeWithRarity(2, "common");

                // 100 diamonds. The gift lands before Home is on screen, so the fly-out is queued for
                // Home (HomeSceneManager drains RewardAnimationQueue) and the counter is reserved
                // here, before the balance moves: Home then opens on 0, the icons land and it rolls
                // to 100 with a "+100" — instead of opening on 100 with no reward moment at all.
                if (BalancesManager.Instance != null)
                {
                    if (!Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
                    {
                        RewardFlowSequencer.Hold(IconTab.Diamond, BalancesManager.Instance.Token,
                            RewardFlowSequencer.QueuedHoldSeconds);
                        RewardAnimationQueue.Enqueue(IconTab.Diamond, FirstGiftDiamonds);
                    }
                    BalancesManager.Instance.Earn(TokenType.Token, FirstGiftDiamonds, "first_gift");
                }

                LogManager.Log("[FirstGiftService] First gift bundle given: 1 common tank, 2 fish, 2 landscapes, 100 diamonds.");
            }

            var d = SaveManager.Get<FirstGiftSaveData>();
            d.firstGiftGiven = true;
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        /// <summary>
        /// Mark the first gift as already given without distributing items.
        /// Call this after loading an existing user's data from the server so the
        /// welcome bundle is never awarded to a returning user on a new device.
        /// </summary>
        public void MarkGiftGiven()
        {
            var d = SaveManager.Get<FirstGiftSaveData>();
            d.firstGiftGiven = true;
            SaveManager.Save(d);
            SaveManager.Flush();
            LogManager.Log("[FirstGiftService] First gift marked as given (server data loaded – skipping gift).");
        }
    }
}
