using System;
using System.Collections.Generic;

namespace RimCord.Core
{
    public sealed class PresenceComposer
    {
        private readonly PlaceholderRegistry registry;
        private readonly ILocalizer loc;

        public PresenceComposer(PlaceholderRegistry registry, ILocalizer loc)
        {
            this.registry = registry;
            this.loc = loc;
        }

        public string LastContext { get; private set; }

        public PresenceSnapshot Compose(PresenceConfig cfg, GameSnapshot game, PresenceEvent ev, TimestampTracker timestamps)
        {
            if (cfg == null || !cfg.Enabled || !cfg.Privacy.PresenceEnabled) return null;
            game = game ?? new GameSnapshot();

            if (ev != null && (!cfg.Privacy.IsVisible(PrivacyCategory.Events) || !cfg.IsEventCategoryEnabled(ev.Category) || !game.InGame)) ev = null;

            registry.SetContext(new PlaceholderContext
            {
                Game = game,
                Event = ev,
                Loc = loc,
                Privacy = cfg.Privacy,
                PopulationDisplay = cfg.PopulationDisplay,
            });

            if (cfg.Privacy.GenericOnly)
            {
                LastContext = "generic";
                return new PresenceSnapshot
                {
                    Details = loc.T("RimCord_Status_PlayingRimWorld"),
                    LargeImage = AssetRegistry.Default,
                    LargeText = "RimWorld",
                }.Normalized();
            }

            string context = SelectContext(cfg, game, ev);
            LastContext = context;
            TemplateSet set = Effective(cfg, context);

            var s = new PresenceSnapshot
            {
                Details = TemplateEngine.Render(set.Details, registry),
                State = TemplateEngine.Render(set.State, registry),
            };
            if (string.IsNullOrEmpty(s.Details))
                s.Details = loc.T(game.InGame ? "RimCord_Status_PlayingRimWorld" : "RimCord_MainMenu");

            s.LargeImage = LargeImage(cfg, game, ev);
            string largeText = TemplateEngine.Render(set.LargeText, registry);
            s.LargeText = string.IsNullOrEmpty(largeText) ? "RimWorld" : largeText;

            s.SmallImage = SmallImage(cfg, game, ev);
            if (s.SmallImage != null)
            {
                string smallTemplate = set.SmallText ?? (cfg.SmallImage == SmallImageMode.Storyteller ? "{storyteller}[ – {difficulty}]" : "{activity}");
                s.SmallText = TemplateEngine.Render(smallTemplate, registry);
            }

            if (game.InGame && game.Colonists > 0 && cfg.Privacy.IsVisible(PrivacyCategory.Population)
                && (cfg.PopulationDisplay == PopulationDisplay.Party || cfg.PopulationDisplay == PopulationDisplay.Both))
            {
                s.PartySize = game.Colonists;
                s.PartyMax = game.Colonists;
                s.PartyId = "rimcord_colony";
            }

            if (cfg.Privacy.IsVisible(PrivacyCategory.SessionTime) && timestamps != null)
                s.StartUnix = timestamps.Start(cfg.Timestamps, ev);

            if (cfg.Privacy.IsVisible(PrivacyCategory.Buttons))
            {
                var buttons = new List<PresenceButton>(2);
                foreach (var b in cfg.Buttons)
                {
                    if (b == null || !b.Enabled || !TextLimits.IsValidButtonUrl(b.Url)) continue;
                    string label = TemplateEngine.Render(b.Label, registry);
                    if (string.IsNullOrEmpty(label)) label = loc.T("RimCord_DefaultButtonLabel");
                    buttons.Add(new PresenceButton(label, b.Url));
                }
                s.Buttons = buttons;
            }

            return s.Normalized();
        }

        public static string SelectContext(PresenceConfig cfg, GameSnapshot game, PresenceEvent ev)
        {
            if (!game.InGame) return TemplateContext.Menu;
            if (ev != null && cfg.GetTemplates(TemplateContext.ForEvent(ev.Category)) != null) return TemplateContext.ForEvent(ev.Category);
            if (ev == null && game.Paused && cfg.PauseDetection && game.PausedForSeconds >= cfg.PauseDelaySeconds) return TemplateContext.Paused;
            return TemplateContext.Default;
        }

