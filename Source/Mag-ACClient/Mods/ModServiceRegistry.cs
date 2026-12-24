using System;
using System.Collections.Generic;

namespace Mag_ACClient.Mods
{
    internal sealed class ModServiceRegistry
    {
        private readonly object syncLock = new object();
        private readonly Dictionary<Type, (object Owner, object Impl)> services = new Dictionary<Type, (object, object)>();

        public event Action<Type> ServiceChanged;

        public IDisposable Register<TService>(object owner, TService implementation) where TService : class
        {
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));
            if (implementation == null)
                throw new ArgumentNullException(nameof(implementation));

            var serviceType = typeof(TService);
            lock (syncLock)
                services[serviceType] = (owner, implementation);

            RaiseChanged(serviceType);
            return new ActionDisposable(() => Unregister(owner, serviceType, implementation));
        }

        public TService Get<TService>() where TService : class
        {
            TryGet<TService>(out var svc);
            return svc;
        }

        public bool TryGet<TService>(out TService service) where TService : class
        {
            lock (syncLock)
            {
                if (services.TryGetValue(typeof(TService), out var entry) && entry.Impl is TService typed)
                {
                    service = typed;
                    return true;
                }
            }
            service = null;
            return false;
        }

        public void RevokeAll(object owner)
        {
            if (owner == null)
                return;

            List<Type> removed = null;
            lock (syncLock)
            {
                foreach (var kv in services)
                    if (ReferenceEquals(kv.Value.Owner, owner))
                        (removed ??= new List<Type>()).Add(kv.Key);

                if (removed != null)
                    for (var i = 0; i < removed.Count; i++)
                        services.Remove(removed[i]);
            }

            if (removed != null)
                for (var i = 0; i < removed.Count; i++)
                    RaiseChanged(removed[i]);
        }

        public void Clear()
        {
            List<Type> removed;
            lock (syncLock)
            {
                removed = new List<Type>(services.Keys);
                services.Clear();
            }

            for (var i = 0; i < removed.Count; i++)
                RaiseChanged(removed[i]);
        }

        private void Unregister(object owner, Type serviceType, object implementation)
        {
            var removed = false;
            lock (syncLock)
            {
                if (services.TryGetValue(serviceType, out var entry)
                    && ReferenceEquals(entry.Owner, owner)
                    && ReferenceEquals(entry.Impl, implementation))
                {
                    services.Remove(serviceType);
                    removed = true;
                }
            }

            if (removed)
                RaiseChanged(serviceType);
        }

        private void RaiseChanged(Type serviceType)
        {
            var handlers = ServiceChanged;
            if (handlers == null)
                return;

            foreach (var d in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<Type>)d)(serviceType);
                }
                catch
                {
                }
            }
        }
    }

    internal sealed class ScopedModServiceRegistry : IModServiceRegistry
    {
        private readonly ModServiceRegistry root;
        private readonly object owner;
        private readonly Action<IDisposable> track;

        public ScopedModServiceRegistry(ModServiceRegistry root, object owner, Action<IDisposable> track)
        {
            this.root = root;
            this.owner = owner;
            this.track = track;
        }

        public event Action<Type> ServiceChanged
        {
            add
            {
                root.ServiceChanged += value;
                // taken off when the mod unloads, or the mod is called on and its assembly never collected
                track(new ActionDisposable(() => root.ServiceChanged -= value));
            }
            remove => root.ServiceChanged -= value;
        }

        public IDisposable Register<TService>(TService implementation) where TService : class
        {
            var token = root.Register(owner, implementation);
            track(token);
            return token;
        }

        public TService Get<TService>() where TService : class => root.Get<TService>();
        public bool TryGet<TService>(out TService service) where TService : class => root.TryGet(out service);
    }

    internal sealed class ActionDisposable : IDisposable
    {
        private Action onDispose;

        public ActionDisposable(Action onDispose)
        {
            this.onDispose = onDispose;
        }

        public void Dispose()
        {
            var action = System.Threading.Interlocked.Exchange(ref onDispose, null);
            action?.Invoke();
        }
    }
}
