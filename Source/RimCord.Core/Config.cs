using System;
using System.Collections.Generic;

namespace RimCord.Core
{
    public sealed class TemplateSet
    {
        public string Details;
        public string State;
        public string LargeText;
        public string SmallText;

        public TemplateSet Clone() => (TemplateSet)MemberwiseClone();

        public bool IsEmpty => Details == null && State == null && LargeText == null && SmallText == null;
    }

    public sealed class ButtonConfig
    {
        public bool Enabled;
        public string Label = "";
        public string Url = "";
        public ButtonConfig Clone() => (ButtonConfig)MemberwiseClone();
    }

    public enum LargeImageMode { Auto, Default, Custom }
    public enum SmallImageMode { Storyteller, Activity, None, Custom }

    public static class TemplateContext
    {
        public const string Default = "default";
        public const string Paused = "paused";
        public const string Menu = "menu";
        public static string ForEvent(string category) => "event_" + category;
        public static readonly string[] Base = { Default, Paused, Menu };
    }

    public static class EventCategory
    {
        public const string ColonyDestroyed = "colony_destroyed";
        public const string Raid = "raid";
        public const string Emergency = "emergency";
        public const string Death = "death";
        public const string MentalBreak = "mentalbreak";
        public const string Arrival = "arrival";
        public const string Quest = "quest";
        public const string Condition = "condition";
        public const string Letter = "letter";
        public const string External = "external";

        public static readonly string[] All = { ColonyDestroyed, Raid, Emergency, Death, MentalBreak, Arrival, Quest, Condition, Letter };

        public static int DefaultPriority(string category)
        {
            switch (category)
            {
                case ColonyDestroyed: return EventPriority.ColonyDestroyed;
                case Raid: return EventPriority.Raid;
                case Emergency: return EventPriority.Emergency;
                case Death: return EventPriority.Death;
                case MentalBreak: return EventPriority.MentalBreak;
                case Arrival: return EventPriority.Arrival;
                case Quest: return EventPriority.Quest;
                case Condition: return EventPriority.Condition;
                default: return 35;
            }
        }
    }

    public static class DlcId
    {
        public static readonly string[] All = { "Royalty", "Ideology", "Biotech", "Anomaly", "Odyssey" };
    }

    public sealed class PresenceConfig
    {
        public const int CurrentVersion = 2;

        public bool Enabled = true;
        public string Preset = Presets.Classic;
        public Dictionary<string, TemplateSet> Templates = new Dictionary<string, TemplateSet>(StringComparer.Ordinal);

        // appearance
        public LargeImageMode LargeImage = LargeImageMode.Auto;
        public string CustomLargeImage = "";
        public SmallImageMode SmallImage = SmallImageMode.Storyteller;
        public string CustomSmallImage = "";
        public TimestampMode Timestamps = TimestampMode.SinceLaunch;
        public List<ButtonConfig> Buttons = new List<ButtonConfig> { new ButtonConfig(), new ButtonConfig() };

        // population
        public PopulationScope PopulationScope = PopulationScope.CurrentSettlement;
        public PopulationDisplay PopulationDisplay = PopulationDisplay.Party;

        // pause
        public bool PauseDetection = true;
        public int PauseDelaySeconds = 60;

        // activities
        public bool ActivitiesEnabled = true;
        public bool HeuristicActivities = true;
        public HashSet<ActivityCategory> DisabledActivityCategories = new HashSet<ActivityCategory>();
        public int ActivityMinSeconds = 30;

        // events
        public bool EventsEnabled = true;
        public HashSet<string> DisabledEventCategories = new HashSet<string>(StringComparer.Ordinal);
        public Dictionary<string, int> PriorityOverrides = new Dictionary<string, int>(StringComparer.Ordinal);
        public int EventMinSeconds = 15;
        public int EventMaxAgeSeconds = 180;

        // DLC integrations
        public HashSet<string> DisabledDlcs = new HashSet<string>(StringComparer.Ordinal);

        // integrations (mods using the public API), keyed by lowercase package id
        public bool IntegrationsEnabled = true;
        public Dictionary<string, IntegrationPrefs> Integrations = new Dictionary<string, IntegrationPrefs>(StringComparer.Ordinal);

        public PrivacySettings Privacy = new PrivacySettings();

        // advanced
        public bool VerboseLogging;
        public int UpdateSpacingSeconds = 5;
        public bool AllowUnofficialClients;

