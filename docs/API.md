# RimCord API

Other mods can add events, an activity, placeholders and artwork to the player's Discord status through RimCord. Everything goes through the same scheduler, privacy rules and rate limits as RimCord's own content. The API is local: it sends nothing anywhere and exposes no Discord account data.

For a walk-through, see [IntegrationGuide.md](IntegrationGuide.md).

- API version: **1.0.0** (separate from the mod version)
- Namespace: `RimCord.API`, entry point `RimCordAPI`
- Lives in `RimCord.dll`; there is no second assembly to ship

## Two ways to use it

| | Direct | Bridge |
|---|---|---|
| Your mod references `RimCord.dll` | yes (`Private=false`) | no |
| RimCord must be installed | yes, declare it as a dependency | no, everything becomes a no-op without it |
| Typed API (`EventRequest`, `ApiActivity`, ...) | yes | no, strings and numbers only |
| Reflection | none | once, to create delegates; calls afterwards are plain delegate calls |
| Code to add | none | one file, [`examples/RimCordBridge.cs`](examples/RimCordBridge.cs) |

The bridge calls `RimCordSimpleApi`, a small class in RimCord that takes only `string`, `int`, `bool` and `Func<string>`, so your mod never names a RimCord type and cannot hit a missing-type error.

## Versioning

The API follows semantic versioning on its own number.

- **Patch**: fixes, no contract change.
- **Minor**: additions only. Everything that worked keeps working. New capabilities appear in `HasCapability`.
- **Major**: may break. A mod asking for another major gets `IncompatibleApi` and is shown as incompatible in RimCord's settings.
- Deprecated members keep working and are marked `[Obsolete]` for at least one minor version before a major removes them.

Pass the lowest version you need to `RegisterIntegration` (`"1.0"`). Registration works if the major matches and the minor is not newer than RimCord's. Use `HasCapability` to check for features added later.

```csharp
RimCordAPI.ApiVersion        // System.Version 1.0.0
RimCordAPI.ApiVersionText    // "1.0.0"
RimCordAPI.IsAvailable       // RimCord is running
RimCordAPI.HasCapability(ApiCapability.CustomEvents)
```

Capabilities in 1.0: `Integrations`, `CustomEvents`, `ActivityProviders`, `Placeholders`, `Assets`, `Context`, `Lifecycle`, `Localization`.

## Results

Calls return an `ApiResult`. The numbers never change.

| Value | Name | Meaning |
|---|---|---|
| 0 | `Ok` | Accepted |
| 1 | `InvalidArgument` | Missing or invalid input (id, text, key, ...) |
| 2 | `NotRegistered` | Register the integration first, or the item does not exist |
| 3 | `Duplicate` | Already registered under that id |
| 4 | `IncompatibleApi` | You asked for an API version RimCord does not offer |
| 5 | `Disabled` | The player switched the integration, or that feature, off |
| 6 | `Suspended` | Paused after repeated errors in your callbacks |
| 7 | `RateLimited` | Too many events in the last minute |
| 8 | `LimitReached` | A per-integration limit is full |
| 9 | `Unavailable` | Reserved |

`Ok` means RimCord accepted the request. The event can still be dropped later, for example when the scheduler is full or the player's privacy settings hide events.

## Integrations

```csharp
ApiResult RegisterIntegration(string packageId, string displayName, string version, string requiredApiVersion = null)
ApiResult UnregisterIntegration(string packageId)
bool IsIntegrationRegistered(string packageId)
bool IsIntegrationEnabled(string packageId)
```

- Use your mod's `packageId` from About.xml. Ids are compared case-insensitively. 3 to 96 characters: letters, digits, `.`, `_`, `-`.
- Register once, at any time. It works before RimCord has finished starting, in a static constructor, or later.
- A second registration of the same package id returns `Duplicate`.
- An incompatible registration is recorded (so the player sees it in the settings) but nothing else works for it.
- `UnregisterIntegration` removes everything the mod added, including events that are showing.
- `IsIntegrationEnabled` is false when the player switched the integration off or it is suspended. Check it if you want to skip expensive work.

## Events

```csharp
ApiResult PublishEvent(EventRequest request)
ApiResult CancelEvent(string source, string eventId)
```

| `EventRequest` field | Notes |
|---|---|
| `Source` | Your package id |
| `Id` | Your id for the event, unique per source. 1 to 64 characters. Publishing the same id again replaces the event |
| `Details` | First line, and what `{event}` shows. Required |
| `State` | Second line. Optional |
| `MayContainNames` + `GenericDetails` | Set the first if the text can contain pawn or faction names, and give a name-free `GenericDetails`. It replaces the text when the player hides names |
| `Priority` | 1 to 79, see below. Default `ApiPriority.Normal` (40) |
| `MinDurationSeconds` | How long it stays up once Discord shows it. 5 to 120, default 15 |
| `MaxAgeSeconds` | Dropped unseen after this long. Up to 600, default 180. Ignored for persistent events |
| `Persistent` | Stays until you cancel it, unregister, or the player disables the integration. Lasts at most an hour unless you publish it again. Does not survive a colony change |
| `AssetId` | An id registered with `RegisterAsset` |

