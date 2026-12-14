using System;
using System.Collections.Generic;
using System.Linq;
using Spiro.Inventory;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using Utilities;
using UnityEngine.UI;

public class Decor : MonoBehaviour
{
    [SerializeField] private DecorItemController decorItemPanel;
    [SerializeField] private DecorItemCheat decorItemCheat;
    // Now a persistent global service (created by LoadingSceneManager) rather than a
    // scene-embedded Inspector reference.
    private static FishBoidManager fishBoidManager => FishBoidManager.Instance;
    [SerializeField] private TextMeshProUGUI slotLabel;
    [SerializeField] private TextMeshProUGUI titleLabel;
    [SerializeField] private GameObject feedButton;
    [SerializeField] private GameObject manageButton;
    [SerializeField] private GameObject cheatButton;
    [SerializeField] private GameObject backButton;
    [SerializeField] private GameObject cheatScaleFish;

    [SerializeField] private Button nextTankButton;
    [SerializeField] private Button prevTankButton;

    private int curFishTankId;
    private int curLandscapeId;
    private bool isSelectingPedestal = false;

    private LocalizedText _slotLabelLocalized;
    private bool _slotLabelLocalizedResolved;

    private void Awake()
    {
        if (nextTankButton != null) nextTankButton.onClick.AddListener(NextFishTank);
        if (prevTankButton != null) prevTankButton.onClick.AddListener(PreviousFishTank);
    }

    private bool _isActiveScene;

    // Fires when DecorScene's root is activated by ScenePrefabNavigator (or during preload).
    // Replaces SceneController.OnEnable's Decor branch: bootstrap + reset mode + ordered init.
    private void OnEnable()
    {
        if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "DecorScene")
            return;

        _isActiveScene = true;
        FunnelTrackingService.Instance.SetSceneName("decor_scene");

        if (UserService.Instance.TutorialMainState == TutorialMainState.Tutorial1)
        {
            FunnelTrackingService.Instance.SetFeatureName("");
        }
        
