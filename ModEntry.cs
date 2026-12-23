using HarmonyLib;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley.Locations;
using BetterShafts.Patches;

namespace BetterShafts;

internal sealed class ModEntry : Mod
{
    private ModConfig Config = null!;

    public override void Entry(IModHelper helper)
    {
        Config = LoadConfig(helper);

        ApplyConfigToPatches();
        ShaftSpawnPatch.Monitor = Monitor;
        EnterMineShaftPatch.Monitor = Monitor;
        DoCreateLadderDownPatch.Monitor = Monitor;
        CheckActionShaftPatch.Monitor = Monitor;
        RockShaftPatch.Monitor = Monitor;
        ShaftTiles.Monitor = Monitor;
        ShaftTiles.Manifest = ModManifest;

        MineShaftMembers.Resolve(Monitor);

        ShaftTileSheets.RegisterAssetRequested(helper, ModManifest, Monitor);

        new Harmony(ModManifest.UniqueID).PatchAll();

        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.Player.Warped += OnWarped;
    }

    private void ApplyConfigToPatches()
    {
        ShaftSpawnPatch.Config = Config;
        EnterMineShaftPatch.Config = Config;
        DoCreateLadderDownPatch.Config = Config;
        CheckActionShaftPatch.Config = Config;
        RockShaftPatch.Config = Config;
        ShaftTiles.Config = Config;
    }

    // Backstop for any sync order ShaftTiles.Watch doesn't see.
    private void OnWarped(object? sender, WarpedEventArgs e)
    {
        if (e.IsLocalPlayer && e.NewLocation is MineShaft mine)
            ShaftTiles.Refresh(mine);
    }

    private void SaveConfig()
    {
        Helper.WriteConfig(Config);

        if (!Config.Enabled && Context.IsWorldReady)
            MineShaft.activeMines.ForEach(ShaftTiles.RemoveRegularShafts);
    }

    // Reads config.json as raw JSON rather than helper.ReadConfig<ModConfig>(), because the
    // v2->v3 migration reshapes 8 flat buckets ("Rocky", "RockyDangerous", ...) into 2 flat
    // dictionaries keyed by biome ("Normal": {"Rocky": ..., ...}, "Dangerous": {"Rocky": ..., ...})
    // — a property *type* change, not just a rename. Typed deserialization straight into the new
    // ModConfig shape would silently drop every field that doesn't match the new shape (Json.NET's
    // default MissingMemberHandling is Ignore) before any migration code ever got to run, losing
    // the player's old values. Rewriting the JSON tree first, then deserializing the *migrated*
    // tree, avoids that entirely.
    private ModConfig LoadConfig(IModHelper helper)
    {
        string path = Path.Combine(helper.DirectoryPath, "config.json");
        if (!File.Exists(path))
        {
            var fresh = new ModConfig { ConfigVersion = ModConfig.CurrentVersion };
            helper.WriteConfig(fresh);
            return fresh;
        }

        JObject raw = JObject.Parse(File.ReadAllText(path));
        int version = raw["ConfigVersion"]?.Value<int>() ?? 0;
        if (version >= ModConfig.CurrentVersion)
            return raw.ToObject<ModConfig>() ?? new ModConfig { ConfigVersion = ModConfig.CurrentVersion };

        MigrateConfigJson(raw, version);
        ModConfig migrated = raw.ToObject<ModConfig>() ?? new ModConfig();
        migrated.ConfigVersion = ModConfig.CurrentVersion;
        helper.WriteConfig(migrated);
        return migrated;
    }

