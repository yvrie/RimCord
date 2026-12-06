using System;
using System.Collections.Generic;
using RimCord.Core;

namespace RimCord.API
{
    internal sealed class ApiEnvironment
    {
        public string Language = "English";
        public bool PresenceEnabled = true;
        public bool EventsEnabled = true;
        public bool ActivitiesEnabled = true;
        public PrivacySettings Privacy = new PrivacySettings();
    }

    /// <summary>
    /// All state behind <see cref="RimCordAPI"/>. Registration and publishing are thread safe; everything that touches the
    /// event scheduler, the activity resolver or the placeholder registry runs on the main thread (from the controller's tick).
    /// Integration callbacks are only ever invoked from the main thread and never while a lock is held.
    /// </summary>
    internal sealed class ApiRuntime
    {
        private enum OpKind { Publish, Cancel, Purge }

        private sealed class Op
        {
            public OpKind Kind;
            public Integration Owner;
            public string Key;
            public LocalizedText Details, State, Generic;
            public bool MayContainNames, Persistent;
            public int Priority;
            public double MinSeconds, MaxAge;
            public string AssetId;
            public string Fingerprint;
        }

        private sealed class Provider
        {
            public string Id;
            public Func<ApiActivity> Callback;
            public double Interval;
            public double NextDue;
            public ApiActivity Cached;
        }

        private sealed class PlaceholderReg
        {
            public string Name, FullName;
            public Func<string> Resolver;
            public PlaceholderOptions Options;
            public PrivacyCategory Privacy;
            public string Value;
            public double ValueAt = double.NegativeInfinity;
        }

        private sealed class ActiveEvent
        {
            public double LeaseUntil;
            public bool Persistent;
            public string Fingerprint;
        }

        private sealed class Integration
        {
            public string Key, PackageId, DisplayName, Version, RequiredApi;
            public bool Compatible = true, Removed;
            public int TotalFailures;
            // Consecutive failures per callback, so a healthy callback cannot hide a broken one.
            public readonly Dictionary<string, int> Streaks = new Dictionary<string, int>(StringComparer.Ordinal);
            public double SuspendedUntil;
            public readonly List<string> Errors = new List<string>();
            public readonly Queue<double> PublishTimes = new Queue<double>();
            public int QueuedOps;
            public readonly Dictionary<string, ActiveEvent> Active = new Dictionary<string, ActiveEvent>(StringComparer.Ordinal);
            public readonly Dictionary<string, Provider> Providers = new Dictionary<string, Provider>(StringComparer.Ordinal);
            public readonly Dictionary<string, PlaceholderReg> Placeholders = new Dictionary<string, PlaceholderReg>(StringComparer.Ordinal);
            public readonly Dictionary<string, PresenceAsset> Assets = new Dictionary<string, PresenceAsset>(StringComparer.Ordinal);
            public string EventPrefix => "ext:" + Key + ":";
            public string LastError => Errors.Count == 0 ? null : Errors[Errors.Count - 1];
        }

        private readonly object gate = new object();
        private readonly IClock clock;
        private readonly Dictionary<string, Integration> integrations = new Dictionary<string, Integration>(StringComparer.Ordinal);
        private readonly List<Op> queue = new List<Op>();
        private volatile ApiContext context;
        private volatile bool providersDirty;
        private volatile bool attached;
        private string language = "English";

        public ApiRuntime(IClock clock)
        {
            this.clock = clock;
            Hub = new ApiEventHub(msg => Log?.Invoke("api:hub", msg));
        }

        public ApiEventHub Hub { get; }

        public Action<string, string> Log { get; set; }
        public Func<string, IntegrationPrefs> PrefsSource { get; set; }
        public Func<bool> IntegrationsEnabled { get; set; } = () => true;

        public bool IsAvailable => attached;
        public void Attach() { attached = true; }
        public void Detach() { attached = false; }


