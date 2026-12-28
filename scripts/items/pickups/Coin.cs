using System.Collections.Generic;
using Kuros.Audio;
using Kuros.Companions;
using Godot;
using Kuros.Items.World;

namespace Kuros.Items.Pickups;

//世界金币：只负责显示、吸附和一次性领取，余额由玩家 AddGold 统一维护。
[GlobalClass]
public partial class Coin : Node2D
{
    public const string CompanionPickupGroup = "companion_coins";
    [Export] public bool AllowCompanionPickup { get; set; } = true;
    [Signal] public delegate void CollectedEventHandler(SamplePlayer player, int amount);
    [Export(PropertyHint.Range, "1,999999,1,or_greater")] public int CoinAmount { get; set; } = 1;

    //允许领取的玩家分组；目标还必须是存活、可见且能够处理逻辑的 SamplePlayer。
    [ExportGroup("Automatic Pickup")]
    [Export] public string PlayerGroup { get; set; } = "player";

    //自动吸附范围，单位为世界像素；实际搜索半径取此值与领取距离的较大值。
    [Export(PropertyHint.Range, "0,2000,10,or_greater")] public float AttractionRadius { get; set; } = 240f;

    //向玩家移动的吸附速度，单位为世界像素/秒；0 表示不移动，靠近后仍可领取。
    [Export(PropertyHint.Range, "0,3000,50,or_greater")] public float AttractionSpeed { get; set; } = 900f;

    //金币根节点到玩家根节点的领取距离，单位为世界像素；运行时至少按 1 像素处理。
    [Export(PropertyHint.Range, "1,200,1,or_greater")] public float CollectionDistance { get; set; } = 40f;

    //生成后等待多少秒才允许吸附和领取；0 表示立即生效。
    [Export(PropertyHint.Range, "0,3,0.05")] public float PickupDelay { get; set; } = 0.15f;

    //是否在吸附和领取前检测金币与玩家之间的障碍，避免隔墙吸取。
    [Export] public bool CheckObstacles { get; set; } = true;

    //障碍射线检测的物理层掩码，默认检测环境层 1；设为 0 时跳过障碍检测。
    [Export(PropertyHint.Layers2DPhysics)] public uint ObstacleMask { get; set; } = 1;

    //视觉节点上下漂浮的振幅，单位为像素；0 表示关闭漂浮，不影响根节点或拾取范围。
    [ExportGroup("Presentation")]
    [Export(PropertyHint.Range, "0,40,1")] public float FloatAmplitude { get; set; } = 8f;

    //漂浮正弦波的相位速度，单位为弧度/秒；0 表示停止漂浮变化，不控制金币序列帧速度。
    [Export(PropertyHint.Range, "0,20,0.1")] public float FloatSpeed { get; set; } = 2.5f;

    //领取后金币缩小、淡出的时长，单位为秒；反馈结束后释放金币节点，不生成拾取飘字。
    [Export(PropertyHint.Range, "0.05,2,0.05")] public float CollectionFeedbackDuration { get; set; } = 0.3f;

    //是否已领取并完成入账；进入反馈阶段后保持为 true，阻止重复领取。
    public bool IsCollected { get; private set; }

    private Area2D _area = null!;
    private Node2D _visual = null!;
    private AnimatedSprite2D _sprite = null!;
    private CanvasItem _shadow = null!;
    private readonly List<SamplePlayer> _nearby = new();
    private readonly List<P2CoinCollector> _collectors = new();
    private Vector2 _visualPosition;
    private float _elapsed;
    private float _phase;
    private float _delay;

