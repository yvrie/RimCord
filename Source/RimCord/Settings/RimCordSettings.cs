using RimCord.Core;
using Verse;

namespace RimCord
{
    public class RimCordSettings : ModSettings
    {
        public PresenceConfig Config = new PresenceConfig();
        public string LoadWarning { get; private set; }
        public bool Migrated { get; private set; }

        public override void ExposeData()
        {
            base.ExposeData();
            string json = Scribe.mode == LoadSaveMode.Saving ? ConfigSerializer.ToJson(Config) : null;
            Scribe_Values.Look(ref json, "RimCordConfig");

            if (Scribe.mode != LoadSaveMode.LoadingVars) return;

            if (!string.IsNullOrEmpty(json))
            {
                var loaded = ConfigSerializer.FromJson(json, out string error);
                if (loaded != null)
                {
                    Config = loaded;
                    return;
                }
                LoadWarning = error;
                Log.Warning("[RimCord] Settings could not be read (" + error + "); using defaults.");
                Config = new PresenceConfig();
                return;
            }

            var v1 = new V1Settings();
            Scribe_Values.Look(ref v1.EnableRichPresence, "EnableRichPresence", true);
            Scribe_Values.Look(ref v1.ShowColonyName, "ShowColonyName", false);
            Scribe_Values.Look(ref v1.ShowColonistCount, "ShowColonistCount", true);
            Scribe_Values.Look(ref v1.ShowInGameYear, "ShowInGameYear", true);
            Scribe_Values.Look(ref v1.ShowInGameQuadrum, "ShowInGameQuadrum", true);
            Scribe_Values.Look(ref v1.EnablePauseDetection, "EnablePauseDetection", true);
            Scribe_Values.Look(ref v1.PauseDisplayDelaySeconds, "PauseDisplayDelaySeconds", 60);
            Scribe_Values.Look(ref v1.ShowMainMenuModCount, "ShowMainMenuModCount", true);
            Scribe_Values.Look(ref v1.ShowBiome, "ShowBiome", false);
            Scribe_Values.Look(ref v1.ShowStorytellerIcon, "ShowStorytellerIcon", true);
            Scribe_Values.Look(ref v1.ShowLetterEvents, "ShowLetterEvents", true);
            Scribe_Values.Look(ref v1.ShowThreatAlerts, "ShowThreatAlerts", true);
            Scribe_Values.Look(ref v1.ShowGameConditions, "ShowGameConditions", true);
            Scribe_Values.Look(ref v1.EnableCustomButton, "EnableCustomButton", false);
            Scribe_Values.Look(ref v1.CustomButtonLabel, "CustomButtonLabel", null);
            Scribe_Values.Look(ref v1.CustomButtonUrl, "CustomButtonUrl", null);
            Config = ConfigMigration.FromV1(v1);
            Migrated = true;
        }
    }
}
