using CrewmeleonRedrawn.GameMode;
using HarmonyLib;
using MiraAPI.GameModes;

namespace CrewmeleonRedrawn.Patches;

[HarmonyPatch(typeof(GameStartManager))]
public static class GameStartManagerPatch
{
    private static bool ShouldAllowAnyPlayerCount =>
        CustomGameModeManager.ActiveMode is ChameleonGameMode
        && ChameleonOptions.Gameplay.AllowAnyPlayerCount.Value;

    [HarmonyPatch(nameof(GameStartManager.Update))]
    [HarmonyPrefix]
    public static void UpdatePrefix(GameStartManager __instance)
    {
        if (CustomGameModeManager.ActiveMode is ChameleonGameMode)
            __instance.MinPlayers = ChameleonOptions.Gameplay.AllowAnyPlayerCount.Value ? 1 : 4;
    }

    [HarmonyPatch(nameof(GameStartManager.BeginGame))]
    [HarmonyPrefix]
    public static void BeginGamePrefix(GameStartManager __instance)
    {
        if (ShouldAllowAnyPlayerCount)
            __instance.MinPlayers = 1;
    }

    [HarmonyPatch(nameof(GameStartManager.ReallyBegin))]
    [HarmonyPrefix]
    public static void ReallyBeginPrefix(GameStartManager __instance)
    {
        if (ShouldAllowAnyPlayerCount)
            __instance.MinPlayers = 1;
    }
}
