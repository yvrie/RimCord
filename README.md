<div align="center">

<img src="preview/RimCord_Steam_1920x1080.png" width="760" alt="RimCord: Discord Rich Presence for RimWorld">

[![RimWorld 1.6](https://img.shields.io/badge/RimWorld-1.6-brightgreen?style=flat-square)](https://rimworldgame.com/)
[![RimWorld 1.7](https://img.shields.io/badge/RimWorld-1.7-brightgreen?style=flat-square)](https://rimworldgame.com/)
[![Steam Workshop](https://img.shields.io/badge/Steam-Workshop-1b2838?style=flat-square&logo=steam&logoColor=white)](https://steamcommunity.com/sharedfiles/filedetails/?id=3599106147)
[![Requires Harmony](https://img.shields.io/badge/requires-Harmony-orange?style=flat-square)](https://steamcommunity.com/workshop/filedetails/?id=2009463077)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue?style=flat-square)](#license)

**[Install](#installation)** · **[Features](#features)** · **[Mod authors](#for-mod-authors)**

</div>

RimCord puts your RimWorld colony in your Discord status: the colony, the date, how many colonists you have and what they are busy with. When a raid lands, a fire starts or someone breaks down, the status switches to that event and back again once it has been on screen long enough to read. You choose what is shown.

## Preview

<table align="center">
  <tr>
    <th>In game</th>
    <th>Raid</th>
  </tr>
  <tr>
    <td><img src="preview/Discord_Ingame.png" width="335" alt="Discord status while playing, with colony, date and colonist count"></td>
    <td><img src="preview/Discord_raid.png" width="335" alt="Raid status naming the attacking faction"></td>
  </tr>
  <tr>
    <th>Mental break</th>
    <th>Paused</th>
  </tr>
  <tr>
    <td><img src="preview/Discord_mentalbreak.png" width="335" alt="Mental break status naming the colonist"></td>
    <td><img src="preview/Discord_paused.png" width="335" alt="Paused status with a line about the colony"></td>
  </tr>
</table>

<details>
<summary><b>More examples</b>: arrivals, deaths, conditions, main menu</summary>
<br>

<table align="center">
  <tr>
    <th>Arrival</th>
    <th>Death</th>
  </tr>
  <tr>
    <td><img src="preview/Discord_arrival.png" width="335" alt="Wanderer joins: Jarek"></td>
    <td><img src="preview/Discord_death.png" width="335" alt="Death: Shorty"></td>
  </tr>
  <tr>
    <th>Heat wave</th>
    <th>Main menu</th>
  </tr>
  <tr>
    <td><img src="preview/Discord_heatwave.png" width="335" alt="Heat wave condition"></td>
    <td><img src="preview/Discord_mainmenu.png" width="335" alt="Browsing mods and settings from the main menu"></td>
  </tr>
</table>

</details>

<details>
<summary><b>Settings screen</b></summary>
<br>

<p align="center"><img src="preview/Rimworld_settings.gif" width="720" alt="RimCord settings in RimWorld, with the live preview card at the top"></p>

</details>

## Features

### Your text, or a preset

Pick one of eight presets or write your own lines from 59 placeholders. Paused, main menu and each event type get their own templates, and the preview card at the top of the settings shows the result without sending anything to Discord.

<details>
<summary>Presets</summary>

| Preset | Shows |
|---|---|
| Classic | The RimCord 1.x layout: colony, date, biome, colonist count |
| Minimal | Current activity and date |
| Detailed | Colony, date, season, temperature, wealth, storyteller |
| Immersive | What the colony is doing, in game terms |
| Story | Days survived and the latest event |
| Statistics | Colonists, prisoners, animals, wealth, mood |
| Privacy | No names or numbers, only the kind of thing happening |
| Custom | Your own templates |

</details>

<details>
<summary>Template syntax</summary>

```text
{colony} · {date}
{activity|colonists_label}[ · {hostiles_label}]
```

`{a|b}` uses the first placeholder that has a value. A `[ ... ]` group disappears when any placeholder inside it is empty, so the hostile count above only shows up during a fight.

</details>

### Activities and events

RimCord reads trading, caravans, the world map, defending, attacking a settlement, launching and founding a new settlement straight from the game. It also guesses work from what most colonists are doing: construction, research, farming, surgery and so on.

Events wait in a queue ordered by priority: raids, emergencies, deaths, mental breaks, arrivals, quests and conditions. Emergencies cover fire, starvation, cold, heat, disease, serious injuries, infestations, manhunters, containment breaches, prison breaks and power shortages. Repeats are merged into one entry.

### DLCs

Royal titles and psycasts, ideoligions and rituals, xenotypes, gene work and mechanitors, the monolith and contained entities, gravships and orbit. Each integration only runs when its DLC is active, and each one has its own switch.

### Privacy

You can hide colony and pawn names, numbers, biome, storyteller, mod count and more. *Quick privacy* and *Generic only* cover the usual cases. The rules apply to custom templates, image tooltips, buttons, party size and timers too, so a template cannot leak something you have hidden.

### Other settings

- Population counts the map you are viewing, your settlement or your whole faction, and shows as Discord party size, text, both or nothing.
- The elapsed timer can start at launch, when the colony loaded, or at the current activity or event. There is also an active-play mode that leaves out time spent paused.
- Diagnostics shows the connection state, the last error, the exact payload sent and how long each part took, and copies all of it for a bug report.
- Works on Windows, Linux, Steam Deck and macOS through Discord's local IPC.[^platforms] No accounts, tokens or online services.

## Installation

1. Subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3599106147).
2. Enable [Harmony](https://steamcommunity.com/workshop/filedetails/?id=2009463077) and RimCord in RimWorld 1.6 or 1.7.
3. Start the Discord desktop app.
4. Start or load a colony.

Settings are under **Options → Mod settings → RimCord**.

> [!IMPORTANT]
> Rich Presence needs the Discord desktop app or a compatible client such as arRPC or Vesktop. Discord in a browser cannot receive it.

> [!NOTE]
> RimCord only reads the game and writes nothing to your save, so you can add or remove it in the middle of a playthrough.

> [!TIP]
> Updating from RimCord 1.x converts your old settings to the Classic preset on first start, so your status looks the same until you change it.

## For mod authors

RimCord has a public API (version 1.0). Your mod can publish events, offer an activity and register placeholders such as `{your.mod:value}`. All of it passes through RimCord's queue, the player's privacy settings and Discord's rate limit, and the player can switch your integration, or any part of it, off under **Integrations**.

```mermaid
flowchart LR
    A[Your mod] -->|events, activity, placeholders| B[RimCord API]
    B --> C[Priority queue]
    C --> D[Privacy rules]
    D --> E[Rate limit]
    E --> F[Discord]
```

Your mod does not have to depend on RimCord. Copy [`RimCordBridge.cs`](docs/examples/RimCordBridge.cs) into your project and every call becomes a no-op when RimCord is missing:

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

The [integration guide](docs/IntegrationGuide.md) covers the rest, including the direct API for mods that require RimCord.

## Languages

English, German, Spanish, French, Italian, Polish, Portuguese, Russian, Chinese (Simplified), Japanese and Korean.

> [!NOTE]
> Every language except English is machine-assisted. If something reads wrong, open an issue or a pull request.

## License

MIT

<div align="center">
<br>

**[Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3599106147)** · **[Report an issue](https://github.com/yvrie/RimCord/issues)**

</div>

[^platforms]: Linux, Steam Deck and macOS have not been tested on real setups yet.
