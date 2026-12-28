using Godot;
using System.Collections.Generic;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Items.World;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2FlightSkillHandler : P2SupportSkillHandler
{
    [Export] public float Duration { get; set; } = 5;
    [Export] public float ApproachSpeed { get; set; } = 2200;
    [Export] public float ApproachTimeout { get; set; } = 6;
    [Export] public float Reach { get; set; } = 95;
    /// <summary>角色缺少头顶或手部标记时使用的备用世界偏移。</summary>
    [Export] public Vector2 CarryOffset { get; set; } = new(0,-305);
    /// <summary>玩家本地坐标中的升高距离，Yui 同步相同的世界位移。</summary>
    [Export(PropertyHint.Range, "0,1000,1,or_greater")] public float Lift { get; set; } = 300;
    [Export(PropertyHint.Range, "0,3,0.01,or_greater")] public float TakeoffDuration { get; set; } = .35f;
    [Export(PropertyHint.Range, "0,3,0.01,or_greater")] public float LandingDuration { get; set; } = .3f;
    /// <summary>满高度脱手到触地的秒数，半途脱手按实际高度缩短。</summary>
    [Export(PropertyHint.Range, "0.01,2,0.01,or_greater")] public float DropDuration { get; set; } = .24f;
    [Export(PropertyHint.Range, "0,3,0.01,or_greater")] public float SeparationDuration { get; set; } = .3f;
    [Export(PropertyHint.Range, "0.01,1,0.01")] public float ShadowMinScale { get; set; } = .65f;
    [Export] public Curve? TakeoffCurve { get; set; }
    [Export] public Curve? LandingCurve { get; set; }
    [Export] public bool RescueOnFall { get; set; }
    [Export] public PackedScene? AirEffect { get; set; }
    [ExportGroup("Release Inertia")]
    /// <summary>脱手后额外上弹距离，与 Lift 同为玩家本地单位。</summary>
    [Export(PropertyHint.Range, "0,500,1,or_greater")] public float ReleaseLift { get; set; } = 120;
    [Export(PropertyHint.Range, "0,1,0.01")] public float ReleaseDelay { get; set; } = .05f;
    [Export(PropertyHint.Range, "0.01,2,0.01")] public float ReleaseRiseDuration { get; set; } = .24f;
    [Export(PropertyHint.Range, "0,2,0.01")] public float ReleaseSettleDuration { get; set; } = .35f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float ReleaseSettleRatio { get; set; } = .65f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float ReleaseVelocityRetention { get; set; } = .45f;
    [Export(PropertyHint.Range, "0,30,0.1")] public float ReleaseDrag { get; set; } = 5;
    /// <summary>可选。横轴覆盖上弹与回落总时长，纵轴为额外高度比例。</summary>
    [Export] public Curve? ReleaseLiftCurve { get; set; }
    [ExportGroup("Swing")]
    [Export] public bool EnableSwing { get; set; } = true;
    [Export(PropertyHint.Range,"0,60,0.1")] public float MaxSwingAngle { get; set; } = 15;
    [Export(PropertyHint.Range,"0,30,0.1")] public float CruiseAngle { get; set; } = 3;
    [Export(PropertyHint.Range,"0,5,0.01")] public float SwingStrength { get; set; } = 1;
    [Export(PropertyHint.Range,"0.1,10,0.1")] public float SwingFrequency { get; set; } = 2;
    [Export(PropertyHint.Range,"0,2,0.01")] public float DampingRatio { get; set; } = .55f;
    [Export(PropertyHint.Range,"0,3,0.01")] public float LandingSwingFade { get; set; } = .2f;
    [ExportGroup("Carrier Swing")]
    [Export(PropertyHint.Range,"0,30,0.1")] public float CarrierMaxAngle { get; set; } = 7;
    [Export(PropertyHint.Range,"0,15,0.1")] public float CarrierCruiseAngle { get; set; } = 2;
    [Export(PropertyHint.Range,"0,5,0.01")] public float CarrierStrength { get; set; } = 1;
    [Export(PropertyHint.Range,"0.1,10,0.1")] public float CarrierFrequency { get; set; } = 3;
    [Export(PropertyHint.Range,"0,2,0.01")] public float CarrierDamping { get; set; } = .7f;
    [ExportGroup("Landing")]
    [Export(PropertyHint.Range, "1,256,1,or_greater")] public float LandingStep { get; set; } = 32;
    [Export(PropertyHint.Range, "1,32,1")] public int LandingRings { get; set; } = 12;
    [Export(PropertyHint.Range, "4,32,1")] public int LandingDirections { get; set; } = 12;
    public override string GetHandlerTypeNormalized() => "flight";
    internal override bool ManualOnly => true;

    internal override bool CanQueueManual(P2SupportExecutor executor, P2SkillChoice choice) =>
        executor.Actor.Flight == null && !executor.Player.InCompanionFlight
        && executor.Player.StateMachine?.HasState("Flight") == true
        && Duration > 0 && ApproachSpeed > 0 && ApproachTimeout > 0 && Reach >= 0;

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        detail = "无法起飞";
        if (!CanQueueManual(executor, choice)) return false;
        if (!executor.BeginFlight(this,choice.Skill)) return false;
        detail = "飞行支援";
        return true;
    }
}

