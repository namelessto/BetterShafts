using HarmonyLib;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;

namespace BetterShafts.Patches;

// Full replacement of MineShaft.enterMineShaft() so the skip-distance range and fall
// damage are config-driven instead of the vanilla hardcoded Next(3, 9) / *3 values, with
// Regular Mines and Skull Cavern each using their own configured settings. Every other
// side effect (sounds, fade-to-black, jump, Desert Festival calico egg scoring) is ported
// over unchanged from the decompiled vanilla method.
//
// Two independent clamps can shorten the roll. The first is a hardcoded floor boundary, not a
// config option: Regular Mines and Skull Cavern are the same MineShaft class, distinguished only
// by numeric mineLevel (see getMineArea/GetLevelName in the decompiled source) — floor 121+ *is*
// Skull Cavern generation. So in the Regular Mines, RegularMinesMaxFloor stops a shaft from ever
// landing at 121+, which would silently warp the player into Skull-Cavern-generated territory
// without ever unlocking it. In Skull Cavern, vanilla's own floor-220 protection (mine level 220 =
// Skull Cavern floor 100) is kept as-is: a fall starting below 220 can't go past it.
// CheckpointInterval is new, not a vanilla concept: it stops a fall from crossing *any* multiple
// of the interval, not just one fixed ceiling, so e.g. with 20 a fall from floor 19 stops at floor
// 20 no matter how far the roll would've gone. Floors are counted as the game shows them, so in
// Skull Cavern it counts from Skull Cavern floor 1 (mine level 121), not from the raw mine level —
// otherwise an interval of 100 would stop at Skull Cavern floors 80/180. It's gated by
// CheckpointEnabled (a GMCM checkbox — the interval itself is a fixed per-area value, not a
// user-adjustable slider; change it by editing config.json). Both clamps only ever shorten
// levelsDown, and are applied independently in sequence, so whichever is stricter wins.
[HarmonyPatch(typeof(MineShaft), nameof(MineShaft.enterMineShaft))]
internal static class EnterMineShaftPatch
{
    internal static ModConfig Config = null!;
    internal static IMonitor Monitor = null!;

    private const int RegularMinesMaxFloor = 120;

    // Vanilla enterMineShaft: `if (mineLevel < 220 && mineLevel + levelsDown > 220)`.
    private const int SkullCavernProtectedFloor = 220;

    // Vanilla enterMineShaft: `currentTemporaryInvincibilityDuration = 700`.
    private const int VanillaFallInvincibilityMs = 700;

    [HarmonyPrefix]
    private static bool Prefix(MineShaft __instance)
    {
        if (!Config.Enabled)
            return true;

        // Once true, vanilla must not run too, or the player would get the sounds and fall damage
        // twice. So everything that can fail is done before it's set.
        bool sideEffectsStarted = false;

        try
        {
            ShaftArea area = ShaftAreaResolver.Resolve(__instance);
            ShaftSettings settings = area.GetSettings(Config);

            Random random = Utility.CreateRandom(__instance.mineLevel, Game1.uniqueIDForThisGame, Game1.Date.TotalDays);
            // GMCM's two sliders are independent, so Min can end up above Max; Random.Next throws
            // when its lower bound exceeds its upper bound. Treat the pair as a range either way.
            int minSkip = Math.Min(settings.MinSkip, settings.MaxSkip);
            int maxSkip = Math.Max(settings.MinSkip, settings.MaxSkip);
            int levelsDown = random.Next(minSkip, maxSkip + 1);
            bool doubled = random.NextDouble() < settings.DoubleSkipChance;
            if (doubled)
                levelsDown = levelsDown * 2 - 1;

            int rolledLevelsDown = levelsDown;
            bool inSkullCavern = area.Biome == ShaftBiome.SkullCavern;
            if (inSkullCavern)
            {
                if (__instance.mineLevel < SkullCavernProtectedFloor && __instance.mineLevel + levelsDown > SkullCavernProtectedFloor)
                    levelsDown = SkullCavernProtectedFloor - __instance.mineLevel;
            }
            else if (__instance.mineLevel + levelsDown > RegularMinesMaxFloor)
            {
                levelsDown = RegularMinesMaxFloor - __instance.mineLevel;
            }

            if (settings.CheckpointEnabled && settings.CheckpointInterval > 0)
            {
                int shownFloor = inSkullCavern ? __instance.mineLevel - RegularMinesMaxFloor : __instance.mineLevel;
                int nextCheckpoint = (shownFloor / settings.CheckpointInterval + 1) * settings.CheckpointInterval;
                if (shownFloor + levelsDown > nextCheckpoint)
                    levelsDown = nextCheckpoint - shownFloor;
            }

            int fallDamage = (int)Math.Round(levelsDown * settings.FallDamageMultiplier);
            Monitor.Log(
                $"[EnterShaft] floor={__instance.mineLevel} area={area} rolled {rolledLevelsDown}{(doubled ? " (doubled)" : "")} floors -> {levelsDown} after clamps, landing floor={__instance.mineLevel + levelsDown}, fall damage {fallDamage}",
                LogLevel.Trace);

            var afterFall = (Game1.afterFadeFunction)Delegate.CreateDelegate(
                typeof(Game1.afterFadeFunction), __instance, MineShaftMembers.AfterFall);
            int deepestLevel = (int)MineShaftMembers.DeepestDesertFestivalLevel.GetValue(null)!;
            MineShaftMembers.LastLevelsDownFallen.SetValue(__instance, levelsDown);

            sideEffectsStarted = true;
            DelayedAction.playSoundAfterDelay("fallDown", 800, __instance);
            DelayedAction.playSoundAfterDelay("clubSmash", 1800);
            Game1.player.health = Math.Max(1, Game1.player.health - fallDamage);

            __instance.isFallingDownShaft = true;

            Game1.globalFadeToBlack(afterFall, 0.045f);
            Game1.player.CanMove = false;
            Game1.player.jump();

            // Vanilla: nothing can hurt the player for the first 700 ms of the fall.
            Game1.player.temporarilyInvincible = true;
            Game1.player.temporaryInvincibilityTimer = 0;
            Game1.player.flashDuringThisTemporaryInvincibility = false;
            Game1.player.currentTemporaryInvincibilityDuration = VanillaFallInvincibilityMs;

            // The egg rating is Skull Cavern's own score. Vanilla needs no area check here because it only
            // has shafts there; without one, Regular Mines falls would earn festival prizes.
            if (inSkullCavern && Utility.GetDayOfPassiveFestival("DesertFestival") > 0 && Game1.IsMasterGame)
            {
                int fallLevel = levelsDown + __instance.mineLevel;
                if (fallLevel > deepestLevel && fallLevel / 5 > __instance.mineLevel / 5)
                {
                    Game1.player.team.calicoEggSkullCavernRating.Value += fallLevel / 5 - __instance.mineLevel / 5;
                }
            }

            return false; // skip original — we've fully replicated it above
        }
        catch (Exception ex)
        {
            string outcome = sideEffectsStarted
                ? "the fall had already started, so vanilla is not run on top of it"
                : "falling back to vanilla enterMineShaft so the player isn't stuck";
            Monitor.Log($"[EnterShaft] Prefix threw — {outcome}: {ex}", LogLevel.Error);
            return !sideEffectsStarted;
        }
    }
}
