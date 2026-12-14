using System.Collections.Generic;
using System.Linq;
using Spiro.Shared;
using Spiro.Shop;
using UnityEngine;
using UnityEngine.UI;

public class FeedingScene : MonoBehaviour
{
    // --- FeedFish2: food-on-path feeding ---
    // On EventKey.FeedFish2 a food pellet is spawned ahead of a fish; whichever feedable fish
    // reaches it "eats" it, which fires the same feed path as tapping (scale-up + countdown)
    // and removes the pellet. Only active while FeedingScene is enabled — same lifetime rule
    // as GrantFeedingSizeStack below.
    [Header("FeedFish2")]
    [Tooltip("Food prefab to Instantiate for each pellet. Set its art and scale on the prefab itself.")]
    [SerializeField] private GameObject foodPrefab;
    [Tooltip("How far ahead of the fish (world units) the pellet is dropped so it swims into it.")]
    [SerializeField] private float foodLookAhead = 0.2f;
    [Tooltip("Distance (world units) at which a fish is counted as reaching / eating the pellet.")]
    [SerializeField] private float foodEatRadius = 0.5f;
    [Tooltip("Uneaten pellets disappear after this many seconds.")]
    [SerializeField] private float foodLifetime = 8.0f;

    [SerializeField] private GameObject palateFoodObject;
    [SerializeField] private Button infoBtn;
    
    
    
    private readonly List<FishFood> _activeFood = new();
    private readonly List<FishBoidManager.FeedableFishInfo> _feedableBuffer = new();

    // Fires when FeedingScene's root is activated by ScenePrefabNavigator (or during preload).
    // Mirrors Decor/RandomFishTank: bootstrap + reset mode + ordered init.
    private void OnEnable()
    {
        FunnelTrackingService.Instance.SetSceneName("feeding_scene");
        GameplaySceneContext.EnterScene();
        GameModeManager.Instance.SetMode(GameModeManager.GameMode.None);
        // The feeding-only gestures (double-tap bubble, hold bubble, tap-a-fish "hello") are opted
        // into here; all other gameplay scenes call EnterScene() with the default (disabled).
        FishBoidManager.Instance?.EnterScene(allowFeedingGestures: true);
        InitOnEnable();

        if (infoBtn != null) infoBtn.onClick.AddListener(OnInfoBtn);

        // Palate food is a premium feeding feature — hide it for players without an active
        // subscription benefit, and keep it in sync if their subscription state changes.
        UpdatePalateFoodVisibility(SubscriptionService.HasBenefit());
        if (SubscriptionService.Instance != null)
        {
            SubscriptionService.Instance.OnSubscriptionChanged += UpdatePalateFoodVisibility;
        }

        EventManager.Instance.On<float>(EventKey.FeedFish2, OnFeedFish2);
        EventManager.Instance.On<float>(EventKey.FeedAllFish2, OnFeedAllFish2);

        // Grow-on-feed size buff: subscribe to the shared feed event so ANY feed (normal food or
        // palate food) grants a size stack, gated on the premium benefit inside OnFishFed. Only
        // wired while FeedingScene is active — matches the food-on-path lifetime rule.
        FishFeeding.OnFed += OnFishFed;
    }

    private void UpdatePalateFoodVisibility(bool hasBenefit)
    {
        if (palateFoodObject != null) palateFoodObject.SetActive(hasBenefit);
    }

    private void OnInfoBtn()
    {
        var go = PopupManager.Instance?.GetOrLoad(PopupManager.Information);
        if (go == null) return;
        go.GetComponent<InformationPopup>()?.Show(InformationType.Feeding);
        PopupManager.Instance?.LogPopupOpen(PopupManager.Information, "feeding_info_button");
    }

    public void InitOnEnable()
    {
        EventManager.Instance.Emit(EventKey.ResetFishToBeginState);

        // Delay init by one frame
        Invoke(nameof(SpawnPedestal), 0f);
        Invoke(nameof(SpawnFish), 0f);
        Invoke(nameof(SpawnLandscape), 0f);
    }

