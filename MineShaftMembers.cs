using System.Reflection;
using HarmonyLib;
using StardewModdingAPI;
using StardewValley.Locations;

namespace BetterShafts;

// The private MineShaft members this mod reaches by name. AccessTools returns null on a miss
// instead of throwing, so they're resolved once at startup and each miss is logged then, rather than
// surfacing as a NullReferenceException the first time a shaft is used.
internal static class MineShaftMembers
{
    internal static FieldInfo CreateLadderDownEvent = null!;
    internal static FieldInfo LastLevelsDownFallen = null!;
    internal static FieldInfo DeepestDesertFestivalLevel = null!;
    internal static MethodInfo AfterFall = null!;

    internal static void Resolve(IMonitor monitor)
    {
        CreateLadderDownEvent = Field(monitor, "createLadderDownEvent");
        LastLevelsDownFallen = Field(monitor, "lastLevelsDownFallen");
        DeepestDesertFestivalLevel = Field(monitor, "deepestLevelOnCurrentDesertFestivalRun");

        AfterFall = AccessTools.Method(typeof(MineShaft), "afterFall");
        if (AfterFall == null)
            WarnMissing(monitor, "afterFall");
    }

    private static FieldInfo Field(IMonitor monitor, string name)
    {
        FieldInfo field = AccessTools.Field(typeof(MineShaft), name);
        if (field == null)
            WarnMissing(monitor, name);
        return field!;
    }

    private static void WarnMissing(IMonitor monitor, string name) =>
        monitor.Log($"Couldn't find MineShaft.{name} (did a game update rename it?). Some shaft features will fall back to vanilla or not work.", LogLevel.Warn);
}
