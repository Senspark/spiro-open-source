using System.Collections;
using Spiro.Shared;
using TMPro;
using UnityEngine;

public class TutorialPopup : MonoBehaviour
{
    [SerializeField] private Panel[] tutorialPanels;
    [SerializeField] private RectTransform frame;
    [SerializeField] private TextMeshProUGUI meditateTimeTxt;

    private Panel _currentPanel;

    private void OnEnable()
    {
        EventManager.Instance.On(EventKey.TutorialNext, OnNextStep);
        EventManager.Instance.On(EventKey.TutorialSkip, SkipTutorialV1);

        // Lift the frame above the banner ad via the shared component PopupManager auto-attaches;
        // point it at this popup's specific content frame.
        GetComponent<PopupBannerOffset>()?.SetFrame(frame);

        ShowCurrentPanel();
    }

    private void OnDisable()
    {
        EventManager.Instance.Off(EventKey.TutorialNext, OnNextStep);
        EventManager.Instance.Off(EventKey.TutorialSkip, SkipTutorialV1);
    }

    private void ShowCurrentPanel()
    {
        if (UserService.Instance == null) return;

        if (tutorialPanels != null)
        {
            foreach (var panel in tutorialPanels)
            {
                if (panel != null)
                {
                    panel.gameObject.SetActive(false);
                }
            }
        }
        
        var current = (int)UserService.Instance.TutorialSubState;
        
        if (tutorialPanels != null && current >= 0 && current < tutorialPanels.Length && tutorialPanels[current] != null)
        {
            _currentPanel = tutorialPanels[current];
            _currentPanel.gameObject.SetActive(true);
            _currentPanel.ShowPanel();
            
            if (current == (int)TutorialSubState.ToFishTankSelect)
            {
                StartCoroutine(AlignHoleToTarget(_currentPanel));
            }
        }
        else
        {
            LogManager.Log($"[TutorialPopup] Missing panel at index {current}, auto-completing V1 tutorial.");
            UserService.Instance.TutorialSubState = TutorialSubState.Done;
            PopupManager.Instance.Hide(PopupManager.Tutorial);
        }
    }

    private IEnumerator AlignHoleToTarget(Panel panel)
    {
        TutorialObject targetObj = null;
        
        // Wait up to 10 frames for the inventory to instantiate the item cells
        for (int i = 0; i < 10; i++)
        {
            yield return null;
            var objs = FindObjectsByType<TutorialObject>(FindObjectsInactive.Exclude);
            
            // Sort by sibling index so we reliably pick the first item in the grid
            var sortedObjs = new System.Collections.Generic.List<TutorialObject>(objs);
            sortedObjs.Sort((a, b) => a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex()));

            foreach (var obj in sortedObjs)
            {
                if (obj.TriggerStates != null && System.Array.IndexOf(obj.TriggerStates, TutorialSubState.ToFishTankSelect) >= 0)
                {
                    targetObj = obj;
                    break;
                }
            }
            if (targetObj != null) break;
        }

