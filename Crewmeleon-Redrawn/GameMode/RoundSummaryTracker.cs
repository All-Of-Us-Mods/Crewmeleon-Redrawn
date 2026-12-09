using System.Text;
using CrewmeleonRedrawn.Roles;
using UnityEngine;

namespace CrewmeleonRedrawn.GameMode;

public enum RoundPlayerStatus
{
    Alive,
    Killed,
    Infected,
    Disconnected
}

public sealed record RoundPlayerRecord(
    byte PlayerId,
    string PlayerName,
    int ColorId,
    bool StartedAsSeeker,
    bool FinalIsSeeker,
    int Kills,
    RoundPlayerStatus Status);

public sealed record RoundSummarySnapshot(
    string WinnerText,
    string TopKillerText,
    bool WasInfectionMode,
    string FormattedRichText,
    string FormattedChatText,
    IReadOnlyList<RoundPlayerRecord> Players);

/// <summary>
/// Tracks per-round roles, kills/infections, disconnects, and builds end-game and /win summaries.
/// </summary>
public static class RoundSummaryTracker
{
    private sealed class MutablePlayerEntry
    {
        public byte PlayerId { get; init; }
        public string PlayerName { get; set; } = string.Empty;
        public int ColorId { get; set; }
        public bool StartedAsSeeker { get; set; }
        public bool FinalIsSeeker { get; set; }
        public int Kills { get; set; }
        public RoundPlayerStatus Status { get; set; } = RoundPlayerStatus.Alive;
    }

    private static readonly Dictionary<byte, MutablePlayerEntry> Entries = new();
    private static bool _wasInfectionMode;
    private static bool _roundFinalized;

    public static RoundSummarySnapshot? LastRoundSummary { get; private set; }

    public static void CaptureStartingRoles()
    {
        Entries.Clear();
        _roundFinalized = false;
        _wasInfectionMode = ChameleonOptions.Gameplay.InfectionMode.Value;

        foreach (var player in PlayerControl.AllPlayerControls)
        {
            if (player == null || player.Data == null) continue;

            var isSeeker = player.Data.Role is SeekerRole || player.Data.Role?.IsImpostor == true;
            Entries[player.PlayerId] = new MutablePlayerEntry
            {
                PlayerId = player.PlayerId,
                PlayerName = string.IsNullOrWhiteSpace(player.Data.PlayerName)
                    ? $"Player {player.PlayerId}"
                    : player.Data.PlayerName,
                ColorId = player.Data.DefaultOutfit?.ColorId ?? player.cosmetics?.ColorId ?? 0,
                StartedAsSeeker = isSeeker,
                FinalIsSeeker = isSeeker,
                Kills = 0,
                Status = player.Data.Disconnected
                    ? RoundPlayerStatus.Disconnected
                    : (player.Data.IsDead ? RoundPlayerStatus.Killed : RoundPlayerStatus.Alive)
            };
        }
    }

    public static void RecordShotHit(PlayerControl? shooter, PlayerControl? victim, bool infected)
    {
        if (shooter != null && shooter.Data != null)
        {
            var shooterEntry = GetOrCreateEntry(shooter.Data);
            shooterEntry.Kills++;
        }

        if (victim != null && victim.Data != null)
        {
            var victimEntry = GetOrCreateEntry(victim.Data);
            if (infected)
            {
                victimEntry.Status = RoundPlayerStatus.Infected;
                victimEntry.FinalIsSeeker = true;
            }
            else if (victimEntry.Status != RoundPlayerStatus.Infected)
            {
                victimEntry.Status = RoundPlayerStatus.Killed;
            }
        }
    }

    public static void RecordDisconnect(PlayerControl? player)
    {
        if (player == null || player.Data == null) return;

        var entry = GetOrCreateEntry(player.Data);
        if (entry.Status == RoundPlayerStatus.Alive)
            entry.Status = RoundPlayerStatus.Disconnected;
    }

    public static RoundSummarySnapshot FinalizeRound(EndGameResult? result)
    {
        if (_roundFinalized && LastRoundSummary != null)
            return LastRoundSummary;

        if (GameData.Instance != null)
        {
            foreach (var info in GameData.Instance.AllPlayers)
            {
                if (info == null) continue;

                var entry = GetOrCreateEntry(info);
                if (!string.IsNullOrWhiteSpace(info.PlayerName))
                    entry.PlayerName = info.PlayerName;

                if (info.Role is SeekerRole || info.Role?.IsImpostor == true)
                    entry.FinalIsSeeker = true;

                if (info.Disconnected && entry.Status != RoundPlayerStatus.Infected && entry.Status != RoundPlayerStatus.Killed)
                {
                    entry.Status = RoundPlayerStatus.Disconnected;
                }
                else if (info.IsDead && entry.Status == RoundPlayerStatus.Alive)
                {
                    entry.Status = RoundPlayerStatus.Killed;
                }
            }
        }

        var records = Entries.Values
            .OrderByDescending(e => e.StartedAsSeeker)
            .ThenByDescending(e => e.FinalIsSeeker)
            .ThenByDescending(e => e.Kills)
            .ThenBy(e => e.PlayerName, StringComparer.OrdinalIgnoreCase)
            .Select(e => new RoundPlayerRecord(
                e.PlayerId,
                e.PlayerName,
                e.ColorId,
                e.StartedAsSeeker,
                e.FinalIsSeeker,
                e.Kills,
                e.Status))
            .ToList();

        var winnerText = DetermineWinnerText(result, records);
        var topKillerText = BuildTopKillerText(records, _wasInfectionMode);
        var formattedRich = BuildRichText(winnerText, topKillerText, _wasInfectionMode, records);
        var formattedChat = BuildChatText(winnerText, topKillerText, _wasInfectionMode, records);

        LastRoundSummary = new RoundSummarySnapshot(
            winnerText,
            topKillerText,
            _wasInfectionMode,
            formattedRich,
            formattedChat,
            records);

        _roundFinalized = true;
        return LastRoundSummary;
    }

