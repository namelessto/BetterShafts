namespace BetterShafts;

public class ShaftSettings
{
    // Floor range where a broken-stone ladder chance can become a shaft.
    public int MinFloor { get; set; }
    public int MaxFloor { get; set; }

    // Chance that a ladder-down opportunity becomes a shaft instead of a normal ladder.
    public double SpawnChance { get; set; }

    // Range of floors a shaft drops the player, before the "double" roll below.
    public int MinSkip { get; set; }
    public int MaxSkip { get; set; }

    // Chance the skip distance is boosted (roughly doubled) for a longer fall.
    public double DoubleSkipChance { get; set; }

    // HP lost per floor skipped when jumping down a shaft (fall damage is never fatal).
    public float FallDamageMultiplier { get; set; }
}

public class ModConfig
{
    // Vanilla values (0.2 / 3-8 / 0.1 / 3) match Skull Cavern's own hardcoded shaft chance,
    // used here as the default for both areas.
    public ShaftSettings RegularMines { get; set; } = new()
    {
        MinFloor = 2,
        MaxFloor = 120,
        SpawnChance = 0.2,
        MinSkip = 3,
        MaxSkip = 8,
        DoubleSkipChance = 0.1,
        FallDamageMultiplier = 3f
    };

    public ShaftSettings SkullCavern { get; set; } = new()
    {
        MinFloor = 121,
        MaxFloor = 220,
        SpawnChance = 0.2,
        MinSkip = 3,
        MaxSkip = 8,
        DoubleSkipChance = 0.1,
        FallDamageMultiplier = 3f
    };
}
