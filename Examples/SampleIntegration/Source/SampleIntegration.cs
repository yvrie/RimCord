using System;
using System.Linq;
using RimCord.API;
using RimWorld;
using Verse;

namespace SampleIntegration
{
    [StaticConstructorOnStartup]
    public static class SampleIntegration
    {
        public const string PackageId = "example.rimcord.sample";

        static SampleIntegration()
        {
            try
            {
                var result = RimCordAPI.RegisterIntegration(PackageId, "RimCord Sample Integration", "1.0.0", "1.0");
                if (result != ApiResult.Ok)
                {
                    Log.Warning("[SampleIntegration] RimCord rejected the registration: " + result);
                    return;
                }

                RimCordAPI.RegisterPlaceholder(PackageId, "sleepers", "Sleeping colonists", () => Sleepers().ToString(), new PlaceholderOptions
                {
                    Description = "How many colonists on the current map are asleep",
                    Example = "2",
                    Privacy = ApiPrivacy.Population,
                    RefreshSeconds = 10,
                    Fallback = "0",
                });

                RimCordAPI.RegisterActivityProvider(PackageId, "night_shift", () =>
                {
                    int asleep = Sleepers();
                    int total = Find.CurrentMap?.mapPawns.FreeColonistsSpawnedCount ?? 0;
                    if (total == 0 || asleep * 2 < total) return null;
                    return new ApiActivity { Text = "The colony is asleep", Priority = ApiPriority.Low };
                }, new ActivityProviderOptions { IntervalSeconds = 20 });

                RimCordAPI.ColonyLoaded += context =>
                    RimCordAPI.PublishEvent(new EventRequest
                    {
                        Source = PackageId,
                        Id = "hello",
                        Details = "Sample integration is running",
                        State = "RimCord API " + context.ApiVersion,
                        Priority = ApiPriority.Low,
                        MinDurationSeconds = 10,
                    });

                Log.Message("[SampleIntegration] Registered with RimCord API " + RimCordAPI.ApiVersionText + ".");
            }
            catch (Exception ex)
            {
                Log.Warning("[SampleIntegration] " + ex);
            }
        }

        private static int Sleepers()
        {
            var map = Find.CurrentMap;
            return map == null ? 0 : map.mapPawns.FreeColonistsSpawned.Count(p => !p.Awake());
        }
    }
}