        public ApiResult RegisterIntegration(string packageId, string displayName, string version, string requiredApi)
        {
            string key = ApiValidation.PackageKey(packageId);
            if (key == null || key == "yvrie.rimcord") return ApiResult.InvalidArgument;
            bool compatible = ApiValidation.IsCompatible(requiredApi, out string required);
            lock (gate)
            {
                if (integrations.ContainsKey(key)) return ApiResult.Duplicate;
                if (integrations.Count >= ApiLimits.MaxIntegrations) return ApiResult.LimitReached;
                integrations[key] = new Integration
                {
                    Key = key,
                    PackageId = packageId.Trim(),
                    DisplayName = ApiValidation.Text(displayName, ApiValidation.MaxDisplayName) ?? packageId.Trim(),
                    Version = ApiValidation.Text(version, ApiValidation.MaxVersion) ?? "",
                    RequiredApi = required ?? ApiValidation.Text(requiredApi, 16) ?? "",
                    Compatible = compatible,
                };
            }
            return compatible ? ApiResult.Ok : ApiResult.IncompatibleApi;
        }

        public ApiResult UnregisterIntegration(string packageId)
        {
            string key = ApiValidation.PackageKey(packageId);
            lock (gate)
            {
                if (key == null || !integrations.TryGetValue(key, out var i)) return ApiResult.NotRegistered;
                integrations.Remove(key);
                i.Removed = true;
                queue.RemoveAll(o => o.Owner == i);
                queue.Add(new Op { Kind = OpKind.Purge, Owner = i });
            }
            return ApiResult.Ok;
        }

        public bool IsRegistered(string packageId)
        {
            string key = ApiValidation.PackageKey(packageId);
            lock (gate) return key != null && integrations.ContainsKey(key);
        }

        public bool IsIntegrationEnabled(string packageId)
        {
            string key = ApiValidation.PackageKey(packageId);
            lock (gate) return key != null && integrations.TryGetValue(key, out var i) && Allowed(i, p => true) == ApiResult.Ok;
        }

        public IList<IntegrationInfo> GetIntegrations()
        {
            lock (gate)
            {
                var list = new List<IntegrationInfo>(integrations.Count);
                foreach (var i in integrations.Values) list.Add(Info(i));
                list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
                return list;
            }
        }

        private IntegrationInfo Info(Integration i)
        {
            double now = clock.Now;
            var prefs = Prefs(i);
            return new IntegrationInfo(i.PackageId, i.DisplayName, i.Version, i.RequiredApi, i.Compatible,
                prefs.Enabled && IntegrationsEnabled(), IsSuspended(i, now), i.Active.Count, i.Providers.Count, i.Placeholders.Count,
                i.Assets.Count, i.LastError, i.TotalFailures);
        }

        public void Resume(string packageId)
        {
            string key = ApiValidation.PackageKey(packageId);
            lock (gate)
            {
                if (key == null || !integrations.TryGetValue(key, out var i)) return;
                i.SuspendedUntil = 0;
                i.Streaks.Clear();
            }
        }


        private IntegrationPrefs Prefs(Integration i)
        {
            try { return PrefsSource?.Invoke(i.Key) ?? new IntegrationPrefs(); }
            catch (Exception) { return new IntegrationPrefs(); }
        }

        private bool IsSuspended(Integration i, double now)
        {
            if (i.SuspendedUntil <= 0) return false;
            if (now < i.SuspendedUntil) return true;
            // Cooldown over: allow one more try; a single new failure suspends it again.
            i.SuspendedUntil = 0;
            foreach (var key in new List<string>(i.Streaks.Keys)) i.Streaks[key] = ApiLimits.FailureThreshold - 1;
            return false;
        }

        private ApiResult Allowed(Integration i, Func<IntegrationPrefs, bool> feature)
        {
            if (!i.Compatible) return ApiResult.IncompatibleApi;
            var prefs = Prefs(i);
            if (!IntegrationsEnabled() || !prefs.Enabled || !feature(prefs)) return ApiResult.Disabled;
            if (IsSuspended(i, clock.Now)) return ApiResult.Suspended;
            return ApiResult.Ok;
        }

