using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Lightweight typed publish/subscribe event bus with iteration-safe snapshots
    /// and per-subscriber exception isolation.
    /// </summary>
    public sealed class CompanionEventBus
    {
        private readonly object _gate = new object();
        private readonly Dictionary<Type, List<Delegate>> _subscribers = new Dictionary<Type, List<Delegate>>();
        private readonly Action<Exception> _errorHandler;

        public CompanionEventBus(Action<Exception> errorHandler = null)
        {
            _errorHandler = errorHandler;
        }

        /// <summary>
        /// Registers a handler for events of type <typeparamref name="T"/>.
        /// </summary>
        public void Subscribe<T>(Action<T> handler)
        {
            if (handler == null) return;

            lock (_gate)
            {
                Type key = typeof(T);
                if (!_subscribers.TryGetValue(key, out List<Delegate> list))
                {
                    list = new List<Delegate>();
                    _subscribers[key] = list;
                }

                if (!list.Contains(handler))
                {
                    list.Add(handler);
                }
            }
        }

        /// <summary>
        /// Unregisters a previously subscribed handler for type <typeparamref name="T"/>.
        /// </summary>
        public void Unsubscribe<T>(Action<T> handler)
        {
            if (handler == null) return;

            lock (_gate)
            {
                Type key = typeof(T);
                if (!_subscribers.TryGetValue(key, out List<Delegate> list)) return;

                list.Remove(handler);
                if (list.Count == 0)
                {
                    _subscribers.Remove(key);
                }
            }
        }

        /// <summary>
        /// Publishes <paramref name="evt"/> to a snapshot of subscribers, isolating any exceptions.
        /// </summary>
        public void Publish<T>(T evt)
        {
            Delegate[] snapshot;
            lock (_gate)
            {
                if (!_subscribers.TryGetValue(typeof(T), out List<Delegate> list) || list.Count == 0)
                {
                    return;
                }

                snapshot = list.ToArray();
            }

            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i] is not Action<T> handler) continue;

                try
                {
                    handler(evt);
                }
                catch (Exception ex)
                {
                    if (_errorHandler != null)
                    {
                        _errorHandler(ex);
                    }
                    else
                    {
                        Debug.LogWarning($"[CompanionEventBus] Subscriber error handling {typeof(T).Name}: {ex.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// Removes all subscribers across all event types.
        /// </summary>
        public void Clear()
        {
            lock (_gate)
            {
                _subscribers.Clear();
            }
        }
    }
}
