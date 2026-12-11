<div align="center">
<img width="256" height="256" alt="Expie box" src="https://github.com/user-attachments/assets/ceaed8ab-9aaa-48d8-902c-4b7450657f84" />
</div>

# CasPrepared

[Nexus Mods](https://www.nexusmods.com/scavprototype/mods/1020) · [Thunderstore](https://thunderstore.io/c/casualties-unknown/p/Turianel_mod_team/CasualtiesPrepared/) · [Thunderstore (Standalone)](https://thunderstore.io/c/casualties-unknown/p/Turianel_mod_team/CasualtiesPreparedStandalone/)

Addon for **CU** multiplayer mod (**Casualties: Together**). After spawning, each player gets a loadout menu once per campaign. They pick items within a budget, and game delivers them in a temporary supply crate.

## Features

- **Loadout menu.** Searchable item catalog with categories, a selection list, the budget and the loadout cost. The Spawn button is blocked when the cost exceeds the budget.
- **Prices.** Each item costs its trader price times a host-adjustable multiplier (default 1.0).
- **Host-authoritative.** Every purchase is a request to the host over Casualties: Together. The host validates it and spawns the items at the player's position.
- **Supply crate.** Items arrive in a temporary crate that cannot be carried or worn. It decays after 5 minutes by default, and its contents drop on the floor.
- **Once per campaign.** The host records players by SteamID, and the records are saved with the campaign.
- **Spawn window.** The menu closes after a time limit (can be turned off) or when the player moves too far from the spawn point.
- **Achievements stay enabled.** The mod does not touch achievements (since 1.0.2). Cheat commands stay locked by `sv_cheats` as usual.
- **Server settings toggle.** A checkbox in Together's Server settings turns the mod on or off.
- **Presets.** Save loadouts under your own names (up to 32 characters) and load them in one click. The presets panel opens from the loadout window and shows each preset's cost at the current host's prices.
- **Item rules.** The host can set custom prices, hide items and add items that traders do not sell. Clients get the rules from the host automatically.
- **Item list editor.** The EDIT button in the loadout window (host with `sv_cheats` on, or the sandbox): hide and show items with the eye (hidden items stay in the editor, greyed out), set prices, add items traders do not sell, hide everything to build a list from scratch. Import / export saves each list as its own file in `BepInEx/config/CasPrepared/ItemLists`.
- **Settings menu.** Every setting has a row in the game's settings menu, on the CasPrepared tab. The console and the config file still work and stay in sync with it.
- **Random item condition** (off by default). Items arrive worn, sometimes wet, with magazines, guns and bottles partly filled. Ranges are set in percent.
- **Quickstart support.** A run that starts deeper than the first layer (QoL Unknown's Quickstart) skips the menu: every player gets a crate of random items worth the budget at their feet, in random condition by default. QoL's own kit stays.
- **Every N layers** (off by default). The menu opens again every N layers (default 3) with its own budget. Layers are counted through Endless loops, and a drill pod that skips the purchase layer still gives the purchase. A notice appears right after spawning on such a layer.
- **Teleport delivery.** The Corporation answers the request with a voice line at the drop point (only the caller sees it), then the crate is teleported in with sound, lightning, distortion and a flash. In multiplayer the crate's screen and light take the owner's player colour. Can be turned off in the settings.
- **Purchase icon.** While a purchase is available and the menu is closed, a pulsing icon with the menu key sits in a screen corner. It turns red when time or distance runs out.
- **Reconnects.** A player who loses connection keeps their purchase: the timer stops until they are back in the world.
- **Daily Seeds.** In seeded runs the leaderboard sets the loadout rules (budget, prices, items) and the settings are locked. Cosmetic settings stay the player's own.
- **Updates from the game** (GitHub and Nexus downloads only). CasPrepared checks GitHub for a new release and shows a notice in the main menu. UPDATE downloads it, and it is installed on the next start. The Thunderstore version has no updater and no network access: the mod manager updates it.

- **Same version everywhere.** The host and every player need the same CasPrepared version (1.2 does not work with 1.1). A player with another version sees the host as having no mod.

## Download

- Multiplayer build: [CasPrepared.zip](https://github.com/Turianel/Casualties-Prepared/releases/latest/download/CasPrepared.zip)
- Standalone (single-player) build: [CasPreparedStandalone.zip](https://github.com/Turianel/Casualties-Prepared/releases/latest/download/CasPreparedStandalone.zip)

Both links always point to the newest release. Unpack the folder into `BepInEx/plugins`, or install from [Thunderstore](https://thunderstore.io/) or Nexus Mods with a mod manager.

## Requirements

- [BepInEx](https://github.com/bepinex/bepinex)
- [CUCoreLib](https://github.com/jimmyking9999999/CUCoreLib)
- [Casualties: Together](https://github.com/creaturefeaturelarry/casualties-together)

## Console commands

All commands go through one console command: `casprep <command> [value]`. The console shows hints for the typed command, and Tab completes command names and item ids. `casprep help` lists everything.

Every setting below also has a row in the game's settings menu (CasPrepared tab). Settings can always be changed in the main menu. During a running campaign they are locked for the host unless `sv_cheats` is on.

| Command | Description |
|---|---|
| `casprep menu` | Open or close the loadout menu (default key F6) |
| `casprep enable [on/off]` | Turn the mod on or off for sessions you host |
| `casprep budget [n]` | Loadout budget per player (default 100) |
| `casprep mult [x]` | Price multiplier (default 1.0) |
| `casprep window [sec/off]` | Seconds the menu stays available after spawn; `0` or `off` removes the limit (default 300) |
| `casprep radius [tiles]` | Maximum distance from spawn before the menu closes (default 100) |
| `casprep cratetime [sec]` | Supply crate lifetime (default 300) |
| `casprep status` | Show settings and list players with their loadout state |
| `casprep reset [player/all]` | Let a player pick a loadout again |
| `casprep cheats` | Show whether cheat rules allow `casprep giveloadout` |
| `casprep giveloadout [player]` | Open the menu again; needs `sv_cheats` (and `AllowClientCheatCommands` for clients) |
| `casprep fx [first/repeat]` | Preview the teleport delivery in front of you (no crate); needs cheats |
| `casprep update [check/install]` | Look for a new release on GitHub, or download and install it (finishes on the next start) |

### Item rules

| Command | Description |
|---|---|
| `casprep setprice [item] [price]` | Custom base price per unit, before the multiplier |
| `casprep resetprice [item/all]` | Back to the trader price |
| `casprep ban [item/all]` | Hide an item; `all` hides every trader item to build a list from scratch |
| `casprep unban [item/all]` | Show a hidden item again; `all` shows every item |
| `casprep additem [item] [price]` | Add an item that traders do not sell; the price is optional when the item has a trader price |
| `casprep removeitem [item]` | Remove an added item |
| `casprep items` | List custom prices, hidden and added items |
| `casprep provider [casprepared/starterkits]` | With Starter Kits installed: which mod gives the starting items |
| `casprep skphysical [on/off]` | With Starter Kits installed: let it apply traits and body while CasPrepared gives the items |

Random condition, Quickstart and every-N-layers settings are in the settings menu and the config file only. The same settings are stored in `BepInEx/config/com.casprepared.loadout.cfg`, item rules in `BepInEx/config/com.casprepared.loadout.items.json`, exported item lists in `BepInEx/config/CasPrepared/ItemLists`. Presets are stored per player in `BepInEx/config/CasPrepared.presets.json` (shared by both builds).

## Starter Kits compatibility

[Starter Kits](https://www.nexusmods.com/scavprototype/mods/1081) by McShootUrFace gives a kit on the character select screen, with traits, body and skills. The two mods work together instead of excluding each other:

- **Single player:** the player picks who gives the items (CasPrepared, Starter Kits, or nobody). With CasPrepared items, Starter Kits can still apply traits, ailments, amputations, prostheses, vitals and skills.
- **Multiplayer:** each mod works only when the host has it. With both on the host, the host's rule decides (rows in Together's Server settings, or `casprep provider` / `casprep skphysical`).
- Needs Starter Kits 1.2.0 or newer. An older Starter Kits steps aside on its own, and the choice is not offered.
- Other mods can read the decision from `CasPrepared.Interop.LoadoutInterop` (`ItemProvider`, `AllowStarterKitsPhysical`).

## Standalone (single-player) version

`CasPreparedStandalone` is a separate build for single-player runs. It needs only BepInEx and CUCoreLib, not Casualties: Together.

- Same menu, catalog, budget, prices and supply crate.
- One loadout per run, saved with the run.
- No time limit: the menu closes only when you move too far from the spawn point or die.
- Switch on the character select screen: on/off, or with Starter Kits installed, who gives the items. Achievements stay enabled.
- Presets, item rules, the settings menu, random condition, Quickstart, every N layers and updates work the same way. The item list editor opens in the sandbox, or in a run after using cheats. Settings and console item rules can be changed only outside a run. `casprep window`, `casprep reset`, `casprep cheats` and `casprep giveloadout` don't exist in this build.
- Install either the multiplayer or the standalone build, not both. With both installed, the standalone build doesn't load.
- If Together is installed too, the standalone build stays idle during multiplayer sessions.

Settings are stored in `BepInEx/config/com.casprepared.standalone.cfg`, item rules in `BepInEx/config/com.casprepared.standalone.items.json`.

## Building

1. Install the game with BepInEx 5, CUCoreLib and Casualties: Together.
2. Set `ManualBaseGamePath` in `vars.targets` to your game folder.
3. Run `dotnet build CasPrepared`. The DLL is copied to `BepInEx/plugins/CasPrepared`.
4. Standalone: run `dotnet build CasPrepared.Standalone`. Add `-p:DeployStandalone=true` to copy the DLL to `BepInEx/plugins/CasPreparedStandalone` (remove the multiplayer build first).

## Releasing

1. Bump the version in `Plugin.cs` and the `.csproj` of both builds, add a `## <version>` section to `CHANGELOG.md`, commit and push.
2. Run `python release/release.py <version>` (add `--only multiplayer` or `--only standalone` for one build, `--dry-run` to only build and package).
3. The script builds both projects, packages the zips into `release/out/<version>/` and creates the GitHub releases `v<version>` and `S-<version>`. The zips have fixed names (`CasPrepared.zip`, `CasPreparedStandalone.zip`), so the download links above stay valid; the `v` release also carries `CasPreparedStandalone.zip`, and every release keeps a copy named `<Assembly>-<version>.zip` for the in-game updater of 1.2.0 - 1.3.0.
4. `.github/workflows/publish.yml` then uploads each release to Nexus Mods (secret `NEXUS`). Thunderstore reviews every version by hand, so it is uploaded only on request: Actions > Publish > Run workflow with the tag and targets = thunderstore (secret `THUNDERSTORE`).

## License
MIT, see [LICENSE](LICENSE).

Teleport sound: "Strange Teleport Sound" by GaryQ ([freesound.org/s/135435](https://freesound.org/s/135435/), CC0).

## Additional info from author

This mod was created using AI, and I will never hide that fact. I have the utmost respect for old-school modders and programmers who don’t use AI; I simply lack those specific skills and that particular mindset—but I do have ideas that I want to bring to life.
If anyone likes the mod and wants to rewrite it by hand, I have no objection—in fact, I’d be happy if they did.
