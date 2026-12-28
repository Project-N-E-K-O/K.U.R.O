using System;
using System.Collections.Generic;
using Godot;
using Kuros.Systems.Stage;

namespace Kuros.UI;

[Tool]
public partial class StageTestMinimap : Control
{
    private float _cellSize = 54f;
    private Vector2 _maxPanelSize = new(420, 350);

    [ExportGroup("LCD Layout")]
    [Export(PropertyHint.Range, "12,128,1")]
    public float CellSize { get => _cellSize; set { _cellSize = value; RefreshLayout(); } }
    [Export]
    public Vector2 MaxPanelSize { get => _maxPanelSize; set { _maxPanelSize = value; RefreshLayout(); } }
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float PersistenceSeconds { get; set; } = .18f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float PersistenceAlpha { get; set; } = .4f;

    private float _frameWidth = 10f;
    private float _cornerRadius = 1.06f;
    private float _bevelSize = .65f;
    private float _outlineWidth = .16f;
    private float _frameIrregularity = .04f;
    private Color _shellColor = new("#6e7b8e");
    private Color _shadowColor = new("#404556");
    private Color _outlineColor = new("#100f14");

    [ExportGroup("Frame")]
    /// <summary>从面板外沿到最外侧墙中心的距离。边框为外墙留出半个墙宽。</summary>
    [Export(PropertyHint.Range, "3,40,1")]
    public float FrameWidth { get => _frameWidth; set { _frameWidth = value; RefreshLayout(); } }
    /// <summary>外圆角半径，以单侧框宽为单位。</summary>
    [Export(PropertyHint.Range, "0.6,1.6,0.01")]
    public float CornerRadius { get => _cornerRadius; set { _cornerRadius = value; QueueRedraw(); } }
    /// <summary>内侧切角大小，以内侧墨线宽度为单位。</summary>
    [Export(PropertyHint.Range, "0,0.9,0.01")]
    public float BevelSize { get => _bevelSize; set { _bevelSize = value; QueueRedraw(); } }
    /// <summary>墨线的基础粗细，以单侧框宽为单位。</summary>
    [Export(PropertyHint.Range, "0.04,0.2,0.001")]
    public float OutlineWidth { get => _outlineWidth; set { _outlineWidth = value; QueueRedraw(); } }
    [Export(PropertyHint.ColorNoAlpha)] public Color ShellColor { get => _shellColor; set { _shellColor = value; QueueRedraw(); } }
    [Export(PropertyHint.ColorNoAlpha)] public Color ShadowColor { get => _shadowColor; set { _shadowColor = value; QueueRedraw(); } }
    [Export(PropertyHint.ColorNoAlpha)] public Color OutlineColor { get => _outlineColor; set { _outlineColor = value; QueueRedraw(); } }
    /// <summary>外壳轮廓和笔画粗细的变化幅度，独立于液晶屏的像素颗粒。设为 0 使用规则轮廓。</summary>
    [Export(PropertyHint.Range, "0,0.08,0.001")]
    public float FrameIrregularity { get => _frameIrregularity; set { _frameIrregularity = value; QueueRedraw(); } }

    // 与 Inspector 的手动上限保持一致，防止误放整张大图时按原图尺寸为每格分配纹理。
    private const int MaxPitch = 128;
    private bool _autoGrid = true;
    private int _manualPitch = 16;
    private int _wallPixels = 1;
    private int _iconPadding = 1;
    private float _pixelIrregularity = .15f;
    private float _pixelGap = .08f;
    private int _iconExtent = 1;
    private readonly MinimapPixelGrid _grid = new();
    private readonly HashSet<Resource> _watchedIcons = new();

    [ExportGroup("Pixel Grid")]
    /// <summary>自动使用最大图标边长、两侧留白和一道共享墙。关闭后可手动调整每房格点距。</summary>
    [Export]
    public bool AutoGrid
    {
        get => _autoGrid;
        set
        {
            _autoGrid = value;
            GridChanged();
            if (Engine.IsEditorHint() && IsInsideTree()) NotifyPropertyListChanged();
        }
    }

