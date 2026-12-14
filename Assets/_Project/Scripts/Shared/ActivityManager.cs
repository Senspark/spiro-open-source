using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Spiro.Shared
{
    public enum ActivityType
    {
        Meditation,
        Breathing,
        Sleep
    }

    /// <summary>
    /// Manages which activity is currently selected.
    /// Persists selection across sessions via SaveManager.
    /// </summary>
    public class ActivityManager
    {
        public static ActivityManager Instance { get; private set; }

        public event Action<ActivityType> OnActivityChanged;

        private ActivityType _selectedActivity;

        public ActivityType SelectedActivity
        {
            get => _selectedActivity;
            set
            {
                _selectedActivity = value;
                var d = SaveManager.Get<ActivitySaveData>();
                d.selectedActivity = value;
                SaveManager.Save(d);
                LogManager.Log($"[ActivityManager] SelectedActivity → {value}");
                OnActivityChanged?.Invoke(value);
            }
        }

        public UniTask InitAsync()
        {
            Instance = this;
            _selectedActivity = SaveManager.Get<ActivitySaveData>().selectedActivity;
            return UniTask.CompletedTask;
        }

        /// <summary>Execute the currently selected activity (launch game screen).</summary>
        public void ExecuteSelected()
        {
            LogManager.Log($"[ActivityManager] Executing activity: {_selectedActivity}");
            PopupManager.Instance?.ShowChooseMode();
        }
    }
}
