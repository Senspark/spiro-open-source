using System.Collections.Generic;

namespace Spiro.Shared
{
    /// <summary>
    /// Lightweight attribution sink passed to Ads/IAP components without depending on external wrapper packages.
    /// </summary>
    public interface IAnalyticsSink
    {
        bool IsEnabled { get; }
        void LogEvent(string eventName, Dictionary<string, object> parameters = null);
        void LogAdRevenue(string networkName, string adUnitId, string adFormat, string placement, double revenue, string currency = "USD");
    }

    public sealed class NullAnalyticsSink : IAnalyticsSink
    {
        public static readonly NullAnalyticsSink Instance = new NullAnalyticsSink();

        private NullAnalyticsSink() { }

        public bool IsEnabled => false;

        public void LogEvent(string eventName, Dictionary<string, object> parameters = null) { }

        public void LogAdRevenue(string networkName, string adUnitId, string adFormat, string placement, double revenue, string currency = "USD") { }
    }
}
