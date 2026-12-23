namespace BetterShafts;

public class ShaftSettings
{
    // Chance that a ladder-down opportunity becomes a shaft instead of a normal ladder.
    public double SpawnChance { get; set; }

    // Range of floors a shaft drops the player, before the "double" roll below.
    public int MinSkip { get; set; }
    public int MaxSkip { get; set; }

    // Chance the skip distance is boosted (roughly doubled) for a longer fall.
    public double DoubleSkipChance { get; set; }

    // HP lost per floor skipped when jumping down a shaft (fall damage is never fatal).
    public float FallDamageMultiplier { get; set; }

    // When CheckpointEnabled, a shaft's fall can never cross a floor that's a multiple of
    // CheckpointInterval — e.g. with 20, a fall starting on floor 19 stops at floor 20 even if
    // the roll would have gone further. This is a fixed per-area setting (not exposed as a GMCM
    // slider) — toggle it with the checkbox; change the interval itself by editing config.json.
    public bool CheckpointEnabled { get; set; }
    public int CheckpointInterval { get; set; }
}

// A Regular Mines biome+danger bucket's settings, with an explicit switch for whether they're
// actually used. UseOverride=false: ShaftArea.GetSettings ignores Settings entirely and returns
// ModConfig.General instead. UseOverride=true: Settings is used as-is. This is the one and only
// priority rule — there is no "last edited wins": General always applies unless a bucket's own
// UseOverride is on. Skull Cavern has no BiomeOverride: it never uses General (see
// ModConfig.SkullCavern).
public class BiomeOverride
{
    public bool UseOverride { get; set; }
    public ShaftSettings Settings { get; set; } = new();
}

public class ModConfig
{
    public const int CurrentVersion = 5;
    public int ConfigVersion { get; set; }

    // Master on/off switch — the one setting that's genuinely mod-wide rather than per-biome.
    // When false, every patch falls through to vanilla behavior entirely (see the `Config.Enabled`
    // guard at the top of each Prefix).
    public bool Enabled { get; set; } = true;

    // The baseline every Regular Mines biome/danger bucket (Rocky/Frost/Lava) uses unless its own
    // UseOverride is on (see BiomeOverride above). A real stored value, not a UI convenience —
    // this is what "General" on the GMCM root page actually reads and writes. Never applies to
    // Skull Cavern.
    public ShaftSettings General { get; set; } = Default(checkpointInterval: 20);

    // One BiomeOverride per Regular Mines biome (Rocky/Frost/Lava), keyed by ShaftBiome — same
    // Dictionary<enum, value> convention as SmithYourself's UpgradeMaterials/RepeatMinigameAmounts
    // and EnchantedGalaxyWeapons' AllowedWeapons. Dangerous holds the same 3 biomes' overrides for
    // when the "Danger In The Mines" Qi board perk is active. All default to UseOverride=false
    // (i.e. General applies) on a fresh install. No SkullCavern key: see below.
    public Dictionary<ShaftBiome, BiomeOverride> Normal { get; set; } = DefaultBucket();
    public Dictionary<ShaftBiome, BiomeOverride> Dangerous { get; set; } = DefaultBucket();

    // Skull Cavern's own settings, always used there — General is for the Regular Mines only, so
    // there's no override switch. Its checkpoint interval counts Skull Cavern's own floor numbers
    // (floor 1 = mine level 121), see EnterMineShaftPatch.
    public ShaftSettings SkullCavern { get; set; } = Default(checkpointInterval: 100);
    public ShaftSettings SkullCavernDangerous { get; set; } = Default(checkpointInterval: 100);

    // Vanilla values (0.2 / 3-8 / 0.1 / 3) match Skull Cavern's own hardcoded shaft chance, used
    // as the default for General, Skull Cavern, and every override's starting point (before it's
    // ever turned on). CheckpointInterval defaults to 20 for the Regular Mines and 100 for Skull
    // Cavern.
    private static Dictionary<ShaftBiome, BiomeOverride> DefaultBucket() => new()
    {
        [ShaftBiome.Rocky] = new BiomeOverride { Settings = Default(checkpointInterval: 20) },
        [ShaftBiome.Frost] = new BiomeOverride { Settings = Default(checkpointInterval: 20) },
        [ShaftBiome.Lava] = new BiomeOverride { Settings = Default(checkpointInterval: 20) }
    };

    private static ShaftSettings Default(int checkpointInterval) => new()
    {
        SpawnChance = 0.2,
        MinSkip = 3,
        MaxSkip = 8,
        DoubleSkipChance = 0.1,
        FallDamageMultiplier = 3f,
        CheckpointEnabled = true,
        CheckpointInterval = checkpointInterval
    };
}