        private void Fail(Integration i, string where, Exception ex)
        {
            string message = where + ": " + ex.GetType().Name + ": " + TextLimits.Truncate(TextLimits.Clean(ex.Message), 160);
            bool suspended;
            lock (gate)
            {
                i.TotalFailures++;
                i.Streaks.TryGetValue(where, out int streak);
                i.Streaks[where] = ++streak;
                i.Errors.Add(message);
                if (i.Errors.Count > ApiLimits.ErrorsKept) i.Errors.RemoveAt(0);
                suspended = streak >= ApiLimits.FailureThreshold && i.SuspendedUntil <= 0;
                if (suspended) i.SuspendedUntil = clock.Now + ApiLimits.SuspendSeconds;
            }
            // The suspension notice gets its own throttle key so the earlier failure lines cannot swallow it.
            Log?.Invoke("api:" + i.Key + ":" + (suspended ? "suspended" : where), "Integration " + i.PackageId + " " + message
                + (suspended ? " (suspended for " + ApiLimits.SuspendSeconds + " s after repeated errors)" : ""));
        }

        private void Succeed(Integration i, string where)
        {
            lock (gate) i.Streaks.Remove(where);
        }

        public IList<string> RecentErrors(string packageId)
        {
            string key = ApiValidation.PackageKey(packageId);
            lock (gate) return key != null && integrations.TryGetValue(key, out var i) ? new List<string>(i.Errors) : new List<string>();
        }


        public ApiResult PublishEvent(EventRequest r)
        {
            if (r == null) return ApiResult.InvalidArgument;
            string pkg = ApiValidation.PackageKey(r.Source);
            string id = ApiValidation.Id(r.Id);
            if (pkg == null || id == null) return ApiResult.InvalidArgument;
            if (r.Details == null || r.Details.IsEmpty) return ApiResult.InvalidArgument;
            var details = r.Details.Sanitized(ApiLimits.MaxText);
            if (details.IsEmpty) return ApiResult.InvalidArgument;
            var state = r.State?.Sanitized(ApiLimits.MaxText);
            var generic = r.GenericDetails?.Sanitized(ApiLimits.MaxText);
            if (r.MayContainNames && (generic == null || generic.IsEmpty)) return ApiResult.InvalidArgument;
            string asset = null;
            if (!string.IsNullOrEmpty(r.AssetId) && (asset = ApiValidation.Id(r.AssetId)) == null) return ApiResult.InvalidArgument;

            var op = new Op
            {
                Kind = OpKind.Publish,
                Key = id,
                Details = details, State = state, Generic = generic,
                MayContainNames = r.MayContainNames,
                Persistent = r.Persistent,
                Priority = r.Priority < ApiPriority.Min ? ApiPriority.Min : r.Priority > ApiPriority.Max ? ApiPriority.Max : r.Priority,
                MinSeconds = ApiValidation.Clamp(r.MinDurationSeconds, ApiLimits.MinVisible, ApiLimits.MaxVisible, 15),
                AssetId = asset,
            };
            op.MaxAge = ApiValidation.Clamp(r.MaxAgeSeconds, op.MinSeconds, ApiLimits.MaxAge, Math.Max(op.MinSeconds, 180));
            op.Fingerprint = string.Join("\u001f", op.Priority, op.Persistent, op.AssetId, Flat(details), Flat(state), Flat(generic), op.MayContainNames);

            lock (gate)
            {
                if (!integrations.TryGetValue(pkg, out var i)) return ApiResult.NotRegistered;
                var gateResult = Allowed(i, p => p.Events);
                if (gateResult != ApiResult.Ok) return gateResult;
                if (asset != null && !i.Assets.ContainsKey(asset)) return ApiResult.InvalidArgument;
                double now = clock.Now;
                while (i.PublishTimes.Count > 0 && now - i.PublishTimes.Peek() > 60) i.PublishTimes.Dequeue();
                if (i.PublishTimes.Count >= ApiLimits.EventsPerMinute) return ApiResult.RateLimited;
                if (i.QueuedOps >= ApiLimits.MaxQueuedOps) return ApiResult.LimitReached;
                i.PublishTimes.Enqueue(now);
                i.QueuedOps++;
                op.Owner = i;
                queue.Add(op);
            }
            return ApiResult.Ok;
        }

