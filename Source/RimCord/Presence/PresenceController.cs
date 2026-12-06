using System;
using System.Collections.Generic;
using System.Diagnostics;
using RimCord.API;
using RimCord.Core;
using RimCord.Core.Ipc;
using RimCord.GameState;
using RimCord.Integrations;
using Verse;

namespace RimCord.Presence
{
    internal sealed class PresenceController : IDisposable
    {
        public const string ClientId = "1434950358639181945";

        private const double TickInterval = 0.5;
        private const double FastInterval = 2;
        private const double EmergencyInterval = 3;
        private const double ActivityInterval = 5;
        private const double PopulationInterval = 10;
        private const double ExpensiveInterval = 30;

        public static PresenceController Instance { get; private set; }

        private readonly IClock clock = StopwatchClock.Instance;
        private readonly EventScheduler scheduler;
        private readonly ActivityResolver resolver;
        private readonly TimestampTracker timestamps;
        private readonly PlaceholderRegistry registry = new PlaceholderRegistry();
        private readonly PresenceComposer composer;
        private readonly EmergencyMonitor emergencies = new EmergencyMonitor();
        private readonly List<ActivityCandidate> candidates = new List<ActivityCandidate>();
        private readonly Dictionary<string, double> lastRun = new Dictionary<string, double>();
        private readonly Stopwatch watch = new Stopwatch();

        private DiscordIpcClient client;
        private bool clientUnofficial;
        private int clientSpacing;
        private GameSnapshot game = new GameSnapshot();
        private Game lastGame;
        private Map lastHome;
        private bool lastPaused;
        private double pausedSince;
        private UiContext lastUi = UiContext.None;
        private double nextTick;
        private bool forceCompose = true;

        private static ApiRuntime Api => RimCordAPI.Runtime;
        private ApiContext apiContext;
        private double nextContextAt;
        private double nextPlaceholderSync;
        private bool apiInitialized;
        private IpcConnectionState lastConnection = IpcConnectionState.Stopped;

        private PresenceSnapshot lastComposed;
        private bool hasComposed;
        private long submissionId;
        private PresenceEvent submittedEvent;
        private long submittedEventId;

        public PresenceController()
        {
            scheduler = new EventScheduler(clock);
            resolver = new ActivityResolver(clock);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long launch = now;
            try { launch = new DateTimeOffset(Process.GetCurrentProcess().StartTime.ToUniversalTime()).ToUnixTimeSeconds(); }
            catch (Exception) { /* not available on every platform */ }
            timestamps = new TimestampTracker(clock, now, launch);
            composer = new PresenceComposer(registry, RimWorldLocalizer.Instance);
            registry.IsDlcActive = DlcIntegrations.IsActive;
            registry.OnError = (name, ex) => RimCordLogger.Exception("placeholder:" + name, ex);
            Api.Log = (key, message) => RimCordLogger.Warning(key, message);
            Api.PrefsSource = key => RimCordMod.Settings?.Config?.GetIntegration(key);
            Api.IntegrationsEnabled = () => RimCordMod.Settings?.Config?.IntegrationsEnabled ?? true;
            Instance = this;
        }

        public EventScheduler Scheduler => scheduler;
        public ActivityResolver Resolver => resolver;
        public GameSnapshot Game => game;
        public PlaceholderRegistry Registry => registry;
        public IpcStatus IpcStatus => client?.Status;
        public string IpcTransportName { get; private set; }
        public PresenceSnapshot LastComposed => lastComposed;
        public string LastContext => composer.LastContext;
        public PerformanceCounters Perf { get; } = new PerformanceCounters();

        private static PresenceConfig Config => RimCordMod.Settings.Config;

        public void Start()
        {
            ApplySettings();
            Api.Attach();
            RefreshContext(null, true);
            apiInitialized = true;
            Api.Hub.RaiseInitialized(apiContext);
        }

