using BetterShafts.Patches;
using Microsoft.Xna.Framework;
using Netcode;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Locations;
using StardewValley.Network;
using xTile.Dimensions;
using xTile.Layers;
using xTile.Tiles;

namespace BetterShafts;

// The one place that puts shaft tiles on a mine floor's map, redraws them and removes them.
internal static class ShaftTiles
{
    private const string BuildingsLayerId = "Buildings";
    private const int VanillaShaftTileIndex = 174;
    private const int HoleSheetTileIndex = 0;

    internal static IMonitor Monitor = null!;
    internal static IManifest Manifest = null!;
    internal static ModConfig Config = null!;

    // Skull Cavern draws exactly like vanilla (its own tileset has the art). Everywhere else uses
    // the hole sheet matching the tileset the floor has *right now* (see ShaftTileSheets).
    internal static void Draw(MineShaft mine, Point point)
    {
        Layer buildingsLayer = mine.map.RequireLayer(BuildingsLayerId);
        bool inSkullCavern = ShaftAreaResolver.Resolve(mine).Biome == ShaftBiome.SkullCavern;

        buildingsLayer.Tiles[point.X, point.Y] = inSkullCavern
            ? new StaticTile(buildingsLayer, mine.map.TileSheets[0], BlendMode.Alpha, VanillaShaftTileIndex)
            : new StaticTile(buildingsLayer, GetOrAddShaftTileSheet(mine), BlendMode.Alpha, HoleSheetTileIndex);
    }

    // Redraws every shaft the floor has. Needed because in multiplayer a joining farmhand receives
    // createLadderDownEvent before mapImageSource, so a shaft can be drawn while the map still has
    // its default tileset.
    internal static void Refresh(MineShaft mine)
    {
        if (!Config.Enabled || MineShaftMembers.CreateLadderDownEvent == null)
            return;

        try
        {
            var shafts = new List<Point>();
            foreach (KeyValuePair<Point, bool> spot in LadderDownSpots(mine).Pairs)
            {
                if (spot.Value)
                    shafts.Add(spot.Key);
            }
            if (shafts.Count == 0)
                return;

            mine.updateMap();
            foreach (Point shaft in shafts)
                Draw(mine, shaft);
        }
        catch (Exception ex)
        {
            Monitor.Log($"[ShaftTiles] redrawing floor {mine.mineLevel}'s shafts failed: {ex}", LogLevel.Error);
        }
    }

    // Used when the mod is switched off mid-floor: no Regular Mines shaft, open or hidden, is left
    // behind. Skull Cavern's shafts are vanilla and stay. Ladders are never touched.
    internal static void RemoveRegularShafts(MineShaft mine)
    {
        try
        {
            if (ShaftAreaResolver.Resolve(mine).Biome == ShaftBiome.SkullCavern)
                return;

            Layer buildingsLayer = mine.map.RequireLayer(BuildingsLayerId);
            for (int x = 0; x < buildingsLayer.LayerWidth; x++)
            {
                for (int y = 0; y < buildingsLayer.LayerHeight; y++)
                    ClearIfHole(buildingsLayer, new Point(x, y));
            }

            // Shared state is the host's to change. Removing the entries also stops a farmhand who
            // joins later from replaying them.
            if (!Game1.IsMasterGame)
                return;

            mine.modData.Remove(RockShaftPatch.ShaftRockKey);
            mine.modData.Remove(RockShaftPatch.ShaftPlacedKey);

            if (MineShaftMembers.CreateLadderDownEvent == null)
                return;

            NetPointDictionary<bool, NetBool> spots = LadderDownSpots(mine);
            var shafts = new List<Point>();
            foreach (KeyValuePair<Point, bool> spot in spots.Pairs)
            {
                if (spot.Value)
                    shafts.Add(spot.Key);
            }
            foreach (Point shaft in shafts)
                spots.Remove(shaft);
        }
        catch (Exception ex)
        {
            Monitor.Log($"[ShaftTiles] removing floor {mine.mineLevel}'s shafts failed: {ex}", LogLevel.Error);
        }
    }

    // Subscribes to a new floor's net fields. Must run after vanilla's own subscriptions, so that
    // the new tileset is already on the map when the shafts are redrawn.
    internal static void Watch(MineShaft mine)
    {
        mine.mapImageSource.fieldChangeEvent += (_, _, _) => Refresh(mine);

        if (MineShaftMembers.CreateLadderDownEvent == null)
            return;

        // Fires on farmhands when the host removes a shaft.
        LadderDownSpots(mine).OnValueRemoved += (point, wasShaft) =>
        {
            Layer? buildingsLayer = mine.map?.GetLayer(BuildingsLayerId);
            if (wasShaft && buildingsLayer != null)
                ClearIfHole(buildingsLayer, point);
        };
    }

    private static NetPointDictionary<bool, NetBool> LadderDownSpots(MineShaft mine) =>
        (NetPointDictionary<bool, NetBool>)MineShaftMembers.CreateLadderDownEvent.GetValue(mine)!;

    private static void ClearIfHole(Layer buildingsLayer, Point point)
    {
        Tile? tile = buildingsLayer.Tiles[point.X, point.Y];
        if (tile != null && ShaftTileSheets.IsShaftTileSheetId(tile.TileSheet?.Id))
            buildingsLayer.Tiles[point.X, point.Y] = null;
    }

    private static TileSheet GetOrAddShaftTileSheet(MineShaft mine)
    {
        // Keyed by the floor's actual tileset (mine, mine_frost_dark_dangerous, mine_slime, ...),
        // which already reflects biome, danger, dark floors and Quarry/Slime sub-areas.
        string tilesetName = ShaftTileSheets.TilesetName(mine);
        string id = ShaftTileSheets.TileSheetId(tilesetName);

        TileSheet? existing = mine.map.GetTileSheet(id);
        if (existing != null)
            return existing;

        ShaftTileSheets.RememberTilesetAsset(mine);
        string imageSource = ShaftTileSheets.AssetName(Manifest, tilesetName);
        var tileSheet = new TileSheet(id, mine.map, imageSource, new Size(1, 1), new Size(16, 16));
        mine.map.AddTileSheet(tileSheet);
        Game1.mapDisplayDevice.LoadTileSheet(tileSheet);
        return tileSheet;
    }
}
