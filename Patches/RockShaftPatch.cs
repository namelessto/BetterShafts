using HarmonyLib;
using Microsoft.Xna.Framework;
using Netcode;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Locations;
using StardewValley.Network;

namespace BetterShafts.Patches;

// Decides each Regular Mines floor's shaft once, right after the floor is generated, and reveals a
// hidden one when its rock is broken. Skull Cavern is left to vanilla (its shafts already come from
// rocks, via ShaftSpawnPatch's SpawnChance roll on the ladder opening).
//
// Per floor: roll SpawnChance once. On a hit, decide open vs hidden exactly the way vanilla decides
// its pre-placed ladder (MineShaft.populateLevel: one random tile, used only if
// isTileClearForMineObjects) — same rule whether or not the floor already has its ladder. Open → the
// shaft is placed right away. Otherwise it's hidden under a random breakable stone and appears on that
// stone's tile when it's broken.
//
// The ladder is never taken. Vanilla's own ladder roll in checkStoneForItems runs untouched first; if
// the hiding rock is the one that just gave the ladder, the shaft moves to another standing rock.
// On a floor that already has its ladder every rock has 0% ladder chance, so that never happens there.
//
// State lives in the location's modData (net-synced, and thrown away with the level): the decision is
// made on the host only, and checkStoneForItems runs on whichever player broke the rock.
internal static class RockShaftPatch
{
    internal static ModConfig Config = null!;
    internal static IMonitor Monitor = null!;

    internal const string ShaftRockKey = "NamelessTo.BetterShafts/ShaftRock";
    internal const string ShaftPlacedKey = "NamelessTo.BetterShafts/ShaftPlaced";

    // Arbitrary constant that keeps this mod's per-floor random stream separate from vanilla's seeds.
    // A separate Random (instead of mine.mineRandom) means vanilla's own generation sequence is never
    // shifted by the mod.
    private const int RandomSalt = 5125;

    // MineShaft.loadLevel loads Maps/Mines/20 for floors 20, 60 and 100: the lake floor, which never
    // gets a shaft. Floors on 10.tmx (10, 30, 40, 50, 70, 80, 90, 110) go through the normal process;
    // they have no random rocks, so if the one random tile isn't clear they just get no shaft.
    private const int LakeFloorMap = 20;

    internal static void DecideFloorShaft(MineShaft mine)
    {
        mine.modData.Remove(ShaftRockKey);
        mine.modData.Remove(ShaftPlacedKey);

        if (!Config.Enabled || !Game1.IsMasterGame)
            return;

        ShaftArea area = ShaftAreaResolver.Resolve(mine);
        string prefix = $"[RockShaft] floor={mine.mineLevel} area={area} map={mine.loadedMapNumber} floorAlreadyHasLadder={mine.ladderHasSpawned}";
        string? skipReason =
            area.Biome == ShaftBiome.SkullCavern ? "Skull Cavern (vanilla shafts)"
            : mine.mustKillAllMonstersToAdvance() ? "infested floor"
            : !mine.shouldCreateLadderOnThisLevel() ? "no ladder down on this floor (e.g. 120)"
            : mine.loadedMapNumber == LakeFloorMap ? "20.tmx lake floor (floors 20, 60, 100)"
            : null;
        if (skipReason != null)
        {
            Monitor.Log($"{prefix}: skipped, {skipReason}", LogLevel.Trace);
            return;
        }

        double spawnChance = area.GetSettings(Config).SpawnChance;
        Random random = Utility.CreateDaySaveRandom(mine.mineLevel, RandomSalt);
        double roll = random.NextDouble();
        if (roll >= spawnChance)
        {
            Monitor.Log($"{prefix}: rolled {roll:F3} vs SpawnChance {spawnChance:F3} -> no shaft", LogLevel.Trace);
            return;
        }

        xTile.Layers.Layer backLayer = mine.map.RequireLayer("Back");
        int tryX = random.Next(backLayer.LayerWidth);
        int tryY = random.Next(backLayer.LayerHeight);
        if (mine.isTileClearForMineObjects(tryX, tryY) && !IsLadderDownSpot(mine, tryX, tryY))
        {
            Monitor.Log($"{prefix}: rolled {roll:F3} vs SpawnChance {spawnChance:F3} -> shaft OPEN at ({tryX},{tryY})", LogLevel.Trace);
            mine.modData[ShaftPlacedKey] = "true";
            mine.createLadderDown(tryX, tryY, forceShaft: true);
            return;
        }

        Point? rock = PickBreakableStone(mine, random, exclude: null);
        if (rock is Point hidden)
        {
            mine.modData[ShaftRockKey] = $"{hidden.X},{hidden.Y}";
            Monitor.Log($"{prefix}: rolled {roll:F3} vs SpawnChance {spawnChance:F3} -> random tile ({tryX},{tryY}) not clear, shaft HIDDEN under rock at ({hidden.X},{hidden.Y})", LogLevel.Trace);
        }
        else
        {
            Monitor.Log($"{prefix}: rolled {roll:F3} vs SpawnChance {spawnChance:F3} -> random tile ({tryX},{tryY}) not clear and no breakable rocks on the floor, no shaft", LogLevel.Trace);
        }
    }

