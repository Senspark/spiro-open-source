using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>
    /// EditMode tests for the per-target collapse-and-wait rule (Window > General > Test Runner).
    /// Lives in the predefined Editor assembly so no asmdef is needed; com.unity.test-framework
    /// is already in Packages/manifest.json.
    /// </summary>
    public class FollowRequestCoordinatorTests
    {
        private SynchronizationContext _previousContext;

        // The coordinator's awaits resume on the captured SynchronizationContext. In the editor
        // that is Unity's, which would defer continuations to the next editor tick and make the
        // assertions below racy. Clearing it makes each TaskCompletionSource.SetResult run the
        // continuation inline, so the tests are deterministic and need no yielding.
        [SetUp]
        public void SetUp()
        {
            _previousContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
        }

        [TearDown]
        public void TearDown() => SynchronizationContext.SetSynchronizationContext(_previousContext);

        /// <summary>Fake sender whose requests complete only when the test says so.</summary>
        private sealed class FakeServer
        {
            public readonly List<(string target, FollowAction action)> Sent = new List<(string, FollowAction)>();
            private readonly Queue<TaskCompletionSource<ApiResponse<FollowResult>>> _pending =
                new Queue<TaskCompletionSource<ApiResponse<FollowResult>>>();

            public Task<ApiResponse<FollowResult>> Send(string target, FollowAction action)
            {
                Sent.Add((target, action));
                var tcs = new TaskCompletionSource<ApiResponse<FollowResult>>();
                _pending.Enqueue(tcs);
                return tcs.Task;
            }

            public void CompleteNext(bool success = true)
            {
                var tcs = _pending.Dequeue();
                tcs.SetResult(success
                    ? ApiResponse<FollowResult>.Ok(new FollowResult { IsFollowing = true })
                    : ApiResponse<FollowResult>.Fail(ErrorCodes.ServerError, "boom"));
            }

            public int PendingCount => _pending.Count;
        }

        [Test]
        public void SingleTap_SendsExactlyOneRequest()
        {
            // Arrange
            var server = new FakeServer();
            var sut    = new FollowRequestCoordinator(server.Send);

            // Act
            var task = sut.Request("guest_a", FollowAction.Follow);
            server.CompleteNext();

            // Assert
            Assert.That(server.Sent, Is.EqualTo(new[] { ("guest_a", FollowAction.Follow) }));
            Assert.That(task.Result.Success, Is.True);
            Assert.That(sut.IsInFlight("guest_a"), Is.False);
        }

        [Test]
        public void RapidFollowUnfollow_NeverRunsInParallel_AndSendsOnlyFinalState()
        {
            // Arrange
            var server = new FakeServer();
            var sut    = new FollowRequestCoordinator(server.Send);

            // Act — user taps follow, unfollow, follow, unfollow while the first call is in flight
            var t1 = sut.Request("guest_a", FollowAction.Follow);
            var t2 = sut.Request("guest_a", FollowAction.Unfollow);
            var t3 = sut.Request("guest_a", FollowAction.Follow);
            var t4 = sut.Request("guest_a", FollowAction.Unfollow);

            // Assert — only the first request has gone out so far
            Assert.That(server.PendingCount, Is.EqualTo(1));
            Assert.That(server.Sent.Count, Is.EqualTo(1));

            server.CompleteNext();

            // Exactly one follow-up carrying the final desired state (Unfollow), not three more.
            Assert.That(server.Sent.Count, Is.EqualTo(2));
            Assert.That(server.Sent[1], Is.EqualTo(("guest_a", FollowAction.Unfollow)));
            Assert.That(server.PendingCount, Is.EqualTo(1));

            server.CompleteNext();

            Assert.That(server.Sent.Count, Is.EqualTo(2));
            Assert.That(sut.IsInFlight("guest_a"), Is.False);
            foreach (var t in new[] { t1, t2, t3, t4 })
            {
                Assert.That(t.IsCompleted, Is.True);
                Assert.That(t.Result.Success, Is.True);
            }
        }

        [Test]
        public void RapidTapsEndingOnSameStateAsSent_SendNoFollowUp()
        {
            // Arrange
            var server = new FakeServer();
            var sut    = new FollowRequestCoordinator(server.Send);

            // Act — follow, unfollow, follow: final state equals what is already in flight
            sut.Request("guest_a", FollowAction.Follow);
            sut.Request("guest_a", FollowAction.Unfollow);
            sut.Request("guest_a", FollowAction.Follow);
            server.CompleteNext();

            // Assert
            Assert.That(server.Sent.Count, Is.EqualTo(1));
            Assert.That(sut.IsInFlight("guest_a"), Is.False);
        }

        [Test]
        public void DifferentTargets_RunInParallel()
        {
            // Arrange
            var server = new FakeServer();
            var sut    = new FollowRequestCoordinator(server.Send);

            // Act
            sut.Request("guest_a", FollowAction.Follow);
            sut.Request("guest_b", FollowAction.Follow);

            // Assert — both went out immediately, neither waited on the other
            Assert.That(server.PendingCount, Is.EqualTo(2));
            Assert.That(sut.IsInFlight("guest_a"), Is.True);
            Assert.That(sut.IsInFlight("guest_b"), Is.True);
        }

        [Test]
        public void FailedRequest_StopsChain_AndAllWaitersGetTheFailure()
        {
            // Arrange
            var server = new FakeServer();
            var sut    = new FollowRequestCoordinator(server.Send);

            // Act — a collapsed unfollow is queued behind a follow that then fails
            var t1 = sut.Request("guest_a", FollowAction.Follow);
            var t2 = sut.Request("guest_a", FollowAction.Unfollow);
            server.CompleteNext(success: false);

            // Assert — no follow-up is sent after a failure; both callers see the error to roll back
            Assert.That(server.Sent.Count, Is.EqualTo(1));
            Assert.That(server.PendingCount, Is.EqualTo(0));
            Assert.That(t1.Result.Success, Is.False);
            Assert.That(t2.Result.Success, Is.False);
            Assert.That(t2.Result.Error.Code, Is.EqualTo(ErrorCodes.ServerError));
            Assert.That(sut.IsInFlight("guest_a"), Is.False);
        }

        [Test]
        public void NewRequestAfterChainSettles_StartsFreshChain()
        {
            // Arrange
            var server = new FakeServer();
            var sut    = new FollowRequestCoordinator(server.Send);
            sut.Request("guest_a", FollowAction.Follow);
            server.CompleteNext();

            // Act
            sut.Request("guest_a", FollowAction.Unfollow);

            // Assert
            Assert.That(server.Sent.Count, Is.EqualTo(2));
            Assert.That(server.Sent[1].action, Is.EqualTo(FollowAction.Unfollow));
            Assert.That(sut.IsInFlight("guest_a"), Is.True);
        }
    }
}
