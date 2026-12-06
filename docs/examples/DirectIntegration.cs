// Direct integration: your mod references RimCord.dll (Private = false) and uses the typed API.
// Use this when RimCord is a required dependency. For an optional dependency see RimCordBridge.cs.
//
// This file only uses RimCord.API and the base library, so it compiles without RimWorld. In a real mod the callbacks
// would read game state (Find.CurrentMap and so on); they always run on the main thread.

using System;
using RimCord.API;

namespace Example.Integration
{
    public sealed class DirectIntegration
    {
        public const string PackageId = "example.shipmod";

        private readonly Func<int> hullPercent;

        public DirectIntegration(Func<int> hullPercent)
        {
            this.hullPercent = hullPercent;
        }

        public bool Register()
        {
            // Registration works at any time, even before RimCord has finished starting.
            var result = RimCordAPI.RegisterIntegration(PackageId, "Ship Mod", "1.0.0", requiredApiVersion: "1.0");
            if (result != ApiResult.Ok && result != ApiResult.Duplicate) return false;

            RimCordAPI.RegisterPlaceholder(PackageId, "hull", new LocalizedText("Hull integrity").Add("German", "Rumpfzustand"),
                () => hullPercent() + "%",
                new PlaceholderOptions
                {
                    Description = "Current hull integrity of your ship",
                    Example = "87%",
                    Privacy = ApiPrivacy.Public,   // it says nothing about the colony or its people
                    RefreshSeconds = 10,
                    Fallback = "?",
                });
            // In a template: Hull {example.shipmod:hull}

            RimCordAPI.RegisterActivityProvider(PackageId, "docking", ProvideActivity, new ActivityProviderOptions { IntervalSeconds = 15 });

            // Lifecycle notifications run on the main thread; a handler that throws is isolated and eventually removed.
            RimCordAPI.ColonyLoaded += OnColonyLoaded;
            return true;
        }

        public void Unregister()
        {
            RimCordAPI.ColonyLoaded -= OnColonyLoaded;
            RimCordAPI.UnregisterIntegration(PackageId); // removes everything this mod added, including its events
        }

        // Return null when there is nothing to show; RimCord then falls back to its own activities.
        private ApiActivity ProvideActivity()
        {
            int hull = hullPercent();
            if (hull >= 100) return null;
            return new ApiActivity
            {
                Text = new LocalizedText("Repairing the ship (" + hull + "%)").Add("German", "Repariert das Schiff (" + hull + "%)"),
                Priority = ApiPriority.Normal,
            };
        }

        public ApiResult ReportDamage(int hull)
        {
            return RimCordAPI.PublishEvent(new EventRequest
            {
                Source = PackageId,
                Id = "hull_damage",
                Details = "Hull damaged",
                State = "Integrity " + hull + "%",
                Priority = hull < 25 ? ApiPriority.High : ApiPriority.Normal,
                MinDurationSeconds = 20,
            });
        }

        public void SetAlarm(bool on)
        {
            if (on)
                RimCordAPI.PublishEvent(new EventRequest { Source = PackageId, Id = "alarm", Details = "Ship alarm", Persistent = true, Priority = ApiPriority.High });
            else
                RimCordAPI.CancelEvent(PackageId, "alarm");
        }

        private void OnColonyLoaded(ApiContext context)
        {
            // Persistent events do not survive a colony change; publish again here if you still need them.
            // The context is a read-only snapshot and respects the player's privacy settings (names can be null).
            if (context.PresenceEnabled && !context.PresenceHidden) ReportDamage(hullPercent());
        }
    }
}
