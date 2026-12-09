using System.Text;
using BepInEx;
using BepInEx.Logging;
using CrewmeleonRedrawn.GameMode;
using MiraAPI.Modifiers;
using MiraAPI.Utilities;
using UnityEngine;

namespace CrewmeleonRedrawn.Utilities;

/// <summary>
/// Buffers recent Crewmeleon logs and shot diagnostics for on-demand /dump inspection.
/// </summary>
public static class LogDumpUtility
{
    private const int MaxEntries = 250;
    private const float ShotDiagnosticCooldownSeconds = 0.5f;

    private static readonly object BufferLock = new();
    private static readonly Queue<string> Entries = new(MaxEntries + 1);
    private static readonly Dictionary<string, float> LastShotDiagnosticAt = new();
    private static bool _listenerRegistered;

    public static void Initialize()
    {
        if (_listenerRegistered) return;
        _listenerRegistered = true;
        BepInEx.Logging.Logger.Listeners.Add(new CrewmeleonLogListener());
    }

    public static void Record(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        lock (BufferLock)
        {
            if (Entries.Count >= MaxEntries)
                Entries.Dequeue();

            Entries.Enqueue(line);
        }
    }

    public static void RecordShotDiagnostic(string reason, string? details = null)
    {
        var now = Time.realtimeSinceStartup;
        lock (BufferLock)
        {
            if (LastShotDiagnosticAt.TryGetValue(reason, out var lastAt)
                && now - lastAt < ShotDiagnosticCooldownSeconds)
            {
                return;
            }

            LastShotDiagnosticAt[reason] = now;
        }

        var message = string.IsNullOrEmpty(details)
            ? $"[ShotDiag] Blocked: {reason}"
            : $"[ShotDiag] Blocked: {reason} ({details})";

        Info(message);
    }

    public static string SaveDump()
    {
        var dumpDir = Path.Combine(Paths.BepInExRootPath, "CrewmeleonDumps");
        Directory.CreateDirectory(dumpDir);

        var fileName = $"crewmeleon-dump-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
        var fullPath = Path.Combine(dumpDir, fileName);

        var sb = new StringBuilder();
        sb.AppendLine("=== Crewmeleon-Redrawn Diagnostic Dump ===");
        sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
        sb.AppendLine($"IsMobile: {CrewmeleonRedrawnPlugin.IsMobile}");

        var manager = ChameleonGameModeManager.Instance;
        sb.AppendLine($"MatchActive: {manager != null}");
        sb.AppendLine($"TimerStage: {(manager != null ? manager.Timer.CurrentStage.ToString() : "None (Lobby)")}");
        sb.AppendLine($"RemainingTimer: {(manager != null ? $"{manager.Timer.GetTimeLeft():0.00}s" : "N/A")}");

        var local = PlayerControl.LocalPlayer;
        if (local != null)
        {
            var data = local.Data;
            var roleName = data?.Role != null ? data.Role.NiceName : "None";
            var isAlive = data != null && !data.IsDead;
            var pos = local.GetTruePosition();
            var modifiers = local.GetModifiers<BaseModifier>()
                .Select(m => m.ModifierName)
                .ToArray();

            sb.AppendLine($"LocalPlayer: {data?.PlayerName ?? "Unknown"} (Id: {local.PlayerId}, Host: {local.IsHost()})");
            sb.AppendLine($"Role: {roleName}");
            sb.AppendLine($"Alive: {isAlive}");
            sb.AppendLine($"Moveable: {local.moveable}");
            sb.AppendLine($"Position: ({pos.x:0.00}, {pos.y:0.00})");
            sb.AppendLine($"Modifiers: {(modifiers.Length > 0 ? string.Join(", ", modifiers) : "None")}");
        }
        else
        {
            sb.AppendLine("LocalPlayer: null");
        }

        sb.AppendLine();
        sb.AppendLine("=== Recent Buffered Entries ===");

        string[] snapshot;
        lock (BufferLock)
        {
            snapshot = Entries.ToArray();
        }

        if (snapshot.Length == 0)
        {
            sb.AppendLine("(no entries recorded)");
        }
        else
        {
            foreach (var entry in snapshot)
                sb.AppendLine(entry);
        }

        File.WriteAllText(fullPath, sb.ToString());
        return fullPath;
    }

    private sealed class CrewmeleonLogListener : ILogListener
    {
        public LogLevel LogLevelFilter => LogLevel.All;

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            var sourceName = eventArgs.Source?.SourceName;
            if (string.IsNullOrEmpty(sourceName)
                || !sourceName.Contains("Crewmeleon", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Record($"[{eventArgs.Level}] {eventArgs.Data}");
        }

        public void Dispose()
        {
        }
    }
}