    // Applies every version gap in one pass, oldest first, entirely at the JSON level.
    private static void MigrateConfigJson(JObject raw, int fromVersion)
    {
        if (fromVersion < 1)
        {
            // CheckpointEnabled/CheckpointInterval added after the initial release — an old
            // config.json won't have them at all.
            SetIfMissing(raw["RegularMines"] as JObject, interval: 20);
            SetIfMissing(raw["SkullCavern"] as JObject, interval: 100);
        }

        if (fromVersion < 2)
        {
            // "RegularMines" (1 bucket covering all of floors 1-120) -> Rocky/Frost/Lava, each
            // with its own Normal + soon-to-exist Dangerous bucket. Every biome starts out as a
            // copy of the old RegularMines values, since that's the closest equivalent.
            if (raw["RegularMines"] is JObject regularMines)
            {
                foreach (string biome in new[] { "Rocky", "Frost", "Lava" })
                {
                    raw[biome] = (JObject)regularMines.DeepClone();
                    raw[biome + "Dangerous"] = (JObject)regularMines.DeepClone();
                }
            }
            if (raw["SkullCavern"] is JObject skullCavern)
                raw["SkullCavernDangerous"] = (JObject)skullCavern.DeepClone();

            raw.Remove("RegularMines");
        }

        if (fromVersion < 3)
        {
            // "Rocky"/"RockyDangerous"/... (8 flat top-level buckets) -> "Normal": {"Rocky": ...,
            // "Frost": ..., ...} / "Dangerous": {"Rocky": ..., ...} (2 flat dictionaries keyed by
            // biome) — same 8 leaf ShaftSettings, regrouped by danger state instead of by biome so
            // GMCM can still show one page per biome (see AddBiomePage) while the C# config model
            // matches this mod family's Dictionary<enum, value> convention.
            var normal = new JObject();
            var dangerous = new JObject();
            foreach (string biome in new[] { "Rocky", "Frost", "Lava", "SkullCavern" })
            {
                if (raw[biome] is JObject n)
                    normal[biome] = n;
                if (raw[biome + "Dangerous"] is JObject d)
                    dangerous[biome] = d;
                raw.Remove(biome);
                raw.Remove(biome + "Dangerous");
            }
            raw["Normal"] = normal;
            raw["Dangerous"] = dangerous;
        }

        if (fromVersion < 4)
        {
            // "Normal"/"Dangerous": {"Rocky": ShaftSettings, ...} (flat per-biome values) ->
            // {"Rocky": {"UseOverride": true, "Settings": ShaftSettings}, ...} (explicit override
            // switch per bucket) + a new top-level "General" baseline. Every existing bucket gets
            // UseOverride=true so a migrated config's effective behavior is unchanged — General is
            // seeded with vanilla defaults but doesn't affect anyone until they explicitly flip a
            // bucket's override off.
            foreach (string dictName in new[] { "Normal", "Dangerous" })
            {
                if (raw[dictName] is not JObject dict)
                    continue;
                foreach (string biome in new[] { "Rocky", "Frost", "Lava", "SkullCavern" })
                {
                    if (dict[biome] is not JObject settings)
                        continue;
                    dict[biome] = new JObject { ["UseOverride"] = true, ["Settings"] = settings };
                }
            }
        }

        if (fromVersion < 5)
        {
            // Skull Cavern stops using General: "Normal"/"Dangerous": {"SkullCavern": {"UseOverride":
            // ..., "Settings": ShaftSettings}} -> top-level "SkullCavern"/"SkullCavernDangerous":
            // ShaftSettings. Its own Settings move over whatever UseOverride was, since General is now
            // Regular Mines only. A missing entry falls back to ModConfig's default.
            foreach ((string dictName, string targetName) in new[] { ("Normal", "SkullCavern"), ("Dangerous", "SkullCavernDangerous") })
            {
                if (raw[dictName] is not JObject dict)
                    continue;
                if (dict["SkullCavern"]?["Settings"] is JObject settings)
                    raw[targetName] = settings.DeepClone();
                dict.Remove("SkullCavern");
            }
        }
    }

