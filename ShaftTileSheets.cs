using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Locations;

namespace BetterShafts;

// Runtime-colored shaft hole art for every non-Skull-Cavern floor. Skull Cavern keeps drawing
// from vanilla's own mine_desert tileset at index 174, untouched (see DoCreateLadderDownPatch).
// xTile's Tile/StaticTile have no color field, so recoloring a map tile means recoloring the
// texture before a tilesheet ever loads it — done via SMAPI AssetRequested/LoadFrom on one virtual
// asset per floor tileset (mine, mine_frost_dark, mine_slime_dangerous, ...).
//
// The colors are NOT hardcoded per biome. They're read from the floor's own tileset: every mine
// tileset has vanilla's ladder-down tile at index 173, which is a ladder standing in a hole drawn
// in that tileset's own palette. Masking out the ladder's rails and rungs leaves just the hole's
// pixels; their dark/mid/light tones (luminance percentiles) become a 3-stop gradient that
// assets/shaft.png's own shading is mapped onto (its darkest pixel -> the hole's pit color,
// brightest -> the hole's rim color). This replaced a fixed-tint-per-biome approach that went
// through five rounds of retuning without ever matching the floors — a single tint scaled by
// brightness can't reproduce a pit that's near-black navy with a white rim (Frost), and it missed
// every tileset it didn't list (the _dark and _dark_dangerous ones on floors 30-39/70-79/110-119).
// Sampling from the tileset covers all 14 vanilla floor tilesets, Quarry/Slime sub-areas, and any
// recolor mod that edits them, with no per-biome table to keep in sync.
//
// Verified by rendering every vanilla tileset's full 5.tmx layout with the mapped hole and
// viewing them at gameplay scale — see CLAUDE.md for the preview tooling.
internal static class ShaftTileSheets
{
    private const string SourceAssetPath = "assets/shaft.png";
    private const string TileSheetIdPrefix = "z_BetterShafts.ShaftTile.";
    private const string VanillaMinesFolder = "Maps/Mines/";

    private const int TileSize = 16;
    private const int LadderTileIndex = 173;

    // Pixel layout of the ladder inside tile 173, identical across all 14 vanilla mine tilesets
    // (checked on a zoomed pixel grid): two vertical rails, and two rungs each with a shaded row
    // under it. Everything outside these is the hole itself (pit, side edges, bottom rim).
    private static readonly int[] LadderRailColumns = { 2, 3, 12, 13 };
    private const int LadderRailLastRow = 12;
    private static readonly int[] LadderRungRows = { 3, 4, 8, 9 };
    private const int LadderRungFirstColumn = 1;
    private const int LadderRungLastColumn = 14;

    private const byte OpaqueAlphaThreshold = 200;
    private const int MinimumHolePixels = 32;
    private const float DarkPercentile = 0.03f;
    private const float MidPercentile = 0.5f;
    private const float LightPercentile = 0.97f;

    // Tilesets whose own ladder hole doesn't match their floor, so sampling it gives the wrong
    // colors. Keyed by tileset file name (lowercase). mine_frost_dark_dangerous reuses
    // mine_frost_dark's saturated-blue hole art almost unchanged (26 of 256 pixels differ) on a
    // completely redrawn pale ice-brick floor — vanilla's own ladder there clashes the same way.
    // This palette (pit, mid, rim) was picked from rendered candidates against that brick floor;
    // the rim is the brick floor's own lightest tone.
    private static readonly IReadOnlyDictionary<string, HolePalette> PaletteOverrides =
        new Dictionary<string, HolePalette>(StringComparer.OrdinalIgnoreCase)
        {
            ["mine_frost_dark_dangerous"] = new HolePalette(new Color(1, 34, 34), new Color(40, 80, 110), new Color(160, 211, 221)),
        };

    private readonly record struct HolePalette(Color Dark, Color Mid, Color Light);

    // Tileset name -> the content asset it was actually loaded from, recorded when a shaft
    // tilesheet is created so AssetRequested can find the texture to sample again later.
    private static readonly Dictionary<string, string> TilesetAssetByName = new(StringComparer.OrdinalIgnoreCase);

