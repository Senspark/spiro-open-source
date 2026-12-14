using UnityEngine;
using Spiro.Shared;

namespace Spiro.Cheat
{
    public class PerformanceOverlay : MonoBehaviour
    {
        private float _deltaTime = 0.0f;
        private GUIStyle _style = new GUIStyle();
        private Rect _rect;
        private static bool _isExpanded = true;
        private Texture2D _bgTexture;
        private GUIStyle _bgStyle;

        private void Start()
        {
            int w = Screen.width, h = Screen.height;
            _rect = new Rect(20, 20, w, h * 2 / 100);
            _style.alignment = TextAnchor.UpperLeft;
            _style.fontSize = h * 2 / 100;
            _style.normal.textColor = Color.green;
            
            _bgTexture = new Texture2D(1, 1);
            _bgTexture.SetPixel(0, 0, new Color(0, 0, 0, 0.75f));
            _bgTexture.Apply();
            
            _bgStyle = new GUIStyle();
            _bgStyle.normal.background = _bgTexture;
        }

        private void Update()
        {
            if (!CheatManagerApp.CheatsEnabled) return;
            
            var data = SaveManager.Get<CheatSaveData>();
            if (data == null || !data.showPerformanceStats) return;

            _deltaTime += (Time.unscaledDeltaTime - _deltaTime) * 0.1f;
        }

        private void OnGUI()
        {
            if (!CheatManagerApp.CheatsEnabled) return;

            var data = SaveManager.Get<CheatSaveData>();
            if (data == null || !data.showPerformanceStats) return;

            float msec = _deltaTime * 1000.0f;
            float fps = 1.0f / _deltaTime;

            int mbMemTotal = SystemInfo.systemMemorySize;
            long mbMemUsed = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / (1024 * 1024);
            long mbMemReserved = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() / (1024 * 1024);
            long mbGcUsed = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / (1024 * 1024);
            long mbGcHeap = UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() / (1024 * 1024);

            string deviceModel = SystemInfo.deviceModel;
            string os = SystemInfo.operatingSystem;
            string gpu = SystemInfo.graphicsDeviceName;
            string cpu = SystemInfo.processorType;
            string resolution = $"{Screen.currentResolution.width}x{Screen.currentResolution.height}@{Screen.currentResolution.refreshRateRatio.value:0}Hz";
            
            float battery = SystemInfo.batteryLevel * 100f;
            string batteryStatus = SystemInfo.batteryStatus.ToString();
            
            string appVersion = Application.version;
            string internet = Application.internetReachability.ToString();

            string text = string.Format(
                "FPS: {0:0.0} ({1:0.0} ms)\n" +
                "RAM (App): {2} MB Used / {3} MB Reserved\n" +
                "RAM (GC): {4} MB Used / {5} MB Heap\n" +
                "RAM (Device): {6} MB Total\n" +
                "Device: {7}\n" +
                "OS: {8}\n" +
                "CPU: {9} ({10} cores)\n" +
                "GPU: {11} ({12} MB)\n" +
                "Screen: {13} | DPI: {14}\n" +
                "Battery: {15:0.0}% ({16})\n" +
                "Network: {17}\n" +
                "App Ver: {18} | Unity: {19}",
                fps, msec, 
                mbMemUsed, mbMemReserved, 
                mbGcUsed, mbGcHeap,
                mbMemTotal,
                deviceModel, 
                os, 
                cpu, SystemInfo.processorCount,
                gpu, SystemInfo.graphicsMemorySize,
                resolution, Screen.dpi,
                battery, batteryStatus,
                internet,
                appVersion, Application.unityVersion);

            // Add Toggle Button
            float btnWidth = 100f;
            float btnHeight = 35f;

            GUIStyle btnStyle = new GUIStyle(GUI.skin.button);
            btnStyle.fontSize = 14;

            Rect btnRect = new Rect(_rect.x, _rect.y, btnWidth, btnHeight);
            if (GUI.Button(btnRect, _isExpanded ? "Collapse Info" : "Expand Info", btnStyle))
            {
                _isExpanded = !_isExpanded;
            }

            if (!_isExpanded) return;

            // Draw shadow/outline for readability
            GUIStyle shadowStyle = new GUIStyle(_style);
            shadowStyle.normal.textColor = Color.black;
            
            // Calculate Background Size
            Vector2 size = _style.CalcSize(new GUIContent(text));
            Rect bgRect = new Rect(_rect.x, _rect.y + btnHeight + 10, size.x + 20, size.y + 20);
            GUI.Box(bgRect, GUIContent.none, _bgStyle);
            
            Rect textRect = new Rect(bgRect.x + 10, bgRect.y + 10, size.x, size.y);
            
            Rect shadowRect = new Rect(textRect);
            shadowRect.x += 2;
            shadowRect.y += 2;
            
            GUI.Label(shadowRect, text, shadowStyle);
            GUI.Label(textRect, text, _style);
        }
    }
}
