using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Spiro.Cheat
{
    /// <summary>
    /// Hidden, DontDestroyOnLoad MonoBehaviour that just keeps TesterHelper.SyncTickAsync() ticking
    /// on an interval — Unity needs a live component for anything time-based, TesterHelper itself
    /// stays a plain static class. Created once by TesterHelper.EnsureRunner() and reused; StartLoop()
    /// is idempotent (a no-op if already running) so both a fresh StartTestingAsync() and a
    /// boot-time ResumeIfActive() can call it without spawning a second loop.
    /// </summary>
    internal class TesterHelperRunner : MonoBehaviour
    {
        private CancellationTokenSource _cts;

        internal void StartLoop()
        {
            if (_cts != null) return; // already running
            _cts = new CancellationTokenSource();
            RunLoopAsync(_cts.Token).Forget();
        }

        internal void StopLoop()
        {
            _cts?.Cancel();
            _cts = null;
        }

        private async UniTaskVoid RunLoopAsync(CancellationToken token)
        {
            // First tick fires immediately (this is what pushes "all current data" right after
            // StartTestingAsync()); every tick after that waits SyncInterval seconds.
            try
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        await TesterHelper.SyncTickAsync();
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                    }

                    await UniTask.Delay(TimeSpan.FromSeconds(TesterHelper.SyncInterval), cancellationToken: token);
                }
            }
            catch (OperationCanceledException)
            {
                // StopLoop() was called — expected, not an error.
            }
        }

        private void OnDestroy() => StopLoop();
    }
}
