using UnityEngine;
using System;
using Spiro.Shared;

namespace Spiro.Tutorial.NewFlow
{
    public class TutorialSystem : MonoBehaviour
    {
        private static TutorialSystem _instance;
        public static TutorialSystem Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("TutorialSystem");
                    _instance = go.AddComponent<TutorialSystem>();
                    DontDestroyOnLoad(go);
                    _instance.ReloadFlow();
                }
                return _instance;
            }
        }

        [Header("Configuration")]
        public string activeFlowId = "QuestionFTUE"; // Default
        public TutorialFlowSO activeFlow;

        public static bool IsUsingNewFlow => Instance != null && !string.IsNullOrEmpty(Instance.activeFlowId) && Instance.activeFlowId != "Off" && Instance.activeFlow != null;

        private const string PREF_SELECTED_FLOW = "TutorialSystem_SelectedFlow";
        private const string PREF_LOCKED_FLOW = "TutorialSystem_LockedFlow"; // Flow frozen for a user who has FTUE progress
        private const string PREF_ASSIGNED_FLOW = "TutorialSystem_AssignedFlow"; // Latest Remote Config flow for a user with no progress yet
        private const string PREF_FLOW_ID = "TutorialSystem_FlowId"; // Used for tracking progress of the current flow
        private const string PREF_STEP_INDEX = "TutorialSystem_StepIndex";
        private const string PREF_PENDING_LOGIN = "TutorialSystem_PendingLogin";

        public static bool IsPendingLogin
        {
            get => PlayerPrefs.GetInt(PREF_PENDING_LOGIN, 0) == 1;
            set
            {
                PlayerPrefs.SetInt(PREF_PENDING_LOGIN, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        private Action _onCurrentModuleComplete;
        private bool _isRunningModule = false;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);
            ReloadFlow();
        }

        public void ReloadFlow()
        {
            string defaultFlow = "QuestionFTUE";

            // Priority: cheat override > flow locked (user has progress) > flow assigned by Remote Config > default.
            activeFlowId = PlayerPrefs.GetString(PREF_SELECTED_FLOW, "");
            if (string.IsNullOrEmpty(activeFlowId))
                activeFlowId = PlayerPrefs.GetString(PREF_LOCKED_FLOW, "");
            if (string.IsNullOrEmpty(activeFlowId))
                activeFlowId = PlayerPrefs.GetString(PREF_ASSIGNED_FLOW, defaultFlow);

            if (activeFlowId == "Off")
            {
                activeFlow = null;
                LogManager.Log("[TutorialSystem] Flow is set to Off.");
                return;
            }

            activeFlow = Resources.Load<TutorialFlowSO>($"TutorialFlows/{activeFlowId}");
            
            if (activeFlow == null)
            {
                Debug.LogWarning($"[TutorialSystem] Không tìm thấy TutorialFlowSO tại Resources/TutorialFlows/{activeFlowId}.asset. Tạm thời tắt New Flow.");
                activeFlowId = "Off";
            }
            else
            {
                Debug.Log($"[TutorialSystem] Đã tự động load flow: {activeFlow.flowId}");
                SyncFlowId();
            }
        }

        // True when Remote Config should (re)decide this user's FTUE flow: no cheat override, not
        // locked, tutorial not finished and NO progress made yet. As soon as the user has any
        // progress, they are locked to the flow they are currently on, so later config changes
        // can never switch or reset them.
        public static bool NeedsRemoteFlowAssignment()
        {
            if (AppConfig.SkipTutorial) return false;
            if (PlayerPrefs.HasKey(PREF_SELECTED_FLOW) || PlayerPrefs.HasKey(PREF_LOCKED_FLOW)) return false;
            if (UserService.Instance != null && UserService.Instance.TutorialMainState == TutorialMainState.Done) return false;

            bool hasProgress = PlayerPrefs.GetInt(PREF_STEP_INDEX, 0) > 0
                               || NewTutorialManager.CurrentModule > NewTutorialModule.None;
            if (hasProgress)
            {
                string current = Instance.activeFlowId;
                if (!string.IsNullOrEmpty(current) && current != "Off")
                {
                    PlayerPrefs.SetString(PREF_LOCKED_FLOW, current);
                    PlayerPrefs.Save();
                    LogManager.Log($"[TutorialSystem] User already mid-FTUE; locked to current flow '{current}'.");
                }
                return false;
            }
            return true;
        }

        // Applies the Remote Config flow id to a user who has made no FTUE progress yet. The flow is
        // only "assigned" (re-evaluated every boot, so a config change v3 -> v4 still moves the user);
        // it becomes locked as soon as the user makes any progress (see NeedsRemoteFlowAssignment).
        // Unknown/"Off" values fall back to QuestionFTUE.
        public void ApplyRemoteFlow(string remoteFlowId)
        {
            if (!NeedsRemoteFlowAssignment()) return;

            // Remote Config uses the version name ("ftue_v3" / "ftue_v4"); the flow asset names
            // ("LegacyFTUE" / "QuestionFTUE") are still accepted too.
            string flow = remoteFlowId?.Trim();
            switch (flow?.ToLowerInvariant())
            {
                case "ftue_v3": flow = "LegacyFTUE"; break;
                case "ftue_v4": flow = "QuestionFTUE"; break;
            }
            if ((flow != "QuestionFTUE" && flow != "LegacyFTUE")
                || Resources.Load<TutorialFlowSO>($"TutorialFlows/{flow}") == null)
            {
                LogManager.LogWarning($"[TutorialSystem] Invalid remote FTUE flow '{remoteFlowId}', using QuestionFTUE.");
                flow = "QuestionFTUE";
            }

            PlayerPrefs.SetString(PREF_ASSIGNED_FLOW, flow);
            PlayerPrefs.Save();
            LogManager.Log($"[TutorialSystem] Remote FTUE flow '{flow}' assigned (not locked until the user makes progress).");
            ReloadFlow();
        }

        private void SyncFlowId()
        {
            if (activeFlow == null) return;
            string savedFlowId = PlayerPrefs.GetString(PREF_FLOW_ID, "");
            if (savedFlowId != activeFlow.flowId)
            {
                // Flow changed or new, reset progress
                PlayerPrefs.SetString(PREF_FLOW_ID, activeFlow.flowId);
                PlayerPrefs.SetInt(PREF_STEP_INDEX, 0);
                PlayerPrefs.DeleteKey(PREF_PENDING_LOGIN);
                PlayerPrefs.Save();
                LogManager.Log($"[TutorialSystem] Flow changed to {activeFlow.flowId}. Resetting progress.");
            }
        }

        public bool HasUnfinishedFlow()
        {
            if (!IsUsingNewFlow) return false;
            if (UserService.Instance != null && UserService.Instance.TutorialMainState == TutorialMainState.Done)
                return false;
            
            int index = GetCurrentStepIndex();
            return index < activeFlow.modules.Count;
        }

        public void ContinueFlow()
        {
            if (!IsUsingNewFlow) return;

            if (_isRunningModule)
            {
                LogManager.Log("[TutorialSystem] A module is already running. Ignoring ContinueFlow.");
                return;
            }

            SyncFlowId(); // Keep it here just in case activeFlow is swapped at runtime

            int index = GetCurrentStepIndex();
            if (index < activeFlow.modules.Count)
            {
                _isRunningModule = true;
                var module = activeFlow.modules[index];
                LogManager.Log($"[TutorialSystem] Executing module: {module.name} (Index: {index})");
                
                _onCurrentModuleComplete = OnModuleCompleted;
                module.Execute(_onCurrentModuleComplete);
            }
            else
            {
                LogManager.Log("[TutorialSystem] Flow is already completed.");
            }
        }

        public void CompleteCurrentModule(bool autoContinue = true)
        {
            _isRunningModule = false;
            if (_onCurrentModuleComplete != null)
            {
                var callback = _onCurrentModuleComplete;
                _onCurrentModuleComplete = null;
                // Thay vì truyền tham số vào callback, ta gán cờ nội bộ
                _autoContinueNext = autoContinue;
                callback.Invoke();
            }
            else 
            {
                LogManager.Log("[TutorialSystem] CompleteCurrentModule called, but no module was waiting. Attempting to advance anyway.");
                _autoContinueNext = autoContinue;
                OnModuleCompleted();
            }
        }

        private bool _autoContinueNext = true;

        public TutorialModuleActionSO GetCurrentAction()
        {
            if (!IsUsingNewFlow) return null;
            int index = GetCurrentStepIndex();
            if (index >= 0 && index < activeFlow.modules.Count)
            {
                return activeFlow.modules[index];
            }
            return null;
        }

        private void OnModuleCompleted()
        {
            int index = GetCurrentStepIndex();
            index++;
            PlayerPrefs.SetInt(PREF_STEP_INDEX, index);
            PlayerPrefs.Save();
            LogManager.Log($"[TutorialSystem] Module completed. Advancing to index: {index}");
            
            if (activeFlow != null && index >= activeFlow.modules.Count)
            {
                MarkTutorialDone();
            }
            else if (_autoContinueNext)
            {
                ContinueFlow();
            }
            else
            {
                LogManager.Log($"[TutorialSystem] AutoContinue is false. Waiting for external trigger to continue flow.");
            }
        }

        public void MarkTutorialDone()
        {
            LogManager.Log("[TutorialSystem] All modules completed. Marking tutorial as Done.");
            if (UserService.Instance != null)
            {
                UserService.Instance.TutorialMainState = TutorialMainState.Done;
            }
            var tutorialData = SaveManager.Get<TutorialSaveData>();
            if (tutorialData != null)
            {
                tutorialData.mainState = TutorialMainState.Done;
                SaveManager.Save(tutorialData);
                SaveManager.Flush();
            }
            NewTutorialManager.MarkFlowCompleted();
            PlayerPrefs.SetInt("TutorialV2_Completed", 1);
            PlayerPrefs.Save();
        }

        public static void ResetTutorialProgress()
        {
            PlayerPrefs.DeleteKey(PREF_STEP_INDEX);
            PlayerPrefs.DeleteKey(PREF_PENDING_LOGIN);
            PlayerPrefs.DeleteKey(PREF_LOCKED_FLOW); // new account gets a fresh Remote Config assignment
            PlayerPrefs.DeleteKey(PREF_ASSIGNED_FLOW);
            PlayerPrefs.Save();
            if (_instance != null)
            {
                _instance._isRunningModule = false;
                _instance._onCurrentModuleComplete = null;
                // Re-assign from the already-fetched Remote Config value (no waiting).
                if (RemoteConfigService.Instance != null)
                    _instance.ApplyRemoteFlow(RemoteConfigService.Instance.GetFtueFlowId());
            }
            LogManager.Log("[TutorialSystem] ResetTutorialProgress – Tutorial progress reset.");
        }

        private int GetCurrentStepIndex()
        {
            return PlayerPrefs.GetInt(PREF_STEP_INDEX, 0);
        }
    }
}