    private static void SetIfMissing(JObject? bucket, int interval)
    {
        if (bucket == null)
            return;
        bucket["CheckpointEnabled"] ??= true;
        bucket["CheckpointInterval"] ??= interval;
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        var gmcm = Helper.ModRegistry.GetApi<IGMCMApi>("spacechase0.GenericModConfigMenu");
        if (gmcm is null)
            return;
        var T = Helper.Translation;

        gmcm.Register(
            ModManifest,
            reset: () =>
            {
                Config = new ModConfig { ConfigVersion = ModConfig.CurrentVersion };
                ApplyConfigToPatches();
            },
            save: SaveConfig
        );

        // Root-page intro, matching SmithYourself/EnchantedGalaxyWeapons' convention of putting
        // real content on the root page before diving into sub-pages, instead of a bare list of
        // links with no context for what the biome pages actually contain.
        gmcm.AddParagraph(ModManifest, () => T.Get("config.intro"));

        gmcm.AddBoolOption(ModManifest,
            getValue: () => Config.Enabled,
            setValue: v => Config.Enabled = v,
            name: () => T.Get("config.enabled.name"),
            tooltip: () => T.Get("config.enabled.tooltip"),
            fieldId: "general.enabled");

        // General section: the real baseline (Config.General) every Regular Mines biome/danger
        // bucket falls back to unless its own "Use Custom Settings" override is switched on on its
        // own page below. Skull Cavern doesn't use it.
        gmcm.AddSectionTitle(ModManifest, () => T.Get("config.section.general"));
        gmcm.AddParagraph(ModManifest, () => T.Get("config.general.explainer"));
        AddShaftOptions(gmcm, T, () => Config.General, "general");

        (string PageId, string TitleKey, ShaftBiome Biome)[] biomePages =
        {
            ("rocky", "config.page.rocky", ShaftBiome.Rocky),
            ("frost", "config.page.frost", ShaftBiome.Frost),
            ("lava", "config.page.lava", ShaftBiome.Lava),
            ("skull-cavern", "config.page.skull-cavern", ShaftBiome.SkullCavern)
        };

        // All 4 links must be added to the root page BEFORE any AddPage call, since AddPage
        // switches GMCM's "current page" for every Add* call that follows it (including
        // AddPageLink) — interleaving link+page per biome left only the first link (Rocky) on
        // the root page, with the other 3 landing on whatever page was current at that point.
        foreach ((string pageId, string titleKey, _) in biomePages)
            gmcm.AddPageLink(ModManifest, pageId, () => T.Get(titleKey));

        foreach ((string pageId, string titleKey, ShaftBiome biome) in biomePages)
            AddBiomePage(gmcm, T, pageId, titleKey, biome);
    }

    // One GMCM page per biome, holding both its Normal and Dangerous sections — the config model
    // itself has no per-biome grouping (see ModConfig.Normal/Dangerous), so this is purely a GMCM
    // presentation choice, built by looking up the same biome key in both dictionaries. Skull
    // Cavern has its own settings with no override switch (it never uses General). Assumes the
    // caller already added this page's link to the root page (see OnGameLaunched).
    private void AddBiomePage(IGMCMApi gmcm, ITranslationHelper T, string pageId, string titleKey, ShaftBiome biome)
    {
        gmcm.AddPage(ModManifest, pageId, () => T.Get(titleKey));

        if (biome == ShaftBiome.SkullCavern)
        {
            gmcm.AddParagraph(ModManifest, () => T.Get("config.skull-cavern.explainer"));

            gmcm.AddSectionTitle(ModManifest, () => T.Get("config.section.normal"));
            AddShaftOptions(gmcm, T, () => Config.SkullCavern, $"{pageId}.normal");

            gmcm.AddSectionTitle(ModManifest, () => T.Get("config.section.dangerous"));
            AddShaftOptions(gmcm, T, () => Config.SkullCavernDangerous, $"{pageId}.dangerous");
            return;
        }

        gmcm.AddSectionTitle(ModManifest, () => T.Get("config.section.normal"));
        AddOverrideSection(gmcm, T, () => Config.Normal[biome], $"{pageId}.normal");

        gmcm.AddSectionTitle(ModManifest, () => T.Get("config.section.dangerous"));
        AddOverrideSection(gmcm, T, () => Config.Dangerous[biome], $"{pageId}.dangerous");
    }

    // A biome/danger section = the override switch (see BiomeOverride) plus its own Settings
    // fields. The fields below are always editable regardless of the switch's state, but only take
    // effect once it's on — until then, ShaftArea.GetSettings uses Config.General instead.
    private void AddOverrideSection(IGMCMApi gmcm, ITranslationHelper T, Func<BiomeOverride> getBucket, string fieldIdPrefix)
    {
        gmcm.AddBoolOption(ModManifest,
            getValue: () => getBucket().UseOverride,
            setValue: v => getBucket().UseOverride = v,
            name: () => T.Get("config.override.name"),
            tooltip: () => T.Get("config.override.tooltip"),
            fieldId: $"{fieldIdPrefix}.use-override");

        AddShaftOptions(gmcm, T, () => getBucket().Settings, fieldIdPrefix);
    }

