using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using RimCord.Core;

namespace RimCord.API
{
    /// <summary>Result of an API call. Numeric values are part of the contract and never change.</summary>
    public enum ApiResult
    {
        Ok = 0,
        InvalidArgument = 1,
        NotRegistered = 2,
        Duplicate = 3,
        IncompatibleApi = 4,
        Disabled = 5,
        Suspended = 6,
        RateLimited = 7,
        LimitReached = 8,
        Unavailable = 9,
    }

    public static class ApiCapability
    {
        public const string Integrations = "Integrations";
        public const string CustomEvents = "CustomEvents";
        public const string ActivityProviders = "ActivityProviders";
        public const string Placeholders = "Placeholders";
        public const string Assets = "Assets";
        public const string Context = "Context";
        public const string Lifecycle = "Lifecycle";
        public const string Localization = "Localization";

        internal static readonly string[] All =
        {
            Integrations, CustomEvents, ActivityProviders, Placeholders, Assets, Context, Lifecycle, Localization,
        };
    }

    /// <summary>
    /// Priorities for external events and activities. They always rank below raids, mental breaks and urgent
    /// emergencies (80+), whatever a mod asks for. The player can also shift an integration up or down.
    /// </summary>
    public static class ApiPriority
    {
        public const int Min = 1;
        public const int Low = 20;
        public const int Normal = 40;
        public const int High = 60;
        public const int Urgent = 75;
        public const int Max = 79;
    }

    public enum ApiPrivacy
    {
        Activity = 0,
        Public = 1,
        ColonyName = 2,
        FactionName = 3,
        PawnNames = 4,
        Population = 5,
        Wealth = 6,
        Events = 7,
    }

    public sealed class LocalizedText
    {
        private readonly Dictionary<string, string> byLanguage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public LocalizedText() { }
        public LocalizedText(string text) { Default = text; }

        public string Default { get; set; }

        public LocalizedText Add(string language, string text)
        {
            if (!string.IsNullOrEmpty(language) && byLanguage.Count < 32) byLanguage[language] = text;
            return this;
        }

        public string Resolve(string language)
        {
            if (language != null && byLanguage.TryGetValue(language, out var t) && !string.IsNullOrEmpty(t)) return t;
            if (!string.IsNullOrEmpty(Default)) return Default;
            return byLanguage.TryGetValue("English", out var en) ? en : null;
        }

        public bool IsEmpty => string.IsNullOrEmpty(Default) && byLanguage.Count == 0;

        internal string Fingerprint()
        {
            var keys = new List<string>(byLanguage.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            var sb = new System.Text.StringBuilder(Default);
            foreach (var k in keys) sb.Append('').Append(k).Append('=').Append(byLanguage[k]);
            return sb.ToString();
        }

        internal LocalizedText Sanitized(int maxLength)
        {
            if (this == null) return null;
            var copy = new LocalizedText(TextLimits.Truncate(TextLimits.Clean(Default), maxLength));
            if (copy.Default.Length == 0) copy.Default = null;
            foreach (var kv in byLanguage)
            {
                string t = TextLimits.Truncate(TextLimits.Clean(kv.Value), maxLength);
                if (t.Length > 0) copy.byLanguage[kv.Key] = t;
            }
            return copy;
        }

        public static implicit operator LocalizedText(string text) => text == null ? null : new LocalizedText(text);
    }

    public sealed class EventRequest
    {
        public string Source;
        public string Id;
        public LocalizedText Details;
        public LocalizedText State;
        /// <summary>Text to use when the player hides pawn names. Required when <see cref="MayContainNames"/> is true, otherwise ignored.</summary>
        public LocalizedText GenericDetails;
        public bool MayContainNames;
        /// <summary><see cref="ApiPriority"/> value, 1 to 79.</summary>
        public int Priority = ApiPriority.Normal;
        /// <summary>How long the event stays up once Discord shows it, 5 to 120 s.</summary>
        public double MinDurationSeconds = 15;
        /// <summary>Drops the event unseen after this long, up to 600 s. Ignored for persistent events.</summary>
        public double MaxAgeSeconds = 180;
        /// <summary>Persistent events stay until cancelled, unregistered or disabled (at most an hour unless republished). Others show once.</summary>
        public bool Persistent;
        public string AssetId;
    }

    public sealed class ApiActivity
    {
        public LocalizedText Text;
        /// <summary>Text for when the player hides pawn names. Required when <see cref="MayContainNames"/> is true.</summary>
        public LocalizedText GenericText;
        public bool MayContainNames;
        /// <summary>1 to 79. Built-in activities compete with it by their own priority.</summary>
        public int Priority = ApiPriority.Normal;
        public string AssetId;
    }