    /// <summary>从一侧墙中心到另一侧墙中心的点距。只改变地图显示精度。</summary>
    [Export(PropertyHint.Range, "2,128,1")]
    public int PixelsPerCell
    {
        get => AutoGrid ? Mathf.Min(RequiredPitch, MaxPitch) : _manualPitch;
        set { _manualPitch = Mathf.Clamp(value, 2, MaxPitch); GridChanged(); }
    }

    /// <summary>相邻房间共用的墙宽，单位为地图点。</summary>
    [Export(PropertyHint.Range, "1,8,1")]
    public int WallPixels { get => _wallPixels; set { _wallPixels = Mathf.Clamp(value, 1, 8); GridChanged(); } }

    /// <summary>每侧图标与墙之间至少保留的空白点数。</summary>
    [Export(PropertyHint.Range, "0,16,1")]
    public int IconPadding { get => _iconPadding; set { _iconPadding = Mathf.Clamp(value, 0, 16); GridChanged(); } }

    /// <summary>整张点阵的轮廓扰动。设为 0 保持规则方格。</summary>
    [Export(PropertyHint.Range, "0,0.5,0.01")]
    public float PixelIrregularity { get => _pixelIrregularity; set { _pixelIrregularity = value; QueueRedraw(); } }

    /// <summary>相邻颗粒间暗缝的宽度比例，设为 0 可关闭。</summary>
    [Export(PropertyHint.Range, "0,0.35,0.01")]
    public float PixelGap { get => _pixelGap; set { _pixelGap = value; QueueRedraw(); } }

    private int RequiredPitch => _iconExtent + 2 * IconPadding + WallPixels;
    internal int GridPitch => Mathf.Max(WallPixels + 1, PixelsPerCell);
    internal Vector2I GridSize => _dimensions * GridPitch + Vector2I.One * WallPixels;
    internal Image? GridImage => _grid.Pixels;

    private Color _backgroundColor = new("#121b0c");
    [ExportGroup("LCD Palette")]
    [Export] public Color BackgroundColor { get => _backgroundColor; set { _backgroundColor = value; QueueRedraw(); } }
    private Color _previewColor = new("#304016");
    [Export] public Color PreviewColor { get => _previewColor; set { _previewColor = value; QueueRedraw(); } }
    private Color _visitedColor = new("#526518");
    [Export] public Color VisitedColor { get => _visitedColor; set { _visitedColor = value; QueueRedraw(); } }
    private Color _borderColor = new("#b4d32d");
    [Export] public Color BorderColor { get => _borderColor; set { _borderColor = value; QueueRedraw(); } }
    private Color _previewInk = new("#c7e648");
    [Export] public Color PreviewInk { get => _previewInk; set { _previewInk = value; QueueRedraw(); } }
    private Color _brightInk = new("#f3ff71");
    [Export] public Color BrightInk { get => _brightInk; set { _brightInk = value; QueueRedraw(); } }
    private Color _activeColor = new("#ffbd21");
    [Export] public Color ActiveColor { get => _activeColor; set { _activeColor = value; QueueRedraw(); } }
    private Color _activeInk = new("#251d08");
    [Export] public Color ActiveInk { get => _activeInk; set { _activeInk = value; QueueRedraw(); } }

    private RoomIconSet? _iconSet;
    [ExportGroup("Room Icons")]
    [Export] public RoomIconSet? IconSet { get => _iconSet; set { _iconSet = value; IconsChanged(); } }

    [ExportGroup("Exploration")]
    /// <summary>显示所有房间，包括未进入的隐藏房；不改变实际探索记录。</summary>
    [Export]
    public bool DebugFullMap
    {
        get => _debugFullMap;
        set
        {
            _debugFullMap = value;
            QueueRedraw();
        }
    }

