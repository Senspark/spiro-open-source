using NUnit.Framework;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>EditMode tests for GameNavigationService.ResolveProfileTarget (Window > General > Test Runner).</summary>
    public class ProfileTargetTests
    {
        [Test]
        public void ResolveProfileTarget_ReturnsNull_WhenTappedUserIsSelf()
        {
            // Act
            var target = GameNavigationService.ResolveProfileTarget("guest_me", "guest_me");

            // Assert
            Assert.IsNull(target);
        }

        [Test]
        public void ResolveProfileTarget_ReturnsGuestName_WhenTappedUserIsSomeoneElse()
        {
            // Act
            var target = GameNavigationService.ResolveProfileTarget("guest_other", "guest_me");

            // Assert
            Assert.AreEqual("guest_other", target);
        }

        [TestCase(null)]
        [TestCase("")]
        public void ResolveProfileTarget_ReturnsGuestName_WhenOwnGuestNameUnknown(string ownGuestName)
        {
            // Act
            var target = GameNavigationService.ResolveProfileTarget("guest_other", ownGuestName);

            // Assert
            Assert.AreEqual("guest_other", target);
        }
    }
}
