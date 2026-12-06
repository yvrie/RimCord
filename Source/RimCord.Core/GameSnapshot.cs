using System;
using System.Collections.Generic;
using System.Globalization;

namespace RimCord.Core
{
    public interface ILocalizer
    {
        string Get(string key, params object[] args);
    }

    public static class LocalizerExtensions
    {
        public static string T(this ILocalizer loc, string key, params object[] args) => loc?.Get(key, args) ?? key;

        /// <summary>
        /// Plural selection: "_One" for 1, "_Few" for 2-4 (not 12-14; only languages that define it, e.g. Polish, Russian),
        /// otherwise "_Many".
        /// </summary>
        public static string Count(this ILocalizer loc, string keyBase, int n)
        {
            if (n == 1)
            {
                string one = loc?.Get(keyBase + "_One", n);
                if (one != null) return one;
            }
            int mod10 = n % 10, mod100 = n % 100;
            if (n != 1 && mod10 == 1 && mod100 != 11)
            {
                // Russian-style "21 колонист": only languages that define "_OneTail" use it.
                string tail = loc?.Get(keyBase + "_OneTail", n);
                if (tail != null) return tail;
            }
            if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14))
            {
                string few = loc?.Get(keyBase + "_Few", n);
                if (few != null) return few;
            }
            return loc.T(keyBase + "_Many", n);
        }
    }

    public enum UiContext { None, MainMenu, ModsConfig, Loading, CreatingWorld, SelectingSite, CreatingColonists, StartingColony, InGame, GameOver }

    public sealed class GameSnapshot
    {
        public UiContext Ui = UiContext.MainMenu;
        public bool InGame => Ui == UiContext.InGame || Ui == UiContext.GameOver;
        public bool Paused;
        public double PausedForSeconds;
        public bool WorldView;
        public string GameVersion;

        // identity
        public string ColonyName;
        public string FactionName;
        public int Settlements = -1;

        // population (already deduplicated for the configured scope)
        public int Colonists = -1;
        public int TotalColonists = -1;
        public int CaravanColonists = -1;
        public int Prisoners = -1;
        public int Slaves = -1;
        public int Children = -1;
        public int Animals = -1;
        public int Mechanoids = -1;

        // time and place
        public int Year = -1;
        public string Quadrum;
        public string Season;
        public string SeasonId;         // spring, summer, fall, winter (asset keys)
        public int Day = -1;            // day of quadrum, 1-15
        public int DaysSurvived = -1;
        public string Biome;
        public string BiomeDefName;
        public float? TemperatureC;
        public string TemperatureText;  // formatted with the player's unit preference
        public string Weather;
        public string WealthText;
        public float Wealth = -1;
        public float Mood = -1;         // 0..100
        public string Difficulty;
        public string Storyteller;
        public string StorytellerDefName;

        // menu
        public int ModCount = -1;
        public List<string> Dlcs = new List<string>();

        // research
        public string Research;
        public float ResearchProgress = -1; // 0..1

        // threats and travel
        public int Hostiles = -1;
        public string HostileFaction;
        public int Wounded = -1;
        public int CaravanMembers = -1;
        public string CaravanEta;
        public string PausedContext;

        // DLC (null when the DLC is inactive or its integration disabled)
        public string RoyalTitle;
        public string Ideoligion;
        public string Xenotype;
        public string MonolithLevel;
        public int EntitiesContained = -1;
        public string Gravship;
        public string PlanetLayer;

        // detected activity (set by ActivityResolver)
        public ActivityKind Activity = ActivityKind.None;
        public string ActivityText;
        public string ActivityImageKey;   // set for external activities only
        public string ActivityExternalId; // "package:id" for external activities
        public bool ActivityHeuristic;

        public static string Num(int n) => n < 0 ? null : n.ToString(CultureInfo.InvariantCulture);
    }

    public enum ActivityCategory { Colony, Work, Military, Travel, Interface, Dlc }

    public enum ActivityKind
    {
        None,
        // colony
        NewSettlement, ExpandingColony, ManagingColony, Recovering,
        // work (heuristic: majority of colonist jobs)
        Construction, Research, Farming, Crafting, Mining, Hunting, Surgery, ManagingPrisoners, HandlingAnimals,
        // confirmed
        Trading, HostingVisitors,
        // military
        Defending, AttackingSettlement,
        // travel
        WorldMap, Caravan, LeavingPlanet,
        // DLC
        Psycasting, Ritual, Conversion, GeneWork, Mechanitor, AnomalyResearch, Gravship, Orbit, Shuttle,
        // supplied by another mod through the public API (identified by ActivityCandidate.ExternalId)
        External,
    }

    public sealed class ActivityInfo
    {
        public ActivityInfo(ActivityKind kind, ActivityCategory category, int priority, bool heuristic, string dlc = null)
        {
            Kind = kind; Category = category; Priority = priority; Heuristic = heuristic; Dlc = dlc;
        }

        public ActivityKind Kind { get; }
        public ActivityCategory Category { get; }
        public int Priority { get; }
        public bool Heuristic { get; }
        public string Dlc { get; }
        public string TextKey => "RimCord_Activity_" + Kind;

        private static readonly Dictionary<ActivityKind, ActivityInfo> All = new Dictionary<ActivityKind, ActivityInfo>();

        static ActivityInfo()
        {
            void Add(ActivityKind k, ActivityCategory c, int p, bool h, string dlc = null) => All[k] = new ActivityInfo(k, c, p, h, dlc);
            Add(ActivityKind.ManagingColony, ActivityCategory.Colony, 0, false);
            Add(ActivityKind.NewSettlement, ActivityCategory.Colony, 40, false);
            Add(ActivityKind.ExpandingColony, ActivityCategory.Colony, 35, false);
            Add(ActivityKind.Recovering, ActivityCategory.Colony, 45, false);
            Add(ActivityKind.Construction, ActivityCategory.Work, 20, true);
            Add(ActivityKind.Research, ActivityCategory.Work, 22, true);
            Add(ActivityKind.Farming, ActivityCategory.Work, 20, true);
            Add(ActivityKind.Crafting, ActivityCategory.Work, 20, true);
            Add(ActivityKind.Mining, ActivityCategory.Work, 20, true);
            Add(ActivityKind.Hunting, ActivityCategory.Work, 21, true);
            Add(ActivityKind.HandlingAnimals, ActivityCategory.Work, 19, true);
            Add(ActivityKind.ManagingPrisoners, ActivityCategory.Work, 23, true);
            Add(ActivityKind.Surgery, ActivityCategory.Work, 50, false);
            Add(ActivityKind.Trading, ActivityCategory.Colony, 60, false);
            Add(ActivityKind.HostingVisitors, ActivityCategory.Colony, 30, false);
            Add(ActivityKind.Defending, ActivityCategory.Military, 80, false);
            Add(ActivityKind.AttackingSettlement, ActivityCategory.Military, 85, false);
            Add(ActivityKind.WorldMap, ActivityCategory.Travel, 55, false);
            Add(ActivityKind.Caravan, ActivityCategory.Travel, 50, false);
            Add(ActivityKind.LeavingPlanet, ActivityCategory.Travel, 90, false);
            Add(ActivityKind.Psycasting, ActivityCategory.Dlc, 45, false, "Royalty");
            Add(ActivityKind.Shuttle, ActivityCategory.Dlc, 52, false, "Royalty");
            Add(ActivityKind.Ritual, ActivityCategory.Dlc, 65, false, "Ideology");
            Add(ActivityKind.Conversion, ActivityCategory.Dlc, 44, false, "Ideology");
            Add(ActivityKind.GeneWork, ActivityCategory.Dlc, 46, false, "Biotech");
            Add(ActivityKind.Mechanitor, ActivityCategory.Dlc, 24, true, "Biotech");
            Add(ActivityKind.AnomalyResearch, ActivityCategory.Dlc, 26, true, "Anomaly");
            Add(ActivityKind.Gravship, ActivityCategory.Dlc, 88, false, "Odyssey");
            Add(ActivityKind.Orbit, ActivityCategory.Dlc, 54, false, "Odyssey");
        }

        public static ActivityInfo Get(ActivityKind kind) => All.TryGetValue(kind, out var a) ? a : null;
        public static IEnumerable<ActivityInfo> Values => All.Values;
    }

    public struct ActivityCandidate
    {
        public ActivityKind Kind;
        public string Text;   // already localized display text (e.g. "Researching fabrication")
        // External activities only (Kind == External)
        public string ExternalId;
        public int Priority;
        public string ImageKey;
    }

    /// <summary>
    /// Picks the displayed activity from per-sample candidates. Applies category toggles, priority,
    /// a minimum display duration and hysteresis: a heuristic activity must be seen in
    /// <see cref="ConfirmSamples"/> consecutive samples before it can replace the current one.
    /// External activities (from the public API) are confirmed, carry their own priority and are identified by id.
    /// </summary>
    public sealed class ActivityResolver
    {
        private readonly IClock clock;
        private ActivityKind pendingKind = ActivityKind.None;
        private string pendingId;
        private int pendingSamples;
        private ActivityInfo currentInfo;

        public ActivityResolver(IClock clock) { this.clock = clock; }

        public double MinDisplaySeconds { get; set; } = 30;
        public int ConfirmSamples { get; set; } = 2;
        public Func<ActivityInfo, bool> IsEnabled { get; set; } = a => true;

        public ActivityKind Current { get; private set; } = ActivityKind.None;
        public string CurrentExternalId { get; private set; }
        public string CurrentImageKey { get; private set; }
        public string CurrentText { get; private set; }
        public double CurrentSince { get; private set; }

        public void Reset()
        {
            Current = ActivityKind.None;
            CurrentExternalId = null;
            CurrentImageKey = null;
            CurrentText = null;
            currentInfo = null;
            pendingKind = ActivityKind.None;
            pendingId = null;
            pendingSamples = 0;
        }

        private static bool Same(ActivityKind kind, string id, ActivityKind otherKind, string otherId)
            => kind == otherKind && (kind != ActivityKind.External || string.Equals(id, otherId, StringComparison.Ordinal));

        public bool Sample(IList<ActivityCandidate> candidates)
        {
            double now = clock.Now;
            ActivityCandidate best = default;
            ActivityInfo bestInfo = null;
            string currentTextInSample = null;
            string currentImageInSample = null;
            bool currentPresent = false;
            if (candidates != null)
            {
                foreach (var c in candidates)
                {
                    var info = c.Kind == ActivityKind.External
                        ? new ActivityInfo(ActivityKind.External, ActivityCategory.Colony, c.Priority, false)
                        : ActivityInfo.Get(c.Kind);
                    // External candidates were already checked against the activity switch and the integration's own settings.
                    if (info == null || (c.Kind != ActivityKind.External && !IsEnabled(info))) continue;
                    if (Same(c.Kind, c.ExternalId, Current, CurrentExternalId))
                    {
                        currentPresent = true; currentTextInSample = c.Text; currentImageInSample = c.ImageKey;
                    }
                    if (bestInfo == null || info.Priority > bestInfo.Priority) { best = c; bestInfo = info; }
                }
            }

            if (bestInfo == null)
            {
                pendingKind = ActivityKind.None;
                pendingId = null;
                pendingSamples = 0;
                if (Current != ActivityKind.None && now - CurrentSince >= MinDisplaySeconds)
                {
                    Reset();
                    CurrentSince = now;
                    return true;
                }
                return false;
            }

            if (Same(best.Kind, best.ExternalId, Current, CurrentExternalId))
            {
                pendingSamples = 0;
                pendingKind = ActivityKind.None;
                pendingId = null;
                bool changed = best.Text != CurrentText || best.ImageKey != CurrentImageKey;
                CurrentText = best.Text;
                CurrentImageKey = best.ImageKey;
                currentInfo = bestInfo;
                return changed;
            }

            if (Same(best.Kind, best.ExternalId, pendingKind, pendingId)) pendingSamples++;
            else { pendingKind = best.Kind; pendingId = best.ExternalId; pendingSamples = 1; }

            bool confirmed = !bestInfo.Heuristic || pendingSamples >= ConfirmSamples;
            bool outranks = currentInfo == null || bestInfo.Priority > currentInfo.Priority;
            bool currentExpired = now - CurrentSince >= MinDisplaySeconds;
            // Confirmed (non-heuristic) higher-priority activities interrupt at once; everything else
            // waits until the current activity has been shown for its minimum duration.
            bool canSwitch = confirmed && ((outranks && !bestInfo.Heuristic) || currentExpired);

            if (currentPresent && currentTextInSample != null) { CurrentText = currentTextInSample; CurrentImageKey = currentImageInSample; }
            if (!canSwitch) return false;

            Current = best.Kind;
            CurrentExternalId = best.Kind == ActivityKind.External ? best.ExternalId : null;
            CurrentImageKey = best.Kind == ActivityKind.External ? best.ImageKey : null;
            CurrentText = best.Text;
            currentInfo = bestInfo;
            CurrentSince = now;
            pendingKind = ActivityKind.None;
            pendingId = null;
            pendingSamples = 0;
            return true;
        }
    }
}
