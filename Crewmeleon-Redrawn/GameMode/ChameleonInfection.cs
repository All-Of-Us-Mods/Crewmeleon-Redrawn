using System.Collections;
using AmongUs.GameOptions;
using BepInEx.Unity.IL2CPP.Utils;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using CrewmeleonRedrawn.Buttons.Hider;
using CrewmeleonRedrawn.GameMode;
using CrewmeleonRedrawn.Modifiers;
using CrewmeleonRedrawn.Networking;
using CrewmeleonRedrawn.Roles;
using CrewmeleonRedrawn.States;
using CrewmeleonRedrawn.Utilities;
using HarmonyLib;
using MiraAPI.Hud;
using MiraAPI.Modifiers;
using MiraAPI.Roles;
using Reactor.Networking.Attributes;
using Reactor.Utilities;
using Object = UnityEngine.Object;

namespace CrewmeleonRedrawn.GameMode;

public static class ChameleonInfection
{
    public static void Infect(PlayerControl target)
    {
        var seekerRole = RoleId.Get<SeekerRole>();
        ChangeRole(target, seekerRole);
        target.StartCoroutine(PlaySeekerAnimation(target));
        if (target.HasModifier<SpectatingModifier>()) target.GetModifierComponent().RemoveModifier<SpectatingModifier>();
        if (target.HasModifier<PaintingModifier>()) target.GetModifierComponent().RemoveModifier<PaintingModifier>();
        ChameleonGameModeManager.Instance!.NotifyOfDeath(target, infected: true);
        if (target.AmOwner)
        {
            CustomButtonSingleton<LockMovementButton>.Instance?.ForceUnlock();
            CustomButtonUtilities.RefreshVisibilityDeferred();
            Coroutines.Start(HudManager.Instance.PlayerCam.CoShakeScreen(0.5f, 1).WrapToManaged());
        }
    }
    
    private static void ChangeRole(PlayerControl player, ushort newRoleType)
    {
        player.roleAssigned = false;

        var data = player.Data;

        if (data.Role)
        {
            data.Role.Deinitialize(player);
        }

        var newRole = RoleManager.Instance.GetRole((RoleTypes)newRoleType);
        var roleBehaviour = Object.Instantiate(newRole, data.gameObject.transform);

        roleBehaviour.Initialize(player);

        if (player.AmOwner && HudManager.Instance)
        {
            HudManager.Instance.SetHudActive(player, roleBehaviour, true);

            if (MeetingHud.Instance || ExileController.Instance)
            {
                HudManager.Instance.SetHudActive(player, roleBehaviour, false);
            }
        }

        player.Data.Role = roleBehaviour;
        player.Data.RoleType = roleBehaviour.Role;

        if (!roleBehaviour.IsDead)
        {
            player.Data.RoleWhenAlive = new Il2CppSystem.Nullable<RoleTypes>(roleBehaviour.Role);
        }

        roleBehaviour.AdjustTasks(player);
        
        player.Data.Role.SpawnTaskHeader(player);
        
        player.MyPhysics.SetBodyType(player.BodyType);
        
        PlayerNameColor.Set(player);
        if (player.AmOwner)
        {
            PlayerControl.AllPlayerControls.ToArray().Do(PlayerNameColor.Set);
        }
    }

    private static IEnumerator PlaySeekerAnimation(PlayerControl player)
    {
        using var movementBlock = player.BlockMovement("seeker spawn animation");
        var introPrefab = HudManager.Instance?.IntroPrefab;
        if (introPrefab != null && player && player.MyPhysics != null)
            yield return player.MyPhysics.CoAnimateCustom(introPrefab.HnSSeekerSpawnAnim);

        if (player)
            player.moveable = true;
    }

    public static void WakeUpSeeker(PlayerControl seeker)
    {
        if (!seeker) return;

        seeker.cosmetics?.SetBodyCosmeticsVisible(true);

        if (seeker.MyPhysics != null)
        {
            seeker.MyPhysics.SetBodyType(seeker.BodyType);

            var anim = seeker.MyPhysics.Animations?.Animator;
            if (anim != null && anim.Paused)
                anim.Resume();

            seeker.MyPhysics.ResetMoveState(false);
            seeker.MyPhysics.ResetAnimState();
            seeker.MyPhysics.Animations?.PlayIdleAnimation();
        }

        if (seeker.AmOwner)
        {
            AirshipSpawnUtility.EnsureValidLocalSpawn();
            seeker.moveable = true;
            seeker.RpcResyncTransform(seeker.cosmetics != null && seeker.cosmetics.FlipX);
        }
    }
}