    // `getSettings` is re-invoked on every read/write instead of capturing a ShaftSettings
    // instance directly, so GMCM's "reset" (which swaps `Config` for a new ModConfig) is
    // reflected immediately instead of the menu still editing the discarded instance.
    // `fieldIdPrefix` keeps each page's fields distinct, since "Spawn Chance" etc. otherwise
    // repeats verbatim across all 8 Normal/Dangerous sections. Every tooltip ends with an explicit
    // "Default: X" suffix (via the shared `config.default` template), matching
    // EnchantedGalaxyWeapons' tooltip convention, instead of burying the default in prose.
    private void AddShaftOptions(IGMCMApi gmcm, ITranslationHelper T, Func<ShaftSettings> getSettings, string fieldIdPrefix)
    {
        gmcm.AddNumberOption(ModManifest,
            getValue: () => (float)getSettings().SpawnChance,
            setValue: v => getSettings().SpawnChance = v,
            name: () => T.Get("config.spawn-chance.name"),
            tooltip: () => $"{T.Get("config.spawn-chance.tooltip")} {T.Get("config.default", new { defaultValue = "20%" })}",
            min: 0f, max: 1f, interval: 0.01f,
            fieldId: $"{fieldIdPrefix}.spawn-chance");

        gmcm.AddNumberOption(ModManifest,
            getValue: () => getSettings().MinSkip,
            setValue: v => getSettings().MinSkip = v,
            name: () => T.Get("config.min-skip.name"),
            tooltip: () => $"{T.Get("config.min-skip.tooltip")} {T.Get("config.default", new { defaultValue = 3 })}",
            min: 1, max: 100, interval: 1,
            fieldId: $"{fieldIdPrefix}.min-skip");

        gmcm.AddNumberOption(ModManifest,
            getValue: () => getSettings().MaxSkip,
            setValue: v => getSettings().MaxSkip = v,
            name: () => T.Get("config.max-skip.name"),
            tooltip: () => $"{T.Get("config.max-skip.tooltip")} {T.Get("config.default", new { defaultValue = 8 })}",
            min: 1, max: 100, interval: 1,
            fieldId: $"{fieldIdPrefix}.max-skip");

        gmcm.AddNumberOption(ModManifest,
            getValue: () => (float)getSettings().DoubleSkipChance,
            setValue: v => getSettings().DoubleSkipChance = v,
            name: () => T.Get("config.double-skip-chance.name"),
            tooltip: () => $"{T.Get("config.double-skip-chance.tooltip")} {T.Get("config.default", new { defaultValue = "10%" })}",
            min: 0f, max: 1f, interval: 0.01f,
            fieldId: $"{fieldIdPrefix}.double-skip-chance");

        gmcm.AddNumberOption(ModManifest,
            getValue: () => getSettings().FallDamageMultiplier,
            setValue: v => getSettings().FallDamageMultiplier = v,
            name: () => T.Get("config.fall-damage.name"),
            tooltip: () => $"{T.Get("config.fall-damage.tooltip")} {T.Get("config.default", new { defaultValue = 3 })}",
            min: 0f, max: 20f, interval: 0.5f,
            fieldId: $"{fieldIdPrefix}.fall-damage");

        gmcm.AddBoolOption(ModManifest,
            getValue: () => getSettings().CheckpointEnabled,
            setValue: v => getSettings().CheckpointEnabled = v,
            name: () => T.Get("config.checkpoint-enabled.name"),
            tooltip: () => $"{T.Get("config.checkpoint-enabled.tooltip", new { interval = getSettings().CheckpointInterval })} {T.Get("config.default", new { defaultValue = T.Get("config.on").ToString() })}",
            fieldId: $"{fieldIdPrefix}.checkpoint-enabled");
    }
}
