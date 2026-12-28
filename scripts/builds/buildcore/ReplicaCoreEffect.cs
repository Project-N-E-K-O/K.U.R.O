using System.Collections.Generic;
using Godot;
using Kuros.Actors.Heroes.States;
using Kuros.Builds.Replica;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Fx;
using Kuros.Scenes;

namespace Kuros.Builds.BuildCore;

/// <summary>跨房保留电池、样本和支援冷却。一次部署和一次按键都属于当时的房间。</summary>
[GlobalClass]
public partial class ReplicaCoreEffect : ActorEffect
{
    [ExportGroup("Deployment")]
    [Export] public PackedScene? PlayerScene { get; set; }
    [Export] public ReplicaCatalog? Catalog { get; set; }
    [Export(PropertyHint.Range, "1,1000,1,or_greater")] public float MinDeployRange { get; set; } = 240;
    [Export(PropertyHint.Range, "1,2000,1,or_greater")] public float MaxDeployRange { get; set; } = 480;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float DeployVerticalRatio { get; set; } = 2f / 3f;

    /// <summary>可选的视口坐标指针。未提供时使用当前鼠标。</summary>
    public Vector2? VirtualCursor { get; set; }

    // 卡牌按来源登记外圈百分比。升级覆盖同一来源，卸下只移除自身。
    private readonly Dictionary<string, float> _rangeBonuses = new();
    public void SetDeployRangeBonus(string id, float bonus) => _rangeBonuses[id] = Mathf.Max(0, bonus);
    public void RemoveDeployRangeBonus(string id) => _rangeBonuses.Remove(id);
    public float EffectiveDeployRange
    {
        get
        {
            float multiplier = 1 + (Controller?.GetEffect<ReplicaRangeEffect>()?.Bonus ?? 0);
            foreach (float bonus in _rangeBonuses.Values) multiplier += bonus;
            return Mathf.Max(MinDeployRange, MaxDeployRange * multiplier);
        }
    }
    [Export(PropertyHint.Range, "0.01,2,0.01")] public float PlayerDamageRatio { get; set; } = .5f;
    [Export(PropertyHint.Range, "0.05,2,0.05")] public float TargetInterval { get; set; } = .2f;
    [ExportGroup("Hologram")]
    [Export(PropertyHint.Range, "0,2,0.01")] public float RevealSeconds { get; set; } = .2f;
    [Export] public HologramProfile? Hologram { get; set; }
    [Export] public PackedScene? Afterimage { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float ProjectionOpacity { get; set; } = .65f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float DissolveSeconds { get; set; } = .16f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float WarningAt { get; set; } = .30f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float UrgentAt { get; set; } = .10f;
    [ExportGroup("Battery")]
    [Export(PropertyHint.Range, "0,10,0.05,or_greater")] public float OverloadSeconds { get; set; } = 1;
    [Export(PropertyHint.Range, "0,100,1")] public float OverloadStepPercent { get; set; } = 10;
    [Export(PropertyHint.Range, "0.001,1,0.001")] public float PlayerDrainPerSecond { get; set; } = .1f;
    [Export(PropertyHint.Range, "0.001,1,0.001")] public float RechargePerSecond { get; set; } = .1f;
    [Export(PropertyHint.Range, "0.01,1,0.01")] public float RestartAt { get; set; } = .3f;
    [ExportGroup("Scan")]
    [Export] public PackedScene ScanMarkerScene { get; set; } = null!;
    [Export(PropertyHint.Range, "0.1,60,0.1")] public float SampleLifetime { get; set; } = 8;
    [Export(PropertyHint.Range, "0.1,5,0.05")] public float ScanSeconds { get; set; } = .8f;
    [Export(PropertyHint.Range, "1,500,1")] public float ScanRange { get; set; } = 180;
    [Export(PropertyHint.Range, "1,160,0.5,or_greater")] public float MarkerRadius { get; set; } = 39.5f;
    [Export] public Vector2 MarkerOffset { get; set; } = new(0, -52);
    [Export] public Color MarkerTint { get; set; } = new(.29f, 1, .933f);

    internal sealed class RunState
    {
        internal float Battery = 1;
        internal bool Exhausted;
        internal double OverloadRemaining;
        internal int OverloadStacks;
        internal double PincerCooldown;
        internal double SwapCooldown;
        internal ReplicaModel? Sample;
        internal float ScanSavings;
        internal int Calibrations;
        internal readonly AssistCooldown Assist = new();
    }

    internal RunState State { get; set; } = new();
    public float Battery => State.Battery;
    public bool Exhausted => State.Exhausted;
    // 仅记录本房间内被断电拦截的召唤。扫描与其他部署失败不触发反馈。
    internal uint LockedDeployAttempts { get; private set; }
    public double OverloadRemaining => State.OverloadRemaining;
    public float NextSinglePercent => State.OverloadStacks * OverloadStepPercent;
    public float NextPlayerPercent => NextSinglePercent * (Controller.GetEffect<ReplicaMultiEffect>()?.Rate ?? 1);
    public float NextEnemyPercent => NextSinglePercent * (Controller.GetEffect<ReplicaReinforcementEffect>()?.Rate ?? 1);
    public float ScanSavings => State.ScanSavings;
    public float ScanSavingsLimit => Controller?.GetEffect<ReplicaOptimizeEffect>()?.Value ?? 0;
    public int Calibrations => State.Calibrations;
    public bool HasActiveSample => Deployed && _active?.Model != null && _active.Model == State.Sample;
    public bool Deployed => AttackContext.Live(Projection);
    public int ActiveCount => !Deployed ? 0 : _second == null ? 1 : 2;
    public bool Attached => Projection is PlayerReplica { Attached: true };
    public bool EnemyDeployed => _active?.Model != null;
    public int LingeringCount => _lingering.Count;
    public string SampleLabel => State.Sample?.Label ?? "";
    public string ActiveLabel => !Deployed ? "" : (_active?.Model?.Label
        ?? (Projection is PlayerReplica { Attached: true } ? "附身" : "本体")) + (_second == null ? "" : "×2");
    public bool CanScan => _focused != null;
    public bool Scanning => _locked != null;
    // 扫描预览优先。收回后才切回存储槽，本体的空型号对应双人图案。
    public int PortraitIndex => (_locked?.Model ?? (_active == null ? State.Sample : _active.Model))?.PortraitIndex ?? 0;
    public float ScanProgress => _locked == null ? 0 : Mathf.Clamp(_heldTime / ScanSeconds, 0, 1);
    internal GameActor? Projection => _active?.Body;
    internal int SampleCount => _markers.Count;

    internal bool TryChargeFromHit(float amount)
    {
        if (_active != null || LingeringCount != 0 || Battery >= 1 || amount <= 0) return false;
        Recharge(amount);
        return true;
    }

    private void Recharge(float amount)
    {
        State.Battery = Mathf.Min(1, Battery + amount);
        if (Battery >= RestartAt) State.Exhausted = false;
    }

    private readonly List<ReplicaScanMarker> _markers = new();
    private sealed class Deployment(GameActor body, ReplicaModel? model)
    {
        internal readonly GameActor Body = body;
        internal readonly ReplicaModel? Model = model;
        internal float RetargetIn;
        internal float Age;
        internal float OverdriveDrain = 1;
        internal ReplicaPursuit? Pursuit;
        internal float Remaining;
        internal ReplicaLure? Lure;
        internal int LureCapacity;
    }

    private Deployment? _active, _second;
    // 只有主动收回才转入残留。原实例继续作战，后续扫描和部署不改写它的型号与到期时间。
    private readonly List<Deployment> _lingering = new();
    private float _hitCooldown;
    private double _freeRemaining, _comboRemaining;
    private RoomScope2D? _room;
    private World2D? _world;
    private ReplicaScanMarker? _focused, _locked, _closingMarker;
    private float _heldTime;
    private bool _pressed, _long, _hadProjection;

    protected override void OnApply()
    {
        if (Actor is not SamplePlayer player) return;
        UpdateRoom(player);
        SampleEnemy.DefeatedForScan += OnDefeated;
    }

    private bool UpdateRoom(SamplePlayer player)
    {
        bool found = RoomScope2D.TryResolveMember(player, out var scope);
        if (!found || scope != _room || player.GetWorld2D() != _world)
        {
            ClearRoom();
            if (!found) return false;
            _room = scope;
            _world = player.GetWorld2D();
        }
        return true;
    }

    private void OnDefeated(SampleEnemy enemy)
    {
        if (Actor is not SamplePlayer player || !AttackContext.Live(player) || !UpdateRoom(player)
            || !AttackContext.InRoom(enemy, player.GetWorld2D(), _room)
            || Catalog?.Find(enemy) is not { } model) return;
        var marker = ScanMarkerScene.Instantiate<ReplicaScanMarker>();
        marker.Model = model;
        marker.Remaining = SampleLifetime;
        marker.Tint = MarkerTint;
        marker.Radius = MarkerRadius;
        marker.Position = enemy.GlobalPosition + MarkerOffset;
        player.GetParent().AddChild(marker);
        _markers.Add(marker);
    }

    // 资源时长为单精度，按双精度累计，并消除整帧边界的浮点尾差。
    private static double CountDown(double seconds, double delta) =>
        seconds <= delta + 1e-6 ? 0 : seconds - delta;

    protected override void OnTick(double delta)
    {
        if (Actor is not SamplePlayer player || !AttackContext.Live(player))
        {
            ClearRoom();
            return;
        }
        if (!UpdateRoom(player)) return;
        float dt = (float)delta;
        State.Assist.Tick(dt);
        State.OverloadRemaining = CountDown(State.OverloadRemaining, delta);
        if (State.OverloadRemaining == 0) State.OverloadStacks = 0;
        State.PincerCooldown = CountDown(State.PincerCooldown, delta);
        State.SwapCooldown = CountDown(State.SwapCooldown, delta);
        _hitCooldown = Mathf.Max(0, _hitCooldown - dt);
        // 直接读取当前角色的卡，换核重装后也能使用已有层数，型号资源不被改写。
        float rate = Controller.GetEffect<ReplicaEnergyEffect>()?.Rate ?? 1;
        var lure = Controller.GetEffect<ReplicaLureEffect>();
        if (LingeringCount > 0)
        {
            bool enabled = Controller.GetEffect<ReplicaLingerEffect>() != null;
            for (int i = LingeringCount - 1; i >= 0; --i)
            {
                var copy = _lingering[i];
                copy.Remaining -= dt;
                if (!enabled || copy.Remaining <= 0 || !Valid(copy))
                {
                    _lingering.RemoveAt(i);
                    RemoveDeployment(copy, dissolve: true);
                    continue;
                }
                UpdateDeployment(copy, player, lure, dt);
            }
        }
        if (_active is { Model: not null } lost && !Valid(lost) && _second != null && Valid(_second))
        {
            RemoveDeployment(lost, false);
            _active = _second;
            _second = null;
        }
        if (_active != null && !Valid(_active)) Recall();
        if (_second != null && !Valid(_second))
        {
            RemoveDeployment(_second, false);
            _second = null;
        }
        if (_active is { } active)
        {
            float drain = (active.Model?.DrainPerSecond ?? PlayerDrainPerSecond) * rate;
            if (active.Model != null)
            {
                drain *= active.OverdriveDrain * (Controller.GetEffect<ReplicaOptimizeEffect>()?.Rate(State.ScanSavings) ?? 1);
                if (_second != null) drain *= Controller.GetEffect<ReplicaReinforcementEffect>()?.Rate ?? 1;
            }
            else
            {
                drain *= PlayerDrainRate();
                if (_second != null) drain *= Controller.GetEffect<ReplicaMultiEffect>()?.Rate ?? 1;
            }
            Spend(dt * drain);
            if (Battery > 0)
            {
                UpdateDeployment(active, player, lure, dt, drain);
                if (_second != null) UpdateDeployment(_second, player, lure, dt, drain);
            }
        }
        else if (LingeringCount == 0)
        {
            Recharge(dt * RechargePerSecond * rate);
        }
        _freeRemaining = CountDown(_freeRemaining, delta);
        _comboRemaining = CountDown(_comboRemaining, delta);
        TrackMarkers(player, dt);
        ReadCommand(player, dt);
        // 按键判定后再刷新，保证地面倒计时、锁定和 HUD 在同一帧切换。
        foreach (var mark in _markers)
            mark.Refresh(mark == _focused, mark.Remaining / SampleLifetime, mark == _locked ? ScanProgress : -1f);
    }

    private bool Valid(Deployment copy) => AttackContext.Live(copy.Body)
        && AttackContext.InRoom(copy.Body, _world!, _room)
        && copy.Body is not SampleEnemy { CombatProfile.IsCancelled: true };

    private void UpdateDeployment(Deployment copy, SamplePlayer player, ReplicaLureEffect? card, float dt, float drain = 0)
    {
        if (drain > 0 && Battery <= WarningAt && copy.Body.VisualGroup?.Hologram is { } visual)
        {
            bool urgent = Battery <= UrgentAt;
            visual.UpdateWarning(Battery / drain, (urgent ? UrgentAt : WarningAt) / drain, urgent);
        }
        if (copy.Body is PlayerReplica { Attached: true }) return;
        if (copy.Body is SampleEnemy ally)
        {
            copy.Age += dt;
            UpdateEnemyDamage(copy);
            var pursuit = Controller.GetEffect<ReplicaPursuitEffect>();
            bool locked = pursuit != null && (copy.Pursuit ??= new()).Tick(ally, player, pursuit, dt);
            if (!locked && (copy.RetargetIn -= dt) <= 0)
            {
                copy.Model!.Retarget(ally, player);
                copy.RetargetIn = TargetInterval;
            }
        }
        if (copy.LureCapacity != (card?.Capacity ?? 0))
        {
            copy.Lure?.Clear();
            copy.LureCapacity = card?.Capacity ?? 0;
            if (card != null)
            {
                copy.Lure ??= new ReplicaLure();
                copy.Lure.Begin(copy.Body, player, card.Radius, card.Capacity, card.SearchInterval);
            }
        }
        else copy.Lure?.Tick(dt);
    }

    // 同一核心的当前组、残留和追击共用计时。只给当前玩家投影供能，不减诱饵受击费用。
    private void OnPlayerHit(PlayerReplica source, bool joint)
    {
        if (Projection is not PlayerReplica || !Deployed || !AttackContext.InRoom(source, _world!, _room)) return;
        if (joint && State.PincerCooldown <= 0 && Controller.GetEffect<ReplicaPincerEffect>() is { } pincer)
        {
            State.PincerCooldown = pincer.Cooldown;
            _freeRemaining = pincer.Seconds;
        }
        if (Controller.GetEffect<ReplicaComboEffect>() is { } combo) _comboRemaining = combo.Seconds;
    }

    private float PlayerDrainRate()
    {
        if (_freeRemaining > 0 && Controller.GetEffect<ReplicaPincerEffect>() != null) return 0;
        return _comboRemaining > 0 ? Controller.GetEffect<ReplicaComboEffect>()?.Rate ?? 1 : 1;
    }

    internal bool TrySwap(float cooldown)
    {
        if (State.SwapCooldown > 0 || Actor is not SamplePlayer player ||
            _active?.Body is not PlayerReplica { Attached: false } first || !Valid(_active)) return false;
        var second = _second != null && Valid(_second) ? _second.Body as PlayerReplica : null;
        if (second != null && player.GlobalPosition.DistanceSquaredTo(second.GlobalPosition)
            < player.GlobalPosition.DistanceSquaredTo(first.GlobalPosition)) (first, second) = (second, first);
        if (!ReplicaSwap.TrySwap(player, first) && (second == null || !ReplicaSwap.TrySwap(player, second))) return false;
        State.SwapCooldown = cooldown;
        return true;
    }

    private void OnProjectionHit()
    {
        if (_hitCooldown > 0 || Controller.GetEffect<ReplicaLureEffect>() is not { } card) return;
        _hitCooldown = card.HitInterval;
        Spend(card.CostPercent / 100f);
    }

    private void Spend(float cost)
    {
        State.Battery = Mathf.Max(0, Battery - cost);
        if (Battery > 0) return;
        State.Exhausted = true;
        EndDeployments(dissolve: true);
    }

    private bool Near(SamplePlayer player, ReplicaScanMarker marker) =>
        player.GlobalPosition.DistanceSquaredTo(marker.GlobalPosition - MarkerOffset) <= ScanRange * ScanRange;

    private void TrackMarkers(SamplePlayer player, float dt)
    {
        _focused = null;
        float nearest = ScanRange * ScanRange;
        for (int i = _markers.Count - 1; i >= 0; --i)
        {
            var mark = _markers[i];
            if (!IsInstanceValid(mark) || !mark.IsInsideTree() || mark.IsQueuedForDeletion())
            {
                if (_locked == mark) EndPress();
                _markers.RemoveAt(i);
                continue;
            }
            // 上一帧仍高亮时按下就预留本次扫描，原倒计时继续走，中断不续期。
            if (mark.Remaining <= 0 && mark != _locked)
            {
                mark.QueueFree();
                _markers.RemoveAt(i);
                continue;
            }
            mark.Remaining -= dt;
            float distance = player.GlobalPosition.DistanceSquaredTo(mark.GlobalPosition - MarkerOffset);
            if (distance <= nearest && (_locked == null || mark == _locked))
            {
                _focused = mark;
                nearest = distance;
            }
        }
    }

    private void ReadCommand(SamplePlayer player, float dt)
    {
        const string key = InputActions.CoreSkill;
        if (player.IsFalling || player.InCompanionFlight || player.StateMachine?.CurrentState is PlayerHitState or PlayerFrozenState)
        {
            EndPress();
            return;
        }
        if (player.WasActionJustPressed(key))
        {
            _pressed = true;
            _long = false;
            _heldTime = 0;
            _locked = _focused;
            _hadProjection = Deployed;
            // 附近没有扫描点时，本次无论短按长按都只收回。
            if (_hadProjection && _locked == null)
            {
                ManualRecall();
                EndPress();
                return;
            }
        }
        if (!_pressed) return;
        if (_locked != null && (!Near(player, _locked) || player.StateMachine?.CurrentState is PlayerDashState))
        {
            EndPress();
            return;
        }
        if (!player.IsActionHeldArbitrated(key))
        {
            if (!_long && (player.WasActionShortPressed(key) || _heldTime <= dt))
            {
                if (_hadProjection) ManualRecall();
                else Deploy(player, null);
            }
            EndPress();
            return;
        }
        _heldTime += dt;
        _long |= player.WasActionLongPressTriggered(key);
        if (!_long) return;
        if (_locked != null)
        {
            if (_heldTime < ScanSeconds) return;
            RecordScan(_locked.Model);
            _markers.Remove(_locked);
            // 已收录的标记只播放收束，不能再参与选取。切房、换核时也要立即移除。
            if (IsInstanceValid(_closingMarker)) _closingMarker!.QueueFree();
            _closingMarker = _locked;
            _closingMarker.FinishScan();
            _focused = null;
        }
        else if (!_hadProjection && State.Sample != null)
            Deploy(player, State.Sample);
        EndPress();
    }

    private void RecordScan(ReplicaModel model)
    {
        if (Controller.GetEffect<ReplicaOptimizeEffect>() is { } optimize)
            State.ScanSavings = Mathf.Clamp(State.ScanSavings + optimize.SavingPerScan, 0, optimize.Value);
        if (model != State.Sample) State.Calibrations = 0;
        else if (Controller.GetEffect<ReplicaCalibrationEffect>() is { } calibration)
            State.Calibrations = Mathf.Min(calibration.Limit, State.Calibrations + 1);
        State.Sample = model;
        // 扫描可以在出手过程中完成。同帧生效，保留已经在场的实例及其原招式。
        if (_active != null) UpdateEnemyDamage(_active);
        if (_second != null) UpdateEnemyDamage(_second);
        foreach (var copy in _lingering) UpdateEnemyDamage(copy);
    }

    private void UpdateEnemyDamage(Deployment copy)
    {
        if (copy.Body is not SampleEnemy { CombatProfile: { } profile }) return;
        float burst = Controller.GetEffect<ReplicaBurstEffect>()?.Bonus(copy.Age) ?? 0;
        float calibration = copy.Model == State.Sample
            ? Controller.GetEffect<ReplicaCalibrationEffect>()?.Bonus(State.Calibrations) ?? 0 : 0;
        profile.DamageMultiplier = 1 + burst + calibration;
    }

    private void EndPress()
    {
        _pressed = false;
        _locked = null;
        _heldTime = 0;
    }

    private void Deploy(SamplePlayer player, ReplicaModel? model)
    {
        if (Exhausted)
        {
            LockedDeployAttempts++;
            return;
        }
        if (Projection != null || Battery <= 0) return;
        // 留有可供投影工作的余电才部署，避免支付后同帧断电清空已有残留。
        if (Battery <= NextSinglePercent / 100f) return;
        var cursor = VirtualCursor is { } point ? player.GetCanvasTransform().AffineInverse() * point
            : Kuros.Companions.P2CommandController.AimWorld(player);
        var attach = model == null ? Controller.GetEffect<ReplicaAttachEffect>() : null;
        if (attach != null && !ReplicaAttachment.PointsAt(player, cursor, attach.Selection)) attach = null;
        var first = Prepare(player, model, cursor, attach);
        if (first == null) return;
        Deployment? second = null;
        if (first.Body is PlayerReplica twin && Controller.GetEffect<ReplicaMultiEffect>() is { } multi)
            second = Prepare(player, null, cursor, attach, twin, multi.FollowDelay);
        else if (model != null && Controller.GetEffect<ReplicaReinforcementEffect>() != null)
            second = Prepare(player, model, cursor, null, first.Body);
        float cost = (second == null ? NextSinglePercent : model == null ? NextPlayerPercent : NextEnemyPercent) / 100f;
        if (Battery <= cost)
        {
            if (second != null) Discard(second.Body);
            Discard(first.Body);
            return;
        }
        Spend(cost);
        if (OverloadSeconds > 0 && OverloadStepPercent > 0)
        {
            State.OverloadRemaining = OverloadSeconds;
            State.OverloadStacks++;
        }
        _active = first;
        _second = second;
        Activate(player, first, 0);
        if (second != null) Activate(player, second, 1);
    }

    private Deployment? Prepare(SamplePlayer player, ReplicaModel? model, Vector2 cursor, ReplicaAttachEffect? attach,
        GameActor? first = null, float followDelay = 0)
    {
        var scene = model == null ? PlayerScene : model.EnemyScene;
        if (scene == null) return null;
        var node = scene.Instantiate();
        if (model == null && node is PlayerReplica twin)
        {
            float size = Controller.GetEffect<ReplicaGiantEffect>()?.Multiplier ?? 1;
            twin.Bind(player, PlayerDamageRatio, attach != null, followDelay, size);
        }
        else if (model != null && node is SampleEnemy { SupportsCombatProfile: true } enemy)
            enemy.ConfigureCombat(new AttackProfile(player, null, TargetableFactions.Enemy)
                { SharedAssist = State.Assist, SolidReplica = true });
        else
        {
            node?.Free();
            return null;
        }
        var actor = (GameActor)node;
        if (attach != null)
        {
            actor.Position = player.Position;
        }
        else if (!PlaceExternal(player, actor, first, cursor))
        {
            Discard(actor);
            return null;
        }
        return new Deployment(actor, model);
    }

    private static void Discard(GameActor actor)
    {
        if (actor is SampleEnemy failed) failed.CombatProfile?.Cancel();
        actor.Free();
    }

    private void Activate(SamplePlayer player, Deployment deployed, int layer)
    {
        var actor = deployed.Body;
        // 每具只在入场时读取一次，残留沿用原实例，不能重复叠加或影响玩家本体。
        var overdrive = actor is SampleEnemy ? Controller.GetEffect<ReplicaOverdriveEffect>() : null;
        if (overdrive != null)
        {
            actor.AttackSpeedMultiplier *= overdrive.ActionRate;
            deployed.OverdriveDrain = overdrive.DrainRate;
        }
        player.GetParent().AddChild(actor);
        if (actor is PlayerReplica copy) copy.HitResolved += OnPlayerHit;
        if (Hologram != null)
            HologramVisualEffect.Attach(actor, Hologram, ProjectionOpacity, (actor as PlayerReplica)?.Weapon, RevealSeconds);
        if (actor is PlayerReplica { Attached: true } attached) ReplicaAttachment.Style(attached, layer);
        else ReplicaFeedbackArea.Install(actor, player, deployed.Model, OnProjectionHit);
        UpdateDeployment(deployed, player, Controller.GetEffect<ReplicaLureEffect>(), 0);
        if (actor is SampleEnemy enemy)
        {
            ReplicaAttackPolicy.Install(enemy, deployed.Model!, Controller.GetEffect<ReplicaSignatureEffect>() != null,
                overdrive?.CooldownRate ?? 1);
        }
    }

    private bool PlaceExternal(SamplePlayer player, GameActor actor, GameActor? first, Vector2 cursor)
    {
        var range = EffectiveDeployRange;
        if (first is SampleEnemy lead)
            return ReplicaPlacement.TryPlaceReinforcement(player, (SampleEnemy)actor, _room, lead,
                MinDeployRange, range, DeployVerticalRatio);
        if (first is PlayerReplica primary)
            return ReplicaPlacement.TryPlaceSecond(player, (PlayerReplica)actor, _room, primary,
                MinDeployRange, range, DeployVerticalRatio);
        if (actor is PlayerReplica { SizeMultiplier: > 1 } giant)
            return ReplicaPlacement.TryPlaceGiant(player, giant, _room, cursor, MinDeployRange, range, DeployVerticalRatio);
        return ReplicaPlacement.TryPlace(player, actor, _room, cursor, MinDeployRange, range, DeployVerticalRatio);
    }

    private void ManualRecall() => Recall(true, Controller.GetEffect<ReplicaLingerEffect>()?.Seconds ?? 0);

    private void EndDeployments(bool dissolve)
    {
        Recall(dissolve);
        foreach (var copy in _lingering) RemoveDeployment(copy, dissolve);
        _lingering.Clear();
    }

    private void Recall(bool dissolve = false, float linger = 0)
    {
        if (_active == null) return;
        void Release(Deployment copy)
        {
            if (linger <= 0 || !Valid(copy)) RemoveDeployment(copy, dissolve);
            else
            {
                copy.Remaining = linger;
                _lingering.Add(copy);
            }
        }
        Release(_active);
        if (_second != null) Release(_second);
        _active = _second = null;
        _freeRemaining = _comboRemaining = 0;
    }

    private void RemoveDeployment(Deployment copy, bool dissolve)
    {
        copy.Lure?.Clear();
        var actor = copy.Body;
        if (!IsInstanceValid(actor)) return;
        if (actor is PlayerReplica twin) twin.HitResolved -= OnPlayerHit;
        if (dissolve && DissolveSeconds > 0 && Afterimage != null && actor!.IsVisibleInTree() &&
            actor.VisualGroup?.Hologram != null && actor.ResolveSpineSprite() != null)
            Afterimage.Instantiate<HologramAfterimage>().ShowPose(actor, (actor as PlayerReplica)?.Weapon, DissolveSeconds);
        if (actor is SampleEnemy enemy) enemy.CombatProfile?.Cancel();
        actor!.ProcessMode = ProcessModeEnum.Disabled;
        actor.Hide();
        actor.QueueFree();
    }

    private void ClearRoom()
    {
        LockedDeployAttempts = 0;
        EndPress();
        EndDeployments(dissolve: false);
        foreach (var mark in _markers)
            if (IsInstanceValid(mark)) mark.QueueFree();
        _markers.Clear();
        if (IsInstanceValid(_closingMarker)) _closingMarker!.QueueFree();
        _closingMarker = null;
        _focused = null;
        _world = null;
        _room = null;
    }

    public override void OnRemoved()
    {
        SampleEnemy.DefeatedForScan -= OnDefeated;
        ClearRoom();
        base.OnRemoved();
    }
}
