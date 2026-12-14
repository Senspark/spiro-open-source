using System;
using NUnit.Framework;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>EditMode tests for the community back stack (Window > General > Test Runner).</summary>
    public class NavigationStackTests
    {
        [Test]
        public void TryPop_OnEmptyStack_ReturnsFalse()
        {
            // Arrange
            var stack = new NavigationStack();

            // Act
            var popped = stack.TryPop(out _);

            // Assert
            Assert.IsFalse(popped);
            Assert.AreEqual(0, stack.Count);
        }

        [Test]
        public void Push_ThenPop_ReturnsEntriesInLifoOrder()
        {
            // Arrange
            var stack = new NavigationStack();
            stack.Push("ProfileScene", null);
            stack.Push("FollowScene", null);

            // Act
            stack.TryPop(out var first);
            stack.TryPop(out var second);

            // Assert
            Assert.AreEqual("FollowScene", first.SceneName);
            Assert.AreEqual("ProfileScene", second.SceneName);
            Assert.AreEqual(0, stack.Count);
        }

        [Test]
        public void Pop_ReturnsTheRestoreClosurePushedWithTheScene()
        {
            // Arrange
            var stack = new NavigationStack();
            var restored = false;
            stack.Push("ProfileScene", () => restored = true);

            // Act
            stack.TryPop(out var entry);
            entry.RestoreState?.Invoke();

            // Assert
            Assert.IsTrue(restored);
        }

        [Test]
        public void PeekSceneName_ReturnsTopWithoutRemovingIt()
        {
            // Arrange
            var stack = new NavigationStack();
            stack.Push("ProfileScene", null);

            // Act
            var top = stack.PeekSceneName();

            // Assert
            Assert.AreEqual("ProfileScene", top);
            Assert.AreEqual(1, stack.Count);
        }

        [Test]
        public void PeekSceneName_OnEmptyStack_ReturnsNull()
        {
            Assert.IsNull(new NavigationStack().PeekSceneName());
        }

        [Test]
        public void Push_BeyondMaxDepth_DropsTheOldestEntry()
        {
            // Arrange
            var stack = new NavigationStack();
            for (var i = 0; i < NavigationStack.MaxDepth; i++) stack.Push($"Scene{i}", null);

            // Act
            stack.Push("Newest", null);

            // Assert
            Assert.AreEqual(NavigationStack.MaxDepth, stack.Count);
            Assert.AreEqual("Newest", stack.PeekSceneName());
            while (stack.TryPop(out var entry)) Assert.AreNotEqual("Scene0", entry.SceneName);
        }

        [Test]
        public void Push_WithEmptySceneName_Throws()
        {
            var stack = new NavigationStack();
            Assert.Throws<ArgumentException>(() => stack.Push("", null));
            Assert.Throws<ArgumentException>(() => stack.Push(null, null));
        }

        [Test]
        public void Clear_EmptiesTheStack()
        {
            // Arrange
            var stack = new NavigationStack();
            stack.Push("ProfileScene", null);
            stack.Push("FollowScene", null);

            // Act
            stack.Clear();

            // Assert
            Assert.AreEqual(0, stack.Count);
            Assert.IsFalse(stack.TryPop(out _));
        }
    }
}
