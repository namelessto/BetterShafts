# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Commands

Build (also auto-deploys the mod DLL to the SMAPI `Mods` folder and packages a release zip in `bin/Debug/net6.0/`, via `Pathoschild.Stardew.ModBuildConfig`):

```
dotnet build -c Debug
```

The build package's game-folder detection is automatic (via the SMAPI-installed game's registry/config); no manual `$(GamePath)` setup is normally required.

There is no test project, no lint config, and no CI in this repo — `dotnet build` succeeding is the only automated check. Verify behavior changes by launching the game through SMAPI and testing in-game (see the `run` skill if available).

## Architecture

Better Shafts is a SMAPI mod (`BetterShafts.dll`, manifest UniqueID `NamelessTo.BetterShafts`) that brings Skull Cavern's collapsing-shaft mechanic to the regular mines, and makes shaft behavior (spawn chance, floor range, skip distance, fall damage) independently configurable for Regular Mines vs. Skull Cavern. It works by fully replacing four `StardewValley.Locations.MineShaft` methods with Harmony prefixes in `Patches/` (`return false` to skip the original in each case), because getting Regular Mines shafts to spawn *and* render *and* respond to interaction each turned out to need more than a `ref`-parameter tweak — see the per-patch rationale below.

### Vanilla mechanic being patched (`StardewValley.Locations.MineShaft`)

- `createLadderDown(x, y, forceShaft)` decides whether a broken-stone "ladder down" opportunity becomes a shaft (tile index 174) or a normal ladder (tile index 173). Vanilla only rolls a shaft chance when `getMineArea() == 121` (Skull Cavern): `forceShaft || (getMineArea() == 121 && !mustKillAllMonstersToAdvance() && mineRandom.NextDouble() < 0.2)`. Setting the private `createLadderDownEvent` dictionary fires `doCreateLadderDown` automatically via `OnValueAdded`.
- `doCreateLadderDown(point, shaft)` draws the resulting tile: for a shaft, index 174 from `map.TileSheets[0]` (the current floor's own tileset).
- `checkAction(tileLocation, who)` is called when the player interacts with a tile; vanilla has a `switch` on the tile index that, for 174, shows the "Jump down the shaft?" question dialogue.
- `enterMineShaft()` runs when the player jumps down a shaft tile: picks `levelsDown = random.Next(3, 9)`, doubles it ~10% of the time, clamps so it doesn't overshoot floor 220, applies `player.health -= levelsDown * 3` (min 1 HP), then fades to black and calls the private `afterFall()` which does `Game1.enterMine(mineLevel + lastLevelsDownFallen)`.

### `Patches/ShaftSpawnPatch.cs`

Full prefix replacement (`return false` skips the original) of `createLadderDown`, not just a `ref forceShaft` override. Vanilla's own condition (`forceShaft || (area==121 && ... && mineRandom.NextDouble() < 0.2)`) uses `||`, so a ref-parameter prefix that only sets `forceShaft = true` on a *successful* roll would still let the original's own hardcoded-0.2 roll fire independently whenever our roll fails in Skull Cavern — silently combining two rolls into a higher effective chance than `Config.SkullCavern.SpawnChance` says. Taking over the whole method avoids that: it picks `Config.RegularMines` or `Config.SkullCavern` by `getMineArea() == 121`, does exactly one roll, and writes the result directly into the private `createLadderDownEvent` NetPointDictionary (`AccessTools.Field` to get the field, then a normal indexer set — the dictionary type itself is public, only the field is private). Setting that dictionary entry fires `doCreateLadderDown` automatically via `OnValueAdded`, so the map tile still updates exactly like vanilla.

### `Patches/DoCreateLadderDownPatch.cs`

Full prefix replacement of `doCreateLadderDown`. Vanilla always draws shaft tiles (index 174) from `base.map.TileSheets[0]`, the current floor's own tileset — but outside Skull Cavern that tileset is `mine.png`/`mine_frost(_dark).png`/`mine_lava(_dark).png`, none of which have shaft art at index 174 (only `mine_desert.png` does). So a Regular Mines shaft was being written correctly but rendering as nothing. Fix: outside Skull Cavern, draw from a small custom tilesheet (`assets/shaft.png` — mostly transparent, shaft graphic at index 174, registered on the map at runtime via `GetOrAddShaftTileSheet`) while still writing to tile index 174, so `checkAction`'s index-based switch still recognizes it. Skull Cavern is untouched. Also replicates the `ladderHasSpawned`/`TemporaryPassableTiles` side effects from vanilla.

### `Patches/CheckActionShaftPatch.cs`

Full prefix replacement of `checkAction`, scoped to Regular Mines shaft tiles only (`getMineArea() != 121` and tile index == 174; otherwise falls through to vanilla via `return true`). Diagnostic logging (see `CheckActionDiagnosticPatch.cs`) confirmed `checkAction` was being called with the correct tile index and no exception, yet vanilla's own switch never reached its case-174 body for a Regular Mines shaft — root cause not fully identified, but rather than keep chasing it, this patch replicates vanilla's case-174 body verbatim (builds the Jump/Do-nothing `Response[]` and calls `createQuestionDialogue(..., "Shaft")`) and takes over entirely for this tile.

### Diagnostic-only patches (safe to delete once fully root-caused)

`Patches/CheckActionDiagnosticPatch.cs` (two patches: logs every `MineShaft.checkAction` call/result/exception, and every `GameLocation.createQuestionDialogue(string, Response[], string)` call) and `ModEntry.LogCheckActionPatches()` (dumps all Harmony patches — from any mod — currently applied to `MineShaft.checkAction` on `GameLaunched`) were added to debug why vanilla's `checkAction` wasn't reaching its case-174 body. They don't change behavior and are explicitly marked in-code as removable once the interaction bug is fully understood; `CheckActionShaftPatch.cs` above is the actual fix that shipped from that investigation.

### `Patches/EnterMineShaftPatch.cs`

Full prefix replacement (`return false` skips the original) of `enterMineShaft()`, since the vanilla skip-distance/fall-damage constants are IL literals with no field to redirect via a simple prefix. Picks `Config.RegularMines` or `Config.SkullCavern` by `getMineArea() == 121` and uses that side's `MinSkip`/`MaxSkip`/`DoubleSkipChance`/`FallDamageMultiplier`; the overshoot clamp (vanilla hardcodes floor 220) now uses that side's `MaxFloor` instead, so a Regular Mines shaft can't accidentally drop the player past floor 120 into Skull Cavern. Every other vanilla side effect is ported over deliberately, not just the RNG part — sounds, the fade-to-black + `afterFall()` callback (obtained via `AccessTools.Method` + `Delegate.CreateDelegate` since it's private), `isFallingDownShaft`, and the Desert Festival calico-egg scoring block — so this patch doesn't silently regress unrelated vanilla behavior. `lastLevelsDownFallen` and the static `deepestLevelOnCurrentDesertFestivalRun` are private fields, set/read via `AccessTools.Field`.

