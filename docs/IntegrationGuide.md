# Integrating with RimCord

Reference: [API.md](API.md). Working example: [`Examples/SampleIntegration`](../Examples/SampleIntegration). Snippets: [`docs/examples`](examples).

## Pick an approach

**RimCord is optional for your mod:** copy [`examples/RimCordBridge.cs`](examples/RimCordBridge.cs) into your project. It does not reference RimCord, so your mod runs the same without it.

**RimCord is required:** reference `RimCord.dll` and use the typed API. Declare the dependency in About.xml.

## Optional dependency (bridge)

1. Copy `RimCordBridge.cs` into your project and change its namespace.
2. Start it from a static constructor:

```csharp
[StaticConstructorOnStartup]
public static class MyModRimCord
{
    static MyModRimCord()
    {
        if (!RimCordBridge.Connect("your.package.id", "Your Mod", "1.0.0")) return; // RimCord missing or too old

        RimCordBridge.RegisterPlaceholder("hull", "Hull integrity", "Current hull of your ship", () => Ship.HullPercent + "%");
        RimCordBridge.RegisterActivity("repair", () => Ship.Repairing ? "Repairing the ship" : null);
    }
}
```

3. Publish events when something happens:

```csharp
RimCordBridge.PublishEvent("hull_low", "Hull integrity low", "12% left", priority: 60);
```

4. In About.xml, add `Yvrie.rimcord` to `loadAfter` (not to `modDependencies`) so RimCord is loaded first when it is there.

Every bridge call returns `false` when RimCord is absent, too old, or has your integration switched off.

## Required dependency (direct)

1. In your `.csproj`, reference RimCord's DLL without copying it:

```xml
<Reference Include="RimCord">
  <HintPath>path\to\RimCord\1.7\Assemblies\RimCord.dll</HintPath>
  <Private>false</Private>
</Reference>
```

Use the `1.6` folder when you build for RimWorld 1.6. The two builds have the same API.

2. In About.xml:

```xml
<modDependencies>
  <li><packageId>Yvrie.rimcord</packageId><displayName>RimCord - Discord Rich Presence</displayName></li>
</modDependencies>
<loadAfter><li>Yvrie.rimcord</li></loadAfter>
```

3. Register once, then add what you need ([`examples/DirectIntegration.cs`](examples/DirectIntegration.cs) shows all of it):

```csharp
RimCordAPI.RegisterIntegration("your.package.id", "Your Mod", "1.0.0", requiredApiVersion: "1.0");
RimCordAPI.PublishEvent(new EventRequest { Source = "your.package.id", Id = "hull_low", Details = "Hull integrity low" });
```

## What to use for what

| You want to show | Use |
|---|---|
| Something that just happened | An event. One-shot for a moment, `Persistent` for a state you cancel yourself |
| What the player is doing now, in general | An activity provider |
| A value the player can put in their own text | A placeholder |
| A picture | An asset (see the limits in [API.md](API.md#assets-and-images)) |

Some guidance:

- Keep events rare. RimCord accepts 12 per minute per mod and shows the highest priority first.
- Give names a generic version. If a text can contain a colonist's name, set `MayContainNames` and a `GenericDetails`, or the event is dropped when the player hides names.
- Pick the right privacy class for placeholders. When in doubt leave the default, which hides the value together with the activity.
- Keep callbacks cheap. They run on the main thread. A provider is called every 15 seconds by default and a placeholder every 10; raise `IntervalSeconds` / `RefreshSeconds` if the work is expensive.
- Do not poll `GetCurrentContext` in `Update`. Subscribe to `PresenceUpdated` instead, or read it when you need it.
- Publish persistent events again from `ColonyLoaded` if they should survive a load.

## Try it

1. Build the sample (`dotnet build Examples/SampleIntegration -c Release -p:RimWorldVersion=1.7`).
2. Put both mod folders in RimWorld's `Mods` folder (the sample folder is `Examples/SampleIntegration`, it already holds the `1.7/Assemblies` output). Enable Harmony, RimCord, then the sample.
3. Start a colony. The log shows `[SampleIntegration] Registered with RimCord API`. In RimCord's settings, **Integrations** lists the sample with its placeholder and activity.
4. Put `{example.rimcord.sample:sleepers}` in a template (Custom presence). When most colonists sleep, the activity "The colony is asleep" appears.

## Troubleshooting

| Symptom | Likely cause |
|---|---|
| `Connect` / `RegisterIntegration` returns false or `IncompatibleApi` | RimCord is missing, or older than the API version you asked for |
| `Disabled` | The player turned your integration or that feature off in RimCord's settings |
| `RateLimited` / `LimitReached` | Too many events, or a per-mod limit is full (see the limits table) |
| Event accepted but never shown | A higher-priority event is showing, events are off, or privacy hides events |
| Placeholder is empty | The player's privacy settings hide its class, the integration is disabled, the resolver threw, or `IsAvailable` returned false |
| Provider never called | Activities are off, the integration is disabled, or it is suspended |