        public static TemplateSet Effective(PresenceConfig cfg, string context)
        {
            var classic = ClassicDefaults(context);
            var own = cfg.GetTemplates(context);
            var fallback = context == TemplateContext.Menu ? null : cfg.GetTemplates(TemplateContext.Default);
            return new TemplateSet
            {
                Details = own?.Details ?? fallback?.Details ?? classic.Details,
                State = own?.State ?? fallback?.State ?? classic.State,
                LargeText = own?.LargeText ?? fallback?.LargeText ?? classic.LargeText,
                SmallText = own?.SmallText ?? fallback?.SmallText ?? classic.SmallText,
            };
        }

        private static TemplateSet ClassicDefaults(string context)
        {
            var tmp = new PresenceConfig();
            Presets.ApplyClassic(tmp, new V1Settings());
            return tmp.GetTemplates(context) ?? tmp.GetTemplates(TemplateContext.Default);
        }

        private static string LargeImage(PresenceConfig cfg, GameSnapshot game, PresenceEvent ev)
        {
            if (cfg.LargeImage == LargeImageMode.Custom && AssetRegistry.IsAvailable(cfg.CustomLargeImage)) return cfg.CustomLargeImage;
            if (!game.InGame) return AssetRegistry.Menu;
            if (cfg.LargeImage == LargeImageMode.Default) return AssetRegistry.Default;

            var candidates = new List<string>(6);
            if (ev != null)
            {
                if (!string.IsNullOrEmpty(ev.ImageKey)) candidates.Add(ev.ImageKey);
                if (ev.Category == EventCategory.Raid) candidates.Add(AssetRegistry.Raid);
                else if (ev.Category == EventCategory.MentalBreak) candidates.Add(AssetRegistry.MentalBreak);
                else if (ev.Category == EventCategory.ColonyDestroyed) candidates.Add("emergency_destroyed");
            }
            string activity = ActivityImage(game);
            if (activity != null) candidates.Add(activity);
            if (cfg.Privacy.IsVisible(PrivacyCategory.Biome)) candidates.Add(AssetRegistry.BiomeKey(game.BiomeDefName));
            candidates.Add(AssetRegistry.SeasonKey(game.SeasonId));
            return AssetRegistry.Resolve(AssetRegistry.Default, candidates.ToArray());
        }

        private static string SmallImage(PresenceConfig cfg, GameSnapshot game, PresenceEvent ev)
        {
            switch (cfg.SmallImage)
            {
                case SmallImageMode.Custom:
                    return AssetRegistry.IsAvailable(cfg.CustomSmallImage) ? cfg.CustomSmallImage : null;
                case SmallImageMode.Storyteller:
                    if (!game.InGame || !cfg.Privacy.IsVisible(PrivacyCategory.Storyteller) || string.IsNullOrEmpty(game.StorytellerDefName)) return null;
                    return AssetRegistry.StorytellerKey(game.StorytellerDefName);
                case SmallImageMode.Activity:
                    if (!game.InGame || !cfg.Privacy.IsVisible(PrivacyCategory.Activity)) return null;
                    string key = ActivityImage(game);
                    if (AssetRegistry.IsAvailable(key)) return key;
                    // no art for this activity: show the storyteller rather than an empty slot
                    return cfg.Privacy.IsVisible(PrivacyCategory.Storyteller) && !string.IsNullOrEmpty(game.StorytellerDefName)
                        ? AssetRegistry.StorytellerKey(game.StorytellerDefName) : null;
                default:
                    return null;
            }
        }

        private static string ActivityImage(GameSnapshot game)
            => game.Activity == ActivityKind.External ? game.ActivityImageKey : ActivityImage(game.Activity);

        public static string ActivityImage(ActivityKind kind)
        {
            switch (kind)
            {
                case ActivityKind.Caravan: return "caravan";
                case ActivityKind.WorldMap: return "worldmap";
                case ActivityKind.Trading: return "trade";
                case ActivityKind.Research: return "research";
                case ActivityKind.LeavingPlanet: return "ship_launch";
                case ActivityKind.Ritual: return "ritual";
                case ActivityKind.Psycasting: return "psycast";
                case ActivityKind.Mechanitor: return "mechanitor";
                case ActivityKind.AnomalyResearch: return "monolith";
                case ActivityKind.Gravship: return "gravship";
                case ActivityKind.Orbit: return "orbit";
                case ActivityKind.Defending: return AssetRegistry.Raid;
                default: return null;
            }
        }
    }

