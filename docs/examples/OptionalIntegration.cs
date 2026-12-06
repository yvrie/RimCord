// Optional integration through RimCordBridge.cs: no reference to RimCord.dll, nothing breaks when RimCord is missing.

using System;

namespace Example.Integration
{
    public static class OptionalIntegration
    {
        public const string PackageId = "example.optionalmod";

        public static bool Start(Func<string> currentJob)
        {
            if (!RimCordBridge.Connect(PackageId, "Optional Mod", "1.0.0")) return false;

            RimCordBridge.RegisterPlaceholder("job", "Current job", "What the mod is working on", currentJob, refreshSeconds: 10);
            RimCordBridge.RegisterActivity("job", () =>
            {
                string job = currentJob();
                return string.IsNullOrEmpty(job) ? null : "Working on " + job;
            }, priority: 40, intervalSeconds: 15);
            return true;
        }

        public static void Announce(string text) => RimCordBridge.PublishEvent("announce", text, priority: 40);
    }
}