public partial class P2SupportExecutor
{
    private bool _rescue;
    internal bool Rescue()
    {
        if (!WorldInteractionFocus.Valid(Actor) || Actor.Flight != null) return false;
        foreach (var skill in _slots)
        {
            if (skill?.Handler is not P2FlightSkillHandler { RescueOnFall:true }) continue;
            _rescue = true;
            try { return Cast(new(skill,skill.DisplayName,Player.GlobalPosition),
                SupportDecision.TriggerSupportSkill("local","fall",skill.SkillId)); }
            finally { _rescue = false; }
        }
        return false;
    }

    internal bool BeginFlight(P2FlightSkillHandler handler,P2SupportSkillDefinition skill)
    {
        if (_rescue) Actor.Tasks?.BeginRescue();
        else Actor.Tasks?.Cancel();
        var order = Actor.Tasks?.TaskId;
        // 飞行接管立绘前，先还原治疗悬浮的快照。
        ReleaseFieldPose();
        var flight = new P2FlightSession(Actor,Player,handler);
        Actor.Flight = flight;
        double started = _clock;
        double? takeoff = null;
        bool Keep()
        {
            if (Actor.Tasks?.TaskId != order || Actor.Flight != flight) return false;
            if (!takeoff.HasValue)
            {
                if (!_rescue && !flight.AtHead) return _clock - started < handler.ApproachTimeout;
                if (!flight.TakeOff()) return false;
                takeoff = _clock;
                _readyAt[skill.SkillId] = _clock + skill.CooldownSeconds;
            }
            return flight.Animate((float)(_clock - takeoff.Value));
        }
        if (!Keep()) { flight.End(); return false; }
        if (_rescue) Actor.CancelDecoy();
        // 接近、飞行和分离各自计时，脱手还要等待实际动画结束，不能按预估总时长截断。
        Track(skill, float.PositiveInfinity, Keep, flight.End);
        return true;
    }
}

// 飞行只借用玩家现有的移动和碰撞。每次飞行独立记录新增的碰撞例外与视觉偏移。
internal sealed partial class P2FlightSession
{
    private readonly P2CompanionController _actor;
    private readonly SamplePlayer _player;
    private readonly P2FlightSkillHandler _settings;
    private readonly Dictionary<PhysicsBody2D,RigidBodyWorldItemEntity?> _ignored = new();
    private readonly VisualElevation2D _heroPose, _partnerPose;
    private readonly DampedSwing2D _swing = new();
    private readonly DampedSwing2D _carrierSwing = new();
    private bool? _carryFacingRight;
    private Node? _sortParent, _previousSibling;
    private int _originalIndex;

    private void PlaceBehindPlayer()
    {
        var parent = _actor.GetParent();
        if (parent == null || parent != _player.GetParent() || _actor.ZIndex != _player.ZIndex
            || _actor.GetIndex() <= _player.GetIndex()) return;
        _sortParent = parent;
        _originalIndex = _actor.GetIndex();
        _previousSibling = parent.GetChild(_originalIndex - 1);
        parent.MoveChild(_actor, _player.GetIndex());
    }

    private void RestoreDrawOrder()
    {
        if (!WorldInteractionFocus.Valid(_sortParent) || !WorldInteractionFocus.Valid(_actor)
            || _actor.GetParent() != _sortParent) return;
        var parent = _sortParent!;
        int index = Mathf.Min(_originalIndex, parent.GetChildCount() - 1);
        if (GodotObject.IsInstanceValid(_previousSibling) && _previousSibling!.GetParent() == parent)
        {
            int previous = _previousSibling.GetIndex();
            index = previous + (_actor.GetIndex() < previous ? 0 : 1);
        }
        parent.MoveChild(_actor, index);
        _sortParent = _previousSibling = null;
    }

