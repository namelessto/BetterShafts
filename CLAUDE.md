# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Commands

Build (also auto-deploys the mod DLL to the SMAPI `Mods` folder and packages a release zip in `bin/Debug/net6.0/`, via `Pathoschild.Stardew.ModBuildConfig`):

```
dotnet build -c Debug
```

The build package's game-folder detection is automatic (via the SMAPI-installed game's registry/config); no manual `$(GamePath)` setup is normally required.

Release zip: `dotnet build -c Release` → `bin/Release/net6.0/BetterShafts <version>.zip`. ModBuildConfig bundles every non-code file in the project folder, so any stray file (e.g. an image backup in `assets/`) ships to players — keep the folder clean.

There is no test project, no lint config, and no CI in this repo — `dotnet build` succeeding is the only automated check. Verify behavior changes by launching the game through SMAPI and testing in-game (see the `run` skill if available).

**Logging:** only warnings and errors go to the console. Per-floor/per-jump decision lines (`[RockShaft]`, `[EnterShaft]`, `[ShaftSpawn]` Skull Cavern rolls, `[ShaftTileSheets]` palettes) are `LogLevel.Trace` — in the SMAPI log file only, for bug reports. There is no in-repo debug tooling; the old diagnostic patches and `Dev/MineScreenshot` were removed for release.

## Architecture

Better Shafts is a SMAPI mod (`BetterShafts.dll`, manifest UniqueID `NamelessTo.BetterShafts`) that brings Skull Cavern's collapsing-shaft mechanic to the regular mines, and makes shaft behavior (spawn chance, skip distance, fall damage, checkpoints) independently configurable per biome (Rocky/Frost/Lava/Skull Cavern) and per danger state (Normal vs. the "Danger In The Mines" Qi board perk). It works by fully replacing four `StardewValley.Locations.MineShaft` methods with Harmony prefixes in `Patches/` (`return false` to skip the original in each case), because getting Regular Mines shafts to spawn *and* render *and* respond to interaction each turned out to need more than a `ref`-parameter tweak — see the per-patch rationale below. **`Config.Enabled`** (the GMCM root page's master switch, default true) is checked first thing in all four Prefixes — when false, every one of them `return true` unconditionally and the mod behaves exactly like vanilla everywhere, Skull Cavern included.

### `ShaftArea.cs` — biome/danger resolution

`ShaftBiome` (`Rocky`/`Frost`/`Lava`/`SkullCavern`) and `ShaftArea` (a `readonly record struct` of `Biome` + `Dangerous`) are the single shared vocabulary all four patches and the config use. `ShaftAreaResolver.Resolve(MineShaft)` maps `getMineArea()` (`0`→Rocky, `40`→Frost, `80`→Lava, `121`→SkullCavern; verified against the decompiled `MineShaft.getMineArea()`) and `GetAdditionalDifficulty() > 0` (the save-wide Danger perk toggle, public on `MineShaft` — distinct from `mustKillAllMonstersToAdvance()`/infested floors, which is unrelated and untouched by any of this) into a `ShaftArea`. **Quarry floors report `77377` at any depth** (even when a level is passed to `getMineArea`), so for them the resolver picks the biome from `mineLevel` using the same 40/80 ranges. `ShaftArea.GetSettings(ModConfig)` and `ShaftArea.ToString()` (`"Rocky"`, `"RockyDangerous"`, ...) are what every patch goes through (config lookup and logging), so biome/danger logic can't drift out of sync between them. Hole *coloring* doesn't use `ShaftArea` at all — it follows the floor's actual tileset (see below).

### `ShaftTileSheets.cs` — hole art colored from the floor's own tileset

Regular Mines shafts render from one 16x16 source image (`assets/shaft.png`), recolored at runtime to match whichever tileset the floor actually loaded. xTile's `Tile`/`TileSheet` have no color field, so the recolor happens on the *texture* before a tilesheet loads it: `ShaftTiles.GetOrAddShaftTileSheet` registers a 1x1 tilesheet whose image is a virtual asset `Mods/{UniqueID}/ShaftTile/{tilesetName}`, and `RegisterAssetRequested` serves it via `AssetRequested`/`LoadFrom` — a fresh `Texture2D` every time, never a cached instance, per SMAPI's `LoadFrom` doc comment.

