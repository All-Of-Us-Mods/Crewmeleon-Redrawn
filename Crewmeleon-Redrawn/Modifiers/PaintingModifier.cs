using CrewmeleonRedrawn.Buttons.Hider;
using CrewmeleonRedrawn.Components;
using CrewmeleonRedrawn.Networking;
using CrewmeleonRedrawn.Utilities;
using MiraAPI.Hud;
using MiraAPI.Modifiers;

namespace CrewmeleonRedrawn.Modifiers;

public class PaintingModifier : BaseModifier
{
    public override string ModifierName => "Painting";
    public override bool HideOnUi => true;

    public override void OnActivate()
    {
        base.OnActivate();

        if (Player.AmOwner)
        {
            Player.RpcResyncTransform(Player.cosmetics.FlipX);
            ZoomCameraController.Instance?.ToggleDisplay(true);
        }

        CustomButtonUtilities.RefreshActionButtonsDeferred(Player);
    }

    public override void OnDeactivate()
    {
        if (Player.AmOwner)
        {
            ZoomCameraController.Instance?.ToggleDisplay(false);
            CustomButtonSingleton<PaintButton>.Instance?.OverrideName("Paint");
        }

        CustomButtonUtilities.RefreshActionButtonsDeferred(Player);

        base.OnDeactivate();
    }

    public override void OnDeath(DeathReason reason)
    {
        Player.RpcRemoveModifier<PaintingModifier>();
    }
}
