using Godot;
using Kuros.Items;
using Kuros.Items.World;
using System;
using System.Collections.Generic;

namespace Kuros.Fx;

/// <summary>每次出手独享一组轨迹。仅消费实体提供的实际位移与接触事件。</summary>
public partial class FurnitureThrowFx : Node2D
{
    public enum TrailStyle { Ribbons, Afterimage }

    /// <summary>残影需要可直接复用的主体贴图。特殊材质、标记点或缺少档位资源时使用线条。</summary>
    [ExportGroup("Trail")]
    [Export] public TrailStyle TrailMode { get; set; }
    [Export] public ThrowAfterimageProfile? SmallProfile { get; set; }
    [Export] public ThrowAfterimageProfile? MediumProfile { get; set; }
    [Export] public ThrowAfterimageProfile? LargeProfile { get; set; }

    [ExportGroup("Ribbon Fallback")]
    [Export] public Line2D[] Ribbons { get; set; } = Array.Empty<Line2D>();
    [Export(PropertyHint.Range, "0,1,0.005,suffix:s")] public float Lifetime { get; set; }
    [Export(PropertyHint.Range, "0,2000,1,or_greater,suffix:px")] public float MaxLength { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float RearFraction { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float TrailHeight { get; set; }
    [Export(PropertyHint.Range, "0,1000,1,or_greater,suffix:px")] public float MaxRearInset { get; set; }
    [ExportGroup("Contact")]
    [Export] public PackedScene? WallEffect { get; set; }
    [Export] public PackedScene? TargetEffect { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float FrontFraction { get; set; }
    [Export(PropertyHint.Range, "0,1000,1,or_greater,suffix:px")] public float MaxFrontOffset { get; set; }

    internal ThrowAfterimageProfile? ActiveProfile { get; private set; }
    internal bool UsingAfterimages => ActiveProfile != null;
    public bool Emitting => _source is { InThrowFlight: true } && (ActiveProfile is { } profile
        ? profile.MaxCount > 0 && profile.Lifetime > 0 && profile.MaxLength > 0 && profile.StartAlpha > 0
        : Lifetime > 0 && MaxLength > 0 && Ribbons.Length > 0);
    public int SampleCount => _samples.Count;

    private readonly Queue<(double Time, float Distance, Sprite2D? Image)> _samples = new();
    private readonly Stack<Sprite2D> _spares = new();
    private float _nextImageDistance;
    private RigidBodyWorldItemEntity _source = null!;
    private ThrowableTier _launchTier;
    private Node2D _body = null!;
    private Node2D? _visual;
    private double _time;
    private double _tailAge;
    private Color _tint;
    private float _distance;
    private Vector2 _origin, _last;

    internal static FurnitureThrowFx? Attach(RigidBodyWorldItemEntity source, Node2D body,
        Node2D? visual, PackedScene? scene)
    {
        if (scene == null)
        {
            string path = ProjectSettings.GetSetting("kuro/effects/furniture_throw", "").AsString();
            if (string.IsNullOrEmpty(path) || !ResourceLoader.Exists(path)) return null;
            scene = GD.Load<PackedScene>(path);
        }
        if (scene?.CanInstantiate() != true) return null;
        var node = scene.Instantiate();
        if (node is not FurnitureThrowFx fx)
        {
            node?.Free();
            GD.PushWarning($"家具投掷视觉需要 FurnitureThrowFx 根节点：{scene.ResourcePath}");
            return null;
        }
        fx._source = source;
        // 出手时使用实体已收到的构筑修饰，穿透和回弹复用同一档。参数专属偏移不改变投掷等级。
        fx._launchTier = source.ItemDefinition?.EffectiveTier(source.Modifiers, 0) ?? ThrowableTier.None;
        fx._body = body;
        fx._visual = visual;
        fx._last = fx._origin = body.GlobalPosition;
        fx._tint = fx.Modulate;
        source.AddChild(fx);
        if (fx.TrailMode == TrailStyle.Afterimage)
            fx.ActiveProfile = fx._launchTier switch
            {
                ThrowableTier.Medium => fx.MediumProfile,
                ThrowableTier.Large => fx.LargeProfile,
                _ => fx.SmallProfile
            };
        fx.Sample(0);
        return fx;
    }

    private Texture2D? FrameTexture()
    {
        // 程序化材质的底图可能只是占位图，不能当作家具的最终外观。
        if (!IsInstanceValid(_visual) || !_visual!.IsInsideTree() || _visual.UseParentMaterial ||
            _visual.Material is ShaderMaterial)
            return null;
        return _visual switch
        {
            Sprite2D sprite => sprite.Texture,
            AnimatedSprite2D { SpriteFrames: { } frames } animated when frames.HasAnimation(animated.Animation)
                && animated.Frame < frames.GetFrameCount(animated.Animation) =>
                frames.GetFrameTexture(animated.Animation, animated.Frame),
            _ => null
        };
    }

    private Vector2 Anchor(bool front)
    {
        if (!IsInstanceValid(_visual)) return _body.GlobalPosition;
        if (!DestructionVisuals.TryVisualRect(_visual!, out var bounds)) return _visual!.GlobalPosition;
        // 投掷的伤害盒在刚体脚下。宽家具限制打击点前移，拖尾则限制埋在贴图下的长度。
        float half = bounds.Size.X * .5f;
        if (front)
            return bounds.GetCenter() + _source.ThrowDirection * Mathf.Min(half * FrontFraction, MaxFrontOffset);
        var center = new Vector2(bounds.GetCenter().X, bounds.Position.Y + bounds.Size.Y * TrailHeight);
        return center - _source.ThrowDirection * Mathf.Max(half * RearFraction, half - MaxRearInset);
    }

    internal void Sample(double delta)
    {
        if (!Emitting) return;
        _time += delta;
        var point = UsingAfterimages ? _body.GlobalPosition : Anchor(front: false);
        _distance += _last.DistanceTo(point);
        _last = point;
        Trim();
        if (ActiveProfile is { } profile)
        {
            if (_distance < _nextImageDistance) return;
            if (FrameTexture() is { } texture && texture is not ViewportTexture)
            {
                while (_samples.Count >= profile.MaxCount) RemoveOldest();
                var image = Capture(texture);
                _samples.Enqueue((_time, _distance, image));
                _nextImageDistance = _distance + profile.Spacing;
                return;
            }
            // 主体缺失或飞行中替换为无法快照的外观。本次余程使用原线条，避免混入占位图。
            while (_samples.Count > 0) RemoveOldest();
            ActiveProfile = null;
            if (!Emitting) return;
            _last = point = Anchor(front: false);
        }
        _samples.Enqueue((_time, _distance, null));
        foreach (var line in Ribbons) line?.AddPoint(point - _origin);
    }

    private Sprite2D Capture(Texture2D texture)
    {
        // 只持有本次投掷的少量静态精灵。复用纹理，不复制交互描边、阴影、脚本或碰撞子树。
        if (!_spares.TryPop(out var image))
        {
            image = new Sprite2D();
            AddChild(image);
        }
        else
        {
            MoveChild(image, -1);
            image.Show();
        }
        image.Texture = texture;
        image.GlobalTransform = _visual!.GlobalTransform;
        image.TextureFilter = _visual.TextureFilter;
        image.SelfModulate = _visual.SelfModulate * _visual.Modulate;
        image.Modulate = new Color(Colors.White, ActiveProfile!.StartAlpha);
        if (_visual is Sprite2D sprite)
        {
            image.Centered = sprite.Centered;
            image.Offset = sprite.Offset;
            image.FlipH = sprite.FlipH;
            image.FlipV = sprite.FlipV;
            image.RegionEnabled = sprite.RegionEnabled;
            image.RegionRect = sprite.RegionRect;
            image.RegionFilterClipEnabled = sprite.RegionFilterClipEnabled;
            image.Hframes = sprite.Hframes;
            image.Vframes = sprite.Vframes;
            image.Frame = sprite.Frame;
        }
        else if (_visual is AnimatedSprite2D animated)
        {
            image.Centered = animated.Centered;
            image.Offset = animated.Offset;
            image.FlipH = animated.FlipH;
            image.FlipV = animated.FlipV;
        }
        return image;
    }

    private void RemoveOldest()
    {
        if (_samples.Dequeue().Image is { } image)
        {
            image.Hide();
            _spares.Push(image);
        }
        else
            foreach (var line in Ribbons) line?.RemovePoint(0);
    }

    private void Trim()
    {
        // 轨迹点相对出手时的世界坐标保存，父节点移动或缩放不应拉扯历史点。
        GlobalTransform = new Transform2D(0, _origin);
        float lifetime = ActiveProfile?.Lifetime ?? Lifetime;
        float length = ActiveProfile?.MaxLength ?? MaxLength;
        while (_samples.TryPeek(out var first) &&
               (_time - first.Time >= lifetime || _distance - first.Distance > length))
            RemoveOldest();
        if (ActiveProfile is not { } profile) return;
        foreach (var sample in _samples)
        {
            float age = (float)(_time - sample.Time) / lifetime;
            sample.Image!.Modulate = new Color(Colors.White, profile.StartAlpha * (1f - age));
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_source == null || _source.InThrowFlight) return;
        // 回弹不再采样。尾端按原寿命退去，仍接受回弹途中新的墙面接触。
        if (_samples.Count > 0)
        {
            _time += delta;
            if (!UsingAfterimages)
            {
                _tailAge += delta;
                float opacity = Lifetime > 0 ? 1 - Mathf.Clamp((float)_tailAge / Lifetime, 0, 1) : 0;
                Modulate = new Color(_tint, _tint.A * opacity);
            }
            Trim();
        }
        if (_samples.Count == 0 && !_source.InThrowBounce) QueueFree();
    }

    internal void TargetContact() => Spawn(TargetEffect, Anchor(front: true), -_source.ThrowDirection);

    internal void WallContact(Vector2 point, Vector2 normal) => Spawn(WallEffect, point, normal);

    private void Spawn(PackedScene? scene, Vector2 point, Vector2 normal)
    {
        if (scene?.CanInstantiate() != true || !IsVisibleInTree() ||
            _source.GetParent() is not { } world || world.IsQueuedForDeletion()) return;
        var node = scene.Instantiate();
        if (node is not Node2D effect)
        {
            node?.Free();
            GD.PushWarning($"投掷碰撞特效需要 Node2D 根节点：{scene.ResourcePath}");
            return;
        }
        if (effect is IThrowContactTierEffect receiver)
            receiver.ConfigureThrowTier(_launchTier);
        // 特效的 +X 指向反弹侧。入树前完成定位，保留美术配置的缩放、旋转及偏移。
        var contact = new Transform2D(normal.Angle(), point);
        if (!effect.TopLevel && world is Node2D space)
            contact = space.GlobalTransform.AffineInverse() * contact;
        effect.Transform = contact * effect.Transform;
        // 碰撞层脱离家具独立退场，相对层级仍以出手时的家具为基准。
        if (effect.ZAsRelative)
            effect.ZIndex = (int)Math.Clamp(_source.ZIndex + effect.ZIndex,
                RenderingServer.CanvasItemZMin, RenderingServer.CanvasItemZMax);
        world.AddChild(effect);
    }
}
