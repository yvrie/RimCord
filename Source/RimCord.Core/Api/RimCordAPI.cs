using System;
using System.Collections.Generic;
using RimCord.Core;

namespace RimCord.API
{
    public static class RimCordAPI
    {
        internal static readonly ApiRuntime Runtime = new ApiRuntime(StopwatchClock.Instance);


        public static Version ApiVersion => new Version(ApiVersionInfo.Major, ApiVersionInfo.Minor, ApiVersionInfo.Patch);

        public static string ApiVersionText => ApiVersionInfo.Text;

        public static bool IsAvailable => Runtime.IsAvailable;

        public static bool HasCapability(string capability)
        {
            if (string.IsNullOrEmpty(capability)) return false;
            foreach (var c in ApiCapability.All)
                if (string.Equals(c, capability, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static IReadOnlyList<string> Capabilities => GetCurrentContext().Capabilities;


        public static ApiResult RegisterIntegration(string packageId, string displayName, string version, string requiredApiVersion = null)
            => Runtime.RegisterIntegration(packageId, displayName, version, requiredApiVersion);

        public static ApiResult UnregisterIntegration(string packageId) => Runtime.UnregisterIntegration(packageId);
        public static bool IsIntegrationRegistered(string packageId) => Runtime.IsRegistered(packageId);
        public static bool IsIntegrationEnabled(string packageId) => Runtime.IsIntegrationEnabled(packageId);


        public static ApiResult PublishEvent(EventRequest request) => Runtime.PublishEvent(request);
        public static ApiResult CancelEvent(string source, string eventId) => Runtime.CancelEvent(source, eventId);


        public static ApiResult RegisterActivityProvider(string packageId, string providerId, Func<ApiActivity> provider, ActivityProviderOptions options = null)
            => Runtime.RegisterActivityProvider(packageId, providerId, provider, options);

        public static ApiResult UnregisterActivityProvider(string packageId, string providerId) => Runtime.UnregisterActivityProvider(packageId, providerId);

        public static ApiResult InvalidateActivityProvider(string packageId, string providerId = null) => Runtime.InvalidateProvider(packageId, providerId);


        public static ApiResult RegisterPlaceholder(string packageId, string name, LocalizedText displayName, Func<string> resolver, PlaceholderOptions options = null)
        {
            if (displayName != null)
            {
                options = options ?? new PlaceholderOptions();
                if (options.DisplayName == null) options.DisplayName = displayName;
            }
            return Runtime.RegisterPlaceholder(packageId, name, resolver, options);
        }

        public static ApiResult UnregisterPlaceholder(string packageId, string name) => Runtime.UnregisterPlaceholder(packageId, name);


        public static ApiResult RegisterAsset(PresenceAsset asset) => Runtime.RegisterAsset(asset);
        public static ApiResult UnregisterAsset(string source, string assetId) => Runtime.UnregisterAsset(source, assetId);


        public static ApiContext GetCurrentContext() => Runtime.GetContext();

        // All handlers run on the main thread. Exceptions are caught; a handler that keeps failing is removed.

        public static event Action<ApiContext> Initialized
        {
            add { Runtime.Hub.AddInitialized(value); }
            remove { Runtime.Hub.Initialized.Remove(value); }
        }

        public static event Action<ApiContext> PresenceUpdated
        {
            add { Runtime.Hub.PresenceUpdated.Add(value); }
            remove { Runtime.Hub.PresenceUpdated.Remove(value); }
        }

        public static event Action<ApiContext> ColonyLoaded
        {
            add { Runtime.Hub.ColonyLoaded.Add(value); }
            remove { Runtime.Hub.ColonyLoaded.Remove(value); }
        }

        public static event Action<ApiContext> ColonyUnloaded
        {
            add { Runtime.Hub.ColonyUnloaded.Add(value); }
            remove { Runtime.Hub.ColonyUnloaded.Remove(value); }
        }

        public static event Action<ApiContext> SettingsChanged
        {
            add { Runtime.Hub.SettingsChanged.Add(value); }
            remove { Runtime.Hub.SettingsChanged.Remove(value); }
        }

        public static event Action<ApiContext> ConnectionChanged
        {
            add { Runtime.Hub.ConnectionChanged.Add(value); }
            remove { Runtime.Hub.ConnectionChanged.Remove(value); }
        }
    }

    public static class RimCordSimpleApi
    {
        public static string ApiVersionText => ApiVersionInfo.Text;
        public static bool IsAvailable => RimCordAPI.IsAvailable;
        public static bool HasCapability(string capability) => RimCordAPI.HasCapability(capability);

        public static int RegisterIntegration(string packageId, string displayName, string version, string requiredApiVersion)
            => (int)RimCordAPI.RegisterIntegration(packageId, displayName, version, requiredApiVersion);

        public static int UnregisterIntegration(string packageId) => (int)RimCordAPI.UnregisterIntegration(packageId);

        public static int PublishEvent(string packageId, string eventId, string details, string state, int priority, int minSeconds, int maxAgeSeconds, bool persistent)
            => (int)RimCordAPI.PublishEvent(new EventRequest
            {
                Source = packageId, Id = eventId, Details = details, State = state, Priority = priority,
                MinDurationSeconds = minSeconds, MaxAgeSeconds = maxAgeSeconds, Persistent = persistent,
            });

        public static int CancelEvent(string packageId, string eventId) => (int)RimCordAPI.CancelEvent(packageId, eventId);

        public static int RegisterActivityProvider(string packageId, string providerId, Func<string> text, int priority, int intervalSeconds)
            => text == null ? (int)ApiResult.InvalidArgument
                : (int)RimCordAPI.RegisterActivityProvider(packageId, providerId,
                    () => { string t = text(); return string.IsNullOrEmpty(t) ? null : new ApiActivity { Text = t, Priority = priority }; },
                    new ActivityProviderOptions { IntervalSeconds = intervalSeconds });

        public static int RegisterPlaceholder(string packageId, string name, string displayName, string description, Func<string> resolver, int refreshSeconds)
            => (int)RimCordAPI.RegisterPlaceholder(packageId, name, displayName, resolver,
                new PlaceholderOptions { Description = description, RefreshSeconds = refreshSeconds });
    }
}
