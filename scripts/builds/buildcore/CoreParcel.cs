using Godot;
using System.Collections.Generic;
using System.Linq;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Managers;
using Kuros.Systems;
using Kuros.Systems.Loot;
using Kuros.Utils;

namespace Kuros.Builds.BuildCore;

public partial class CoreParcel : WorldActionInteractable
{
    [Export] public AnimatedSprite2D Box { get; set; } = null!;
    /// <summary>仅在未开箱时显示的静止描边层。</summary>
    [Export] public AnimatedSprite2D? Outline { get; set; }
    [Export] public ProximityOutlineHighlight? OutlineEffect { get; set; }
    [Export] public Marker2D Origin { get; set; } = null!;
    [Export] public CollisionShape2D LandingRegion { get; set; } = null!;
    [Export] public PackedScene PickupScene { get; set; } = null!;
    [Export] public Texture2D? FallbackIcon { get; set; }
    [Export] public float IconSize { get; set; } = 220;
    [Export] public StringName OpenAnimation { get; set; } = "open";
    [Export(PropertyHint.Range,"0,30,1")] public int ReleaseFrame { get; set; } = 3;
    [Export] public LootDropPresentation Flight { get; set; } = new();
    [Export] public float Stagger { get; set; } = 0.10f;
    [Export] public Vector2 Spacing { get; set; } = new(185, 165);
    /// <summary>相邻格之间为核心中心预留的距离，最大为实际格宽或格高。</summary>
    [Export(PropertyHint.Range, "0,300,1,or_greater")] public float MinimumSeparation { get; set; } = 140;
    [Export] public Vector2 SwapOriginOffset { get; set; } = new(0,-100);
    /// <summary>留空使用整个 CorePool，否则只展示指定的已注册资源。</summary>
    [Export] public Godot.Collections.Array<BuildCoreDefinition> Choices { get; set; } = new();

    private readonly RandomNumberGenerator _random = new();
    private readonly List<CorePickupZone> _displayed = new();
    private readonly List<BuildCoreDefinition> _pending = new();
    private bool _opened, _released;

