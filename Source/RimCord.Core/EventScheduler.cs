using System;
using System.Collections.Generic;

namespace RimCord.Core
{
    public enum EventState { Pending, Eligible, Submitted, Active, Interrupted, Resolved, Expired }

    public enum EventLifetime { OneShot, Ongoing }

    public static class EventPriority
    {
        public const int ColonyDestroyed = 100;
        public const int Raid = 90;
        public const int Emergency = 80;     // urgent: fire, infestation, manhunters, containment breach, prison break
        public const int Severe = -15;       // offsets for lasting emergencies: starvation, disease, serious injuries (65)
        public const int Chronic = -25;      // slow ones: food shortage, cold, heat, power (55); a death (70) still interrupts them
        public const int Death = 70;
        public const int MentalBreak = 85;   // a colonist running amok beats every emergency except a raid
        public const int Arrival = 50;     // birth, recruitment, joiners
        public const int Quest = 40;       // quests, traders, visitors
        public const int Condition = 30;   // environmental conditions
        public const int Activity = 10;
    }

    public sealed class EventSpec
    {
        public string Key;              // dedupe/coalesce key, e.g. "raid:map12"
        public string Category;         // EventCategory id, used for templates, toggles and priority overrides
        public int Priority;
        public EventLifetime Lifetime;
        public string Title;            // display text (may contain names)
        public string Detail;
        public string GenericTitle;     // name-free text used when privacy hides names
        public bool MayContainNames = true;
        public string ImageKey;         // asset registry id, optional
        public double MinVisibleSeconds = 15;
        public double MaxAgeSeconds = 180;
    }

    public sealed class PresenceEvent
    {
        internal PresenceEvent(EventSpec spec, double now, long seq)
        {
            Key = spec.Key;
            Category = spec.Category;
            Lifetime = spec.Lifetime;
            CreatedAt = now;
            Seq = seq;
            Apply(spec, now);
        }

        public string Key { get; }
        public string Category { get; }
        public EventLifetime Lifetime { get; }
        public int Priority { get; private set; }
        public string Title { get; private set; }
        public string Detail { get; private set; }
        public string GenericTitle { get; private set; }
        public bool MayContainNames { get; private set; }
        public string ImageKey { get; private set; }
        public double MinVisibleSeconds { get; private set; }
        public double MaxAgeSeconds { get; private set; }
        public EventState State { get; internal set; }
        public double CreatedAt { get; }
        public double UpdatedAt { get; private set; }
        public double? SubmittedAt { get; internal set; }
        public double? ActiveSince { get; internal set; }
        public int Count { get; private set; } = 1;
        internal long Seq { get; set; }
        internal double ShownBefore { get; set; }
        internal bool ResolveRequested { get; set; }
        internal double EndedAt { get; set; }

        public double ShownSeconds(double now) => ShownBefore + (ActiveSince.HasValue ? Math.Max(0, now - ActiveSince.Value) : 0);
        public bool MinimumMet(double now) => ShownSeconds(now) >= MinVisibleSeconds;
        public bool IsTerminal => State == EventState.Resolved || State == EventState.Expired;

        internal void Apply(EventSpec spec, double now)
        {
            Priority = spec.Priority;
            Title = spec.Title;
            Detail = spec.Detail;
            GenericTitle = spec.GenericTitle;
            MayContainNames = spec.MayContainNames;
            ImageKey = spec.ImageKey;
            MinVisibleSeconds = Math.Max(0, spec.MinVisibleSeconds);
            MaxAgeSeconds = Math.Max(MinVisibleSeconds, spec.MaxAgeSeconds);
            UpdatedAt = now;
        }

        internal void Coalesce(EventSpec spec, double now)
        {
            if (Lifetime == EventLifetime.OneShot) Count++; // ongoing events are re-observed every audit
            Apply(spec, now);
        }
    }

    public sealed class EventScheduler
    {
        private readonly IClock clock;
        private readonly int capacity;
        private readonly List<PresenceEvent> events = new List<PresenceEvent>();
        private readonly List<PresenceEvent> recent = new List<PresenceEvent>();
        private const int RecentCapacity = 16;
        private long seq;

        public EventScheduler(IClock clock, int capacity = 32)
        {
            this.clock = clock;
            this.capacity = Math.Max(2, capacity);
        }

        public double DuplicateWindowSeconds { get; set; } = 10;

        public PresenceEvent Current { get; private set; }
        public IReadOnlyList<PresenceEvent> Events => events;
        public IReadOnlyList<PresenceEvent> Recent => recent;

        public int PendingCount
        {
            get
            {
                int n = 0;
                foreach (var e in events) if (e != Current) n++;
                return n;
            }
        }

        public PresenceEvent Find(string key)
        {
            foreach (var e in events) if (e.Key == key) return e;
            return null;
        }

        public PresenceEvent Post(EventSpec spec)
        {
            if (spec == null || string.IsNullOrEmpty(spec.Key)) return null;
            double now = clock.Now;

            var existing = Find(spec.Key);
            if (existing != null)
            {
                existing.Coalesce(spec, now);
                existing.ResolveRequested = false;
                return existing;
            }

            if (spec.Lifetime == EventLifetime.OneShot)
            {
                foreach (var r in recent)
                    if (r.Key == spec.Key && now - r.EndedAt < DuplicateWindowSeconds) return null;
            }

            if (events.Count >= capacity && !EvictFor(spec.Priority)) return null;

            var e = new PresenceEvent(spec, now, ++seq) { State = EventState.Pending };
            events.Add(e);
            return e;
        }

