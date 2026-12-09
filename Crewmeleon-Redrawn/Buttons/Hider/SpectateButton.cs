using CrewmeleonRedrawn.GameMode;
using CrewmeleonRedrawn.Modifiers;
using CrewmeleonRedrawn.Roles;
using CrewmeleonRedrawn.Utilities;
using MiraAPI.Hud;
using MiraAPI.Modifiers;
using MiraAPI.Utilities.Assets;
using Reactor.Utilities;
using System.Collections;
using MiraAPI.Keybinds;
using UnityEngine;

namespace CrewmeleonRedrawn.Buttons.Hider;

public class SpectateButton : CustomActionButton
{
    private const string SpectateText = "Spectate";
    private const string StopSpectatingText = "Close";

    public override string Name => SpectateText;
    public override float Cooldown => 1;
    public override LoadableAsset<Sprite> Sprite => CrewmeleonAssets.SpectateButton;
    public override MiraKeybind? Keybind => MiraGlobalKeybinds.ModifierPrimaryAbility;

    public override ButtonLocation Location =>
        CrewmeleonRedrawnPlugin.IsMobile ? ButtonLocation.BottomRight : ButtonLocation.BottomLeft;

    public override bool CanUse() => true;

    public override bool Enabled(RoleBehaviour? role)
    {
        return role is HiderRole
               && !PlayerControl.LocalPlayer.HasModifier<PaintingModifier>()
               && (ChameleonGameModeManager.Instance is { CurrentStage: not TimerStage.Revelation } ||
                   CustomButtonUtilities.IsInPractice());
    }

    protected override void OnClick()
    {
        if(PlayerControl.LocalPlayer.HasModifier<SpectatingModifier>())
        {
            Coroutines.Start(CoStopSpectating());
        }
        else
        {
            Coroutines.Start(CoBeginSpectating());
        }
    }

    private IEnumerator CoBeginSpectating()
    {
        var hud = HudManager.Instance;
        if (hud != null)
            yield return hud.StartCoroutine(hud.CoFadeFullScreen(Color.clear, Color.black, 0.2f));
        yield return new WaitForSeconds(0.05f);

        var local = PlayerControl.LocalPlayer;
        if (local != null
            && local.Data != null
            && !local.Data.IsDead
            && ChameleonGameModeManager.Instance?.CurrentStage != TimerStage.Revelation
            && SpectatingModifier.GetSpectateTargets().Count > 0)
        {
            local.RpcAddModifier<SpectatingModifier>();
        }

        yield return new WaitForSeconds(0.05f);
        hud = HudManager.Instance;
        if (hud != null)
            yield return hud.StartCoroutine(hud.CoFadeFullScreen(Color.black, Color.clear, 0.2f));
    }

    private IEnumerator CoStopSpectating()
    {
        var hud = HudManager.Instance;
        if (hud != null)
            yield return hud.StartCoroutine(hud.CoFadeFullScreen(Color.clear, Color.black, 0.2f));
        yield return new WaitForSeconds(0.05f);

        if (PlayerControl.LocalPlayer != null)
            PlayerControl.LocalPlayer.RpcRemoveModifier<SpectatingModifier>();
        OverrideName(SpectateText);

        yield return new WaitForSeconds(0.05f);
        hud = HudManager.Instance;
        if (hud != null)
            yield return hud.StartCoroutine(hud.CoFadeFullScreen(Color.black, Color.clear, 0.2f));
    }
}