    internal static void OnStoneBroken(MineShaft mine, int x, int y, bool ladderExistedBefore)
    {
        if (!Config.Enabled || mine.modData.ContainsKey(ShaftPlacedKey))
            return;
        if (!mine.modData.TryGetValue(ShaftRockKey, out string? hiddenAt) || hiddenAt != $"{x},{y}")
            return;

        bool thisRockGaveTheLadder = !ladderExistedBefore && mine.ladderHasSpawned;
        if (thisRockGaveTheLadder)
        {
            Random random = Utility.CreateDaySaveRandom(mine.mineLevel, x * 1000 + y, RandomSalt);
            Point? next = PickBreakableStone(mine, random, exclude: new Point(x, y));
            if (next is Point moved)
            {
                mine.modData[ShaftRockKey] = $"{moved.X},{moved.Y}";
                Monitor.Log($"[RockShaft] floor={mine.mineLevel}: rock ({x},{y}) gave the ladder, so the shaft moved to rock ({moved.X},{moved.Y})", LogLevel.Trace);
            }
            else
            {
                mine.modData.Remove(ShaftRockKey);
                Monitor.Log($"[RockShaft] floor={mine.mineLevel}: rock ({x},{y}) gave the ladder and no other rocks are left, so this floor gets no shaft", LogLevel.Trace);
            }
            return;
        }

        mine.modData.Remove(ShaftRockKey);
        mine.modData[ShaftPlacedKey] = "true";
        Monitor.Log($"[RockShaft] floor={mine.mineLevel}: hidden shaft revealed at broken rock ({x},{y}) (floor has ladder: {mine.ladderHasSpawned})", LogLevel.Trace);
        mine.createLadderDown(x, y, forceShaft: true);
    }

    private static bool IsLadderDownSpot(MineShaft mine, int x, int y)
    {
        var ladderDownSpots = (NetPointDictionary<bool, NetBool>)MineShaftMembers.CreateLadderDownEvent.GetValue(mine)!;
        return ladderDownSpots.ContainsKey(new Point(x, y));
    }

    private static Point? PickBreakableStone(MineShaft mine, Random random, Point? exclude)
    {
        var stones = new List<Point>();
        foreach (KeyValuePair<Vector2, StardewValley.Object> pair in mine.objects.Pairs)
        {
            var tile = new Point((int)pair.Key.X, (int)pair.Key.Y);
            if (pair.Value.IsBreakableStone() && tile != exclude)
                stones.Add(tile);
        }

        return stones.Count == 0 ? null : stones[random.Next(stones.Count)];
    }
}

[HarmonyPatch(typeof(MineShaft), "populateLevel")]
internal static class RockShaftPopulateLevelPatch
{
    [HarmonyPostfix]
    private static void Postfix(MineShaft __instance)
    {
        try
        {
            RockShaftPatch.DecideFloorShaft(__instance);
        }
        catch (Exception ex)
        {
            RockShaftPatch.Monitor.Log($"[RockShaft] deciding floor {__instance.mineLevel}'s shaft failed; this floor just gets no shaft: {ex}", LogLevel.Error);
        }
    }
}

[HarmonyPatch(typeof(MineShaft), nameof(MineShaft.checkStoneForItems))]
internal static class RockShaftCheckStonePatch
{
    [HarmonyPrefix]
    private static void Prefix(MineShaft __instance, out bool __state)
    {
        __state = __instance.ladderHasSpawned;
    }

    [HarmonyPostfix]
    private static void Postfix(MineShaft __instance, int x, int y, bool __state)
    {
        try
        {
            RockShaftPatch.OnStoneBroken(__instance, x, y, __state);
        }
        catch (Exception ex)
        {
            RockShaftPatch.Monitor.Log($"[RockShaft] handling broken rock ({x},{y}) on floor {__instance.mineLevel} failed: {ex}", LogLevel.Error);
        }
    }
}
