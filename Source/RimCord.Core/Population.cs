using System;
using System.Collections.Generic;

namespace RimCord.Core
{
    public enum PopulationScope { CurrentMap, CurrentSettlement, Faction }

    public enum PopulationDisplay { Party, Text, Both, Hidden }

    public enum PawnRole { Colonist, Prisoner, Slave, Animal, Mechanoid }

    public enum PawnLocation { Map, Caravan, Elsewhere }

    public struct PawnRecord
    {
        public int Id;            // Thing.thingIDNumber: unique per pawn, used for de-duplication
        public PawnRole Role;
        public bool Child;
        public PawnLocation Location;
        public int MapId;         // valid when Location == Map
    }

    public sealed class PopulationCounts
    {
        public int Colonists, CaravanColonists, Prisoners, Slaves, Children, Animals, Mechanoids;
        public int TotalColonists;
    }

    public static class PopulationCounter
    {
        /// <summary>
        /// Counts pawns once each. A pawn reported by several sources (a map list and the faction-wide list,
        /// for example) is counted by its first record.
        /// </summary>
        /// <param name="scopeMapId">Map for CurrentMap scope, or the settlement map for CurrentSettlement scope.</param>
        public static PopulationCounts Count(IEnumerable<PawnRecord> pawns, PopulationScope scope, int scopeMapId)
        {
            var counts = new PopulationCounts();
            var seen = new HashSet<int>();
            foreach (var p in pawns)
            {
                if (!seen.Add(p.Id)) continue;
                if (p.Role == PawnRole.Colonist) counts.TotalColonists++;

                bool inScope = scope == PopulationScope.Faction || (p.Location == PawnLocation.Map && p.MapId == scopeMapId);
                if (!inScope) continue;

                switch (p.Role)
                {
                    case PawnRole.Colonist:
                        counts.Colonists++;
                        if (p.Location == PawnLocation.Caravan) counts.CaravanColonists++;
                        if (p.Child) counts.Children++;
                        break;
                    case PawnRole.Prisoner: counts.Prisoners++; break;
                    case PawnRole.Slave: counts.Slaves++; break;
                    case PawnRole.Animal: counts.Animals++; break;
                    case PawnRole.Mechanoid: counts.Mechanoids++; break;
                }
            }
            return counts;
        }
    }

    public enum TimestampMode { None, SinceLaunch, SinceColonyLoaded, ActivePlay, SinceActivity, SinceEvent }

    /// <summary>
    /// Elapsed-time anchors. Values are stable between updates so Discord's timer is not reset on every send.
    /// Wall-clock conversion uses a fixed offset taken at construction, so clock adjustments do not jitter the start.
    /// </summary>
    public sealed class TimestampTracker
    {
        private readonly IClock clock;
        private readonly double unixOffset;
        private readonly long launchUnix;
        private double? colonyLoadedAt;
        private double pausedTotal;
        private double? pausedSince;
        private double activitySince;

        public TimestampTracker(IClock clock, long nowUnix, long launchUnix)
        {
            this.clock = clock;
            unixOffset = nowUnix - clock.Now;
            this.launchUnix = launchUnix > 0 ? launchUnix : nowUnix;
            activitySince = clock.Now;
        }

        public long ToUnix(double clockSeconds) => (long)Math.Floor(unixOffset + clockSeconds);

        public void OnColonyLoaded(bool paused)
        {
            colonyLoadedAt = clock.Now;
            pausedTotal = 0;
            pausedSince = paused ? clock.Now : (double?)null;
            activitySince = clock.Now;
        }

        public void OnLeftColony()
        {
            colonyLoadedAt = null;
            pausedSince = null;
            pausedTotal = 0;
            activitySince = clock.Now;
        }

        public void OnPauseChanged(bool paused)
        {
            if (colonyLoadedAt == null) return;
            if (paused && pausedSince == null) pausedSince = clock.Now;
            else if (!paused && pausedSince != null)
            {
                pausedTotal += clock.Now - pausedSince.Value;
                pausedSince = null;
            }
        }

        public void OnActivityChanged() => activitySince = clock.Now;

        public long? Start(TimestampMode mode, PresenceEvent currentEvent)
        {
            if (mode == TimestampMode.None) return null;
            if (colonyLoadedAt == null) return launchUnix; // menus always show time since launch
            switch (mode)
            {
                case TimestampMode.SinceLaunch: return launchUnix;
                case TimestampMode.SinceColonyLoaded: return ToUnix(colonyLoadedAt.Value);
                case TimestampMode.ActivePlay:
                    // Discord cannot freeze a timer; hide it while paused and shift the start on resume.
                    if (pausedSince != null) return null;
                    return ToUnix(colonyLoadedAt.Value + pausedTotal);
                case TimestampMode.SinceActivity: return ToUnix(activitySince);
                case TimestampMode.SinceEvent:
                    if (currentEvent != null) return ToUnix(currentEvent.ActiveSince ?? currentEvent.CreatedAt);
                    return ToUnix(activitySince);
                default: return null;
            }
        }
    }

    public static class AssetRegistry
    {
        public const string Default = "rimworld";
        public const string Menu = "rimworld_menu";
        public const string Raid = "rimworld_raid";
        public const string MentalBreak = "rimworld_mentalbreak";

        public static bool ExtendedArtworkUploaded = false;

        public static readonly HashSet<string> Uploaded = new HashSet<string>(StringComparer.Ordinal)
        {
            Raid, MentalBreak, "cassandra", "phoebe", "randy", "random",
        };

        public static readonly string[] Extended =
        {
            // Not uploaded as art assets: Discord shows the application icon for these two keys until they are.
            Default, Menu,
            "emergency_fire", "emergency_cold", "emergency_heat", "emergency_starvation", "emergency_disease",
            "emergency_infestation", "emergency_manhunter", "emergency_power", "emergency_breach", "emergency_destroyed",
            "caravan", "worldmap", "trade", "research", "ship_launch",
            "season_spring", "season_summer", "season_fall", "season_winter",
            "biome_temperateforest", "biome_borealforest", "biome_tundra", "biome_icesheet", "biome_seaice",
            "biome_aridshrubland", "biome_desert", "biome_extremedesert", "biome_tropicalrainforest", "biome_tropicalswamp",
            "biome_temperateswamp", "biome_coldbog",
            "gravship", "orbit", "ritual", "psycast", "mechanitor", "monolith",
        };

        private static readonly HashSet<string> ExtendedSet = new HashSet<string>(Extended, StringComparer.Ordinal);

        public static bool IsAvailable(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return TextLimits.IsValidImage(key);
            return Uploaded.Contains(key) || (ExtendedArtworkUploaded && ExtendedSet.Contains(key));
        }

        public static string Resolve(string fallback, params string[] candidates)
        {
            foreach (var c in candidates)
                if (IsAvailable(c)) return c;
            return fallback;
        }

        public static string StorytellerKey(string defName)
        {
            string id = (defName ?? "").ToLowerInvariant();
            if (id.Contains("cassandra")) return "cassandra";
            if (id.Contains("phoebe")) return "phoebe";
            if (id.Contains("randy")) return "randy";
            return "random";
        }

        public static string BiomeKey(string biomeDefName) => string.IsNullOrEmpty(biomeDefName) ? null : "biome_" + biomeDefName.ToLowerInvariant();

        public static string SeasonKey(string seasonId) => string.IsNullOrEmpty(seasonId) ? null : "season_" + seasonId.ToLowerInvariant();
    }
}