    private void OnDisable()
    {
        if (infoBtn != null) infoBtn.onClick.RemoveListener(OnInfoBtn);

        if (SubscriptionService.Instance != null)
            SubscriptionService.Instance.OnSubscriptionChanged -= UpdatePalateFoodVisibility;

        EventManager.Instance.Off<float>(EventKey.FeedFish2, OnFeedFish2);
        EventManager.Instance.Off<float>(EventKey.FeedAllFish2, OnFeedAllFish2);

        FishFeeding.OnFed -= OnFishFed;
        ClearAllFood();

        if (PedestalManager.Instance != null)
            PedestalManager.Instance.ClearPedestal();

        GameplaySceneContext.ExitScene();
        FishBoidManager.Instance?.LeaveScene();
    }

    // Spawn one pellet ahead of a single random feedable fish (single-tap / hold feed).
    private void OnFeedFish2(float feedingDuration)
    {
        var mgr = FishBoidManager.Instance;
        if (mgr == null) return;

        mgr.GetFeedableFishInfos(_feedableBuffer);
        if (_feedableBuffer.Count == 0) return;

        SpawnFoodAheadOf(_feedableBuffer[Random.Range(0, _feedableBuffer.Count)]);
    }

    // FeedAllFish2 (double-tap, pellet variant): drop one pellet ahead of EVERY feedable fish so
    // each swims into its own food, reusing the same per-frame eat/expire loop as FeedFish2 — no
    // instant-feed / food-icon path. Fish already mid-feed aren't feedable, so they're skipped.
    private void OnFeedAllFish2(float feedingDuration)
    {
        // Feed-all is a premium gesture (mirrors FeedButton's HasPremiumFeed gate on double-tap).
        // Single-pellet FeedFish2 stays available to everyone, so only this handler checks.
        if (!SubscriptionService.Current.AllowPremiumFeed) return;

        var mgr = FishBoidManager.Instance;
        if (mgr == null) return;

        mgr.GetFeedableFishInfos(_feedableBuffer);
        for (int i = 0; i < _feedableBuffer.Count; i++)
        {
            SpawnFoodAheadOf(_feedableBuffer[i]);
        }
    }

    // Drop a pellet just ahead of the given fish (along its heading) and track it for the eat loop.
    private void SpawnFoodAheadOf(FishBoidManager.FeedableFishInfo fish)
    {
        Vector2 heading = fish.velocity.sqrMagnitude > 0.0001f ? fish.velocity.normalized : Vector2.right;
        Vector2 dropPos = fish.position + heading * foodLookAhead;

        var food = DecorSpawnService.SpawnFood(foodPrefab, dropPos);
        if (food)
        {
            // Draw the pellet at the same order-in-layer as the target fish's base body sprite,
            // so the palate food renders at the fish's depth instead of a fixed prefab order.
            var builder = fish.view?.GetFishBuilder();
            if (builder != null) food.SetSortingOrder(builder.GetBaseSortingOrder());
            _activeFood.Add(food);
        }
    }

    // Per-frame: expire old pellets and feed any fish that has reached one.
    private void Update()
    {
        if (_activeFood.Count == 0) return;

        var mgr = FishBoidManager.Instance;
        if (mgr != null) mgr.GetFeedableFishInfos(_feedableBuffer);
        else _feedableBuffer.Clear();

        float eatSqr = foodEatRadius * foodEatRadius;

        for (int i = _activeFood.Count - 1; i >= 0; i--)
        {
            var food = _activeFood[i];
            if (food == null || food.Consumed)
            {
                _activeFood.RemoveAt(i);
                continue;
            }

            if (food.Age >= foodLifetime)
            {
                food.Consume();
                _activeFood.RemoveAt(i);
                continue;
            }

            // Nearest feedable fish within eat radius eats this pellet.
            Vector2 foodPos = food.SimPosition;
            int bestIdx = -1;
            float bestSqr = eatSqr;
            for (int j = 0; j < _feedableBuffer.Count; j++)
            {
                float d = (_feedableBuffer[j].position - foodPos).sqrMagnitude;
                if (d <= bestSqr) { bestSqr = d; bestIdx = j; }
            }

            if (bestIdx >= 0)
            {
                var view = _feedableBuffer[bestIdx].view;
                if (mgr.TryFeedFishView(view, FishConfig.FISH_FEED_TIME))
                {
                    var feeding = view.GetFishFeeding();
                    feeding?.Feed2();
                    food.Consume();
                    _activeFood.RemoveAt(i);
                }
            }
        }
    }

