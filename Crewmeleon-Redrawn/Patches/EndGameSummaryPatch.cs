using CrewmeleonRedrawn.GameMode;
using HarmonyLib;
using MiraAPI.GameModes;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CrewmeleonRedrawn.Patches;

[HarmonyPatch]
public static class EndGameSummaryPatch
{
    [HarmonyPatch(typeof(GameData), nameof(GameData.HandleDisconnect), typeof(PlayerControl), typeof(DisconnectReasons))]
    [HarmonyPrefix]
    public static void HandleDisconnectPrefix([HarmonyArgument(0)] PlayerControl player)
    {
        if (LobbyBehaviour.Instance != null || ChameleonGameModeManager.Instance == null)
            return;

        RoundSummaryTracker.RecordDisconnect(player);
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    [HarmonyPostfix]
    public static void OnGameEndPostfix([HarmonyArgument(0)] EndGameResult endGameResult)
    {
        if (ChameleonGameModeManager.Instance != null || CustomGameModeManager.ActiveMode is ChameleonGameMode)
        {
            RoundSummaryTracker.FinalizeRound(endGameResult);
        }
    }

    [HarmonyPatch(typeof(EndGameManager), nameof(EndGameManager.SetEverythingUp))]
    [HarmonyPostfix]
    public static void SetEverythingUpPostfix(EndGameManager __instance)
    {
        if (CustomGameModeManager.ActiveMode is not ChameleonGameMode || RoundSummaryTracker.LastRoundSummary == null)
            return;

        var summary = RoundSummaryTracker.LastRoundSummary;
        if (__instance == null || __instance.WinText == null)
            return;

        var summaryObj = Object.Instantiate(__instance.WinText.gameObject, __instance.transform);
        summaryObj.name = "CrewmeleonRoleSummary";
        summaryObj.transform.localScale = Vector3.one;

        var summaryTranslator = summaryObj.GetComponent<TextTranslatorTMP>();
        if (summaryTranslator != null)
            Object.Destroy(summaryTranslator);

        var summaryTmp = summaryObj.GetComponent<TMP_Text>();
        summaryTmp.alignment = TextAlignmentOptions.TopLeft;
        summaryTmp.color = Color.white;
        summaryTmp.overflowMode = TextOverflowModes.Overflow;
        summaryTmp.maxVisibleLines = int.MaxValue;
        summaryTmp.margin = Vector4.zero;
        summaryTmp.lineSpacing = 6f;
        summaryTmp.paragraphSpacing = 0f;
        summaryTmp.enableWordWrapping = false;
        summaryTmp.enableAutoSizing = false;
        summaryTmp.fontSize = summary.Players.Count > 10 ? 1.05f : (summary.Players.Count > 6 ? 1.2f : 1.35f);
        summaryTmp.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
        summaryTmp.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        summaryTmp.rectTransform.pivot = new Vector2(0f, 1f);
        summaryTmp.rectTransform.sizeDelta = new Vector2(8f, 6f);
        summaryTmp.text = summary.FormattedRichText;

        var summaryAspect = summaryObj.GetComponent<AspectPosition>() ?? summaryObj.AddComponent<AspectPosition>();
        summaryAspect.Alignment = AspectPosition.EdgeAlignments.LeftTop;
        summaryAspect.DistanceFromEdge = new Vector3(0.25f, 0.25f, -5f);
        summaryAspect.AdjustPosition();
    }
}
