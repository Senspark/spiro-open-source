using Newtonsoft.Json;
using NUnit.Framework;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>
    /// EditMode tests for the POST /api/community/dismiss_suggestion response model. Deserialisation
    /// goes through the same Newtonsoft path ServerApiCall.DismissSuggestion uses.
    /// </summary>
    public class DismissSuggestionModelsTests
    {
        [Test]
        public void Response_deserialises_is_dismissed_true()
        {
            const string json = @"{ ""is_dismissed"": true }";

            var result = JsonConvert.DeserializeObject<DismissSuggestionResult>(json);

            Assert.IsTrue(result.IsDismissed);
        }

        [Test]
        public void Response_defaults_is_dismissed_to_false_when_missing()
        {
            var result = JsonConvert.DeserializeObject<DismissSuggestionResult>("{}");

            Assert.IsFalse(result.IsDismissed);
        }
    }
}