        public ApiResult CancelEvent(string source, string eventId)
        {
            string pkg = ApiValidation.PackageKey(source);
            string id = ApiValidation.Id(eventId);
            if (pkg == null || id == null) return ApiResult.InvalidArgument;
            lock (gate)
            {
                if (!integrations.TryGetValue(pkg, out var i)) return ApiResult.NotRegistered;
                if (i.QueuedOps >= ApiLimits.MaxQueuedOps * 2) return ApiResult.LimitReached;
                i.QueuedOps++;
                queue.Add(new Op { Kind = OpKind.Cancel, Owner = i, Key = id });
            }
            return ApiResult.Ok;
        }

        private static string Flat(LocalizedText t) => t == null ? "" : t.Fingerprint();

        public bool Drain(EventScheduler scheduler, ApiEnvironment env)
        {
            bool changed = false;
            lock (gate)
            {
                language = env.Language ?? "English";
                double now = clock.Now;
                bool allowAll = env.PresenceEnabled && env.EventsEnabled;
                var ops = queue.ToArray();
                queue.Clear();
                foreach (var i in integrations.Values) i.QueuedOps = 0;

                foreach (var i in integrations.Values)
                {
                    if (i.Active.Count == 0) continue;
                    if (!allowAll || Allowed(i, p => p.Events) != ApiResult.Ok)
                    {
                        if (scheduler.RemoveByPrefix(i.EventPrefix) > 0) changed = true;
                        i.Active.Clear();
                    }
                }
                if (!allowAll)
                {
                    if (scheduler.RemoveByPrefix("ext:") > 0) changed = true;
                    return changed;
                }

                foreach (var op in ops)
                {
                    var i = op.Owner;
                    if (op.Kind == OpKind.Purge)
                    {
                        if (scheduler.RemoveByPrefix(i.EventPrefix) > 0) changed = true;
                        i.Active.Clear();
                        continue;
                    }
                    if (i.Removed || Allowed(i, p => p.Events) != ApiResult.Ok) continue;
                    string key = i.EventPrefix + op.Key;
                    if (op.Kind == OpKind.Cancel)
                    {
                        scheduler.Resolve(key);
                        i.Active.Remove(op.Key);
                        changed = true;
                        continue;
                    }

                    if (i.Active.TryGetValue(op.Key, out var existing) && existing.Fingerprint == op.Fingerprint && scheduler.Find(key) != null)
                    {
                        // Same content again: keep it alive, but do not count it as a repeat.
                        existing.LeaseUntil = now + ApiLimits.PersistentLeaseSeconds;
                        continue;
                    }
                    if (existing == null && (i.Active.Count >= ApiLimits.MaxActiveEvents || TotalActive() >= ApiLimits.MaxTotalActiveEvents))
                    {
                        Log?.Invoke("api:" + i.Key + ":limit", "Integration " + i.PackageId + " has too many active events; dropped '" + op.Key + "'.");
                        continue;
                    }

                    var prefs = Prefs(i);
                    string title = op.Details.Resolve(language);
                    var spec = new EventSpec
                    {
                        Key = key,
                        Category = EventCategory.External,
                        Priority = ApiValidation.Priority(op.Priority, prefs.PriorityBias),
                        Lifetime = op.Persistent ? EventLifetime.Ongoing : EventLifetime.OneShot,
                        Title = title,
                        Detail = op.State?.Resolve(language),
                        MayContainNames = op.MayContainNames,
                        GenericTitle = op.MayContainNames ? op.Generic?.Resolve(language) : title,
                        ImageKey = ResolveAsset(i, op.AssetId, prefs),
                        MinVisibleSeconds = op.MinSeconds,
                        MaxAgeSeconds = op.MaxAge,
                    };
                    if (string.IsNullOrEmpty(spec.Title)) continue;
                    if (scheduler.Post(spec) == null) continue;
                    i.Active[op.Key] = new ActiveEvent { Persistent = op.Persistent, LeaseUntil = now + ApiLimits.PersistentLeaseSeconds, Fingerprint = op.Fingerprint };
                    changed = true;
                }

                // Expire unrefreshed persistent events and forget events the scheduler has finished.
                foreach (var i in integrations.Values)
                {
                    if (i.Active.Count == 0) continue;
                    List<string> done = null;
                    foreach (var kv in i.Active)
                    {
                        string key = i.EventPrefix + kv.Key;
                        var live = scheduler.Find(key);
                        if (live == null) (done ?? (done = new List<string>())).Add(kv.Key);
                        else if (kv.Value.Persistent && now > kv.Value.LeaseUntil)
                        {
                            scheduler.Resolve(key);
                            (done ?? (done = new List<string>())).Add(kv.Key);
                        }
                    }
                    if (done != null) foreach (var k in done) i.Active.Remove(k);
                }
            }
            return changed;
        }

