using System.Collections.Generic;
using System.Linq;
using Spiro.Inventory;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Localization;
using Utilities;

public class StreakRewardController : MonoBehaviour
{
    [SerializeField] private RewardPopupController rewardPopup;
    [SerializeField] private Button continueBtn;
    [SerializeField] private TextMeshProUGUI streakLabel;
    [SerializeField] private TextMeshProUGUI reward;
    [SerializeField] private Image[] rewardList;
    [SerializeField] private Image[] creatureList;
    [SerializeField] private RectTransform uiObjectBackground;
    [SerializeField] private FishTankIconConfig fishTankIconConfig;
    [SerializeField] private RectTransform mascot;

    private LocalizedText _streakLabelLocalized;
    private LocalizedText _rewardLocalized;

    private void Awake()
    {
        float ratio = (float)Screen.height / Screen.width;
        float scaleRatio = Mathf.Lerp(0.3f, 0.5f, Mathf.InverseLerp(1.33f, 1.77f, ratio));
        mascot.localScale = new Vector2(scaleRatio, scaleRatio);

        _streakLabelLocalized = streakLabel != null ? streakLabel.GetComponent<LocalizedText>() : null;
        _rewardLocalized = reward != null ? reward.GetComponent<LocalizedText>() : null;
    }

    public void ShowStreakReward()
    {
        SetBannerStatus();

        foreach (var img in rewardList)
            if (img) img.gameObject.SetActive(false);
        foreach (var img in creatureList)
            if (img) img.gameObject.SetActive(false);

        gameObject.SetActive(true);
        if (continueBtn) continueBtn.interactable = true;

        var mgr = MeditationManager.Instance;
        int streak = mgr.streak;
        if (streakLabel)
        {
            if (_streakLabelLocalized != null) _streakLabelLocalized.SetText("streak_day_reward", streak);
            else streakLabel.text = LocalizationService.Format("streak_day_reward", streak);
        }

        var rewardInfo = GetReward(streak);
        if (reward)
        {
            var rewardStr = GetDisplayRewardString(rewardInfo);
            if (_rewardLocalized != null) _rewardLocalized.SetText(rewardStr);
            else reward.text = rewardStr;
        }

        switch (rewardInfo.type)
        {
            case "Fishtank":
            {
                var fishTankData = new List<FishTankCreationData>();
                for (int i = 0; i < rewardInfo.count && i < rewardList.Length; i++)
                {
                    if (rewardList[i])
                    {
                        rewardList[i].gameObject.SetActive(true);
                        rewardList[i].sprite = fishTankIconConfig.GetSprite(rewardInfo.rarity);
                    }
                    fishTankData.Add(new FishTankCreationData { rarity = rewardInfo.rarity });
                }
                string rarityStr = RarityHelper.ToSnakeCase(rewardInfo.rarity);
                FishTankManager.Instance?.CreateFishTankWithRarity(fishTankData.Count, rarityStr);
                Spiro.Shared.RewardAnimationQueue.Enqueue(IconTab.FishTank, fishTankData.Count);
                break;
            }
            case "Fish":
            {
                var listFishSpawn = mgr.cheatFishes.Where(f => f.rarity == rewardInfo.rarity).ToList();
                var randomFishes = GetRandomItems(listFishSpawn, rewardInfo.count);
                var fishData = new List<FishCreationData>();

                for (int i = 0; i < randomFishes.Count && i < rewardList.Length; i++)
                {
                    LoadFishSprite(randomFishes[i].renderer, rewardList[i]);
                    fishData.Add(new FishCreationData
                    {
                        fishTankId = randomFishes[i].id,
                        rarity = rewardInfo.rarity,
                        name = randomFishes[i].name,
                        renderer = randomFishes[i].renderer,
                    });
                }
                foreach (var data in fishData)
                    FishManager.Instance?.CreateFishFromTestData(data);
                Spiro.Shared.RewardAnimationQueue.Enqueue(IconTab.Fish, fishData.Count);
                break;
            }
            case "Landscape":
            {
                var listLandscapeSpawn = mgr.cheatLandscapes.Where(l => l.rarity == rewardInfo.rarity).ToList();
                var randomLandscapes = GetRandomItems(listLandscapeSpawn, rewardInfo.count);
                var landscapeData = new List<LandscapeCreationData>();

                for (int i = 0; i < randomLandscapes.Count && i < rewardList.Length; i++)
                {
                    LoadLandscapeSprite(randomLandscapes[i].name, randomLandscapes[i].rarity, rewardList[i]);
                    if (i < creatureList.Length && randomLandscapes[i].creature != null &&
                        !string.IsNullOrEmpty(randomLandscapes[i].creature.name))
                    {
                        LoadCreatureSprite(randomLandscapes[i].creature.name, creatureList[i]);
                    }

                    landscapeData.Add(new LandscapeCreationData
                    {
                        fishTankId = randomLandscapes[i].id,
                        rarity = rewardInfo.rarity,
                        name = randomLandscapes[i].name,
                        useAnimation = randomLandscapes[i].useAnimation,
                        creature = randomLandscapes[i].creature,
                        pedestalPos = -1,
                    });
                }
                foreach (var data in landscapeData)
                    LandscapeManager.Instance?.CreateLandscapeFromTestData(data);
                Spiro.Shared.RewardAnimationQueue.Enqueue(IconTab.Landscape, landscapeData.Count);
                break;
            }
        }
    }

