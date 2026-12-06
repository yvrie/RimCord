using System;
using System.Collections.Generic;
using Verse;

namespace RimCord
{
    internal static class RimCordLogger
    {
        private const string Prefix = "[RimCord] ";
        private const double RepeatSeconds = 300;
        private static readonly Dictionary<string, double> lastLogged = new Dictionary<string, double>();
        private static readonly object gate = new object();

        public static bool Verbose { get; set; }

        public static void Info(string message) => Log.Message(Prefix + message);

        public static void Debug(string message)
        {
            if (Verbose) Log.Message(Prefix + "[debug] " + message);
        }

        public static void Warning(string key, string message)
        {
            if (ShouldLog(key)) Log.Warning(Prefix + message);
        }

        public static void Error(string key, string message)
        {
            if (ShouldLog(key)) Log.Error(Prefix + message);
        }

        public static void Exception(string key, Exception ex)
            => Warning(key, key + " failed: " + ex.GetType().Name + ": " + ex.Message + (Verbose ? "\n" + ex.StackTrace : ""));

        private static bool ShouldLog(string key)
        {
            double now = Core.StopwatchClock.Instance.Now;
            lock (gate)
            {
                if (lastLogged.TryGetValue(key, out double last) && now - last < RepeatSeconds) return false;
                if (lastLogged.Count > 256) lastLogged.Clear();
                lastLogged[key] = now;
                return true;
            }
        }
    }
}