        private int TotalActive()
        {
            int n = 0;
            foreach (var i in integrations.Values) n += i.Active.Count;
            return n;
        }


        public ApiResult RegisterAsset(PresenceAsset a)
        {
            if (a == null) return ApiResult.InvalidArgument;
            string pkg = ApiValidation.PackageKey(a.Source);
            string id = ApiValidation.Id(a.Id);
            if (pkg == null || id == null) return ApiResult.InvalidArgument;
            if (!ApiValidation.AssetKey(a.DiscordAssetKey)) return ApiResult.InvalidArgument;
            if (a.FallbackAssetKey != null && !ApiValidation.AssetKey(a.FallbackAssetKey)) return ApiResult.InvalidArgument;
            var copy = new PresenceAsset
            {
                Source = pkg,
                Id = id,
                DiscordAssetKey = a.DiscordAssetKey.Trim(),
                FallbackAssetKey = a.FallbackAssetKey?.Trim(),
                DisplayName = ApiValidation.Text(a.DisplayName, ApiValidation.MaxDisplayName) ?? id,
            };
            lock (gate)
            {
                if (!integrations.TryGetValue(pkg, out var i)) return ApiResult.NotRegistered;
                if (i.Assets.ContainsKey(id)) return ApiResult.Duplicate;
                if (i.Assets.Count >= ApiLimits.MaxAssets) return ApiResult.LimitReached;
                i.Assets[id] = copy;
            }
            return ApiResult.Ok;
        }

        public ApiResult UnregisterAsset(string source, string assetId)
        {
            string pkg = ApiValidation.PackageKey(source), id = ApiValidation.Id(assetId);
            lock (gate)
            {
                if (pkg == null || id == null || !integrations.TryGetValue(pkg, out var i)) return ApiResult.NotRegistered;
                return i.Assets.Remove(id) ? ApiResult.Ok : ApiResult.NotRegistered;
            }
        }

        private static string ResolveAsset(Integration i, string assetId, IntegrationPrefs prefs)
        {
            if (assetId == null || !i.Assets.TryGetValue(assetId, out var a)) return null;
            foreach (string key in new[] { a.DiscordAssetKey, a.FallbackAssetKey })
            {
                if (key == null || !AssetRegistry.IsAvailable(key)) continue;
                if (ApiValidation.IsUrl(key) && prefs.Artwork != ArtworkPolicy.AllowExternalUrls) continue;
                return key;
            }
            return null;
        }

        public IList<PresenceAsset> GetAssets(string packageId)
        {
            string key = ApiValidation.PackageKey(packageId);
            lock (gate) return key != null && integrations.TryGetValue(key, out var i) ? new List<PresenceAsset>(i.Assets.Values) : new List<PresenceAsset>();
        }


        public ApiResult RegisterActivityProvider(string packageId, string providerId, Func<ApiActivity> callback, ActivityProviderOptions options)
        {
            string pkg = ApiValidation.PackageKey(packageId), id = ApiValidation.Id(providerId);
            if (pkg == null || id == null || callback == null) return ApiResult.InvalidArgument;
            double interval = ApiValidation.Clamp(options?.IntervalSeconds ?? 15, ApiLimits.MinProviderInterval, ApiLimits.MaxProviderInterval, 15);
            lock (gate)
            {
                if (!integrations.TryGetValue(pkg, out var i)) return ApiResult.NotRegistered;
                if (!i.Compatible) return ApiResult.IncompatibleApi;
                if (i.Providers.ContainsKey(id)) return ApiResult.Duplicate;
                if (i.Providers.Count >= ApiLimits.MaxProviders) return ApiResult.LimitReached;
                i.Providers[id] = new Provider { Id = id, Callback = callback, Interval = interval };
            }
            providersDirty = true;
            return ApiResult.Ok;
        }