        public void ApplySettings()
        {
            var cfg = Config;
            RimCordLogger.Verbose = cfg.VerboseLogging;
            resolver.MinDisplaySeconds = cfg.ActivityMinSeconds;
            resolver.IsEnabled = cfg.IsActivityEnabled;
            if (client == null || clientUnofficial != cfg.AllowUnofficialClients || clientSpacing != cfg.UpdateSpacingSeconds)
            {
                client?.Dispose();
                clientUnofficial = cfg.AllowUnofficialClients;
                clientSpacing = cfg.UpdateSpacingSeconds;
                var transport = IpcTransportFactory.ForCurrentPlatform(clientUnofficial);
                IpcTransportName = transport.Name;
                client = new DiscordIpcClient(ClientId, transport, clock, IpcLog, Process.GetCurrentProcess().Id,
                    new SendRateLimiter(5, 20, Math.Max(SendRateLimiterMinSpacing, clientSpacing)));
                client.Start();
                hasComposed = false;
            }
            forceCompose = true;
            if (apiInitialized)
            {
                // Switching an integration off removes what it contributed right now, not at the next tick.
                DrainApi(cfg);
                nextPlaceholderSync = 0;
                RefreshContext(scheduler.Current, true);
                Api.Hub.SettingsChanged.Raise(apiContext);
            }
        }

        private const double SendRateLimiterMinSpacing = 4;

        private static void IpcLog(string message, bool warning)
        {
            // Called from the IPC thread; Verse.Log is thread-safe.
            if (warning) RimCordLogger.Warning("ipc:" + message, message);
            else RimCordLogger.Debug(message);
        }

        public void Reconnect() => client?.RequestReconnect();

        public void Refresh()
        {
            hasComposed = false;
            forceCompose = true;
            nextTick = 0;
        }

        public void ClearEvents() => scheduler.Reset();

        public void Tick()
        {
            double now = clock.Now;
            try
            {
                TrackPause(now);
            }
            catch (Exception ex)
            {
                RimCordLogger.Exception("pause", ex);
            }
            if (now < nextTick) return;
            nextTick = now + TickInterval;

            watch.Restart();
            try
            {
                RunTick(now);
            }
            catch (Exception ex)
            {
                RimCordLogger.Exception("tick", ex);
            }
            watch.Stop();
            Perf.Record("tick", watch.Elapsed.TotalMilliseconds);
        }

        private void TrackPause(double now)
        {
            // Current.Game is already null while quitting to the main menu, and Find.TickManager would throw on it.
            bool paused = Current.ProgramState == ProgramState.Playing && Current.Game != null && Find.TickManager != null && Find.TickManager.Paused;
            if (paused == lastPaused) return;
            lastPaused = paused;
            pausedSince = now;
            timestamps.OnPauseChanged(paused);
            game.Paused = paused;
            nextTick = 0; // react to pause promptly
        }