    private void ClearAllFood()
    {
        // Food pellets are parented under the session-persistent WorldLayer, NOT under FeedingScene
        // (see DecorSpawnService.SpawnFood / WorldLayerProvider), so deactivating this scene does not
        // destroy them. Destroy every pellet immediately on scene exit instead of the in-scene fade
        // path (Consume) — that fade both lingers into the menu and relies on a DOTween DelayedCall
        // that can be killed during scene teardown, leaving pellets stranded. This sweep also catches
        // pellets already eaten and mid fade-out (removed from _activeFood but still alive).
        var leftovers = FindObjectsByType<FishFood>(FindObjectsInactive.Include);
        foreach (var food in leftovers)
            if (food != null) Destroy(food.gameObject);

        _activeFood.Clear();
    }
    
    // The grow-on-feed size buff is a premium (subscription) perk. It is NOT tied to the food type:
    // any feed — normal food (Feed) or palate food (Feed2) — grows the fish, as long as the user
    // currently has the subscription benefit. Both feed paths fire FishFeeding.OnFed, so we grant
    // the stack there, gated on the live premium check below (the perk must not fire for non-premium
    // users even though single-pellet feeding is available to everyone).
    private void OnFishFed(FishFeeding fed)
    {
        if (!SubscriptionService.HasBenefit()) return;
        GrantFeedingSizeStack(fed);
    }

    private void GrantFeedingSizeStack(FishFeeding fed)
    {
        if (fed == null) return;

        var fishView = fed.GetComponentInParent<FishViewRenderer>();
        if (!fishView) return;

        var stack = fishView.GetComponent<FishFeedingSizeStack>();
        if (!stack) stack = fishView.gameObject.AddComponent<FishFeedingSizeStack>();
        stack.TryAddStack();
    }

    private void SpawnPedestal()
    {
        var mgr = MeditationManager.Instance;
        var fishTank = mgr.backgroundFishTank;
        if (fishTank == null) return;
        DecorSpawnService.SpawnPedestal(fishTank.rarity, fishTank.pedestalId);
    }

    private void SpawnFish()
    {
        var mgr = MeditationManager.Instance;
        int fishTankId = mgr.backgroundFishTank?.id ?? -1;

        var listFish = mgr.listFishes.FindAll(f => f.fishTankId == fishTankId);
        var requests = listFish.Select(fish => new FishSpawnRequest(
            FishNameHelper.GetFishName(fish.name), mgr.GetFishRendererById(fish.id)));

        DecorSpawnService.SpawnFishes(requests);

        RestoreFeedingBuffs();
    }

    // Re-apply the persisted feeding size buff to the fish just spawned. The buff (with real-time
    // cooldowns) is stored per fish id in FishFeedingBuffStore, so a fish fed earlier keeps its
    // enlarged size when the player returns to FeedingScene. Also prunes buff data for fish the
    // player no longer owns before restoring.
    private void RestoreFeedingBuffs()
    {
        var mgr = FishBoidManager.Instance;
        if (mgr == null) return;

        var owned = MeditationManager.Instance?.listFishes;
        if (owned != null)
        {
            var validIds = new HashSet<int>();
            foreach (var f in owned) validIds.Add(f.id);
            FishFeedingBuffStore.RemoveOrphans(validIds);
        }

        foreach (var view in mgr.GetAllFishViewsFlat())
        {
            var mb = view as MonoBehaviour;
            if (mb == null) continue;
            if (FishFeedingBuffStore.GetActiveCount(view.GetFishId()) <= 0) continue;
            if (mb.GetComponent<FishFeedingSizeStack>() == null)
                mb.gameObject.AddComponent<FishFeedingSizeStack>();
        }
    }

    private void SpawnLandscape()
    {
        var mgr = MeditationManager.Instance;
        int fishTankId = mgr.backgroundFishTank?.id ?? -1;

        var listLandscape = mgr.listLandscapes.FindAll(l => l.fishTankId == fishTankId);
        var requests = listLandscape.Select(item => new LandscapeSpawnRequest(
            item.id, item.name, item.pedestalPos, item.useAnimation, item.creature));
        DecorSpawnService.SpawnLandscapes(requests);
    }

    public void BackToAquarium()
    {
        EventManager.Instance.Emit(EventKey.ExitGame);
        BackgroundAnimation.Instance?.PlayBackground();
    }
}