        public ApiResult UnregisterActivityProvider(string packageId, string providerId)
        {
            string pkg = ApiValidation.PackageKey(packageId), id = ApiValidation.Id(providerId);
            lock (gate)
            {
                if (pkg == null || id == null || !integrations.TryGetValue(pkg, out var i) || !i.Providers.Remove(id)) return ApiResult.NotRegistered;
            }
            providersDirty = true;
            return ApiResult.Ok;
        }

        public ApiResult InvalidateProvider(string packageId, string providerId)
        {
            string pkg = ApiValidation.PackageKey(packageId);
            string id = providerId == null ? null : ApiValidation.Id(providerId);
            if (pkg == null || (providerId != null && id == null)) return ApiResult.InvalidArgument;
            lock (gate)
            {
                if (!integrations.TryGetValue(pkg, out var i)) return ApiResult.NotRegistered;
                foreach (var p in i.Providers.Values)
                    if (id == null || p.Id == id) { p.NextDue = 0; p.Cached = null; }
            }
            providersDirty = true;
            return ApiResult.Ok;
        }

        public bool TakeProvidersDirty()
        {
            if (!providersDirty) return false;
            providersDirty = false;
            return true;
        }

        public void EvaluateProviders(ApiEnvironment env, IList<ActivityCandidate> into)
        {
            var due = new List<KeyValuePair<Integration, Provider>>();
            var all = new List<KeyValuePair<Integration, Provider>>();
            double now = clock.Now;
            lock (gate)
            {
                language = env.Language ?? "English";
                foreach (var i in integrations.Values)
                {
                    bool ok = env.PresenceEnabled && env.ActivitiesEnabled && Allowed(i, p => p.Activities) == ApiResult.Ok;
                    foreach (var p in i.Providers.Values)
                    {
                        if (!ok) { p.Cached = null; p.NextDue = 0; continue; }
                        var pair = new KeyValuePair<Integration, Provider>(i, p);
                        all.Add(pair);
                        if (now >= p.NextDue) due.Add(pair);
                    }
                }
            }

            foreach (var pair in due)
            {
                ApiActivity result = null;
                bool failed = false;
                try { result = pair.Value.Callback(); }
                catch (Exception ex) { failed = true; Fail(pair.Key, "provider '" + pair.Value.Id + "'", ex); }
                var clean = failed ? null : Sanitize(result);
                if (!failed) Succeed(pair.Key, "provider '" + pair.Value.Id + "'");
                lock (gate)
                {
                    pair.Value.Cached = clean;
                    pair.Value.NextDue = clock.Now + pair.Value.Interval;
                }
            }

            foreach (var pair in all)
            {
                ActivityCandidate? c;
                lock (gate)
                {
                    if (pair.Key.Removed || IsSuspended(pair.Key, now)) continue;
                    c = ToCandidate(pair.Key, pair.Value, pair.Value.Cached, env);
                }
                if (c.HasValue) into.Add(c.Value);
            }
        }

        private static ApiActivity Sanitize(ApiActivity a)
        {
            if (a == null || a.Text == null) return null;
            var text = a.Text.Sanitized(ApiLimits.MaxText);
            if (text.IsEmpty) return null;
            var generic = a.GenericText?.Sanitized(ApiLimits.MaxText);
            if (a.MayContainNames && (generic == null || generic.IsEmpty)) return null;
            string asset = string.IsNullOrEmpty(a.AssetId) ? null : ApiValidation.Id(a.AssetId);
            return new ApiActivity
            {
                Text = text,
                GenericText = generic,
                MayContainNames = a.MayContainNames,
                AssetId = asset,
                Priority = a.Priority < ApiPriority.Min ? ApiPriority.Min : a.Priority > ApiPriority.Max ? ApiPriority.Max : a.Priority,
            };
        }

