using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley.Extensions;
using StardewValley.Locations;
using StardewValley.Network;
using Netcode;

namespace BetterShafts.Patches;

// Full replacement of MineShaft.createLadderDown, which vanilla calls for the floor's one
// ladder-down opening (at floor generation, and when a broken rock wins the ladder roll).
// For Skull Cavern this still rolls the configured SpawnChance, same as vanilla always did (just
// config-driven instead of hardcoded 0.2) — a shaft there replaces what would have been a ladder,
// exactly like vanilla. For every other biome this call is ALWAYS a normal ladder unless
// forceShaft is true: shafts must ADD to Regular Mines, never REPLACE its one ladder.
//
// Regular Mines shafts are decided per floor in RockShaftPatch, which calls
// createLadderDown(x, y, forceShaft: true) itself. Nothing here spawns a shaft as a side effect of
// a ladder being created — an earlier version did, and breaking the rock that gave the ladder
// made a shaft pop up on some random open tile elsewhere on the floor.
[HarmonyPatch(typeof(MineShaft), nameof(MineShaft.createLadderDown))]
internal static class ShaftSpawnPatch
{
    internal static ModConfig Config = null!;
    internal static IMonitor Monitor = null!;

    [HarmonyPrefix]
    private static bool Prefix(MineShaft __instance, int x, int y, bool forceShaft)
    {
        if (!Config.Enabled)
            return true;

        try
        {
            ShaftArea area = ShaftAreaResolver.Resolve(__instance);

            // Outside Skull Cavern the floor's one ladder-down opening always stays a ladder —
            // shafts there only ever come from RockShaftPatch (forceShaft: true).
            bool shaft = forceShaft;
            if (!shaft && area.Biome == ShaftBiome.SkullCavern && !__instance.mustKillAllMonstersToAdvance())
            {
                double spawnChance = area.GetSettings(Config).SpawnChance;
                double roll = __instance.mineRandom.NextDouble();
                shaft = roll < spawnChance;
                Monitor.Log($"[ShaftSpawn] floor={__instance.mineLevel} area={area} ({x},{y}): rolled {roll:F3} vs SpawnChance {spawnChance:F3} -> {(shaft ? "shaft" : "ladder")}", LogLevel.Trace);
            }

            // Fires doCreateLadderDown (DoCreateLadderDownPatch) via OnValueAdded, like vanilla.
            var ladderDownSpots = (NetPointDictionary<bool, NetBool>)MineShaftMembers.CreateLadderDownEvent.GetValue(__instance)!;
            ladderDownSpots[new Point(x, y)] = shaft;

            return false; // skip original — fully replicated above
        }
        catch (Exception ex)
        {
            Monitor.Log($"[ShaftSpawn] Prefix threw — falling back to vanilla createLadderDown so the player isn't stuck: {ex}", LogLevel.Error);
            return true; // let the original vanilla method run instead
        }
    }
}
