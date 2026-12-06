using System;
using System.Collections.Generic;
using RimCord.Core;
using RimCord.Presence;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI.Group;

namespace RimCord.Integrations
{
    internal static class DlcIntegrations
    {
        private static readonly Dictionary<string, int> failures = new Dictionary<string, int>();
        private const int MaxFailures = 3;

        public static bool IsActive(string dlc)
        {
            switch (dlc)
            {
                case "Royalty": return ModsConfig.RoyaltyActive;
                case "Ideology": return ModsConfig.IdeologyActive;
                case "Biotech": return ModsConfig.BiotechActive;
                case "Anomaly": return ModsConfig.AnomalyActive;
                case "Odyssey": return ModsConfig.OdysseyActive;
                default: return false;
            }
        }

        public static bool IsRunning(string dlc, PresenceConfig cfg)
            => IsActive(dlc) && cfg.IsDlcEnabled(dlc) && (!failures.TryGetValue(dlc, out int n) || n < MaxFailures);

        public static string Status(string dlc, PresenceConfig cfg)
        {
            if (!IsActive(dlc)) return "RimCord_Dlc_NotActive";
            if (!cfg.IsDlcEnabled(dlc)) return "RimCord_Dlc_Disabled";
            if (failures.TryGetValue(dlc, out int n) && n >= MaxFailures) return "RimCord_Dlc_Failed";
            return "RimCord_Dlc_Running";
        }

        private static void Run(string dlc, PresenceConfig cfg, Action action)
        {
            if (!IsRunning(dlc, cfg)) return;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failures.TryGetValue(dlc, out int n);
                failures[dlc] = n + 1;
                RimCordLogger.Exception("dlc:" + dlc, ex);
                if (n + 1 >= MaxFailures) RimCordLogger.Warning("dlc-off:" + dlc, dlc + " integration disabled for this session after repeated errors.");
            }
        }

        public static void Collect(GameSnapshot s, PresenceConfig cfg, Map settlement)
        {
            s.RoyalTitle = s.Ideoligion = s.Xenotype = s.MonolithLevel = s.Gravship = s.PlanetLayer = null;
            s.EntitiesContained = -1;

            Run("Royalty", cfg, () =>
            {
                RoyalTitle best = null;
                Pawn holder = null;
                foreach (var p in PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists)
                {
                    var title = p.royalty?.MostSeniorTitle;
                    if (title != null && (best == null || title.def.seniority > best.def.seniority)) { best = title; holder = p; }
                }
                s.RoyalTitle = best?.def.GetLabelCapFor(holder);
            });

            Run("Ideology", cfg, () => s.Ideoligion = Faction.OfPlayer.ideos?.PrimaryIdeo?.name);

            Run("Biotech", cfg, () =>
            {
                if (settlement == null) return;
                var counts = new Dictionary<string, int>();
                string top = null;
                int topCount = 0;
                foreach (var p in settlement.mapPawns.FreeColonistsSpawned)
                {
                    string label = p.genes?.XenotypeLabelCap;
                    if (string.IsNullOrEmpty(label)) continue;
                    counts.TryGetValue(label, out int n);
                    counts[label] = ++n;
                    if (n > topCount) { top = label; topCount = n; }
                }
                s.Xenotype = top;
            });

            Run("Anomaly", cfg, () =>
            {
                var anomaly = Find.Anomaly;
                if (anomaly?.LevelDef != null && anomaly.Level > 0) s.MonolithLevel = anomaly.LevelDef.LabelCap;
                int contained = 0;
                foreach (var map in Find.Maps)
                {
                    if (!map.IsPlayerHome) continue;
                    foreach (var platform in map.listerBuildings.AllBuildingsColonistOfClass<Building_HoldingPlatform>())
                        if (platform.HeldPawn != null) contained++;
                }
                s.EntitiesContained = contained;
            });

            Run("Odyssey", cfg, () =>
            {
                var map = Find.CurrentMap ?? settlement;
                if (map == null) return;
                if (GravshipUtility.TryGetNameOfGravshipOnMap(map, out string name)) s.Gravship = name;
                var layer = map.Tile.LayerDef;
                if (layer != null && layer.isSpace) s.PlanetLayer = layer.LabelCap;
            });
        }

