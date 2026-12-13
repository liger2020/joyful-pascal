using System;
using UnityEngine.Networking;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Shared best-effort teardown and network cleanup helpers for Desktop runtime modules.
    /// </summary>
    public static class SafeExecution
    {
        /// <summary>
        /// Executes a best-effort cleanup or teardown action while suppressing expected disposal/teardown exceptions.
        /// </summary>
        public static void TryBestEffort(Action action)
        {
            if (action == null) return;
            try
            {
                action();
            }
            catch (Exception)
            {
                // Best-effort teardown/cleanup; callers explicitly opt into silent recovery.
            }
        }

        /// <summary>
        /// Aborts and disposes an in-flight <see cref="UnityWebRequest"/> if non-null, ignoring teardown exceptions.
        /// </summary>
        public static void SafeAbortAndDispose(UnityWebRequest request)
        {
            if (request == null) return;
            try
            {
                request.Abort();
            }
            catch (Exception)
            {
                // Best-effort abort during cancellation/teardown.
            }

            try
            {
                request.Dispose();
            }
            catch (Exception)
            {
                // Best-effort dispose during cancellation/teardown.
            }
        }
    }
}
