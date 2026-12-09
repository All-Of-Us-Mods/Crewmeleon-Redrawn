using CrewmeleonRedrawn.Utilities;
using CrewmeleonRedrawn.Components;
using Il2CppInterop.Runtime;
using MiraAPI.Patches.Stubs;
using MiraAPI.Roles;
using UnityEngine;
using CrewmeleonRedrawn.GameMode;

namespace CrewmeleonRedrawn.Roles;

public class HiderRole : CrewmateRole, ICustomRole
{
    public string RoleName => "Chameleon";
    public string RoleDescription => "Camouflage to blend in with the map.";
    public string RoleLongDescription => RoleDescription;

    public Color RoleColor => Palette.CrewmateRoleBlue;
    public ModdedRoleTeams Team => ModdedRoleTeams.Crewmate;

    public CustomRoleConfiguration Configuration => new(this)
    {
        RoleHintType = RoleHintType.None
    };

    public Func<bool> VisibleInSettings => () => false;

    private static readonly Dictionary<Type, string[]> ColliderWhitelist = new()
    {
        [typeof(PolusShipStatus)] =
        [
            "blockrock",
            "Outside/RocksNBoxes/rockblock1"
        ],
        [typeof(AirshipStatus)] =
        [
            "Outside",
            "Walls",
            "GapRoom/Walls",
            "GapRoom/GapWall",
            "ViewingDeck/Walls",
            "ViewingDeck/Railing",
            "ViewingDeck/Railings",
            "Cockpit/Walls",
            "Engine/Walls",
            "CargoBay/Walls",
            "MeetingRoom/Walls",
            "Records/Walls",
            "Brig/Walls",
            "Kitchen/Walls",
            "MainHall/Walls",
            "Vault/Walls",
            "Security/Walls",
            "Comms/Walls",
            "Medical/Walls",
            "Showers/Walls",
            "Lounge/Walls",
            "Armory/Walls",
            "Electrical/Walls"
        ]
    };

    private PlayerCanvasComponent? playerCanvas;

    public override void Initialize(PlayerControl player)
    {
        RoleBehaviourStubs.Initialize(this, player);

        if (player.GetPlayerCanvas(out var canvas))
        {
            canvas.Enable();
            playerCanvas = canvas;
        }

        if (!ChameleonOptions.Gameplay.HideOnObjects.Value || ShipStatus.Instance == null)
            return;
        
        var shipLayer = LayerMask.NameToLayer("Ship");
        foreach (var (mapType, colliderWhitelist) in ColliderWhitelist)
        {
            if (ShipStatus.Instance.ObjectClass != Il2CppClassPointerStore.GetNativeClassPointer(mapType)) continue;

            foreach (var path in colliderWhitelist)
            {
                var whitelistedObject = ShipStatus.Instance.transform.Find(path);
                if (!whitelistedObject) continue;

                whitelistedObject.gameObject.layer = shipLayer;
                foreach (var col in whitelistedObject.GetComponentsInChildren<Collider2D>(true))
                {
                    if (!col || col.isTrigger) continue;
                    col.gameObject.layer = shipLayer;
                }
            }

            if (mapType == typeof(AirshipStatus))
            {
                foreach (var edge in ShipStatus.Instance.GetComponentsInChildren<EdgeCollider2D>(true))
                {
                    if (!edge || edge.isTrigger || (1 << edge.gameObject.layer & ChameleonLayers.HideableMask) == 0) continue;
                    if (edge.GetComponentInParent<MovingPlatformBehaviour>() != null || edge.GetComponentInParent<Ladder>() != null) continue;
                    edge.gameObject.layer = shipLayer;
                }
            }

            break;
        }
        
        player.Collider.excludeLayers = ChameleonLayers.HideableMask;
    }

    public override void Deinitialize(PlayerControl targetPlayer)
    {
        RoleBehaviourStubs.Deinitialize(this, targetPlayer);

        if(playerCanvas is not null && playerCanvas)
            playerCanvas.Disable();

        if (targetPlayer && targetPlayer.Collider)
            targetPlayer.Collider.excludeLayers = 0;
    }
}