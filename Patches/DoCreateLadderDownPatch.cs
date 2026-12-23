using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Locations;
using xTile.Dimensions;
using xTile.Layers;
using xTile.Tiles;

namespace BetterShafts.Patches;

// Full replacement of MineShaft.doCreateLadderDown (the private handler that fires when
// createLadderDownEvent[point] is set — see ShaftSpawnPatch). Vanilla always draws shaft tiles
// (index 174) from base.map.TileSheets[0], the current floor's own tileset. Outside Skull
// Cavern that tileset is mine.png/mine_frost(_dark).png/mine_lava(_dark).png — none of them have
// shaft art at index 174 (verified by cropping index 174 out of each: all blank/transparent;
// only mine_desert.png has the actual hole graphic there). So a Regular Mines shaft was
// previously being written correctly but rendering as nothing.
//
// Fix: outside Skull Cavern, draw shafts from a small custom tilesheet (assets/shaft.png — just
// the 16x16 hole graphic, registered as a dedicated 1x1 tile sheet, recolored to match the
// floor's own tileset — see ShaftTileSheets) on the map at runtime, drawn at index 0 on that sheet. CheckActionShaftPatch reads the raw tile
// back off the map to recognize it as a shaft, so it's kept in sync with the tilesheet/index used
// here. Skull Cavern's own drawing is untouched (vanilla tileset, index 174). The shaft drawing
// itself lives in ShaftTiles, which also redraws and removes shafts.
//
// ladderHasSpawned: set only by the ladder branch, exactly like vanilla — never for a shaft, in
// any biome. A Regular Mines shaft can appear before the floor's ladder (RockShaftPatch reveals it
// from a rock), and vanilla's stone-break roll only creates the ladder while this flag is false,
// so setting it for a shaft would stop the floor from ever getting its ladder.
[HarmonyPatch(typeof(MineShaft), "doCreateLadderDown")]
internal static class DoCreateLadderDownPatch
{
    internal static IMonitor Monitor = null!;
    internal static ModConfig Config = null!;

    [HarmonyPrefix]
    private static bool Prefix(MineShaft __instance, Point point, bool shaft)
    {
        if (!Config.Enabled)
            return true;

        try
        {
            __instance.updateMap();
            int x = point.X;
            int y = point.Y;
            Layer buildingsLayer = __instance.map.RequireLayer("Buildings");

            if (shaft)
            {
                ShaftTiles.Draw(__instance, point);
            }
            else
            {
                __instance.ladderHasSpawned = true;
                buildingsLayer.Tiles[x, y] = new StaticTile(buildingsLayer, __instance.map.TileSheets[0], BlendMode.Alpha, 173);
            }

            if (Game1.player.currentLocation == __instance)
            {
                Game1.player.TemporaryPassableTiles.Add(new Microsoft.Xna.Framework.Rectangle(x * 64, y * 64, 64, 64));
            }

            return false; // skip original — fully replicated above
        }
        catch (Exception ex)
        {
            Monitor.Log($"[DoCreateLadderDown] Prefix threw — falling back to vanilla so the player isn't stuck: {ex}", LogLevel.Error);
            return true; // let the original vanilla method run instead
        }
    }
}
