using UnityEngine;

namespace CrewmeleonRedrawn.Utilities;

/// <summary>
/// Rescues the local player if Airship leaves them in the off-map InitialSpawnCenter holding box or out of bounds.
/// </summary>
public static class AirshipSpawnUtility
{
    private const float HoldingBoxRadius = 8f;
    private const float MinPlayableX = -28f;
    private const float MaxPlayableX = 45f;
    private const float MinPlayableY = -22f;
    private const float MaxPlayableY = 24f;

    public static bool EnsureValidLocalSpawn()
    {
        if (Minigame.Instance != null && Minigame.Instance.TryCast<SpawnInMinigame>() != null)
            return false;

        var ship = ShipStatus.Instance;
        if (ship == null) return false;

        var airship = ship.TryCast<AirshipStatus>();
        if (airship == null) return false;

        var local = PlayerControl.LocalPlayer;
        if (!local || local.NetTransform == null) return false;

        var pos = local.GetTruePosition();
        if (!IsOutOfBounds(airship, pos)) return false;

        var target = PickValidSpawnPoint(airship, local.PlayerId);
        local.NetTransform.RpcSnapTo(target);
        return true;
    }

    private static bool IsOutOfBounds(AirshipStatus airship, Vector2 pos)
    {
        if (Vector2.Distance(pos, airship.InitialSpawnCenter) <= HoldingBoxRadius)
            return true;

        return pos.x < MinPlayableX || pos.x > MaxPlayableX || pos.y < MinPlayableY || pos.y > MaxPlayableY;
    }

    private static Vector2 PickValidSpawnPoint(AirshipStatus airship, byte playerId)
    {
        var locations = airship.SpawnInGame != null ? airship.SpawnInGame.Locations : null;
        if (locations != null && locations.Count > 0)
        {
            var valid = new List<Vector2>();
            foreach (var loc in locations)
            {
                if (loc == null) continue;
                var candidate = (Vector2)loc.Location;
                if (candidate == Vector2.zero || IsOutOfBounds(airship, candidate)) continue;
                valid.Add(candidate);
            }

            if (valid.Count > 0)
                return valid[playerId % valid.Count];
        }

        return airship.MeetingSpawnCenter != Vector2.zero
            ? airship.MeetingSpawnCenter
            : new Vector2(0f, 0f);
    }
}