        public TemplateSet GetTemplates(string context)
            => Templates.TryGetValue(context, out var t) && t != null ? t : null;

        public TemplateSet GetOrCreateTemplates(string context)
        {
            if (!Templates.TryGetValue(context, out var t) || t == null) Templates[context] = t = new TemplateSet();
            return t;
        }

        public int PriorityFor(string category)
            => PriorityOverrides.TryGetValue(category, out int p) ? p : EventCategory.DefaultPriority(category);

        public IntegrationPrefs GetIntegration(string packageKey)
            => packageKey != null && Integrations.TryGetValue(packageKey, out var p) && p != null ? p : new IntegrationPrefs();

        public IntegrationPrefs GetOrCreateIntegration(string packageKey)
        {
            if (!Integrations.TryGetValue(packageKey, out var p) || p == null) Integrations[packageKey] = p = new IntegrationPrefs();
            return p;
        }

        public bool IsDlcEnabled(string dlc) => !DisabledDlcs.Contains(dlc);

        public bool IsEventCategoryEnabled(string category) => EventsEnabled && !DisabledEventCategories.Contains(category);

        public bool IsActivityEnabled(ActivityInfo a)
            => ActivitiesEnabled && !DisabledActivityCategories.Contains(a.Category)
               && (HeuristicActivities || !a.Heuristic) && (a.Dlc == null || IsDlcEnabled(a.Dlc));

        public void Sanitize()
        {
            PauseDelaySeconds = Clamp(PauseDelaySeconds, 0, 3600);
            ActivityMinSeconds = Clamp(ActivityMinSeconds, 5, 600);
            EventMinSeconds = Clamp(EventMinSeconds, 5, 300);
            EventMaxAgeSeconds = Clamp(EventMaxAgeSeconds, EventMinSeconds, 1800);
            UpdateSpacingSeconds = Clamp(UpdateSpacingSeconds, 5, 60);
            if (Buttons == null) Buttons = new List<ButtonConfig>();
            Buttons.RemoveAll(b => b == null);
            while (Buttons.Count < 2) Buttons.Add(new ButtonConfig());
            if (Buttons.Count > 2) Buttons.RemoveRange(2, Buttons.Count - 2);
            foreach (var b in Buttons)
            {
                b.Label = TextLimits.Truncate(b.Label ?? "", TextLimits.MaxButtonLabel);
                b.Url = (b.Url ?? "").Trim();
                if (b.Url.Length > TextLimits.MaxUrl) b.Url = b.Url.Substring(0, TextLimits.MaxUrl);
            }
            var keys = new List<string>(PriorityOverrides.Keys);
            foreach (var k in keys) PriorityOverrides[k] = Clamp(PriorityOverrides[k], 1, 100);
            foreach (var t in Templates.Values)
            {
                if (t == null) continue;
                t.Details = Cap(t.Details);
                t.State = Cap(t.State);
                t.LargeText = Cap(t.LargeText);
                t.SmallText = Cap(t.SmallText);
            }
            if (CustomLargeImage == null) CustomLargeImage = "";
            if (CustomSmallImage == null) CustomSmallImage = "";
            if (Privacy == null) Privacy = new PrivacySettings();
            if (Integrations == null) Integrations = new Dictionary<string, IntegrationPrefs>(StringComparer.Ordinal);
            foreach (var key in new List<string>(Integrations.Keys))
            {
                var prefs = Integrations[key];
                if (prefs == null || prefs.IsDefault || key.Length > 96) { Integrations.Remove(key); continue; }
                prefs.Sanitize();
            }
            if (!Presets.IsKnown(Preset)) Preset = Presets.Custom;
        }

        private static string Cap(string s) => s != null && s.Length > TemplateEngine.MaxTemplateLength ? s.Substring(0, TemplateEngine.MaxTemplateLength) : s;
        private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;

        public PresenceConfig Clone() => ConfigSerializer.FromJson(ConfigSerializer.ToJson(this), out _);
    }

    public sealed class V1Settings
    {
        public bool EnableRichPresence = true;
        public bool ShowColonyName;
        public bool ShowColonistCount = true;
        public bool ShowInGameYear = true;
        public bool ShowInGameQuadrum = true;
        public bool EnablePauseDetection = true;
        public int PauseDisplayDelaySeconds = 60;
        public bool ShowMainMenuModCount = true;
        public bool ShowBiome;
        public bool ShowStorytellerIcon = true;
        public bool ShowLetterEvents = true;
        public bool ShowThreatAlerts = true;
        public bool ShowGameConditions = true;
        public bool EnableCustomButton;
        public string CustomButtonLabel;
        public string CustomButtonUrl;
    }

