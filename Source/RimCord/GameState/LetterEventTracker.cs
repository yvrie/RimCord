using System.Collections.Generic;
using RimCord.Core;
using RimCord.Presence;
using RimWorld;
using Verse;

namespace RimCord.GameState
{
    internal static class LetterEventTracker
    {
        private const int MaxQueued = 16;
        private static readonly List<Letter> queued = new List<Letter>();

        public static void OnLetter(Letter letter)
        {
            if (letter?.def == null) return;
            if (queued.Count >= MaxQueued) queued.RemoveAt(0);
            queued.Add(letter);
        }

        public static void Reset() => queued.Clear();

        public static void Flush(EventScheduler scheduler, PresenceConfig cfg)
        {
            if (queued.Count == 0) return;
            int now = Find.TickManager?.TicksGame ?? 0;
            for (int i = 0; i < queued.Count; i++)
            {
                var letter = queued[i];
                if (letter.arrivalTick > now) continue;
                queued.RemoveAt(i--);
                var spec = ToSpec(letter, cfg);
                if (spec != null && cfg.IsEventCategoryEnabled(spec.Category)) scheduler.Post(spec);
            }
        }

        private static EventSpec ToSpec(Letter letter, PresenceConfig cfg)
        {
            var loc = RimWorldLocalizer.Instance;
            var def = letter.def;
            // Letter labels carry colour markup such as (*Name)Pittman(/Name); Discord would show it literally.
            string label = letter.Label.RawText.StripTags();
            if (string.IsNullOrWhiteSpace(label)) return null;

            Pawn pawn = null;
            if (letter.lookTargets != null && letter.lookTargets.IsValid && letter.lookTargets.PrimaryTarget.Thing is Pawn p) pawn = p;

            string category;
            string key = "letter:" + def.defName + ":" + label;
            var lifetime = EventLifetime.OneShot;
            string image = null;
            int bonus = 0;

            // A colonist's mental break arrives as a ThreatSmall letter (berserk, for one); it is not a raid.
            bool colonistBreak = pawn != null && pawn.InMentalState && pawn.IsColonist;

            if (!colonistBreak && (def == LetterDefOf.ThreatBig || def == LetterDefOf.ThreatSmall))
            {
                // Threat letters are not only raids (ancient dangers, infestations, manhunters...). Real raids are
                // reported by EmergencyMonitor from the hostiles actually on the map, so the letter is just a letter.
                category = EventCategory.Letter;
                bonus = def == LetterDefOf.ThreatBig ? 30 : 15;
            }
            else if (def == LetterDefOf.Death)
            {
                category = EventCategory.Death;
                if (pawn != null) key = "death:" + pawn.thingIDNumber;
            }
            else if (colonistBreak)
            {
                // EmergencyMonitor reports breaks on home maps as ongoing events; only breaks elsewhere come from the letter.
                if (pawn.MapHeld != null && pawn.MapHeld.IsPlayerHome) return null;
                category = EventCategory.MentalBreak;
                key = "mental:" + pawn.thingIDNumber;
                image = AssetRegistry.MentalBreak;
            }
            else if (letter is ChoiceLetter choice && choice.quest != null)
            {
                category = EventCategory.Quest;
            }
            else if (def == LetterDefOf.PositiveEvent || def == LetterDefOf.AcceptJoiner || def == LetterDefOf.AcceptVisitors || def == LetterDefOf.BabyBirth)
            {
                category = EventCategory.Arrival;
            }
            else if (def == LetterDefOf.NegativeEvent)
            {
                category = EventCategory.Letter;
                bonus = 15;
            }
            else if (def == LetterDefOf.GameEnded)
            {
                return null; // reported by the colony-destroyed check
            }
            else
            {
                category = EventCategory.Letter;
            }

            return new EventSpec
            {
                Key = key,
                Category = category,
                Priority = cfg.PriorityFor(category) + bonus,
                Lifetime = lifetime,
                Title = label,
                GenericTitle = loc.T("RimCord_EventGeneric_" + category),
                MayContainNames = true,
                ImageKey = image,
                MinVisibleSeconds = cfg.EventMinSeconds,
                MaxAgeSeconds = cfg.EventMaxAgeSeconds,
            };
        }
    }
}
