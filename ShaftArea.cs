using StardewValley.Locations;

namespace BetterShafts;

// Public: ModConfig.Normal/Dangerous are public Dictionary<ShaftBiome, BiomeOverride> properties,
// which requires the key type to be at least as accessible as the containing property.
public enum ShaftBiome
{
    Rocky,      // getMineArea() 0, plus the rare 10 sub-case (floors 11-29 quarry edge case) — folded in
    Frost,      // getMineArea() 40 (floors 40-79)
    Lava,       // getMineArea() 80 (floors 80-119)
    SkullCavern // getMineArea() 121 (floors 121+)
}

// Resolved biome + whether the save-wide "Danger In The Mines" Qi board perk is currently active
// (GetAdditionalDifficulty() > 0 — a save-wide toggle, NOT per-floor, and distinct from
// mustKillAllMonstersToAdvance()/infested floors, which is unrelated and keeps behaving as it
// always has: ShaftSpawnPatch already skips the roll entirely on those floors).
internal readonly record struct ShaftArea(ShaftBiome Biome, bool Dangerous)
{
    // Skull Cavern always uses its own settings. For the Regular Mines, the one and only priority
    // rule: a bucket's own Settings apply only if its UseOverride is on; otherwise config.General
    // applies. No "last edited wins" ambiguity — this is deterministic.
    internal ShaftSettings GetSettings(ModConfig config)
    {
        if (Biome == ShaftBiome.SkullCavern)
            return Dangerous ? config.SkullCavernDangerous : config.SkullCavern;

        BiomeOverride bucket = (Dangerous ? config.Dangerous : config.Normal)[Biome];
        return bucket.UseOverride ? bucket.Settings : config.General;
    }

    // "Rocky", "RockyDangerous", "Frost", ... — the single naming convention shared by logging,
    // the tinted-asset name, and the tilesheet ID (see ShaftTileSheets), so they can't drift apart.
    public override string ToString() => Dangerous ? $"{Biome}Dangerous" : Biome.ToString();
}

internal static class ShaftAreaResolver
{
    internal static ShaftArea Resolve(MineShaft mine)
    {
        int mineArea = mine.getMineArea();
        // A quarry floor reports 77377 at any depth (even if a level is passed in), so its biome has
        // to come from the floor number.
        if (mineArea == MineShaft.quarryMineShaft)
            mineArea = QuarryFloorArea(mine.mineLevel);

        ShaftBiome biome = mineArea switch
        {
            40 => ShaftBiome.Frost,
            80 => ShaftBiome.Lava,
            121 => ShaftBiome.SkullCavern,
            _ => ShaftBiome.Rocky
        };
        bool dangerous = mine.GetAdditionalDifficulty() > 0;
        return new ShaftArea(biome, dangerous);
    }

    // The same floor ranges getMineArea() uses for non-quarry floors. Level 77377 (the Quarry Mine
    // itself) is above both, so it falls through to Rocky.
    private static int QuarryFloorArea(int mineLevel) => mineLevel switch
    {
        >= 80 and <= 120 => 80,
        >= 40 and < 80 => 40,
        _ => 0
    };
}
