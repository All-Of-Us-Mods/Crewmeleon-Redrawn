using System.Globalization;
using CrewmeleonRedrawn.Buttons.Hider;
using CrewmeleonRedrawn.Buttons.Seeker;
using CrewmeleonRedrawn.Components;
using CrewmeleonRedrawn.GameMode;
using CrewmeleonRedrawn.Modifiers;
using CrewmeleonRedrawn.Networking;
using CrewmeleonRedrawn.Roles;
using CrewmeleonRedrawn.States;
using CrewmeleonRedrawn.Utilities;
using HarmonyLib;
using MiraAPI.Hud;
using MiraAPI.Modifiers;
using UnityEngine;

namespace CrewmeleonRedrawn.Patches;

/// <summary>
/// Intercepts slash commands typed in chat before they are broadcast publicly.
/// </summary>
[HarmonyPatch(typeof(ChatController), nameof(ChatController.SendChat))]
public static class ChatCommandPatch
{
    public static bool Prefix(ChatController __instance)
    {
        var rawText = __instance.freeChatField.textArea.text;
        if (string.IsNullOrWhiteSpace(rawText))
            return true;

        var trimmed = rawText.Trim();
        if (!trimmed.StartsWith('/'))
            return true;

        __instance.freeChatField.Clear();

        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var command = parts[0].ToLowerInvariant();
        var args = parts.Length > 1 ? parts[1..] : [];

        HandleCommand(command, args);
        return false;
    }

    private static void HandleCommand(string command, string[] args)
    {
        switch (command)
        {
            case "/endgame":
                HandleEndGame();
                break;
            case "/skiphiding":
                HandleSkipHiding();
                break;
            case "/addtime":
                HandleAddTime(args);
                break;
            case "/unstuck":
                HandleUnstuck();
                break;
            case "/fixgun":
                HandleFixGun();
                break;
            case "/dump":
                HandleDump();
                break;
            case "/win":
                HandleWin();
                break;
            case "/help":
                HandleHelp();
                break;
            default:
                SendLocalFeedback($"Unknown command '{command}'. Type /help for a list of commands.");
                break;
        }
    }

    private static void HandleEndGame()
    {
        if (!IsHostInActiveMatch(out var message))
        {
            SendLocalFeedback(message);
            return;
        }

        GameManager.Instance.RpcEndGame(GameOverReason.HideAndSeek_CrewmatesByTimer, false);
        SendLocalFeedback("Force-ending the current match.");
    }

    private static void HandleSkipHiding()
    {
        if (!IsHostInActiveMatch(out var message))
        {
            SendLocalFeedback(message);
            return;
        }

        var timer = ChameleonGameModeManager.Instance!.Timer;
        if (!timer.IsCountingDown)
        {
            SendLocalFeedback("Cannot skip hiding while the intro is still playing.");
            return;
        }

        if (timer.CurrentStage != TimerStage.Hiding)
        {
            SendLocalFeedback($"Cannot skip hiding: current stage is {timer.CurrentStage}.");
            return;
        }

        PlayerControl.LocalPlayer.RpcUpdateTimerState(TimerStage.Seeking);
        SendLocalFeedback("Skipped hiding phase. Seeking phase started.");
    }

    private static void HandleAddTime(string[] args)
    {
        if (!IsHostInActiveMatch(out var message))
        {
            SendLocalFeedback(message);
            return;
        }

        if (args.Length == 0
            || !float.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            || float.IsNaN(seconds)
            || float.IsInfinity(seconds)
            || seconds < -300f
            || seconds > 300f)
        {
            SendLocalFeedback("Usage: /addtime <seconds> (must be between -300 and 300).");
            return;
        }

        var timer = ChameleonGameModeManager.Instance!.Timer;
        if (!timer.IsCountingDown || timer.CurrentStage == TimerStage.Revelation)
        {
            SendLocalFeedback("Cannot adjust time right now.");
            return;
        }

        timer.AddTime(seconds);
        SendLocalFeedback($"Adjusted round timer by {seconds:+0.##;-0.##;0}s (remaining: {timer.GetTimeLeft():0.#}s).");
    }

