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
// Fix: outside Skull Cavern, draw shafts from a small custom tilesheet (assets/shaft.png — mostly
// transparent, with just the shaft graphic placed at index 174, the same grid slot it occupies in
// mine_desert.png) registered on the map at runtime, still drawn at index 174 so MineShaft.checkAction
// (which switches on the raw tile index regardless of tilesheet) still recognizes it as a shaft.
// Skull Cavern and the ladder (non-shaft) case are untouched, since both already draw correctly
// from the vanilla tileset.
[HarmonyPatch(typeof(MineShaft), "doCreateLadderDown")]
internal static class DoCreateLadderDownPatch
{
    internal static IModHelper Helper = null!;
    internal static IMonitor Monitor = null!;

    private const int SkullCavernArea = 121;
    private const string ShaftTileSheetId = "z_BetterShafts.ShaftTile";

    [HarmonyPrefix]
    private static bool Prefix(MineShaft __instance, Point point, bool shaft)
    {
        try
        {
            __instance.updateMap();
            int x = point.X;
            int y = point.Y;
            Layer buildingsLayer = __instance.map.RequireLayer("Buildings");

            if (shaft)
            {
                bool isSkullCavern = __instance.getMineArea() == SkullCavernArea;
                if (isSkullCavern)
                {
                    buildingsLayer.Tiles[x, y] = new StaticTile(buildingsLayer, __instance.map.TileSheets[0], BlendMode.Alpha, 174);
                }
                else
                {
                    TileSheet shaftTileSheet = GetOrAddShaftTileSheet(__instance);
                    buildingsLayer.Tiles[x, y] = new StaticTile(buildingsLayer, shaftTileSheet, BlendMode.Alpha, 174);
                }

                Monitor.Log(
                    $"[DoCreateLadderDown] ({x},{y}) area={__instance.getMineArea()}: drew shaft using {(isSkullCavern ? "vanilla mine_desert tileset" : "custom BetterShafts tileset")}",
                    LogLevel.Debug);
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

    private static TileSheet GetOrAddShaftTileSheet(MineShaft mine)
    {
        TileSheet? existing = mine.map.GetTileSheet(ShaftTileSheetId);
        if (existing != null)
            return existing;

        string imageSource = Helper.ModContent.GetInternalAssetName("assets/shaft.png").BaseName;
        var tileSheet = new TileSheet(ShaftTileSheetId, mine.map, imageSource, new Size(16, 11), new Size(16, 16));
        mine.map.AddTileSheet(tileSheet);
        Game1.mapDisplayDevice.LoadTileSheet(tileSheet);
        return tileSheet;
    }
}