    public static class PreviewScenarios
    {
        public static readonly string[] Ids = { "Raid", "Research", "Winter", "Caravan", "Paused", "MainMenu", "Gravship" };

        public static GameSnapshot Build(string id, ILocalizer loc, out PresenceEvent ev)
        {
            ev = null;
            var g = new GameSnapshot
            {
                Ui = UiContext.InGame,
                ColonyName = "New Hope",
                FactionName = "New Hope",
                Settlements = 1,
                Colonists = 7, TotalColonists = 7, Prisoners = 1, Slaves = 0, Children = 1, Animals = 4, Mechanoids = 0,
                Year = 5503, Quadrum = loc.T("RimCord_Preview_Quadrum"), Season = loc.T("RimCord_Preview_Season"), SeasonId = "summer", Day = 6, DaysSurvived = 427,
                Biome = loc.T("RimCord_Preview_Biome"), BiomeDefName = "TemperateForest",
                TemperatureC = 21, TemperatureText = "21°C", Weather = loc.T("RimCord_Preview_Weather"),
                Wealth = 84210, WealthText = "84,210", Mood = 68,
                Storyteller = "Cassandra Classic", StorytellerDefName = "Cassandra", Difficulty = loc.T("RimCord_Preview_Difficulty"),
                ModCount = 143, GameVersion = "1.6",
                Research = loc.T("RimCord_Preview_Research"), ResearchProgress = 0.42f,
                Activity = ActivityKind.Construction, ActivityText = loc.T("RimCord_Activity_Construction"),
            };
            g.Dlcs.AddRange(DlcId.All);

            switch (id)
            {
                case "Raid":
                    g.Hostiles = 18; g.Wounded = 3; g.HostileFaction = loc.T("RimCord_Preview_Faction");
                    g.Activity = ActivityKind.Defending; g.ActivityText = loc.T("RimCord_Activity_Defending_Faction", g.HostileFaction);
                    ev = MakeEvent(EventCategory.Raid, g.ActivityText, loc.T("RimCord_Activity_Defending"));
                    break;
                case "Research":
                    g.Activity = ActivityKind.Research; g.ActivityText = loc.T("RimCord_Activity_Research_Project", g.Research);
                    break;
                case "Winter":
                    g.Season = loc.T("RimCord_Preview_Winter"); g.SeasonId = "winter"; g.TemperatureC = -32; g.TemperatureText = "-32°C";
                    g.Activity = ActivityKind.ManagingColony; g.ActivityText = loc.T("RimCord_Emergency_Cold");
                    ev = MakeEvent(EventCategory.Emergency, loc.T("RimCord_Emergency_Cold"), loc.T("RimCord_Emergency_Cold"));
                    break;
                case "Caravan":
                    g.Activity = ActivityKind.Caravan; g.CaravanMembers = 4; g.CaravanEta = loc.Count("RimCord_Count_DaysRemaining", 2);
                    g.ActivityText = loc.T("RimCord_Activity_Caravan");
                    break;
                case "Paused":
                    g.Paused = true; g.PausedForSeconds = 3600; g.PausedContext = loc.T("RimCord_Paused_Planning");
                    break;
                case "MainMenu":
                    g.Ui = UiContext.MainMenu;
                    break;
                case "Gravship":
                    g.Activity = ActivityKind.Gravship; g.ActivityText = loc.T("RimCord_Activity_Gravship");
                    g.Gravship = "Wanderer"; g.PlanetLayer = loc.T("RimCord_Preview_Orbit");
                    break;
            }
            return g;
        }

        private static PresenceEvent MakeEvent(string category, string title, string generic)
        {
            var e = new PresenceEvent(new EventSpec
            {
                Key = "preview:" + category,
                Category = category,
                Priority = EventCategory.DefaultPriority(category),
                Lifetime = EventLifetime.Ongoing,
                Title = title,
                GenericTitle = generic,
                MayContainNames = true,
            }, 0, 0);
            e.State = EventState.Active;
            return e;
        }
    }
}
