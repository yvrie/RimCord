using System;
using System.Collections.Generic;
using RimCord.Core;
using RimCord.Presence;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace RimCord.GameState
{
    internal sealed class EmergencyMonitor
    {
        private const int OnSamples = 2;
        private const int OffSamples = 2;

        private sealed class Flag
        {
            public int On, Off;
            public bool Active;
        }

        private readonly Dictionary<string, Flag> flags = new Dictionary<string, Flag>();
        private readonly HashSet<string> seen = new HashSet<string>();
        private readonly List<string> keysBuffer = new List<string>();
        private readonly Dictionary<Faction, int> factionCounts = new Dictionary<Faction, int>();
        private readonly HashSet<Map> mapsBuffer = new HashSet<Map>();

        public void Reset() => flags.Clear();

        public void Audit(EventScheduler scheduler, PresenceConfig cfg, GameSnapshot s, Map current)
        {
            var loc = RimWorldLocalizer.Instance;
            seen.Clear();
            int hostiles = 0, wounded = 0;
            string hostileFaction = null;

            mapsBuffer.Clear();
            foreach (var m in Find.Maps) if (m.IsPlayerHome) mapsBuffer.Add(m);
            if (current != null) mapsBuffer.Add(current);

            foreach (var map in mapsBuffer)
            {
                string id = map.uniqueID.ToString();
                ScanThreats(map, out int raiders, out int manhunters, out int insects, out int entities, out Faction faction);
                hostiles += raiders + manhunters + insects + entities;
                if (faction != null && hostileFaction == null) hostileFaction = faction.Name;

                if (raiders > 0)
                {
                    string title = faction != null ? loc.T("RimCord_Activity_Defending_Faction", faction.Name) : loc.T("RimCord_Activity_Defending");
                    Observe(scheduler, cfg, "raid:" + id, EventCategory.Raid, title, loc.T("RimCord_Activity_Defending"), true, AssetRegistry.Raid, confirmed: true);
                }
                if (manhunters > 0) Observe(scheduler, cfg, "manhunter:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_Manhunter"), null, false, "emergency_manhunter", true);
                if (insects > 0) Observe(scheduler, cfg, "infestation:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_Infestation"), null, false, "emergency_infestation", true);
                if (entities > 0 && ModsConfig.AnomalyActive && cfg.IsDlcEnabled("Anomaly"))
                    Observe(scheduler, cfg, "breach:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_Breach"), null, false, "emergency_breach", true);

                if (!map.IsPlayerHome) continue;

                if (map.fireWatcher.LargeFireDangerPresent)
                    Observe(scheduler, cfg, "fire:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_Fire"), null, false, "emergency_fire", false);

                int colonists = 0, starving = 0, sick = 0, cold = 0, hot = 0, downed = 0;
                foreach (var p in map.mapPawns.FreeColonistsSpawned)
                {
                    colonists++;
                    var health = p.health;
                    if (health.Downed || health.hediffSet.BleedRateTotal > 0.3f) downed++;
                    if (health.hediffSet.GetFirstHediffOfDef(HediffDefOf.Malnutrition) != null) starving++;
                    var hypo = health.hediffSet.GetFirstHediffOfDef(HediffDefOf.Hypothermia);
                    if (hypo != null && hypo.Severity >= 0.2f) cold++;
                    var heat = health.hediffSet.GetFirstHediffOfDef(HediffDefOf.Heatstroke);
                    if (heat != null && heat.Severity >= 0.2f) hot++;
                    foreach (var h in health.hediffSet.hediffs)
                    {
                        if (h.def.makesSickThought && h.Visible) { sick++; break; }
                    }

                    if (p.InMentalState && p.MentalStateDef != null)
                    {
                        string state = p.MentalStateDef.LabelCap;
                        Observe(scheduler, cfg, "mental:" + p.thingIDNumber, EventCategory.MentalBreak,
                            loc.T("RimCord_Event_MentalBreak", p.LabelShortCap, state),
                            loc.T("RimCord_Event_MentalBreak", loc.T("RimCord_Anon_PawnNames"), state), true, AssetRegistry.MentalBreak, true);
                    }
                }
                wounded += downed;

                if (starving > 0)
                    Observe(scheduler, cfg, "starvation:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_Starvation"), null, false, "emergency_starvation", false, offset: EventPriority.Severe);
                else if (colonists > 0 && map.resourceCounter.TotalHumanEdibleNutrition < colonists * 1.6f * 2f)
                    Observe(scheduler, cfg, "food:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_FoodShortage"), null, false, "emergency_starvation", false, offset: EventPriority.Chronic);

                float outdoor = map.mapTemperature.OutdoorTemp;
                if (cold > 0 || outdoor <= -25f)
                    Observe(scheduler, cfg, "cold:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_Cold"), null, false, "emergency_cold", false, offset: EventPriority.Chronic);
                else if (hot > 0 || outdoor >= 45f)
                    Observe(scheduler, cfg, "heat:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_Heat"), null, false, "emergency_heat", false, offset: EventPriority.Chronic);

                if (sick >= 2 || (colonists > 0 && sick * 3 >= colonists && sick > 0))
                    Observe(scheduler, cfg, "disease:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_Disease"), null, false, "emergency_disease", false, offset: EventPriority.Severe);

                if (downed > 0 && raiders == 0)
                    Observe(scheduler, cfg, "injuries:" + id, EventCategory.Emergency, loc.Count("RimCord_Emergency_Injuries", downed), null, false, null, false, offset: EventPriority.Severe);

                foreach (var prisoner in map.mapPawns.PrisonersOfColony)
                {
                    if (prisoner.Spawned && PrisonBreakUtility.IsPrisonBreaking(prisoner))
                    {
                        Observe(scheduler, cfg, "prisonbreak:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_PrisonBreak"), null, false, null, true);
                        break;
                    }
                }

                if (HasPowerShortage(map))
                    Observe(scheduler, cfg, "power:" + id, EventCategory.Emergency, loc.T("RimCord_Emergency_Power"), null, false, "emergency_power", false, offset: EventPriority.Chronic);

                foreach (var condition in map.gameConditionManager.ActiveConditions)
                    ObserveCondition(scheduler, cfg, condition);
            }

            if (Find.World?.gameConditionManager != null)
                foreach (var condition in Find.World.gameConditionManager.ActiveConditions)
                    ObserveCondition(scheduler, cfg, condition);

            // Colony destroyed: no free colonists anywhere while a game is running.
            if (s.TotalColonists == 0 || s.Ui == UiContext.GameOver)
                Observe(scheduler, cfg, "destroyed", EventCategory.ColonyDestroyed, loc.T("RimCord_Event_ColonyDestroyed"), null, false, "emergency_destroyed", true);

            s.Hostiles = hostiles;
            s.HostileFaction = hostileFaction;
            s.Wounded = wounded;

            Settle(scheduler);
        }

        private void ObserveCondition(EventScheduler scheduler, PresenceConfig cfg, GameCondition condition)
        {
            if (condition?.def == null || condition.Permanent || condition.Expired) return;
            Observe(scheduler, cfg, "condition:" + condition.def.defName, EventCategory.Condition, condition.LabelCap, null, false, null, true);
        }

        private static bool HasPowerShortage(Map map)
        {
            foreach (var net in map.powerNetManager.AllNetsListForReading)
            {
                if (net == null || !net.hasPowerSource) continue;
                if (net.CurrentEnergyGainRate() < 0f && net.CurrentStoredEnergy() < 1f) return true;
            }
            return false;
        }

        private void ScanThreats(Map map, out int raiders, out int manhunters, out int insects, out int entities, out Faction topFaction)
        {
            raiders = manhunters = insects = entities = 0;
            topFaction = null;
            factionCounts.Clear();
            foreach (var target in map.attackTargetsCache.TargetsHostileToColony)
            {
                if (!(target.Thing is Pawn p) || p.Dead || p.Downed) continue;
                if (!GenHostility.IsActiveThreatToPlayer(target, false)) continue;
                if (p.InMentalState && (p.MentalStateDef == MentalStateDefOf.Manhunter || p.MentalStateDef == MentalStateDefOf.ManhunterPermanent))
                {
                    manhunters++;
                    continue;
                }
                var f = p.Faction;
                if (f == null || f == Faction.OfPlayer) continue; // a berserk colonist is a mental break, not a raider
                if (f == Faction.OfInsects) { insects++; continue; }
                if (ModsConfig.AnomalyActive && f == Faction.OfEntities) { entities++; continue; }
                raiders++;
                factionCounts.TryGetValue(f, out int n);
                factionCounts[f] = n + 1;
            }
            int best = 0;
            foreach (var kv in factionCounts)
                if (kv.Value > best) { best = kv.Value; topFaction = kv.Key; }
        }

        private void Observe(EventScheduler scheduler, PresenceConfig cfg, string key, string category, string title, string genericTitle,
            bool mayContainNames, string image, bool confirmed, int offset = 0)
        {
            // A disabled category must not count as "seen": otherwise an event posted earlier is never resolved
            // and keeps blocking lower-priority events while hidden.
            if (!cfg.IsEventCategoryEnabled(category)) return;
            seen.Add(key);
            if (!flags.TryGetValue(key, out var flag)) flags[key] = flag = new Flag();
            flag.Off = 0;
            flag.On++;
            if (!flag.Active && flag.On >= (confirmed ? 1 : OnSamples)) flag.Active = true;
            if (!flag.Active) return;

            scheduler.Post(new EventSpec
            {
                Key = key,
                Category = category,
                Priority = cfg.PriorityFor(category) + offset,
                Lifetime = EventLifetime.Ongoing,
                Title = title,
                GenericTitle = genericTitle ?? title,
                MayContainNames = mayContainNames,
                ImageKey = image,
                MinVisibleSeconds = cfg.EventMinSeconds,
                MaxAgeSeconds = cfg.EventMaxAgeSeconds,
            });
        }

        private void Settle(EventScheduler scheduler)
        {
            keysBuffer.Clear();
            foreach (var kv in flags)
            {
                if (seen.Contains(kv.Key)) continue;
                var flag = kv.Value;
                flag.On = 0;
                if (++flag.Off >= OffSamples) keysBuffer.Add(kv.Key);
            }
            foreach (var key in keysBuffer)
            {
                if (flags[key].Active) scheduler.Resolve(key);
                flags.Remove(key);
            }
        }
    }
}