        private ActivityCandidate? ToCandidate(Integration i, Provider p, ApiActivity a, ApiEnvironment env)
        {
            if (a == null) return null;
            var prefs = Prefs(i);
            bool namesHidden = !env.Privacy.IsVisible(PrivacyCategory.PawnNames) || env.Privacy.ShouldAnonymize(PrivacyCategory.PawnNames);
            string text = (a.MayContainNames && namesHidden ? a.GenericText : a.Text)?.Resolve(language);
            if (string.IsNullOrEmpty(text)) return null;
            return new ActivityCandidate
            {
                Kind = ActivityKind.External,
                ExternalId = i.Key + ":" + p.Id,
                Text = text,
                Priority = ApiValidation.Priority(a.Priority, prefs.PriorityBias),
                ImageKey = ResolveAsset(i, a.AssetId, prefs),
            };
        }


        public ApiResult RegisterPlaceholder(string packageId, string name, Func<string> resolver, PlaceholderOptions options)
        {
            string pkg = ApiValidation.PackageKey(packageId), local = ApiValidation.PlaceholderName(name);
            if (pkg == null || local == null || resolver == null) return ApiResult.InvalidArgument;
            options = options ?? new PlaceholderOptions();
            var reg = new PlaceholderReg
            {
                Name = local,
                FullName = pkg + ":" + local,
                Resolver = resolver,
                Options = new PlaceholderOptions
                {
                    DisplayName = options.DisplayName?.Sanitized(ApiValidation.MaxDisplayName),
                    Description = options.Description?.Sanitized(ApiLimits.MaxText),
                    Example = ApiValidation.Text(options.Example, ApiLimits.MaxText),
                    Privacy = Enum.IsDefined(typeof(ApiPrivacy), options.Privacy) ? options.Privacy : ApiPrivacy.Activity,
                    RefreshSeconds = ApiValidation.Clamp(options.RefreshSeconds, ApiLimits.MinRefresh, ApiLimits.MaxRefresh, 10),
                    Fallback = ApiValidation.Text(options.Fallback, ApiLimits.MaxText),
                    IsAvailable = options.IsAvailable,
                },
            };
            reg.Privacy = MapPrivacy(reg.Options.Privacy);
            if (!TemplateEngine.IsValidName(reg.FullName)) return ApiResult.InvalidArgument;
            lock (gate)
            {
                if (!integrations.TryGetValue(pkg, out var i)) return ApiResult.NotRegistered;
                if (!i.Compatible) return ApiResult.IncompatibleApi;
                if (i.Placeholders.ContainsKey(local)) return ApiResult.Duplicate;
                if (i.Placeholders.Count >= ApiLimits.MaxPlaceholders) return ApiResult.LimitReached;
                i.Placeholders[local] = reg;
            }
            return ApiResult.Ok;
        }

        public ApiResult UnregisterPlaceholder(string packageId, string name)
        {
            string pkg = ApiValidation.PackageKey(packageId), local = ApiValidation.PlaceholderName(name);
            lock (gate)
            {
                if (pkg == null || local == null || !integrations.TryGetValue(pkg, out var i) || !i.Placeholders.Remove(local)) return ApiResult.NotRegistered;
            }
            return ApiResult.Ok;
        }

        private static PrivacyCategory MapPrivacy(ApiPrivacy p)
        {
            switch (p)
            {
                case ApiPrivacy.Public: return PrivacyCategory.None;
                case ApiPrivacy.ColonyName: return PrivacyCategory.ColonyName;
                case ApiPrivacy.FactionName: return PrivacyCategory.FactionName;
                case ApiPrivacy.PawnNames: return PrivacyCategory.PawnNames;
                case ApiPrivacy.Population: return PrivacyCategory.Population;
                case ApiPrivacy.Wealth: return PrivacyCategory.Wealth;
                case ApiPrivacy.Events: return PrivacyCategory.Events;
                default: return PrivacyCategory.Activity;
            }
        }

