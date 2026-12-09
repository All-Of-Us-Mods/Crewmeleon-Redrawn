using System.Collections;
using CrewmeleonRedrawn.Components;
using CrewmeleonRedrawn.GameMode;
using CrewmeleonRedrawn.Modifiers;
using CrewmeleonRedrawn.Roles;
using CrewmeleonRedrawn.Utilities;
using MiraAPI.Hud;
using MiraAPI.Modifiers;
using MiraAPI.Utilities.Assets;
using Reactor.Utilities;
using UnityEngine;

namespace CrewmeleonRedrawn.Buttons.Hider;

public class PickColorButton : CustomActionButton
{
    public const KeyCode PickKey = KeyCode.Space;

    private const float PreviewSampleInterval = 0.05f;
    private const float PreviewMinMovePixels = 2f;

    private static Texture2D? Sampler;

    private readonly ColorPickPreview preview = new();

    private bool shadowWasEnabled;
    private bool tintWasActive;
    private bool jungleShadowWasActive;
    private bool fungleShadowsModified;
    private bool startedWithKey;

    public override string Name => "Pick";
    public override float Cooldown => 0;
    public override LoadableAsset<Sprite> Sprite => CrewmeleonAssets.PickColorButton;

    public override ButtonLocation Location =>
        CrewmeleonRedrawnPlugin.IsMobile ? ButtonLocation.BottomRight : ButtonLocation.BottomLeft;

    public bool IsPicking { get; private set; }

    public override bool CanUse()
    {
        return !IsPicking;
    }

    public override bool Enabled(RoleBehaviour? role)
    {
        return role is HiderRole
               && PlayerControl.LocalPlayer.HasModifier<PaintingModifier>()
               && (ChameleonGameModeManager.Instance is { CurrentStage: not TimerStage.Revelation } ||
                   CustomButtonUtilities.IsInPractice());
    }

    protected override void OnClick()
    {
        BeginPick();
    }


    /// <summary>key picks sample on release, button picks wait for a click</summary>
    public bool ShouldCommitPick()
    {
        if (!IsPicking) return false;

        return startedWithKey
            ? Input.GetKeyUp(PickKey)
            : Pointer.SelectCommitted();
    }

    public IEnumerator CoPickColor(PlayerCanvasComponent canvas)
    {
        if (!Pointer.TryGetPosition(out var pointer))
        {
            StopPicking();
            RestoreShadow();
            yield break;
        }

        StopPicking();

        yield return new WaitForEndOfFrame();

        BrushStore.Local.SetFromColor(ReadScreenPixel(pointer));

        RestoreShadow();
    }

    private IEnumerator CoPreview()
    {
        var lastSampleAt = -1f;
        var hasLastPointer = false;
        var lastPointer = Vector2.zero;

        while (IsPicking)
        {
            yield return new WaitForEndOfFrame();

            if (!IsPicking) break;

            // ensure shadow gets restored if they stop painting
            if (!PlayerControl.LocalPlayer || !PlayerControl.LocalPlayer.HasModifier<PaintingModifier>())
            {
                StopPicking();
                RestoreShadow();
                break;
            }

            if (!Pointer.TryGetPosition(out var pointer))
            {
                preview.Hide();
                hasLastPointer = false;
                continue;
            }

            var now = Time.realtimeSinceStartup;
            if (!hasLastPointer
                || now - lastSampleAt >= PreviewSampleInterval
                || Vector2.Distance(pointer, lastPointer) >= PreviewMinMovePixels)
            {
                lastSampleAt = now;
                lastPointer = pointer;
                hasLastPointer = true;
                preview.Show(pointer, ReadScreenPixel(pointer));
            }
        }

        preview.Hide();
    }

    private void StopPicking()
    {
        IsPicking = false;
        preview.Hide();
    }

    private static Color ReadScreenPixel(Vector2 screenPosition)
    {
        var x = Mathf.Clamp((int)screenPosition.x, 0, Screen.width - 1);
        var y = Mathf.Clamp((int)screenPosition.y, 0, Screen.height - 1);

        if (!Sampler || !Sampler!.isReadable) // textures become unreadable after time by unity automatically, so i check for that and replace it with a new one
        {
            if (Sampler) UnityEngine.Object.Destroy(Sampler);
            Sampler = new Texture2D(1, 1, TextureFormat.RGB24, false);
        }

        Sampler.ReadPixels(new Rect(x, y, 1, 1), 0, 0, false);

        return Sampler.GetPixel(0, 0);
    }

    public void BeginPick(bool fromKey = false)
    {
        if (IsPicking) return;

        IsPicking = true;
        startedWithKey = fromKey;

        // the shadow overlay tints the whole screen so sampling through it comes back darker
        // than whats actually on the canvas
        // TODO: rework colour picker to ignore shadowquad without disabling
        var shadow = HudManager.Instance?.ShadowQuad;
        if (shadow)
        {
            shadowWasEnabled = shadow!.enabled;
            shadow.enabled = false;
        }

        fungleShadowsModified = false;
        var ship = ShipStatus.Instance;
        if (ship != null && ship.Type == ShipStatus.MapType.Fungle)
        {
            var tint = ship.transform.Find("Backgrounds/Base/OverlayTint");
            var jungleShadow = ship.transform.Find("FungleJungleShadow");

            if (jungleShadow != null)
            {
                jungleShadowWasActive = jungleShadow.gameObject.activeSelf;
                jungleShadow.gameObject.SetActive(false);
                fungleShadowsModified = true;
            }

            if (tint != null)
            {
                tintWasActive = tint.gameObject.activeSelf;
                tint.gameObject.SetActive(false);
                fungleShadowsModified = true;
            }
        }

        Coroutines.Start(CoPreview());
    }

    private void RestoreShadow()
    {
        var shadow = HudManager.Instance?.ShadowQuad;
        if (shadow && (PlayerControl.LocalPlayer == null || PlayerControl.LocalPlayer.Data == null || !PlayerControl.LocalPlayer.Data.IsDead))
            shadow!.enabled = shadowWasEnabled;

        if (!fungleShadowsModified) return;
        fungleShadowsModified = false;

        var ship = ShipStatus.Instance;
        if (ship == null || ship.Type != ShipStatus.MapType.Fungle) return;

        var tint = ship.transform.Find("Backgrounds/Base/OverlayTint");
        var jungleShadow = ship.transform.Find("FungleJungleShadow");
        if (jungleShadow != null) jungleShadow.gameObject.SetActive(jungleShadowWasActive);
        if (tint != null) tint.gameObject.SetActive(tintWasActive);
    }

    public static void CleanupOnSceneChange()
    {
        if (Sampler)
        {
            UnityEngine.Object.Destroy(Sampler);
            Sampler = null;
        }

        var instance = CustomButtonSingleton<PickColorButton>.Instance;
        if (instance == null) return;

        if (instance.IsPicking)
        {
            instance.StopPicking();
            instance.RestoreShadow();
        }

        instance.preview.Destroy();
    }
}