    public override void _Ready()
    {
        _area = GetNode<Area2D>("AttractionArea");
        _visual = GetNode<Node2D>("Visual");
        _sprite = GetNode<AnimatedSprite2D>("Visual/AnimatedSprite2D");
        _shadow = GetNode<CanvasItem>("Shadow");
        _visualPosition = _visual.Position;
        _phase = GD.Randf() * Mathf.Tau;
        _delay = Mathf.Max(0, PickupDelay);
        // 每个实例独立持有检测形状，不修改 PackedScene 中共享的 Shape 资源。
        _area.GetNode<CollisionShape2D>("CollisionShape2D").Shape = new CircleShape2D
        {
            Radius = Mathf.Max(1f, Mathf.Max(AttractionRadius, CollectionDistance))
        };
        _area.BodyEntered += OnBodyEntered;
        _area.BodyExited += OnBodyExited;
        _area.AreaEntered += OnAreaEntered;
        _area.AreaExited += OnAreaExited;
        AddToGroup(WorldItemSpawner.StageWorldItemsGroup);
        AddToGroup(CompanionPickupGroup);
    }

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(_area))
        {
            _area.BodyEntered -= OnBodyEntered;
            _area.BodyExited -= OnBodyExited;
            _area.AreaEntered -= OnAreaEntered;
            _area.AreaExited -= OnAreaExited;
        }
        _nearby.Clear();
        _collectors.Clear();
    }

    public override void _Process(double delta)
    {
        if (IsCollected || !IsVisibleInTree()) return;
        _elapsed += (float)delta;
        _visual.Position = _visualPosition + Vector2.Up * (Mathf.Sin(_phase + _elapsed * FloatSpeed) * FloatAmplitude);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsCollected || !IsVisibleInTree()) return;
        _delay = Mathf.Max(0, _delay - (float)delta);
        if (_delay > 0 || CoinAmount <= 0) return;

        SamplePlayer? recipient = null;
        CharacterBody2D? target = null;
        float range = Mathf.Max(0, Mathf.Max(AttractionRadius, CollectionDistance));
        float nearest = range * range;
        for (int i = _nearby.Count - 1; i >= 0; i--)
        {
            var player = _nearby[i];
            if (!GodotObject.IsInstanceValid(player) || !player.IsInsideTree() || player.IsQueuedForDeletion())
            {
                _nearby.RemoveAt(i);
                continue;
            }
            if (!CanReceive(player)) continue;
            float distance = GlobalPosition.DistanceSquaredTo(player.GlobalPosition);
            if (distance > nearest || !HasClearPath(player)) continue;
            nearest = distance;
            target = player;
            recipient = player;
        }
        for (int i = _collectors.Count - 1; i >= 0; i--)
        {
            var collector = _collectors[i];
            if (!IsInstanceValid(collector) || !collector.IsInsideTree() || collector.IsQueuedForDeletion())
            {
                _collectors.RemoveAt(i);
                continue;
            }
            var actor = collector.Companion;
            if (!IsInstanceValid(actor) || !actor!.IsInsideTree() || actor.Player is not { } player) continue;
            float distance = GlobalPosition.DistanceSquaredTo(actor.GlobalPosition);
            if (distance > nearest || (distance == nearest && target != null)
                || !CanBeFetchedBy(actor, player) || !collector.CanAttract(this, actor, player)
                || !HasClearPath(actor)) continue;
            nearest = distance;
            target = actor;
            recipient = player;
        }
        if (target == null || recipient == null) return;
        if (TryCollectAt(recipient, target)) return;
        GlobalPosition = GlobalPosition.MoveToward(target.GlobalPosition, Mathf.Max(0, AttractionSpeed) * (float)delta);
        TryCollectAt(recipient, target);
    }

    //只在领取距离内生效。领取前锁定状态，避免多碰撞体或信号重入重复加钱。
    public bool TryCollect(SamplePlayer player) => TryCollectAt(player, player);

    internal bool CanBeFetchedBy(P2CompanionController actor, SamplePlayer player) =>
        AllowCompanionPickup && !IsCollected && _delay <= 0 && CoinAmount > 0 && CanReceive(player)
        && actor.Player == player && !Kuros.Systems.Loot.LootDropMotion.IsInFlight(this)
        && player.GetGold() <= int.MaxValue - CoinAmount;

    internal bool TryCollectBy(P2CompanionController actor, SamplePlayer player) =>
        actor.IsCompanionAvailable && CanBeFetchedBy(actor, player) && TryCollectAt(player, actor);

    private bool TryCollectAt(SamplePlayer player, CharacterBody2D collector)
    {
        if (IsCollected || !IsInsideTree() || IsQueuedForDeletion() || !CanProcess() || !IsVisibleInTree() || _delay > 0 || CoinAmount <= 0
            || !CanReceive(player) || GlobalPosition.DistanceTo(collector.GlobalPosition) > Mathf.Max(1, CollectionDistance)
            || !HasClearPath(collector) || player.GetGold() > int.MaxValue - CoinAmount) return false;

        IsCollected = true;
        int amount = CoinAmount;
        SetPhysicsProcess(false);
        _area.SetDeferred(Area2D.PropertyName.Monitoring, false);
        _nearby.Clear();
        _collectors.Clear();
        player.AddGold(amount);
        // 玩家与同伴共用入账出口。同批短音由 Cue 合并，金额和领取信号仍逐枚结算。
        if (AudioManager.Instance is { } audio && audio.Cooperation?.CoinCredit is { } cue)
            audio.PlayAt(cue, this);
        EmitSignal(SignalName.Collected, player, amount);
        PlayCollectionFeedback();
        return true;
    }

    private bool CanReceive(SamplePlayer player) => GodotObject.IsInstanceValid(player)
        && player.IsInsideTree() && !player.IsQueuedForDeletion() && player.IsInGroup(PlayerGroup)
        && !player.IsDeadOrDying && !player.IsFalling && player.CanProcess() && player.IsVisibleInTree();

    private bool HasClearPath(CharacterBody2D collector)
    {
        if (!CheckObstacles || ObstacleMask == 0 || GlobalPosition.IsEqualApprox(collector.GlobalPosition)) return true;
        using var query = PhysicsRayQueryParameters2D.Create(GlobalPosition, collector.GlobalPosition, ObstacleMask);
        query.Exclude = new Godot.Collections.Array<Rid> { collector.GetRid() };
        query.CollideWithAreas = false;
        query.CollideWithBodies = true;
        // 从宝箱或家具内部落下的金币可以向外吸附，沿途遇到的其他障碍仍会挡住射线。
        query.HitFromInside = false;
        return GetWorld2D().DirectSpaceState.IntersectRay(query).Count == 0;
    }

    private void OnBodyEntered(Node2D body)
    {
        if (body is SamplePlayer player && player.IsInGroup(PlayerGroup) && !_nearby.Contains(player)) _nearby.Add(player);
    }

    private void OnBodyExited(Node2D body)
    {
        if (body is SamplePlayer player) _nearby.Remove(player);
    }

    private void OnAreaEntered(Area2D area)
    {
        if (area is P2CoinCollector collector && !_collectors.Contains(collector)) _collectors.Add(collector);
    }

    private void OnAreaExited(Area2D area)
    {
        if (area is P2CoinCollector collector) _collectors.Remove(collector);
    }

    private void PlayCollectionFeedback()
    {
        _sprite.Stop();
        float duration = Mathf.Max(0.05f, CollectionFeedbackDuration);
        var tween = CreateTween().SetParallel();
        tween.TweenProperty(_visual, "scale", _visual.Scale * 0.2f, duration).SetTrans(Tween.TransitionType.Quad);
        tween.TweenProperty(_visual, "modulate:a", 0f, duration);
        tween.TweenProperty(_shadow, "modulate:a", 0f, duration);
        tween.Chain().TweenCallback(Callable.From(QueueFree));
    }

    //飞行期间已度过的出生保护时间不在落地后重复等待；手动摆放金币仍使用原 PickupDelay。
    internal void FinishDropFlight(float elapsed) => _delay = Mathf.Max(0, _delay - elapsed);
}
