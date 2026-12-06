using System;
using System.Collections.Generic;

namespace RimCord.Core
{
    public static class ConfigSerializer
    {
        public const string Format = "rimcord-config";

        public static string ToJson(PresenceConfig c)
        {
            var w = new JsonWriter().BeginObject()
                .Prop("format", Format)
                .Prop("version", PresenceConfig.CurrentVersion)
                .Prop("enabled", c.Enabled)
                .Prop("preset", c.Preset);

            w.Name("templates").BeginObject();
            foreach (var kv in c.Templates)
            {
                if (kv.Value == null || kv.Value.IsEmpty) continue;
                w.Name(kv.Key).BeginObject();
                if (kv.Value.Details != null) w.Prop("details", kv.Value.Details);
                if (kv.Value.State != null) w.Prop("state", kv.Value.State);
                if (kv.Value.LargeText != null) w.Prop("largeText", kv.Value.LargeText);
                if (kv.Value.SmallText != null) w.Prop("smallText", kv.Value.SmallText);
                w.EndObject();
            }
            w.EndObject();

            w.Name("appearance").BeginObject()
                .Prop("largeImage", c.LargeImage.ToString())
                .Prop("customLargeImage", c.CustomLargeImage)
                .Prop("smallImage", c.SmallImage.ToString())
                .Prop("customSmallImage", c.CustomSmallImage)
                .Prop("timestamps", c.Timestamps.ToString());
            w.Name("buttons").BeginArray();
            foreach (var b in c.Buttons) w.BeginObject().Prop("enabled", b.Enabled).Prop("label", b.Label).Prop("url", b.Url).EndObject();
            w.EndArray().EndObject();

            w.Name("population").BeginObject()
                .Prop("scope", c.PopulationScope.ToString())
                .Prop("display", c.PopulationDisplay.ToString())
                .EndObject();

            w.Name("pause").BeginObject()
                .Prop("detection", c.PauseDetection)
                .Prop("delaySeconds", c.PauseDelaySeconds)
                .EndObject();

            w.Name("activities").BeginObject()
                .Prop("enabled", c.ActivitiesEnabled)
                .Prop("heuristic", c.HeuristicActivities)
                .Prop("minSeconds", c.ActivityMinSeconds);
            w.Name("disabledCategories").BeginArray();
            foreach (var a in c.DisabledActivityCategories) w.Value(a.ToString());
            w.EndArray().EndObject();

            w.Name("events").BeginObject()
                .Prop("enabled", c.EventsEnabled)
                .Prop("minSeconds", c.EventMinSeconds)
                .Prop("maxAgeSeconds", c.EventMaxAgeSeconds);
            w.Name("disabledCategories").BeginArray();
            foreach (var e in c.DisabledEventCategories) w.Value(e);
            w.EndArray();
            w.Name("priorities").BeginObject();
            foreach (var kv in c.PriorityOverrides) w.Prop(kv.Key, kv.Value);
            w.EndObject().EndObject();

            w.Name("dlc").BeginObject();
            w.Name("disabled").BeginArray();
            foreach (var d in c.DisabledDlcs) w.Value(d);
            w.EndArray().EndObject();

            w.Name("integrations").BeginObject().Prop("enabled", c.IntegrationsEnabled);
            w.Name("items").BeginObject();
            foreach (var kv in c.Integrations)
            {
                var p = kv.Value;
                if (p == null || p.IsDefault) continue;
                w.Name(kv.Key).BeginObject()
                    .Prop("enabled", p.Enabled).Prop("events", p.Events).Prop("activities", p.Activities)
                    .Prop("placeholders", p.Placeholders).Prop("artwork", p.Artwork.ToString()).Prop("priorityBias", p.PriorityBias)
                    .EndObject();
            }
            w.EndObject().EndObject();

            w.Name("privacy").BeginObject()
                .Prop("mode", c.Privacy.Mode.ToString())
                .Prop("anonymizeNames", c.Privacy.AnonymizeNames);
            w.Name("hidden").BeginArray();
            foreach (var h in c.Privacy.Hidden) w.Value(h.ToString());
            w.EndArray().EndObject();

            w.Name("advanced").BeginObject()
                .Prop("verboseLogging", c.VerboseLogging)
                .Prop("updateSpacingSeconds", c.UpdateSpacingSeconds)
                .Prop("allowUnofficialClients", c.AllowUnofficialClients)
                .EndObject();

            return w.EndObject().ToString();
        }

        public static PresenceConfig FromJson(string json, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(json)) { error = "RimCord_Import_Empty"; return null; }
            object parsed;
            try { parsed = JsonReader.Parse(json.Trim()); }
            catch (FormatException) { error = "RimCord_Import_InvalidJson"; return null; }
            if (!(parsed is IDictionary<string, object> o)) { error = "RimCord_Import_InvalidJson"; return null; }
            if (JsonObj.Str(o, "format") != Format) { error = "RimCord_Import_WrongFormat"; return null; }
            int version = (int)JsonObj.Num(o, "version", 0);
            if (version < 2) { error = "RimCord_Import_WrongFormat"; return null; }
            if (version > PresenceConfig.CurrentVersion) { error = "RimCord_Import_NewerVersion"; return null; }

            var c = new PresenceConfig
            {
                Enabled = JsonObj.Bool(o, "enabled", true),
                Preset = JsonObj.Str(o, "preset", Presets.Custom),
            };

            var templates = JsonObj.Obj(o, "templates");
            if (templates != null)
            {
                foreach (var kv in templates)
                {
                    if (!(kv.Value is IDictionary<string, object> t) || !IsValidContext(kv.Key)) continue;
                    c.Templates[kv.Key] = new TemplateSet
                    {
                        Details = JsonObj.Str(t, "details"),
                        State = JsonObj.Str(t, "state"),
                        LargeText = JsonObj.Str(t, "largeText"),
                        SmallText = JsonObj.Str(t, "smallText"),
                    };
                }
            }

