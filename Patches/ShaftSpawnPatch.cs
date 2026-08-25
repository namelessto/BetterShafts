using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley.Extensions;
using StardewValley.Locations;
using StardewValley.Network;
using Netcode;

namespace BetterShafts.Patches;

// Full replacement of MineShaft.createLadderDown, which vanilla implements as a single
// line: `createLadderDownEvent[point] = forceShaft || (getMineArea() == 121 &&
// !mustKillAllMonstersToAdvance() && mineRandom.NextDouble() < 0.2)`. We take over the
// whole decision (rather than layering a second roll on top via a ref-parameter prefix)
// so Regular Mines and Skull Cavern can each use their own configured spawn chance
// without effectively combining two independent rolls into one.
[HarmonyPatch(typeof(MineShaft), nameof(MineShaft.createLadderDown))]
internal static class ShaftSpawnPatch
{
    internal static ModConfig Config = null!;
    internal static IMonitor Monitor = null!;

    private const int SkullCavernArea = 121;

    private static readonly System.Reflection.FieldInfo CreateLadderDownEventField =
        AccessTools.Field(typeof(MineShaft), "createLadderDownEvent");

    [HarmonyPrefix]
    private static bool Prefix(MineShaft __instance, int x, int y, bool forceShaft)
    {
        try
        {
            bool isSkullCavern = __instance.getMineArea() == SkullCavernArea;
            ShaftSettings settings = isSkullCavern ? Config.SkullCavern : Config.RegularMines;
            int floor = __instance.mineLevel;
            bool mustKill = __instance.mustKillAllMonstersToAdvance();

            bool shaft = forceShaft;
            string reason;
            if (shaft)
            {
                reason = "forceShaft=true";
            }
            else if (mustKill)
            {
                reason = "skipped roll: mustKillAllMonstersToAdvance() is true";
            }
            else if (floor < settings.MinFloor || floor > settings.MaxFloor)
            {
                reason = $"skipped roll: floor {floor} outside configured [{settings.MinFloor},{settings.MaxFloor}]";
            }
            else
            {
                double roll = __instance.mineRandom.NextDouble();
                shaft = roll < settings.SpawnChance;
                reason = $"rolled {roll:F3} vs SpawnChance {settings.SpawnChance:F3} -> {(shaft ? "SHAFT" : "ladder")}";
            }

            Monitor.Log(
                $"[ShaftSpawn] ({x},{y}) area={__instance.getMineArea()} floor={floor} side={(isSkullCavern ? "SkullCavern" : "RegularMines")}: {reason}",
                LogLevel.Debug);

            var dict = (NetPointDictionary<bool, NetBool>)CreateLadderDownEventField.GetValue(__instance)!;
            var point = new Point(x, y);
            dict[point] = shaft;

            Monitor.Log(
                $"[ShaftSpawn] wrote createLadderDownEvent[({x},{y})]={shaft}; read back={dict[point]}; dict now has {dict.Length} entries",
                LogLevel.Debug);

            // doCreateLadderDown (vanilla, unpatched) runs synchronously off the OnValueAdded
            // event fired by the write above, so by this point the Buildings-layer tile should
            // already reflect it — 174 for a shaft, 173 for a ladder. Read it back directly to
            // rule out (or confirm) that the tile write itself is the point of failure.
            var tile = __instance.map.RequireLayer("Buildings").Tiles[x, y];
            Monitor.Log(
                $"[ShaftSpawn] Buildings-layer tile at ({x},{y}) right after write: {(tile == null ? "null" : $"index={tile.TileIndex}")}",
                LogLevel.Debug);

            return false; // skip original — fully replicated above
        }
        catch (Exception ex)
        {
            Monitor.Log($"[ShaftSpawn] Prefix threw — falling back to vanilla createLadderDown so the player isn't stuck: {ex}", LogLevel.Error);
            return true; // let the original vanilla method run instead
        }
    }
}
