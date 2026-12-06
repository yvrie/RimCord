using System;
using System.Reflection;
using HarmonyLib;
using RimCord.Presence;
using RimCord.UI;
using UnityEngine;
using Verse;

namespace RimCord
{
    public class RimCordMod : Mod
    {
        private const string HarmonyId = "com.l0venote.rimcord";

        public static RimCordMod Instance { get; private set; }
        public static RimCordSettings Settings { get; private set; }

        private SettingsWindow window;

        public static string VersionText
        {
            get
            {
                try { return Instance?.Content?.ModMetaData?.ModVersion ?? ""; }
                catch (Exception) { return ""; }
            }
        }

        public RimCordMod(ModContentPack content) : base(content)
        {
            Instance = this;
            try
            {
                Settings = GetSettings<RimCordSettings>();
            }
            catch (Exception ex)
            {
                Log.Warning("[RimCord] Settings could not be loaded, using defaults: " + ex.Message);
                Settings = new RimCordSettings();
            }
            Settings.Config.Sanitize();

            try
            {
                new PresenceController().Start();
                new Harmony(HarmonyId).PatchAll(Assembly.GetExecutingAssembly());
                RimCordLogger.Info("2.0 loaded" + (Settings.Migrated ? " (settings migrated from 1.x)" : "") + ".");
            }
            catch (Exception ex)
            {
                Log.Error("[RimCord] Failed to start: " + ex);
            }
        }

        public override string SettingsCategory() => "RimCord";

        public override void DoSettingsWindowContents(Rect inRect)
        {
            window = window ?? new SettingsWindow();
            window.Draw(inRect);
        }

        public override void WriteSettings()
        {
            Settings.Config.Sanitize();
            base.WriteSettings();
            PresenceController.Instance?.ApplySettings();
        }

        public static void SettingsChanged() => PresenceController.Instance?.ApplySettings();
    }
}
