using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using BetterShafts.Patches;

namespace BetterShafts;

internal sealed class ModEntry : Mod
{
    private ModConfig Config = null!;

    public override void Entry(IModHelper helper)
    {
        Config = helper.ReadConfig<ModConfig>();
        ShaftSpawnPatch.Config = Config;
        EnterMineShaftPatch.Config = Config;
        ShaftSpawnPatch.Monitor = Monitor;
        EnterMineShaftPatch.Monitor = Monitor;
        DoCreateLadderDownPatch.Helper = helper;
        DoCreateLadderDownPatch.Monitor = Monitor;
        CheckActionDiagnosticPatch.Monitor = Monitor;
        CreateQuestionDialogueDiagnosticPatch.Monitor = Monitor;
        CheckActionShaftPatch.Monitor = Monitor;

        new Harmony(ModManifest.UniqueID).PatchAll();
        Monitor.Log("Patches applied; createLadderDown/enterMineShaft logging is active at Debug level.", LogLevel.Debug);

        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        LogCheckActionPatches();

        var gmcm = Helper.ModRegistry.GetApi<IGMCMApi>("spacechase0.GenericModConfigMenu");
        if (gmcm is null)
            return;
        var T = Helper.Translation;

        gmcm.Register(
            ModManifest,
            reset: () =>
            {
                Config = new ModConfig();
                ShaftSpawnPatch.Config = Config;
                EnterMineShaftPatch.Config = Config;
            },
            save: () => Helper.WriteConfig(Config)
        );

        AddShaftSection(gmcm, T, "config.section.regular-mines", () => Config.RegularMines);
        AddShaftSection(gmcm, T, "config.section.skull-cavern", () => Config.SkullCavern);
    }

    // Diagnostic only: dumps every Harmony patch currently applied to MineShaft.checkAction
    // (from any mod) after all mods have finished loading, to check whether something else is
    // interfering with the shaft interaction. Safe to delete once root-caused.
    private void LogCheckActionPatches()
    {
        var checkActionMethod = AccessTools.Method(typeof(StardewValley.Locations.MineShaft), "checkAction");
        var patchInfo = Harmony.GetPatchInfo(checkActionMethod);
        if (patchInfo == null)
        {
            Monitor.Log("[PatchInfo] No patches found on MineShaft.checkAction at all.", LogLevel.Warn);
            return;
        }

        foreach (var p in patchInfo.Prefixes)
            Monitor.Log($"[PatchInfo] checkAction PREFIX owner={p.owner} method={p.PatchMethod.DeclaringType}.{p.PatchMethod.Name} priority={p.priority}", LogLevel.Info);
        foreach (var p in patchInfo.Postfixes)
            Monitor.Log($"[PatchInfo] checkAction POSTFIX owner={p.owner} method={p.PatchMethod.DeclaringType}.{p.PatchMethod.Name} priority={p.priority}", LogLevel.Info);
        foreach (var p in patchInfo.Finalizers)
            Monitor.Log($"[PatchInfo] checkAction FINALIZER owner={p.owner} method={p.PatchMethod.DeclaringType}.{p.PatchMethod.Name} priority={p.priority}", LogLevel.Info);
        foreach (var p in patchInfo.Transpilers)
            Monitor.Log($"[PatchInfo] checkAction TRANSPILER owner={p.owner} method={p.PatchMethod.DeclaringType}.{p.PatchMethod.Name} priority={p.priority}", LogLevel.Info);
    }

    // `getSettings` is re-invoked on every read/write instead of capturing a ShaftSettings
    // instance directly, so GMCM's "reset" (which swaps `Config` for a new ModConfig) is
    // reflected immediately instead of the menu still editing the discarded instance.
    private void AddShaftSection(IGMCMApi gmcm, ITranslationHelper T, string titleKey, Func<ShaftSettings> getSettings)
    {
        gmcm.AddSectionTitle(ModManifest, () => T.Get(titleKey));

        gmcm.AddNumberOption(ModManifest,
            getValue: () => getSettings().MinFloor,
            setValue: v => getSettings().MinFloor = v,
            name: () => T.Get("config.min-floor.name"),
            tooltip: () => T.Get("config.min-floor.tooltip"),
            min: 1, max: 240, interval: 1);

        gmcm.AddNumberOption(ModManifest,
            getValue: () => getSettings().MaxFloor,
            setValue: v => getSettings().MaxFloor = v,
            name: () => T.Get("config.max-floor.name"),
            tooltip: () => T.Get("config.max-floor.tooltip"),
            min: 1, max: 240, interval: 1);

        gmcm.AddNumberOption(ModManifest,
            getValue: () => (float)getSettings().SpawnChance,
            setValue: v => getSettings().SpawnChance = v,
            name: () => T.Get("config.spawn-chance.name"),
            tooltip: () => T.Get("config.spawn-chance.tooltip"),
            min: 0f, max: 1f, interval: 0.01f);

        gmcm.AddNumberOption(ModManifest,
            getValue: () => getSettings().MinSkip,
            setValue: v => getSettings().MinSkip = v,
            name: () => T.Get("config.min-skip.name"),
            tooltip: () => T.Get("config.min-skip.tooltip"),
            min: 1, max: 100, interval: 1);

        gmcm.AddNumberOption(ModManifest,
            getValue: () => getSettings().MaxSkip,
            setValue: v => getSettings().MaxSkip = v,
            name: () => T.Get("config.max-skip.name"),
            tooltip: () => T.Get("config.max-skip.tooltip"),
            min: 1, max: 100, interval: 1);

        gmcm.AddNumberOption(ModManifest,
            getValue: () => (float)getSettings().DoubleSkipChance,
            setValue: v => getSettings().DoubleSkipChance = v,
            name: () => T.Get("config.double-skip-chance.name"),
            tooltip: () => T.Get("config.double-skip-chance.tooltip"),
            min: 0f, max: 1f, interval: 0.01f);

        gmcm.AddNumberOption(ModManifest,
            getValue: () => getSettings().FallDamageMultiplier,
            setValue: v => getSettings().FallDamageMultiplier = v,
            name: () => T.Get("config.fall-damage.name"),
            tooltip: () => T.Get("config.fall-damage.tooltip"),
            min: 0f, max: 20f, interval: 0.5f);
    }
}