    public static class ConfigMigration
    {
        public static PresenceConfig FromV1(V1Settings v1)
        {
            var cfg = new PresenceConfig { Enabled = v1.EnableRichPresence };
            Presets.ApplyClassic(cfg, v1);
            cfg.PopulationDisplay = v1.ShowColonistCount ? PopulationDisplay.Party : PopulationDisplay.Hidden;
            cfg.PauseDetection = v1.EnablePauseDetection;
            cfg.PauseDelaySeconds = v1.PauseDisplayDelaySeconds;
            cfg.SmallImage = v1.ShowStorytellerIcon ? SmallImageMode.Storyteller : SmallImageMode.None;
            cfg.EventsEnabled = v1.ShowLetterEvents || v1.ShowGameConditions;
            if (!v1.ShowLetterEvents)
                foreach (var c in new[] { EventCategory.Death, EventCategory.MentalBreak, EventCategory.Arrival, EventCategory.Quest, EventCategory.Letter })
                    cfg.DisabledEventCategories.Add(c);
            if (!v1.ShowLetterEvents || !v1.ShowThreatAlerts)
            {
                cfg.DisabledEventCategories.Add(EventCategory.Raid);
                cfg.DisabledEventCategories.Add(EventCategory.MentalBreak);
            }
            if (!v1.ShowGameConditions) cfg.DisabledEventCategories.Add(EventCategory.Condition);
            cfg.Buttons[0] = new ButtonConfig
            {
                Enabled = v1.EnableCustomButton,
                Label = v1.CustomButtonLabel ?? "",
                Url = v1.CustomButtonUrl ?? "",
            };
            cfg.Sanitize();
            return cfg;
        }
    }

    public static class Presets
    {
        public const string Classic = "Classic", Minimal = "Minimal", Detailed = "Detailed", Immersive = "Immersive",
            Story = "Story", Statistics = "Statistics", Privacy = "Privacy", Custom = "Custom";

        public static readonly string[] All = { Classic, Minimal, Detailed, Immersive, Story, Statistics, Privacy, Custom };

        public static bool IsKnown(string id) => Array.IndexOf(All, id) >= 0;

        private const string MenuState = "{ui_context}";
        private const string MenuDetails = "{menu_activity}[ ({mods_label})]";