        private void RunTick(double now)
        {
            var cfg = Config;
            ProcessAcks();

            var ui = GameStateCollector.DetectUi();
            game.Ui = ui;
            DetectGameChange(ui);
            if (ui != lastUi)
            {
                lastUi = ui;
                forceCompose = true;
                ResetIntervals();
            }

            if (now >= nextPlaceholderSync)
            {
                nextPlaceholderSync = now + 2;
                Api.SyncPlaceholders(registry);
            }
            DrainApi(cfg);
            if (Api.TakeProvidersDirty()) lastRun.Remove("activity");

            if (Due("interface", 60, now)) Measure("interface", () => GameStateCollector.CollectInterface(game));

            if (game.InGame && Current.Game != null)
            {
                var current = Find.CurrentMap;
                var settlement = GameStateCollector.SettlementMap(current, lastHome);
                if (settlement != null) lastHome = settlement;

                game.Paused = lastPaused;
                game.PausedForSeconds = lastPaused ? now - pausedSince : 0;

                if (Due("fast", FastInterval, now)) Measure("world", () => GameStateCollector.CollectWorld(game, current, settlement));
                if (Due("population", PopulationInterval, now)) Measure("population", () => GameStateCollector.CollectPopulation(game, cfg.PopulationScope, current, settlement));
                if (Due("expensive", ExpensiveInterval, now))
                {
                    Measure("expensive", () => GameStateCollector.CollectExpensive(game, cfg.PopulationScope, settlement));
                    Measure("dlc", () => DlcIntegrations.Collect(game, cfg, settlement));
                }
                if (Due("emergency", EmergencyInterval, now)) Measure("emergency", () => emergencies.Audit(scheduler, cfg, game, current));
                if (Due("activity", ActivityInterval, now))
                {
                    Measure("activity", () =>
                    {
                        ActivityDetector.Sample(game, cfg, current, settlement, candidates);
                        Api.EvaluateProviders(ApiEnv(cfg), candidates);
                        if (resolver.Sample(candidates)) timestamps.OnActivityChanged();
                        var info = ActivityInfo.Get(resolver.Current);
                        game.Activity = resolver.Current;
                        game.ActivityText = resolver.CurrentText;
                        game.ActivityImageKey = resolver.CurrentImageKey;
                        game.ActivityExternalId = resolver.CurrentExternalId;
                        game.ActivityHeuristic = info != null && info.Heuristic;
                    });
                }
                LetterEventTracker.Flush(scheduler, cfg);
            }

            var ev = scheduler.Update();
            ComposeAndSubmit(cfg, ev);
            RefreshContext(ev, false);
            var connection = client?.Status?.State ?? IpcConnectionState.Stopped;
            if (connection != lastConnection)
            {
                lastConnection = connection;
                RefreshContext(ev, true);
                Api.Hub.ConnectionChanged.Raise(apiContext);
            }
        }

        private readonly ApiEnvironment apiEnv = new ApiEnvironment();

        private ApiEnvironment ApiEnv(PresenceConfig cfg)
        {
            apiEnv.Language = LanguageDatabase.activeLanguage?.folderName ?? "English";
            apiEnv.PresenceEnabled = cfg.Enabled && cfg.Privacy.Mode != PrivacyMode.Disabled;
            apiEnv.EventsEnabled = cfg.IsEventCategoryEnabled(EventCategory.External);
            apiEnv.ActivitiesEnabled = cfg.ActivitiesEnabled;
            apiEnv.Privacy = cfg.Privacy;
            return apiEnv;
        }

        private void DrainApi(PresenceConfig cfg)
        {
            if (Api.Drain(scheduler, ApiEnv(cfg))) forceCompose = true;
        }

        private void RefreshContext(PresenceEvent ev, bool force)
        {
            double now = clock.Now;
            if (!force && now < nextContextAt) return;
            nextContextAt = now + 1;
            var state = client?.Status?.State ?? IpcConnectionState.Stopped;
            string version = RimCordMod.VersionText;
            apiContext = ApiContextFactory.Create(Api, Config, game, lastComposed, ev, state, version);
            Api.SetContext(apiContext);
        }

        private void DetectGameChange(UiContext ui)
        {
            var g = Current.Game;
            bool playing = ui == UiContext.InGame || ui == UiContext.GameOver;
            if (playing && g != lastGame)
            {
                lastGame = g;
                lastHome = null;
                ResetPerGame();
                timestamps.OnColonyLoaded(lastPaused);
                if (apiInitialized) { RefreshContext(null, true); Api.Hub.ColonyLoaded.Raise(apiContext); }
            }
            else if (!playing && lastGame != null && ui != UiContext.Loading)
            {
                lastGame = null;
                lastHome = null;
                ResetPerGame();
                timestamps.OnLeftColony();
                if (apiInitialized) { RefreshContext(null, true); Api.Hub.ColonyUnloaded.Raise(apiContext); }
            }
        }

