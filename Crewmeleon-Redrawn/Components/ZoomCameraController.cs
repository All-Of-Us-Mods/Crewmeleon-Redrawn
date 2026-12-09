using CrewmeleonRedrawn.Modifiers;
using MiraAPI.Modifiers;
using Reactor.Utilities.Attributes;
using Reactor.Utilities.Extensions;
using UnityEngine;

namespace CrewmeleonRedrawn.Components;

[RegisterInIl2Cpp]
public class ZoomCameraController(nint cppPtr) : MonoBehaviour(cppPtr)
{
    public static ZoomCameraController Instance { get; private set; }

    private Camera _zoomCamera;
    private MeshRenderer _zoomRend;
    private SpriteRenderer _zoomFrame;
    private RenderTexture? _camRenderTex;
    private Material? _zoomMaterial;
    private FollowerCamera _followerCamera;
    private bool _initialized;
    private float _zoomSize = 1f;
    private Vector2 _centerPosition;

    private const float ZoomRendFraction = 0.75f;

    // the window of the frame is 844px wide. whole sprite is 959
    private const float FrameInnerFraction = 844f / 959f;

    // small gap above the window, need to offset slightly
    private const float FrameOffsetY = -0.037f;
    private const float ZoomStep = 1.25f;

    // a scroll notch is one discrete event, a pinch reports every frame the fingers move
    private const float PinchStep = 1.04f;
    private readonly FloatRange ZoomRange = new (0.3f, 3f);
    public Camera Camera => _zoomCamera;
    public bool IsActive => _zoomCamera && _zoomCamera.gameObject.activeSelf;

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null!;

        if (_zoomCamera != null) _zoomCamera.targetTexture = null;

        if (_camRenderTex != null)
        {
            _camRenderTex.Release();
            Destroy(_camRenderTex);
            _camRenderTex = null;
        }

        if (_zoomMaterial != null)
        {
            Destroy(_zoomMaterial);
            _zoomMaterial = null;
        }

        if (_zoomRend != null)
        {
            _zoomRend.gameObject.Destroy();
            _zoomRend = null!;
        }

