using System;
using System.Collections.Generic;
using System.Globalization;

namespace RimCord.Core
{
    public sealed class PlaceholderContext
    {
        public GameSnapshot Game = new GameSnapshot();
        public PresenceEvent Event;
        public ILocalizer Loc;
        public PrivacySettings Privacy = new PrivacySettings();
        public PopulationDisplay PopulationDisplay = PopulationDisplay.Party;
    }

    public sealed class PlaceholderDef
    {
        public string Name;
        public string Group;          // browser grouping: colony, population, time, world, events, menu, dlc
        public PrivacyCategory Privacy;
        public string Dlc;            // required DLC id, or null
        public Func<PlaceholderContext, string> Get;
        public string DescriptionKey => "RimCord_Ph_" + Name;

        // Placeholders from other mods (public API). Built-in ones leave these empty and use localization keys.
        public bool External => Group == "external";
        public string DisplayName;
        public string Description;
        public string Example;
        public string Owner;
        public Func<bool> Available;
    }

    public sealed class PlaceholderRegistry : IPlaceholderSource
    {
        private readonly Dictionary<string, PlaceholderDef> defs = new Dictionary<string, PlaceholderDef>(StringComparer.Ordinal);
        private readonly List<PlaceholderDef> ordered = new List<PlaceholderDef>();
        private readonly Dictionary<string, string> cache = new Dictionary<string, string>(StringComparer.Ordinal);

        public PlaceholderRegistry() { StandardPlaceholders.Register(this); }

        public PlaceholderContext Context { get; private set; } = new PlaceholderContext();
        public Func<string, bool> IsDlcActive { get; set; } = d => true;
        public Action<string, Exception> OnError { get; set; }

        public IReadOnlyList<PlaceholderDef> All => ordered;

        public void Register(PlaceholderDef def)
        {
            if (def == null || string.IsNullOrEmpty(def.Name) || defs.ContainsKey(def.Name)) return;
            defs[def.Name] = def;
            ordered.Add(def);
        }

        public void SetContext(PlaceholderContext context)
        {
            Context = context ?? new PlaceholderContext();
            cache.Clear();
        }

        public void Invalidate() => cache.Clear();

        public bool IsKnown(string name) => defs.ContainsKey(name);

        public bool IsAvailable(PlaceholderDef def)
        {
            if (def.Dlc != null && !IsDlcActive(def.Dlc)) return false;
            if (def.Available == null) return true;
            try { return def.Available(); }
            catch (Exception) { return false; }
        }

        public bool Unregister(string name)
        {
            if (!defs.TryGetValue(name, out var def)) return false;
            defs.Remove(name);
            ordered.Remove(def);
            cache.Remove(name);
            return true;
        }

        public PlaceholderDef Find(string name) => defs.TryGetValue(name, out var d) ? d : null;

        public string Resolve(string name)
        {
            if (cache.TryGetValue(name, out var cached)) return cached;
            string value = Compute(name);
            cache[name] = value;
            return value;
        }

        private string Compute(string name)
        {
            if (!defs.TryGetValue(name, out var def) || !IsAvailable(def)) return string.Empty;
            var privacy = Context.Privacy ?? new PrivacySettings();
            if (!privacy.IsVisible(def.Privacy)) return string.Empty;
            string value;
            try
            {
                value = def.Get(Context);
            }
            catch (Exception ex)
            {
                OnError?.Invoke(name, ex);
                return string.Empty;
            }
            value = TextLimits.Clean(value);
            if (value.Length > 0 && privacy.ShouldAnonymize(def.Privacy))
                value = Context.Loc.T("RimCord_Anon_" + def.Privacy);
            return value;
        }
    }

    internal static class StandardPlaceholders
    {
        private static string N(int n) => GameSnapshot.Num(n);

        private static string Pct(float f) => f < 0 ? null : Math.Round(f * 100f).ToString(CultureInfo.InvariantCulture) + "%";

        private static string EventTitle(PlaceholderContext c)
        {
            var e = c.Event;
            if (e == null) return null;
            var p = c.Privacy;
            bool namesHidden = !p.IsVisible(PrivacyCategory.PawnNames) || !p.IsVisible(PrivacyCategory.FactionName)
                || p.ShouldAnonymize(PrivacyCategory.PawnNames) || p.ShouldAnonymize(PrivacyCategory.FactionName);
            if (e.MayContainNames && namesHidden) return e.GenericTitle;
            return string.IsNullOrEmpty(e.Title) ? e.GenericTitle : e.Title;
        }