        /// <summary>
        /// Main thread. Makes the registry match the registered placeholders (add, remove, refresh display text).
        /// Built-in names never contain a colon, so an integration can never replace one.
        /// </summary>
        public void SyncPlaceholders(PlaceholderRegistry registry)
        {
            var wanted = new Dictionary<string, KeyValuePair<Integration, PlaceholderReg>>(StringComparer.Ordinal);
            lock (gate)
            {
                foreach (var i in integrations.Values)
                    foreach (var p in i.Placeholders.Values)
                        wanted[p.FullName] = new KeyValuePair<Integration, PlaceholderReg>(i, p);
            }
            List<string> stale = null;
            foreach (var def in registry.All)
                if (def.External && !wanted.ContainsKey(def.Name)) (stale ?? (stale = new List<string>())).Add(def.Name);
            if (stale != null) foreach (var n in stale) registry.Unregister(n);

            foreach (var kv in wanted)
            {
                var i = kv.Value.Key;
                var p = kv.Value.Value;
                string display = p.Options.DisplayName?.Resolve(language) ?? p.Name;
                string desc = p.Options.Description?.Resolve(language) ?? "";
                var existing = registry.Find(kv.Key);
                if (existing != null && existing.DisplayName == display && existing.Description == desc && existing.Owner == i.DisplayName) continue;
                if (existing != null) registry.Unregister(kv.Key);
                registry.Register(new PlaceholderDef
                {
                    Name = kv.Key,
                    Group = "external",
                    Privacy = p.Privacy,
                    DisplayName = display,
                    Description = desc,
                    Example = p.Options.Example,
                    Owner = i.DisplayName,
                    Available = () => PlaceholderAvailable(i, p),
                    Get = ctx => ResolvePlaceholder(i, p),
                });
            }
        }

        private bool PlaceholderAvailable(Integration i, PlaceholderReg p)
        {
            lock (gate)
            {
                if (i.Removed || Allowed(i, pr => pr.Placeholders) != ApiResult.Ok) return false;
            }
            try { return p.Options.IsAvailable == null || p.Options.IsAvailable(); }
            catch (Exception ex) { Fail(i, "placeholder '" + p.Name + "' availability", ex); return false; }
        }

        private string ResolvePlaceholder(Integration i, PlaceholderReg p)
        {
            double now = clock.Now;
            lock (gate)
            {
                if (i.Removed || Allowed(i, pr => pr.Placeholders) != ApiResult.Ok) return p.Options.Fallback;
                if (now - p.ValueAt < p.Options.RefreshSeconds) return p.Value;
            }
            string value;
            try
            {
                value = ApiValidation.Text(p.Resolver(), ApiLimits.MaxText);
                Succeed(i, "placeholder '" + p.Name + "'");
            }
            catch (Exception ex)
            {
                Fail(i, "placeholder '" + p.Name + "'", ex);
                value = null;
            }
            value = value ?? p.Options.Fallback;
            lock (gate)
            {
                p.Value = value;
                p.ValueAt = now;
            }
            return value;
        }

        public IList<string> PlaceholderNames(string packageId)
        {
            string key = ApiValidation.PackageKey(packageId);
            var list = new List<string>();
            lock (gate)
            {
                if (key != null && integrations.TryGetValue(key, out var i))
                    foreach (var p in i.Placeholders.Values) list.Add(p.FullName);
            }
            return list;
        }

        public IList<string> ProviderIds(string packageId)
        {
            string key = ApiValidation.PackageKey(packageId);
            var list = new List<string>();
            lock (gate)
            {
                if (key != null && integrations.TryGetValue(key, out var i)) list.AddRange(i.Providers.Keys);
            }
            return list;
        }

        public IList<string> ActiveEventIds(string packageId)
        {
            string key = ApiValidation.PackageKey(packageId);
            var list = new List<string>();
            lock (gate)
            {
                if (key != null && integrations.TryGetValue(key, out var i)) list.AddRange(i.Active.Keys);
            }
            return list;
        }


        public ApiContext GetContext()
        {
            var c = context;
            if (c != null) return c;
            c = BuildContext(new ApiContextData { UiContext = "None" });
            context = c;
            return c;
        }

        public ApiContext BuildContext(ApiContextData data)
        {
            data.ApiVersion = ApiVersionInfo.Text;
            data.Integrations = GetIntegrations();
            return new ApiContext(data);
        }

        public void SetContext(ApiContext c) { context = c; }
    }
}