Text fields are `LocalizedText`: a string converts implicitly, and `.Add("German", "...")` adds a language (RimWorld's folder names). RimCord picks the player's language, then the default text.

How events behave:

- They are posted to RimCord's event scheduler with the key `ext:<package>:<id>` and the category `external`. The scheduler decides what is shown, in priority order, with its usual minimum display time and merging of repeats.
- Priorities stay in the band 1 to 79, so an external event never outranks a raid (90), a mental break (85) or an urgent emergency (80). The player can shift an integration by up to 30 either way; the result is clamped to the same band. `ApiPriority` has `Low` 20, `Normal` 40, `High` 60, `Urgent` 75, `Max` 79.
- Publishing identical content again is ignored, so a mod that republishes every tick does not produce "×40".
- Events are applied on the next RimCord tick (about half a second), not inside your call.
- Nothing is shown while RimCord is off, in "disable" privacy mode, or while the player has switched off events. Events published then are dropped, not saved for later.

## Activity providers

```csharp
ApiResult RegisterActivityProvider(string packageId, string providerId, Func<ApiActivity> provider, ActivityProviderOptions options = null)
ApiResult UnregisterActivityProvider(string packageId, string providerId)
ApiResult InvalidateActivityProvider(string packageId, string providerId = null)
```

An activity is what `{activity}` shows when no event is up. Your provider returns an `ApiActivity` (`Text`, `Priority`, `AssetId`, and the same `MayContainNames` / `GenericText` pair as events) or `null` when nothing applies.

- RimCord calls the provider on the main thread, at most once per `IntervalSeconds` (5 to 600, default 15). It is never called every frame or tick. The last result is reused in between.
- `InvalidateActivityProvider` makes the next sample call it again, for example when your state changed. Pass `null` as the id to refresh all your providers.
- Your activity competes with RimCord's own by priority. A built-in activity such as trading (60) beats an external one with a lower number. Hysteresis and the minimum display time apply as for any activity.
- A provider that throws is counted as a failure (see below) and contributes nothing that round.
- Nothing is called while the integration is disabled, while activities are switched off, or while RimCord is off.

## Placeholders

```csharp
ApiResult RegisterPlaceholder(string packageId, string name, LocalizedText displayName, Func<string> resolver, PlaceholderOptions options = null)
ApiResult UnregisterPlaceholder(string packageId, string name)
```

The player uses it in a template as `{your.package.id:name}`. The package id is lowercase. Names use lowercase letters, digits and `_`, up to 32 characters. Because the full name always contains a colon and a package id, it can never replace a built-in placeholder or another mod's.

| `PlaceholderOptions` | Notes |
|---|---|
| `DisplayName`, `Description` | Shown in the placeholder browser (Custom presence). Localizable |
| `Example` | An example value for the browser |
| `Privacy` | Which privacy toggle hides it. `ApiPrivacy.Activity` if you do not set one. Use `Public` only for values that say nothing about the colony or the player |
| `RefreshSeconds` | The resolver runs at most this often (1 to 600, default 10). The last value is reused in between |
| `Fallback` | Used when the resolver fails or returns nothing, and while the integration is disabled |
| `IsAvailable` | Optional gate. When it returns false the placeholder is empty |

- The browser lists registered placeholders under "Other mods" with the owner's name.
- The player's saved templates keep the text `{your.package.id:name}` whether or not your mod is loaded. Without the mod it renders as empty and the editor does not flag it as an error.
- The result is cleaned (rich text and control characters removed) and cut to 128 characters.

## Assets and images

```csharp
ApiResult RegisterAsset(PresenceAsset asset)
ApiResult UnregisterAsset(string source, string assetId)
```

A `PresenceAsset` maps your own id to an image key, so events and activities can say `AssetId = "alarm"`.

What Discord allows shapes what this can do:

- Discord shows only images that were uploaded to **the Discord application the status belongs to**. That application is RimCord's. A mod cannot upload to it, and RimCord never uploads anything by itself. `DiscordAssetKey` therefore has to be a key RimCord has uploaded (the list is in `docs/artwork-manifest.json`), such as `rimworld_raid`.
- An `https://` image URL is accepted as well, but only for integrations the player allowed to use external images (off by default, in the Integrations settings). RimCord checks the form of the URL (https, no credentials, valid host, 512 characters at most). It does not fetch it, so it cannot tell whether the image loads.
- `FallbackAssetKey` is used when the first key is not available. If neither is usable, no image is set and RimCord's normal artwork is used.
- RimWorld textures cannot be shown. There is no way to send a game texture to Discord.

## Context

```csharp
ApiContext GetCurrentContext()
```

An immutable snapshot, refreshed about once a second and whenever the presence changes. It holds the API and game version, whether you are in a colony and paused, the activity and event on display, the text lines last sent to Discord, whether Discord is connected, the active DLCs, and the registered integrations with their status. Collections are read-only copies and there is no way back into RimCord from it.

It follows the player's privacy settings. Hidden values are `null`, empty or `-1` (colony name, colonist count, biome, DLC list, activity, event text, names). In Generic or Disable privacy mode (`PresenceHidden`) everything beyond the version and connection state is blank. It never contains the Discord user, tokens or the application id.

## Lifecycle events

```csharp
event Action<ApiContext> Initialized, PresenceUpdated, ColonyLoaded, ColonyUnloaded, SettingsChanged, ConnectionChanged
```

| Event | When |
|---|---|
| `Initialized` | RimCord finished starting. A handler added later is called at once |
| `PresenceUpdated` | The text or image sent to Discord changed |
| `ColonyLoaded` / `ColonyUnloaded` | A colony was loaded or the player left it |
| `SettingsChanged` | The player changed RimCord's settings (including your integration's) |
| `ConnectionChanged` | Discord connected or disconnected |