        public static void Apply(PresenceConfig cfg, string preset)
        {
            if (preset == Custom) { cfg.Preset = Custom; return; }
            cfg.Templates.Clear();
            // Start from the common baseline so nothing from a previously applied preset (Privacy hides names, hides population) lingers.
            foreach (var c in PrivacySettings.Toggleable) cfg.Privacy.SetToggle(c, true);
            cfg.SmallImage = SmallImageMode.Storyteller;
            cfg.PopulationDisplay = PopulationDisplay.Party;
            switch (preset)
            {
                case Classic:
                    ApplyClassic(cfg, new V1Settings());
                    break;
                case Minimal:
                    Set(cfg, TemplateContext.Default, "{activity|status}", null, null, null);
                    Set(cfg, TemplateContext.Paused, "{status}", null, null, null);
                    Set(cfg, TemplateContext.Menu, MenuState, null, null, null);
                    cfg.PopulationDisplay = PopulationDisplay.Hidden;
                    cfg.SmallImage = SmallImageMode.Storyteller;
                    break;
                case Detailed:
                    Set(cfg, TemplateContext.Default, "{event|activity|status}", "[{colony} · ]{date}[ · {population}]", "[{biome} · ]{temperature}", "{storyteller}[ · {difficulty}]");
                    Set(cfg, TemplateContext.Paused, "{paused_context|activity|status}", "[{colony} · ]{date}[ · {population}]", "[{biome} · ]{temperature}", "{storyteller}[ · {difficulty}]");
                    Set(cfg, TemplateContext.Menu, MenuDetails, MenuState, null, null);
                    Set(cfg, TemplateContext.ForEvent(EventCategory.Raid), "{event}", "[{hostiles_label}][ · {wounded_label}]", null, null);
                    cfg.PopulationDisplay = PopulationDisplay.Text;
                    cfg.SmallImage = SmallImageMode.Storyteller;
                    break;
                case Immersive:
                    Set(cfg, TemplateContext.Default, "{event|activity|status}", "[{season}, ]{year_label}[ · {temperature}][ · {weather}]", "{biome}", null);
                    Set(cfg, TemplateContext.Paused, "{paused_context|activity|status}", "[{season}, ]{year_label}[ · {temperature}]", "{biome}", null);
                    Set(cfg, TemplateContext.Menu, MenuDetails, MenuState, null, null);
                    Set(cfg, TemplateContext.ForEvent(EventCategory.Raid), "{event}", "[{hostiles_label}][ · {wounded_label}]", "{biome}", null);
                    cfg.PopulationDisplay = PopulationDisplay.Party;
                    cfg.SmallImage = SmallImageMode.Storyteller;
                    break;
                case Story:
                    Set(cfg, TemplateContext.Default, "{event|activity|status}", "[{colony} · ]{days_survived_label}", "{storyteller}[ · {difficulty}]", null);
                    Set(cfg, TemplateContext.Paused, "{paused_context|status}", "[{colony} · ]{days_survived_label}", "{storyteller}[ · {difficulty}]", null);
                    Set(cfg, TemplateContext.Menu, MenuDetails, MenuState, null, null);
                    cfg.PopulationDisplay = PopulationDisplay.Party;
                    cfg.SmallImage = SmallImageMode.Storyteller;
                    break;
                case Statistics:
                    Set(cfg, TemplateContext.Default, "{population}[ · {wealth}][ · {mood_label}]", "[{research}][ ({research_progress})]", "{date}", "{storyteller}[ · {difficulty}]");
                    Set(cfg, TemplateContext.Paused, "{population}[ · {wealth}][ · {mood_label}]", "{status}", "{date}", "{storyteller}[ · {difficulty}]");
                    Set(cfg, TemplateContext.Menu, MenuDetails, MenuState, null, "[{dlc_count} DLC]");
                    cfg.PopulationDisplay = PopulationDisplay.Text;
                    cfg.SmallImage = SmallImageMode.Storyteller;
                    break;
                case Privacy:
                    Set(cfg, TemplateContext.Default, "{activity|status}", "{year_label}", null, null);
                    Set(cfg, TemplateContext.Paused, "{status}", "{year_label}", null, null);
                    Set(cfg, TemplateContext.Menu, MenuState, null, null, null);
                    cfg.PopulationDisplay = PopulationDisplay.Hidden;
                    cfg.SmallImage = SmallImageMode.Storyteller;
                    foreach (var c in new[] { PrivacyCategory.ColonyName, PrivacyCategory.FactionName, PrivacyCategory.PawnNames, PrivacyCategory.Wealth, PrivacyCategory.ModCount, PrivacyCategory.Buttons, PrivacyCategory.Biome })
                        cfg.Privacy.SetToggle(c, false);
                    break;
                default:
                    ApplyClassic(cfg, new V1Settings());
                    break;
            }
            cfg.Preset = preset;
        }

        public static void ApplyClassic(PresenceConfig cfg, V1Settings v1)
        {
            cfg.Templates.Clear();
            string colony = v1.ShowColonyName ? "[{colony} | ]" : "";
            string date = v1.ShowInGameYear && v1.ShowInGameQuadrum ? "[{year_label}][, {quadrum}]"
                : v1.ShowInGameYear ? "[{year_label}]"
                : v1.ShowInGameQuadrum ? "[{quadrum}]" : "";
            string biome = v1.ShowBiome ? "[ | {biome}]" : "";
            string context = colony + date + biome;
            Set(cfg, TemplateContext.Default, "[{event} | ]" + context, "{population|status}", null, "{storyteller}[ – {difficulty}]");
            Set(cfg, TemplateContext.Paused, "{paused_context|status}", "{population|status}", null, "{storyteller}[ – {difficulty}]");
            Set(cfg, TemplateContext.Menu, v1.ShowMainMenuModCount ? MenuDetails : "{menu_activity}", MenuState, null, null);
            cfg.Timestamps = TimestampMode.SinceLaunch;
            cfg.Preset = Classic;
        }

        private static void Set(PresenceConfig cfg, string context, string details, string state, string large, string small)
            => cfg.Templates[context] = new TemplateSet { Details = details, State = state, LargeText = large, SmallText = small };
    }
}