    private static void HandleUnstuck()
    {
        var local = PlayerControl.LocalPlayer;
        if (!local)
        {
            SendLocalFeedback("Local player is not available.");
            return;
        }

        if (local.HasModifier<PaintingModifier>())
            local.RpcRemoveModifier<PaintingModifier>();

        if (local.HasModifier<SpectatingModifier>())
            local.RpcRemoveModifier<SpectatingModifier>();

        CustomButtonSingleton<LockMovementButton>.Instance?.ForceUnlock();

        StateManager.ClearPlayerModifiers(local, PlayerModifier.CanMove);
        ChameleonMovement.RegisterBlocks(local);

        var stage = ChameleonGameModeManager.Instance?.CurrentStage;
        var isSeeker = local.Data?.Role is SeekerRole;
        var movementAllowed = stage is null || (stage != TimerStage.Revelation && !(isSeeker && stage == TimerStage.Hiding));

        if (movementAllowed)
            local.moveable = true;

        AirshipSpawnUtility.EnsureValidLocalSpawn();
        if (local.Data == null || !local.Data.IsDead)
            local.RpcUnstuck();

        SendLocalFeedback(movementAllowed
            ? "Movement unlocked and player state resynced."
            : "Cleared modifiers and resynced state (movement remains locked during this stage).");
    }

    private static void HandleFixGun()
    {
        var local = PlayerControl.LocalPlayer;
        if (!local || local.Data == null || local.Data.Role is not SeekerRole || local.Data.IsDead)
        {
            SendLocalFeedback("Only an alive Seeker can use /fixgun.");
            return;
        }

        if (ChameleonGameModeManager.Instance is not { CurrentStage: TimerStage.Seeking }
            && !CustomButtonUtilities.IsInPractice())
        {
            SendLocalFeedback("You can only use /fixgun during the Seeking phase.");
            return;
        }

        if (!local.GetPlayerShotgun(out var shotgun) || !shotgun)
        {
            ShotgunComponent.CreateShotgun(local);
            local.GetPlayerShotgun(out shotgun);
        }

        shotgun?.ResetState();

        var shotgunButton = CustomButtonSingleton<ShotgunButton>.Instance;
        if (shotgunButton != null)
        {
            shotgunButton.Equipped = true;
            Cursor.SetCursor(CrewmeleonAssets.TargetSprite.LoadAsset().texture, new Vector2(512, 512), CursorMode.Auto);
        }

        local.RpcToggleShotgun(true);
        SendLocalFeedback("Shotgun reset and re-equipped.");
    }

    private static void HandleDump()
    {
        try
        {
            var path = LogDumpUtility.SaveDump();
            SendLocalFeedback($"Saved diagnostic dump to:\n{path}");
        }
        catch (Exception ex)
        {
            SendLocalFeedback($"Failed to save diagnostic dump: {ex.Message}");
        }
    }

    private static void HandleWin()
    {
        if (ChameleonGameModeManager.Instance != null)
        {
            SendLocalFeedback("The /win command can only be used in the lobby.");
            return;
        }

        var summary = RoundSummaryTracker.LastRoundSummary;
        if (summary == null)
        {
            SendLocalFeedback("No previous round summary is available yet.");
            return;
        }

        SendLocalFeedback(summary.FormattedChatText);
    }

    private static void HandleHelp()
    {
        const string helpText =
            "Available commands:\n" +
            "/endgame - (Host, in match) Force-end the current match\n" +
            "/skiphiding - (Host, in match) Skip hiding phase and start seeking\n" +
            "/addtime <seconds> - (Host, in match) Add or subtract seconds on the round timer\n" +
            "/unstuck - Reset movement locks and resync state\n" +
            "/fixgun - (Seeker) Reset and re-equip your shotgun\n" +
            "/dump - Save recent logs and shot diagnostics to disk\n" +
            "/win - (Lobby) Show the previous round summary\n" +
            "/help - Show this command list";

        SendLocalFeedback(helpText);
    }

    private static bool IsHostInActiveMatch(out string errorMessage)
    {
        if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost)
        {
            errorMessage = "Only the host can use this command.";
            return false;
        }

        if (ChameleonGameModeManager.Instance == null || !ChameleonGameModeManager.Instance.Timer.IsActive)
        {
            errorMessage = "This command can only be used during an active match.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    private static void SendLocalFeedback(string message)
    {
        if (HudManager.Instance == null || HudManager.Instance.Chat == null || PlayerControl.LocalPlayer == null)
            return;

        HudManager.Instance.Chat.AddChat(PlayerControl.LocalPlayer, message, false);
    }
}
