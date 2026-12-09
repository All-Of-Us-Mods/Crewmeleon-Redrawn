using CrewmeleonRedrawn.Roles;
using MiraAPI.Utilities;
using Reactor.Utilities.Extensions;
using Rewired.Utils;
using TMPro;
using UnityEngine;
using Action = Il2CppSystem.Action;
using Object = System.Object;

namespace CrewmeleonRedrawn.GameMode;

/// <summary>
/// Controls the player tracker as seen on the HUD
/// </summary>
public class PlayerTracker
{
    private const int MaxPlayers = 25;
    private const float TrackerLength = 1.5f;
    private CrewmatesKilledTracker _tracker = null!;
    private AspectPosition _aspectPosition = null!;
    private GridArrange _gridArrange = null!;
    private TextMeshPro _hidersLabel = null!;
    private TextMeshPro _seekersLabel = null!;
    private List<PlayerControl> _allTrackedPlayers = [];

    public void Begin(HudManager hud)
    {
        _tracker = hud.CrewmatesKilled;
        _aspectPosition = _tracker.gameObject.GetComponent<AspectPosition>();
        _gridArrange = _tracker.gameObject.GetComponent<GridArrange>() ?? _tracker.gameObject.AddComponent<GridArrange>();
        _gridArrange!.Alignment = GridArrange.StartAlign.Right;
        _hidersLabel = UnityEngine.Object.Instantiate(hud.KillButton.buttonLabelText, hud.transform);
        _hidersLabel.GetComponent<TextTranslatorTMP>()?.Destroy();
        _hidersLabel.color = Color.white;
        _hidersLabel.SetOutlineColor(Palette.CrewmateBlue);
        _seekersLabel = UnityEngine.Object.Instantiate(hud.KillButton.buttonLabelText, hud.transform);
        _seekersLabel.GetComponent<TextTranslatorTMP>()?.Destroy();
        _seekersLabel.color = Color.white;
        _seekersLabel.SetOutlineColor(Palette.ImpostorRoleRed);
        RefreshTrackedPlayers();
        _tracker.StartCoroutine(Effects.ActionAfterDelay(0.05f, new System.Action(() =>
        {
            float z = 0;
            foreach (var sprite in _gridArrange.cells)
            {
                sprite.transform.localPosition += new Vector3(0, 0, z);
                z -= 0.1f;
            }
        })));
    }

    public void Update()
    {
        if (_tracker == null || _aspectPosition == null || _gridArrange == null || _hidersLabel == null ||
            _seekersLabel == null) return;
        _tracker.gameObject.SetActive(true);
        //Count logic
        var alivePlayers = Helpers.GetAlivePlayers();
        var aliveHiders = alivePlayers.Where(x => x.Data && x.Data.Role && x.Data.Role is HiderRole);
        _hidersLabel.text = $"Hiders: {aliveHiders.Count()}";
        _seekersLabel.text = $"Seekers: {alivePlayers.Count(x => x.Data && x.Data.Role && x.Data.Role.IsImpostor)}";
        var lastSprite = _tracker.crewmateSprites.ToArray().LastOrDefault();
        if (lastSprite)
        {
            var labelX = _tracker.gameObject.transform.position.x + .75f;
            var lastSpriteY = lastSprite.transform.position.y;
            _hidersLabel.transform.position = new Vector3(labelX, lastSpriteY - 1.5f, -50);
            _seekersLabel.transform.position = new Vector3(labelX, lastSpriteY - 1, -50);
        }
        
        //Positioning logic
        _aspectPosition.DistanceFromEdge = new Vector3(0.25f, 0.35f, 0f);
        _aspectPosition.AdjustPosition();
        
        //Grid logic
        PruneDestroyedCells();
        var cellCount = Math.Max(1, _gridArrange.cells.Count);
        _gridArrange.MaxColumns = Math.Clamp(MaxPlayers / 2, 0, 8);
        _gridArrange.CellSize = new Vector2(Math.Clamp(TrackerLength / cellCount, 0.25f, 0.4f), Math.Clamp(TrackerLength / cellCount, 0.25f, 0.75f) / -2f);
        _gridArrange.ArrangeChilds();
        
        //Percentage logic
        var deadTrackedCount = _allTrackedPlayers.Count(x => !x.IsNullOrDestroyed() && x.Data != null && x.Data.IsDead);
        for (var i = 0; i < deadTrackedCount && i < _tracker.crewmateSprites.Count; i++)
        {
            var sprite = _tracker.crewmateSprites[i];
            if (sprite != null && !sprite.IsKilled)
                sprite.SetKilled(_tracker.slashAnimations.ToArray().Random());
        }
    }

    public void RefreshTrackedPlayers()
    {
        _allTrackedPlayers = PlayerControl.AllPlayerControls.ToArray()
            .Where(x => x != null && x.Data != null && x.Data.Role != null && !x.Data.Role.IsImpostor)
            .ToList();
    }

    public void OnInfected()
    {
        var firstEntry = _tracker.crewmateSprites.ToArray().FirstOrDefault();
        if (!firstEntry) return;

        _tracker.crewmateSprites.Remove(firstEntry);
        foreach (var cell in _gridArrange.cells.ToArray())
        {
            if (!cell || cell.transform != firstEntry.transform) continue;

            _gridArrange.cells.Remove(cell);
            break;
        }

        firstEntry.gameObject.Destroy();
    }

    private void PruneDestroyedCells()
    {
        foreach (var cell in _gridArrange.cells.ToArray())
        {
            if (!cell) _gridArrange.cells.Remove(cell);
        }
    }

    public void End()
    {
        if (_hidersLabel && !_hidersLabel.WasCollected)
            _hidersLabel.gameObject.Destroy();
        _hidersLabel = null!;

        if (_seekersLabel && !_seekersLabel.WasCollected)
            _seekersLabel.gameObject.Destroy();
        _seekersLabel = null!;
    }
}