    private bool _debugFullMap;
    private readonly HashSet<Vector2I> _visited = new();
    private readonly Dictionary<Vector2I, Vector2I> _roomByCell = new();
    private readonly Dictionary<Vector2I, HashSet<Vector2I>> _neighborsByRoom = new();
    private HashSet<Vector2I>? _previewRooms;
    private IReadOnlyDictionary<Vector2I, (Rect2I Bounds, RoomDefinition? Definition)> _roomInfo =
        new Dictionary<Vector2I, (Rect2I, RoomDefinition?)>();
    private IReadOnlyCollection<Vector2I> _rooms = Array.Empty<Vector2I>();
    private IReadOnlyCollection<(Vector2I First, Vector2I Second)> _hiddenDoors = Array.Empty<(Vector2I, Vector2I)>();
    private IReadOnlyList<(Vector2 Start, Vector2 End, Vector2I FirstRoom, Vector2I SecondRoom)> _walls =
        Array.Empty<(Vector2, Vector2, Vector2I, Vector2I)>();
    private Vector2I _dimensions;
    private Vector2I _begin;
    private Vector2I _end;
    private Rect2I _activeRoom;
    private float _cellPixels;
    private Rect2I _previousRoom;
    private float _persistenceLeft;

    /// <summary>破解成功后居中展示时，地图在视口宽高内最多占用的比例。</summary>
    [ExportGroup("Map Reveal")]
    [Export(PropertyHint.Range, "0.2,0.95,0.01")] public float RevealScreenFraction { get; set; } = .72f;
    [Export(PropertyHint.Range, "0,10,0.05,or_greater")] public float RevealHoldSeconds { get; set; } = 1.5f;
    [Export(PropertyHint.Range, "0,2,0.01,or_greater")] public float RevealTransitionSeconds { get; set; } = .2f;
    /// <summary>放大后扫过整幅地图的时间。设为 0 时直接显示本层。</summary>
    [Export(PropertyHint.Range, "0,5,0.05,or_greater")] public float RevealScanSeconds { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.01,or_greater")] public float RevealFadeSeconds { get; set; } = .24f;

    private Tween? _revealTween;
    private float? _scanElapsed;
    private HashSet<Vector2I>? _previewAtReveal;
    internal bool Scanning => _scanElapsed.HasValue;
    private Vector2 _normalScale;
    private Vector4 _normalOffsets;
    internal bool PresentingReveal => _revealTween != null;

    // 破解只揭示本层的地图信息。实际探索记录仍由 EnterRoom 写入。
    internal bool FloorRevealed { get; private set; }
    internal bool HasVisited(Vector2I cell) => _visited.Contains(cell);

    [ExportGroup("Map Hacking")]
    [Export(PropertyHint.Range, "0,2,0.01,or_greater")] public float HackCompleteSeconds { get; set; } = .2f;
    [Export(PropertyHint.Range, "4,40,1")] public int HackSegments { get; set; } = 20;

    private Node? _hackSource;
    private Callable _zoomFrame;
    private float _zoom;
    internal float HackProgress { get; private set; }
    internal bool ShowingHack { get; private set; }

    internal bool CanHack(Node source) => !FloorRevealed && _rooms.Count > 0 && IsVisibleInTree()
        && (_hackSource == null || _hackSource == source);

    internal void BeginHack(Node source)
    {
        if (!CanHack(source) || !PreparePresentation()) return;
        _hackSource = source;
        ShowingHack = true;
        HackProgress = 0;
        RefreshFocus();
        ZoomTo(1f);
    }

    internal bool ReportHack(Node source, float progress)
    {
        if (_hackSource != source) return false;
        HackProgress = Mathf.Clamp(progress, 0, 1);
        QueueRedraw();
        return true;
    }

    internal void CancelHack(Node source)
    {
        if (_hackSource != source) return;
        ClearHackDisplay();
        ZoomTo(0f).Finished += EndReveal;
    }

    private void ClearHackDisplay()
    {
        _hackSource = null;
        ShowingHack = false;
        HackProgress = 0;
        RefreshFocus();
    }

    internal bool TryRevealFloor(Node? source = null)
    {
        if (_hackSource != source || FloorRevealed || _rooms.Count == 0) return false;
        FloorRevealed = true;
        // 成功后面板立即释放，短暂保留满格画面由地图自身负责。
        _hackSource = null;
        QueueRedraw();
        if (PreparePresentation()) PresentReveal();
        return true;
    }

    private bool PreparePresentation()
    {
        if (PresentingReveal) return true;
        if (!IsInsideTree() || !IsVisibleInTree()) return false;
        var viewport = GetViewportRect();
        var toScreen = GetGlobalTransformWithCanvas();
        var bounds = toScreen * new Rect2(Vector2.Zero, Size);
        if (!viewport.HasArea() || !bounds.HasArea() || Mathf.IsZeroApprox(toScreen.Determinant())) return false;

        _normalScale = Scale;
        _normalOffsets = new Vector4(OffsetLeft, OffsetTop, OffsetRight, OffsetBottom);
        var fit = viewport.Size / bounds.Size;
        float factor = Mathf.Min(fit.X, fit.Y) * Mathf.Clamp(RevealScreenFraction, .2f, .95f);
        // 在父节点坐标中插值中心，保留原有锚点、旋转轴和非等比缩放。
        var center = Size * .5f;
        var from = GetTransform() * center;
        var to = GetTransform() * toScreen.AffineInverse() * viewport.GetCenter();
        _zoomFrame = Callable.From<float>(progress =>
        {
            _zoom = progress;
            Scale = _normalScale * Mathf.Lerp(1f, factor, progress);
            Position += from.Lerp(to, progress) - GetTransform() * center;
        });

        VisibilityChanged += EndReveal;
        GetViewport().SizeChanged += EndReveal;
        return true;
    }

    private Tween ZoomTo(float target)
    {
        if (_revealTween?.IsValid() == true) _revealTween.Kill();
        _revealTween = CreateTween().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        float duration = Mathf.Max(0, RevealTransitionSeconds) * Mathf.Abs(target - _zoom);
        _revealTween.TweenMethod(_zoomFrame, _zoom, target, duration);
        return _revealTween;
    }

    private void PresentReveal()
    {
        var tween = ZoomTo(1f);
        if (ShowingHack)
        {
            HackProgress = 1;
            tween.TweenInterval(Mathf.Max(0, HackCompleteSeconds));
            tween.TweenCallback(Callable.From(ClearHackDisplay));
        }
        if (RevealScanSeconds > 0)
        {
            // 放大时保持原有地图。扫描与最后一排淡入均结束后才开始计展示时间。
            _previewAtReveal = _previewRooms;
            _scanElapsed = 0f;
            float total = RevealScanSeconds + Mathf.Max(0, RevealFadeSeconds);
            tween.TweenMethod(Callable.From<float>(UpdateScan), 0f, total, total)
                .SetTrans(Tween.TransitionType.Linear);
            tween.TweenCallback(Callable.From(FinishScan));
        }
        tween.TweenInterval(Mathf.Max(0, RevealHoldSeconds));
        tween.TweenMethod(_zoomFrame, 1f, 0f, Mathf.Max(0, RevealTransitionSeconds));
        tween.Finished += EndReveal;
    }

    private void UpdateScan(float elapsed)
    {
        _scanElapsed = elapsed;
        if (Material is ShaderMaterial lcd)
        {
            float y = elapsed < RevealScanSeconds ? FrameWidth + _dimensions.Y * _cellPixels * elapsed / RevealScanSeconds : -1f;
            lcd.SetShaderParameter("scan_y", y);
        }
        QueueRedraw();
    }

    private void FinishScan()
    {
        if (!Scanning) return;
        _scanElapsed = null;
        _previewAtReveal = null;
        if (Material is ShaderMaterial lcd) lcd.SetShaderParameter("scan_y", -1f);
        QueueRedraw();
    }

    private void EndReveal()
    {
        if (_revealTween == null) return;
        FinishScan();
        VisibilityChanged -= EndReveal;
        GetViewport().SizeChanged -= EndReveal;
        if (_revealTween.IsValid()) _revealTween.Kill();
        _revealTween = null;
        _zoom = 0;
        _zoomFrame = default;
        if (ShowingHack) ClearHackDisplay();
        Scale = _normalScale;
        OffsetLeft = _normalOffsets.X;
        OffsetTop = _normalOffsets.Y;
        OffsetRight = _normalOffsets.Z;
        OffsetBottom = _normalOffsets.W;
    }

    public override void _ExitTree()
    {
        EndReveal();
        UnwatchIcons();
        _grid.Dispose();
        _persistenceLeft = 0;
        SetProcess(false);
    }

    public override void _EnterTree() => IconsChanged();
    public override void _Ready() => SetProcess(false);

    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        if (AutoGrid && property["name"].AsString() == nameof(PixelsPerCell))
            property["usage"] = (int)(PropertyUsageFlags.Editor | PropertyUsageFlags.ReadOnly);
    }

