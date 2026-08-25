using HarmonyLib;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;

namespace BetterShafts.Patches;

// Temporary diagnostic only — does not change behavior. Logs every MineShaft.checkAction call
// (including its return value and any exception it throws), plus every call to
// GameLocation.createQuestionDialogue(string, Response[], string) — the overload the shaft's
// "Jump" prompt uses — so we can see exactly how far vanilla gets when the player interacts with
// a shaft tile. Safe to delete once the interaction bug is root-caused.
[HarmonyPatch(typeof(MineShaft), nameof(MineShaft.checkAction))]
internal static class CheckActionDiagnosticPatch
{
    internal static IMonitor Monitor = null!;

    [HarmonyPrefix]
    private static void Prefix(MineShaft __instance, xTile.Dimensions.Location tileLocation, Farmer who)
    {
        int index = __instance.getTileIndexAt(tileLocation, "Buildings");
        Monitor.Log(
            $"[CheckAction] called at ({tileLocation.X},{tileLocation.Y}) tileIndex={index} who.IsLocalPlayer={who.IsLocalPlayer}",
            LogLevel.Debug);
    }

    [HarmonyPostfix]
    private static void Postfix(xTile.Dimensions.Location tileLocation, bool __result)
    {
        Monitor.Log($"[CheckAction] returned {__result} for ({tileLocation.X},{tileLocation.Y})", LogLevel.Debug);
    }

    [HarmonyFinalizer]
    private static Exception? Finalizer(xTile.Dimensions.Location tileLocation, Exception? __exception)
    {
        if (__exception != null)
        {
            Monitor.Log($"[CheckAction] threw at ({tileLocation.X},{tileLocation.Y}): {__exception}", LogLevel.Error);
        }
        return __exception;
    }
}

[HarmonyPatch(typeof(GameLocation), nameof(GameLocation.createQuestionDialogue), new[] { typeof(string), typeof(Response[]), typeof(string) })]
internal static class CreateQuestionDialogueDiagnosticPatch
{
    internal static IMonitor Monitor = null!;

    [HarmonyPrefix]
    private static void Prefix(string question, string dialogKey)
    {
        Monitor.Log($"[CreateQuestionDialogue] called with key='{dialogKey}' question='{question}'", LogLevel.Debug);
    }
}