    private static IMonitor Monitor = null!;

    // "mine_frost_dark" from "Maps\Mines\mine_frost_dark" or the map file's relative "mine".
    internal static string TilesetName(MineShaft mine)
    {
        string imageSource = mine.map.TileSheets[0].ImageSource.Replace('\\', '/');
        int lastSlash = imageSource.LastIndexOf('/');
        return lastSlash >= 0 ? imageSource[(lastSlash + 1)..] : imageSource;
    }

    internal static void RememberTilesetAsset(MineShaft mine)
    {
        string imageSource = mine.map.TileSheets[0].ImageSource.Replace('\\', '/');
        string assetName = imageSource.Contains('/') ? imageSource : VanillaMinesFolder + imageSource;
        TilesetAssetByName[TilesetName(mine)] = assetName;
    }

    internal static string AssetName(IManifest manifest, string tilesetName) =>
        $"Mods/{manifest.UniqueID}/ShaftTile/{tilesetName}";

    internal static string TileSheetId(string tilesetName) => TileSheetIdPrefix + tilesetName;

    // True only for a tilesheet ID this class itself created — used by CheckActionShaftPatch to
    // recognize a shaft tile without false-positiving on another tilesheet's own index-0 tile.
    internal static bool IsShaftTileSheetId(string? tileSheetId) =>
        tileSheetId != null && tileSheetId.StartsWith(TileSheetIdPrefix, StringComparison.Ordinal);

