using System;
using System.Collections.Generic;
using RimCord.Core;
using RimCord.Integrations;
using RimCord.Presence;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimCord.GameState
{
    internal static class ActivityDetector
    {
        private const float HeuristicShare = 0.3f;
        private static readonly Dictionary<ActivityKind, int> workCounts = new Dictionary<ActivityKind, int>();

        public static void Sample(GameSnapshot s, PresenceConfig cfg, Map current, Map settlement, List<ActivityCandidate> output)
        {
            output.Clear();
            var loc = RimWorldLocalizer.Instance;
            if (!s.InGame) return;

            void Add(ActivityKind kind, string text = null) => output.Add(new ActivityCandidate { Kind = kind, Text = text ?? loc.T("RimCord_Activity_" + kind) });

            Add(ActivityKind.ManagingColony);

            if (ShipCountdown.CountingDown) Add(ActivityKind.LeavingPlanet);
            if (TradeSession.Active || Find.WindowStack.IsOpen(typeof(Dialog_Trade))) Add(ActivityKind.Trading);
            if (s.WorldView) Add(ActivityKind.WorldMap);
            if (s.CaravanMembers > 0 && (s.WorldView || settlement == null)) Add(ActivityKind.Caravan);
            if (s.Hostiles > 0 && !string.IsNullOrEmpty(s.HostileFaction)) Add(ActivityKind.Defending, loc.T("RimCord_Activity_Defending_Faction", s.HostileFaction));
            else if (s.Hostiles > 0) Add(ActivityKind.Defending);
            else if (s.Wounded > 0) Add(ActivityKind.Recovering);

            if (current != null && !current.IsPlayerHome && current.Parent is Settlement target && target.Faction != null && target.Faction != Faction.OfPlayer)
                Add(ActivityKind.AttackingSettlement, loc.T("RimCord_Activity_AttackingSettlement_Named", target.LabelCap));

            if (settlement != null)
            {
                int ageTicks = Find.TickManager.TicksGame - settlement.generationTick;
                if (ageTicks < GenDate.TicksPerDay * 3) Add(s.Settlements > 1 ? ActivityKind.ExpandingColony : ActivityKind.NewSettlement);
                if (HasVisitors(settlement)) Add(ActivityKind.HostingVisitors);
            }

            var workMap = current != null && current.IsPlayerHome ? current : settlement;
            if (workMap != null) SampleWork(s, cfg, workMap, Add);

            DlcIntegrations.SampleActivities(s, cfg, current, settlement, output);
        }

        private static bool HasVisitors(Map map)
        {
            foreach (var lord in map.lordManager.lords)
            {
                var f = lord?.faction;
                if (f == null || f == Faction.OfPlayer || f.HostileTo(Faction.OfPlayer) || lord.ownedPawns.Count == 0) continue;
                if (f.def.humanlikeFaction) return true;
            }
            return false;
        }

        private static void SampleWork(GameSnapshot s, PresenceConfig cfg, Map map, Action<ActivityKind, string> add)
        {
            workCounts.Clear();
            int awake = 0;
            bool surgery = false;
            foreach (var p in map.mapPawns.FreeColonistsSpawned)
            {
                if (p.Downed || !p.Awake()) continue;
                awake++;
                var job = p.CurJob;
                if (job == null) continue;
                if (job.bill?.recipe != null && job.bill.recipe.IsSurgery) surgery = true;
                var kind = KindFor(job.workGiverDef?.workType);
                if (kind == ActivityKind.None) continue;
                workCounts.TryGetValue(kind, out int n);
                workCounts[kind] = n + 1;
            }
            var loc = RimWorldLocalizer.Instance;
            if (surgery) add(ActivityKind.Surgery, null);
            if (awake == 0) return;
            foreach (var kv in workCounts)
            {
                if (kv.Value < Math.Max(1f, awake * HeuristicShare)) continue;
                string text = null;
                if (kv.Key == ActivityKind.Research && !string.IsNullOrEmpty(s.Research))
                    text = loc.T("RimCord_Activity_Research_Project", s.Research);
                else if (kv.Key == ActivityKind.Construction && ModsConfig.OdysseyActive && cfg.IsDlcEnabled("Odyssey") && GravshipUtility.PlayerHasGravEngine(map))
                    text = loc.T("RimCord_Activity_GravshipConstruction");
                add(kv.Key, text);
            }
        }

        private static ActivityKind KindFor(WorkTypeDef workType)
        {
            if (workType == null) return ActivityKind.None;
            switch (workType.defName)
            {
                case "Construction": return ActivityKind.Construction;
                case "Growing":
                case "PlantCutting": return ActivityKind.Farming;
                case "Mining": return ActivityKind.Mining;
                case "Hunting": return ActivityKind.Hunting;
                case "Research": return ActivityKind.Research;
                case "Crafting":
                case "Smithing":
                case "Tailoring":
                case "Art": return ActivityKind.Crafting;
                case "Warden": return ActivityKind.ManagingPrisoners;
                case "Handling": return ActivityKind.HandlingAnimals;
                default: return ActivityKind.None;
            }
        }
    }
}