        public static void SampleActivities(GameSnapshot s, PresenceConfig cfg, Map current, Map settlement, List<ActivityCandidate> output)
        {
            var loc = RimWorldLocalizer.Instance;
            void Add(ActivityKind kind, string text = null) => output.Add(new ActivityCandidate { Kind = kind, Text = text ?? loc.T("RimCord_Activity_" + kind) });
            var map = current ?? settlement;

            Run("Royalty", cfg, () =>
            {
                if (map != null)
                    foreach (var p in map.mapPawns.FreeColonistsSpawned)
                        if (p.CurJob?.ability?.def != null && p.CurJob.ability.def.IsPsycast) { Add(ActivityKind.Psycasting); break; }
                foreach (var t in Find.WorldObjects.TravellingTransporters)
                    if (t.Faction == Faction.OfPlayer) { Add(ActivityKind.Shuttle); break; }
            });

            // Rituals, celebrations and royal bestowing ceremonies are all LordJob_Ritual.
            if (map != null && (IsRunning("Ideology", cfg) || IsRunning("Royalty", cfg)))
            {
                Run(IsRunning("Ideology", cfg) ? "Ideology" : "Royalty", cfg, () =>
                {
                    foreach (var lord in map.lordManager.lords)
                    {
                        if (lord?.LordJob is LordJob_Ritual ritual && lord.ownedPawns.Count > 0)
                        {
                            string label = ritual.RitualLabel;
                            Add(ActivityKind.Ritual, string.IsNullOrEmpty(label) ? null : loc.T("RimCord_Activity_Ritual_Named", label.CapitalizeFirst()));
                            break;
                        }
                    }
                });
            }

            Run("Ideology", cfg, () =>
            {
                if (map == null) return;
                foreach (var p in map.mapPawns.FreeColonistsSpawned)
                {
                    string job = p.CurJob?.def?.defName;
                    if (job == "Convert" || job == "PrisonerConvert") { Add(ActivityKind.Conversion); break; }
                }
            });

            Run("Biotech", cfg, () =>
            {
                if (map == null || !map.IsPlayerHome) return;
                foreach (var b in map.listerBuildings.AllBuildingsColonistOfClass<Building_GeneExtractor>())
                    if (b.innerContainer != null && b.innerContainer.Count > 0) { Add(ActivityKind.GeneWork, loc.T("RimCord_Activity_GeneExtraction")); return; }
                foreach (var b in map.listerBuildings.AllBuildingsColonistOfClass<Building_GeneAssembler>())
                    if (b.Working) { Add(ActivityKind.GeneWork, loc.T("RimCord_Activity_GeneAssembly")); return; }
                foreach (var p in map.mapPawns.FreeColonistsSpawned)
                {
                    string job = p.CurJob?.def?.defName;
                    if (job == "ImplantXenogerm" || job == "AbsorbXenogerm") { Add(ActivityKind.GeneWork, loc.T("RimCord_Activity_GeneImplant")); return; }
                }
                foreach (var b in map.listerBuildings.AllBuildingsColonistOfClass<Building_MechGestator>())
                    if (b.GestatingMech != null) { Add(ActivityKind.Mechanitor); return; }
            });

            Run("Anomaly", cfg, () =>
            {
                if (map == null) return;
                foreach (var p in map.mapPawns.FreeColonistsSpawned)
                {
                    string job = p.CurJob?.def?.defName;
                    if (job != null && job.StartsWith("Study", StringComparison.Ordinal)) { Add(ActivityKind.AnomalyResearch); return; }
                }
            });

            Run("Odyssey", cfg, () =>
            {
                foreach (var wo in Find.WorldObjects.AllWorldObjects)
                {
                    if ((wo is Gravship || wo is GravshipLaunch) && wo.Faction == Faction.OfPlayer) { Add(ActivityKind.Gravship); return; }
                }
                if (map != null && map.Tile.LayerDef != null && map.Tile.LayerDef.isSpace) Add(ActivityKind.Orbit);
            });
        }
    }
}