**The floor's tileset is the key, not the biome.** `TilesetName(mine)` is the file name of `mine.map.TileSheets[0].ImageSource` — vanilla writes the full asset name there whenever it swaps tilesets (`MineShaft.cs` `mapImageSource.fieldChangeEvent`: `Map.TileSheets[0].ImageSource = newValue`), e.g. `Maps\Mines\mine_frost_dark_dangerous`; plain Rocky floors keep the `.tmx`'s relative `mine`, so `RememberTilesetAsset` resolves a slash-less name under `Maps/Mines/`. Keying by tileset covers every variant automatically: 14 vanilla floor tilesets are in play (Rocky/Frost/Lava × normal/dangerous; `_dark` for Frost 70-79 and Lava 110-119; `_dark_dangerous` for floors whose `level % 40 >= 30` with Danger on; `mine_quarryshaft`/`mine_slime(_dangerous)` sub-areas, which replace the whole tileset regardless of biome), plus any recolor mod that edits them. A dangerous tileset that doesn't exist falls back in vanilla (`loadLevel` tries `_dark_dangerous` → `_dangerous` → `_dark` → base), so e.g. a Dangerous quarry floor really is plain `mine_quarryshaft`.

**Colors come from the tileset's own hole, with the ladder masked out.** Every mine tileset has the ladder-down tile at index 173: a ladder standing in a hole drawn in that tileset's palette. `SampleHolePalette` drops the ladder's pixels (rails: columns 2,3,12,13 down to row 12; rungs: rows 3,4,8,9 across columns 1-14 — identical in all 14 vanilla tilesets, checked on a zoomed pixel grid) and takes luminance percentiles (3%/50%/97%) of the rest as dark/mid/light. `MapOntoPalette` then maps `assets/shaft.png`'s own brightness (max channel, normalized across its opaque range) onto that 3-stop gradient; alpha is untouched. Sampling the *ladder* instead of just the hole was tried first and picked up rail/rung wood and metal as the rim color. A tileset with no usable tile 173 (fewer than 32 opaque hole pixels, or too small) logs a warning and draws the shaft uncolored.

`PaletteOverrides` is the one exception: `mine_frost_dark_dangerous` reuses `mine_frost_dark`'s saturated-blue hole art almost unchanged (26 of 256 pixels differ) on a fully redrawn pale ice-brick floor, so its sampled hole clashes (vanilla's own ladder there clashes the same way). Its palette was picked from rendered candidates against that floor.

This replaced a fixed-tint-per-biome approach (a `Tints` dictionary + gamma curve) that went through five rounds of retuning without matching: one tint scaled by brightness can't reproduce a near-black pit with a white rim (Frost), and it silently missed the `_dark`/`_dark_dangerous` tilesets entirely.

**Trap — premultiplied alpha: transparent pixels must stay black.** The game draws with `BlendState.AlphaBlend` (`Game1.cs`), which in MonoGame is premultiplied: on-screen = sprite.rgb + floor × (1 − sprite.a). A pixel with alpha 0 but non-zero RGB is therefore *added* onto the floor instead of being invisible. `assets/shaft.png` has 27 fully transparent corner-cutout pixels; recoloring them along with the rest showed up in-game as colored square corners around the hole (real bug, 2026-09-26). `MapOntoPalette` writes `Color.Transparent` for every alpha-0 pixel — keep it that way for any new recolor code. System.Drawing previews use straight alpha and can't show this class of problem at all; judge visuals from the real game.

