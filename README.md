# Kingdom Hearts Party Edition

Kingdom Hearts Party Edition is a Dalamud plugin for Final Fantasy XIV. It pairs a Kingdom Hearts II–style player HUD with clickable party portraits and an optional command menu.

The party display follows the in-game party list. Each of the seven rings shows one member’s health, and clicking a ring or portrait targets that member. Light and full parties have separate layouts.

The command menu follows actions as they happen in FFXIV. It shows the selected ability, cast progress and available reactions. Its 31 designs can follow the current area or stay on a fixed theme.

## Installation

[Latest release](https://github.com/Aqua-Forsberg/KHparty-plugin/releases/latest) · [Building from source](#building-from-source)

Dalamud lists **Custom Plugin Repositories** under `/xlsettings` → **Experimental**. Party Edition uses the following repository URL.

```text
https://raw.githubusercontent.com/Aqua-Forsberg/KHparty-plugin/main/repo.json
```

With the repository enabled, the plugin appears in `/xlplugins` as **Kingdom Hearts Party Edition**.

## HUD controls

| Command | Function |
| --- | --- |
| `/khpartyconfig` | Opens HUD settings, layouts and previews. |
| `/khparty` | Toggles the Party Edition HUD. |

The command menu is off by default. Its visibility setting is under **Commands → Show command menu**.

## Command menu

The main page shows Attack, Magic, Items and Drive. Summon and Limit switch to the alternate page, which also shows Party when grouped. Attack and Reaction Commands keep the current page selected.

Submenus display up to six rows before scrolling. Items stay in the order of their first successful use during the session.

The **Worlds** tab supports automatic [area rules](KingdomHeartsPlugin/CommandAssets/Areas/README.txt) and fixed designs. **Power colours** turns yellow to orange in open-world fights and red to purple in duties during supported job modes.

## Building from source

The [solution](KingdomHeartsPlugin.sln) targets Windows x64 and requires the .NET 10 SDK and Dalamud API 15 development files. The default Dalamud library directory is `%APPDATA%\XIVLauncher\addon\Hooks\dev`.

```powershell
dotnet build KingdomHeartsPlugin.sln -c Release -p:Platform=x64
```

## Credits

Party Edition is an independent fork of [KingdomHeartsPlugin by Gotest / Arrenton](https://github.com/Arrenton/KingdomHeartsPlugin/tree/72c5ae9fddeb4c2657584e556222df49e0736576). It uses the plugin ID `KingdomHeartsPartyPlugin` and stores its settings separately.