            var ap = JsonObj.Obj(o, "appearance");
            c.LargeImage = JsonObj.Enum(ap, "largeImage", LargeImageMode.Auto);
            c.CustomLargeImage = JsonObj.Str(ap, "customLargeImage", "");
            c.SmallImage = JsonObj.Enum(ap, "smallImage", SmallImageMode.Storyteller);
            c.CustomSmallImage = JsonObj.Str(ap, "customSmallImage", "");
            c.Timestamps = JsonObj.Enum(ap, "timestamps", TimestampMode.SinceLaunch);
            var buttons = JsonObj.Arr(ap, "buttons");
            if (buttons != null)
            {
                c.Buttons.Clear();
                foreach (var b in buttons)
                    if (b is IDictionary<string, object> bo)
                        c.Buttons.Add(new ButtonConfig { Enabled = JsonObj.Bool(bo, "enabled", false), Label = JsonObj.Str(bo, "label", ""), Url = JsonObj.Str(bo, "url", "") });
            }

            var pop = JsonObj.Obj(o, "population");
            c.PopulationScope = JsonObj.Enum(pop, "scope", PopulationScope.CurrentSettlement);
            c.PopulationDisplay = JsonObj.Enum(pop, "display", PopulationDisplay.Party);

            var pause = JsonObj.Obj(o, "pause");
            c.PauseDetection = JsonObj.Bool(pause, "detection", true);
            c.PauseDelaySeconds = JsonObj.Int(pause, "delaySeconds", 60, 0, 3600);

            var act = JsonObj.Obj(o, "activities");
            c.ActivitiesEnabled = JsonObj.Bool(act, "enabled", true);
            c.HeuristicActivities = JsonObj.Bool(act, "heuristic", true);
            c.ActivityMinSeconds = JsonObj.Int(act, "minSeconds", 30, 5, 600);
            foreach (var v in Strings(JsonObj.Arr(act, "disabledCategories")))
                if (Enum.TryParse(v, true, out ActivityCategory cat) && Enum.IsDefined(typeof(ActivityCategory), cat)) c.DisabledActivityCategories.Add(cat);

            var ev = JsonObj.Obj(o, "events");
            c.EventsEnabled = JsonObj.Bool(ev, "enabled", true);
            c.EventMinSeconds = JsonObj.Int(ev, "minSeconds", 15, 5, 300);
            c.EventMaxAgeSeconds = JsonObj.Int(ev, "maxAgeSeconds", 180, 5, 1800);
            foreach (var v in Strings(JsonObj.Arr(ev, "disabledCategories")))
                if (Array.IndexOf(EventCategory.All, v) >= 0) c.DisabledEventCategories.Add(v);
            var prio = JsonObj.Obj(ev, "priorities");
            if (prio != null)
                foreach (var kv in prio)
                    if (Array.IndexOf(EventCategory.All, kv.Key) >= 0 && kv.Value is double d) c.PriorityOverrides[kv.Key] = (int)Math.Round(d);

            foreach (var v in Strings(JsonObj.Arr(JsonObj.Obj(o, "dlc"), "disabled")))
                if (Array.IndexOf(DlcId.All, v) >= 0) c.DisabledDlcs.Add(v);

            var integ = JsonObj.Obj(o, "integrations");
            c.IntegrationsEnabled = JsonObj.Bool(integ, "enabled", true);
            var items = JsonObj.Obj(integ, "items");
            if (items != null)
            {
                foreach (var kv in items)
                {
                    if (!(kv.Value is IDictionary<string, object> io)) continue;
                    c.Integrations[kv.Key] = new IntegrationPrefs
                    {
                        Enabled = JsonObj.Bool(io, "enabled", true),
                        Events = JsonObj.Bool(io, "events", true),
                        Activities = JsonObj.Bool(io, "activities", true),
                        Placeholders = JsonObj.Bool(io, "placeholders", true),
                        Artwork = JsonObj.Enum(io, "artwork", ArtworkPolicy.BuiltInOnly),
                        PriorityBias = JsonObj.Int(io, "priorityBias", 0, -IntegrationPrefs.MaxBias, IntegrationPrefs.MaxBias),
                    };
                }
            }

            var pr = JsonObj.Obj(o, "privacy");
            c.Privacy.Mode = JsonObj.Enum(pr, "mode", PrivacyMode.Normal);
            c.Privacy.AnonymizeNames = JsonObj.Bool(pr, "anonymizeNames", false);
            foreach (var v in Strings(JsonObj.Arr(pr, "hidden")))
                if (Enum.TryParse(v, true, out PrivacyCategory pc) && Enum.IsDefined(typeof(PrivacyCategory), pc)) c.Privacy.SetToggle(pc, false);

            var adv = JsonObj.Obj(o, "advanced");
            c.VerboseLogging = JsonObj.Bool(adv, "verboseLogging", false);
            c.UpdateSpacingSeconds = JsonObj.Int(adv, "updateSpacingSeconds", 5, 5, 60);
            c.AllowUnofficialClients = JsonObj.Bool(adv, "allowUnofficialClients", false);

            c.Sanitize();
            return c;
        }

        private static bool IsValidContext(string key)
        {
            if (Array.IndexOf(TemplateContext.Base, key) >= 0) return true;
            return key.StartsWith("event_", StringComparison.Ordinal) && Array.IndexOf(EventCategory.All, key.Substring(6)) >= 0;
        }

        private static IEnumerable<string> Strings(IList<object> list)
        {
            if (list == null) yield break;
            foreach (var v in list) if (v is string s) yield return s;
        }
    }
}