**`assets/shaft.png` is extracted from vanilla, not hand-drawn**: tile index 174 from `Content/Maps/Mines/mine_desert.png` (the graphic Skull Cavern itself draws shafts from) — 16 columns, so index 174 is column `174 % 16 = 14`, row `174 / 16 = 10` (integer division — PowerShell's `[int]` cast *rounds*, so `[int](174/16)` gives 11 and grabs the wrong tile; use `[Math]::Floor`), i.e. pixel offset (224, 160). `IsShaftTileSheetId` is a prefix check (`z_BetterShafts.ShaftTile.*`) used by `CheckActionShaftPatch` to recognize any of these per-tileset tilesheets by identity, since they all draw at index 0.

**Preview tooling (not in the repo)**: tuning was done with throwaway PowerShell `System.Drawing` scripts that parse a real map layout (`Content (unpacked)/Maps/Mines/5.tmx`, whose `Back` layer uses the same tile indices in every mine tileset), draw a crop with a given tileset, paste the colored hole in the middle, and put all variants into one grid image. Rendering a full layout and viewing it at gameplay scale caught problems an isolated tile composite hid; neither replaces an in-game check.

### Vanilla mechanic being patched (`StardewValley.Locations.MineShaft`)

- `createLadderDown(x, y, forceShaft)` decides whether a broken-stone "ladder down" opportunity becomes a shaft (tile index 174) or a normal ladder (tile index 173). Vanilla only rolls a shaft chance when `getMineArea() == 121` (Skull Cavern): `forceShaft || (getMineArea() == 121 && !mustKillAllMonstersToAdvance() && mineRandom.NextDouble() < 0.2)`. Setting the private `createLadderDownEvent` dictionary fires `doCreateLadderDown` automatically via `OnValueAdded`.
- `doCreateLadderDown(point, shaft)` draws the resulting tile: for a shaft, index 174 from `map.TileSheets[0]` (the current floor's own tileset).
- `checkAction(tileLocation, who)` is called when the player interacts with a tile; vanilla has a `switch` on the tile index that, for 174, shows the "Jump down the shaft?" question dialogue.
- `enterMineShaft()` runs when the player jumps down a shaft tile: picks `levelsDown = random.Next(3, 9)`, doubles it ~10% of the time, clamps so it doesn't overshoot floor 220, applies `player.health -= levelsDown * 3` (min 1 HP), then fades to black and calls the private `afterFall()` which does `Game1.enterMine(mineLevel + lastLevelsDownFallen)`.

### `Patches/ShaftSpawnPatch.cs`

Full prefix replacement (`return false` skips the original) of `createLadderDown`, not just a `ref forceShaft` override. Vanilla's own condition (`forceShaft || (area==121 && ... && mineRandom.NextDouble() < 0.2)`) uses `||`, so a ref-parameter prefix that only sets `forceShaft = true` on a *successful* roll would still let the original's own hardcoded-0.2 roll fire independently whenever our roll fails in Skull Cavern — silently combining two rolls into a higher effective chance than the resolved area's `SpawnChance` says. Taking over the whole method avoids that: it writes the result directly into the private `createLadderDownEvent` NetPointDictionary (`AccessTools.Field` to get the field, then a normal indexer set — the dictionary type itself is public, only the field is private), which fires `doCreateLadderDown` via `OnValueAdded`.

- **Skull Cavern:** rolls `SpawnChance` exactly where vanilla rolled 0.2 — a shaft replaces the ladder, untouched vanilla behavior (infested floors skip the roll, as in vanilla).
- **Every other biome:** always a ladder unless `forceShaft` is true. The floor's one ladder can never be turned into a shaft (explicit user requirement: shafts add to Regular Mines, never replace its ladder). Regular Mines shafts come only from `RockShaftPatch`, which calls `createLadderDown(x, y, forceShaft: true)` itself.

**Never spawn a shaft as a side effect of a ladder being created** (real bug, removed 2026-09-26). An earlier version rolled a "bonus" shaft onto a random open tile every time this method ran. Vanilla calls it both at floor generation *and* when a broken rock wins the ladder roll, so breaking that rock made a shaft pop up somewhere random on the floor instead of from a rock. It also drew from `mineRandom` in the middle of `populateLevel`, shifting vanilla's later generation (ore clumps, miner path).

### `Patches/RockShaftPatch.cs` — where Regular Mines shafts come from

Three classes in one file: `RockShaftPatch` (logic and state), `RockShaftPopulateLevelPatch` (`populateLevel` Postfix) and `RockShaftCheckStonePatch` (`checkStoneForItems` Prefix/Postfix).

Vanilla facts it relies on (decompiled `MineShaft.cs`):

- The ladder is created in exactly two places:
  - `populateLevel`: 95% chance, one random tile, placed only if `isTileClearForMineObjects`.
  - `checkStoneForItems`: runs for every broken "Stone" (rocks and ore/gem nodes, via pickaxe or bombs → `GameLocation.OnStoneDestroyed`).
- `checkStoneForItems` does `stonesLeftOnThisLevel--`, then creates the ladder on the rock's own tile if:
  - `!ladderHasSpawned`, the floor isn't infested and `shouldCreateLadderOnThisLevel()`;
  - and either `stonesLeft == 0` or the rock's roll is under `0.02 + 1/stonesLeft + luck`. The roll is seeded per rock: `CreateDaySaveRandom(x*1000, y, mineLevel)`.
- The rock object is removed *after* that runs.
- Ore clumps are added after the ladder step and aren't counted in `stonesLeftOnThisLevel`.

**Per floor** (`populateLevel` Postfix):

- Host only. Skips Skull Cavern, infested floors, `!shouldCreateLadderOnThisLevel()` (floor 120 — no ladder down) and the `20.tmx` lake floor (`loadedMapNumber == 20`: floors 20, 60, 100). Every skip is logged with its reason.
- **Floor-map facts** (verified in `loadLevel` `:2648-2653`, `populateLevel` `:1356`/`:1667`, and the `.tmx` files): floors divisible by 10 load a fixed map — `10.tmx` (10, 30, 40, 50, 70, 80, 90, 110: small elevator room) or `20.tmx` (20, 60, 100: lake) — with a ladder down drawn into the map and **no random rocks**. Floors divisible by 5 but not 10 (5, 15, 25, …) are **normal rock floors**: vanilla only skips pre-placing a ladder there (`:1654`); rocks still roll the ladder. **Trap:** an earlier version skipped all `% 5 == 0` floors as "rest floors" — copied from vanilla's pre-placed-ladder condition without checking why it's there — so floors 5, 15, 25… could never get a shaft (seen in-game on floor 15, 42 rocks, no shaft). `10.tmx` floors go through the normal process; with no rocks, a missed random tile just means no shaft (only ~30 of its 320 tiles can hold one).
- Rolls `SpawnChance` once with its own `Utility.CreateDaySaveRandom(mineLevel, salt)`. It never touches `mineRandom`, so vanilla generation is unaffected.
- On a hit, open or hidden is decided exactly like vanilla's pre-placed ladder, on every floor whether or not it already has its ladder: try one random tile.
  - Clear (and not a `createLadderDownEvent` key) → the shaft is open right away.
  - Otherwise → a random breakable stone is chosen to hide it.

**Per broken rock** (`checkStoneForItems` Postfix, `__state` = `ladderHasSpawned` before vanilla ran):

- If it's the hiding rock and vanilla just gave it the ladder (`!__state && ladderHasSpawned`) → the ladder wins and the shaft moves to another standing stone. None left → no shaft.
- Otherwise the shaft appears on that rock's tile.
- Vanilla's ladder logic is never modified or suppressed, so the shaft can never take the floor's only ladder.

**State** is on the location's net-synced `modData` (`NamelessTo.BetterShafts/ShaftRock` = `"x,y"`, `.../ShaftPlaced`), so it's thrown away with the level, and the decision is visible to whichever player breaks the rock. Multiplayer is untested.

### `Patches/DoCreateLadderDownPatch.cs`

Full prefix replacement of `doCreateLadderDown`. Vanilla always draws shaft tiles (index 174) from `base.map.TileSheets[0]`, the current floor's own tileset — but outside Skull Cavern that tileset is `mine.png`/`mine_frost(_dark).png`/`mine_lava(_dark).png`, none of which have shaft art at index 174 (only `mine_desert.png` does). So a Regular Mines shaft was being written correctly but rendering as nothing. Fix: for Skull Cavern, draw unchanged from vanilla's own tileset at index 174. For every other biome, draw at index **0** from a per-tileset hole tilesheet (see `ShaftTileSheets.cs` above), registered on the map at runtime by `ShaftTiles.Draw` (the patch only calls it; the drawing code lives in `ShaftTiles.cs`) via `GetOrAddShaftTileSheet(mine)` — one cached tilesheet per floor tileset name, keyed by `mine.map.GetTileSheet(id)`. `CheckActionShaftPatch` reads the tile back off the map to recognize a shaft, so the index+tilesheet used here must stay in sync with that patch.

**`ladderHasSpawned` trap — never set it for a shaft** (reversed 2026-09-26). Vanilla sets it only in the ladder branch, and its stone-break roll only creates the ladder while it's false. With `RockShaftPatch`, a Regular Mines shaft can appear *before* the floor's ladder, so setting the flag in the shaft branch would stop the floor from ever getting its ladder. An earlier version did set it there, as a cap on shafts per floor, back when the primary opening itself could roll into a shaft (reported then: 7 shafts, 0 ladders). That cap is now structural instead: `ShaftSpawnPatch` never turns the ladder opening into a shaft outside Skull Cavern, and `RockShaftPatch` places at most one shaft per floor.

### `ShaftTiles.cs` (+ `Patches/ShaftSyncPatch.cs`) — drawing, redrawing and removing

All shaft tiles go through `ShaftTiles`: `Draw` (used by the patch above), `Refresh` (redraws every `true` entry of `createLadderDownEvent`) and `RemoveRegularShafts`.

- **Multiplayer sync order:** `initNetFields` registers `createLadderDownEvent` *before* `mapImageSource`, so a joining farmhand can draw a shaft while the map still has its default tileset. `ShaftSyncPatch` (Postfix, so vanilla's tileset swap runs first) redraws on `mapImageSource` changes; `ModEntry.OnWarped` also refreshes as a backstop.
- **Turning the mod off** (GMCM save) removes Regular Mines shafts from every loaded floor: tiles, and on the host the dictionary entries and the `ShaftRock`/`ShaftPlaced` modData. Vanilla can't recognize our tile, so leaving it would be a dead hole. Skull Cavern shafts are vanilla and stay; re-enabling doesn't restore removed ones. Farmhands clear host-removed shafts via `OnValueRemoved`. The setting is per player, so a farmhand turning it off only clears their own view.
- **Uninstalling** needs no cleanup: mine floors are never saved.

### `Patches/CheckActionShaftPatch.cs`

Full prefix replacement of `checkAction`, scoped to non-Skull-Cavern shaft tiles only (`area.Biome != ShaftBiome.SkullCavern` and `tile.TileIndex == 0 && ShaftTileSheets.IsShaftTileSheetId(tile.TileSheet?.Id)`; otherwise falls through to vanilla via `return true`). The tilesheet-identity check (not just the index) is required because every per-tileset hole tilesheet draws at the same index 0 — checking index alone would false-positive on any other tilesheet's own index-0 tile. Vanilla's `checkAction` switches on tile index 174, so it can never recognize this mod's index-0 shaft tile; this patch replicates vanilla's case-174 body verbatim (builds the Jump/Do-nothing `Response[]` and calls `createQuestionDialogue(..., "Shaft")`) and takes over entirely for this tile. (It was first written, with temporary diagnostic patches since removed, back when the shaft still sat at index 174 on a custom sheet and vanilla's case 174 inexplicably didn't fire — the current index-0 drawing makes the takeover necessary regardless.)

### `Patches/EnterMineShaftPatch.cs`

Full prefix replacement (`return false` skips the original) of `enterMineShaft()` (everything that can throw is done before the first side effect; once `sideEffectsStarted` is set, a failure does *not* fall back to vanilla, which would apply damage and sounds twice), since the vanilla skip-distance/fall-damage constants are IL literals with no field to redirect via a simple prefix. Resolves the `ShaftArea` and uses its `ShaftSettings`' `MinSkip`/`MaxSkip`/`DoubleSkipChance`/`FallDamageMultiplier`. Two independent clamps can shorten the roll, applied in sequence: a hardcoded `RegularMinesMaxFloor = 120` (not configurable — a structural guard, since floor 121+ generation *is* Skull Cavern; only applies when `area.Biome != ShaftBiome.SkullCavern`) stops a Regular Mines shaft from ever landing in Skull Cavern's floor range, and in Skull Cavern vanilla's own floor-220 protection (`SkullCavernProtectedFloor`; mine level 220 = Skull Cavern floor 100) is kept: a fall starting below 220 can't pass it. Then `CheckpointInterval`/`CheckpointEnabled` (a per-bucket config value, not a vanilla concept) stops a fall from crossing any multiple of the interval. **Checkpoints count the floor number the game shows**: in Skull Cavern that's `mineLevel - 120` (vanilla's own `skullCavernMineLevel`), not the raw mine level — counting raw levels made an interval of 100 stop at Skull Cavern floors 80/180. `MinSkip`/`MaxSkip` are ordered with `Math.Min`/`Math.Max` before `random.Next`, since GMCM's two sliders are independent and `Next` throws when min > max (which used to silently fall back to vanilla via the catch and play the fall sounds twice). Every other vanilla side effect is ported over deliberately, not just the RNG part — sounds, the fade-to-black + `afterFall()` callback (obtained via `AccessTools.Method` + `Delegate.CreateDelegate` since it's private), `isFallingDownShaft`, and the Desert Festival calico-egg scoring block — so this patch doesn't silently regress unrelated vanilla behavior. `lastLevelsDownFallen` and the static `deepestLevelOnCurrentDesertFestivalRun` are private fields, set/read via `AccessTools.Field`.

**Private members** are resolved once in `MineShaftMembers.Resolve` (called from `ModEntry.Entry`): `createLadderDownEvent`, `lastLevelsDownFallen`, `deepestLevelOnCurrentDesertFestivalRun`, `afterFall`. `AccessTools` returns `null` on a miss, so each miss logs a warning at startup — after a game update, check the SMAPI log for it and re-diff against the decompiled `MineShaft.cs`.

### Config (`ModConfig.cs`)

`ModConfig` holds `Enabled` (bool, default true — the mod's one genuinely mod-wide setting, see above) plus the Regular Mines settings — `General` and two `Dictionary<ShaftBiome, BiomeOverride>` properties, `Normal` and `Dangerous`, keyed by Rocky/Frost/Lava only, matching this mod family's `Dictionary<enum, value>` convention (see SmithYourself's `UpgradeMaterials`/`RepeatMinigameAmounts`, EnchantedGalaxyWeapons' `AllowedWeapons`) — and Skull Cavern's own `SkullCavern`/`SkullCavernDangerous` `ShaftSettings`. `ShaftSettings` itself has `SpawnChance`, `MinSkip`/`MaxSkip`, `DoubleSkipChance`, `FallDamageMultiplier`, `CheckpointEnabled`/`CheckpointInterval`. Everything defaults to vanilla's Skull Cavern values (0.2 / 3–8 / 0.1 / 3), with `CheckpointInterval` defaulting to 20 for the Regular Mines and 100 for Skull Cavern. `ShaftArea.GetSettings(config)` is the one lookup every patch uses.

**Skull Cavern never uses General** (user requirement, 2026-12-19). General is the Regular Mines baseline only; Skull Cavern always uses `SkullCavern`/`SkullCavernDangerous`, with no override switch, so a fresh install's Skull Cavern isn't affected by General's every-20-floors checkpoint. An earlier version keyed Skull Cavern into the same `BiomeOverride` dictionaries defaulting to `UseOverride = false`, so out of the box it silently ran on General's settings.

**Priority between General and Regular Mines per-biome settings is one deterministic rule, not "whoever was edited last"**: `ModConfig.General` is a real stored `ShaftSettings` — the baseline every one of the 6 Regular Mines buckets uses. Each bucket is a `BiomeOverride { bool UseOverride; ShaftSettings Settings; }` (`Normal`/`Dangerous`, keyed by `ShaftBiome`); `ShaftArea.GetSettings` returns `bucket.UseOverride ? bucket.Settings : config.General` — full stop, no other precedence logic anywhere. `ModEntry.AddOverrideSection` puts a "Use Custom Settings" bool (bound to `UseOverride`) at the top of each biome page's Normal/Dangerous section, then the same 6 fields as General (bound to `bucket.Settings`, always editable but inert while `UseOverride` is off). A first design of this (fan-out "General" that overwrote all 8 buckets on every edit, "last write wins") was replaced after user feedback that it had no real priority semantics — don't reintroduce it.

**Migration is JSON-level, not typed-property-level** (`ModEntry.LoadConfig`/`MigrateConfigJson`, `Newtonsoft.Json.Linq.JObject`, `CurrentVersion = 5`). Reshaping the config (v1's single `RegularMines` bucket → v2's 8 flat per-biome+danger buckets → v3's 2 flat `Normal`/`Dangerous` dictionaries of `ShaftSettings` → v4's same 2 dictionaries but of `BiomeOverride` wrapping `ShaftSettings`, plus the new `General` → v5 moves each dictionary's `SkullCavern` entry's `Settings` out to top-level `SkullCavern`/`SkullCavernDangerous`, whatever its `UseOverride` was) changes *property types*, not just names or added fields — deserializing straight into the new `ModConfig` shape would let Json.NET's default `MissingMemberHandling.Ignore` silently drop every old field before any migration code ever ran. `LoadConfig` reads `config.json` as a raw `JObject`, rewrites its structure version-by-version in `MigrateConfigJson`, *then* calls `.ToObject<ModConfig>()` on the migrated tree. Compiling this requires an explicit `<PackageReference Include="Newtonsoft.Json" ... ExcludeAssets="runtime" />` in the `.csproj` (compile-time only — SMAPI's `smapi-internal` already ships the exact same version at runtime, so it's excluded from the build output to avoid a duplicate copy). SmithYourself/EnchantedGalaxyWeapons' `ConfigVersion` migrations are purely additive (new fields, backfilled in C# after normal typed deserialization) and don't need this — their pattern doesn't transfer to a reshape.

`ModEntry.AddBiomePage` builds one GMCM page per biome (`Rocky`/`Frost`/`Lava`/`SkullCavern`), each with a Normal and a Dangerous section. Rocky/Frost/Lava read `Config.Normal[biome]`/`Config.Dangerous[biome]` and get a "Use Custom Settings" switch; the Skull Cavern page binds straight to `Config.SkullCavern`/`SkullCavernDangerous` with no switch. The Safe Checkpoints tooltip shows the section's actual `CheckpointInterval`, not a hardcoded default. **GMCM trap**: `AddPageLink` adds a link to whichever page is currently "active" in GMCM's registration state, and `AddPage` switches that active page for every `Add*` call that follows — so all 4 `AddPageLink` calls must run together, before *any* `AddPage` call, or only the first page's link ends up on the root page (the other links land on whatever page was active at that point instead). `OnGameLaunched` does this in two passes: all `AddPageLink`s first, then each page's `AddPage` + sections + options.

`IGMCMApi.cs` is a local trimmed copy of the real GenericModConfigMenu API surface (not a package reference) — extend it if a new option type is needed. It currently declares the `int` and `float` overloads of `AddNumberOption` (floor counts vs. chances/multipliers), `AddPage`/`AddPageLink` for the per-biome page layout above, and `AddParagraph` for the root-page intro (see below). Every option's `fieldId` is explicitly set to `"{pageId}.{normal|dangerous}.{option}"` since the same option name (e.g. "Spawn Chance") repeats across all 8 Normal/Dangerous sections and would otherwise collide.

**GMCM layout follows SmithYourself/EnchantedGalaxyWeapons' convention exactly** (read their `Menu/ModMenu.cs` + a page file before changing this again): the root page gets real content — here, an intro `AddParagraph` (`config.intro`) — *before* any `AddPageLink` calls, not just a bare list of links; every option's tooltip ends with an explicit `Default: X` suffix via a shared `config.default` translation template (`"Default: {{defaultValue}}"`), rather than burying the default in prose.

### Conventions

House conventions (config-driven, i18n-only, optional GMCM, etc.) come from the shared file imported below. Nothing BetterShafts-specific overrides them.

@../CONVENTIONS.md
