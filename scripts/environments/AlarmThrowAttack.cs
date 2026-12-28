using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Effects;
using Kuros.Fx;
using Kuros.Scenes;
using System.Collections.Generic;

namespace Kuros.Environments;

/// <summary>单一投掷预制体。散布、飞行和落地效果由投掷物提供，警报只指定出手时机和目标。</summary>
[GlobalClass]
public partial class AlarmThrowAttack : AlarmAttack
{
    [Export] public PackedScene? ThrowScene { get; set; }
    /// <summary>起点相对落点的本地偏移，连续两枚从左右两侧交替飞入。</summary>
    [Export] public Vector2 LaunchOffset { get; set; } = new(1850, 180);
    /// <summary>可选，本地坐标。只在此矩形与房间的交集内选点，空矩形沿用房间边界。</summary>
    [Export] public Rect2 LandingBounds { get; set; }
    [ExportGroup("Emoji Bomb")]
    /// <summary>落地后的引信秒数。-1 沿用炸弹场景，0 落地即爆。飞行和预警时间不变。</summary>
    [Export(PropertyHint.Range, "-1,600,0.01")] public float BombFuseSeconds { get; set; } = -1;
    /// <summary>单次爆炸的基础伤害。-1 沿用炸弹场景，0 保留爆炸表现。</summary>
    [Export(PropertyHint.Range, "-1,9999,1")] public int BombDamage { get; set; } = -1;
    [ExportGroup("Presentation")]
    /// <summary>警报飞行物与落点预警共用的绝对绘制层。</summary>
    [Export(PropertyHint.Range, "-4096,4096,1")] public int ThrowZIndex { get; set; } = 3;
    /// <summary>落地引信应与角色同层，按落点与角色脚点排序。</summary>
    [Export(PropertyHint.Range, "-4096,4096,1")] public int BombZIndex { get; set; } = 2;
    [Export(PropertyHint.Range, "-4096,4096,1")] public int ExplosionZIndex { get; set; } = 3;

    public int ShotsFired { get; private set; }
    public int ShotsLanded { get; private set; }
    public int PendingShots => _shots.Count;
    public float ScatterRadius { get; private set; }
    public Vector2 LastTarget { get; private set; }
    public Vector2 LastImpact { get; private set; }

    private readonly List<EnemyThrowProjectile> _shots = new();
    // 只有真正引爆的视觉实例才发光。落地、伤害、弹坑与引信取消都不代表爆炸开始。
    private readonly List<ExplosionEffect> _blasts = new();
    internal override IReadOnlyList<ExplosionEffect> Blasts => _blasts;
    private Node2D? _effects;
    private RoomBlastSource? _source;

    public override void _EnterTree() => YSortEnabled = true;

    internal override void Cancel()
    {
        _shots.Clear();
        _blasts.Clear();
        if (IsInstanceValid(_source)) _source!.Cancelled = true;
        _source = null;
        if (IsInstanceValid(_effects))
        {
            // 同一帧中止整棵表现子树，包含已经着地的爆炸、碎片和残影。
            _effects!.ChildEnteredTree -= OnEffectEntered;
            _effects.ChildExitingTree -= OnEffectExiting;
            _effects.Hide();
            _effects.ProcessMode = ProcessModeEnum.Disabled;
            _effects.QueueFree();
        }
        _effects = null;
    }

    private bool ValidTarget(RoomScope2D scope, Vector2 world) => scope.Contains(world)
        && (!LandingBounds.HasArea() || LandingBounds.HasPoint(ToLocal(world)));

    private void OnEffectEntered(Node child)
    {
        if (child is LandingIndicator marker)
        {
            marker.ZAsRelative = false;
            marker.ZIndex = ThrowZIndex;
        }
        if (child is EmojiBoomEffect bomb && _source is { Active: true }
            && bomb.Attacker == _source && _source.Contains(bomb))
        {
            bomb.ZAsRelative = true;
            bomb.ZIndex = 0;
            // 落地时只配置本次实例，避免修改同一预制体的其他投手或已点燃的炸弹。
            if (BombDamage >= 0)
            {
                bomb.BoomDmgOverrides = bomb.BoomDmgOverrides.Duplicate();
                bomb.BoomDmgOverrides[nameof(BoomDmgEffect.Damage)] = BombDamage;
            }
            if (BombFuseSeconds >= 0) bomb.SetFuse(BombFuseSeconds);
        }
        if (child is ExplosionEffect blast && _source is { Active: true }
            && blast.Attacker == _source && _source.Contains(blast))
        {
            blast.ZAsRelative = false;
            blast.ZIndex = ExplosionZIndex;
            _blasts.Add(blast);
        }
    }

    private void OnEffectExiting(Node child)
    {
        if (child is ExplosionEffect blast) _blasts.Remove(blast);
    }

    internal override void Fire(RoomScope2D scope, SamplePlayer player, RandomNumberGenerator random)
    {
        var node = ThrowScene?.Instantiate();
        if (node is not EnemyThrowProjectile shot || shot.LandingIndicatorPrefab == null)
        {
            node?.Free();
            GD.PushWarning($"{GetPath()}: 投掷物或落点预警配置无效，跳过本次攻击。");
            return;
        }
        ScatterRadius = shot.ScatterRadius;
        var center = ToLocal(player.GlobalPosition);
        Vector2 target = default;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            target = ToGlobal(center + shot.SampleScatter(random));
            if (ValidTarget(scope, target)) break;
            if (attempt == 11) { shot.Free(); return; }
        }
        if (!IsInstanceValid(_effects))
        {
            _effects = new Node2D { ZAsRelative = false, ZIndex = BombZIndex, YSortEnabled = true };
            _effects.ChildEnteredTree += OnEffectEntered;
            _effects.ChildExitingTree += OnEffectExiting;
            AddChild(_effects);
            _source = new RoomBlastSource
            {
                Scope = scope, Player = player, CollisionLayer = 0, CollisionMask = 0,
                ProcessMode = ProcessModeEnum.Disabled
            };
            _effects.AddChild(_source, @internal: InternalMode.Back);
        }
        var offset = LaunchOffset;
        if (ShotsFired % 2 != 0) offset.X = -offset.X;
        // 飞行用独立绝对层，落地后的引信按投掷物原有流程继承容器层。
        shot.ZAsRelative = false;
        shot.ZIndex = ThrowZIndex;
        shot.Attacker = _source;
        shot.ConfigureFlight(target);
        DestructionVisuals.PlaceAndAdd(shot, _effects!, target + GlobalTransform.BasisXform(offset));
        _shots.Add(shot);
        LastTarget = target;
        ShotsFired++;
    }

    internal override void Advance(float dt)
    {
        for (int i = 0; i < _shots.Count;)
        {
            var shot = _shots[i];
            if (!IsInstanceValid(shot) || !shot.IsInsideTree() || shot.IsQueuedForDeletion()
                || shot.GetParent() != _effects || _source?.Scope is not { } scope || !ValidTarget(scope, shot.TargetPosition))
            {
                if (IsInstanceValid(shot)) shot.QueueFree();
                _shots.RemoveAt(i);
                continue;
            }
            if (!shot.AdvanceFlight(dt)) { i++; continue; }
            _shots.RemoveAt(i);
            ShotsLanded++;
            LastImpact = shot.TargetPosition;
        }
    }
}