    public override string[] _GetConfigurationWarnings()
    {
        if (PixelsPerCell >= RequiredPitch) return Array.Empty<string>();
        var hint = AutoGrid ? $"自动点距上限为 {MaxPitch} 点，请检查图集裁切区域。"
            : PixelsPerCell <= WallPixels ? $"墙内至少保留 1 点，实际点距为 {GridPitch}。" : "";
        return new[] { $"当前图标和留白需要每格至少 {RequiredPitch} 点。{hint}空间不足时会用最近邻缩小图标，可能丢失细节。" };
    }

    private void UnwatchIcons()
    {
        foreach (var icon in _watchedIcons)
            if (IsInstanceValid(icon)) icon.Changed -= IconsChanged;
        _watchedIcons.Clear();
    }

    private void IconsChanged()
    {
        UnwatchIcons();
        _grid.ClearIcons();
        _iconExtent = 1;
        if (IconSet is { } icons)
        {
            Watch(icons);
            foreach (var icon in icons.Textures)
            {
                if (icon == null) continue;
                _iconExtent = Mathf.Max(_iconExtent, Mathf.Max(icon.GetWidth(), icon.GetHeight()));
                Watch(icon);
                if (icon is AtlasTexture { Atlas: { } atlas }) Watch(atlas);
            }
        }
        GridChanged();

        void Watch(Resource resource)
        {
            if (IsInsideTree() && _watchedIcons.Add(resource)) resource.Changed += IconsChanged;
        }
    }