        if (_zoomFrame != null)
        {
            _zoomFrame.gameObject.Destroy();
            _zoomFrame = null!;
        }
    }

    private bool EnsureInitialized()
    {
        if (_initialized && _zoomCamera != null && _zoomRend != null && _zoomFrame != null && _followerCamera != null)
            return true;

        var mainCam = Camera.main;
        if (mainCam == null) return false;

        var follower = mainCam.GetComponent<FollowerCamera>();
        if (follower == null) return false;
        _followerCamera = follower;

        if (_zoomCamera == null)
        {
            _zoomCamera = GetComponent<Camera>() ?? gameObject.AddComponent<Camera>();
            _zoomCamera.orthographic = true;
            _zoomCamera.orthographicSize = _zoomSize;
            // main camera clears transparent which left the render texture see through. clear opaque
            // so the zoom view is solid
            _zoomCamera.clearFlags = CameraClearFlags.SolidColor;

            var background = mainCam.backgroundColor;
            background.a = 1f;
            _zoomCamera.backgroundColor = background;
            _zoomCamera.nearClipPlane = mainCam.nearClipPlane;
            _zoomCamera.farClipPlane = mainCam.farClipPlane;
            _zoomCamera.cullingMask = mainCam.cullingMask & ~LayerMask.GetMask("UI");
            _zoomCamera.depth = mainCam.depth - 10;

            _camRenderTex = new RenderTexture(512, 512, 16);
            _zoomCamera.targetTexture = _camRenderTex;
        }

        if (_zoomRend == null)
        {
            var displayObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            displayObj.name = "ZoomCamDisplay";
            displayObj.layer = LayerMask.NameToLayer("UI");
            displayObj.transform.SetParent(mainCam.transform, false);
            displayObj.transform.localPosition = new Vector3(0, 0, 5);
            displayObj.GetComponent<Collider>().Destroy();

            _zoomRend = displayObj.GetComponent<MeshRenderer>();

            // Sprites/Default blends so the quad mixed with the world behind it however opaque the
            // render texture was. Unlit/Texture just ignores alpha
            var zoomShader = Shader.Find("Unlit/Texture") ?? Shader.Find("Sprites/Default");
            _zoomMaterial = new Material(zoomShader) { mainTexture = _camRenderTex };
            _zoomRend.material = _zoomMaterial;
            _zoomRend.sortingOrder = short.MaxValue - 1;
            displayObj.SetActive(false);
        }

        if (_zoomFrame == null)
        {
            var frameObj = new GameObject("ZoomCamFrame") { layer = LayerMask.NameToLayer("UI") };
            frameObj.transform.SetParent(mainCam.transform, false);
            frameObj.transform.localPosition = new Vector3(0, FrameOffsetY, 4.9f);

            _zoomFrame = frameObj.AddComponent<SpriteRenderer>();
            _zoomFrame.sprite = CrewmeleonAssets.ZoomFrame.LoadAsset();
            _zoomFrame.sortingOrder = short.MaxValue;
            frameObj.SetActive(false);
        }

        UpdateRendDisplaySize();
        gameObject.SetActive(false);
        _initialized = true;
        return true;
    }

    public void ToggleDisplay(bool show = true)
    {
        if (!show && !_initialized)
        {
            gameObject.SetActive(false);
            return;
        }

        if (!EnsureInitialized()) return;

        gameObject.SetActive(show);
        if (_zoomRend != null) _zoomRend.gameObject.SetActive(show);
        if (_zoomFrame != null) _zoomFrame.gameObject.SetActive(show);
        if (show && _followerCamera != null && _followerCamera.Target != null)
        {
            _centerPosition = _followerCamera.Target.transform.position + (Vector3)_followerCamera.Offset;
            transform.position = _centerPosition;
        }
    }

    private void Update()
    {
        if (PlayerControl.LocalPlayer == null || (!PlayerControl.LocalPlayer.HasModifier<PaintingModifier>() && IsActive))
        {
            ToggleDisplay(false);
            return;
        }

        UpdateRendDisplaySize();
        HandleScrollZoom();

        if (_followerCamera == null || _followerCamera.Target == null) return;

        _centerPosition = Vector3.Lerp(_centerPosition, _followerCamera.Target.transform.position + (Vector3)_followerCamera.Offset, 5f * Time.deltaTime);
        transform.position = _centerPosition;
    }

    private void HandleScrollZoom()
    {
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) return;

        var scrollWheel = Input.GetAxis("Mouse ScrollWheel");
        var axisRaw = ConsoleJoystick.player.GetAxisRaw(55);

        var zoomIn = false;
        var zoomOut = false;
        var step = ZoomStep;

        if (Input.touchCount == 2)
        {
            var touch0 = Input.GetTouch(0);
            var touch1 = Input.GetTouch(1);

            var touch0PrevPos = touch0.position - touch0.deltaPosition;
            var touch1PrevPos = touch1.position - touch1.deltaPosition;

            var prevTouchDeltaMag = (touch0PrevPos - touch1PrevPos).magnitude;
            var currentTouchDeltaMag = (touch0.position - touch1.position).magnitude;
            var deltaMagnitudeDiff = currentTouchDeltaMag - prevTouchDeltaMag;

            switch (deltaMagnitudeDiff)
            {
                case > 0:
                    zoomIn = true;
                    break;
                case < 0:
                    zoomOut = true;
                    break;
            }

            if (zoomIn || zoomOut) step = PinchStep;
        }

        if (scrollWheel > 0 || axisRaw > 0) zoomIn = true;
        else if (scrollWheel < 0 || axisRaw < 0) zoomOut = true;

        if (!zoomIn && !zoomOut) return;

        var size = _zoomCamera.orthographicSize;
        size = zoomIn ? size / step : size * step;
        _zoomSize = _zoomCamera.orthographicSize = Mathf.Clamp(size, ZoomRange.min, ZoomRange.max);
    }

    private void UpdateRendDisplaySize()
    {
        var mainCam = Camera.main;
        if (mainCam == null || _zoomRend == null) return;

        var worldSize = mainCam.orthographicSize * 2f * ZoomRendFraction;
        _zoomRend.transform.localScale = new Vector3(worldSize, worldSize, 1f);

        if (!_zoomFrame || _zoomFrame.sprite == null) return;

        // measured off the sprite so it holds up whatever pixels per unit it loads at
        var spriteWidth = _zoomFrame.sprite.bounds.size.x;
        if (spriteWidth <= 0f) return;

        var frameScale = worldSize / (spriteWidth * FrameInnerFraction);
        _zoomFrame.transform.localScale = new Vector3(frameScale, frameScale, 1f);
    }

    public static Rect GetRendScreenRect()
    {
        var size = Screen.height * ZoomRendFraction;
        var x = (Screen.width - size) / 2f;
        var y = (Screen.height - size) / 2f;
        return new Rect(x, y, size, size);
    }
}