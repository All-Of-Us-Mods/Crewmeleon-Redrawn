using System.Collections;
using CrewmeleonRedrawn.Buttons.Seeker;
using CrewmeleonRedrawn.GameMode;
using CrewmeleonRedrawn.Networking;
using CrewmeleonRedrawn.Roles;
using CrewmeleonRedrawn.Utilities;
using Il2CppInterop.Runtime.Attributes;
using MiraAPI.GameOptions;
using MiraAPI.Hud;
using Reactor.Utilities;
using Reactor.Utilities.Attributes;
using Reactor.Utilities.Extensions;
using UnityEngine;
using Random = UnityEngine.Random;

namespace CrewmeleonRedrawn.Components;

[RegisterInIl2Cpp]
public class ShotgunComponent(nint cppPtr) : MonoBehaviour(cppPtr)
{
    public PlayerControl Owner;
    public int ZRotation;
        
    private bool _isSplatter;
    private SpriteRenderer _rend;
    private SpriteRenderer _handsRend;
    private SpriteRenderer _muzzleRend;
    private int _lastNetworkedAngle = 0;
    private int _networkedThreshold = 15;
    private float _currentCooldown = 0f;
    private Vector2 _lastAimScreenPos;
    private bool _hasAimScreenPos;
    private bool _initialized;
    private bool _handColorStarted;
    private readonly LayerMask _uiLayer = LayerMask.NameToLayer("UI");

    private void Awake()
    {
        EnsureInitialized();
    }

    public void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;

        _rend = GetComponent<SpriteRenderer>();

        var hands = new GameObject("Hands")
        {
            transform =
            {
                parent = transform,
                localPosition = Vector2.zero,
                localScale = Vector2.one
            },
            layer = gameObject.layer
        };

        _handsRend = hands.AddComponent<SpriteRenderer>();
        _handsRend.sprite = CrewmeleonAssets.Hands.LoadAsset();

        var muzzle = new GameObject("Muzzle")
        {
            transform =
            {
                parent = transform,
                localPosition = new Vector3(1.6f, 0.2f, -0.1f),
                localScale = new Vector3(0.5f, 0.5f, 1)
            },
            layer = gameObject.layer
        };

        _muzzleRend = muzzle.AddComponent<SpriteRenderer>();
        _muzzleRend.sprite = CrewmeleonAssets.MuzzleFlash.LoadAsset();
        muzzle.gameObject.SetActive(false);

