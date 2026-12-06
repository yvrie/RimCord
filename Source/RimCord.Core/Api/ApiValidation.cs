using System;
using RimCord.Core;

namespace RimCord.API
{
    internal static class ApiValidation
    {
        public const int MaxPackageId = 96;
        public const int MaxId = 64;
        public const int MaxName = 32;
        public const int MaxDisplayName = 64;
        public const int MaxVersion = 32;
        public const int MaxLanguageVariants = 32;

        public static string PackageKey(string packageId)
        {
            if (string.IsNullOrWhiteSpace(packageId)) return null;
            string p = packageId.Trim();
            if (p.Length < 3 || p.Length > MaxPackageId) return null;
            foreach (char c in p)
                if (!(IsAlnum(c) || c == '.' || c == '_' || c == '-')) return null;
            return p.ToLowerInvariant();
        }

        public static string Id(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            string p = id.Trim();
            if (p.Length > MaxId) return null;
            foreach (char c in p)
                if (!(IsAlnum(c) || c == '.' || c == '_' || c == '-')) return null;
            return p.ToLowerInvariant();
        }

        public static string PlaceholderName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string p = name.Trim().ToLowerInvariant();
            if (p.Length > MaxName) return null;
            foreach (char c in p)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')) return null;
            return p;
        }

        public static string Text(string value, int max)
        {
            string t = TextLimits.Truncate(TextLimits.Clean(value), max);
            return t.Length == 0 ? null : t;
        }

        public static bool AssetKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key) || !TextLimits.IsValidImage(key)) return false;
            if (!IsUrl(key)) return true;
            if (!Uri.TryCreate(key, UriKind.Absolute, out var uri)) return false;
            return uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo) && uri.Host.Contains(".")
                && !uri.IsLoopback && (uri.IsDefaultPort || uri.Port > 0);
        }

        public static bool IsUrl(string key) => key != null && key.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        public static int Priority(int requested, int bias)
        {
            long p = (long)requested + bias;
            return p < ApiPriority.Min ? ApiPriority.Min : p > ApiPriority.Max ? ApiPriority.Max : (int)p;
        }

        public static double Clamp(double v, double min, double max, double fallback)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return fallback;
            return v < min ? min : v > max ? max : v;
        }

        public static bool IsCompatible(string required, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrWhiteSpace(required)) required = ApiVersionInfo.Text.Substring(0, ApiVersionInfo.Text.LastIndexOf('.'));
            string text = required.Trim();
            if (text.Length > 16 || !Version.TryParse(text.IndexOf('.') < 0 ? text + ".0" : text, out var v)) return false;
            normalized = text;
            return v.Major == ApiVersionInfo.Major && v.Minor <= ApiVersionInfo.Minor;
        }

        private static bool IsAlnum(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
    }

    internal static class ApiVersionInfo
    {
        public const int Major = 1;
        public const int Minor = 0;
        public const int Patch = 0;
        public const string Text = "1.0.0";
    }

    internal static class ApiLimits
    {
        public const int MaxIntegrations = 64;
        public const int MaxActiveEvents = 8;           // per integration
        public const int MaxQueuedOps = 16;             // per integration
        public const int MaxTotalActiveEvents = 16;     // across all integrations (the scheduler holds 32 in total)
        public const int EventsPerMinute = 12;          // per integration
        public const int MaxProviders = 4;
        public const int MaxPlaceholders = 16;
        public const int MaxAssets = 16;
        public const int MaxText = TextLimits.MaxText;
        public const double PersistentLeaseSeconds = 3600;
        public const double MinProviderInterval = 5, MaxProviderInterval = 600;
        public const double MinRefresh = 1, MaxRefresh = 600;
        public const double MinVisible = 5, MaxVisible = 120, MaxAge = 600;
        public const int FailureThreshold = 3;
        public const double SuspendSeconds = 300;
        public const int ErrorsKept = 5;
        public const int HandlerFailureLimit = 5;
    }
}