        GameplaySceneContext.EnterScene();
        GameModeManager.Instance.SetMode(GameModeManager.GameMode.None);
        FishBoidManager.Instance?.EnterScene();
        InitOnEnable();
    }

    public void InitOnEnable()
    {
        EventManager.Instance.On<UnequipData>(EventKey.Unequip, OnUnequip);
        EventManager.Instance.On<DropInData>(EventKey.DropIn, OnDropIn);
        EventManager.Instance.On<DropInCheatData>(EventKey.DropInCheat, OnDropInCheat);
        EventManager.Instance.On<List<DropInMultipleData>>(EventKey.DropInMultiple, OnDropInMultiple);
        
        EventManager.Instance.On<int>(EventKey.PedestalEquip, OnEquipPedestal);
        EventManager.Instance.On<int>(EventKey.PedestalUnequip, OnUnequipPedestal);

        UpdateSlotLabel();
        UpdateTitleLabel();
        EventManager.Instance.Emit(EventKey.ResetFishToBeginState);
        
        // Delay init by one frame
        Invoke(nameof(SetCheats), 0f);
        Invoke(nameof(SpawnPedestal), 0f);
        Invoke(nameof(SpawnFish), 0f);
        Invoke(nameof(SpawnLandscape), 0f);
        
        PedestalManager.Instance.EnableHandAnimation(false);
        PedestalManager.Instance.EnableUnequipButton(true);
        //feedButton.SetActive(true);
        manageButton.SetActive(true);
        cheatButton.SetActive(true);
        backButton.SetActive(true);

        bool showNav = MeditationManager.Instance.allFishTanks.Count > 1;
        if (nextTankButton != null) nextTankButton.gameObject.SetActive(showNav);
        if (prevTankButton != null) prevTankButton.gameObject.SetActive(showNav);
    }

    private void OnDisable()
    {
        if (!_isActiveScene) return;
        _isActiveScene = false;

        EventManager.Instance.Off<UnequipData>(EventKey.Unequip, OnUnequip);
        EventManager.Instance.Off<DropInData>(EventKey.DropIn, OnDropIn);
        EventManager.Instance.Off<DropInCheatData>(EventKey.DropInCheat, OnDropInCheat);
        EventManager.Instance.Off<List<DropInMultipleData>>(EventKey.DropInMultiple, OnDropInMultiple);

        EventManager.Instance.Off<int>(EventKey.PedestalEquip, OnEquipPedestal);
        EventManager.Instance.Off<int>(EventKey.PedestalUnequip, OnUnequipPedestal);

        if (PedestalManager.Instance != null)
            PedestalManager.Instance.ClearPedestal();

        GameplaySceneContext.ExitScene();
        FishBoidManager.Instance?.LeaveScene();
    }
    
    private void SetCheats()
    {
        cheatButton.gameObject.SetActive(CheatManager.CheatDecor);
        cheatScaleFish.SetActive(CheatManager.IsCheatScaleFish());
    }
    
    private void SpawnPedestal()
    {
        var fishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == MeditationManager.Instance.decorFishTankId);
        if (fishTank == null) return;
        DecorSpawnService.SpawnPedestal(fishTank.rarity, fishTank.pedestalId);
    }

    private void SpawnFish()
    {
        var mgr = MeditationManager.Instance;
        var listFish = mgr.listFishes.FindAll(f => f.fishTankId == mgr.decorFishTankId);

        var requests = listFish.Select(fish => new FishSpawnRequest(
            FishNameHelper.GetFishName(fish.name), mgr.GetFishRendererById(fish.id)));

        DecorSpawnService.SpawnFishes(requests);
    }

    private void SpawnLandscape()
    {
        var mgr = MeditationManager.Instance;
        int decorFishTankId = mgr.decorFishTankId;
        var listLandscape = mgr.listLandscapes.FindAll(l => l.fishTankId == decorFishTankId);

        var requests = listLandscape.Select(item => new LandscapeSpawnRequest(
            item.id, item.name, item.pedestalPos, item.useAnimation, item.creature));
        DecorSpawnService.SpawnLandscapes(requests);

        PedestalManager.Instance.EnableUnequipButton(true);

        int decorLandscapeId = mgr.decorLandscapeId;
        if (decorLandscapeId != -1)
            DropLandscape(decorLandscapeId, decorFishTankId, selectPedestal: true);
    }

    private void OnDropIn(DropInData data)
    {
        int finalFishTankId = data.fishTankId != 0 ? data.fishTankId : MeditationManager.Instance.decorFishTankId;

        if (data.drop == DropType.Fish)
        {
            DropFish(data.id, finalFishTankId, data.onFail);
        }
        else
        {
            DropLandscape(data.id, finalFishTankId, data.onFail);
        }
    }
    
    private void OnDropInMultiple(List<DropInMultipleData> data)
    {
        if (data == null || data.Count <= 0)
            return;

        var firstItem = data[0];

        if (firstItem.drop == DropType.Fish)
        {
            DropFishMultiple(data);
        }
        else
        {
            // Drop landscape multiple
            // No option for drop multiple landscape yet
        }
    }
    
    private void OnDropInCheat(DropInCheatData data)
    {
        if (data.landscapeCheat == null)
        {
            DropFishCheat(data.fishCheat, data.hide, data.fishTankId);
        }
        
        if (data.fishCheat == null)
        {
            DropLandscapeCheat(data.landscapeCheat, data.hide, data.fishTankId);
        }
    }
    
    private void DropFishCheat(FishItemCheat fishCheat, bool hide, int fishTankId)
    {
        var curFish    = MeditationManager.Instance.cheatFishes.Find(fish => fish.name == fishCheat.fishName && fish.rarity == fishCheat.rarity);
        var curFishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == fishTankId);

        if (curFish == null || curFishTank == null)
            return;

        if (curFishTank.curDecorSlot + curFish.weight > curFishTank.decorSlot)
        {
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_fish_tank_is_full");
            return;
        }

        if (hide)
            CloseDecorItemCheat();

        FishName fishName = FishNameHelper.GetFishName(curFish.name);
        FishRendererData renderer  = fishCheat.fishRenderer;

        if (fishBoidManager != null)
        {
            Vector3 spawnPoint = fishBoidManager.GetSpawnPoint();
            fishBoidManager.SpawnFish(fishName, renderer, spawnPoint);
            fishBoidManager.ResetLayerToBeginStateIfNeeded(fishName);
        }

        var fishCreationData = new FishCreationData
        {
            fishTankId = curFishTank.id,
            rarity     = fishCheat.rarity,
            name       = curFish.name,
            renderer   = fishCheat.fishRenderer
        };

        bool created = FishManager.Instance.CreateFishFromTestData(fishCreationData);
        if (!created)
        {
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_inventory_is_full");
            return;
        }

        curFishTank.curDecorSlot += curFish.weight;
        UpdateSlotLabel();
        EventManager.Instance.Emit(EventKey.ShowPopupFull, "drop_in_successfully");
    }

    private void DropLandscapeCheat(LandscapeItemCheat landscapeCheat, bool hide, int fishTankId)
    {
        var curLandscape = MeditationManager.Instance.cheatLandscapes.Find(landscape =>
            landscape.name == landscapeCheat.landscapeName && landscape.rarity == landscapeCheat.rarity);

        var curFishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == fishTankId);

        if (curLandscape == null)
            curLandscape =
                MeditationManager.Instance.cheatLandscapes.Find(landscape => landscape.name == landscapeCheat.landscapeName);

        if (curLandscape == null || curFishTank == null)
            return;

        if (curFishTank.curDecorSlot + curLandscape.weight > curFishTank.decorSlot)
        {
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_fish_tank_is_full");
            return;
        }

        if (PedestalManager.Instance.IsFullPedestal())
        {
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "cannot_equip_more_landscape");
            return;
        }

        string landscapeName = curLandscape.name;
        var currentLandscapes = PedestalManager.Instance.GetCurrentLandscapes();
        int pedestalPos = currentLandscapes.FindIndex(id => id == -1);

        if (pedestalPos == -1)
        {
            LogManager.LogWarning("No available pedestal position found");
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "cannot_equip_more_landscape");
            return;
        }

        var landscapePrefabs = MeditationManager.Instance.GetLandscapeSettings();
        var prefabToUse = landscapePrefabs.Find(prefab => prefab.name == landscapeName);

        if (prefabToUse == null)
        {
            LogManager.LogWarning($"Cannot find prefab named: {landscapeName}");
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "landscape_prefab_not_found");
            return;
        }

        var landscape = UnityEngine.Object.Instantiate(prefabToUse);
        var landscapeTransform = landscape.transform;
        landscapeTransform.SetParent(PedestalManager.Instance.GetPedestalDecorPosition(pedestalPos), false);
        // landscapeTransform.SetSiblingIndex(ZIndexConfig.GetRandomZIndexLandscape());
        landscape.name = curLandscape.name;

        var landscapeAnimation = landscape.GetComponent<LandscapeAnimation>();
        if (landscapeAnimation != null)
        {
            if (curLandscape.useAnimation)
                landscapeAnimation.Play();
            else
                landscapeAnimation.Stop();

            if (curLandscape.creature != null)
                landscapeAnimation.EnableCreatures(curLandscape.creature.name, curLandscape.creature.useAnimation);
        }

        PedestalManager.Instance.SetLandscapePedestalPos(99, pedestalPos);

        var landscapeCreationData = new LandscapeCreationData
        {
            fishTankId = curFishTank.id,
            rarity = landscapeCheat.rarity,
            name = curLandscape.name,
            useAnimation = curLandscape.useAnimation,
            creature = curLandscape.creature,
            pedestalPos = pedestalPos
        };

        bool created = LandscapeManager.Instance.CreateLandscapeFromTestData(landscapeCreationData);
        if (!created)
        {
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_inventory_is_full");
            return;
        }

        curFishTank.curDecorSlot += curLandscape.weight;
        UpdateSlotLabel();

        if (hide)
            CloseDecorItemCheat();

        EventManager.Instance.Emit(EventKey.ShowPopupFull, "drop_in_landscape_successfully");
    }

    private void DropFish(int id, int fishTankId = -1, Action onFail = null)
    {
        var curFish = MeditationManager.Instance.listFishes.Find(fish => fish.id == id);
        var curFishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == fishTankId);

        // Null check
        if (curFish == null || curFishTank == null)
            return;

        // Check slot before adding
        if (curFishTank.curDecorSlot + curFish.weight > curFishTank.decorSlot)
        {
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_fish_tank_is_full");
            return;
        }

        // Persist assignment in underlying managers
        FishManager.Instance?.AddFishTank(curFish.id, curFishTank.id);
        FishTankManager.Instance?.AddFish(curFish.id, curFishTank.id, curFish.weight);

        // Keep in-memory mapped objects in sync for this session.
        // Do NOT touch curFishTank.listFish here — FishTankManager.AddFish already recorded the
        // fish on the persisted tank; adding it again duplicated the id in listFish (and pushed
        // the duplicate to the server).
        curFish.fishTankId = curFishTank.id;
        curFishTank.curDecorSlot += curFish.weight;
        UpdateSlotLabel();
        CloseDecorItemPanel();

        FishName fishName = FishNameHelper.GetFishName(curFish.name);
        var renderer = MeditationManager.Instance.GetFishRendererById(curFish.id);

        if (fishBoidManager != null)
        {
            var spawnPoint = fishBoidManager.GetSpawnPoint();
            fishBoidManager.SpawnFish(fishName, renderer, spawnPoint);
            fishBoidManager.ResetLayerToBeginStateIfNeeded(fishName);
        }

        if (MeditationManager.Instance.bestFishTank != null && curFishTank.id == MeditationManager.Instance.bestFishTank.id)
        {
            MeditationManager.Instance.listFishDecor.Add(new FishDecor
            {
                id = curFish.id,
                name = curFish.name,
                bonusRate = curFish.bonusRate,
            });
            MeditationManager.Instance.curFishTankSlot += curFish.weight;
        }

        // gameCommunication.meditation.SendAddFish(curFish.id, curFishTank.id, curFish.weight);
        EventManager.Instance.Emit(EventKey.ShowPopupFull, "drop_in_successfully");
        Spiro.Notification.NotificationManager.Instance?.ScheduleFeatureEvent("fish_placed");
    }
    
    private void DropFishMultiple(List<DropInMultipleData> data)
    {
        if (data == null || data.Count <= 0)
            return;

        var curFishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == data[0].fishTankId);

        // Null check
        if (curFishTank == null)
            return;

        // Resolve every fish first so the tank is updated in ONE batched call: AddFish saves and
        // pushes to the server on each call, so calling it per fish in this loop would fire N
        // pushes for a single drop-in.
        var listFish = new List<FishInfo>();
        int totalWeight = 0;
        foreach (var item in data)
        {
            var fish = MeditationManager.Instance.listFishes.Find(f => f.id == item.id);
            if (fish == null) continue;
            listFish.Add(fish);
            totalWeight += fish.weight;
        }

        if (listFish.Count == 0)
            return;

        // Backstop: DecorItemController.EmitDropIn already checks capacity before emitting, but
        // AddMultipleFish is all-or-nothing, so bail out here rather than marking the fish as
        // equipped in FishManager for a tank that rejected them.
        if (FishTankManager.Instance != null && !FishTankManager.Instance.CanAddFish(curFishTank.id, totalWeight))
        {
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_fish_tank_is_full");
            return;
        }

        // Persist assignment in underlying managers: one tank update, one fish save.
        FishTankManager.Instance?.AddMultipleFish(
            curFishTank.id,
            listFish.Select(f => new Spiro.Meditation.FishWithWeight { fishId = f.id, decorWeight = f.weight }).ToArray());

        foreach (var fish in listFish)
            FishManager.Instance?.AddFishTank(fish.id, curFishTank.id, save: false);
        FishManager.Instance?.Save();

        foreach (var curFish in listFish)
        {
            // Keep in-memory mapped objects in sync for this session. curFishTank.listFish is not
            // touched — AddMultipleFish already recorded these ids on the persisted tank.
            curFish.fishTankId = curFishTank.id;
            curFishTank.curDecorSlot += curFish.weight;

            FishName fishName = FishNameHelper.GetFishName(curFish.name);
            var renderer = MeditationManager.Instance.GetFishRendererById(curFish.id);

            if (fishBoidManager != null)
            {
                var spawnPoint = fishBoidManager.GetSpawnPoint();
                fishBoidManager.SpawnFish(fishName, renderer, spawnPoint);
            }

            // if (curFishTank.id == meditationManager.bestFishTank.id)
            // {
            //     meditationManager.listFishDecor.Add(new FishDecorData
            //     {
            //         id = curFish.id,
            //         name = curFish.name,
            //         bonusRate = curFish.bonusRate,
            //     });
            //     meditationManager.curFishTankSlot += curFish.weight;
            // }
        }

        UpdateSlotLabel();
        CloseDecorItemPanel();

        // gameCommunication.meditation.SendAddMultipleFish(curFishTank.id, listFish);
        EventManager.Instance.Emit(EventKey.ShowPopupFull, "drop_in_successfully");
    }
    
    private void DropLandscape(int id, int fishTankId = -1, Action onFail = null, bool selectPedestal = true)
    {
        curLandscapeId = id;
        curFishTankId = fishTankId;
        MeditationManager.Instance.decorLandscapeId = id;
        MeditationManager.Instance.UpdateLandscapeDecor();

        if (curLandscapeId == -1)
            return;

        var curLandscape = MeditationManager.Instance.listLandscapes.Find(landscape => landscape.id == id);
        var curFishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == fishTankId);

        if (curLandscape == null || curFishTank == null)
        {
            MeditationManager.Instance.decorLandscapeId = -1;
            return;
        }

        if (curFishTank.curDecorSlot + curLandscape.weight > curFishTank.decorSlot)
        {
            MeditationManager.Instance.decorLandscapeId = -1;
            if(selectPedestal)
            {
                EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_fish_tank_is_full");
            }            
            return;
        }

        if (PedestalManager.Instance.IsFullPedestal())
        {
            MeditationManager.Instance.decorLandscapeId = -1;
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "cannot_equip_more_landscape");
            onFail?.Invoke();
            return;
        }

        isSelectingPedestal = true;

        // Persist slot count in FishTankManager (listLandscape updated later in OnEquipPedestal)
        FishTankManager.Instance?.AddLandscape(curLandscape.id, fishTankId, curLandscape.weight);

        curFishTank.curDecorSlot += curLandscape.weight;
        UpdateSlotLabel();
        CloseDecorItemPanel();

        if (selectPedestal)
        {
            PedestalManager.Instance.EnableHandAnimation(true);
            PedestalManager.Instance.EnableUnequipButton(false);
            //feedButton.SetActive(false);
            manageButton.SetActive(false);
            cheatButton.SetActive(false);
            backButton.SetActive(false);


            if (nextTankButton != null) nextTankButton.gameObject.SetActive(false);
            if (prevTankButton != null) prevTankButton.gameObject.SetActive(false);
        }
    }
    
    private void UpdateTitleLabel()
    {
        if (titleLabel == null) return;
        
        var locText = titleLabel.GetComponent<LocalizedText>();
        if (locText != null) locText.enabled = false;

        var fishTank = FishTankManager.Instance?.GetById(MeditationManager.Instance.decorFishTankId);
        if (fishTank != null)
        {
            var title = !string.IsNullOrEmpty(fishTank.displayName) ? fishTank.displayName : fishTank.name;
            titleLabel.text = Helpers.ToTitleCase(title);
        }
    }

    public void NextFishTank()
    {
        if (isSelectingPedestal) return;

        var tanks = MeditationManager.Instance.allFishTanks;
        if (tanks == null || tanks.Count <= 1) return;
        
        int currentIndex = tanks.FindIndex(t => t.id == MeditationManager.Instance.decorFishTankId);
        if (currentIndex == -1) currentIndex = 0;
        
        int newIndex = (currentIndex + 1) % tanks.Count;
        // Next tank: ocean wave washes left → right; the swap happens mid-wave (see PlayTankTransition).
        PlayTankTransition(1, tanks[newIndex].id);
    }

    public void PreviousFishTank()
    {
        if (isSelectingPedestal) return;

        var tanks = MeditationManager.Instance.allFishTanks;
        if (tanks == null || tanks.Count <= 1) return;
        
        int currentIndex = tanks.FindIndex(t => t.id == MeditationManager.Instance.decorFishTankId);
        if (currentIndex == -1) currentIndex = 0;
        
        int newIndex = (currentIndex - 1 + tanks.Count) % tanks.Count;
        // Previous tank: ocean wave washes right → left.
        PlayTankTransition(-1, tanks[newIndex].id);
    }

    // Plays the ocean-wave reveal transition (if assigned) and swaps the tank while the screen is
    // covered by the frozen snapshot, so the clear/respawn is never seen. Falls back to an immediate
    // swap when no transition is wired up. dir: +1 = Next (wave left → right), -1 = Previous (right → left).
    private void PlayTankTransition(int dir, int newFishTankId)
    {
        // The overlay + component live in the persistent MainScene, not in this runtime-loaded prefab,
        // so resolve it through the singleton rather than a serialized ref.
        var owt = OceanWaveTransition.Instance;
        if (owt == null)
        {
            SwitchFishTank(newFishTankId);   // no transition in scene → swap immediately
            return;
        }
        if (owt.IsPlaying) return;           // ignore taps mid-transition (matches the component)

        // The component fires onSwitchScene(dir) once, while the snapshot still covers the screen —
        // do the actual tank swap there. Clear only previously code-added listeners first (Inspector-
        // wired persistent ones survive) so the callback doesn't stack across switches. The dir arg
        // is ignored: we already captured the resolved target tank id.
        owt.onSwitchScene.RemoveAllListeners();
        owt.onSwitchScene.AddListener(_ => SwitchFishTank(newFishTankId));

        if (dir >= 0) owt.Next();
        else owt.Back();
    }

    private void SwitchFishTank(int newFishTankId)
    {
        VibrationHelper.Vibrate();

        if (fishBoidManager != null) fishBoidManager.ClearAllFish();
        PedestalManager.Instance?.ClearPedestal();
        
        var newTank = MeditationManager.Instance.allFishTanks.Find(t => t.id == newFishTankId);
        if (newTank != null)
        {
            MeditationManager.Instance.decorFishTank = newTank;
            curFishTankId = newFishTankId;
            
            UpdateSlotLabel();
            UpdateTitleLabel();

            BackgroundAnimation.Instance?.PlayBackground();

            SpawnPedestal();
            SpawnFish();
            SpawnLandscape();
        }
    }

    private void UpdateSlotLabel()
    {
        var fishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == MeditationManager.Instance.decorFishTankId);

        if (!_slotLabelLocalizedResolved)
        {
            _slotLabelLocalized = slotLabel != null ? slotLabel.GetComponent<LocalizedText>() : null;
            _slotLabelLocalizedResolved = true;
        }

        int curDecorSlot = fishTank?.curDecorSlot ?? 0;
        int decorSlot = fishTank?.decorSlot ?? 0;

        if (_slotLabelLocalized != null) _slotLabelLocalized.SetText("slot_capacity", curDecorSlot, decorSlot);
        else slotLabel.text = LocalizationService.Format("slot_capacity", curDecorSlot, decorSlot);
    }

    public void BackToAquarium() {
        if (isSelectingPedestal) return;
        SaveDecorLandscape();
        MeditationManager.Instance.isDecor = false;
        MeditationManager.Instance.decorLandscapeId = -1;
        EventManager.Instance.Emit(EventKey.ExitGame);
        BackgroundAnimation.Instance?.PlayBackground();
        EventManager.Instance.Emit(EventKey.HidePopupFull);
    }

    public void CloseDecorItemPanel() {
        VibrationHelper.Vibrate();
        decorItemPanel.gameObject.SetActive(false);
        PedestalManager.Instance.EnableUnequipButton(true);
    }

    public void OpenDecorItemPanel() {
        VibrationHelper.Vibrate();
        decorItemPanel.SetFirstItemId(-1);
        decorItemPanel.gameObject.SetActive(true);
        PedestalManager.Instance.EnableUnequipButton(false);
    }

    public void CloseDecorItemCheat() {
        decorItemCheat.gameObject.SetActive(false);
        // this.pedestalManager.enableUnequipButton(true);
    }

    public void OpenDecorItemCheat() {
        decorItemCheat.gameObject.SetActive(true);
        // this.pedestalManager.enableUnequipButton(false);
    }
    
    private void SaveDecorLandscape() {
        var currentLandscapes = PedestalManager.Instance.GetCurrentLandscapes();
        for (var i = 0; i < currentLandscapes.Count; i++) {
            var id = currentLandscapes[i];
            if (id == -1) {
                continue;
            }

            var landscape = MeditationManager.Instance.listLandscapes.Find(landscape => landscape.id == id);
            if (landscape == null) return;
            landscape.pedestalPos = currentLandscapes.FindIndex(l => l == id);

            if (MeditationManager.Instance.bestFishTank != null && curFishTankId == MeditationManager.Instance.bestFishTank.id) {
                MeditationManager.Instance.UpdateLandscapeDecorPosition(landscape.id, landscape.pedestalPos);
            }
            MeditationManager.Instance.UpdateLandscapePosition(landscape.id, landscape.pedestalPos);

            // this.gameCommunication.meditation.sendUpdateLandscapePos(landscape.id, landscape.pedestalPos);
            LogManager.Log($"save {id} {landscape.pedestalPos}");
        }
    }
    
    private void OnEquipPedestal(int pedestalPos)
    {
        // DevHoang: User finish choosing pedestal position
        PedestalManager.Instance.EnableHandAnimation(false);
        //feedButton.SetActive(true);
        manageButton.SetActive(true);
        cheatButton.SetActive(CheatManager.IsCheatDecor());
        backButton.SetActive(true);

        bool showNav = MeditationManager.Instance.allFishTanks.Count > 1;
        if (nextTankButton != null) nextTankButton.gameObject.SetActive(showNav);
        if (prevTankButton != null) prevTankButton.gameObject.SetActive(showNav);

        MeditationManager.Instance.UpdateLandscapePosition(curLandscapeId, pedestalPos);
        MeditationManager.Instance.UpdateLandscapeDecorPosition(curLandscapeId, pedestalPos);

        var curLandscape = MeditationManager.Instance.listLandscapes.Find(landscape => landscape.id == (int)curLandscapeId);
        var curFishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == (int)curFishTankId);

        if (curLandscape == null || curFishTank == null)
            return;

        isSelectingPedestal = false;
        MeditationManager.Instance.decorLandscapeId = -1;

        // Persist landscape assignment and pedestal slot in underlying managers
        LandscapeManager.Instance?.AddFishTank(curLandscape.id, curFishTank.id, pedestalPos);
        FishTankManager.Instance?.SetLandscapeAtPedestal(curFishTank.id, curLandscape.id, pedestalPos);

        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.DropLandscape, new Dictionary<string, object> { { "count", 1 } });

        curLandscape.fishTankId = curFishTank.id;
        PedestalManager.Instance.SetLandscapePedestalPos(curLandscape.id, pedestalPos);

        // gameCommunication.meditation.SendAddLandscape(
        //     curLandscape.id,
        //     curFishTank.id,
        //     curLandscape.weight,
        //     curLandscape.pedestalPos
        // );

        string landscapeName = curLandscape.name;

        // Find prefab whose name matches landscapeName
        var landscapePrefabs = MeditationManager.Instance.GetLandscapeSettings();
        var prefabToUse = landscapePrefabs.Find(prefab => prefab.name == landscapeName);
        if (prefabToUse == null)
        {
            LogManager.LogWarning($"Cannot find prefab named: {landscapeName}");
            return;
        }

        var trf = PedestalManager.Instance.GetPedestalDecorPosition(pedestalPos);
        var landscape = Instantiate(prefabToUse, trf);
        // landscape.transform.SetParent(PedestalManager.Instance.GetPedestalDecorPosition(pedestalPos), false);
        landscape.name = curLandscape.id.ToString();

        // Handle landscape animation
        var landscapeAnimation = landscape.GetComponent<LandscapeAnimation>();
        if (landscapeAnimation != null)
        {
            if (curLandscape.useAnimation)
                landscapeAnimation.Play();
            else
                landscapeAnimation.Stop();

            // Handle creature if present
            if (curLandscape.creature != null)
                landscapeAnimation.EnableCreatures(curLandscape.creature.name, curLandscape.creature.useAnimation);
        }

        SaveDecorLandscape();

        // DevHoang: User finish choosing pedestal position
        PedestalManager.Instance.EnableUnequipButton(true);
        PedestalManager.Instance.UpdateSortingOrder(pedestalPos);
        Spiro.Notification.NotificationManager.Instance?.ScheduleFeatureEvent("decor_placed");
    }

    private void OnUnequipPedestal(int pedestalPos)
    {
        MeditationManager.Instance.lastSelectedDecorToggle = DropType.Landscape.ToString();
        int currentId = PedestalManager.Instance.GetCurrentLandscapes()[pedestalPos];
        decorItemPanel.SetFirstItemId(currentId);
        decorItemPanel.gameObject.SetActive(true);
        PedestalManager.Instance.EnableUnequipButton(false);
    }
    
    private void OnUnequip(UnequipData payload)
    {
        int finalFishTankId = payload.fishTankId != 0 
            ? payload.fishTankId 
            : MeditationManager.Instance.decorFishTankId;

        if (payload.drop == DropType.Fish)
        {
            UnequipFish(payload.id, finalFishTankId);
        }
        else
        {
            UnequipLandscape(payload.id, finalFishTankId);
        }
    }

    private void UnequipFish(int id, int fishTankId = -1)
    {
        var curFish = MeditationManager.Instance.listFishes.Find(fish => fish.id == id);
        var curFishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == fishTankId);

        if (curFish == null || curFishTank == null) return;

        // Persist removal in underlying managers
        FishManager.Instance?.RemoveFishTank(curFish.id);
        FishTankManager.Instance?.RemoveFish(curFish.id, curFishTank.id, curFish.weight);

        curFishTank.curDecorSlot -= curFish.weight;
        UpdateSlotLabel();

        curFish.fishTankId = -1;
        curFishTank.listFish = curFishTank.listFish.Where(fish => fish != curFish.id).ToList();

        if (MeditationManager.Instance.bestFishTank != null && curFishTank.id == MeditationManager.Instance.bestFishTank.id)
        {
            MeditationManager.Instance.listFishDecor = MeditationManager.Instance.listFishDecor
                .Where(fish => fish.name != curFish.name)
                .ToList();
            MeditationManager.Instance.curFishTankSlot -= curFish.weight;
        }

        FishName fishName = FishNameHelper.GetFishName(curFish.name);
        fishBoidManager.RemoveFish(fishName);

        // gameCommunication.Meditation.SendRemoveFish(curFish.Id, curFishTank.Id, curFish.Weight);
    }

    private void UnequipLandscape(int id, int fishTankId)
    {
        var curLandscape = MeditationManager.Instance.listLandscapes.Find(landscape => landscape.id == id);
        var curFishTank = MeditationManager.Instance.allFishTanks.Find(fishTank => fishTank.id == fishTankId);

        if (curLandscape == null || curFishTank == null) return;

        // Persist removal in underlying managers
        FishTankManager.Instance?.RemoveLandscape(curLandscape.id, curFishTank.id, curLandscape.weight);
        LandscapeManager.Instance?.RemoveFishTank(curLandscape.id);

        curFishTank.curDecorSlot -= curLandscape.weight;
        UpdateSlotLabel();

        MeditationManager.Instance.UpdateLandscapePosition(id, -1);
        MeditationManager.Instance.UpdateLandscapeDecorPosition(id, -1);
        curLandscape.fishTankId = -1;
        PedestalManager.Instance.RemoveLandscapePedestalPos(curLandscape.id);

        // gameCommunication.Meditation.SendRemoveLandscape(curLandscape.Id, curFishTank.Id, curLandscape.Weight);
        SaveDecorLandscape();
    }
}
