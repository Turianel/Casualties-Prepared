# Changelog

Release notes for both builds. `release/release.py <version>` uses the `## <version>` section
as the GitHub release notes and the Nexus Mods changelog.

## 1.4.0

- Purchase icon: while a purchase is available and the menu is closed, a pulsing icon with the menu key sits in a screen corner. It turns red when time or distance runs out. Can be turned off or moved in the settings.
- Multiplayer: losing connection no longer burns your loadout. The timer stops until you are back, and your selection is kept.
- Every N layers now counts real layers: it works in Endless after the first loop, and a drill pod that skips the purchase layer still gives the purchase.
- Daily Seeds: seeded runs use the leaderboard's loadout rules (budget, prices, items) and lock the settings. Cosmetic settings stay yours.
- The Thunderstore version has no in-game updater: your mod manager updates it.
- Fix: the menu key sometimes stopped opening the menu after closing it from the search field.
- Fix: the status line in the menu stretched when the distance warning appeared.

## 1.3.1

- Fix: updating from the game did not install when CasPrepared.dll sits directly in BepInEx/plugins (without its own folder). Such installs need this version installed by hand once.
- Download files now have a fixed name, so the direct download links always point to the newest version.

## 1.3.0

- Teleport delivery: the Corporation answers your request with a voice line, then teleports the crate in with sound, lightning, distortion and a flash. Can be turned off in the settings.
- In multiplayer the voice line is shown only to the player who called the crate.
- The crate's screen and light take the owner's player colour, so everyone sees whose crate it is.
- Starter Kits compatibility is tested and working (Starter Kits 1.2.0 or newer).

## 1.2.0

- Settings tab in the game's settings menu.
- Item list editor in the loadout window (host with sv_cheats, sandbox, or a single-player run with cheats): hide and show items, change prices, add items traders don't sell. Lists can be exported and imported.
- Random item condition (optional): durability, wetness, ammo and liquid levels.
- (Requested Feature) QoL Unknown Quickstart support: a random crate within the budget appears under your feet.
- (Requested Feature) Resupply every N layers (optional), with its own budget.
- Updates from inside the game.
- Slightly larger windows for translations and readability.
- Russian and Simplified Chinese translations.
- Starter Kits 1.2.0+ compatibility: choose which mod gives the starting items.
- Multiplayer: everyone needs 1.2.
- Fix: the mod no longer depends on BepInEx's HideManagerGameObject setting.

## 1.1.0

- Presets: save loadouts under your own names and load them in one click. The presets panel opens from the loadout window and shows each preset's cost at the current prices.
- Item rules for the host: custom prices, hidden items and extra items (`casprep setprice / resetprice / ban / unban / additem / removeitem / items`). Players get the rules from the host automatically.
- One console command: `casprep <command> [value]`, with hints and Tab completion for commands, items and players. The old `casprep_*` commands are gone.
- Long names scroll while hovered. Selected amounts and prices line up in columns.
- Price multiplier first in the status strip. "Stay near your spawn" appears past half of the allowed range, with an alert when the menu is closed.
- Multiplayer 1.1 is not compatible with 1.0: everyone needs the same version.

## 1.0.2

- Achievements are no longer disabled.
