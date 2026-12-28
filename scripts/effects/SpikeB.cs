using Godot;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Effects;

[Tool, GlobalClass]
public partial class SpikeB : Node2D
{
    [ExportGroup("Layout")]
    [Export] public Vector2I GridSize { get; set; } = Vector2I.One;
    [Export] public Vector2 CellSize { get; set; } = new(64, 42);
    /// <summary>非空时替代矩形网格，按数组顺序依次启动。重复格只取第一次。</summary>
    [Export] public Godot.Collections.Array<Vector2I> Cells { get; set; } = [];
    [Export] public bool ReverseOrder { get; set; }

    [ExportGroup("Cycle")]
    [Export] public bool Permanent { get; set; } = true;
    [Export(PropertyHint.Range, "0,60,0.01,or_greater")] public float StartDelay { get; set; }
    [Export(PropertyHint.Range, "0,10,0.01,or_greater")] public float StepDelay { get; set; }
    [Export(PropertyHint.Range, "1,60,1")] public float FrameRate { get; set; } = 18;
    [Export(PropertyHint.Range, "0,60,0.01,or_greater")] public float HoldSeconds { get; set; } = 1;
    [Export(PropertyHint.Range, "0,60,0.01,or_greater")] public float RestSeconds { get; set; } = 2;
    [Export] public bool HideRestFrame { get; set; }
    [Export] public int FirstOutlineFrame { get; set; }
    [Export] public int FirstHitFrame { get; set; } = 6;

    [ExportGroup("Contact")]
    [Export(PropertyHint.Layers2DPhysics)] public uint TargetMask { get; set; } = 4;
    [Export(PropertyHint.Range, "1,999,1")] public int Damage { get; set; } = 5;
    [Export(PropertyHint.Range, "0.1,10,0.1")] public float HitInterval { get; set; } = 1;
    [Export(PropertyHint.Range, "0,100,1")] public float SlowPercent { get; set; } = 30;

    [ExportGroup("Assets")]
    [Export] public NodePath SpritePath { get; set; } = new();
    [Export] public NodePath OutlinePath { get; set; } = new();
    [Export] public NodePath ContactPath { get; set; } = new();
    [Export] public Shape2D? Footprint { get; set; }
    public AnimatedSprite2D? Sprite => GetNodeOrNull<AnimatedSprite2D>(SpritePath);
    public AnimatedSprite2D? Outline => GetNodeOrNull<AnimatedSprite2D>(OutlinePath);
    public SlowHitAreaEffect? Effect => GetNodeOrNull<SlowHitAreaEffect>(ContactPath);

    private readonly List<(AnimatedSprite2D Sprite, AnimatedSprite2D? Outline, uint Owner, int Index)> _tiles = new();
    private Vector2 _outlineOrigin;
    private bool _outlineEnabled;
    private bool _spriteEnabled;
    private Area2D? _area;
    private readonly List<AnimatedSprite2D> _copies = new();
    private int _frameCount;
    private Vector2 _origin;
    private double _elapsed;

    public override void _EnterTree()
    {
        if (Engine.IsEditorHint() || Effect == null) return;
        Effect.Duration = 0;
        Effect.TargetCollisionMask = TargetMask;
        Effect.DamagePerTick = Damage;
        Effect.DamageInterval = HitInterval;
        Effect.SpeedSlowPercent = SlowPercent;
    }

    private IEnumerable<Vector2I> Layout()
    {
        if (Cells.Count > 0)
        {
            var seen = new HashSet<Vector2I>();
            foreach (var cell in Cells)
                if (seen.Add(cell)) yield return cell;
            yield break;
        }
        for (int y = 0; y < GridSize.Y; y++)
            for (int x = 0; x < GridSize.X; x++)
                yield return new(x, y);
    }

