using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RimCord.API;
using RimCord.Core;
using RimCord.Core.Ipc;
using RimCord.Integrations;
using RimCord.Presence;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCord.UI
{
    internal sealed class SettingsWindow
    {
        private enum Section { General, Appearance, CustomPresence, Activities, Events, Dlcs, Population, Privacy, Integrations, Advanced, Diagnostics }

        private const float NavWidth = 170f;
        private const float PreviewHeight = 168f;
        private const string LiveScenario = "Live";

        private Section section = Section.General;
        private Vector2 scroll;
        private float contentHeight = 1200f;
        private string scenario = LiveScenario;
        private string templateContext = TemplateContext.Default;
        private string focusedField;
        private string placeholderSearch = "";
        private readonly Dictionary<string, string> intBuffers = new Dictionary<string, string>();

        private static PresenceConfig Cfg => RimCordMod.Settings.Config;
        private static ILocalizer Loc => RimWorldLocalizer.Instance;
        private static string L(string key, params object[] args) => Loc.T(key, args);

        public void Draw(Rect inRect)
        {
            var nav = new Rect(inRect.x, inRect.y, NavWidth, inRect.height);
            DrawNav(nav);

            var right = new Rect(nav.xMax + 10f, inRect.y, inRect.width - NavWidth - 10f, inRect.height);
            var preview = new Rect(right.x, right.y, right.width, PreviewHeight);
            DrawPreview(preview);

            var body = new Rect(right.x, preview.yMax + 8f, right.width, right.height - PreviewHeight - 8f);
            var view = new Rect(0, 0, body.width - 16f, Math.Max(contentHeight, body.height));
            bool before = GUI.changed;
            GUI.changed = false;
            Widgets.BeginScrollView(body, ref scroll, view, true);
            var listing = new Listing_Standard();
            listing.Begin(new Rect(0, 0, view.width, 100000f));
            DrawSection(listing);
            contentHeight = listing.CurHeight + 20f;
            listing.End();
            Widgets.EndScrollView();

            if (GUI.changed) RimCordMod.SettingsChanged();
            GUI.changed |= before;
        }


        private void DrawNav(Rect rect)
        {
            Widgets.DrawMenuSection(rect);
            float y = rect.y + 6f;
            foreach (Section s in Enum.GetValues(typeof(Section)))
            {
                var row = new Rect(rect.x + 4f, y, rect.width - 8f, 30f);
                if (s == section) Widgets.DrawHighlightSelected(row);
                Widgets.DrawHighlightIfMouseover(row);
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(row.x + 8f, row.y, row.width - 8f, row.height), L("RimCord_Section_" + s));
                Text.Anchor = TextAnchor.UpperLeft;
                if (Widgets.ButtonInvisible(row, true))
                {
                    section = s;
                    scroll = Vector2.zero;
                }
                y += 32f;
            }
        }

        private void DrawSection(Listing_Standard l)
        {
            switch (section)
            {
                case Section.General: DrawGeneral(l); break;
                case Section.Appearance: DrawAppearance(l); break;
                case Section.CustomPresence: DrawCustom(l); break;
                case Section.Activities: DrawActivities(l); break;
                case Section.Events: DrawEvents(l); break;
                case Section.Dlcs: DrawDlcs(l); break;
                case Section.Population: DrawPopulation(l); break;
                case Section.Privacy: DrawPrivacy(l); break;
                case Section.Integrations: DrawIntegrations(l); break;
                case Section.Advanced: DrawAdvanced(l); break;
                case Section.Diagnostics: DrawDiagnostics(l); break;
            }
        }


        private void DrawPreview(Rect rect)
        {
            Widgets.DrawMenuSection(rect);
            var inner = rect.ContractedBy(8f);

            var header = new Rect(inner.x, inner.y, inner.width, 24f);
            Text.Font = GameFont.Tiny;
            GUI.color = Color.gray;
            Widgets.Label(new Rect(header.x, header.y, header.width - 190f, header.height), L("RimCord_Preview_Title"));
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
            string scenarioLabel = scenario == LiveScenario ? L("RimCord_Preview_Live") : L("RimCord_Preview_Scenario_" + scenario);
            if (Widgets.ButtonText(new Rect(header.xMax - 180f, header.y, 180f, 24f), scenarioLabel, true, true, true, null))
            {
                var options = new List<FloatMenuOption> { new FloatMenuOption(L("RimCord_Preview_Live"), () => scenario = LiveScenario) };
                foreach (string id in PreviewScenarios.Ids)
                {
                    string captured = id;
                    options.Add(new FloatMenuOption(L("RimCord_Preview_Scenario_" + id), () => scenario = captured));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }

            PresenceSnapshot snap = BuildPreview(out string context);
            var card = new Rect(inner.x, header.yMax + 4f, inner.width, inner.height - header.height - 4f);
            Widgets.DrawBoxSolid(card, new Color(0.12f, 0.13f, 0.15f));

            if (snap == null)
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = Color.gray;
                Widgets.Label(card, L("RimCord_Preview_Cleared"));
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                return;
            }

            var art = new Rect(card.x + 8f, card.y + 8f, card.height - 16f, card.height - 16f);
            Widgets.DrawBoxSolid(art, new Color(0.22f, 0.24f, 0.28f));
            Text.Font = GameFont.Tiny;
            DrawArt(art, snap.LargeImage);
            if (!string.IsNullOrEmpty(snap.LargeText)) TooltipHandler.TipRegion(art, snap.LargeText);
            if (snap.SmallImage != null)
            {
                var small = new Rect(art.xMax - 26f, art.yMax - 26f, 30f, 30f);
                Widgets.DrawBoxSolid(small, new Color(0.12f, 0.13f, 0.15f));
                DrawArt(small.ContractedBy(2f), snap.SmallImage);
                TooltipHandler.TipRegion(small, snap.SmallImage + (string.IsNullOrEmpty(snap.SmallText) ? "" : "\n" + snap.SmallText));
            }

            float x = art.xMax + 10f, w = card.xMax - x - 8f, y = card.y + 6f;
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(x, y, w, 22f), "RimWorld");
            y += 20f;
            Text.Font = GameFont.Tiny;
            Line(ref y, x, w, snap.Details);
            string state = snap.State;
            if (snap.PartySize.HasValue) state = (state ?? "") + " " + L("RimCord_Preview_Party", snap.PartySize.Value, snap.PartyMax ?? snap.PartySize.Value);
            Line(ref y, x, w, state);
            if (snap.StartUnix.HasValue)
            {
                long elapsed = Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - snap.StartUnix.Value);
                Line(ref y, x, w, L("RimCord_Preview_Elapsed", TimeSpan.FromSeconds(elapsed).ToString(elapsed >= 3600 ? @"h\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture)));
            }
            float bx = x;
            foreach (var b in snap.Buttons ?? new List<PresenceButton>())
            {
                var br = new Rect(bx, card.yMax - 28f, Math.Min(160f, w / 2f - 4f), 22f);
                Widgets.DrawBoxSolid(br, new Color(0.3f, 0.31f, 0.35f));
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(br, b.Label);
                Text.Anchor = TextAnchor.UpperLeft;
                TooltipHandler.TipRegion(br, b.Url);
                bx = br.xMax + 6f;
            }
            GUI.color = Color.gray;
            Text.Anchor = TextAnchor.LowerRight;
            Widgets.Label(new Rect(card.x, card.y, card.width - 6f, card.height - 2f), L("RimCord_Preview_Context", context));
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
        }

        private static readonly Dictionary<string, Texture2D> artCache = new Dictionary<string, Texture2D>();

        private static void DrawArt(Rect rect, string key)
        {
            Texture2D tex = null;
            if (!string.IsNullOrEmpty(key) && !artCache.TryGetValue(key, out tex))
                artCache[key] = tex = ContentFinder<Texture2D>.Get("RimCord/" + key, false);
            if (tex != null) { GUI.DrawTexture(rect, tex, ScaleMode.ScaleToFit); return; }
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(rect.ContractedBy(2f), key ?? "-");
            Text.Anchor = TextAnchor.UpperLeft;
        }

        private static void Line(ref float y, float x, float w, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Widgets.Label(new Rect(x, y, w, 20f), text);
            y += 18f;
        }

        private PresenceSnapshot BuildPreview(out string context)
        {
            var controller = PresenceController.Instance;
            GameSnapshot game;
            PresenceEvent ev = null;
            if (scenario == LiveScenario)
            {
                game = controller?.Game ?? new GameSnapshot { Ui = UiContext.MainMenu };
                ev = controller?.Scheduler.Current;
            }
            else
            {
                game = PreviewScenarios.Build(scenario, Loc, out ev);
            }
            try
            {
                if (controller != null) return controller.Preview(Cfg, game, ev, out context);
                var composer = new PresenceComposer(new PlaceholderRegistry(), Loc);
                var snap = composer.Compose(Cfg, game, ev, null);
                context = composer.LastContext;
                return snap;
            }
            catch (Exception ex)
            {
                RimCordLogger.Exception("preview", ex);
                context = "error";
                return null;
            }
        }


        private static void Heading(Listing_Standard l, string key)
        {
            Text.Font = GameFont.Medium;
            l.Label(L(key));
            Text.Font = GameFont.Small;
            l.GapLine(6f);
        }

        private static void Note(Listing_Standard l, string text)
        {
            GUI.color = Color.gray;
            Text.Font = GameFont.Tiny;
            l.Label(text);
            Text.Font = GameFont.Small;
            GUI.color = Color.white;
        }

        private static void Warn(Listing_Standard l, string text)
        {
            GUI.color = new Color(1f, 0.6f, 0.4f);
            Text.Font = GameFont.Tiny;
            l.Label(text);
            Text.Font = GameFont.Small;
            GUI.color = Color.white;
        }

        private static void Check(Listing_Standard l, string key, ref bool value)
            => l.CheckboxLabeled(L(key), ref value, Loc.Get(key + "_Tip"), 0f, 1f);

        private static int IntSlider(Listing_Standard l, string key, int value, int min, int max)
            => Mathf.RoundToInt(l.SliderLabeled(L(key, value), value, min, max, 0.5f, Loc.Get(key + "_Tip")));

        private static void Choice<T>(Listing_Standard l, string labelKey, T current, IEnumerable<T> values, Func<T, string> label, Action<T> set)
        {
            var row = l.GetRect(28f, 1f);
            Widgets.Label(new Rect(row.x, row.y + 3f, row.width * 0.5f, row.height), L(labelKey));
            if (Widgets.ButtonText(new Rect(row.x + row.width * 0.5f, row.y, row.width * 0.5f, row.height), label(current), true, true, true, null))
            {
                var options = new List<FloatMenuOption>();
                foreach (var v in values)
                {
                    T captured = v;
                    options.Add(new FloatMenuOption(label(v), () => { set(captured); RimCordMod.SettingsChanged(); }));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            l.Gap(4f);
        }

        private static IEnumerable<T> EnumValues<T>() => Enum.GetValues(typeof(T)).Cast<T>();

        private string TextRow(Listing_Standard l, string labelKey, string value, string fieldId, int maxLength = 256)
        {
            var row = l.GetRect(28f, 1f);
            Widgets.Label(new Rect(row.x, row.y + 3f, row.width * 0.3f, row.height), L(labelKey));
            var field = new Rect(row.x + row.width * 0.3f, row.y, row.width * 0.7f, row.height);
            GUI.SetNextControlName(fieldId);
            string result = Widgets.TextField(field, value ?? "", maxLength, null);
            if (GUI.GetNameOfFocusedControl() == fieldId) focusedField = fieldId;
            l.Gap(2f);
            return result;
        }

        private static void MarkCustom()
        {
            Cfg.Preset = Presets.Custom;
        }


        private void DrawGeneral(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_General");
            Check(l, "RimCord_Enabled", ref Cfg.Enabled);
            Choice(l, "RimCord_Preset", Cfg.Preset, Presets.All, p => L("RimCord_Preset_" + p), p =>
            {
                if (p == Cfg.Preset) return;
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(L("RimCord_Preset_Confirm", L("RimCord_Preset_" + p)),
                    () => { Presets.Apply(Cfg, p); RimCordMod.SettingsChanged(); }, false, null, WindowLayer.Dialog));
            });
            Note(l, L("RimCord_Preset_" + Cfg.Preset + "_Desc"));
            l.Gap();
            Check(l, "RimCord_PauseDetection", ref Cfg.PauseDetection);
            if (Cfg.PauseDetection) Cfg.PauseDelaySeconds = IntSlider(l, "RimCord_PauseDelay", Cfg.PauseDelaySeconds, 0, 600);
            Choice(l, "RimCord_Timestamps", Cfg.Timestamps, EnumValues<TimestampMode>(), m => L("RimCord_Timestamps_" + m), m => Cfg.Timestamps = m);
            Note(l, L("RimCord_Timestamps_" + Cfg.Timestamps + "_Desc"));
            if (RimCordMod.Settings.Migrated) Note(l, L("RimCord_MigratedNote"));
            if (RimCordMod.Settings.LoadWarning != null) Warn(l, L(RimCordMod.Settings.LoadWarning));
        }

        private void DrawAppearance(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_Appearance");
            Choice(l, "RimCord_LargeImage", Cfg.LargeImage, EnumValues<LargeImageMode>(), m => L("RimCord_LargeImage_" + m), m => Cfg.LargeImage = m);
            if (Cfg.LargeImage == LargeImageMode.Custom)
            {
                Cfg.CustomLargeImage = TextRow(l, "RimCord_CustomImage", Cfg.CustomLargeImage, "rc_large", TextLimits.MaxUrl);
                if (!string.IsNullOrEmpty(Cfg.CustomLargeImage) && !TextLimits.IsValidImage(Cfg.CustomLargeImage)) Warn(l, L("RimCord_InvalidImage"));
            }
            Choice(l, "RimCord_SmallImage", Cfg.SmallImage, EnumValues<SmallImageMode>(), m => L("RimCord_SmallImage_" + m), m => Cfg.SmallImage = m);
            if (Cfg.SmallImage == SmallImageMode.Custom)
            {
                Cfg.CustomSmallImage = TextRow(l, "RimCord_CustomImage", Cfg.CustomSmallImage, "rc_small", TextLimits.MaxUrl);
                if (!string.IsNullOrEmpty(Cfg.CustomSmallImage) && !TextLimits.IsValidImage(Cfg.CustomSmallImage)) Warn(l, L("RimCord_InvalidImage"));
            }
            Note(l, L("RimCord_ImageHelp"));
            if (!AssetRegistry.ExtendedArtworkUploaded) Note(l, L("RimCord_ExtendedArtworkPending"));

            l.Gap();
            Heading(l, "RimCord_Buttons");
            for (int i = 0; i < Cfg.Buttons.Count; i++)
            {
                var b = Cfg.Buttons[i];
                l.CheckboxLabeled(L("RimCord_ButtonEnabled", i + 1), ref b.Enabled, null, 0f, 1f);
                if (!b.Enabled) continue;
                b.Label = TextRow(l, "RimCord_ButtonLabel", b.Label, "rc_btn_label_" + i, 64);
                b.Url = TextRow(l, "RimCord_ButtonUrl", b.Url, "rc_btn_url_" + i, TextLimits.MaxUrl);
                if (!TextLimits.IsValidButtonUrl(b.Url)) Warn(l, L("RimCord_InvalidUrl"));
                ShowIssues(l, b.Label);
            }
            Note(l, L("RimCord_ButtonsNote"));
        }

        private static readonly string[] TemplateFields = { "Details", "State", "LargeText", "SmallText" };

        private void DrawCustom(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_CustomPresence");
            var contexts = new List<string>(TemplateContext.Base);
            foreach (string c in EventCategory.All) contexts.Add(TemplateContext.ForEvent(c));
            Choice(l, "RimCord_TemplateContext", templateContext, contexts, ContextLabel, c => templateContext = c);
            Note(l, L(templateContext == TemplateContext.Default ? "RimCord_TemplateContext_DefaultNote" : "RimCord_TemplateContext_InheritNote"));

            var existing = Cfg.GetTemplates(templateContext);
            var effective = PresenceComposer.Effective(Cfg, templateContext);
            foreach (string field in TemplateFields)
            {
                string own = Get(existing, field);
                string id = "rc_tpl_" + field;
                string edited = TextRow(l, "RimCord_Template_" + field, own ?? "", id, TemplateEngine.MaxTemplateLength);
                if (own == null && edited.Length == 0)
                {
                    GUI.color = Color.gray;
                    Text.Font = GameFont.Tiny;
                    l.Label("   " + L("RimCord_Template_Inherited", Get(effective, field) ?? ""));
                    Text.Font = GameFont.Small;
                    GUI.color = Color.white;
                }
                if (edited != (own ?? ""))
                {
                    Set(Cfg.GetOrCreateTemplates(templateContext), field, edited.Length == 0 && templateContext != TemplateContext.Default ? null : edited);
                    MarkCustom();
                }
                ShowIssues(l, edited);
            }
            if (existing != null && l.ButtonText(L("RimCord_ResetContext"), null, 1f))
            {
                Cfg.Templates.Remove(templateContext);
                if (templateContext == TemplateContext.Default) Presets.Apply(Cfg, Presets.Classic);
                MarkCustom();
            }
            Note(l, L("RimCord_TemplateSyntax"));

            l.Gap();
            Heading(l, "RimCord_Placeholders");
            placeholderSearch = TextRow(l, "RimCord_Search", placeholderSearch, "rc_search", 64);
            Note(l, L("RimCord_PlaceholderInsertHelp"));
            var registry = PresenceController.Instance?.Registry ?? new PlaceholderRegistry();
            string group = null;
            foreach (var def in registry.All)
            {
                string desc = def.External ? (def.DisplayName + (string.IsNullOrEmpty(def.Description) ? "" : ": " + def.Description) + " (" + def.Owner + ")") : L(def.DescriptionKey);
                if (placeholderSearch.Length > 0
                    && def.Name.IndexOf(placeholderSearch, StringComparison.OrdinalIgnoreCase) < 0
                    && desc.IndexOf(placeholderSearch, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (def.Group != group)
                {
                    group = def.Group;
                    l.Label(L("RimCord_PhGroup_" + group));
                }
                var row = l.GetRect(22f, 1f);
                Widgets.DrawHighlightIfMouseover(row);
                bool available = registry.IsAvailable(def) && (def.Dlc == null || DlcIntegrations.IsRunning(def.Dlc, Cfg));
                if (!available) GUI.color = Color.gray;
                float nameWidth = def.External ? 300f : 170f;
                Widgets.Label(new Rect(row.x + 8f, row.y, nameWidth, row.height), "{" + def.Name + "}");
                Text.Font = GameFont.Tiny;
                Widgets.Label(new Rect(row.x + nameWidth + 10f, row.y + 2f, row.width - nameWidth - 10f, row.height), desc + (def.Dlc != null ? " (" + def.Dlc + ")" : ""));
                Text.Font = GameFont.Small;
                GUI.color = Color.white;
                if (Widgets.ButtonInvisible(row, true)) Insert("{" + def.Name + "}");
            }
        }

        private static string ContextLabel(string context)
        {
            if (context.StartsWith("event_", StringComparison.Ordinal)) return L("RimCord_TemplateContext_Event", L("RimCord_EventCategory_" + context.Substring(6)));
            return L("RimCord_TemplateContext_" + context);
        }

        private void Insert(string token)
        {
            string field = focusedField != null && focusedField.StartsWith("rc_tpl_", StringComparison.Ordinal) ? focusedField.Substring(7) : "Details";
            var set = Cfg.GetOrCreateTemplates(templateContext);
            string current = Get(set, field) ?? "";
            if (current.Length + token.Length > TemplateEngine.MaxTemplateLength) return;
            Set(set, field, current + token);
            GUIUtility.systemCopyBuffer = token;
            MarkCustom();
            RimCordMod.SettingsChanged();
        }

        private static string Get(TemplateSet set, string field)
        {
            if (set == null) return null;
            switch (field)
            {
                case "Details": return set.Details;
                case "State": return set.State;
                case "LargeText": return set.LargeText;
                default: return set.SmallText;
            }
        }

        private static void Set(TemplateSet set, string field, string value)
        {
            switch (field)
            {
                case "Details": set.Details = value; break;
                case "State": set.State = value; break;
                case "LargeText": set.LargeText = value; break;
                default: set.SmallText = value; break;
            }
        }

        private static void ShowIssues(Listing_Standard l, string template)
        {
            if (string.IsNullOrEmpty(template)) return;
            var registry = PresenceController.Instance?.Registry;
            Func<string, bool> known = registry != null ? (Func<string, bool>)registry.IsKnown : new PlaceholderRegistry().IsKnown;
            // Placeholders from other mods stay valid in a saved template even while that mod is not loaded.
            foreach (var issue in TemplateEngine.Validate(template, n => known(n) || n.IndexOf(':') > 0))
                Warn(l, "   " + (issue.Argument == null ? L(issue.MessageKey) : L(issue.MessageKey, issue.Argument)));
        }

        private void DrawActivities(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_Activities");
            Check(l, "RimCord_ActivitiesEnabled", ref Cfg.ActivitiesEnabled);
            if (!Cfg.ActivitiesEnabled) return;
            Check(l, "RimCord_HeuristicActivities", ref Cfg.HeuristicActivities);
            Cfg.ActivityMinSeconds = IntSlider(l, "RimCord_ActivityMinSeconds", Cfg.ActivityMinSeconds, 5, 300);
            l.Gap();
            foreach (var category in EnumValues<ActivityCategory>())
            {
                bool on = !Cfg.DisabledActivityCategories.Contains(category);
                l.CheckboxLabeled(L("RimCord_ActivityCategory_" + category), ref on, Loc.Get("RimCord_ActivityCategory_" + category + "_Tip"), 0f, 1f);
                if (on) Cfg.DisabledActivityCategories.Remove(category); else Cfg.DisabledActivityCategories.Add(category);
            }
            var current = PresenceController.Instance?.Resolver;
            if (current != null && current.Current != ActivityKind.None)
            {
                var info = ActivityInfo.Get(current.Current);
                Note(l, L("RimCord_CurrentActivity", current.CurrentText, L(info != null && info.Heuristic ? "RimCord_Heuristic" : "RimCord_Confirmed")));
            }
        }

        private void DrawEvents(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_Events");
            Check(l, "RimCord_EventsEnabled", ref Cfg.EventsEnabled);
            if (!Cfg.EventsEnabled) return;
            Cfg.EventMinSeconds = IntSlider(l, "RimCord_EventMinSeconds", Cfg.EventMinSeconds, 5, 120);
            Cfg.EventMaxAgeSeconds = IntSlider(l, "RimCord_EventMaxAge", Cfg.EventMaxAgeSeconds, Math.Max(15, Cfg.EventMinSeconds), 900);
            l.Gap();
            foreach (string category in EventCategory.All)
            {
                bool on = !Cfg.DisabledEventCategories.Contains(category);
                l.CheckboxLabeled(L("RimCord_EventCategory_" + category), ref on, Loc.Get("RimCord_EventCategory_" + category + "_Tip"), 0f, 1f);
                if (on) Cfg.DisabledEventCategories.Remove(category); else Cfg.DisabledEventCategories.Add(category);
                if (!on) continue;
                int priority = Cfg.PriorityFor(category);
                int edited = Mathf.RoundToInt(l.SliderLabeled("   " + L("RimCord_Priority", priority), priority, 1, 99, 0.5f, null));
                if (edited != priority)
                {
                    if (edited == EventCategory.DefaultPriority(category)) Cfg.PriorityOverrides.Remove(category);
                    else Cfg.PriorityOverrides[category] = edited;
                }
            }
            if (Cfg.PriorityOverrides.Count > 0 && l.ButtonText(L("RimCord_ResetPriorities"), null, 1f)) Cfg.PriorityOverrides.Clear();
        }

        private void DrawDlcs(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_Dlcs");
            foreach (string dlc in DlcId.All)
            {
                bool on = Cfg.IsDlcEnabled(dlc);
                l.CheckboxLabeled(L("RimCord_Dlc_" + dlc), ref on, L("RimCord_Dlc_" + dlc + "_Tip"), 0f, 1f);
                if (on) Cfg.DisabledDlcs.Remove(dlc); else Cfg.DisabledDlcs.Add(dlc);
                Note(l, "   " + L(DlcIntegrations.Status(dlc, Cfg)));
            }
        }

        private void DrawIntegrations(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_Integrations");
            Note(l, L("RimCord_Int_Intro"));
            Check(l, "RimCord_Int_Master", ref Cfg.IntegrationsEnabled);
            Note(l, L("RimCord_Int_Api", RimCordAPI.ApiVersionText));
            var list = RimCordAPI.Runtime.GetIntegrations();
            if (list.Count == 0)
            {
                l.Gap();
                Note(l, L("RimCord_Int_None"));
                return;
            }
            foreach (var info in list)
            {
                l.GapLine(12f);
                DrawIntegration(l, info);
            }
        }

        private void DrawIntegration(Listing_Standard l, IntegrationInfo info)
        {
            string key = info.PackageId.ToLowerInvariant();
            var prefs = Cfg.GetOrCreateIntegration(key);
            var runtime = RimCordAPI.Runtime;

            Text.Font = GameFont.Medium;
            l.Label(info.DisplayName);
            Text.Font = GameFont.Small;
            Note(l, L("RimCord_Int_Package", info.PackageId, string.IsNullOrEmpty(info.Version) ? "-" : info.Version));
            string status = !info.Compatible ? L("RimCord_Int_Status_Incompatible", info.RequiredApi, RimCordAPI.ApiVersionText)
                : info.Suspended ? L("RimCord_Int_Status_Suspended")
                : !info.Enabled ? L("RimCord_Int_Status_Disabled") : L("RimCord_Int_Status_Active");
            Note(l, L("RimCord_Int_Status", status));
            Note(l, L("RimCord_Int_Summary", info.ActiveEvents, info.Providers, info.Placeholders, info.Assets));
            if (info.Placeholders > 0) Note(l, string.Join("  ", runtime.PlaceholderNames(info.PackageId).Select(n => "{" + n + "}").ToArray()));
            if (!string.IsNullOrEmpty(info.LastError)) Warn(l, L("RimCord_Int_LastError", info.LastError));
            if (!info.Compatible) return;

            Check(l, "RimCord_Int_Enabled", ref prefs.Enabled);
            if (prefs.Enabled)
            {
                Check(l, "RimCord_Int_Events", ref prefs.Events);
                Check(l, "RimCord_Int_Activities", ref prefs.Activities);
                Check(l, "RimCord_Int_Placeholders", ref prefs.Placeholders);
                bool urls = prefs.Artwork == ArtworkPolicy.AllowExternalUrls;
                Check(l, "RimCord_Int_Artwork", ref urls);
                prefs.Artwork = urls ? ArtworkPolicy.AllowExternalUrls : ArtworkPolicy.BuiltInOnly;
                prefs.PriorityBias = IntSlider(l, "RimCord_Int_Priority", prefs.PriorityBias, -IntegrationPrefs.MaxBias, IntegrationPrefs.MaxBias);
            }
            if (info.Suspended && l.ButtonText(L("RimCord_Int_Resume"), null, 1f))
            {
                runtime.Resume(info.PackageId);
                RimCordMod.SettingsChanged();
            }
            if (!prefs.IsDefault && l.ButtonText(L("RimCord_Int_Reset"), null, 1f))
            {
                Cfg.Integrations.Remove(key);
                RimCordMod.SettingsChanged();
            }
        }

        private void DrawPopulation(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_Population");
            l.Label(L("RimCord_PopulationScope"));
            foreach (var scope in EnumValues<PopulationScope>())
                if (l.RadioButton(L("RimCord_PopulationScope_" + scope), Cfg.PopulationScope == scope, 12f, L("RimCord_PopulationScope_" + scope + "_Tip"), null))
                    Cfg.PopulationScope = scope;
            l.Gap();
            l.Label(L("RimCord_PopulationDisplay"));
            foreach (var display in EnumValues<PopulationDisplay>())
                if (l.RadioButton(L("RimCord_PopulationDisplay_" + display), Cfg.PopulationDisplay == display, 12f, L("RimCord_PopulationDisplay_" + display + "_Tip"), null))
                    Cfg.PopulationDisplay = display;
            Note(l, L("RimCord_PopulationNote"));
        }

        private void DrawPrivacy(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_Privacy");
            var p = Cfg.Privacy;
            foreach (var mode in EnumValues<PrivacyMode>())
                if (l.RadioButton(L("RimCord_PrivacyMode_" + mode), p.Mode == mode, 0f, L("RimCord_PrivacyMode_" + mode + "_Tip"), null))
                    p.Mode = mode;
            l.Gap();
            if (p.Mode == PrivacyMode.Disabled || p.Mode == PrivacyMode.Generic) return;
            l.CheckboxLabeled(L("RimCord_AnonymizeNames"), ref p.AnonymizeNames, L("RimCord_AnonymizeNames_Tip"), 0f, 1f);
            l.Gap();
            l.Label(L("RimCord_PrivacyShow"));
            foreach (var c in PrivacySettings.Toggleable)
            {
                bool forced = p.Mode == PrivacyMode.Quick && !p.IsVisible(c) && p.GetToggle(c);
                bool on = p.GetToggle(c);
                if (forced) GUI.color = Color.gray;
                l.CheckboxLabeled(L("RimCord_Privacy_" + c) + (forced ? " " + L("RimCord_Privacy_HiddenByQuick") : ""), ref on, null, 0f, 1f);
                GUI.color = Color.white;
                p.SetToggle(c, on);
            }
            Note(l, L("RimCord_PrivacyNote"));
        }

        private void DrawAdvanced(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_Advanced");
            Cfg.UpdateSpacingSeconds = IntSlider(l, "RimCord_UpdateSpacing", Cfg.UpdateSpacingSeconds, 4, 60);
            Check(l, "RimCord_AllowUnofficialClients", ref Cfg.AllowUnofficialClients);
            Check(l, "RimCord_VerboseLogging", ref Cfg.VerboseLogging);

            l.Gap();
            Heading(l, "RimCord_ImportExport");
            string path = ConfigFilePath();
            if (l.ButtonText(L("RimCord_ExportClipboard"), null, 1f))
            {
                GUIUtility.systemCopyBuffer = ConfigSerializer.ToJson(Cfg);
                Messages.Message(L("RimCord_Exported"), MessageTypeDefOf.TaskCompletion, false);
            }
            if (l.ButtonText(L("RimCord_ImportClipboard"), null, 1f)) Import(GUIUtility.systemCopyBuffer);
            if (l.ButtonText(L("RimCord_ExportFile"), null, 1f))
            {
                try
                {
                    File.WriteAllText(path, ConfigSerializer.ToJson(Cfg), new UTF8Encoding(false));
                    Messages.Message(L("RimCord_ExportedFile", path), MessageTypeDefOf.TaskCompletion, false);
                }
                catch (Exception ex)
                {
                    Messages.Message(L("RimCord_FileError", ex.Message), MessageTypeDefOf.RejectInput, false);
                }
            }
            if (l.ButtonText(L("RimCord_ImportFile"), null, 1f))
            {
                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists) Messages.Message(L("RimCord_FileMissing", path), MessageTypeDefOf.RejectInput, false);
                    else if (info.Length > 1024 * 1024) Messages.Message(L("RimCord_Import_TooLarge"), MessageTypeDefOf.RejectInput, false);
                    else Import(File.ReadAllText(path));
                }
                catch (Exception ex)
                {
                    Messages.Message(L("RimCord_FileError", ex.Message), MessageTypeDefOf.RejectInput, false);
                }
            }
            Note(l, L("RimCord_ImportFileNote", path));

            l.Gap();
            if (l.ButtonText(L("RimCord_ResetAll"), null, 1f))
            {
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(L("RimCord_ResetAll_Confirm"), () =>
                {
                    RimCordMod.Settings.Config = new PresenceConfig();
                    RimCordMod.SettingsChanged();
                }, true, null, WindowLayer.Dialog));
            }
        }

        private static string ConfigFilePath() => Path.Combine(GenFilePaths.ConfigFolderPath, "RimCord_config.json");

        private static void Import(string json)
        {
            var loaded = ConfigSerializer.FromJson(json, out string error);
            if (loaded == null)
            {
                Messages.Message(L(error ?? "RimCord_Import_InvalidJson"), MessageTypeDefOf.RejectInput, false);
                return;
            }
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(L("RimCord_Import_Confirm"), () =>
            {
                RimCordMod.Settings.Config = loaded;
                RimCordMod.SettingsChanged();
                Messages.Message(L("RimCord_Imported"), MessageTypeDefOf.TaskCompletion, false);
            }, true, null, WindowLayer.Dialog));
        }


        private void DrawDiagnostics(Listing_Standard l)
        {
            Heading(l, "RimCord_Section_Diagnostics");
            var c = PresenceController.Instance;
            if (c == null)
            {
                Warn(l, L("RimCord_Diag_NotRunning"));
                return;
            }

            var lines = DiagnosticsLines(c);
            foreach (var line in lines) l.Label(line);

            l.Gap();
            var row = l.GetRect(30f, 1f);
            float w = (row.width - 18f) / 4f;
            if (Widgets.ButtonText(new Rect(row.x, row.y, w, row.height), L("RimCord_Diag_Reconnect"), true, true, true, null)) c.Reconnect();
            if (Widgets.ButtonText(new Rect(row.x + (w + 6f), row.y, w, row.height), L("RimCord_Diag_Refresh"), true, true, true, null)) c.Refresh();
            if (Widgets.ButtonText(new Rect(row.x + (w + 6f) * 2, row.y, w, row.height), L("RimCord_Diag_ClearEvents"), true, true, true, null)) c.ClearEvents();
            if (Widgets.ButtonText(new Rect(row.x + (w + 6f) * 3, row.y, w, row.height), L("RimCord_Diag_Copy"), true, true, true, null))
            {
                GUIUtility.systemCopyBuffer = string.Join("\n", lines) + "\n" + (c.IpcStatus?.LastPayload ?? "");
                Messages.Message(L("RimCord_Diag_Copied"), MessageTypeDefOf.TaskCompletion, false);
            }

            l.Gap();
            Heading(l, "RimCord_Diag_Payload");
            string payload = c.IpcStatus?.LastPayload ?? L("RimCord_Diag_None");
            float h = Text.CalcHeight(payload, l.ColumnWidth) + 8f;
            Widgets.TextArea(l.GetRect(Math.Min(h, 220f), 1f), payload, true);
            Note(l, L("RimCord_Diag_PayloadNote"));

            l.Gap();
            Heading(l, "RimCord_Diag_Performance");
            foreach (var kv in c.Perf.Entries.OrderBy(k => k.Key))
                l.Label(string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.000} ms avg · {2:0.000} ms max · {3} runs", kv.Key, kv.Value.Average, kv.Value.Max, kv.Value.Count));
            if (l.ButtonText(L("RimCord_Diag_ResetPerf"), null, 1f)) c.Perf.Reset();

            l.Gap();
            Heading(l, "RimCord_Diag_Events");
            var current = c.Scheduler.Current;
            foreach (var e in c.Scheduler.Events)
                l.Label((e == current ? "▶ " : "   ") + Describe(e));
            if (c.Scheduler.Events.Count == 0) Note(l, L("RimCord_Diag_None"));
            Note(l, L("RimCord_Diag_Recent"));
            for (int i = c.Scheduler.Recent.Count - 1; i >= 0; i--) Note(l, "   " + Describe(c.Scheduler.Recent[i]));
        }

        private static string Describe(PresenceEvent e)
            => string.Format(CultureInfo.InvariantCulture, "[{0}] {1} · {2} · p{3}{4} · {5}", e.State, e.Category, e.Title, e.Priority,
                e.Count > 1 ? " ×" + e.Count : "", e.Key);

        private static List<string> DiagnosticsLines(PresenceController c)
        {
            var s = c.IpcStatus ?? new IpcStatus();
            double now = StopwatchClock.Instance.Now;
            string Ago(double t) => double.IsNaN(t) ? L("RimCord_Diag_Never") : L("RimCord_Diag_SecondsAgo", Math.Round(now - t, 1));
            string In(double t) => double.IsNaN(t) ? "-" : (t <= now ? L("RimCord_Diag_Now") : L("RimCord_Diag_InSeconds", Math.Round(t - now, 1)));

            var lines = new List<string>
            {
                L("RimCord_Diag_State", L("RimCord_IpcState_" + s.State)),
                L("RimCord_Diag_Transport", c.IpcTransportName ?? "-", s.Endpoint ?? "-"),
                L("RimCord_Diag_LastAttempt", Ago(s.LastAttemptAt)),
                L("RimCord_Diag_LastConnected", Ago(s.LastConnectedAt)),
                L("RimCord_Diag_LastSend", Ago(s.LastSendAt)),
                L("RimCord_Diag_LastAck", Ago(s.LastAckAt)),
                L("RimCord_Diag_NextSend", s.HasPendingSubmission ? In(s.NextSendAt) : "-"),
                L("RimCord_Diag_NextReconnect", s.State == IpcConnectionState.Connected ? "-" : In(s.NextReconnectAt)),
                L("RimCord_Diag_Reconnects", s.ReconnectAttempts),
            };
            if (!string.IsNullOrEmpty(s.LastError)) lines.Add(L("RimCord_Diag_LastError", s.LastError));

            var game = c.Game;
            var info = ActivityInfo.Get(game.Activity);
            lines.Add(L("RimCord_Diag_Context", L("RimCord_Ui_" + game.Ui), c.LastContext ?? "-"));
            lines.Add(L("RimCord_Diag_Activity", game.ActivityText ?? "-", info == null ? "-" : L(info.Heuristic ? "RimCord_Heuristic" : "RimCord_Confirmed")));
            lines.Add(L("RimCord_Diag_Event", c.Scheduler.Current?.Title ?? "-", c.Scheduler.PendingCount));
            lines.Add(L("RimCord_Diag_Versions", "2.0.0", VersionControl.CurrentVersionString, IpcTransportFactory.IsWindows ? "Windows" : Environment.OSVersion.Platform.ToString()));
            foreach (string dlc in DlcId.All) lines.Add("   " + dlc + ": " + L(DlcIntegrations.Status(dlc, RimCordMod.Settings.Config)));
            foreach (string warning in CompatibilityWarnings()) lines.Add(warning);
            return lines;
        }

        private static IEnumerable<string> CompatibilityWarnings()
        {
            foreach (var mod in ModsConfig.ActiveModsInLoadOrder)
            {
                if (mod == null || mod.PackageId == null) continue;
                string id = mod.PackageId.ToLowerInvariant();
                if (id.Contains("rimcord")) continue;
                if (id.Contains("discord") || id.Contains("richpresence") || id.Contains("rich.presence"))
                    yield return L("RimCord_Diag_OtherRpcMod", mod.Name);
            }
        }
    }
}