- Handlers run on the main thread, from RimCord's tick. Keep them short.
- Adding and removing handlers is thread safe, and adding the same handler twice has no effect.
- A handler that throws does not affect the others. After five failures it is removed and a warning is logged.
- A handler cannot re-trigger the event it is handling.

## Threading and performance

- Calls into `RimCordAPI` are thread safe. Publishing from another thread queues the request; RimCord applies it on the main thread.
- Your callbacks (providers, resolvers, `IsAvailable`, lifecycle handlers) are only ever called on the main thread, never while RimCord holds a lock.
- There are no extra threads and no blocking calls. Provider and placeholder results are cached by interval, events by queue, and the context is rebuilt about once a second.
- RimCord adds no per-frame work for integrations. The same 0.5 second tick that drives everything else processes them.

## Limits

| Limit | Value |
|---|---|
| Integrations | 64 |
| Events per integration | 8 active, 12 published per minute, 16 waiting |
| Events from all integrations together | 16 active |
| Activity providers per integration | 4 |
| Placeholders per integration | 16 |
| Assets per integration | 16 |
| Text length | 128 characters (longer text is cut) |
| Id length | 64 characters |

## Privacy and security

Input from other mods is treated as untrusted. RimCord checks ids, texts, asset keys, URLs, priorities, durations, placeholder names and what callbacks return, cuts what is too long and cleans rich text and control characters. This is defensive validation against mistakes and sloppy mods, **not a sandbox**: a mod runs inside the same process as RimWorld and can do anything any mod can. Install mods you trust. One consequence: the API takes the package id as a plain argument and cannot tell which mod is calling, so a mod can register, publish and cancel under another mod's package id. The player's per-mod switches and the rate limits then apply to the id it used, not to the mod that really sent it.

What an integration cannot do through the API:

- show anything the player's privacy settings hide: placeholders and activities are filtered by their privacy class, names are replaced by the generic text, and the context is blank in the strict privacy modes;
- bypass the scheduler, the minimum display time or Discord's rate limit (5 updates per 20 seconds);
- raise a priority above 79, so it cannot cover raids, mental breaks or urgent emergencies;
- read or change the Discord connection, the application id, buttons or other integrations' data;
- force an update while RimCord is switched off, in "disable" privacy mode, or while its own events or activities are off.

Log messages from integrations are repeated at most once every five minutes per source.

## Failing integrations

Errors in your callbacks are caught. After three failures in a row RimCord suspends the integration for five minutes: its events are removed, its providers are not called and its placeholders show their fallback. The Integrations settings show the status and the last error, and have a **Resume** button. When the cooldown ends RimCord tries again, and one more failure suspends it again at once. A successful call resets the count.

## Player settings

Settings, Integrations. Stored with RimCord's settings (never in a save game), by package id, so they stay when the mod is removed and added again.

| Setting | Effect |
|---|---|
| Allow other mods to add to my status | Master switch |
| Enabled | Off removes the integration's events, providers and placeholders at once |
| Events, Activities, Placeholders | Each can be switched off on its own |
| Allow external image URLs | Off by default |
| Priority shift (−30 to +30) | Moves the integration's events and activities up or down inside the allowed band |
| Reset | Back to defaults |

## Known limitations

- Callbacks and lifecycle handlers run on RimWorld's main thread only. Publishing from another thread works, but your own callbacks are not moved to your thread.
- Persistent events do not survive a colony load or exit. Publish them again from `ColonyLoaded`.
- RimCord cannot add artwork to its Discord application on a mod's behalf, and cannot verify that an external image URL loads.