    public override void _Ready()
    {
        base._Ready();
        Box.Animation = OpenAnimation;
        Box.Stop();
        if (Outline != null)
        {
            if (Outline.SpriteFrames?.HasAnimation(OpenAnimation) == true)
                Outline.Animation = OpenAnimation;
            Outline.Stop();
        }
        Box.FrameChanged += OnFrame;
        Box.AnimationFinished += OnFinished;
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(Box))
        {
            Box.FrameChanged -= OnFrame;
            Box.AnimationFinished -= OnFinished;
        }
    }

    private void Refresh() => IsEnabled = _released && _pending.Count > 0;
    protected override bool CanActivate(GameActor actor) => actor is SamplePlayer && IsEnabled &&
        !Box.IsPlaying() && !_displayed.Any(x => IsInstanceValid(x) && LootDropMotion.IsInFlight(x));
    protected override string GetPrompt(GameActor actor) => _opened ? "[{KEY}] 换一批" : "[{KEY}]";

    protected override void PerformAction(GameActor actor)
    {
        if (!CanActivate(actor) || BuildSelectionManager.Instance is not { } builds) return;
        if (_opened) { ShowBatch(); return; }
        var pool = Choices.Count > 0 ? Choices : builds.CorePool;
        var seen = new HashSet<string>();
        foreach (var core in pool)
            if (core != null && !string.IsNullOrWhiteSpace(core.CoreId)
                && core != builds.SelectedCore && builds.CorePool.FirstOrDefault(c=>c?.CoreId == core.CoreId) == core
                && seen.Add(core.CoreId))
                _pending.Add(core);
        if (_pending.Count == 0) return;
        _opened = true;
        // 开箱后仍可能需要换批，单独关闭描边，保留交互范围。
        OutlineEffect?.SetFeedbackEnabled(false);
        Outline?.Hide();
        Refresh();
        Box.Play(OpenAnimation);
        OnFrame();
    }

    private void OnFrame()
    {
        if (_opened && !_released && Box.Frame >= ReleaseFrame) OnFinished();
    }

    private void OnFinished()
    {
        if (!_opened || _released) return;
        _released = true;
        ShowBatch();
    }

    // 格子只分配容量和可落范围。按区域局部坐标采样，换核也不会逐次向外漂移。
    private IEnumerable<Rect2> LandingCells()
    {
        if (LandingRegion?.Shape is not RectangleShape2D region || Spacing.X <= 0 || Spacing.Y <= 0) yield break;
        var size = region.Size;
        int nx = Mathf.Max(1, Mathf.FloorToInt(size.X / Spacing.X));
        int ny = Mathf.Max(1, Mathf.FloorToInt(size.Y / Spacing.Y));
        var step = size / new Vector2(nx, ny);
        for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
                yield return new Rect2(new Vector2(x, y) * step - size * .5f, step);
    }

    private Vector2 RollLanding(Rect2 cell, Vector2? previous = null)
    {
        var size = ((RectangleShape2D)LandingRegion.Shape).Size;
        float RollAxis(Vector2 range, float width, float extent)
        {
            float gap = width < extent ? Mathf.Max(0, MinimumSeparation) : 0;
            float limit = Mathf.Max(0, (width - gap) * .5f);
            return _random.RandfRange(Mathf.Clamp(Mathf.Min(range.X, range.Y), -limit, limit),
                Mathf.Clamp(Mathf.Max(range.X, range.Y), -limit, limit));
        }
        Vector2 Sample() => cell.GetCenter() + new Vector2(
            RollAxis(Flight.LandingXRange, cell.Size.X, size.X),
            RollAxis(Flight.LandingYRange, cell.Size.Y, size.Y));
        var point = Sample();
        if (previous is Vector2 last)
        {
            // 换核时优先选离原位置较远的候选点，避免看起来像原地替换。
            var other = Sample();
            if (other.DistanceSquaredTo(last) > point.DistanceSquaredTo(last)) point = other;
        }
        return LandingRegion.ToGlobal(point);
    }

    private void ShowBatch()
    {
        var points = LandingCells().OrderByDescending(c => LandingRegion.ToGlobal(c.GetCenter())
            .DistanceSquaredTo(Origin.GlobalPosition)).ToArray();
        if (points.Length == 0)
        {
            GD.PushError($"{GetPath()} 需要矩形 LandingRegion 和正数 Spacing。");
            IsEnabled = false;
            return;
        }
        foreach (var item in _displayed)
        {
            if (!IsInstanceValid(item)) continue;
            _pending.Add(item.Definition);
            Retire(item);
        }
        _displayed.Clear();
        _pending.RemoveAll(d => d == BuildSelectionManager.Instance?.SelectedCore);
        for (int i=0; i<points.Length && _pending.Count>0; i++)
        {
            var item = Prepare(_pending[0], GlobalPosition, Origin.GlobalPosition, RollLanding(points[i]), i);
            if (item == null) { IsEnabled = false; return; }
            _pending.RemoveAt(0);
            Place(item);
        }
        Refresh();
    }

    private CorePickupZone? Prepare(BuildCoreDefinition core, Vector2 groundOrigin, Vector2 visualOrigin,
        Vector2 to, int index)
    {
        var node = PickupScene?.Instantiate();
        if (node is not CorePickupZone item)
        {
            node?.Free();
            GD.PushError($"{GetPath()} 的 PickupScene 根节点必须是 CorePickupZone。");
            return null;
        }
        var plan = Flight.PlanTo(groundOrigin, to, _random);
        plan = plan with
        {
            InitialVisualOffset = visualOrigin - groundOrigin,
            StartDelay = plan.StartDelay + Mathf.Max(0, Stagger) * index
        };
        item.Position = ToLocal(Flight.Animate ? groundOrigin : to);
        item.Configure(this,core,Flight,plan);
        return item;
    }

    private void Place(CorePickupZone item)
    {
        _displayed.Add(item);
        AddChild(item);
    }

    private static void Retire(CorePickupZone item)
    {
        item.IsEnabled = false;
        item.Hide();
        item.QueueFree();
    }

    internal bool Owns(CorePickupZone item) => _displayed.Contains(item) && item.IsEnabled &&
        !item.IsQueuedForDeletion() && !LootDropMotion.IsInFlight(item);

    internal bool TrySwap(CorePickupZone item, SamplePlayer actor)
    {
        var builds = BuildSelectionManager.Instance;
        if (!Owns(item) || builds == null || !item.IsInteractionAvailable(actor) ||
            !builds.CanEquipCore(actor,item.Definition)) return false;
        CorePickupZone? replacement = null;
        if (builds.SelectedCore is { } old)
        {
            var last = LandingRegion.ToLocal(item.GlobalPosition);
            var cell = LandingCells().OrderBy(c => c.GetCenter().DistanceSquaredTo(last)).FirstOrDefault();
            if (!cell.HasArea()) return false;
            replacement = Prepare(old, actor.GlobalPosition, actor.ToGlobal(SwapOriginOffset), RollLanding(cell, last), 0);
            if (replacement == null) return false;
        }
        if (!builds.EquipCore(actor,item.Definition))
        {
            replacement?.Free();
            return false;
        }
        _displayed.Remove(item);
        Retire(item);
        if (replacement != null)
        {
            // 别的快递箱也可能提供同一种核心。这里只合并本箱中重复的那一颗。
            _pending.RemoveAll(d => d == replacement.Definition);
            var duplicate = _displayed.FirstOrDefault(i => IsInstanceValid(i) && i.Definition == replacement.Definition);
            if (duplicate != null) { _displayed.Remove(duplicate); Retire(duplicate); }
            Place(replacement);
            Refresh();
        }
        return true;
    }
}