    private void GridChanged()
    {
        if (!IsInsideTree()) return;
        if (Engine.IsEditorHint()) UpdateConfigurationWarnings();
        QueueRedraw();
    }

    internal void Configure(Vector2I dimensions, Vector2I begin, Vector2I end, IReadOnlyCollection<Vector2I> rooms,
        IReadOnlyList<(Vector2 Start, Vector2 End, Vector2I FirstRoom, Vector2I SecondRoom)> walls,
        IReadOnlyDictionary<Vector2I, (Rect2I Bounds, RoomDefinition? Definition)> roomInfo,
        IReadOnlyCollection<(Vector2I First, Vector2I Second)> passages,
        IReadOnlyCollection<(Vector2I First, Vector2I Second)>? hiddenDoors = null)
    {
        EndReveal();
        _dimensions = dimensions;
        _begin = begin;
        _end = end;
        _rooms = rooms;
        _hiddenDoors = hiddenDoors ?? Array.Empty<(Vector2I, Vector2I)>();
        _walls = walls;
        _roomInfo = roomInfo;
        FloorRevealed = false;
        _visited.Clear();
        _roomByCell.Clear();
        _neighborsByRoom.Clear();

        foreach (var (anchor, (bounds, _)) in roomInfo)
        {
            _neighborsByRoom.Add(anchor, new HashSet<Vector2I>());
            for (int y = bounds.Position.Y; y < bounds.End.Y; y++)
            for (int x = bounds.Position.X; x < bounds.End.X; x++)
                _roomByCell.Add(new Vector2I(x, y), anchor);
        }

        foreach (var (first, second) in passages)
        {
            if (!_roomByCell.TryGetValue(first, out var firstRoom) ||
                !_roomByCell.TryGetValue(second, out var secondRoom) || firstRoom == secondRoom)
                continue;
            _neighborsByRoom[firstRoom].Add(secondRoom);
            _neighborsByRoom[secondRoom].Add(firstRoom);
        }

        RefreshLayout();
        _activeRoom = default;
        _persistenceLeft = 0;
        SetProcess(false);
        EnterRoom(roomInfo.TryGetValue(begin, out var entry) ? entry.Bounds : new Rect2I(begin, Vector2I.One));
    }