        if (targetObj != null)
        {
            TutorialObject.SetActiveTarget(targetObj);

            // Force layout rebuild so its position is correct immediately
            var parentRect = targetObj.transform.parent as RectTransform;
            if (parentRect != null)
            {
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(parentRect);
            }
            
            yield return new WaitForEndOfFrame(); // Wait for transforms to settle

            var mask = panel.transform.Find("Mask (1)");
            var content = panel.transform.Find("Content");
            
            if (mask != null && content != null)
            {
                Transform pivot = mask.Find("Pivot");
                Transform hand = content.childCount > 1 ? content.GetChild(1) : null;
                
                if (pivot != null && hand != null)
                {
                    var targetCanvas = targetObj.GetComponentInParent<Canvas>();
                    Camera targetCam = (targetCanvas != null && targetCanvas.renderMode != RenderMode.ScreenSpaceOverlay) ? targetCanvas.worldCamera : null;
                    Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(targetCam, targetObj.transform.position);
                    
                    var maskCanvas = mask.GetComponentInParent<Canvas>();
                    Camera maskCam = (maskCanvas != null && maskCanvas.renderMode != RenderMode.ScreenSpaceOverlay) ? maskCanvas.worldCamera : null;
                    
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(mask as RectTransform, screenPos, maskCam, out Vector2 localPoint))
                    {
                        Vector3 handOffset = hand.localPosition - pivot.localPosition;
                        
                        pivot.localPosition = localPoint;
                        hand.localPosition = (Vector3)localPoint + handOffset;
                        
                        LogManager.Log($"[TutorialPopup] Moved hole to {localPoint} (screen: {screenPos}) to align with {targetObj.name}");
                    }
                }
            }
        }
    }

    public void OnNextStep()
    {
        if (UserService.Instance == null) return;

        UserService.Instance.TutorialSubState++;

        // --- TỐI ƯU 1: Cắt luồng TutorialPopup cho Flow Mới ---
        bool shouldStopEarly = false;
        if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
        {
            var action = Spiro.Tutorial.NewFlow.TutorialSystem.Instance.GetCurrentAction() as Spiro.Tutorial.NewFlow.Actions.Action_InventoryTutorial;
            if (action != null && action.stopAtToHome)
            {
                shouldStopEarly = true;
            }
        }
        else if (Spiro.Shared.NewTutorialManager.CurrentModule >= Spiro.Shared.NewTutorialModule.InventoryTutorial)
        {
            shouldStopEarly = true;
        }

        if (UserService.Instance.TutorialSubState == TutorialSubState.HomePanel2 && shouldStopEarly)
        {
            LogManager.Log("[TutorialPopup] Reached HomePanel2. Stopping early based on flow config.");
            UserService.Instance.TutorialSubState = TutorialSubState.Done;
        }

        if (UserService.Instance.TutorialSubState == TutorialSubState.Done)
        {
            // Terminal step event (Done) — carries only the step.
            TutorialStepAnalytics.RegisterStepDone();
            PopupManager.Instance.Hide(PopupManager.Tutorial);
            
            if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
            {
                bool inMeditateScene = ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene == "MeditateScene";
                Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: !inMeditateScene);
                return;
            }

            // Advance new FTUE flow if it's currently at InventoryTutorial
            if (Spiro.Shared.NewTutorialManager.CurrentModule == Spiro.Shared.NewTutorialModule.InventoryTutorial)
            {
                Spiro.Shared.NewTutorialManager.CurrentModule = Spiro.Shared.NewTutorialModule.LoginOffer;
                Spiro.Shared.NewTutorialManager.ContinueFTUEFlow();
            }
            return;
        }
        ShowCurrentPanel();
        StartCoroutine(SetLastSiblingNextFrame());
    }

    private IEnumerator SetLastSiblingNextFrame()
    {
        yield return null;
        gameObject.transform.SetAsLastSibling();
    }

    private int _cheatTapCount;
    
    public void SkipTutorialV1()
    {
        LogManager.Log("[TutorialPopup] SkipTutorialV1 called.");
        if (UserService.Instance == null) return;

        if (UserService.Instance.TutorialSubState == TutorialSubState.HomePanel1)
        {
            // Skip stage 1 (Tutorial1). Track BEFORE mutating so step_index = the origin substep
            // (HomePanel1). Distinct step_name per stage so the two skip kinds are told apart.
            TutorialStepAnalytics.TrackInteraction("SkipTutorialHomePanel1");
            // Auto place a random decor and fish if skipping the inventory setup
            var tankManager = Spiro.Inventory.FishTankManager.Instance;
            var landscapeManager = Spiro.Inventory.LandscapeManager.Instance;
            var fishManager = Spiro.Inventory.FishManager.Instance;

            if (tankManager != null && landscapeManager != null && fishManager != null)
            {
                var activeTanks = tankManager.GetActiveFishTanks();
                if (activeTanks != null && activeTanks.Count > 0)
                {
                    var tank = activeTanks[0];

                    // Random landscape
                    var unplacedLandscapes = landscapeManager.GetLandscapes().FindAll(l => l.fishTankId == -1);
                    if (unplacedLandscapes.Count > 0)
                    {
                        var randLandscape = unplacedLandscapes[UnityEngine.Random.Range(0, unplacedLandscapes.Count)];
                        
                        // Find empty pedestal
                        int emptyPedestal = -1;
                        if (tank.listLandscape != null)
                        {
                            var emptyIndices = new System.Collections.Generic.List<int>();
                            for (int i = 0; i < tank.listLandscape.Count; i++)
                            {
                                if (tank.listLandscape[i] == -1)
                                    emptyIndices.Add(i);
                            }
                            if (emptyIndices.Count > 0)
                            {
                                emptyPedestal = emptyIndices[UnityEngine.Random.Range(0, emptyIndices.Count)];
                            }
                        }

                        if (emptyPedestal != -1)
                        {
                            landscapeManager.AddFishTank(randLandscape.id, tank.id, emptyPedestal);
                            tankManager.AddLandscape(randLandscape.id, tank.id, randLandscape.weight);
                            tankManager.SetLandscapeAtPedestal(tank.id, randLandscape.id, emptyPedestal);
                        }
                    }

                    // Random fish
                    var unplacedFish = fishManager.GetFishes().FindAll(f => f.fishTankId == -1);
                    if (unplacedFish.Count > 0)
                    {
                        var randFish = unplacedFish[UnityEngine.Random.Range(0, unplacedFish.Count)];
                        fishManager.AddFishTank(randFish.id, tank.id);
                        tankManager.AddFish(randFish.id, tank.id, randFish.weight);
                    }
                }
            }

            // If they are in the New FTUE flow, skip the entire rest of the V1 tutorial
            if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow || Spiro.Shared.NewTutorialManager.CurrentModule >= Spiro.Shared.NewTutorialModule.InventoryTutorial)
            {
                LogManager.Log("[TutorialPopup] New FTUE user skipped inventory. Marking entire V1 tutorial Done.");
                UserService.Instance.TutorialMainState = TutorialMainState.Done;
                UserService.Instance.TutorialSubState = TutorialSubState.Done;
                
                TutorialStepAnalytics.RegisterStepDone();
                PopupManager.Instance.Hide(PopupManager.Tutorial);
                
                EventManager.Instance.Emit(EventKey.TutorialNext); 

                if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
                {
                    bool inMeditateScene = ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene == "MeditateScene";
                    Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: !inMeditateScene);
                }
                else
                {
                    Spiro.Shared.NewTutorialManager.CurrentModule = Spiro.Shared.NewTutorialModule.LoginOffer;
                    Spiro.Shared.NewTutorialManager.ContinueFTUEFlow();
                }
            }
            else
            {
                // Old V1 flow: jump straight to Meditate tutorial (HomePanel2).
                UserService.Instance.TutorialMainState = TutorialMainState.Tutorial2;
                UserService.Instance.TutorialSubState = TutorialSubState.HomePanel2;
                ServerApiCall.Instance?.PushTutorialAsync((int)UserService.Instance.TutorialMainState, (int)UserService.Instance.FusionTutorialMainState);
                ShowCurrentPanel();
            }
        }
        else
        {
            // Skip stage 2 (Tutorial2) — the rest of the tutorial entirely. Track BEFORE mutating so
            // step_index = the origin substep (HomePanel2).
            TutorialStepAnalytics.TrackInteraction("SkipTutorialHomePanel2");

            TutorialStepAnalytics.RegisterStepDone();
            ServerApiCall.Instance?.PushTutorialAsync((int)TutorialMainState.Done, (int)FusionTutorialMainState.Done);
            UserService.Instance.TutorialMainState = TutorialMainState.Done;
            UserService.Instance.TutorialSubState = TutorialSubState.Done;

            // Terminal step event (Done) — must fire AFTER TutorialSubState is set to Done, otherwise
            // RegisterStepDone reads the still-current HomePanel2 and never logs the Done step.
            TutorialStepAnalytics.RegisterStepDone();
            PopupManager.Instance.Hide(PopupManager.Tutorial);
            
            // Also emit an event in case other systems (like HomeScene) are waiting for tutorial completion
            EventManager.Instance.Emit(EventKey.TutorialNext); 

            if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
            {
                bool inMeditateScene = ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene == "MeditateScene";
                Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: !inMeditateScene);
            }
            else if (Spiro.Shared.NewTutorialManager.CurrentModule == Spiro.Shared.NewTutorialModule.InventoryTutorial)
            {
                Spiro.Shared.NewTutorialManager.CurrentModule = Spiro.Shared.NewTutorialModule.LoginOffer;
                Spiro.Shared.NewTutorialManager.ContinueFTUEFlow();
            }
        }
    }
}