    // 场景树顺序也会影响物理帧回调，玩家移动完成后再次对齐。
    private void SyncCarrier()
    {
        if (!Airborne || Dropped || !WorldInteractionFocus.Valid(_actor)) return;
        _actor.GlobalPosition = _player.GlobalPosition;
        if (_carryFacingRight == _player.FacingRight) return;
        _carryFacingRight = _player.FacingRight;
        _actor.SetVisualFacing(_player.FacingRight);
    }
    private Vector2 CarryOffset =>
        _player.FlightPivot is { } head && GodotObject.IsInstanceValid(head) && _player.IsAncestorOf(head)
        && _actor.FlightGripPivot is { } grip && GodotObject.IsInstanceValid(grip) && _actor.IsAncestorOf(grip)
            ? (head.GlobalPosition - _player.GlobalPosition) - (grip.GlobalPosition - _actor.GlobalPosition)
            : _settings.CarryOffset;
    private float _lastElapsed;
    private readonly float _up, _down;
    private float _height, _landingHeight = 1, _touchdownAt;
    internal bool Dropped { get; private set; }
    private float _dropStart, _dropHeight;
    private Vector2 _releaseOffset, _releasePosition;
    private float _releaseSpeed, _releaseShadow;
    private Vector2 _releaseDrift, _releaseLift;
    private float _carrierAngle;
    private Vector2 _carrierPivotOffset;
    private float _headBlend;
    private Vector2 _separationOffset;
    private float? _separationStart;
    internal bool AtHead => _headBlend >= 1 && _actor.GlobalPosition.DistanceTo(_player.GlobalPosition) <= _settings.Reach;
    private SceneTree? _tree;
    private readonly HashSet<Node> _pending = new();
    private Node2D? _fx;

    public bool Airborne { get; private set; }

    internal P2FlightSession(P2CompanionController actor,SamplePlayer player,P2FlightSkillHandler settings)
    {
        _actor=actor;
        _player=player;
        _settings=settings;
        float ramps = settings.TakeoffDuration + settings.LandingDuration;
        float scale = ramps > settings.Duration ? settings.Duration / ramps : 1;
        _up = settings.TakeoffDuration * scale;
        _down = settings.LandingDuration * scale;
        _touchdownAt = settings.Duration;
        _heroPose = new(player, player.FlightVisuals, player.FlightShadow);
        _partnerPose = new(actor, actor.FlightVisuals, actor.FlightShadow);
    }

    internal void Move(float delta)
    {
        if (!Airborne)
        {
            if (Dropped || _separationStart.HasValue) return;
            var step = _settings.ApproachSpeed * delta;
            var rootDistance = _actor.GlobalPosition.DistanceTo(_player.GlobalPosition);
            var headDistance = (_player.GlobalPosition + CarryOffset * (1 - _headBlend))
                .DistanceTo(_actor.GlobalPosition);
            float remaining = Mathf.Max(rootDistance, headDistance);
            float fraction = remaining <= step ? 1 : step / remaining;
            _headBlend = Mathf.Lerp(_headBlend, 1, fraction);
            _actor.GlobalPosition = _actor.GlobalPosition.Lerp(_player.GlobalPosition, fraction);
            _partnerPose.Apply(CarryOffset * _headBlend, 1);
            return;
        }
        if (!Dropped) _actor.GlobalPosition = _player.GlobalPosition;
        SyncBodies();
        TrackLanding();
    }

    private void OnNodeAdded(Node node)
    {
        if (node.IsInGroup(FlightPassage.Group)) _pending.Add(node);
    }

    private void OnChanged(Node node)
    {
        if (node.GetTree() != _tree) return;
        if (node.IsInGroup(FlightPassage.Group)) _pending.Add(node);
        else OnRemoved(node);
    }

    private void OnRemoved(Node node)
    {
        _pending.Remove(node);
        if (node is PhysicsBody2D body) Restore(body);
        if (node is RigidBodyWorldItemEntity item)
            foreach (var pair in _ignored)
                if (pair.Value == item) Restore(pair.Key);
    }

    private void Restore(PhysicsBody2D body)
    {
        if (_ignored.Remove(body) && GodotObject.IsInstanceValid(_player) && GodotObject.IsInstanceValid(body))
            _player.RemoveCollisionExceptionWith(body);
    }

    private void SyncBodies()
    {
        if (_pending.Count == 0) return;
        var existing = _player.GetCollisionExceptions();
        foreach (var node in _pending)
        {
            if (!WorldInteractionFocus.Valid(node) || !node.IsInGroup(FlightPassage.Group)) continue;
            var item = node as RigidBodyWorldItemEntity;
            var body = item?.PlatformCollisionBody ?? node as PhysicsBody2D;
            if (!WorldInteractionFocus.Valid(body) || body == _player || body!.GetWorld2D() != _player.GetWorld2D()
                || _ignored.ContainsKey(body) || existing.Contains(body)) continue;
            _player.AddCollisionExceptionWith(body);
            _ignored.Add(body, item);
        }
        _pending.Clear();
    }

