using System;
using System.Collections.Generic;
using RimCord.Core;
using RimCord.Presence;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCord.GameState
{
    internal static class GameStateCollector
    {
        private static readonly List<PawnRecord> records = new List<PawnRecord>(128);
        private static int cachedModCount = -1;
        private static List<string> cachedDlcs;

        public static UiContext DetectUi()
        {
            var state = Current.ProgramState;
            if (state == ProgramState.Playing)
                return Current.Game?.gameEnder != null && Current.Game.gameEnder.gameEnding ? UiContext.GameOver : UiContext.InGame;
            if (state == ProgramState.MapInitializing || LongEventHandler.AnyEventNowOrWaiting) return UiContext.Loading;

            var ws = Find.WindowStack;
            if (ws == null) return UiContext.MainMenu;
            if (ws.IsOpen(typeof(Page_ModsConfig))) return UiContext.ModsConfig;
            if (ws.IsOpen(typeof(Page_CreateWorldParams))) return UiContext.CreatingWorld;
            if (ws.IsOpen(typeof(Page_SelectStartingSite))) return UiContext.SelectingSite;
            if (ws.IsOpen(typeof(Page_ConfigureStartingPawns))) return UiContext.CreatingColonists;
            if (ws.IsOpen(typeof(Page_SelectScenario)) || ws.IsOpen(typeof(Page_SelectStoryteller))) return UiContext.StartingColony;
            return UiContext.MainMenu;
        }

        public static void CollectInterface(GameSnapshot s)
        {
            s.GameVersion = VersionControl.CurrentVersionString;
            if (cachedModCount < 0)
            {
                int count = 0;
                foreach (var mod in ModsConfig.ActiveModsInLoadOrder)
                    if (mod != null && !mod.Official) count++;
                cachedModCount = count;
                cachedDlcs = new List<string>();
                if (ModsConfig.RoyaltyActive) cachedDlcs.Add("Royalty");
                if (ModsConfig.IdeologyActive) cachedDlcs.Add("Ideology");
                if (ModsConfig.BiotechActive) cachedDlcs.Add("Biotech");
                if (ModsConfig.AnomalyActive) cachedDlcs.Add("Anomaly");
                if (ModsConfig.OdysseyActive) cachedDlcs.Add("Odyssey");
            }
            s.ModCount = cachedModCount;
            s.Dlcs = cachedDlcs;
        }

        public static Map SettlementMap(Map current, Map lastHome)
        {
            if (current != null && current.IsPlayerHome) return current;
            if (lastHome != null && Find.Maps.Contains(lastHome) && lastHome.IsPlayerHome) return lastHome;
            foreach (var m in Find.Maps)
                if (m.IsPlayerHome) return m;
            return null;
        }

        public static void CollectWorld(GameSnapshot s, Map current, Map settlement)
        {
            var loc = RimWorldLocalizer.Instance;
            s.WorldView = WorldRendererUtility.WorldRendered;
            s.FactionName = Faction.OfPlayer?.Name;
            s.ColonyName = settlement?.Parent is Settlement st ? st.Name : settlement?.Parent?.LabelCap;
            int settlements = 0;
            foreach (var settlementObj in Find.WorldObjects.Settlements)
                if (settlementObj.Faction == Faction.OfPlayer) settlements++;
            s.Settlements = settlements;

            var map = current ?? settlement;
            var tm = Find.TickManager;
            s.DaysSurvived = tm.TicksGame / GenDate.TicksPerDay;
            if (map != null)
            {
                float longitude = Find.WorldGrid.LongLatOf(map.Tile).x;
                s.Year = GenDate.Year(tm.TicksAbs, longitude);
                s.Quadrum = GenDate.Quadrum(tm.TicksAbs, longitude).Label();
                s.Day = GenLocalDate.DayOfQuadrum(map) + 1;
                Season season = GenLocalDate.Season(map);
                s.Season = season.LabelCap();
                s.SeasonId = SeasonId(season);
                s.Biome = map.Biome?.LabelCap;
                s.BiomeDefName = map.Biome?.defName;
                float temp = map.mapTemperature.OutdoorTemp;
                s.TemperatureC = temp;
                s.TemperatureText = temp.ToStringTemperature("F0");
                s.Weather = map.weatherManager?.curWeather?.LabelCap;
            }
            else
            {
                s.Year = GenDate.Year(tm.TicksAbs, 0f);
                s.Quadrum = GenDate.Quadrum(tm.TicksAbs, 0f).Label();
                s.Day = -1;
                s.Season = s.SeasonId = s.Biome = s.BiomeDefName = s.TemperatureText = s.Weather = null;
                s.TemperatureC = null;
            }

            var storyteller = Find.Storyteller;
            s.Storyteller = storyteller?.def?.LabelCap;
            s.StorytellerDefName = storyteller?.def?.defName;
            s.Difficulty = storyteller?.difficultyDef?.LabelCap;

            var project = Find.ResearchManager?.GetProject();
            s.Research = project?.LabelCap;
            s.ResearchProgress = project != null ? project.ProgressPercent : -1f;

            CollectCaravan(s, loc);
            s.PausedContext = tm.Paused ? PausedContext(map) : null;
        }

        private static string SeasonId(Season season)
        {
            switch (season)
            {
                case Season.Spring: return "spring";
                case Season.Summer: case Season.PermanentSummer: return "summer";
                case Season.Fall: return "fall";
                case Season.Winter: case Season.PermanentWinter: return "winter";
                default: return null;
            }
        }

        private static void CollectCaravan(GameSnapshot s, ILocalizer loc)
        {
            s.CaravanMembers = -1;
            s.CaravanEta = null;
            Caravan best = null;
            foreach (var caravan in Find.WorldObjects.Caravans)
            {
                if (!caravan.IsPlayerControlled || caravan.pather == null || !caravan.pather.Moving) continue;
                if (best == null || caravan.PawnsListForReading.Count > best.PawnsListForReading.Count) best = caravan;
            }
            if (best == null) return;
            int colonists = 0;
            foreach (var p in best.PawnsListForReading) if (p.IsColonist) colonists++;
            s.CaravanMembers = colonists;
            int ticks = CaravanArrivalTimeEstimator.EstimatedTicksToArrive(best, true);
            if (ticks > 0)
            {
                s.CaravanEta = ticks >= GenDate.TicksPerDay
                    ? loc.Count("RimCord_Count_DaysRemaining", (int)Math.Ceiling(ticks / (double)GenDate.TicksPerDay))
                    : loc.Count("RimCord_Count_HoursRemaining", Math.Max(1, ticks / GenDate.TicksPerHour));
            }
        }

        private static bool HasRevealedPawn(Verse.AI.Group.Lord lord, Map map)
        {
            foreach (var p in lord.ownedPawns)
            {
                if (p == null || !p.Spawned || p.Dead || p.Position.Fogged(map)) continue;
                var dormant = p.GetComp<CompCanBeDormant>();
                if (dormant != null && !dormant.Awake) continue;
                return true;
            }
            return false;
        }

        private static string PausedContext(Map map)
        {
            var loc = RimWorldLocalizer.Instance;
            if (map == null) return loc.T("RimCord_Paused_Planning");

            foreach (var lord in map.lordManager.lords)
            {
                if (lord?.faction == null || !lord.faction.HostileTo(Faction.OfPlayer) || lord.LordJob == null || lord.ownedPawns.Count == 0) continue;
                if (!HasRevealedPawn(lord, map)) continue; // dormant ancient dangers and fogged raiders are not a known threat yet
                string job = lord.LordJob.GetType().Name;
                if (job.IndexOf("Siege", StringComparison.OrdinalIgnoreCase) >= 0) return loc.T("RimCord_Paused_Raid_Siege");
                if (job.IndexOf("Sapper", StringComparison.OrdinalIgnoreCase) >= 0 || job.IndexOf("Breach", StringComparison.OrdinalIgnoreCase) >= 0)
                    return loc.T("RimCord_Paused_Raid_Sappers");
                if (lord.faction == Faction.OfMechanoids) return loc.T("RimCord_Paused_Raid_Mechanoid");
                if (job.IndexOf("Assault", StringComparison.OrdinalIgnoreCase) >= 0) return loc.T("RimCord_Paused_Raid_Assault");
            }

            foreach (var condition in map.gameConditionManager.ActiveConditions)
            {
                if (condition?.def == null) continue;
                switch (condition.def.defName)
                {
                    case "SolarFlare": return loc.T("RimCord_Paused_SolarFlare");
                    case "ToxicFallout": case "ToxicSpewer": return loc.T("RimCord_Paused_ToxicFallout");
                    case "Eclipse": return loc.T("RimCord_Paused_Eclipse");
                    case "Aurora": return loc.T("RimCord_Paused_Aurora");
                    case "HeatWave": return loc.T("RimCord_Paused_HeatWave");
                    case "ColdSnap": return loc.T("RimCord_Paused_ColdSnap");
                    case "VolcanicWinter": return loc.T("RimCord_Paused_VolcanicWinter");
                    case "Flashstorm": return loc.T("RimCord_Paused_Flashstorm");
                }
                if (!condition.Permanent) return loc.T("RimCord_Paused_Condition_Generic", condition.LabelCap);
            }

            foreach (var ship in map.passingShipManager.passingShips)
                if (ship is TradeShip trade && trade.CanTradeNow) return loc.T("RimCord_Paused_OrbitalTrader");

            int hour = GenLocalDate.HourOfDay(map);
            if (hour >= 22 || hour < 5) return loc.T("RimCord_Paused_NightShift");

            var weather = map.weatherManager?.curWeather;
            if (weather != null)
            {
                if (weather.snowRate > 0f) return loc.T("RimCord_Paused_Snow");
                if (weather.rainRate > 0f) return loc.T("RimCord_Paused_Rain");
            }
            return loc.T("RimCord_Paused_Planning");
        }

        public static void CollectPopulation(GameSnapshot s, PopulationScope scope, Map current, Map settlement)
        {
            records.Clear();
            foreach (var map in Find.Maps)
            {
                var mp = map.mapPawns;
                foreach (var p in mp.FreeColonists) Add(p, p.IsSlave ? PawnRole.Slave : PawnRole.Colonist, PawnLocation.Map, map);
                foreach (var p in mp.SlavesOfColonySpawned) Add(p, PawnRole.Slave, PawnLocation.Map, map);
                foreach (var p in mp.PrisonersOfColony) Add(p, PawnRole.Prisoner, PawnLocation.Map, map);
                foreach (var p in mp.SpawnedColonyAnimals) Add(p, PawnRole.Animal, PawnLocation.Map, map);
                foreach (var p in mp.SpawnedColonyMechs) Add(p, PawnRole.Mechanoid, PawnLocation.Map, map);
            }
            foreach (var caravan in Find.WorldObjects.Caravans)
            {
                if (!caravan.IsPlayerControlled) continue;
                foreach (var p in caravan.PawnsListForReading)
                {
                    PawnRole role;
                    if (p.IsColonist) role = p.IsSlave ? PawnRole.Slave : PawnRole.Colonist;
                    else if (p.IsPrisonerOfColony) role = PawnRole.Prisoner;
                    else if (p.RaceProps.IsMechanoid) role = PawnRole.Mechanoid;
                    else if (p.RaceProps.Animal) role = PawnRole.Animal;
                    else continue;
                    Add(p, role, PawnLocation.Caravan, null);
                }
            }
            // Colonists in transport pods, shuttles and other off-map containers.
            foreach (var p in PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists)
                Add(p, p.IsSlave ? PawnRole.Slave : PawnRole.Colonist, PawnLocation.Elsewhere, null);

            Map scopeMap = scope == PopulationScope.CurrentMap ? current : settlement;
            var counts = PopulationCounter.Count(records, scope, scopeMap?.uniqueID ?? int.MinValue);
            s.Colonists = counts.Colonists;
            s.TotalColonists = counts.TotalColonists;
            s.CaravanColonists = counts.CaravanColonists;
            s.Prisoners = counts.Prisoners;
            s.Slaves = counts.Slaves;
            s.Children = counts.Children;
            s.Animals = counts.Animals;
            s.Mechanoids = counts.Mechanoids;
        }

        private static void Add(Pawn p, PawnRole role, PawnLocation location, Map map)
        {
            if (p == null || p.Dead) return;
            records.Add(new PawnRecord
            {
                Id = p.thingIDNumber,
                Role = role,
                Child = p.RaceProps.Humanlike && p.DevelopmentalStage != DevelopmentalStage.Adult,
                Location = location,
                MapId = map?.uniqueID ?? int.MinValue,
            });
        }

        public static void CollectExpensive(GameSnapshot s, PopulationScope scope, Map settlement)
        {
            float wealth = 0;
            bool any = false;
            foreach (var map in Find.Maps)
            {
                if (!map.IsPlayerHome) continue;
                if (scope != PopulationScope.Faction && map != settlement) continue;
                wealth += map.wealthWatcher.WealthTotal;
                any = true;
            }
            s.Wealth = any ? wealth : -1;
            s.WealthText = any ? wealth.ToStringMoney("F0") : null;

            float mood = 0;
            int n = 0;
            var map2 = settlement;
            if (map2 != null)
            {
                foreach (var p in map2.mapPawns.FreeColonistsSpawned)
                {
                    var need = p.needs?.mood;
                    if (need == null) continue;
                    mood += need.CurLevelPercentage;
                    n++;
                }
            }
            s.Mood = n > 0 ? mood / n * 100f : -1;
        }
    }
}