    private static MutablePlayerEntry GetOrCreateEntry(NetworkedPlayerInfo info)
    {
        if (Entries.TryGetValue(info.PlayerId, out var existing))
            return existing;

        var isSeeker = info.Role is SeekerRole || info.Role?.IsImpostor == true;
        var entry = new MutablePlayerEntry
        {
            PlayerId = info.PlayerId,
            PlayerName = string.IsNullOrWhiteSpace(info.PlayerName) ? $"Player {info.PlayerId}" : info.PlayerName,
            ColorId = info.DefaultOutfit?.ColorId ?? 0,
            StartedAsSeeker = isSeeker,
            FinalIsSeeker = isSeeker,
            Kills = 0,
            Status = info.Disconnected ? RoundPlayerStatus.Disconnected : RoundPlayerStatus.Alive
        };

        Entries[info.PlayerId] = entry;
        return entry;
    }

    private static string DetermineWinnerText(EndGameResult? result, List<RoundPlayerRecord> records)
    {
        if (result != null)
        {
            return result.GameOverReason switch
            {
                GameOverReason.ImpostorsByKill
                    or GameOverReason.ImpostorsByVote
                    or GameOverReason.ImpostorsBySabotage
                    or GameOverReason.HideAndSeek_ImpostorsByKills => "Seekers Win!",
                _ => "Chameleons Win!"
            };
        }

        var anyAliveHider = records.Any(r => !r.FinalIsSeeker && r.Status == RoundPlayerStatus.Alive);
        return anyAliveHider ? "Chameleons Win!" : "Seekers Win!";
    }

    private static string BuildTopKillerText(List<RoundPlayerRecord> records, bool wasInfectionMode)
    {
        var label = wasInfectionMode ? "Top Infector" : "Top Killer";
        var maxKills = records.Count > 0 ? records.Max(r => r.Kills) : 0;
        if (maxKills <= 0)
            return $"{label}: None";

        var topNames = string.Join(", ", records.Where(r => r.Kills == maxKills).Select(r => r.PlayerName));
        return $"{label}: {topNames} ({maxKills})";
    }

    private static string BuildRichText(
        string winnerText,
        string topKillerText,
        bool wasInfectionMode,
        List<RoundPlayerRecord> records)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<u>Role Summary:</u>");
        sb.AppendLine($"<size=85%><b>{winnerText}</b> | {topKillerText}</size>");

        var countLabel = wasInfectionMode ? "Infections" : "Kills";
        foreach (var record in records)
        {
            var playerHex = GetPlayerColorHex(record.ColorId);
            var roleRich = GetRoleRichText(record);
            var countPart = (record.StartedAsSeeker || record.Kills > 0)
                ? $" | {countLabel}: {record.Kills}"
                : string.Empty;
            var statusPart = GetStatusSuffix(record, includeInfectedTag: false);

            sb.AppendLine($"<size=80%><color=#{playerHex}>{record.PlayerName}</color> - {roleRich}{countPart}{statusPart}</size>");
        }

        return sb.ToString().TrimEnd();
    }

    private static string BuildChatText(
        string winnerText,
        string topKillerText,
        bool wasInfectionMode,
        List<RoundPlayerRecord> records)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Role Summary:");
        sb.AppendLine($"{winnerText} | {topKillerText}");

        var countLabel = wasInfectionMode ? "Infections" : "Kills";
        foreach (var record in records)
        {
            var rolePlain = GetRolePlainText(record);
            var countPart = (record.StartedAsSeeker || record.Kills > 0)
                ? $" | {countLabel}: {record.Kills}"
                : string.Empty;
            var statusPart = GetStatusSuffix(record, includeInfectedTag: false);

            sb.AppendLine($"{record.PlayerName} - {rolePlain}{countPart}{statusPart}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string GetRoleRichText(RoundPlayerRecord record)
    {
        if (record.StartedAsSeeker)
            return "<color=#FF1919>Seeker</color>";

        if (record.Status == RoundPlayerStatus.Infected || record.FinalIsSeeker)
            return "<color=#8CFFFF>Chameleon</color> -> <color=#FF1919>Seeker</color> (Infected)";

        return "<color=#8CFFFF>Chameleon</color>";
    }

    private static string GetRolePlainText(RoundPlayerRecord record)
    {
        if (record.StartedAsSeeker)
            return "Seeker";

        if (record.Status == RoundPlayerStatus.Infected || record.FinalIsSeeker)
            return "Chameleon -> Seeker (Infected)";

        return "Chameleon";
    }

    private static string GetStatusSuffix(RoundPlayerRecord record, bool includeInfectedTag)
    {
        if (record.Status == RoundPlayerStatus.Infected)
            return includeInfectedTag ? " (Infected)" : string.Empty;

        return $" ({record.Status})";
    }

    private static string GetPlayerColorHex(int colorId)
    {
        if (Palette.PlayerColors != null && colorId >= 0 && colorId < Palette.PlayerColors.Length)
        {
            Color color = Palette.PlayerColors[colorId];
            Color.RGBToHSV(color, out var h, out var s, out var v);
            v = Mathf.Max(v, 0.65f);
            return ColorUtility.ToHtmlStringRGB(Color.HSVToRGB(h, s, v));
        }

        return "FFFFFF";
    }
}