    public sealed class ActivityProviderOptions
    {
        /// <summary>Time between evaluations, 5 to 600 s. The provider is never called every frame.</summary>
        public double IntervalSeconds = 15;
    }

    public sealed class PlaceholderOptions
    {
        public LocalizedText DisplayName;
        public LocalizedText Description;
        public string Example;
        public ApiPrivacy Privacy = ApiPrivacy.Activity;
        /// <summary>The resolver is called at most this often, 1 to 600 s. The last value is reused in between.</summary>
        public double RefreshSeconds = 10;
        public string Fallback;
        public Func<bool> IsAvailable;
    }

    public sealed class PresenceAsset
    {
        public string Source;
        public string Id;
        public string DiscordAssetKey;
        public string DisplayName;
        public string FallbackAssetKey;
    }

    public sealed class IntegrationInfo
    {
        internal IntegrationInfo(string packageId, string displayName, string version, string requiredApi, bool compatible,
            bool enabled, bool suspended, int events, int providers, int placeholders, int assets, string lastError, int failures)
        {
            PackageId = packageId; DisplayName = displayName; Version = version; RequiredApi = requiredApi; Compatible = compatible;
            Enabled = enabled; Suspended = suspended; ActiveEvents = events; Providers = providers; Placeholders = placeholders;
            Assets = assets; LastError = lastError; Failures = failures;
        }

        public string PackageId { get; }
        public string DisplayName { get; }
        public string Version { get; }
        public string RequiredApi { get; }
        public bool Compatible { get; }
        public bool Enabled { get; }
        public bool Suspended { get; }
        public int ActiveEvents { get; }
        public int Providers { get; }
        public int Placeholders { get; }
        public int Assets { get; }
        public string LastError { get; }
        public int Failures { get; }
    }

    /// <summary>
    /// Immutable view of RimCord's state. Values the player's privacy settings hide are null, empty or -1. Never contains
    /// Discord account data, and no setter or reference leads back into RimCord.
    /// </summary>
    public sealed class ApiContext
    {
        private static readonly IReadOnlyList<string> NoStrings = new ReadOnlyCollection<string>(new string[0]);
        private static readonly IReadOnlyList<IntegrationInfo> NoIntegrations = new ReadOnlyCollection<IntegrationInfo>(new IntegrationInfo[0]);

        internal ApiContext(ApiContextData d)
        {
            ApiVersion = d.ApiVersion; RimCordVersion = d.RimCordVersion; GameVersion = d.GameVersion;
            InGame = d.InGame; UiContext = d.UiContext; Paused = d.Paused;
            ColonyName = d.ColonyName; ColonistCount = d.ColonistCount; Season = d.Season; Biome = d.Biome;
            ActiveDlcs = d.ActiveDlcs == null ? NoStrings : new ReadOnlyCollection<string>(new List<string>(d.ActiveDlcs));
            PresenceEnabled = d.PresenceEnabled; PresenceHidden = d.PresenceHidden;
            Details = d.Details; State = d.State;
            ActivityId = d.ActivityId; ActivityText = d.ActivityText; EventId = d.EventId; EventText = d.EventText;
            DiscordConnected = d.DiscordConnected; ConnectionState = d.ConnectionState;
            Integrations = d.Integrations == null ? NoIntegrations : new ReadOnlyCollection<IntegrationInfo>(new List<IntegrationInfo>(d.Integrations));
            Capabilities = new ReadOnlyCollection<string>(new List<string>(ApiCapability.All));
        }

        public string ApiVersion { get; }
        public string RimCordVersion { get; }
        public string GameVersion { get; }
        public bool InGame { get; }
        public string UiContext { get; }
        public bool Paused { get; }
        public string ColonyName { get; }
        public int ColonistCount { get; }
        public string Season { get; }
        public string Biome { get; }
        public IReadOnlyList<string> ActiveDlcs { get; }
        public bool PresenceEnabled { get; }
        public bool PresenceHidden { get; }
        public string Details { get; }
        public string State { get; }
        public string ActivityId { get; }
        public string ActivityText { get; }
        public string EventId { get; }
        public string EventText { get; }
        public bool DiscordConnected { get; }
        public string ConnectionState { get; }
        public IReadOnlyList<IntegrationInfo> Integrations { get; }
        public IReadOnlyList<string> Capabilities { get; }
    }

    internal sealed class ApiContextData
    {
        public string ApiVersion, RimCordVersion, GameVersion, UiContext, ColonyName, Season, Biome, Details, State;
        public string ActivityId, ActivityText, EventId, EventText, ConnectionState;
        public bool InGame, Paused, PresenceEnabled, PresenceHidden, DiscordConnected;
        public int ColonistCount = -1;
        public IList<string> ActiveDlcs;
        public IList<IntegrationInfo> Integrations;
    }
}