        public void Resolve(string key)
        {
            var e = Find(key);
            if (e != null) e.ResolveRequested = true;
        }

        public void ResolveMissing(string keyPrefix, ICollection<string> stillActive)
        {
            foreach (var e in events)
                if (e.Lifetime == EventLifetime.Ongoing && e.Key.StartsWith(keyPrefix, StringComparison.Ordinal) && !stillActive.Contains(e.Key))
                    e.ResolveRequested = true;
        }

        public int RemoveByPrefix(string keyPrefix)
        {
            int n = 0;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                if (!events[i].Key.StartsWith(keyPrefix, StringComparison.Ordinal)) continue;
                Finish(i, EventState.Expired, clock.Now);
                n++;
            }
            return n;
        }

        public void Reset()
        {
            events.Clear();
            recent.Clear();
            Current = null;
        }

        public void MarkSubmitted(PresenceEvent e)
        {
            if (e == null || e.IsTerminal) return;
            if (e.State != EventState.Active)
            {
                e.State = EventState.Submitted;
                e.SubmittedAt = clock.Now;
            }
        }

        public void MarkAcknowledged(PresenceEvent e)
        {
            if (e == null || e.IsTerminal || e != Current) return;
            if (e.State == EventState.Submitted || e.State == EventState.Eligible)
            {
                e.State = EventState.Active;
                e.ActiveSince = clock.Now;
            }
        }

        public PresenceEvent Update()
        {
            double now = clock.Now;

            for (int i = events.Count - 1; i >= 0; i--)
            {
                var e = events[i];
                if (e.State == EventState.Pending) e.State = EventState.Eligible;

                bool isCurrent = e == Current;
                if (e.State == EventState.Active)
                {
                    if (e.MinimumMet(now) && (e.Lifetime == EventLifetime.OneShot || e.ResolveRequested))
                    {
                        Finish(i, EventState.Resolved, now);
                        continue;
                    }
                }
                else if (e.ResolveRequested
                    && !(isCurrent && e.State == EventState.Submitted && now - (e.SubmittedAt ?? now) < e.MaxAgeSeconds))
                {
                    // Ended before it was displayed. A submitted current event waits (bounded) for Discord's ack
                    // so short-lived events still get their minimum display time.
                    Finish(i, EventState.Resolved, now);
                    continue;
                }

                // Age limit applies until Discord has acknowledged the event; ongoing events end via Resolve.
                if (e.Lifetime == EventLifetime.OneShot && e.State != EventState.Active && now - e.CreatedAt > e.MaxAgeSeconds)
                {
                    Finish(i, EventState.Expired, now);
                }
            }

            if (Current != null && !events.Contains(Current)) Current = null;

            PresenceEvent best = null;
            foreach (var e in events)
            {
                if (e == Current) continue;
                if (best == null || e.Priority > best.Priority || (e.Priority == best.Priority && e.Seq < best.Seq)) best = e;
            }

            if (best == null) return Current;
            if (Current == null)
            {
                Select(best);
                return Current;
            }

            bool currentSettled = Current.State == EventState.Active && Current.MinimumMet(now);
            bool interrupt = best.Priority > Current.Priority
                || (currentSettled && Current.Lifetime == EventLifetime.Ongoing && best.Priority >= Current.Priority);
            if (interrupt)
            {
                Interrupt(Current, now);
                Select(best);
            }
            return Current;
        }

        private void Select(PresenceEvent e)
        {
            Current = e;
            if (e.State == EventState.Interrupted) e.State = EventState.Eligible;
        }

        private void Interrupt(PresenceEvent e, double now)
        {
            if (e.ActiveSince.HasValue)
            {
                e.ShownBefore += Math.Max(0, now - e.ActiveSince.Value);
                e.ActiveSince = null;
            }
            if (e.Lifetime == EventLifetime.OneShot && e.ShownBefore >= e.MinVisibleSeconds)
            {
                int i = events.IndexOf(e);
                if (i >= 0) Finish(i, EventState.Resolved, now);
                return;
            }
            e.State = EventState.Interrupted;
            e.Seq = ++seq; // rotate behind events of equal priority
        }

        private void Finish(int index, EventState state, double now)
        {
            var e = events[index];
            if (e.ActiveSince.HasValue)
            {
                e.ShownBefore += Math.Max(0, now - e.ActiveSince.Value);
                e.ActiveSince = null;
            }
            e.State = state;
            e.EndedAt = now;
            events.RemoveAt(index);
            if (Current == e) Current = null;
            recent.Add(e);
            if (recent.Count > RecentCapacity) recent.RemoveAt(0);
        }

        private bool EvictFor(int incomingPriority)
        {
            int victim = -1;
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (e == Current) continue;
                if (victim < 0 || e.Priority < events[victim].Priority
                    || (e.Priority == events[victim].Priority && e.Seq < events[victim].Seq)) victim = i;
            }
            if (victim < 0 || events[victim].Priority > incomingPriority) return false;
            Finish(victim, EventState.Expired, clock.Now);
            return true;
        }
    }
}