    internal static void RegisterAssetRequested(IModHelper helper, IManifest manifest, IMonitor monitor)
    {
        Monitor = monitor;
        string prefix = AssetName(manifest, "");
        helper.Events.Content.AssetRequested += (_, e) =>
        {
            string requested = e.Name.BaseName.Replace('\\', '/');
            if (!requested.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return;

            string tilesetName = requested[prefix.Length..];
            if (tilesetName.Length == 0)
                return;

            // A fresh Texture2D every time: SMAPI's LoadFrom takes ownership and must not be
            // handed a cached instance. It's 256 pixels, and this only runs once per tileset
            // per session (plus after a cache invalidation).
            e.LoadFrom(() => BuildHoleTexture(helper, tilesetName), AssetLoadPriority.Low);
        };
    }

    private static Texture2D BuildHoleTexture(IModHelper helper, string tilesetName)
    {
        Texture2D source = helper.ModContent.Load<Texture2D>(SourceAssetPath);
        var pixels = new Color[source.Width * source.Height];
        source.GetData(pixels);

        HolePalette? palette = GetPalette(helper, tilesetName);
        if (palette is HolePalette holePalette)
            MapOntoPalette(pixels, holePalette);

        var result = new Texture2D(Game1.graphics.GraphicsDevice, source.Width, source.Height);
        result.SetData(pixels);
        return result;
    }

    private static HolePalette? GetPalette(IModHelper helper, string tilesetName)
    {
        if (PaletteOverrides.TryGetValue(tilesetName, out HolePalette overridden))
        {
            Monitor.Log($"[ShaftTileSheets] {tilesetName}: using fixed palette override {Describe(overridden)}", LogLevel.Trace);
            return overridden;
        }

        string assetName = TilesetAssetByName.TryGetValue(tilesetName, out string? remembered)
            ? remembered
            : VanillaMinesFolder + tilesetName;

        try
        {
            Texture2D tileset = helper.GameContent.Load<Texture2D>(assetName);
            HolePalette? sampled = SampleHolePalette(tileset);
            if (sampled is HolePalette found)
            {
                Monitor.Log($"[ShaftTileSheets] {tilesetName}: sampled hole palette from '{assetName}' tile {LadderTileIndex}: {Describe(found)}", LogLevel.Trace);
                return found;
            }

            Monitor.Log($"[ShaftTileSheets] {tilesetName}: '{assetName}' has no usable hole at tile {LadderTileIndex}; drawing the shaft uncolored.", LogLevel.Warn);
        }
        catch (Exception ex)
        {
            Monitor.Log($"[ShaftTileSheets] {tilesetName}: couldn't load tileset '{assetName}' to sample colors; drawing the shaft uncolored. {ex.Message}", LogLevel.Warn);
        }

        return null;
    }

    private static HolePalette? SampleHolePalette(Texture2D tileset)
    {
        int columns = tileset.Width / TileSize;
        int tileX = LadderTileIndex % columns * TileSize;
        int tileY = LadderTileIndex / columns * TileSize;
        if (columns == 0 || tileY + TileSize > tileset.Height)
            return null;

        var tilePixels = new Color[TileSize * TileSize];
        tileset.GetData(0, new Rectangle(tileX, tileY, TileSize, TileSize), tilePixels, 0, tilePixels.Length);

        var holePixels = new List<Color>();
        for (int y = 0; y < TileSize; y++)
        {
            for (int x = 0; x < TileSize; x++)
            {
                bool isRail = Array.IndexOf(LadderRailColumns, x) >= 0 && y <= LadderRailLastRow;
                bool isRung = Array.IndexOf(LadderRungRows, y) >= 0 && x >= LadderRungFirstColumn && x <= LadderRungLastColumn;
                Color pixel = tilePixels[y * TileSize + x];
                if (!isRail && !isRung && pixel.A > OpaqueAlphaThreshold)
                    holePixels.Add(pixel);
            }
        }

        if (holePixels.Count < MinimumHolePixels)
            return null;

        holePixels.Sort((a, b) => Luminance(a).CompareTo(Luminance(b)));
        Color AtPercentile(float percentile) => holePixels[(int)MathF.Floor((holePixels.Count - 1) * percentile)];
        return new HolePalette(AtPercentile(DarkPercentile), AtPercentile(MidPercentile), AtPercentile(LightPercentile));
    }

    // Maps each source pixel's brightness (its max channel, normalized across the source's own
    // opaque range) onto dark -> mid -> light. Alpha is untouched, so the hole's shape survives.
    private static void MapOntoPalette(Color[] pixels, HolePalette palette)
    {
        float sourceMin = 1f;
        float sourceMax = 0f;
        foreach (Color pixel in pixels)
        {
            if (pixel.A == 0)
                continue;
            float brightness = Brightness(pixel);
            sourceMin = Math.Min(sourceMin, brightness);
            sourceMax = Math.Max(sourceMax, brightness);
        }

        float sourceRange = sourceMax - sourceMin;
        if (sourceRange <= 0f)
            return;

        for (int i = 0; i < pixels.Length; i++)
        {
            Color pixel = pixels[i];

            // The game draws with premultiplied alpha (BlendState.AlphaBlend: src.rgb + dst * (1 - src.a)),
            // so a pixel with alpha 0 but non-zero RGB is ADDED onto the floor. Recoloring the
            // corner cutouts was exactly what showed up in-game as colored square corners.
            if (pixel.A == 0)
            {
                pixels[i] = Color.Transparent;
                continue;
            }

            float position = Math.Clamp((Brightness(pixel) - sourceMin) / sourceRange, 0f, 1f);
            Color mapped = position < 0.5f
                ? Lerp(palette.Dark, palette.Mid, position * 2f)
                : Lerp(palette.Mid, palette.Light, (position - 0.5f) * 2f);
            pixels[i] = new Color(mapped.R, mapped.G, mapped.B, pixel.A);
        }
    }

    private static float Brightness(Color pixel) => Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) / 255f;

    private static float Luminance(Color pixel) => 0.299f * pixel.R + 0.587f * pixel.G + 0.114f * pixel.B;

    private static Color Lerp(Color from, Color to, float amount) => new(
        (int)MathF.Round(from.R + (to.R - from.R) * amount),
        (int)MathF.Round(from.G + (to.G - from.G) * amount),
        (int)MathF.Round(from.B + (to.B - from.B) * amount));

    private static string Describe(HolePalette palette) =>
        $"dark=({palette.Dark.R},{palette.Dark.G},{palette.Dark.B}) mid=({palette.Mid.R},{palette.Mid.G},{palette.Mid.B}) light=({palette.Light.R},{palette.Light.G},{palette.Light.B})";
}