    private Vector2 PanelSize(Vector2I dimensions, out float cellPixels)
    {
        var margin = Vector2.One * (2f * FrameWidth);
        var fit = (MaxPanelSize - margin) / (Vector2)dimensions;
        cellPixels = Mathf.Max(1f, Mathf.Min(CellSize, Mathf.Min(fit.X, fit.Y)));
        return (Vector2)dimensions * cellPixels + margin;
    }

    private void RefreshLayout()
    {
        if (_dimensions.X > 0 && !Engine.IsEditorHint())
        {
            EndReveal();
            var size = PanelSize(_dimensions, out _cellPixels);
            OffsetLeft = OffsetRight - size.X;
            OffsetBottom = OffsetTop + size.Y;
            PivotOffset = new Vector2(size.X, 0f);
        }
        QueueRedraw();
    }

    internal void EnterRoom(Rect2I room)
    {
        for (int y = room.Position.Y; y < room.End.Y; y++)
        for (int x = room.Position.X; x < room.End.X; x++)
            _visited.Add(new Vector2I(x, y));
        // 残影只取自上一个真正进入过的房间，切层 Configure 后不带入旧位置。
        if (room != _activeRoom && _activeRoom.HasArea() && PersistenceSeconds > 0 && IsVisibleInTree())
        {
            _previousRoom = _activeRoom;
            _persistenceLeft = PersistenceSeconds;
            SetProcess(true);
        }
        _activeRoom = room;
        _previewRooms = _neighborsByRoom.GetValueOrDefault(room.Position);
        RefreshFocus();
    }

    private void RefreshFocus()
    {
        if (Material is ShaderMaterial lcd)
        {
            lcd.SetShaderParameter("active_area", ShowingHack ? Vector4.Zero : FocusArea(_activeRoom));
        }
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        _persistenceLeft = Mathf.Max(0f, _persistenceLeft - (float)delta);
        if (_persistenceLeft <= 0f) SetProcess(false);
        QueueRedraw();
    }

    // 5×7 点阵，逐行存储 0–9 和百分号，沿用液晶屏材质及调色板。
    private static readonly ulong[] Digits =
    {
        0x0e11111111110e, 0x040c040404040e, 0x0e11010204081f, 0x1e01010e01011e, 0x02060a121f0202,
        0x1f10101e01011e, 0x0e10101e11110e, 0x1f010204080808, 0x0e11110e11110e, 0x0e11110f01010e, 0x18190204081303
    };

    private void DrawHack()
    {
        var mid = Size * .5f;
        var screen = Size - Vector2.One * (2f * FrameWidth);
        float unit = Mathf.Min(screen.X / 270f, screen.Y / 80f);
        if (unit <= 0) return;

        var barSize = new Vector2(169, 23) * unit;
        var origin = mid - new Vector2(119 * unit, barSize.Y * .5f);
        DrawRect(new Rect2(origin, barSize), BorderColor, false, 1.5f * unit);
        int count = Mathf.Clamp(HackSegments, 4, 40);
        float pitch = 160f / count;
        for (int i = 0; i < count; i++)
        {
            var pos = origin + new Vector2(4.5f + (i + .125f) * pitch, 4) * unit;
            var segment = new Vector2(pitch * .75f, 15) * unit;
            DrawRect(new Rect2(pos, segment), PreviewColor);
            float fill = Mathf.Clamp(HackProgress * count - i, 0, 1);
            if (fill > 0) DrawRect(new Rect2(pos, new Vector2(segment.X * fill, segment.Y)), BrightInk);
        }

        int percent = Mathf.FloorToInt(100 * HackProgress);
        for (int column = 1; column <= 4; column++)
        {
            ulong glyph = Digits[column == 1 ? 10 : percent % 10];
            for (int y = 0; y < 7; y++)
            for (int x = 0; x < 5; x++)
            {
                if ((glyph & (1UL << ((6 - y) * 8 + 4 - x))) == 0) continue;
                var pos = mid + new Vector2(122 - column * 13 + x * 2, y * 2 - 7) * unit;
                DrawRect(new Rect2(pos, Vector2.One * (2 * unit)), ActiveColor);
            }
            if (column == 1) continue;
            percent /= 10;
            if (percent == 0) break;
        }
    }

