using System.Reflection;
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
[HarmonyPatch(typeof(MineShaft), nameof(MineShaft.enterMineShaft))]
internal static class EnterMineShaftPatch
{
    internal static ModConfig Config = null!;
    internal static IMonitor Monitor = null!;

    private const int SkullCavernArea = 121;

    private static readonly FieldInfo LastLevelsDownFallenField =
        AccessTools.Field(typeof(MineShaft), "lastLevelsDownFallen");

    private static readonly FieldInfo DeepestDesertFestivalLevelField =
        AccessTools.Field(typeof(MineShaft), "deepestLevelOnCurrentDesertFestivalRun");

    private static readonly MethodInfo AfterFallMethod =
        AccessTools.Method(typeof(MineShaft), "afterFall");

    [HarmonyPrefix]
    private static bool Prefix(MineShaft __instance)
    {
        try
        {
            bool isSkullCavern = __instance.getMineArea() == SkullCavernArea;
            ShaftSettings settings = isSkullCavern ? Config.SkullCavern : Config.RegularMines;

            DelayedAction.playSoundAfterDelay("fallDown", 800, __instance);
            DelayedAction.playSoundAfterDelay("clubSmash", 1800);

            Random random = Utility.CreateRandom(__instance.mineLevel, Game1.uniqueIDForThisGame, Game1.Date.TotalDays);
            int levelsDown = random.Next(settings.MinSkip, settings.MaxSkip + 1);
            bool doubled = random.NextDouble() < settings.DoubleSkipChance;
            if (doubled)
                levelsDown = levelsDown * 2 - 1;

            int rolledLevelsDown = levelsDown;
            if (__instance.mineLevel < settings.MaxFloor && __instance.mineLevel + levelsDown > settings.MaxFloor)
                levelsDown = settings.MaxFloor - __instance.mineLevel;

            Monitor.Log(
                $"[EnterShaft] floor={__instance.mineLevel} side={(isSkullCavern ? "SkullCavern" : "RegularMines")} "
                + $"rolled levelsDown={rolledLevelsDown}{(doubled ? " (doubled)" : "")} -> clamped {levelsDown}, landing floor={__instance.mineLevel + levelsDown}",
                LogLevel.Debug);

            LastLevelsDownFallenField.SetValue(__instance, levelsDown);

            int fallDamage = (int)Math.Round(levelsDown * settings.FallDamageMultiplier);
            Monitor.Log($"[EnterShaft] fallDamage={fallDamage} (levelsDown={levelsDown} * multiplier={settings.FallDamageMultiplier})", LogLevel.Debug);
            Game1.player.health = Math.Max(1, Game1.player.health - fallDamage);

            __instance.isFallingDownShaft = true;

            var afterFall = (Game1.afterFadeFunction)Delegate.CreateDelegate(
                typeof(Game1.afterFadeFunction), __instance, AfterFallMethod);
            Game1.globalFadeToBlack(afterFall, 0.045f);
            Game1.player.CanMove = false;
            Game1.player.jump();

            if (Utility.GetDayOfPassiveFestival("DesertFestival") > 0 && Game1.IsMasterGame)
            {
                int deepestLevel = (int)DeepestDesertFestivalLevelField.GetValue(null)!;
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
            Monitor.Log($"[EnterShaft] Prefix threw — falling back to vanilla enterMineShaft so the player isn't stuck: {ex}", LogLevel.Error);
            return true; // let the original vanilla method run instead
        }
    }
}
