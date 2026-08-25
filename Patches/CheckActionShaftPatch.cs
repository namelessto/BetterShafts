using HarmonyLib;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;

namespace BetterShafts.Patches;

// Diagnostic logging (CheckActionDiagnosticPatch) confirmed MineShaft.checkAction is called
// with the correct tile index (174) for a Regular Mines shaft, no other mod patches
// checkAction, and no exception is thrown — yet vanilla's own switch never reaches its case 174
// body (createQuestionDialogue is never invoked, __result comes back false). Rather than keep
// chasing why the installed assembly's switch doesn't fire for this specific case, this Prefix
// takes over shaft interaction outside Skull Cavern directly, replicating vanilla's case 174
// body verbatim. Skull Cavern is left untouched (its own vanilla checkAction already works).
[HarmonyPatch(typeof(MineShaft), nameof(MineShaft.checkAction))]
internal static class CheckActionShaftPatch
{
    internal static IMonitor Monitor = null!;

    private const int SkullCavernArea = 121;
    private const int ShaftTileIndex = 174;

    [HarmonyPrefix]
    private static bool Prefix(MineShaft __instance, xTile.Dimensions.Location tileLocation, Farmer who, ref bool __result)
    {
        if (!who.IsLocalPlayer || __instance.getMineArea() == SkullCavernArea)
            return true;

        if (__instance.getTileIndexAt(tileLocation, "Buildings") != ShaftTileIndex)
            return true;

        Response[] options = new Response[2]
        {
            new Response("Jump", Game1.content.LoadString("Strings\\Locations:Mines_ShaftJumpIn")).SetHotKey(Keys.Y),
            new Response("Do", Game1.content.LoadString("Strings\\Locations:Mines_DoNothing")).SetHotKey(Keys.Escape)
        };
        __instance.createQuestionDialogue(Game1.content.LoadString("Strings\\Locations:Mines_Shaft"), options, "Shaft");

        Monitor.Log($"[CheckActionShaft] handled Regular Mines shaft interaction at ({tileLocation.X},{tileLocation.Y})", LogLevel.Debug);

        __result = true;
        return false; // skip vanilla checkAction — it wasn't reaching its own case 174 for this tile
    }
}