        TryStartHandColor();
    }

    public void Initialize(PlayerControl owner)
    {
        Owner = owner;
        EnsureInitialized();
        TryStartHandColor();
    }

    private void OnEnable()
    {
        RefreshHandColor();
    }

    private void RefreshHandColor()
    {
        if (!Owner || !_handsRend || !Owner.cosmetics) return;

        var material = Owner.cosmetics.currentBodySprite?.BodySprite?.material
            ?? Owner.cosmetics.bodySprites?.ToArray().FirstOrDefault()?.BodySprite?.material;
        if (material != null)
            _handsRend.material = material;

        Owner.SetPlayerMaterialColors(_handsRend);
    }

    private void TryStartHandColor()
    {
        if (_handColorStarted || !Owner || !_handsRend) return;
        _handColorStarted = true;
        Coroutines.Start(CoUpdateHandColor(Owner, _handsRend));
    }
    
    private void Update()
    {
        if (!Owner || !_rend || !_handsRend || !_muzzleRend)
        {
            if (HasRawShotInput())
                LogDumpUtility.RecordShotDiagnostic("OwnerNullOrNotLocal", $"ownerNull={Owner == null}");
            return;
        }

        _rend.enabled = _handsRend.enabled = _muzzleRend.enabled = !Owner.onLadder;

        if (!Owner.AmOwner)
        {
            if (HasRawShotInput() && PlayerControl.LocalPlayer == Owner)
                LogDumpUtility.RecordShotDiagnostic("OwnerNullOrNotLocal");
            return;
        }

        var hasShotInput = HasRawShotInput();

        if (Owner.onLadder)
        {
            if (hasShotInput) LogDumpUtility.RecordShotDiagnostic("OnLadder");
            return;
        }

        if (_currentCooldown > 0f)
        {
            _currentCooldown -= Time.deltaTime;
            var chatOpen = HudManager.Instance?.Chat?.IsOpenOrOpening == true;
            if (hasShotInput && !chatOpen)
                LogDumpUtility.RecordShotDiagnostic("CooldownActive", $"remaining={Mathf.Max(0f, _currentCooldown):0.00}s");
            return;
        }

        if (!TryGetShotScreenPosition(out var shotScreenPos)) return;
        if ((ChameleonGameModeManager.Instance == null 
            || ChameleonGameModeManager.Instance.Timer.CurrentStage is not TimerStage.Seeking)
            && !CustomButtonUtilities.IsInPractice())
        {
            var stageName = ChameleonGameModeManager.Instance != null
                ? ChameleonGameModeManager.Instance.Timer.CurrentStage.ToString()
                : "None";
            LogDumpUtility.RecordShotDiagnostic("NotSeekingStage", $"stage={stageName}");
            return;
        }

        if (!gameObject.activeInHierarchy || !_rend.enabled)
        {
            LogDumpUtility.RecordShotDiagnostic("ShotgunInactiveOrHidden");
            return;
        }
        
        Vector2 worldPos = Camera.main!.ScreenToWorldPoint(shotScreenPos);
        
        /* todo: raycast incomplete, fix after release
        var origin = Owner.GetTruePosition();
        var toTarget = worldPos - origin;
        var blockedBy = Physics2D.Raycast(origin, toTarget.normalized, toTarget.magnitude, ChameleonLayers.ShotBlockingMask);
        if (blockedBy.collider) worldPos = blockedBy.point;
        */
        
        // ReSharper disable once Unity.PreferNonAllocApi
        // pre-sizing array is too much of a headache to get correctly, unity already sizes the array with the specific amount of colliders hit
        // player also has a large ass collider anyways (its a trigger collider), but we can use that as the full hitbox instead of expanding it
        var hitPlayerColliders = Physics2D.OverlapCircleAll(worldPos, 0.0001f, Constants.LivingPlayersOnlyMask);

        var victimIds = new List<byte>();
        foreach (var playerCollider in hitPlayerColliders)
        {
            if (victimIds.Count >= ChameleonOptions.Gameplay.ShotgunKillsPerShot) break;
            var victim = playerCollider.GetComponent<PlayerControl>();
            if (!victim || !victim.Data) continue;
            if (victim.Data.Role is SeekerRole) continue;
            if (victimIds.Contains(victim.PlayerId)) continue;
            victimIds.Add(victim.PlayerId);
        }

        if (ShipStatus.Instance != null && ShipStatus.Instance.Type == ShipStatus.MapType.Fungle)
        {
            foreach (var hitCollider in Physics2D.OverlapPointAll(worldPos))
            {
                var mushroom = hitCollider.GetComponentInParent<Mushroom>();
                if (!mushroom) continue;

                Owner.CmdCheckSporeTrigger(mushroom);
                break;
            }
        }

        Owner.RpcShootShotgun(worldPos, Palette.PlayerColors.Random(), victimIds.Count == 0 ? Random.RandomRange(0.05f, 0.10f) : 0f);
        if (victimIds.Count > 0) Owner.RpcSplatKill(victimIds.ToArray(), Random.RandomRange(0.06f, 0.14f));
        
        _currentCooldown = OptionGroupSingleton<GameplayOptions>.Instance.ShotgunCooldown.Value;
    }

    public void ResetState()
    {
        EnsureInitialized();
        _currentCooldown = 0f;
        _lastNetworkedAngle = 0;
        _hasAimScreenPos = false;
        transform.rotation = Quaternion.identity;
        gameObject.SetActive(true);
    }

    public static void CheckInactiveShotDiagnostic()
    {
        var local = PlayerControl.LocalPlayer;
        if (!local || local.Data?.Role is not SeekerRole || local.Data.IsDead) return;
        if (CustomButtonSingleton<ShotgunButton>.Instance is not { Equipped: true }) return;
        if (HudManager.Instance != null && HudManager.Instance.Chat != null && HudManager.Instance.Chat.IsOpenOrOpening) return;
        if (!HasRawShotInput()) return;

        if (!local.GetPlayerShotgun(out var shotgun) || !shotgun || !shotgun.gameObject.activeInHierarchy)
        {
            LogDumpUtility.RecordShotDiagnostic("ShotgunInactiveOrHidden");
        }
    }

    private static bool HasRawShotInput()
    {
        if (!CrewmeleonRedrawnPlugin.IsMobile)
            return Input.GetMouseButtonDown(0);

        for (var i = 0; i < Input.touchCount; i++)
        {
            if (Input.GetTouch(i).phase == TouchPhase.Began)
                return true;
        }

        return Input.touchCount == 0 && Input.GetMouseButtonDown(0);
    }

    [HideFromIl2Cpp]
    private bool TryGetShotScreenPosition(out Vector2 screenPos)
    {
        screenPos = default;
        var chatOpen = HudManager.Instance != null && HudManager.Instance.Chat != null && HudManager.Instance.Chat.IsOpenOrOpening;

        if (!CrewmeleonRedrawnPlugin.IsMobile)
        {
            if (!Input.GetMouseButtonDown(0)) return false;
            if (chatOpen)
            {
                LogDumpUtility.RecordShotDiagnostic("ChatOpen");
                return false;
            }

            if (PassiveButtonManager.Instance != null
                && PassiveButtonManager.Instance.currentOver != null
                && PassiveButtonManager.Instance.currentOver.isActiveAndEnabled
                && PassiveButtonManager.Instance.currentOver.gameObject.layer == _uiLayer)
            {
                LogDumpUtility.RecordShotDiagnostic("UiBlocked", PassiveButtonManager.Instance.currentOver.name);
                return false;
            }

            screenPos = Input.mousePosition;
            return true;
        }

        string? blockedUiName = null;
        for (var i = 0; i < Input.touchCount; i++)
        {
            var touch = Input.GetTouch(i);
            if (touch.phase != TouchPhase.Began) continue;
            if (chatOpen)
            {
                LogDumpUtility.RecordShotDiagnostic("ChatOpen");
                return false;
            }

            if (IsScreenPositionOverUi(touch.position, out var uiName))
            {
                blockedUiName ??= uiName;
                continue;
            }

            screenPos = touch.position;
            _lastAimScreenPos = screenPos;
            _hasAimScreenPos = true;
            return true;
        }

        if (blockedUiName != null)
        {
            LogDumpUtility.RecordShotDiagnostic("UiBlocked", blockedUiName);
            return false;
        }

        if (Input.touchCount == 0 && Input.GetMouseButtonDown(0))
        {
            if (chatOpen)
            {
                LogDumpUtility.RecordShotDiagnostic("ChatOpen");
                return false;
            }

            Vector2 mousePos = Input.mousePosition;
            if (IsScreenPositionOverUi(mousePos, out var mouseUiName))
            {
                LogDumpUtility.RecordShotDiagnostic("UiBlocked", mouseUiName);
                return false;
            }

            screenPos = mousePos;
            _lastAimScreenPos = screenPos;
            _hasAimScreenPos = true;
            return true;
        }

        return false;
    }

    [HideFromIl2Cpp]
    private bool TryGetAimScreenPosition(out Vector2 screenPos)
    {
        if (!CrewmeleonRedrawnPlugin.IsMobile)
        {
            screenPos = Input.mousePosition;
            return true;
        }

        for (var i = 0; i < Input.touchCount; i++)
        {
            var touch = Input.GetTouch(i);
            if (IsScreenPositionOverUi(touch.position, out _)) continue;

            _lastAimScreenPos = touch.position;
            _hasAimScreenPos = true;
            screenPos = _lastAimScreenPos;
            return true;
        }

        screenPos = _lastAimScreenPos;
        return _hasAimScreenPos;
    }

    [HideFromIl2Cpp]
    private bool IsScreenPositionOverUi(Vector2 screenPos, out string uiObjectName)
    {
        uiObjectName = string.Empty;
        var uiCam = HudManager.Instance != null ? HudManager.Instance.UICamera : null;
        if (uiCam == null) return false;

        Vector2 uiWorld = uiCam.ScreenToWorldPoint(screenPos);
        var hits = Physics2D.OverlapPointAll(uiWorld, 1 << _uiLayer);
        foreach (var hit in hits)
        {
            if (!hit || !hit.gameObject.activeInHierarchy) continue;

            if (hit.GetComponentInParent<PassiveButton>() is { isActiveAndEnabled: true } pb)
            {
                uiObjectName = pb.name;
                return true;
            }
            if (hit.GetComponentInParent<UiElement>() is { isActiveAndEnabled: true } ui)
            {
                uiObjectName = ui.name;
                return true;
            }
            if (hit.GetComponentInParent<ActionButton>() is { isActiveAndEnabled: true } ab)
            {
                uiObjectName = ab.name;
                return true;
            }
            if (hit.GetComponentInParent<VirtualJoystick>() is { isActiveAndEnabled: true } vj)
            {
                uiObjectName = vj.name;
                return true;
            }
            if (hit.GetComponentInParent<ToggleButtonBehaviour>() is { isActiveAndEnabled: true } tb)
            {
                uiObjectName = tb.name;
                return true;
            }
            if (hit.GetComponentInParent<ChatController>() is { isActiveAndEnabled: true } cc)
            {
                uiObjectName = cc.name;
                return true;
            }
        }

        return false;
    }

    [HideFromIl2Cpp]
    public IEnumerator CoFlashMuzzle()
    {
        _muzzleRend.gameObject.SetActive(true);
        yield return new WaitForSeconds(0.2f);
        _muzzleRend.gameObject.SetActive(false);
    }

    private void FixedUpdate()
    {
        if (!Owner || !_rend || !_handsRend) return;

        if (!Owner.AmOwner) // sync shotgun rotation, lerp to make it smoothy
        {
            transform.rotation = Quaternion.Lerp(transform.rotation, Quaternion.Euler(0, 0, ZRotation), Time.deltaTime * 10f);
        }

        var shouldFlip = transform.eulerAngles.z is > 90 and < 270;
        _rend.flipY = _handsRend.flipY = shouldFlip;
        transform.localPosition = new Vector3(shouldFlip ? -0.55f : 0.55f, transform.localPosition.y, transform.localPosition.z);
        _muzzleRend.transform.localPosition = new Vector3(_muzzleRend.transform.localPosition.x, shouldFlip ? -0.2f : 0.2f, -0.1f);

        if (Owner.MyPhysics.Velocity.sqrMagnitude < 0.0001f)
        {
            Owner.cosmetics.SetFlipX(shouldFlip);
        }
        
        if (!Owner.AmOwner || !Application.isFocused) return;
        if (!TryGetAimScreenPosition(out var aimScreenPos)) return;
        
        var vector = Camera.main!.ScreenToWorldPoint(aimScreenPos) - Owner.transform.position;
        vector.Normalize();

        var num = Mathf.Atan2(vector.y, vector.x);
        if (transform.lossyScale.x < 0f)
        {
            num += 3.1415927f;
        }

        var clamped = ClampAngle(num * 57.29578f, transform.eulerAngles.z);
        transform.rotation = Quaternion.Euler(0f, 0f, clamped);

        if (!(Mathf.Abs(Mathf.DeltaAngle(_lastNetworkedAngle, transform.eulerAngles.z)) > _networkedThreshold)) return;

        _lastNetworkedAngle = (int) transform.eulerAngles.z;
        Owner.RpcSyncShotgun(_lastNetworkedAngle);
    }

    private static float ClampAngle(float angle, float previousAngle)
    {
        const float guard = 10f;

        var upDelta = Mathf.DeltaAngle(90f, angle);
        if (Mathf.Abs(upDelta) < guard)
        {
            return 90f + guard * Mathf.Sign(Mathf.DeltaAngle(90f, previousAngle));
        }

        var downDelta = Mathf.DeltaAngle(270f, angle);
        if (Mathf.Abs(downDelta) < guard)
        {
            return 270f + guard * Mathf.Sign(Mathf.DeltaAngle(270f, previousAngle));
        }

        return angle;
    }

    public static void CreateShotgun(PlayerControl player)
    {
        var shotgunObj = new GameObject("Shotgun")
        {
            transform =
            {
                parent = player.transform,
                localPosition = new Vector3(0.55f, -0.1f, -1),
                localScale = new Vector3(0.55f, 0.55f, 1)
            },
            layer = player.gameObject.layer
        };
        var spriteRend = shotgunObj.AddComponent<SpriteRenderer>();
        spriteRend.sprite = CrewmeleonAssets.Shotgun.LoadAsset();

        var shotgun = shotgunObj.AddComponent<ShotgunComponent>();
        shotgun.Initialize(player);
        shotgunObj.SetActive(false);
    }

    private static IEnumerator CoUpdateHandColor(PlayerControl player, SpriteRenderer handsRend)
    {
        yield return new WaitForSeconds(0.5f);
        if (!player || !handsRend || !player.cosmetics) yield break;

        var material = player.cosmetics.currentBodySprite?.BodySprite?.material
            ?? player.cosmetics.bodySprites?.ToArray().FirstOrDefault()?.BodySprite?.material;
        if (material != null)
            handsRend.material = material;

        player.SetPlayerMaterialColors(handsRend);
    }
}