        public static void Register(PlaceholderRegistry r)
        {
            void Add(string name, string group, PrivacyCategory privacy, Func<PlaceholderContext, string> get, string dlc = null)
                => r.Register(new PlaceholderDef { Name = name, Group = group, Privacy = privacy, Get = get, Dlc = dlc });

            const PrivacyCategory none = PrivacyCategory.None;

            // colony
            Add("colony", "colony", PrivacyCategory.ColonyName, c => c.Game.ColonyName);
            Add("faction", "colony", PrivacyCategory.FactionName, c => c.Game.FactionName);
            Add("settlements", "colony", PrivacyCategory.Population, c => N(c.Game.Settlements));
            Add("wealth", "colony", PrivacyCategory.Wealth, c => c.Game.WealthText);
            Add("mood", "colony", PrivacyCategory.Population, c => c.Game.Mood < 0 ? null : Math.Round(c.Game.Mood).ToString(CultureInfo.InvariantCulture) + "%");
            Add("mood_label", "colony", PrivacyCategory.Population, c => c.Game.Mood < 0 ? null : c.Loc.T("RimCord_Label_Mood", Math.Round(c.Game.Mood)));
            Add("research", "colony", none, c => c.Game.Research);
            Add("research_progress", "colony", none, c => Pct(c.Game.ResearchProgress));
            Add("activity", "colony", PrivacyCategory.Activity, c => c.Game.ActivityText);

            // population
            Add("colonists", "population", PrivacyCategory.Population, c => N(c.Game.Colonists));
            Add("total_colonists", "population", PrivacyCategory.Population, c => N(c.Game.TotalColonists));
            Add("caravan_colonists", "population", PrivacyCategory.Population, c => N(c.Game.CaravanColonists));
            Add("prisoners", "population", PrivacyCategory.Population, c => N(c.Game.Prisoners));
            Add("slaves", "population", PrivacyCategory.Population, c => N(c.Game.Slaves));
            Add("children", "population", PrivacyCategory.Population, c => N(c.Game.Children));
            Add("animals", "population", PrivacyCategory.Population, c => N(c.Game.Animals));
            Add("mechanoids", "population", PrivacyCategory.Population, c => N(c.Game.Mechanoids));
            Add("population", "population", PrivacyCategory.Population, c =>
            {
                if (c.Game.Colonists < 0) return null;
                switch (c.PopulationDisplay)
                {
                    case PopulationDisplay.Hidden: return null;
                    // The count is shown by Discord's party field.
                    case PopulationDisplay.Party: return c.Game.Colonists > 0 ? c.Loc.T("RimCord_Colonists") : c.Loc.T("RimCord_ColonyLost");
                    default: return c.Game.Colonists > 0 ? c.Loc.Count("RimCord_Count_Colonists", c.Game.Colonists) : c.Loc.T("RimCord_ColonyLost");
                }
            });
            Add("colonists_label", "population", PrivacyCategory.Population, c => c.Game.Colonists < 0 ? null : c.Loc.Count("RimCord_Count_Colonists", c.Game.Colonists));

            // time
            Add("year", "time", none, c => N(c.Game.Year));
            Add("year_label", "time", none, c => c.Game.Year < 0 ? null : c.Loc.T("RimCord_Label_Year", c.Game.Year));
            Add("quadrum", "time", none, c => c.Game.Quadrum);
            Add("season", "time", none, c => c.Game.Season);
            Add("day", "time", none, c => N(c.Game.Day));
            Add("days_survived", "time", none, c => N(c.Game.DaysSurvived));
            Add("days_survived_label", "time", none, c => c.Game.DaysSurvived < 0 ? null : c.Loc.Count("RimCord_Count_Days", c.Game.DaysSurvived));
            Add("date", "time", none, c => c.Game.Year < 0 ? null
                : string.IsNullOrEmpty(c.Game.Quadrum) ? c.Loc.T("RimCord_Label_Year", c.Game.Year)
                : c.Loc.T("RimCord_Label_Date", c.Game.Year, c.Game.Quadrum));

            // world
            Add("biome", "world", PrivacyCategory.Biome, c => c.Game.Biome);
            Add("temperature", "world", PrivacyCategory.Temperature, c => c.Game.TemperatureText);
            Add("weather", "world", PrivacyCategory.Temperature, c => c.Game.Weather);
            Add("storyteller", "world", PrivacyCategory.Storyteller, c => c.Game.Storyteller);
            Add("difficulty", "world", PrivacyCategory.Difficulty, c => c.Game.Difficulty);
            Add("status", "world", none, c => c.Loc.T(!c.Game.InGame ? "RimCord_MainMenu" : c.Game.Paused ? "RimCord_Status_Paused" : "RimCord_Status_Playing"));
            Add("game_version", "world", none, c => c.Game.GameVersion);

            // events and threats
            Add("event", "events", PrivacyCategory.Events, EventTitle);
            Add("event_detail", "events", PrivacyCategory.Events, c => c.Event != null && !(c.Event.MayContainNames && !c.Privacy.IsVisible(PrivacyCategory.PawnNames)) ? c.Event.Detail : null);
            Add("event_count", "events", PrivacyCategory.Events, c => c.Event != null && c.Event.Count > 1 ? "×" + c.Event.Count : null);
            Add("hostiles", "events", none, c => c.Game.Hostiles > 0 ? N(c.Game.Hostiles) : null);
            Add("hostiles_label", "events", none, c => c.Game.Hostiles > 0 ? c.Loc.Count("RimCord_Count_Hostiles", c.Game.Hostiles) : null);
            Add("hostile_faction", "events", PrivacyCategory.FactionName, c => c.Game.HostileFaction);
            Add("wounded", "events", none, c => c.Game.Wounded > 0 ? N(c.Game.Wounded) : null);
            Add("wounded_label", "events", none, c => c.Game.Wounded > 0 ? c.Loc.T("RimCord_Label_Wounded", c.Game.Wounded) : null);
            Add("paused_context", "events", PrivacyCategory.Events, c => c.Game.Paused ? c.Game.PausedContext : null);
            Add("caravan_members", "events", PrivacyCategory.Population, c => c.Game.CaravanMembers > 0 ? N(c.Game.CaravanMembers) : null);
            Add("caravan_members_label", "events", PrivacyCategory.Population, c => c.Game.CaravanMembers > 0 ? c.Loc.Count("RimCord_Count_Colonists", c.Game.CaravanMembers) : null);
            Add("caravan_eta", "events", none, c => c.Game.CaravanEta);

            // menu
            Add("ui_context", "menu", none, c => c.Loc.T("RimCord_Ui_" + c.Game.Ui));
            Add("menu_activity", "menu", none, c => c.Game.Ui == UiContext.MainMenu || c.Game.Ui == UiContext.ModsConfig ? c.Loc.T("RimCord_BrowsingMods") : null);
            Add("mods", "menu", PrivacyCategory.ModCount, c => c.Game.ModCount > 0 ? N(c.Game.ModCount) : null);
            Add("mods_label", "menu", PrivacyCategory.ModCount, c => c.Game.ModCount > 0 ? c.Loc.Count("RimCord_Count_Mods", c.Game.ModCount) : null);
            Add("dlcs", "menu", PrivacyCategory.Dlc, c => c.Game.Dlcs.Count > 0 ? string.Join(", ", c.Game.Dlcs) : null);
            Add("dlc_count", "menu", PrivacyCategory.Dlc, c => c.Game.Dlcs.Count > 0 ? N(c.Game.Dlcs.Count) : null);

            // DLC
            Add("royal_title", "dlc", none, c => c.Game.RoyalTitle, "Royalty");
            Add("ideoligion", "dlc", PrivacyCategory.FactionName, c => c.Game.Ideoligion, "Ideology");
            Add("xenotype", "dlc", none, c => c.Game.Xenotype, "Biotech");
            Add("monolith_level", "dlc", none, c => c.Game.MonolithLevel, "Anomaly");
            Add("entities_contained", "dlc", none, c => c.Game.EntitiesContained > 0 ? N(c.Game.EntitiesContained) : null, "Anomaly");
            Add("gravship", "dlc", PrivacyCategory.ColonyName, c => c.Game.Gravship, "Odyssey");
            Add("planet_layer", "dlc", none, c => c.Game.PlanetLayer, "Odyssey");
        }
    }
}
