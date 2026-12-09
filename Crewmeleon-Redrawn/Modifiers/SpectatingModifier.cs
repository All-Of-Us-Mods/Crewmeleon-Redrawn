using CrewmeleonRedrawn.Buttons.Hider;
using CrewmeleonRedrawn.GameMode;
using CrewmeleonRedrawn.Utilities;
using MiraAPI.Hud;
using MiraAPI.Modifiers;
using MiraAPI.Utilities;
using MiraAPI.Utilities.Assets;
using Reactor.Utilities.Extensions;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CrewmeleonRedrawn.Modifiers;

public class SpectatingModifier : BaseModifier
{
    public override string ModifierName => "Spectating";
    public override bool HideOnUi => true;

    private int _targetIndex;
    private GameObject? _spectateControls;
    private TextMeshPro? _targetLabel;
    private PlayerControl? _currentTarget;
    private bool _shadowWasEnabled = true;
    private bool _roomTrackerWasEnabled = true;

    public override void OnActivate()
    {
        if (!Player.AmOwner)
            return;

        var targets = GetSpectateTargets();
        if (targets.Count == 0)
        {
            ExitSpectating();
            return;
        }

        _targetIndex = 0;
        _currentTarget = targets[_targetIndex];

        if (HudManager.Instance != null)
        {
            if (HudManager.Instance.ShadowQuad != null)
            {
                _shadowWasEnabled = HudManager.Instance.ShadowQuad.enabled;
                HudManager.Instance.ShadowQuad.enabled = false;
            }

            if (HudManager.Instance.roomTracker != null)
            {
                _roomTrackerWasEnabled = HudManager.Instance.roomTracker.enabled;
                HudManager.Instance.roomTracker.enabled = false;
            }
        }

        CreateControls(targets);
        SnapCamToTarget(_currentTarget);
        CustomButtonSingleton<SpectateButton>.Instance?.OverrideName("Close");

        CustomButtonUtilities.RefreshActionButtonsDeferred(Player);
    }

    public override void OnDeactivate()
    {
        if (!Player.AmOwner)
            return;

        if (_spectateControls is not null && _spectateControls)
            _spectateControls.gameObject.Destroy();

        _spectateControls = null;
        _targetLabel = null;
        _currentTarget = null;

        if (HudManager.Instance != null)
        {
            var inRevelation = ChameleonGameModeManager.Instance?.CurrentStage == TimerStage.Revelation;
            if (!inRevelation)
            {
                if (HudManager.Instance.ShadowQuad != null && Player != null && Player.Data != null && !Player.Data.IsDead)
                    HudManager.Instance.ShadowQuad.enabled = _shadowWasEnabled;

                if (HudManager.Instance.PlayerCam != null)
                    HudManager.Instance.PlayerCam.Target = Player;
            }

            if (HudManager.Instance.roomTracker != null)
                HudManager.Instance.roomTracker.enabled = _roomTrackerWasEnabled;
        }

        CustomButtonSingleton<SpectateButton>.Instance?.OverrideName("Spectate");
        CustomButtonUtilities.RefreshActionButtonsDeferred(Player);
    }

    public override void Update()
    {
        if (!Player || !Player.AmOwner) return;

        if (_currentTarget == null || _currentTarget.Data == null || _currentTarget.Data.IsDead || _currentTarget.Data.Disconnected)
        {
            var targets = GetSpectateTargets();
            if (targets.Count == 0)
            {
                ExitSpectating();
                return;
            }

            if (_targetIndex >= targets.Count)
                _targetIndex = 0;

            _currentTarget = targets[_targetIndex];
            if (_targetLabel != null)
                _targetLabel.text = _currentTarget.Data?.PlayerName ?? string.Empty;

            SnapCamToTarget(_currentTarget);
        }
    }

    private void ExitSpectating()
    {
        if (Player && Player.AmOwner)
            Player.RpcRemoveModifier<SpectatingModifier>();
        else
            ModifierComponent?.RemoveModifier(this);
    }

