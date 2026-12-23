using HarmonyLib;
using StardewModdingAPI;
using StardewValley.Locations;

namespace BetterShafts.Patches;

// Hooks every new floor up to ShaftTiles. A Postfix, so vanilla's own net-field subscriptions (which
// swap the map's tileset) are registered first and run first.
[HarmonyPatch(typeof(MineShaft), "initNetFields")]
internal static class ShaftSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(MineShaft __instance)
    {
        try
        {
            ShaftTiles.Watch(__instance);
        }
        catch (Exception ex)
        {
            ShaftTiles.Monitor.Log($"[ShaftTiles] couldn't watch a new mine floor; shafts may look wrong in multiplayer: {ex}", LogLevel.Error);
        }
    }
}