    public override void _Ready()
    {
        SetProcess(Engine.IsEditorHint());
        SetPhysicsProcess(false);
        if (Engine.IsEditorHint())
        {
            RefreshPreview();
            return;
        }
        if (Sprite?.SpriteFrames == null || Effect?.HitArea is not { } area || Footprint == null ||
            (_frameCount = Sprite.SpriteFrames.GetFrameCount(Sprite.Animation)) < 2)
        {
            GD.PushError("SpikeB requires an animated sprite, footprint and a connected hit area.");
            return;
        }

        ClearCopies();
        _area = area;
        var outline = Outline;
        if (outline != null)
        {
            _outlineEnabled = outline.Visible;
            outline.Pause();
            _outlineOrigin = outline.Position;
            if (outline.Material is ShaderMaterial border)
                outline.Material = (ShaderMaterial)border.Duplicate();
        }
        _spriteEnabled = Sprite.Visible;
        Sprite.Pause();
        _origin = Sprite.Position;
        if (Sprite.Material is ShaderMaterial shader)
            Sprite.Material = (ShaderMaterial)shader.Duplicate();
        var cells = Layout().ToArray();
        var localToArea = area.GlobalTransform.AffineInverse() * GlobalTransform;
        // 由同一个物理时钟驱动动画帧和碰撞，按纵坐标绘制但保留原触发顺序。
        foreach (int i in Enumerable.Range(0, cells.Length).OrderBy(i => cells[i].Y * CellSize.Y))
        {
            Vector2 position = (Vector2)cells[i] * CellSize;
            var edge = outline == null || _tiles.Count == 0 ? outline : CopySprite(outline, false);
            if (edge != null) edge.Position = _outlineOrigin + position;
            var visual = _tiles.Count == 0 ? Sprite : CopySprite(Sprite, false);
            visual.Position = _origin + position;
            uint owner = area.CreateShapeOwner(visual);
            area.ShapeOwnerSetTransform(owner, localToArea.TranslatedLocal(position));
            area.ShapeOwnerAddShape(owner, Footprint);
            _tiles.Add((visual, edge, owner, ReverseOrder ? cells.Length - 1 - i : i));
        }
        _elapsed = 0;
        UpdateFrames(true);
        SetPhysicsProcess(!Permanent);
    }

    public override void _ExitTree()
    {
        if (_area is { } area && IsInstanceValid(area))
            foreach (var tile in _tiles) area.RemoveShapeOwner(tile.Owner);
        if (_tiles.Count > 0 && Sprite is { } sprite)
        {
            sprite.Position = _origin;
            sprite.Visible = _spriteEnabled;
        }
        if (_tiles.Count > 0 && Outline is { } edge)
        {
            edge.Position = _outlineOrigin;
            edge.Visible = _outlineEnabled;
        }
        _area = null;
        _tiles.Clear();
        RequestReady();
    }

    public override void _PhysicsProcess(double delta)
    {
        _elapsed += delta;
        UpdateFrames(false);
    }

    private int FrameAt(int index)
    {
        int last = _frameCount - 1;
        if (Permanent) return last;
        double time = _elapsed - StartDelay - index * StepDelay;
        if (time < 0) return 0;
        double fps = Mathf.Max(1, FrameRate);
        double rise = (last + 1) / fps;
        time %= 2 * rise + HoldSeconds + RestSeconds;
        if (time < rise) return (int)(time * fps);
        time -= rise + HoldSeconds;
        return time < 0 ? last : Mathf.Max(0, last - (int)(time * fps));
    }

    private void UpdateFrames(bool initial)
    {
        int threshold = Mathf.Clamp(FirstHitFrame, 1, _frameCount - 1);
        foreach (var tile in _tiles)
        {
            int frame = FrameAt(tile.Index);
            int previous = tile.Sprite.Frame;
            if (!initial && previous == frame) continue;
            if (initial || (previous < threshold) != (frame < threshold))
                _area!.ShapeOwnerSetDisabled(tile.Owner, frame < threshold);
            tile.Sprite.Frame = frame;
            bool resting = HideRestFrame && frame == 0;
            tile.Sprite.Visible = _spriteEnabled && !resting;
            if (tile.Outline is { } edge)
            {
                edge.Frame = frame;
                edge.Visible = _outlineEnabled && !resting && frame >= FirstOutlineFrame;
            }

        }
    }

