using System;
using System.Collections.Generic;
using System.Linq;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Home
{
    public class AchievementSceneManager : MonoBehaviour
    {
        [SerializeField] private AchievementInfo info;
        [SerializeField] private AchievementConfig config;
        [SerializeField] private ScrollRect personalsScroll;
        [SerializeField] private Transform personals;
        [SerializeField] private AchievementItemCell personalItems;
        [SerializeField] private ScrollRect rewardsScroll;
        [SerializeField] private Transform rewards;
        [SerializeField] private AchievementItemWrapper rewardItems;
        // Forced to NavigateBackInStack on every enable so Back returns to the profile this scene was
        // opened from (own or someone else's) — GoToAchievementScene pushed it on the back stack.
        [SerializeField] private ButtonHandler backButton;

        private List<PersonalBestData> _sortedBests = new();

        // Personal-record types never shown in this scene, for both the current user and a viewed user.
        private static readonly HashSet<AchievementType> HiddenPersonalBests = new()
        {
            AchievementType.StreakRecord,
            AchievementType.StarCoreRecord,
            AchievementType.PlaytimeRecord,
            AchievementType.MeditationRecord,
        };

        /// <summary>Another user's achievements (read-only); null while showing the current user's own.</summary>
        private ViewedAchievements _viewed;

        private bool IsReadOnly => _viewed != null;

        private void Awake()
        {
            EventManager.Instance.On(EventKey.RefreshAchievement, RefreshAchievement);
        }

        private void OnDestroy()
        {
            EventManager.Instance.Off(EventKey.RefreshAchievement, RefreshAchievement);
        }

        private void OnEnable()
        {
            FunnelTrackingService.Instance.SetSceneName("achievement_scene");
            info.gameObject.SetActive(false);
            _viewed = GameNavigationService.Instance?.AchievementSceneViewed;
            if (backButton != null) backButton.SetActionId(ButtonActionId.NavigateBackInStack);
            RefreshAchievement();
        }

        private void OnDisable()
        {
            ResetScroll(personalsScroll);
            ResetScroll(rewardsScroll);
        }

        private static void ResetScroll(ScrollRect scroll)
        {
            if (scroll == null) return;
            scroll.StopMovement();
            scroll.verticalNormalizedPosition   = 1f; // top
            scroll.horizontalNormalizedPosition = 0f; // left
        }

        private void RefreshAchievement()
        {
            RefreshPersonalBests();
            RefreshRewards();
        }

        private void RefreshPersonalBests()
        {
            if (personals == null || personalItems == null) return;
            
            foreach (Transform child in personals)
                Destroy(child.gameObject);
            
            if (config == null) return;
            // Both paths hide records with no all-time best (maxCount == 0): own profile via
            // GetPersonalBestData, another profile by filtering the viewed snapshot the same way.
            var source = IsReadOnly
                ? _viewed.PersonalBests.Where(pb => pb.maxCount > 0).ToList()
                : AchievementManager.Instance?.GetPersonalBestData();
            if (source == null) return;

            _sortedBests = source.Where(pb => !HiddenPersonalBests.Contains(pb.type)).ToList();
            _sortedBests.Sort((a, b) => b.maxCount.CompareTo(a.maxCount)); // rank by all-time record

            foreach (var data in _sortedBests)
            {
                var entry = config.GetPersonalBest(data.type);
                var cell  = Instantiate(personalItems, personals);
                cell.SetData(data, entry?.dataEntry, OpenInfo, IsReadOnly);
            }
        }

        private void RefreshRewards()
        {
            if (rewards == null || rewardItems == null) return;

            foreach (Transform child in rewards)
                Destroy(child.gameObject);

            var allRewards = IsReadOnly
                ? ViewedAchievements.OrderRewardsForDisplay(_viewed.Rewards, r => ViewedAchievements.IsRewardUnlocked(r, config))
                : AchievementManager.Instance?.GetRewardData();
            if (allRewards == null) return;
            int capacity   = rewardItems.GetDataCount();
            int index      = 0;

            while (index < allRewards.Count)
            {
                var chunk = new List<(RewardData data, RewardDataEntry dataEntry, Action<RewardData, RewardDataEntry> openInfo)>();
                for (int i = 0; i < capacity && index < allRewards.Count; i++, index++)
                {
                    var data  = allRewards[index];
                    var entry = config.GetReward(data.type);
                    if (entry?.dataEntry != null)
                        chunk.Add((data, entry.dataEntry, OpenRewardInfo));
                }
                var wrapper = Instantiate(rewardItems, rewards);
                wrapper.SetData(chunk, IsReadOnly);
            }
        }

        private void OpenInfo(PersonalBestData data, PersonalBestDataEntry dataEntry)
        {
            // Activate first, then populate: the description's LocalizedText re-resolves its key in
            // OnEnable, which would wipe the personal-best {0}/{1} token substitution done in SetData.
            // Populating last makes that substitution the final write. See AchievementInfo.SetLocalizedDescFormat.
            info.gameObject.SetActive(true);
            info.SetData(data, dataEntry, IsReadOnly);
        }

        private void OpenRewardInfo(RewardData data, RewardDataEntry dataEntry)
        {
            info.gameObject.SetActive(true);
            info.SetData(data, dataEntry, IsReadOnly);
        }
    }
}