    private Vector4 FocusArea(Rect2I room)
    {
        var pos = room.Position * GridPitch + Vector2I.One * WallPixels;
        var size = room.Size * GridPitch - Vector2I.One * WallPixels;
        return new Vector4(pos.X, pos.Y, size.X, size.Y);
    }

    public override void _Draw()
    {
        bool preview = Engine.IsEditorHint();
        if (preview ? GetTree().EditedSceneRoot != this : _dimensions.X == 0) return;
        var dimensions = preview ? PreviewDimensions : _dimensions;
        var size = preview ? PanelSize(dimensions, out _) : Size;
        var resolution = dimensions * GridPitch + Vector2I.One * WallPixels;
        if (preview) DrawSetTransform(new Vector2(Size.X - size.X, 0));
        if (Material is ShaderMaterial lcd)
        {
            // 编辑器只更新渲染参数，避免把示例布局的临时状态保存到场景资源。
            void SetParam(StringName name, Variant value)
            {
                if (preview) RenderingServer.MaterialSetParam(lcd.GetRid(), name, value);
                else lcd.SetShaderParameter(name, value);
            }
            float cell = (size.X - FrameWidth * 2) / dimensions.X;
            SetParam("panel_size", size);
            SetParam("frame_width", Mathf.Max(.1f, FrameWidth - .5f * cell * WallPixels / GridPitch));
            SetParam("corner_radius", CornerRadius);
            SetParam("bevel_size", BevelSize);
            SetParam("outline_width", OutlineWidth);
            SetParam("shell_color", ShellColor);
            SetParam("shadow_color", ShadowColor);
            SetParam("outline_color", OutlineColor);
            SetParam("frame_irregularity", FrameIrregularity);
            SetParam("cell_size", GridPitch);
            SetParam("pixel_gap", PixelGap);
            SetParam("pixel_irregularity", PixelIrregularity);
            SetParam("show_map", !ShowingHack);
            SetParam("active_area", ShowingHack ? Vector4.Zero : FocusArea(preview ? PreviewActive : _activeRoom));
        }
        if (ShowingHack)
        {
            DrawRect(new Rect2(Vector2.Zero, size), BackgroundColor);
            DrawHack();
            return;
        }

        _grid.Begin(resolution, GridPitch, WallPixels, IconPadding, BackgroundColor);
        if (preview) PaintPreview();
        else PaintFloor();
        DrawTextureRect(_grid.Upload(), new Rect2(Vector2.Zero, size), false);
    }

    // 仅供编辑器画布预览。样例不创建房间节点，也不写入探索和破解状态。
    private static readonly Vector2I PreviewDimensions = new(5, 5);
    private static readonly Rect2I PreviewActive = new(1, 2, 1, 1);
    private static readonly (Rect2I Bounds, RoomType Type)[] PreviewRooms =
    {
        (new(0, 2, 1, 1), RoomType.Begin), (PreviewActive, RoomType.Healing),
        (new(1, 1, 1, 1), RoomType.Combat), (new(1, 0, 1, 1), RoomType.Challenge),
        (new(2, 1, 1, 1), RoomType.Shop), (new(3, 1, 1, 1), RoomType.Hidden),
        (new(2, 2, 2, 1), RoomType.Combat), (new(3, 3, 1, 1), RoomType.Challenge),
        (new(3, 4, 1, 1), RoomType.Combat), (new(4, 4, 1, 1), RoomType.End)
    };

    private void PaintPreview()
    {
        foreach (var (bounds, type) in PreviewRooms)
            PaintRoom(bounds, type, 1f, bounds.Position.X <= 1, type is RoomType.Begin or RoomType.End, bounds == PreviewActive);

        // 仅记录样例中实线部分，展示水平、竖直以及偏心的开口。
        void Line(float x, float y, float u, float v) => _grid.Wall(new(x, y), new(u, v), BorderColor, 1);
        Line(1, 0, 2, 0); Line(1, 0, 1, 2.3f); Line(2, 0, 2, 1.4f);
        Line(1, 1, 1.3f, 1); Line(1.7f, 1, 4, 1); Line(3, 1, 3, 1.4f); Line(3, 1.6f, 3, 2);
        Line(4, 1, 4, 4); Line(0, 2, 1.25f, 2); Line(1.6f, 2, 2.3f, 2); Line(2.7f, 2, 4, 2);
        Line(0, 2, 0, 3); Line(1, 2.7f, 1, 3); Line(2, 1.7f, 2, 2.4f); Line(2, 2.8f, 2, 3);
        Line(0, 3, 3.3f, 3); Line(3.7f, 3, 4, 3); Line(3, 3, 3, 5);
        Line(3, 4, 3.25f, 4); Line(3.6f, 4, 5, 4); Line(4, 4, 4, 4.3f);
        Line(4, 4.7f, 4, 5); Line(5, 4, 5, 5); Line(3, 5, 5, 5);
    }