    internal bool TakeOff()
    {
        if (!_player.BeginCompanionFlight()) return false;
        _headBlend = 1;
        _tree = _player.GetTree();
        _tree.NodeAdded += OnNodeAdded;
        _tree.NodeRemoved += OnRemoved;
        FlightPassage.Changed += OnChanged;
        foreach (var node in _tree.GetNodesInGroup(FlightPassage.Group)) _pending.Add(node);
        Airborne = true;
        PlaceBehindPlayer();
        _player.FlightMotionApplied += SyncCarrier;
        _player.FlightHit += Drop;
        _actor.BeginCarryPose();
        Move(0);
        _fx = P2SupportExecutor.SpawnVisual(_settings.AirEffect, _player);
        return true;
    }

    private static float Ease(float t, Curve? curve = null)
    {
        if (t <= 0 || t >= 1) return Mathf.Clamp(t, 0, 1);
        return curve == null ? Mathf.SmoothStep(0, 1, t) : Mathf.Clamp(curve.Sample(t), 0, 1);
    }

    private void Drop()
    {
        if (!Airborne || Dropped) return;
        Dropped = true;
        _dropStart = _lastElapsed;
        _dropHeight = _height;
        _touchdownAt = _dropStart + _settings.DropDuration * Mathf.Sqrt(_dropHeight);
        _releaseOffset = CarryOffset + _heroPose.HeightOffset(_settings.Lift * _dropHeight);
        _releasePosition = _actor.GlobalPosition;
        _releaseSpeed = _player.GetRealVelocity().X * _settings.ReleaseVelocityRetention;
        _releaseShadow = Mathf.Lerp(1, _settings.ShadowMinScale, _dropHeight);
        _actor.ReleaseCarryPose();
    }

    private void AnimateRelease(float age)
    {
        float time = age - _settings.ReleaseDelay;
        if (time <= 0) return;
        float rise = _settings.ReleaseRiseDuration;
        float settle = _settings.ReleaseSettleDuration;
        float fraction;
        if (_settings.ReleaseLiftCurve is { } curve)
            fraction = Mathf.Clamp(curve.Sample(Mathf.Min(1, time / (rise + settle))), 0, 1);
        else if (time < rise)
        {
            float left = 1 - time / rise;
            fraction = 1 - left * left;
        }
        else
            fraction = settle > 0 ? Mathf.Lerp(1, _settings.ReleaseSettleRatio, Ease((time - rise) / settle)) : 1;

        // 对指数衰减的速度积分，避免逐帧累加引起帧率差异。
        float drag = _settings.ReleaseDrag;
        float travel = drag > 0 ? (1 - Mathf.Exp(-drag * time)) / drag : time;
        _releaseDrift = Vector2.Right * (_releaseSpeed * travel);
        float lift = _settings.ReleaseLift * fraction;
        _releaseLift = _heroPose.HeightOffset(lift);
        float scale = Mathf.Lerp(1, _settings.ShadowMinScale, _dropHeight);
        _releaseShadow = _settings.Lift > 0 ? scale / (1 + (1 - _settings.ShadowMinScale) * lift / _settings.Lift) : scale;
        _partnerPose.Apply(_releaseOffset + _releaseLift + _releaseDrift, _releaseShadow,
            _carrierAngle, _releasePosition + _carrierPivotOffset, _releaseDrift);
    }

    internal void RequestLanding()
    {
        // 从上一帧实际高度下降，已经开始的下降不再重置。
        if (!Airborne || Dropped || _lastElapsed + _down >= _touchdownAt) return;
        _landingHeight = _height;
        _touchdownAt = _lastElapsed + _down;
    }