    private AnimatedSprite2D CopySprite(AnimatedSprite2D source, bool preview)
    {
        var copy = (AnimatedSprite2D)source.Duplicate(0);
        if (!preview && source.Material is ShaderMaterial material)
            copy.Material = (ShaderMaterial)material.Duplicate();
        AddChild(copy, false, preview ? InternalMode.Back : InternalMode.Disabled);
        copy.Pause();
        _copies.Add(copy);
        return copy;
    }

    private void ClearCopies()
    {
        foreach (var copy in _copies)
            if (IsInstanceValid(copy)) copy.Free();
        _copies.Clear();
        _previewEdges.Clear();
    }

    private record struct Layer(AnimatedSprite2D Node, Transform2D Transform, Vector2 Offset,
        bool Centered, bool Visible, SpriteFrames Frames, Material Material, StringName Animation);

    private static Layer? Snapshot(AnimatedSprite2D? sprite) => sprite == null ? null :
        new(sprite, sprite.Transform, sprite.Offset, sprite.Centered, sprite.Visible,
            sprite.SpriteFrames, sprite.Material, sprite.Animation);

    private (Vector2I, Vector2, Layer?, Layer?) _preview;
    private readonly HashSet<AnimatedSprite2D> _previewEdges = new();
    private int _previewFrame = -1;
    private int _previewThreshold;
    private Vector2I[] _previewCells = [];

    private void RefreshPreview()
    {
        ClearCopies();
        var sprite = Sprite;
        var outline = Outline;
        _preview = (GridSize, CellSize, Snapshot(sprite), Snapshot(outline));
        _previewFrame = -1;
        _previewCells = Cells.ToArray();
        if (sprite == null) return;
        var cells = Layout().ToArray();
        bool origin = cells.Contains(Vector2I.Zero);
        // 保留场景中节点的原始位置与可见性，预览副本不写入场景。
        foreach (var layer in new[] { outline, sprite })
            if (layer != null)
                RenderingServer.CanvasItemSetVisible(layer.GetCanvasItem(), layer.Visible && origin);
        foreach (var cell in cells.OrderBy(c => c.Y))
        {
            if (cell == Vector2I.Zero) continue;
            Vector2 offset = (Vector2)cell * CellSize;
            if (outline != null)
            {
                var edge = CopySprite(outline, true);
                edge.Position = outline.Position + offset;
                _previewEdges.Add(edge);
            }
            CopySprite(sprite, true).Position = sprite.Position + offset;
        }
    }

    public override void _Process(double delta)
    {
        var sprite = Sprite;
        var outline = Outline;
        var state = (GridSize, CellSize, Snapshot(sprite), Snapshot(outline));
        if (state != _preview || !Cells.SequenceEqual(_previewCells)) RefreshPreview();
        if (sprite == null || (_previewFrame == sprite.Frame && _previewThreshold == FirstOutlineFrame)) return;
        _previewFrame = sprite.Frame;
        _previewThreshold = FirstOutlineFrame;
        if (outline != null)
        {
            outline.Frame = sprite.Frame;
            RenderingServer.CanvasItemSetVisible(outline.GetCanvasItem(),
                outline.Visible && sprite.Frame >= FirstOutlineFrame && Layout().Contains(Vector2I.Zero));
        }
        foreach (var copy in _copies)
        {
            copy.Frame = sprite.Frame;
            if (outline != null && _previewEdges.Contains(copy))
                copy.Visible = outline.Visible && sprite.Frame >= FirstOutlineFrame;
        }
    }
}
