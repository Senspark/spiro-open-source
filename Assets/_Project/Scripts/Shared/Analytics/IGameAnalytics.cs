using System.Collections.Generic;

namespace Spiro.Shared
{
    public interface IGameAnalytics
    {
        void LogScreen(string screenName);
        void LogEvent(AnalyticEvent analyticEventName, Dictionary<string, object> parameters = null);

        /// <summary>
        /// Logs an event by its final wire name (already carrying the <c>t_</c> prefix). Only for
        /// event names that can't be a fixed <see cref="AnalyticEvent"/> member — e.g. the
        /// per-minute <c>t_funnel_{n}</c> keys from <c>FunnelTrackingService</c>.
        /// </summary>
        void LogEvent(string eventName, Dictionary<string, object> parameters = null);
        void LogPurchase(string itemId, string itemName, float price = 0f, string currency = "USD", int quantity = 1);
        void TestCrash();

        /// <summary>Sets a Firebase user property (sticks to the user, not to a single event).</summary>
        void SetUserProperty(string key, string value);

        /// <summary>
        /// Attribution leg (e.g. AppsFlyer) for AdsManager ad-revenue reporting.
        /// Returns <see cref="NullAnalyticsSink.Instance"/> when disabled.
        /// </summary>
        IAnalyticsSink Attribution { get; }
    }
}
