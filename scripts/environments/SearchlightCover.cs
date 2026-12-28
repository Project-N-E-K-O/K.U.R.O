using Godot;
using Kuros.Controllers;
using Kuros.Fx;
using Kuros.Items.World;
using Kuros.Scenes;
using System.Collections.Generic;

namespace Kuros.Environments;

/// <summary>将本房的探灯、宝箱与引爆闪光交给通用暗幕。只负责显示，不改变接触、任务或开箱逻辑。</summary>
[GlobalClass]
public partial class SearchlightCover : Polygon2D
{
    internal const string Group = "searchlight_covers";

    [Export] public SearchlightAlarm? Alarm { get; set; }
    [Export] public Node2D? ChestAnchor { get; set; }
    [Export] public Shader? MaskShader { get; set; }
    [Export] public Color DarkColor { get; set; } = new(.026f, .043f, .112f, .73f);
    [Export(PropertyHint.Range, "0,5,0.05,or_greater")] public float FadeSeconds { get; set; } = .8f;
    [ExportGroup("Chest")]
    [Export] public Color ChestTint { get; set; } = new(1, .71f, .24f, .19f);
    [Export(PropertyHint.Range, "0,2000,5,or_greater")] public float ChestRadius { get; set; } = 470;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float ChestDepthRatio { get; set; } = .7f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float ChestFeather { get; set; } = .72f;
    [ExportGroup("Patrol")]
    [Export(PropertyHint.Range, "0,1,0.01")] public float LightFeather { get; set; } = .24f;
    /// <summary>补偿纵向双支点物件把地面明暗变化压缩到连接段的比例。0 保留原宽度，1 匹配地面纵向软边。</summary>
    [Export(PropertyHint.Range, "0,2,0.05")] public float ReceiverSoftness { get; set; } = 1.4f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float LightTintOpacity { get; set; } = .16f;
    /// <summary>入圈时沿光锥提亮角色轮廓。设为 0 仅使用地面椭圆。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float ActorLightStrength { get; set; } = 1f;
    [Export] public bool LightFurniture { get; set; }
    /// <summary>可指定 ProjectedLightReceiver，或直接指定以原点为落地线的横向 Sprite2D。</summary>
    [Export] public Godot.Collections.Array<Node> ExtraReceivers { get; set; } = new();
    [ExportGroup("Explosion Flash")]
    /// <summary>爆心暖光半径，设为 0 关闭。与伤害半径独立。</summary>
    [Export(PropertyHint.Range, "0,2000,5,or_greater")] public float FlashRadius { get; set; } = 580;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float FlashDepthRatio { get; set; } = .7f;
    [Export] public Color FlashTint { get; set; } = new(1f, .55f, .12f, .28f);
    /// <summary>按爆炸动画的归一化进度淡出，烟雾散去前恢复暗幕。</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float FlashEndProgress { get; set; } = .60f;
    [ExportGroup("Foreground")]
    [Export(PropertyHint.Layers2DRender)] public uint SilhouetteLayers { get; set; }
    /// <summary>角色可见组的局部范围。仅裁剪轮廓纹理，不是遮挡形状。</summary>
    [Export] public Rect2 SilhouetteBounds { get; set; } = new(-1180, -2040, 2360, 2390);

    private DarkCoverMask? _mask;
    private readonly ForegroundSilhouette _player = new("foreground_a"), _companion = new("foreground_b");
    private readonly ProjectedReceiverMap _receivers = new();
    private readonly Dictionary<RigidBodyWorldItemEntity, (GroundContactSensor? a, GroundContactSensor? b)> _contacts = new();
    private Transform2D _lastTransform;
    private Rect2 _lastBounds;
    private float _opacity;
    private bool _boundProjections;

    /// <summary>本房暗幕当前的淡出系数，供环境照明在警报结束时接续。</summary>
    public float ActiveOpacity => Visible ? _opacity : 0f;

    public override void _Ready()
    {
        AddToGroup(Group);
        Visible = false;
        ProcessPriority = 150; // 跟随相机和角色更新后取样。
        _mask = DarkCoverMask.Attach(this, MaskShader);
    }

    public override void _ExitTree()
    {
        ClearSilhouettes();
        _opacity = 0;
        _mask = null;
        RequestReady();
    }

    private void ClearSilhouettes()
    {
        // 开箱后暗幕还要淡出。先解除它对即将释放的视口纹理的引用。
        if (_boundProjections && Material is ShaderMaterial mask)
        {
            _player.Bind(mask, false);
            _companion.Bind(mask, false);
            _receivers.Bind(mask, false);
        }
        _player.Clear();
        _companion.Clear();
        _boundProjections = false;
        _receivers.Clear();
        _contacts.Clear();
    }

    private enum LightRole { None, Blocker, Lit }

