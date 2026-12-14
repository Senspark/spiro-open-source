using System.Collections.Generic;
using UnityEngine;

namespace Spiro.Shared
{
    // Unity Editor analytics implementation — logs cleanly to the Unity console.
    public class EditorAnalytics : IGameAnalytics
    {
        private readonly string _deviceId;

        public IAnalyticsSink Attribution => NullAnalyticsSink.Instance;

        public EditorAnalytics()
        {
            _deviceId = SystemInfo.deviceUniqueIdentifier;
            LogManager.Log("[EditorAnalytics] Initialized (console-only in Editor).");
        }

        public void LogScreen(string screenName)
        {
            LogManager.Log($"[EditorAnalytics] Screen App: {screenName}");
        }

        public void LogEvent(AnalyticEvent analyticEventName, Dictionary<string, object> parameters = null)
        {
            LogEvent(analyticEventName.ToEventName(), parameters);
        }

        public void LogEvent(string eventName, Dictionary<string, object> parameters = null)
        {
            LogManager.Log($"[EditorAnalytics] Event: {eventName} (device={_deviceId})");
        }

        public void LogPurchase(string itemId, string itemName, float price = 0f, string currency = "USD", int quantity = 1)
        {
            LogManager.Log($"[EditorAnalytics] Purchase: {itemId} ({itemName}) price={price} {currency} x{quantity}");
        }

        public void TestCrash()
        {
            LogManager.Log("[EditorAnalytics] TestCrash (no-op in editor)");
        }

        public void SetUserProperty(string key, string value)
        {
            LogManager.Log($"[EditorAnalytics] SetUserProperty: {key}={value}");
        }
    }
}
