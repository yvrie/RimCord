using System.Collections.Generic;
using RimCord.Core;
using RimCord.Core.Ipc;

namespace RimCord.API
{
    internal static class ApiContextFactory
    {
        public static ApiContext Create(ApiRuntime runtime, PresenceConfig cfg, GameSnapshot game, PresenceSnapshot sent,
            PresenceEvent ev, IpcConnectionState connection, string rimcordVersion)
        {
            var privacy = cfg.Privacy;
            bool disabled = !cfg.Enabled || privacy.Mode == PrivacyMode.Disabled;
            bool hidden = privacy.Mode == PrivacyMode.Generic || privacy.Mode == PrivacyMode.Disabled;
            var d = new ApiContextData
            {
                RimCordVersion = rimcordVersion,
                PresenceEnabled = !disabled,
                PresenceHidden = hidden,
                DiscordConnected = connection == IpcConnectionState.Connected,
                ConnectionState = connection.ToString(),
                UiContext = game.Ui.ToString(),
                InGame = game.InGame,
                Paused = game.Paused,
                GameVersion = game.GameVersion,
            };
            if (!hidden)
            {
                bool names = Shown(privacy, PrivacyCategory.PawnNames);
                if (Shown(privacy, PrivacyCategory.ColonyName)) d.ColonyName = game.ColonyName;
                if (Shown(privacy, PrivacyCategory.Population)) d.ColonistCount = game.Colonists;
                if (Shown(privacy, PrivacyCategory.Biome)) d.Biome = game.Biome;
                d.Season = game.Season;
                if (Shown(privacy, PrivacyCategory.Dlc)) d.ActiveDlcs = new List<string>(game.Dlcs);
                if (sent != null) { d.Details = sent.Details; d.State = sent.State; }
                if (Shown(privacy, PrivacyCategory.Activity) && game.Activity != ActivityKind.None)
                {
                    d.ActivityId = game.Activity == ActivityKind.External ? game.ActivityExternalId : game.Activity.ToString();
                    d.ActivityText = game.ActivityText;
                }
                if (ev != null && Shown(privacy, PrivacyCategory.Events))
                {
                    bool hideNames = ev.MayContainNames && (!names || !Shown(privacy, PrivacyCategory.FactionName));
                    d.EventId = ev.Key.StartsWith("ext:") ? ev.Key.Substring(4) : ev.Category;
                    d.EventText = hideNames ? ev.GenericTitle : (string.IsNullOrEmpty(ev.Title) ? ev.GenericTitle : ev.Title);
                }
            }
            return runtime.BuildContext(d);
        }

        private static bool Shown(PrivacySettings p, PrivacyCategory c) => p.IsVisible(c) && !p.ShouldAnonymize(c);
    }
}
