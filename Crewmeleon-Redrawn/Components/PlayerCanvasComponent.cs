using CrewmeleonRedrawn.Buttons.Hider;
using CrewmeleonRedrawn.GameMode;
using CrewmeleonRedrawn.Modifiers;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MiraAPI.GameOptions;
using MiraAPI.Hud;
using MiraAPI.Modifiers;
using Reactor.Networking.Rpc;
using Reactor.Utilities;
using Reactor.Utilities.Attributes;
using Reactor.Utilities.Extensions;
using UnityEngine;

namespace CrewmeleonRedrawn.Components;

[RegisterInIl2Cpp]
public class PlayerCanvasComponent(nint cppPtr) : MonoBehaviour(cppPtr)
{
    public PlayerControl Player { get; set; }
    public static BrushSettings Brush => BrushStore.Local;
    
    // the ring in BrushCursor.png stops a pixel short of the sprite edge
    private const float CursorEdgeFraction = 62f / 64f;

    // how far off canvas the brush centre can go and still paint.
    // allows people to use the edge of the brush to paint instead of the center
    private const int MaxOffCanvas = 32;

    private SpriteRenderer _playerRend;
    private SpriteRenderer _canvasRend;
    private SpriteRenderer _outlineRend;
    private SpriteRenderer _brushCursor;
    private Texture2D _texture;
    private Vector2Int? _lastPixel;

    // the click that finishes a colour pick shouldnt also start a stroke
    private bool _paintBlockedUntilRelease;
    private List<PaintStroke> _strokes;

    // past UndoDepth the oldest stroke is baked into the flattened canvas and dropped
    private const int UndoDepth = 8;
    private readonly List<StrokeUndo> _undoCache = [];
    private Color32[] _flattened;
    private List<Vector2Int> _pendingPoints;
    private BrushStamp _pendingBrush;

    private int _width;
    private int _height;
    
    private Color32[] _buffer;
    private bool[] _paintable;

    // a stroke draws as one layer, stamps build up coverage and colour goes down once on top of
    // the pre stroke canvas. blending each stamp on its own pushed a 50% brush to ~99%
    private Color32[] _baseBuffer;
    private float[] _coverage;
    private bool[] _touchedFlag;
    private readonly List<int> _touched = [];
    private readonly List<int> _recompose = [];

    // falloff weights for the hardness slider, (2r+1)^2
    private float[] _kernel = [];
    private int _kernelRadius = -1;
    private byte _kernelHardness;

    // mark modified area dirty to avoid having to upload just the touched region each frame, not all 34k pixels
    private int _dirtyMinX, _dirtyMinY, _dirtyMaxX, _dirtyMaxY;
    private bool _dirty;

    private bool _initialized;

    private void Awake()
    {
        if (!_initialized)
            gameObject.SetActive(false);
    }

    /// <summary>
    /// Unity only runs Start on an active object and not until next frame. role assignment comes
    /// in on an RPC and touches the canvas straight away, and throwing there drops the connection,
    /// so setup has to be callable whenever
    /// </summary>
    private void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;

        var playerSprite = CrewmeleonAssets.PlayerSprite.LoadAsset();
        var source = playerSprite.texture;
        source.filterMode = FilterMode.Point; // removes outline

        var pivot = new Vector2(
            playerSprite.pivot.x / playerSprite.rect.width,
            playerSprite.pivot.y / playerSprite.rect.height
        );

        _playerRend = gameObject.AddComponent<SpriteRenderer>();
        _playerRend.sprite = Sprite.Create(source, playerSprite.rect, pivot, playerSprite.pixelsPerUnit);

        _texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point, // removes outline

