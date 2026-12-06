using System;
using HarmonyLib;
using RimCord.GameState;
using RimCord.Presence;
using Verse;

namespace RimCord.HarmonyPatches
{
    [HarmonyPatch(typeof(Root), nameof(Root.Update))]
    internal static class Root_Update_Patch
    {
        private static bool failed;

        [HarmonyPostfix]
        public static void Postfix()
        {
            if (failed) return;
            try
            {
                PresenceController.Instance?.Tick();
            }
            catch (Exception ex)
            {
                failed = true;
                Log.Error("[RimCord] Presence update failed and was stopped for this session: " + ex);
            }
        }
    }

    [HarmonyPatch(typeof(LetterStack), nameof(LetterStack.ReceiveLetter), new[] { typeof(Letter), typeof(string), typeof(int), typeof(bool) })]
    internal static class LetterStack_ReceiveLetter_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(Letter let)
        {
            try
            {
                LetterEventTracker.OnLetter(let);
            }
            catch (Exception ex)
            {
                RimCordLogger.Exception("letter", ex);
            }
        }
    }

    [HarmonyPatch(typeof(Root), nameof(Root.Shutdown))]
    internal static class Root_Shutdown_Patch
    {
        [HarmonyPrefix]
        public static void Prefix()
        {
            try
            {
                PresenceController.Instance?.Dispose();
            }
            catch (Exception)
            {
                // quitting anyway
            }
        }
    }
}
