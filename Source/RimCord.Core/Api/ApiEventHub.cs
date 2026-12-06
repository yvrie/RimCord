using System;
using System.Collections.Generic;

namespace RimCord.API
{
    /// <summary>
    /// One lifecycle notification. Subscriptions are thread safe (copy on write). Raising happens on the main thread only.
    /// A handler that throws is isolated; after repeated failures it is removed. A handler cannot re-trigger its own event.
    /// </summary>
    internal sealed class HandlerList
    {
        private readonly object gate = new object();
        private readonly string name;
        private readonly Action<string> log;
        private Action<ApiContext>[] handlers = new Action<ApiContext>[0];
        private readonly Dictionary<Action<ApiContext>, int> failures = new Dictionary<Action<ApiContext>, int>();
        private bool raising;

        public HandlerList(string name, Action<string> log) { this.name = name; this.log = log; }

        public int Count { get { lock (gate) return handlers.Length; } }

        public bool Add(Action<ApiContext> handler)
        {
            if (handler == null) return false;
            lock (gate)
            {
                if (Array.IndexOf(handlers, handler) >= 0) return false; // no duplicates
                var copy = new Action<ApiContext>[handlers.Length + 1];
                handlers.CopyTo(copy, 0);
                copy[copy.Length - 1] = handler;
                handlers = copy;
                return true;
            }
        }

        public bool Remove(Action<ApiContext> handler)
        {
            if (handler == null) return false;
            lock (gate)
            {
                int i = Array.IndexOf(handlers, handler);
                if (i < 0) return false;
                var copy = new Action<ApiContext>[handlers.Length - 1];
                Array.Copy(handlers, 0, copy, 0, i);
                Array.Copy(handlers, i + 1, copy, i, handlers.Length - i - 1);
                handlers = copy;
                failures.Remove(handler);
                return true;
            }
        }

        public void Raise(ApiContext context)
        {
            Action<ApiContext>[] snapshot;
            lock (gate)
            {
                if (raising) return; // a handler tried to trigger the event it is handling
                if (handlers.Length == 0) return;
                snapshot = handlers;
                raising = true;
            }
            try
            {
                foreach (var h in snapshot) Invoke(h, context);
            }
            finally
            {
                lock (gate) raising = false;
            }
        }

        public void Invoke(Action<ApiContext> handler, ApiContext context)
        {
            try
            {
                handler(context);
            }
            catch (Exception ex)
            {
                int n;
                lock (gate)
                {
                    failures.TryGetValue(handler, out n);
                    failures[handler] = ++n;
                }
                log?.Invoke("Handler for " + name + " threw " + ex.GetType().Name + ": " + ex.Message
                    + (n >= ApiLimits.HandlerFailureLimit ? " (removed after repeated errors)" : ""));
                if (n >= ApiLimits.HandlerFailureLimit) Remove(handler);
            }
        }
    }

    internal sealed class ApiEventHub
    {
        public ApiEventHub(Action<string> log)
        {
            Initialized = new HandlerList("Initialized", log);
            PresenceUpdated = new HandlerList("PresenceUpdated", log);
            ColonyLoaded = new HandlerList("ColonyLoaded", log);
            ColonyUnloaded = new HandlerList("ColonyUnloaded", log);
            SettingsChanged = new HandlerList("SettingsChanged", log);
            ConnectionChanged = new HandlerList("ConnectionChanged", log);
        }

        public HandlerList Initialized { get; }
        public HandlerList PresenceUpdated { get; }
        public HandlerList ColonyLoaded { get; }
        public HandlerList ColonyUnloaded { get; }
        public HandlerList SettingsChanged { get; }
        public HandlerList ConnectionChanged { get; }

        private volatile ApiContext initializedWith;

        public void RaiseInitialized(ApiContext context)
        {
            if (initializedWith != null) return;
            initializedWith = context;
            Initialized.Raise(context);
        }

        public bool AddInitialized(Action<ApiContext> handler)
        {
            bool added = Initialized.Add(handler);
            var done = initializedWith;
            if (added && done != null) Initialized.Invoke(handler, done);
            return added;
        }
    }
}