            // default is Repeat, which wraps a stray out of range write to the far side
            wrapMode = TextureWrapMode.Clamp
        };

        _width = source.width;
        _height = source.height;

        // kept so strokes can blend against what is already down
        _buffer = new Color32[_width * _height];
        _baseBuffer = new Color32[_width * _height];
        _flattened = new Color32[_width * _height];
        _coverage = new float[_width * _height];
        _touchedFlag = new bool[_width * _height];
        ClearBuffer();
        _texture.SetPixels32(new Il2CppStructArray<Color32>(_buffer));
        _texture.Apply();

        var overlayObj = new GameObject("Canvas");
        overlayObj.transform.SetParent(transform, false);
        overlayObj.transform.localPosition = new Vector3(0, 0, -0.0001f);
        _canvasRend = overlayObj.AddComponent<SpriteRenderer>();
        _canvasRend.sprite = Sprite.Create(_texture, playerSprite.rect, pivot, playerSprite.pixelsPerUnit);
        
        var outlineObj = new GameObject("Outline");
        outlineObj.transform.SetParent(overlayObj.transform, false);
        outlineObj.transform.localPosition = new Vector3(0, 0, -0.0005f);
        _outlineRend = outlineObj.AddComponent<SpriteRenderer>();
        var outlineOpacity = ChameleonOptions.Outline.OutlineStrengthOption.Value.Opacity();
        _outlineRend.sprite = CrewmeleonAssets.PlayerSpriteOutline.LoadAsset();
        _outlineRend.color = new Color(1f, 1f, 1f, outlineOpacity);

        // makes a list of transparent pixels so you cant paint outside the mogus
        var pixels = source.GetPixels();
        _paintable = new bool[_width * _height];
        for (var i = 0; i < pixels.Length; i++) _paintable[i] = pixels[i].a > 0;

        _strokes = [];
        _pendingPoints = [];
        
        gameObject.SetActive(false);
    }

    public void Enable()
    {
        EnsureInitialized();

        var zValue = OptionGroupSingleton<GameplayOptions>.Instance.HideOnObjects
                     || OptionGroupSingleton<GameplayOptions>.Instance.AlwaysOnTop
            ? -0.3f
            : 0f;
        transform.localPosition = new Vector3(0f, 0f, zValue);

        gameObject.SetActive(true);
        _playerRend.material = Player.cosmetics?.currentBodySprite?.BodySprite?.material
            ?? Player.cosmetics?.bodySprites?.ToArray().FirstOrDefault()?.BodySprite?.material;
        Player.cosmetics.Visible = false;
        Player.cosmetics.lockVisible = true;
    }

    public void Disable()
    {
        if (!_initialized) return;

        Player.cosmetics.lockVisible = false;
        Player.cosmetics.Visible = true;
        gameObject.SetActive(false);
    }

    private void Update()
    {
        if (!_initialized || !Player || !_playerRend || !_canvasRend || !_texture)
            return;

        _playerRend.flipX = _outlineRend.flipX = _canvasRend.flipX = Player.cosmetics.FlipX;

        if (!Player.AmOwner || !Player.HasModifier<PaintingModifier>())
        {
            ShowBrushCursor(false);
            return;
        }

        HandleBrushRadiusScroll();
        UpdateBrushCursor();

        // couldn't have done it in the button itself because buttons dont have update only fixed update
        var pickColorButton = CustomButtonSingleton<PickColorButton>.Instance;
        if (pickColorButton != null && pickColorButton.ShouldCommitPick())
        {
            Coroutines.Start(pickColorButton.CoPickColor(this));
 
            // CoPickColor clears IsPicking before it yields so without this the button youre
            // still holding starts painting next frame
            _paintBlockedUntilRelease = true;
            FinishAnyStroke();
            return;
        }

        // dragging to pick a colour shouldnt leave a stroke behind
        if (pickColorButton is { IsPicking: true }) return;

        if (OptionGroupSingleton<GameplayOptions>.Instance.AllowUndo.Value
            && Input.GetKey(KeyCode.LeftControl) && Input.GetKeyDown(KeyCode.Z))
        {
            UndoLastLocalStroke();
            return;
        }

        if (Input.GetKeyDown(PickColorButton.PickKey))
        {
            // otherwise a stroke interrupted mid drag never gets sent or recorded
            FinishAnyStroke();
            pickColorButton?.BeginPick(fromKey: true);
            return;
        }

        // the first touch also reads as mouse button 0, so a pinch would paint with one finger
        // while the other zooms. blocked until every finger lifts so the stroke cant resume midway
        if (Input.touchCount >= 2)
        {
            _paintBlockedUntilRelease = true;
            FinishAnyStroke();
            return;
        }

        if (_paintBlockedUntilRelease)
        {
            if (!Input.GetMouseButton(0)) _paintBlockedUntilRelease = false;
            return;
        }

        if (!Input.GetMouseButton(0)
            || !TryGetPixelAtMouse(out var x, out var y))
        {
            if (_lastPixel.HasValue) EndStroke();

            _lastPixel = null;
            return;
        }

        // centre can sit off the body. StampCircle masks per pixel so only drawable ones change
        var point = new Vector2Int(
            Mathf.Clamp(x, -MaxOffCanvas, _width + MaxOffCanvas),
            Mathf.Clamp(y, -MaxOffCanvas, _height + MaxOffCanvas));

        if (!_lastPixel.HasValue)
        {
            _pendingBrush = BrushStamp.From(Brush);
            _pendingPoints.Clear();
            _pendingPoints.Add(point);

            BeginStroke();
            StampCircle(point, _pendingBrush);
        }
        else if (_lastPixel.Value != point)
        {
            _pendingPoints.Add(point);
            StampLine(_lastPixel.Value, point, _pendingBrush);
        }

        CompositeStroke(_pendingBrush);

        if (_pendingPoints.Count >= PointsPerChunk * 16)
        {
            EndStroke();
            _pendingBrush = BrushStamp.From(Brush);
            _pendingPoints.Clear();
            _pendingPoints.Add(point);
            BeginStroke();
            StampCircle(point, _pendingBrush);
            CompositeStroke(_pendingBrush);
        }

        _lastPixel = point;
        Flush();
    }

    private void UpdateBrushCursor()
    {
        if (!_brushCursor) CreateBrushCursor();

        if (CustomButtonSingleton<PickColorButton>.Instance is { IsPicking: true }
            || !TryGetWorldMouse(out var worldMouse))
        {
            ShowBrushCursor(false);
            return;
        }

        ShowBrushCursor(true);

        // StampCircle covers Brush.Radius texture pixels and the canvas renders scaled down
        var paintedDiameter = (Brush.Radius * 2 + 1)
                              / _canvasRend.sprite.pixelsPerUnit
                              * _canvasRend.transform.lossyScale.x;

        // measured off the sprite so it holds up whatever pixels per unit it loads at
        var spriteWidth = _brushCursor.sprite.bounds.size.x;
        if (spriteWidth <= 0f) return;

        var scale = paintedDiameter / (spriteWidth * CursorEdgeFraction);

        _brushCursor.transform.position = new Vector3(worldMouse.x, worldMouse.y, _canvasRend.transform.position.z - 0.01f);
        _brushCursor.transform.localScale = new Vector3(scale, scale, 1f);
        _brushCursor.color = Brush.Color;
    }

    private void CreateBrushCursor()
    {
        var cursorObj = new GameObject("BrushCursor") { layer = gameObject.layer };

        _brushCursor = cursorObj.AddComponent<SpriteRenderer>();
        _brushCursor.sprite = CrewmeleonAssets.BrushCursor.LoadAsset();

        cursorObj.SetActive(false);
    }

    private void ShowBrushCursor(bool show)
    {
        if (_brushCursor && _brushCursor.gameObject.activeSelf != show)
            _brushCursor.gameObject.SetActive(show);
    }

    private void OnDisable()
    {
        ShowBrushCursor(false);
    }

    private void OnDestroy()
    {
        if (_brushCursor) _brushCursor.gameObject.Destroy();
        if (_playerRend != null && _playerRend.sprite != null) Destroy(_playerRend.sprite);
        if (_canvasRend != null && _canvasRend.sprite != null) Destroy(_canvasRend.sprite);
        if (_texture != null) Destroy(_texture);
    }

    private void HandleBrushRadiusScroll()
    {
        if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;

        var scrollWheel = Input.GetAxis("Mouse ScrollWheel");
        if (scrollWheel == 0) return;

        Brush.Radius += scrollWheel > 0 ? 1 : -1;
    }

    // max points per stroke packet chunk.
    private const int PointsPerChunk = 120;
    private uint _nextLocalSequenceId;

    private static void SendStroke(uint strokeId, BrushStamp brush, Vector2Int[] points)
    {
        if (points.Length == 0) return;

        var local = PlayerControl.LocalPlayer;
        var chunkCount = (points.Length + PointsPerChunk - 1) / PointsPerChunk;

        for (var chunkIndex = 0; chunkIndex < chunkCount; chunkIndex++)
        {
            var offset = chunkIndex * PointsPerChunk;
            var take = Mathf.Min(PointsPerChunk, points.Length - offset);
            var chunk = new Vector2Int[take];
            Array.Copy(points, offset, chunk, 0, take);

            Rpc<RpcSendStroke>.Instance.Send(local,
                new StrokeChunk(strokeId, (uint)chunkIndex, (uint)chunkCount, brush, chunk), true);
        }
    }

    /// <summary>finishes whatever stroke is in progress, for input that interrupts a drag</summary>
    private void FinishAnyStroke()
    {
        if (_lastPixel.HasValue) EndStroke();
        _lastPixel = null;
    }

    private void EndStroke()
    {
        if (_pendingPoints.Count == 0) return;

        var points = _pendingPoints.ToArray();
        _pendingPoints.Clear();

        var undo = OptionGroupSingleton<GameplayOptions>.Instance.AllowUndo.Value ? CaptureUndo() : default;
        ClearStrokeState();

        TrimHistory();

        var strokeId = _nextLocalSequenceId++;
        _strokes.Add(new PaintStroke(strokeId, _pendingBrush, points));
        _undoCache.Add(undo);
        SendStroke(strokeId, _pendingBrush, points);
    }

    public const int MaxPointsPerChunk = 256;
    public const int MaxChunksPerStroke = 64;
    public const int MaxTotalPointsPerStroke = 8192;
    public const int MaxPendingRemoteStrokes = 32;
    public const int MaxPendingRemoteUndos = 32;
    private const float StaleRemoteStrokeTimeoutSeconds = 15f;

    private sealed class RemoteStrokeAssembly(uint chunkCount, float createdAt)
    {
        public readonly Vector2Int[][] Chunks = new Vector2Int[chunkCount][];
        public BrushStamp Brush;
        public bool HasBrush;
        public int ReceivedChunks;
        public int TotalPoints;
        public float LastUpdatedAt = createdAt;

        public bool IsComplete => HasBrush && ReceivedChunks == Chunks.Length;
    }

    private readonly Dictionary<uint, RemoteStrokeAssembly> _remoteStrokes = [];
    private readonly Dictionary<uint, uint> _remoteUndos = [];
    private readonly Dictionary<uint, float> _remoteUndoTimes = [];
    private uint _nextRemoteSequenceId;

    public void ReceiveRemoteStrokeChunk(StrokeChunk chunk)
    {
        EnsureInitialized();

        var now = Time.realtimeSinceStartup;
        PruneStaleRemoteStrokes(now);

        if (chunk.ChunkCount == 0
            || chunk.ChunkCount > MaxChunksPerStroke
            || chunk.ChunkIndex >= chunk.ChunkCount
            || chunk.Points is null
            || chunk.Points.Length == 0
            || chunk.Points.Length > MaxPointsPerChunk
            || chunk.StrokeId < _nextRemoteSequenceId)
        {
            return;
        }

        if (chunk.IsFirst && (chunk.Brush.Radius < BrushSettings.MinRadius || chunk.Brush.Radius > BrushSettings.MaxRadius))
            return;

        var isNew = false;
        if (!_remoteStrokes.TryGetValue(chunk.StrokeId, out var stroke))
        {
            if (_remoteStrokes.Count >= MaxPendingRemoteStrokes)
                return;

            stroke = new RemoteStrokeAssembly(chunk.ChunkCount, now);
            _remoteStrokes.Add(chunk.StrokeId, stroke);
            isNew = true;
        }
        else if (stroke.Chunks.Length != chunk.ChunkCount)
        {
            return;
        }

        var chunkIndex = (int)chunk.ChunkIndex;
        if (stroke.Chunks[chunkIndex] != null) return;

        if (stroke.TotalPoints + chunk.Points.Length > MaxTotalPointsPerStroke)
        {
            if (isNew) _remoteStrokes.Remove(chunk.StrokeId);
            return;
        }

        var clampedPoints = new Vector2Int[chunk.Points.Length];
        for (var i = 0; i < chunk.Points.Length; i++)
        {
            clampedPoints[i] = new Vector2Int(
                Mathf.Clamp(chunk.Points[i].x, -MaxOffCanvas, _width + MaxOffCanvas),
                Mathf.Clamp(chunk.Points[i].y, -MaxOffCanvas, _height + MaxOffCanvas));
        }

        stroke.Chunks[chunkIndex] = clampedPoints;
        stroke.ReceivedChunks++;
        stroke.TotalPoints += clampedPoints.Length;
        stroke.LastUpdatedAt = now;

        if (chunk.IsFirst)
        {
            stroke.Brush = chunk.Brush;
            stroke.HasBrush = true;
        }

        ApplyCompletedRemoteActions();
    }

    private void PruneStaleRemoteStrokes(float now)
    {
        if (_remoteStrokes.Count > 0)
        {
            List<uint>? expired = null;
            foreach (var (strokeId, assembly) in _remoteStrokes)
            {
                if (!assembly.IsComplete && now - assembly.LastUpdatedAt > StaleRemoteStrokeTimeoutSeconds)
                {
                    expired ??= [];
                    expired.Add(strokeId);
                }
            }

            if (expired != null)
            {
                foreach (var strokeId in expired)
                    _remoteStrokes.Remove(strokeId);

                while (expired.Contains(_nextRemoteSequenceId))
                    _nextRemoteSequenceId++;
            }
        }

        if (_remoteUndoTimes.Count > 0)
        {
            List<uint>? expiredUndos = null;
            foreach (var (seqId, queuedAt) in _remoteUndoTimes)
            {
                if (now - queuedAt > StaleRemoteStrokeTimeoutSeconds)
                {
                    expiredUndos ??= [];
                    expiredUndos.Add(seqId);
                }
            }

            if (expiredUndos != null)
            {
                foreach (var seqId in expiredUndos)
                {
                    _remoteUndos.Remove(seqId);
                    _remoteUndoTimes.Remove(seqId);
                }
            }
        }

        if ((_remoteStrokes.Count > 0 || _remoteUndos.Count > 0)
            && !_remoteStrokes.ContainsKey(_nextRemoteSequenceId)
            && !_remoteUndos.ContainsKey(_nextRemoteSequenceId))
        {
            var oldestPendingAt = float.MaxValue;
            var minQueuedId = uint.MaxValue;

            foreach (var (strokeId, assembly) in _remoteStrokes)
            {
                if (strokeId < minQueuedId) minQueuedId = strokeId;
                if (assembly.LastUpdatedAt < oldestPendingAt) oldestPendingAt = assembly.LastUpdatedAt;
            }

            foreach (var strokeId in _remoteUndos.Keys)
            {
                if (strokeId < minQueuedId) minQueuedId = strokeId;
                if (_remoteUndoTimes.TryGetValue(strokeId, out var queuedAt) && queuedAt < oldestPendingAt)
                    oldestPendingAt = queuedAt;
            }

            if (minQueuedId != uint.MaxValue
                && minQueuedId > _nextRemoteSequenceId
                && now - oldestPendingAt > StaleRemoteStrokeTimeoutSeconds)
            {
                _nextRemoteSequenceId = minQueuedId;
                ApplyCompletedRemoteActions();
            }
        }
    }

    public void ReceiveRemoteUndo(StrokeUndoRequest request)
    {
        EnsureInitialized();

        var now = Time.realtimeSinceStartup;
        PruneStaleRemoteStrokes(now);

        if (request.SequenceId < _nextRemoteSequenceId
            || _remoteUndos.ContainsKey(request.SequenceId)
            || _remoteUndos.Count >= MaxPendingRemoteUndos)
        {
            return;
        }

        _remoteUndos.Add(request.SequenceId, request.StrokeId);
        _remoteUndoTimes[request.SequenceId] = now;
        ApplyCompletedRemoteActions();
    }

    private void ApplyCompletedRemoteActions()
    {
        while (true)
        {
            if (_remoteUndos.Remove(_nextRemoteSequenceId, out var undoneStrokeId))
            {
                _remoteUndoTimes.Remove(_nextRemoteSequenceId);
                _nextRemoteSequenceId++;
                UndoStroke(undoneStrokeId);
                continue;
            }

            if (!_remoteStrokes.TryGetValue(_nextRemoteSequenceId, out var stroke) || !stroke.IsComplete) return;

            var pointCount = 0;
            foreach (var chunk in stroke.Chunks) pointCount += chunk.Length;

            var points = new Vector2Int[pointCount];
            var offset = 0;
            foreach (var chunk in stroke.Chunks)
            {
                Array.Copy(chunk, 0, points, offset, chunk.Length);
                offset += chunk.Length;
            }

            var strokeId = _nextRemoteSequenceId;
            _remoteStrokes.Remove(strokeId);
            _nextRemoteSequenceId++;
            ApplyStroke(new PaintStroke(strokeId, stroke.Brush, points));
        }
    }

    public void ApplyStroke(PaintStroke stroke)
    {
        EnsureInitialized();

        TrimHistory();

        _strokes.Add(stroke);
        _undoCache.Add(
            Rasterize(stroke, captureUndo: OptionGroupSingleton<GameplayOptions>.Instance.AllowUndo.Value));

        Flush();
    }

    /// <summary>undo from outside the input loop, so a half drawn stroke still lands first</summary>
    public void UndoLastLocalStroke()
    {
        if (!OptionGroupSingleton<GameplayOptions>.Instance.AllowUndo.Value) return;

        FinishAnyStroke();
        UndoLocalStroke();
    }

    private void UndoLocalStroke()
    {
        if (_strokes.Count == 0) return;

        var strokeId = _strokes[^1].Id;
        UndoStroke(strokeId);

        var request = new StrokeUndoRequest(_nextLocalSequenceId++, strokeId);
        Rpc<RpcUndoStroke>.Instance.Send(PlayerControl.LocalPlayer, request, true);
    }

    /// <summary>drops the last stroke by putting back the pixels it covered</summary>
    private void UndoStroke(uint strokeId)
    {
        EnsureInitialized();

        if (!OptionGroupSingleton<GameplayOptions>.Instance.AllowUndo.Value
            || _strokes.Count == 0
            || _strokes[^1].Id != strokeId)
            return;

        _strokes.RemoveAt(_strokes.Count - 1);

        if (_undoCache.Count > 0)
        {
            Restore(_undoCache[^1]);
            _undoCache.RemoveAt(_undoCache.Count - 1);
        }

        Flush();
    }

    private StrokeUndo CaptureUndo()
    {
        if (_touched.Count == 0) return default;

        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var index in _touched)
        {
            var x = index % _width;
            var y = index / _width;

            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }

        var width = maxX - minX + 1;
        var height = maxY - minY + 1;
        var pixels = new Color32[width * height];

        for (var row = 0; row < height; row++)
        {
            Array.Copy(_baseBuffer, (minY + row) * _width + minX, pixels, row * width, width);
        }

        return new StrokeUndo(minX, minY, width, height, pixels);
    }

    private void Restore(StrokeUndo undo)
    {
        if (!undo.HasPixels) return;

        for (var row = 0; row < undo.Height; row++)
        {
            Array.Copy(undo.Pixels, row * undo.Width, _buffer, (undo.Y + row) * _width + undo.X, undo.Width);
        }

        MarkDirty(undo.X, undo.Y);
        MarkDirty(undo.X + undo.Width - 1, undo.Y + undo.Height - 1);
    }

    /// <summary>bakes the oldest stroke into the flattened canvas once history gets too deep</summary>
    private void TrimHistory()
    {
        if (_strokes.Count < UndoDepth) return;

        var oldest = _strokes[0];
        _strokes.RemoveAt(0);
        if (_undoCache.Count > 0) _undoCache.RemoveAt(0);

        var live = _buffer;
        _buffer = _flattened;

        Rasterize(oldest);

        _flattened = _buffer;
        _buffer = live;
    }

    private StrokeUndo Rasterize(PaintStroke stroke, bool captureUndo = false)
    {
        if (stroke.Points.Length == 0) return default;

        BeginStroke();

        StampCircle(stroke.Points[0], stroke.Brush);
        for (var i = 1; i < stroke.Points.Length; i++)
        {
            StampLine(stroke.Points[i - 1], stroke.Points[i], stroke.Brush);
        }

        CompositeStroke(stroke.Brush);

        var undo = captureUndo ? CaptureUndo() : default;
        ClearStrokeState();

        return undo;
    }

    private void ClearBuffer()
    {
        Array.Clear(_buffer, 0, _buffer.Length);
        if (_flattened != null) Array.Clear(_flattened, 0, _flattened.Length);
        MarkDirty(0, 0);
        MarkDirty(_width - 1, _height - 1);
    }

    private void MarkDirty(int x, int y)
    {
        if (!_dirty)
        {
            _dirtyMinX = _dirtyMaxX = x;
            _dirtyMinY = _dirtyMaxY = y;
            _dirty = true;
            return;
        }

        if (x < _dirtyMinX) _dirtyMinX = x;
        if (x > _dirtyMaxX) _dirtyMaxX = x;
        if (y < _dirtyMinY) _dirtyMinY = y;
        if (y > _dirtyMaxY) _dirtyMaxY = y;
    }

    /// <summary>uploads just the region touched since the last flush</summary>
    private void Flush()
    {
        if (!_dirty) return;

        var w = _dirtyMaxX - _dirtyMinX + 1;
        var h = _dirtyMaxY - _dirtyMinY + 1;

        var block = new Color32[w * h];
        for (var row = 0; row < h; row++)
        {
            Array.Copy(_buffer, (_dirtyMinY + row) * _width + _dirtyMinX, block, row * w, w);
        }

        _texture.SetPixels32(_dirtyMinX, _dirtyMinY, w, h, new Il2CppStructArray<Color32>(block));
        _texture.Apply(false);

        _dirty = false;
    }

    /// <summary>
    /// falloff weights for the current radius and hardness, rebuilt only when those change. keeps
    /// the sqrt and curve maths to once per brush instead of once per stamped pixel
    /// </summary>
    private void EnsureKernel(BrushStamp brush)
    {
        if (_kernelRadius == brush.Radius && _kernelHardness == brush.Hardness) return;

        _kernelRadius = brush.Radius;
        _kernelHardness = brush.Hardness;

        var r = brush.Radius;
        var size = 2 * r + 1;
        _kernel = new float[size * size];

        for (var dy = -r; dy <= r; dy++)
        for (var dx = -r; dx <= r; dx++)
        {
            _kernel[(dy + r) * size + (dx + r)] = brush.WeightAt(dx, dy);
        }
    }

    private static bool TryGetWorldMouse(out Vector2 worldMouse)
    {
        worldMouse = default;

        var zoom = ZoomCameraController.Instance;

        if (zoom != null && zoom.IsActive)
        {
            var rect = ZoomCameraController.GetRendScreenRect();
            var mouse = Input.mousePosition;
            if (!rect.Contains(mouse)) return false;

            var u = (mouse.x - rect.x) / rect.width;
            var v = (mouse.y - rect.y) / rect.height;

            var cam = zoom.Camera;
            var camPos = cam.transform.position;
            worldMouse = new Vector2(
                camPos.x + (u - 0.5f) * cam.orthographicSize * 2f * cam.aspect,
                camPos.y + (v - 0.5f) * cam.orthographicSize * 2f
            );

            return true;
        }

        worldMouse = Camera.main!.ScreenToWorldPoint(Input.mousePosition);
        return true;
    }

    private bool TryGetPixelAtMouse(out int x, out int y)
    {
        x = y = 0;

        if (!TryGetWorldMouse(out var worldMouse)) return false;

        Vector2 localMouse = transform.InverseTransformPoint(worldMouse);

        if (_canvasRend.flipX) localMouse.x = -localMouse.x;

        var sprite = _canvasRend.sprite;
        var pixel = new Vector2(
            localMouse.x * sprite.pixelsPerUnit + sprite.pivot.x,
            localMouse.y * sprite.pixelsPerUnit + sprite.pivot.y
        );

        x = Mathf.FloorToInt(pixel.x);
        y = Mathf.FloorToInt(pixel.y);

        return true;
    }

    private bool IsPaintable(int x, int y)
    {
        return x >= 0 && x < _width && y >= 0 && y < _height && _paintable[y * _width + x];
    }

    private void StampCircle(Vector2Int center, BrushStamp brush)
    {
        EnsureKernel(brush);

        var r = brush.Radius;
        var size = 2 * r + 1;

        var minX = Mathf.Max(center.x - r, 0);
        var maxX = Mathf.Min(center.x + r, _width - 1);
        var minY = Mathf.Max(center.y - r, 0);
        var maxY = Mathf.Min(center.y + r, _height - 1);

        for (var py = minY; py <= maxY; py++)
        {
            var rowOffset = py * _width;
            var kernelRow = (py - center.y + r) * size + r - center.x;

            for (var px = minX; px <= maxX; px++)
            {
                var index = rowOffset + px;
                if (!_paintable[index]) continue;

                var weight = _kernel[kernelRow + px];
                if (weight <= _coverage[index]) continue;

                _coverage[index] = weight;
                _recompose.Add(index);

                if (_touchedFlag[index]) continue;
                _touchedFlag[index] = true;
                _touched.Add(index);
            }
        }
    }

    private void StampLine(Vector2Int from, Vector2Int to, BrushStamp brush)
    {
        int dx = Mathf.Abs(to.x - from.x), sx = from.x < to.x ? 1 : -1;
        int dy = -Mathf.Abs(to.y - from.y), sy = from.y < to.y ? 1 : -1;
        var err = dx + dy;

        // stamping every pixel along the line is redundant, quarter radius looks the same
        var spacing = Mathf.Max(1, brush.Radius / 4);
        var step = 0;

        while (true)
        {
            var atEnd = from.x == to.x && from.y == to.y;
            if (step % spacing == 0 || atEnd) StampCircle(from, brush);
            if (atEnd) break;

            step++;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; from.x += sx; }
            if (e2 > dx) continue;
            err += dx;
            from.y += sy;
        }
    }

    /// <summary>snapshot of the canvas so the in progress stroke can be redrawn each frame</summary>
    private void BeginStroke()
    {
        Array.Copy(_buffer, _baseBuffer, _buffer.Length);
        ClearStrokeState();
    }

    /// <summary>puts the strokes built up coverage down over the pre stroke canvas</summary>
    private void CompositeStroke(BrushStamp brush)
    {
        var opacity = brush.Opacity / 255f;
        var color = brush.Color;

        foreach (var index in _recompose)
        {
            var alpha = _coverage[index] * opacity;

            var dst = _baseBuffer[index];
            var dstAlpha = dst.a / 255f;
            var outAlpha = alpha + dstAlpha * (1f - alpha);

            if (outAlpha <= 0f)
            {
                _buffer[index] = new Color32(0, 0, 0, 0);
            }
            else
            {
                // straight alpha, otherwise a soft edge darkens whatever it lands on
                _buffer[index] = new Color32(
                    (byte) Mathf.RoundToInt((color.r * alpha + dst.r * dstAlpha * (1f - alpha)) / outAlpha),
                    (byte) Mathf.RoundToInt((color.g * alpha + dst.g * dstAlpha * (1f - alpha)) / outAlpha),
                    (byte) Mathf.RoundToInt((color.b * alpha + dst.b * dstAlpha * (1f - alpha)) / outAlpha),
                    (byte) Mathf.RoundToInt(outAlpha * 255f));
            }

            MarkDirty(index % _width, index / _width);
        }

        _recompose.Clear();
    }

    private void ClearStrokeState()
    {
        foreach (var index in _touched)
        {
            _coverage[index] = 0f;
            _touchedFlag[index] = false;
        }

        _touched.Clear();
        _recompose.Clear();
    }
}