    private LightRole SampleActor(SearchlightBeam lamp, bool hasCone, ForegroundSilhouette mask,
        Node2D? actor, Node2D? visual, ref bool captured)
    {
        if (actor == null || visual == null) return LightRole.None;
        bool inside = lamp.ContainsSpot(actor.GlobalPosition);
        if (inside ? !hasCone : !lamp.BehindOutsideActor(actor.GlobalPosition, visual.GlobalTransform * SilhouetteBounds))
            return LightRole.None;
        Capture(mask, visual, ref captured);
        return inside ? LightRole.Lit : LightRole.Blocker;
    }

    private bool OccludesFlash(InkBlast blast, ForegroundSilhouette mask, Node2D? actor, Node2D? visual, ref bool captured)
    {
        if (actor == null || visual == null || actor.GlobalPosition.Y <= blast.GlobalPosition.Y) return false;
        var radii = new Vector2(FlashRadius, FlashRadius * FlashDepthRatio);
        if ((blast.ToLocal(actor.GlobalPosition) / radii).LengthSquared() <= 1
            || !(blast.GlobalTransform * new Rect2(-radii, radii * 2)).Intersects(visual.GlobalTransform * SilhouetteBounds))
            return false;
        return Capture(mask, visual, ref captured);
    }

    private bool Capture(ForegroundSilhouette mask, Node2D visual, ref bool captured)
    {
        if (!captured)
        {
            mask.Capture(this, visual, SilhouetteLayers, SilhouetteBounds);
            captured = true;
        }
        return true;
    }

    private Node2D? GetVisual(ForegroundSilhouette mask, Node2D? actor, Node2D? visual)
    {
        if (SilhouetteLayers != 0 && Present(actor) && Alarm!.Scope!.Contains(actor!.GlobalPosition)
            && IsInstanceValid(visual) && actor.IsAncestorOf(visual) && visual!.IsVisibleInTree()) return visual;
        mask.Clear();
        return null;
    }

    private bool Present(Node2D? node) => IsInstanceValid(node) && node!.IsInsideTree()
        && !node.IsQueuedForDeletion() && node.GetWorld2D() == GetWorld2D();

    private void CollectReceivers(RoomScope2D scope, Node2D? player, Node2D? partner)
    {
        _receivers.Begin(this);
        if (LightFurniture) CollectFurniture(scope);
        foreach (var node in ExtraReceivers)
        {
            if (!IsInstanceValid(node) || !node.IsInsideTree() || node.IsQueuedForDeletion()) continue;
            if (node is ProjectedLightReceiver receiver && Present(receiver) && scope.Contains(receiver.GlobalPosition))
                receiver.Collect(_receivers);
            else if (node.IsClass("Sprite2D") && (node as Node2D ?? node.GetParent() as Node2D) is { } anchor
                && Present(anchor) && scope.Contains(anchor.GlobalPosition))
                _receivers.AddStrip(node, anchor);
        }
        _receivers.Submit(this, player, partner, ReceiverSoftness);
        _receivers.Bind((ShaderMaterial)Material);
    }

    private void CollectFurniture(RoomScope2D scope)
    {
        foreach (var node in GetTree().GetNodesInGroup("world_items"))
        {
            if (node is not RigidBodyWorldItemEntity item || !Present(item) || !item.IsVisibleInTree()
                || !scope.Contains(item.GlobalPosition) || item.HitFlashSpritePath.IsEmpty
                || item.GetNodeOrNull<Sprite2D>(item.HitFlashSpritePath) is not { } sprite
                || !item.IsAncestorOf(sprite) || !sprite.IsVisibleInTree()) continue;
            if (!_contacts.TryGetValue(item, out var contacts) || !IsInstanceValid(contacts.a)
                || (contacts.b != null && !IsInstanceValid(contacts.b)))
            {
                contacts = default;
                foreach (var child in item.FindChildren("*", "", true, false))
                    if (child is GroundContactSensor sensor && sensor.GetParent() is ShadowGroundController)
                    {
                        if (contacts.a == null) contacts.a = sensor;
                        else { contacts.b = sensor; break; }
                    }
                _contacts[item] = contacts;
            }
            if (!IsInstanceValid(contacts.a) || !contacts.a!.IsInsideTree()) continue;
            var first = contacts.a.GroundPosition;
            var last = IsInstanceValid(contacts.b) && contacts.b!.IsInsideTree() ? contacts.b.GroundPosition : first;
            _receivers.Add(sprite, first, last);
        }
    }

    private void FitScope(RoomScope2D scope, Transform2D toLocal)
    {
        var transform = toLocal * scope.GlobalTransform;
        var rect = scope.Bounds;
        if (transform.IsEqualApprox(_lastTransform) && rect == _lastBounds) return;
        _lastTransform = transform;
        _lastBounds = rect;
        Polygon = [transform * rect.Position, transform * new Vector2(rect.End.X, rect.Position.Y),
            transform * rect.End, transform * new Vector2(rect.Position.X, rect.End.Y)];
    }