    internal bool Animate(float elapsed)
    {
        float remaining = _touchdownAt - elapsed;
        if (Dropped && _actor.InHitPose) AnimateRelease(elapsed - _dropStart);
        if (Dropped && remaining > 0)
        {
            // 玩家自由落体，Yui 的惯性不受玩家后续击退影响。
            float t = (elapsed - _dropStart) / (_touchdownAt - _dropStart);
            float height = _dropHeight * (1 - t * t);
            _heroPose.Apply(_heroPose.HeightOffset(_settings.Lift * height), Mathf.Lerp(1, _settings.ShadowMinScale, height));
            return true;
        }
        if (remaining > 0)
        {
            SyncCarrier();
            _height = remaining < _down ? _landingHeight * (1 - Ease(1 - remaining / _down, _settings.LandingCurve))
                : elapsed < _up ? Ease(elapsed / _up, _settings.TakeoffCurve)
                : 1;
            var offset = _heroPose.HeightOffset(_settings.Lift * _height);
            float shadow = Mathf.Lerp(1, _settings.ShadowMinScale, _height);
            float angle = 0, carrierAngle = 0;
            var carry = CarryOffset;
            Vector2 pivot = default;
            if (_settings.EnableSwing && _player.FlightPivot is { } anchor
                && GodotObject.IsInstanceValid(anchor) && _player.IsAncestorOf(anchor))
            {
                pivot = anchor.GlobalPosition;
                float speed = _player.MovementBaseSpeed * (1 + _player.SpeedBonusPercent / 100f);
                float horizontal = speed > 0 ? Mathf.Clamp(_player.GetRealVelocity().X / speed, -1, 1) : 0;
                angle = _swing.Step(elapsed - _lastElapsed, horizontal, Mathf.DegToRad(_settings.MaxSwingAngle),
                    Mathf.DegToRad(_settings.CruiseAngle), _settings.SwingStrength, _settings.SwingFrequency, _settings.DampingRatio);
                carrierAngle = _carrierSwing.Step(elapsed - _lastElapsed, horizontal,
                    Mathf.DegToRad(_settings.CarrierMaxAngle), Mathf.DegToRad(_settings.CarrierCruiseAngle),
                    _settings.CarrierStrength, _settings.CarrierFrequency, _settings.CarrierDamping);
                float fade = _settings.LandingSwingFade > 0
                    ? Mathf.SmoothStep(0, _settings.LandingSwingFade, remaining) : 1;
                angle *= fade;
                carrierAngle *= fade;
            }
            _lastElapsed = elapsed;
            _heroPose.Apply(offset, shadow, angle, pivot);
            // 同向旋转，支点上下的身体自然向相反方向摆动。
            _carrierAngle = carrierAngle;
            _carrierPivotOffset = pivot - carry - _actor.GlobalPosition;
            _partnerPose.Apply(carry + offset, shadow, carrierAngle, pivot - carry);
            return true;
        }
        if (Airborne) TouchDown();
        // 玩家触地独立结算，Yui 等 Hit 播完再从惯性运动的终点回位。
        if (Dropped && _actor.InHitPose) return true;
        if (!_separationStart.HasValue)
        {
            _separationStart = Dropped ? elapsed : _touchdownAt;
            _separationOffset = _actor.ComputeFollowPosition(_player.GlobalPosition) - _player.GlobalPosition;
        }
        float split = _settings.SeparationDuration <= 0 ? 1
            : Ease((elapsed - _separationStart.Value) / _settings.SeparationDuration);
        var origin = Dropped ? _releasePosition : _player.GlobalPosition;
        _actor.GlobalPosition = origin.Lerp(_player.GlobalPosition + _separationOffset, split);
        var from = Dropped ? _releaseOffset + _releaseLift + _releaseDrift : CarryOffset;
        _partnerPose.Apply(from * (1 - split), Dropped ? Mathf.Lerp(_releaseShadow, 1, split) : 1,
            Dropped ? _carrierAngle * (1 - split) : 0, _actor.GlobalPosition + _carrierPivotOffset,
            _releaseDrift * (1 - split));
        return split < 1;
    }

    internal void End()
    {
        if (GodotObject.IsInstanceValid(_actor) && _actor.Flight == this) _actor.Flight = null;
        _partnerPose.Restore();
        if (Airborne) TouchDown();
    }

    private void TouchDown()
    {
        Airborne = false;
        _player.FlightMotionApplied -= SyncCarrier;
        _player.FlightHit -= Drop;
        RestoreDrawOrder();
        if (GodotObject.IsInstanceValid(_actor)) _actor.EndCarryPose();
        FlightPassage.Changed -= OnChanged;
        if (GodotObject.IsInstanceValid(_tree))
        {
            _tree!.NodeAdded -= OnNodeAdded;
            _tree.NodeRemoved -= OnRemoved;
        }
        P2SupportExecutor.FreeVisual(_fx);
        _heroPose.Restore();
        if (!GodotObject.IsInstanceValid(_player)) return;
        _player.EndCompanionFlight();
        try
        {
            if (WorldInteractionFocus.Valid(_player) && !_player.IsDeadOrDying) Land();
        }
        finally
        {
            foreach (var body in _ignored.Keys) Restore(body);
        }
    }
}
