using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Task extension helpers for safely observing fire-and-forget async UI callbacks without void-returning async handlers.
    /// </summary>
    public static class AsyncTaskExtensions
    {
        /// <summary>
        /// Observes faults on a fire-and-forget <see cref="Task"/> without using a <c>void</c>-returning async method.
        /// Swallows <see cref="OperationCanceledException"/> and routes all other exceptions to
        /// <paramref name="onError"/> (or <see cref="Debug.LogWarning(object)"/> when null).
        /// </summary>
        /// <param name="task">The task to observe.</param>
        /// <param name="operationName">Descriptive operation label used in fallback diagnostics.</param>
        /// <param name="onError">Optional error callback invoked on the captured synchronization context when available.</param>
        public static void SafeFireAndForget(
            this Task task,
            string operationName,
            Action<Exception> onError = null)
        {
            if (task == null) return;

            if (task.IsCompleted)
            {
                if (task.IsFaulted && task.Exception != null)
                {
                    Exception inner = UnwrapException(task.Exception);
                    HandleTaskException(inner, operationName, onError);
                }
                return;
            }

            TaskScheduler scheduler = SynchronizationContext.Current != null
                ? TaskScheduler.FromCurrentSynchronizationContext()
                : TaskScheduler.Default;

            task.ContinueWith(
                completed =>
                {
                    if (completed.IsFaulted && completed.Exception != null)
                    {
                        Exception inner = UnwrapException(completed.Exception);
                        HandleTaskException(inner, operationName, onError);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                scheduler);
        }

        private static Exception UnwrapException(AggregateException aggregate)
        {
            if (aggregate == null) return null;
            AggregateException flat = aggregate.Flatten();
            if (flat.InnerExceptions.Count == 0) return flat;

            for (int i = 0; i < flat.InnerExceptions.Count; i++)
            {
                if (!(flat.InnerExceptions[i] is OperationCanceledException))
                {
                    return flat.InnerExceptions.Count == 1 ? flat.InnerExceptions[0] : flat;
                }
            }

            return flat.InnerExceptions[0];
        }

        private static void HandleTaskException(
            Exception ex,
            string operationName,
            Action<Exception> onError)
        {
            if (ex == null || ex is OperationCanceledException)
            {
                return;
            }

            if (onError != null)
            {
                try
                {
                    onError(ex);
                }
                catch (Exception callbackEx)
                {
                    string op = string.IsNullOrWhiteSpace(operationName) ? "BackgroundTask" : operationName;
                    Debug.LogWarning($"[AsyncTaskExtensions] Error handler for '{op}' threw: {callbackEx.Message}");
                }
                return;
            }

            string label = string.IsNullOrWhiteSpace(operationName) ? "BackgroundTask" : operationName;
            Debug.LogWarning($"[AsyncTaskExtensions] Unhandled exception in '{label}': {ex.Message}");
        }
    }
}