    private void CreateControls(List<PlayerControl> targets)
    {
        if (targets.Count == 0 || HudManager.Instance == null)
        {
            ExitSpectating();
            return;
        }

        if (_targetIndex < 0 || _targetIndex >= targets.Count)
            _targetIndex = 0;

        // create the spectate controls container
        _spectateControls = new GameObject("SpectateControls");
        _spectateControls.transform.SetParent(HudManager.Instance.transform);

        var controlsAspectPos = _spectateControls.AddComponent<AspectPosition>();
        controlsAspectPos.Alignment = AspectPosition.EdgeAlignments.Bottom;
        controlsAspectPos.DistanceFromEdge = new Vector3(0, 0.75f, 0);
        controlsAspectPos.AdjustPosition();
        
        // create the target player name label
        _targetLabel = Helpers.CreateTextLabel("TargetName", _spectateControls.transform, AspectPosition.EdgeAlignments.Bottom, Vector3.down, 4);
        _targetLabel.text = targets[_targetIndex].Data?.PlayerName ?? string.Empty;
        _targetLabel.GetComponent<AspectPosition>().Destroy();
        _targetLabel.transform.localPosition = Vector3.zero;
        
        // create the spectate next player button
        var nextButton = new GameObject("NextButton").AddComponent<PassiveButton>();
        nextButton.transform.SetParent(_spectateControls.transform);
        nextButton.gameObject.layer = LayerMask.NameToLayer("UI");

        nextButton.OnClick = new Button.ButtonClickedEvent();
        nextButton.OnClick.AddListener((UnityAction) (() => SpectateNextTarget(_targetLabel)));

        var boxCollider2D = nextButton.gameObject.AddComponent<BoxCollider2D>();
        nextButton.ClickMask = boxCollider2D;
        nextButton.Colliders = new[] { boxCollider2D };
        boxCollider2D.size = new Vector2(1f, 1f);
        nextButton.OnMouseOver = new();
        nextButton.OnMouseOut = new();
        nextButton.activeSprites = new GameObject("Active");
        nextButton.activeSprites.transform.SetParent(nextButton.transform);
        nextButton.activeSprites.transform.localEulerAngles = Vector3.zero;

        var spriteRenderer = nextButton.activeSprites.AddComponent<SpriteRenderer>();
        spriteRenderer.color = MiraAssets.AcceptedTeal;
        spriteRenderer.sprite = MiraAssets.NextButton.LoadAsset();
        nextButton.activeSprites.layer = LayerMask.NameToLayer("UI");
        nextButton.inactiveSprites = new GameObject("Inactive");
        nextButton.inactiveSprites.transform.SetParent(nextButton.transform);
        nextButton.inactiveSprites.transform.localEulerAngles = Vector3.zero;
        nextButton.inactiveSprites.AddComponent<SpriteRenderer>().sprite = MiraAssets.NextButton.LoadAsset();
        nextButton.inactiveSprites.layer = LayerMask.NameToLayer("UI");
        nextButton.transform.position = _targetLabel.transform.position + new Vector3(2, 0, 0);
        
        // copy the next player button to create the previous player button
        var prevButton = GameObject.Instantiate(nextButton, _spectateControls.transform, true);
        prevButton.OnClick = new Button.ButtonClickedEvent();
        prevButton.OnClick.AddListener((UnityAction)(() => SpectatePreviousTarget(_targetLabel)));
        prevButton.transform.position = _targetLabel.transform.position - new Vector3(2, 0, 0);
        prevButton.activeSprites.transform.localEulerAngles = new Vector3(0f, 180f, 0f);
        prevButton.inactiveSprites.transform.localEulerAngles = new Vector3(0f, 180f, 0f);

        _spectateControls.transform.localScale = Vector3.one * 0.7f;
    }

    private void SpectateNextTarget(TextMeshPro targetLabel)
    {
        var targets = GetSpectateTargets();
        if (targets.Count == 0)
        {
            ExitSpectating();
            return;
        }

        if (++_targetIndex >= targets.Count)
            _targetIndex = 0;

        _currentTarget = targets[_targetIndex];
        targetLabel.text = _currentTarget.Data?.PlayerName ?? string.Empty;
        SnapCamToTarget(_currentTarget);
    }

    private void SpectatePreviousTarget(TextMeshPro targetLabel)
    {
        var targets = GetSpectateTargets();
        if (targets.Count == 0)
        {
            ExitSpectating();
            return;
        }

        if (--_targetIndex < 0)
            _targetIndex = targets.Count - 1;

        _currentTarget = targets[_targetIndex];
        targetLabel.text = _currentTarget.Data?.PlayerName ?? string.Empty;
        SnapCamToTarget(_currentTarget);
    }

    private static void SnapCamToTarget(PlayerControl target)
    {
        HudManager.Instance.PlayerCam.Target = target;
        HudManager.Instance.PlayerCam.SnapToTarget();
    }

    public static List<PlayerControl> GetSpectateTargets()
    {
        var players = Helpers.GetAlivePlayers();

        if ((ChameleonOptions.Spectating.SpectateHiders || CustomButtonUtilities.IsInPractice()) && !ChameleonOptions.Gameplay.InfectionMode)
            return players;

        return players.Where(p => p && p.Data && p.Data.Role && p.Data.Role.IsImpostor).ToList();
    }

    public override void OnDeath(DeathReason reason)
    {
        ExitSpectating();
    }
}