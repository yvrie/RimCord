using System;
using System.Globalization;
using RimCord.Core;
using Verse;

namespace RimCord.Presence
{
    internal sealed class RimWorldLocalizer : ILocalizer
    {
        public static readonly RimWorldLocalizer Instance = new RimWorldLocalizer();

        public string Get(string key, params object[] args)
        {
            string text = Lookup(key);
            if (text == null) return null;
            if (args == null || args.Length == 0) return text;
            try
            {
                return string.Format(CultureInfo.CurrentCulture, text, args);
            }
            catch (FormatException)
            {
                RimCordLogger.Warning("format:" + key, "Translation '" + key + "' has invalid {n} arguments.");
                return text;
            }
        }

        private static string Lookup(string key)
        {
            var active = LanguageDatabase.activeLanguage;
            if (active != null && active.TryGetTextFromKey(key, out TaggedString value)) return value.RawText;
            var fallback = LanguageDatabase.defaultLanguage;
            if (fallback != null && fallback != active && fallback.TryGetTextFromKey(key, out value)) return value.RawText;
            return null;
        }
    }
}