    private void SetBannerStatus()
    {
        if (!uiObjectBackground) return;
        bool bannerStatus = MeditationManager.Instance.bannerStatus;
        float bannerSize = MeditationManager.Instance.bannerSize;
        // TODO: adjust uiObjectBackground bottom offset
    }

    private void LoadFishSprite(FishRendererData renderer, Image sprite)
    {
        if (!sprite) return;
        var inputData = new FishInputData
        {
            type = renderer.type,
            fin = renderer.fin,
            tail = renderer.tail,
            animation = renderer.animation,
            rarity = renderer.rarity,
        };
        var fishSprite = MeditationLoader.Instance.GetFishSprite(inputData);
        if (fishSprite) sprite.sprite = fishSprite;
        sprite.gameObject.SetActive(true);
    }

    private void LoadLandscapeSprite(string name, Rarity rarity, Image sprite)
    {
        if (!sprite) return;
        int rarityNumber = RarityHelper.GetNumber(rarity);
        var landscapeSprite = MeditationLoader.Instance.GetLandscapeSprite(name, rarityNumber);
        if (landscapeSprite) sprite.sprite = landscapeSprite;
        sprite.gameObject.SetActive(true);
    }

    private void LoadCreatureSprite(string name, Image sprite)
    {
        if (!sprite) return;
        var creatureSprite = MeditationLoader.Instance.GetCreatureSprite(name);
        if (creatureSprite)
        {
            sprite.sprite = creatureSprite;
            sprite.gameObject.SetActive(true);
        }
        else
        {
            sprite.gameObject.SetActive(false);
        }
    }

    // Builds the localized "<count> <rarity> <type>" reward string (e.g. en "2 Common Fish Tanks").
    // Each language owns a per-type template that carries {0}=count, {1}=rarity and a parenthesized
    // plural marker on the noun, so word order (rarity before/after noun) and pluralization are
    // decided per-language in the JSON, not hardcoded here. Rarity is resolved to its own localized
    // token and substituted in. See docs/localization.md (reward_* keys).
    private string GetDisplayRewardString(RewardInfo info)
    {
        string rarityKey = info.rarity switch
        {
            Rarity.Common    => "common",
            Rarity.Rare      => "rare",
            Rarity.SuperRare => "super_rare",
            Rarity.Epic      => "epic",
            Rarity.Legend    => "legend",
            _ => ""
        };

        string typeKey = info.type switch
        {
            "Fishtank"  => "reward_fishtank",
            "Fish"      => "reward_fish",
            "Landscape" => "reward_landscape",
            _ => ""
        };
        if (string.IsNullOrEmpty(typeKey)) return info.count.ToString();

        string rarityString = LocalizationService.Format(rarityKey);
        // Format(key) with no args returns the raw template ("{0} {1} Fish Tank(s)"); resolve its
        // plural marker against the count first, then substitute count + the localized rarity.
        string template = Helpers.Pluralize(LocalizationService.Format(typeKey), info.count);
        return string.Format(template, info.count, rarityString);
    }

    public void OnContinueBtnClicked()
    {
        if (continueBtn) continueBtn.interactable = false;
        VibrationHelper.Vibrate();
        rewardPopup.ShowRewardPopup();
        gameObject.SetActive(false);
    }

    private RewardInfo GetReward(int streak)
    {
        int k = streak / 5;

        int cycleIndex = (k - 1) % 9;
        string type;
        if (cycleIndex == 0) type = "Fishtank";
        else if (cycleIndex % 2 == 1) type = "Fish";
        else type = "Landscape";

        Rarity rarity;
        if (k <= 9) rarity = Rarity.Common;
        else if (k <= 27) rarity = Rarity.Rare;
        else if (k <= 54) rarity = Rarity.SuperRare;
        else if (k <= 72) rarity = Rarity.Epic;
        else rarity = Rarity.Legend;

        int count = 1;
        if (type != "Fishtank")
        {
            if (k <= 9) count = (k + 1) / 2;
            else if (k <= 27)
            {
                int rIndex = k - 9;
                count = Mathf.Min(4, Mathf.CeilToInt(rIndex / 5f) + 1);
            }
            else if (k <= 54)
            {
                int srIndex = k - 27;
                count = Mathf.Min(4, Mathf.CeilToInt(srIndex / 7f));
            }
            else if (k <= 72)
            {
                int eIndex = k - 54;
                count = Mathf.CeilToInt(eIndex / 6f);
            }
            else count = 1;
        }

        return new RewardInfo { type = type, rarity = rarity, count = count };
    }

    private static List<T> GetRandomItems<T>(List<T> list, int count)
    {
        var copy = new List<T>(list);
        var result = new List<T>();
        int n = Mathf.Min(count, copy.Count);

        for (int i = 0; i < n; i++)
        {
            int randIndex = i + Random.Range(0, copy.Count - i);
            (copy[i], copy[randIndex]) = (copy[randIndex], copy[i]);
            result.Add(copy[i]);
        }

        return result;
    }

    private struct RewardInfo
    {
        public string type;
        public Rarity rarity;
        public int count;
    }
}