    private void PaintFloor()
    {
        foreach (var (room, (bounds, definition)) in _roomInfo)
        {
            float alpha = RoomOpacity(room);
            if (alpha <= 0) continue;
            var fallback = room == _begin ? RoomType.Begin : room == _end ? RoomType.End : RoomType.Combat;
            PaintRoom(bounds, definition?.RoomType ?? fallback, alpha, HasVisited(room),
                room == _end || room == _begin, bounds == _activeRoom);
        }

        foreach (var (start, end, firstRoom, secondRoom) in _walls)
            _grid.Wall(start, end, BorderColor, WallOpacity(firstRoom, secondRoom));

        // 仅在隐藏房仍未知时遮住可破坏隔断的缺口。传送房的完整墙段由生成器提供。
        foreach (var (first, second) in _hiddenDoors)
        {
            if (!HasVisited(first) && !HasVisited(second)) continue;
            if (!_roomByCell.TryGetValue(HasVisited(first) ? second : first, out var unknown)
                || _roomInfo[unknown].Definition?.RoomType != RoomType.Hidden) continue;
            Vector2 start = second;
            Vector2 end = start + (first.X != second.X ? Vector2.Down : Vector2.Right);
            _grid.Wall(start, end, BorderColor, 1f - RoomOpacity(unknown));
        }
    }

    // 以地图局部坐标计算经过时间。跨格房间也作为整体，在扫描线离开下沿后显现。
    private float RevealOpacity(int bottomRow)
    {
        if (DebugFullMap) return 1;
        if (!FloorRevealed) return 0;
        if (_scanElapsed is not float elapsed) return 1;
        float age = elapsed - RevealScanSeconds * bottomRow / _dimensions.Y;
        if (age <= 0) return 0;
        return RevealFadeSeconds > 0 ? Mathf.SmoothStep(0, 1, age / RevealFadeSeconds) : 1;
    }

    internal float RoomOpacity(Vector2I room)
    {
        if (!_roomInfo.TryGetValue(room, out var info)) return 0;
        if (HasVisited(room) || room == _begin || room == _end) return 1;
        if (info.Definition?.RoomType != RoomType.Hidden &&
            (_previewRooms?.Contains(room) == true || _previewAtReveal?.Contains(room) == true)) return 1;
        return RevealOpacity(info.Bounds.End.Y);
    }

    private float WallOpacity(Vector2I first, Vector2I second) =>
        HasVisited(first) || HasVisited(second) ? 1f : RevealOpacity(Math.Min(first.Y, second.Y) + 1);

    internal bool ShowsRoomIcon(Vector2I room) => RoomOpacity(room) > 0;
    internal bool ShowsWallSegments(Vector2I first, Vector2I second) => WallOpacity(first, second) > 0;

    private void PaintRoom(Rect2I bounds, RoomType type, float alpha, bool visited, bool endpoint, bool active)
    {
        var icon = IconSet?.GetIcon(type);
        var floor = BackgroundColor.Lerp(PreviewColor, alpha);
        var fill = BackgroundColor.Lerp(active ? ActiveColor : visited ? VisitedColor : PreviewColor, alpha);
        if (!active && bounds == _previousRoom && _persistenceLeft > 0 && PersistenceSeconds > 0)
            fill = fill.Lerp(ActiveColor, PersistenceAlpha * _persistenceLeft / PersistenceSeconds);
        var ink = active ? ActiveInk : visited || endpoint ? BrightInk : PreviewInk;
        _grid.Room(bounds, floor, fill, icon, ink, alpha);
    }
}