        private void ResetPerGame()
        {
            scheduler.Reset();
            resolver.Reset();
            emergencies.Reset();
            LetterEventTracker.Reset();
            var keep = new GameSnapshot { Ui = game.Ui, ModCount = game.ModCount, Dlcs = game.Dlcs, GameVersion = game.GameVersion, Paused = lastPaused };
            game = keep;
            submittedEvent = null;
            ResetIntervals();
            forceCompose = true;
        }

        private void ResetIntervals()
        {
            // keep the slow mod-list cache, recollect everything else on the next tick
            lastRun.TryGetValue("interface", out double iface);
            lastRun.Clear();
            lastRun["interface"] = iface;
        }

        private bool Due(string key, double interval, double now)
        {
            if (lastRun.TryGetValue(key, out double last) && now - last < interval) return false;
            lastRun[key] = now;
            forceCompose = true;
            return true;
        }

        private void Measure(string name, Action action)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                action();
            }
            catch (Exception ex)
            {
                RimCordLogger.Exception(name, ex);
            }
            Perf.Record(name, sw.Elapsed.TotalMilliseconds);
        }

        private void ProcessAcks()
        {
            if (client == null) return;
            while (client.TryDequeueAck(out long id))
            {
                if (id == submittedEventId && submittedEvent != null) scheduler.MarkAcknowledged(submittedEvent);
            }
        }

        private void ComposeAndSubmit(PresenceConfig cfg, PresenceEvent ev)
        {
            if (ev != submittedEvent) forceCompose = true;
            if (!forceCompose && hasComposed) return;
            forceCompose = false;

            PresenceSnapshot snapshot = null;
            var sw = Stopwatch.StartNew();
            try
            {
                snapshot = composer.Compose(cfg, game, ev, timestamps);
            }
            catch (Exception ex)
            {
                RimCordLogger.Exception("compose", ex);
                return;
            }
            Perf.Record("compose", sw.Elapsed.TotalMilliseconds);

            bool same = hasComposed && Equals(snapshot, lastComposed);
            if (same && ev == submittedEvent) return;

            lastComposed = snapshot;
            hasComposed = true;
            submissionId++;
            client?.Submit(snapshot, submissionId);
            if (apiInitialized)
            {
                RefreshContext(ev, true);
                Api.Hub.PresenceUpdated.Raise(apiContext);
            }

            // The event shown is only "submitted" if it actually made it into the activity.
            bool eventVisible = ev != null && snapshot != null && composer.LastContext != TemplateContext.Menu && composer.LastContext != "generic";
            if (eventVisible)
            {
                scheduler.MarkSubmitted(ev);
                submittedEvent = ev;
                submittedEventId = submissionId;
            }
            else
            {
                submittedEvent = null;
            }
        }

        public PresenceSnapshot Preview(PresenceConfig cfg, GameSnapshot snapshot, PresenceEvent ev, out string context)
        {
            var previewRegistry = new PlaceholderRegistry { IsDlcActive = DlcIntegrations.IsActive };
            Api.SyncPlaceholders(previewRegistry);
            var previewComposer = new PresenceComposer(previewRegistry, RimWorldLocalizer.Instance);
            var result = previewComposer.Compose(cfg, snapshot, ev, timestamps);
            context = previewComposer.LastContext;
            return result;
        }

        public void Dispose()
        {
            // Closing the connection makes Discord drop the activity.
            Api.Detach();
            client?.Dispose();
            client = null;
            if (Instance == this) Instance = null;
        }
    }

    internal sealed class PerformanceCounters
    {
        public sealed class Entry
        {
            public double Last, Max, Total;
            public long Count;
            public double Average => Count == 0 ? 0 : Total / Count;
        }

        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        public IReadOnlyDictionary<string, Entry> Entries => entries;

        public void Record(string name, double ms)
        {
            if (!entries.TryGetValue(name, out var e)) entries[name] = e = new Entry();
            e.Last = ms;
            e.Total += ms;
            e.Count++;
            if (ms > e.Max) e.Max = ms;
        }

        public void Reset() => entries.Clear();
    }
}