**If a patch starts throwing on a game update**: the `AccessTools.Field`/`AccessTools.Method` calls are `static readonly` and resolved once at class load, but `AccessTools` returns `null` on a miss rather than throwing — a failure will only surface as a `NullReferenceException` the first time a shaft is actually rolled/entered/rendered/interacted with, not at mod load. If that happens, one of `createLadderDownEvent`, `lastLevelsDownFallen`, `deepestLevelOnCurrentDesertFestivalRun`, or `afterFall` was likely renamed in a game update — re-diff against the current decompiled `MineShaft.cs` before assuming anything else. (Verified present with matching names/signatures against the installed `Stardew Valley.dll` as of 2026-08-24 — reflect on the type directly, e.g. via a throwaway PowerShell `[Reflection.Assembly]::LoadFrom(...)` snippet, to re-check after a game update.)

### Config (`ModConfig.cs`)

`ModConfig` holds two `ShaftSettings` instances, `RegularMines` and `SkullCavern`, each with the full set of seven fields: `MinFloor`/`MaxFloor` (spawn range, and — for Regular Mines — the landing-floor clamp), `SpawnChance`, `MinSkip`/`MaxSkip` (floors dropped), `DoubleSkipChance` (long-fall roll), `FallDamageMultiplier`. Both default to vanilla's Skull Cavern values (0.2 / 3–8 / 0.1 / 3), just with a different default floor range per side. `ModEntry.AddShaftSection` builds one GMCM section per `ShaftSettings`, called once per area — its `getValue`/`setValue` closures go through a `Func<ShaftSettings> getSettings` (e.g. `() => Config.RegularMines`) rather than capturing a `ShaftSettings` instance directly, so GMCM's "reset" (which swaps `Config` for a new `ModConfig`) is picked up immediately instead of the menu continuing to edit the discarded instance. No `ConfigVersion`/migration scaffolding yet — add one (see SmithYourself's `ModEntry.cs` for the pattern) if a future update needs to backfill new fields into existing players' saved configs.

`IGMCMApi.cs` is a local trimmed copy of the real GenericModConfigMenu API surface (not a package reference) — extend it if a new option type is needed (e.g. `AddTextOption`, dropdowns). It currently declares both the `int` and `float` overloads of `AddNumberOption` since this mod's config mixes floor counts (int) with chances/multipliers (float).

### Conventions

- **Config-driven, no magic numbers in gameplay logic**: every player-facing behavior/value should be a `ModConfig` field exposed via GMCM, not a hardcoded constant — matches the convention in this repo's other mods (SmithYourself, StackBuffs).
- **i18n-only strings**: no hardcoded player-facing text; all copy goes through `i18n/default.json`.
- **External mod dependency is optional**: GMCM is guarded with `Helper.ModRegistry.GetApi<IGMCMApi>(...)` null check in `ModEntry`; the mod fully functions (with default config values) without GMCM installed.
