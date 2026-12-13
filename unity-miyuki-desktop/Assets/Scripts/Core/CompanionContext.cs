using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Desktop;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Lightweight dependency container holding core services and extensible runtime registrations.
    /// </summary>
    public sealed class CompanionContext
    {
        private readonly Dictionary<Type, object> _services = new Dictionary<Type, object>();

        public MiyukiUnityBridge Bridge { get; private set; }
        public IWindowNativeAdapter WindowAdapter { get; private set; }
        public ISystemClock Clock { get; }
        public CompanionEventBus EventBus { get; }
        public IAvatarRuntimeLoader AvatarLoader { get; private set; }
        public ICompanionChatDispatcher ChatDispatcher { get; private set; }

        public CompanionContext(
            ISystemClock clock = null,
            CompanionEventBus eventBus = null,
            MiyukiUnityBridge bridge = null,
            IWindowNativeAdapter windowAdapter = null,
            IAvatarRuntimeLoader avatarLoader = null)
        {
            Clock = clock ?? new SystemClock();
            EventBus = eventBus ?? new CompanionEventBus();

            RegisterService(Clock);
            RegisterService(EventBus);

            if (bridge != null) RegisterService(bridge);
            if (windowAdapter != null) RegisterService(windowAdapter);
            if (avatarLoader != null) RegisterService(avatarLoader);
        }

        /// <summary>
        /// Registers or replaces a service instance by interface or concrete type <typeparamref name="T"/>.
        /// </summary>
        public void RegisterService<T>(T service) where T : class
        {
            if (service == null) throw new ArgumentNullException(nameof(service));

            _services[typeof(T)] = service;

            if (service is MiyukiUnityBridge bridge && (typeof(T) == typeof(MiyukiUnityBridge) || Bridge == null))
            {
                Bridge = bridge;
            }
            if (service is IWindowNativeAdapter adapter && (typeof(T) == typeof(IWindowNativeAdapter) || WindowAdapter == null))
            {
                WindowAdapter = adapter;
            }
            if (service is IAvatarRuntimeLoader loader && (typeof(T) == typeof(IAvatarRuntimeLoader) || AvatarLoader == null))
            {
                AvatarLoader = loader;
            }
            if (service is ICompanionChatDispatcher dispatcher && (typeof(T) == typeof(ICompanionChatDispatcher) || ChatDispatcher == null))
            {
                ChatDispatcher = dispatcher;
                if (typeof(T) != typeof(ICompanionChatDispatcher))
                {
                    _services[typeof(ICompanionChatDispatcher)] = dispatcher;
                }
            }
        }

        /// <summary>
        /// Looks up a previously registered service instance.
        /// </summary>
        public bool TryGetService<T>(out T service) where T : class
        {
            if (_services.TryGetValue(typeof(T), out object raw) && raw is T typed)
            {
                service = typed;
                return true;
            }

            service = null;
            return false;
        }

        /// <summary>
        /// Resolves a required service or throws if it has not been registered.
        /// </summary>
        public T GetService<T>() where T : class
        {
            if (TryGetService(out T service))
            {
                return service;
            }

            throw new InvalidOperationException($"Service of type {typeof(T).FullName} is not registered in CompanionContext.");
        }
    }
}
