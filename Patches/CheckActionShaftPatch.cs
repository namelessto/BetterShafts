using HarmonyLib;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using xTile.Layers;
using xTile.Tiles;

namespace BetterShafts.Patches;

// Outside Skull Cavern, DoCreateLadderDownPatch draws a shaft at index 0 on one of this mod's own
// 1x1 per-tileset sheets (see ShaftTileSheets), so vanilla checkAction's switch on tile index 174
// never recognizes it. This Prefix shows vanilla's shaft question for that tile instead, replicating
// vanilla's case 174 body verbatim. Skull Cavern is untouched (vanilla art, vanilla checkAction).
//
// Detection is by tilesheet identity, not raw tile index: index 0 alone can't tell a shaft apart
// from index 0 on some unrelated tilesheet, so the tile's TileSheet.Id must carry this mod's prefix.
[HarmonyPatch(typeof(MineShaft), nameof(MineShaft.checkAction))]
internal static class CheckActionShaftPatch
{
    internal static IMonitor Monitor = null!;
    internal static ModConfig Config = null!;

    private const int ShaftTileIndex = 0;

    [HarmonyPrefix]
    private static bool Prefix(MineShaft __instance, xTile.Dimensions.Location tileLocation, Farmer who, ref bool __result)
    {
        if (!Config.Enabled || !who.IsLocalPlayer)
            return true;

        ShaftArea area = ShaftAreaResolver.Resolve(__instance);
        if (area.Biome == ShaftBiome.SkullCavern)
            return true;

        Layer? buildingsLayer = __instance.map.GetLayer("Buildings");
        Tile? tile = buildingsLayer?.Tiles[tileLocation.X, tileLocation.Y];
        if (tile == null || tile.TileIndex != ShaftTileIndex || !ShaftTileSheets.IsShaftTileSheetId(tile.TileSheet?.Id))
            return true;

        Response[] options = new Response[2]
        {
            new Response("Jump", Game1.content.LoadString("Strings\\Locations:Mines_ShaftJumpIn")).SetHotKey(Keys.Y),
            new Response("Do", Game1.content.LoadString("Strings\\Locations:Mines_DoNothing")).SetHotKey(Keys.Escape)
        };
        __instance.createQuestionDialogue(Game1.content.LoadString("Strings\\Locations:Mines_Shaft"), options, "Shaft");

        __result = true;
        return false; // skip vanilla checkAction — it can't recognize this tile (see header)
    }
}