    public override void _Process(double delta)
    {
        if (_mask == null || !Present(Alarm) || !Present(Alarm!.Scope) || !Alarm.Scope!.Bounds.HasArea()
            || Mathf.IsZeroApprox(GlobalTransform.Determinant()))
        {
            _opacity = 0;
            Visible = false;
            ClearSilhouettes();
            return;
        }
        if (Alarm.Active) _opacity = 1;
        else if (Alarm.Completed && FadeSeconds > 0) _opacity = Mathf.MoveToward(_opacity, 0, (float)delta / FadeSeconds);
        else _opacity = 0;
        Visible = _opacity > 0;
        if (!Alarm.Active) ClearSilhouettes();
        if (!Visible) return;

        var toLocal = GlobalTransform.AffineInverse();
        FitScope(Alarm.Scope, toLocal);
        if (Present(ChestAnchor) && Present(Alarm.Chest) && Alarm.Scope.Contains(ChestAnchor!.GlobalPosition))
        {
            var pose = toLocal * ChestAnchor.GlobalTransform;
            _mask.Add(pose.Origin, ChestRadius, ChestDepthRatio, ChestRadius * ChestFeather, ChestTint, pose);
        }
        if (Alarm.Active)
        {
            var player = GetVisual(_player, Alarm.Player, IsInstanceValid(Alarm.Player) ? Alarm.Player!.VisualGroup : null);
            var partner = GetVisual(_companion, Alarm.Companion, IsInstanceValid(Alarm.Companion) ? Alarm.Companion!.VisualGroup : null);
            bool usedPlayer = false, usedPartner = false;
            CollectReceivers(Alarm.Scope, player, partner);
            bool bindProjections = SilhouetteLayers != 0 || LightFurniture || ExtraReceivers.Count > 0;
            foreach (var lamp in Alarm.Beams)
            {
                if (!Present(lamp) || !lamp.Enabled || !lamp.CanProcess() || !lamp.IsVisibleInTree()) continue;
                // 多盏灯共享同一帧的轮廓。没有灯穿过角色时，不渲染离屏纹理。
                var normal = lamp.ConeNormal;
                bool hasCone = ActorLightStrength > 0 && normal != Vector2.Zero;
                var a = SampleActor(lamp, hasCone, _player, Alarm.Player, player, ref usedPlayer);
                var b = SampleActor(lamp, hasCone, _companion, Alarm.Companion, partner, ref usedPartner);
                var blockers = new Vector2(a == LightRole.Blocker ? 1 : 0, b == LightRole.Blocker ? 1 : 0);
                var lit = new Vector2(a == LightRole.Lit ? 1 : 0, b == LightRole.Lit ? 1 : 0);
                var center = toLocal * lamp.SpotGlobalPosition;
                var pose = toLocal * lamp.GlobalTransform;
                if ((bindProjections || _boundProjections) && lamp.ProjectionMaterial is { } projection)
                {
                    _player.Bind(projection, a != LightRole.None);
                    _companion.Bind(projection, b != LightRole.None);
                    projection.SetShaderParameter("lit_actors", lit);
                    _receivers.Bind(projection);
                    if (_receivers.HasReceivers && DarkCoverMask.TryBasis(pose, lamp.DepthRatio, out var axes))
                    {
                        projection.SetShaderParameter("receiver_spot",
                            new Vector4(center.X, center.Y, lamp.Radius, lamp.Radius * LightFeather));
                        projection.SetShaderParameter("receiver_axes", axes);
                    }
                }
                _mask.Add(center, lamp.Radius, lamp.DepthRatio, lamp.Radius * LightFeather,
                    new Color(lamp.LightColor, LightTintOpacity), pose, blockers,
                    new Vector4(normal.X, normal.Y, lit.X * ActorLightStrength, lit.Y * ActorLightStrength));
            }
            _boundProjections = bindProjections;
            // 采样真实动画，不用投掷、落地或伤害时刻推算。先提交最新的爆炸。
            var blasts = Alarm.ActiveAttack?.Blasts;
            for (int i = (blasts?.Count ?? 0) - 1; i >= 0 && FlashRadius > 0 && FlashEndProgress > 0; --i)
            {
                var effect = blasts![i];
                if (!Present(effect) || effect.Visual is not { } blast || !Present(blast)
                    || !blast.IsVisibleInTree() || !Alarm.Scope.Contains(blast.GlobalPosition)
                    || blast.Progress >= FlashEndProgress || Mathf.IsZeroApprox(blast.GlobalTransform.Determinant())) continue;
                float strength = 1 - Mathf.SmoothStep(.2f, 1, blast.Progress / FlashEndProgress);
                bool blockPlayer = OccludesFlash(blast, _player, Alarm.Player, player, ref usedPlayer);
                bool blockPartner = OccludesFlash(blast, _companion, Alarm.Companion, partner, ref usedPartner);
                _mask.AddFlash(toLocal * blast.GlobalTransform, FlashRadius, FlashDepthRatio, strength,
                    new Vector2(blockPlayer ? 1 : 0, blockPartner ? 1 : 0));
            }
            _player.Bind((ShaderMaterial)Material, usedPlayer);
            _companion.Bind((ShaderMaterial)Material, usedPartner);
        }
        _mask.Submit(DarkColor, _opacity, FlashTint);
    }
}
