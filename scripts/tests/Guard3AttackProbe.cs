using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Core;
using Kuros.Core.Events;
using Kuros.Effects;
using Kuros.Fx;
using Kuros.Items.World;
using Kuros.Scenes;

public partial class Guard3AttackProbe : Node2D
{
    // 记录入树当刻的归属，避免只存活一帧的 BoomDmg 被轮询漏掉。
    private readonly List<(Node Node, AttackContext? Context, GameActor? Attacker)> _shots = new();
    private AttackContext? _explosionVisual;
    private bool _isolated;

    private void Observe(Node node)
    {
        if (node is ExplosionEffect visual && visual.AttackContext != null)
            _explosionVisual = visual.AttackContext;
        if (node is not (EnemyBullet or EnemyThrowProjectile or EmojiBoomEffect or BoomDmgEffect)) return;
        var receiver = node as IAttackContextReceiver;
        _shots.Add((node, receiver?.AttackContext, receiver?.Attacker));
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        GD.Print("[Guard3] PASS " + message);
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override void _EnterTree()
    {
        _isolated = OS.GetEnvironment("APPDATA").Replace('\\', '/').Contains("/.godot/guard3-check/", StringComparison.OrdinalIgnoreCase);
        if (!_isolated) return;
        foreach (var node in GetTree().Root.GetChildren())
        {
            if (node is EnemyStageWarmer enemies) enemies.EnemySceneDirs = new();
            if (node is ParticleEffectWarmer particles) particles.ScenesToWarm = new();
        }
    }

    public override async void _Ready()
    {
        if (!_isolated) { GD.PushError("Run via RunGuard3Checks.ps1"); GetTree().Quit(1); return; }
        try
        {
            await Frames(2);
            GetTree().NodeAdded += Observe;
            await RunChecks();
            GD.Print("[Guard3] COMPLETE");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[Guard3] FAIL " + error); GetTree().Quit(1); }
        finally { GetTree().NodeAdded -= Observe; }
    }

    private Node2D Room(string name)
    {
        var room = new Node2D { Name = name, Position = new(-330, 240), Rotation = .06f };
        AddChild(room);
        room.AddChild(new RoomScope2D { Bounds = new Rect2(-4000, -3000, 8000, 6000) });
        return room;
    }

    private static SampleEnemy Spawn(Node2D parent, string name, Vector2 point, AttackProfile? profile = null, bool automatic = false)
    {
        var guard = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard3.tscn").Instantiate<SampleEnemy>();
        guard.Name = name;
        guard.Position = parent.ToLocal(point);
        if (profile != null) guard.ConfigureCombat(profile);
        // 禁用 FSM 的帧处理不会断开 BodyEntered。手动点招时隔离控制器的入区信号，
        // 保留各招式真实的触发区和起手判断。自主选招用例保持原场景接线。
        if (!automatic) Template<EnemyAttackController>(guard).PlayerDetectionAreaPath = new NodePath();
        parent.AddChild(guard);
        if (automatic) return guard;
        // 仅禁用自主行动。保留角色受伤合并、碰撞、投射物和延时效果的真实处理。
        guard.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
        foreach (var movement in guard.GetChildren().OfType<EnemyChaseMovement>())
            movement.ProcessMode = ProcessModeEnum.Disabled;
        guard.FlipFacing(true);
        return guard;
    }

    private static T Template<T>(SampleEnemy guard) where T : EnemyAttackTemplate =>
        guard.FindChildren("*", "", true, false).OfType<T>().Single();

    private T Fire<T>(SampleEnemy guard, EnemyAttackTemplate attack) where T : Node2D
    {
        _shots.Clear();
        Check(attack.TryStart(), $"{guard.Name} starts {attack.AttackName}");
        attack.Tick(attack.WarmupDuration + .001);
        attack.TriggerAnimationHit();
        attack.Tick(attack.ActiveDuration + .001);
        attack.Tick(attack.RecoveryDuration + .001);
        attack.Cancel(clearCooldown: true);
        Check(_shots.Count == 1 && _shots[0].Node is T && _shots[0].Attacker == guard &&
            _shots[0].Context is { } c && c.Attacker == guard && c.Beneficiary == (guard.CombatProfile?.Beneficiary ?? guard) &&
            c.IsRestricted == (guard.CombatProfile != null), $"{guard.Name} emits one {typeof(T).Name} with its own context");
        return (T)_shots[0].Node;
    }

    private EnemyThrowProjectile Throw(SampleEnemy guard, GameActor target)
    {
        var flight = Fire<EnemyThrowProjectile>(guard, Template<EnemyThrowAttack>(guard));
        Check(flight.TargetPosition.DistanceTo(target.GlobalPosition) <= flight.ScatterRadius + .01f,
            $"{guard.Name} scatters around {target.Name}");
        return flight;
    }

    private async Task AwaitLanding(Vector2 point)
    {
        for (int i = 0; i < 100 && _shots.Count < 2; i++) await Frames(1);
        Check(_shots.Count == 2 && _shots[1].Node is EmojiBoomEffect bomb &&
            bomb.GlobalPosition.DistanceTo(point) < .1f && _shots[1].Context == _shots[0].Context &&
            _shots[1].Attacker == _shots[0].Attacker, "EmojiBoom keeps locked world point and original source");
    }

    private async Task AwaitExplosion()
    {
        _explosionVisual = null;
        await Frames(110);
        Check(_shots.Count == 3 && _shots[2].Node is BoomDmgEffect && _shots[2].Context == _shots[0].Context &&
            _shots[2].Attacker == _shots[0].Attacker, "delayed explosion inherits the same context exactly once");
        Check(_explosionVisual != null && _explosionVisual == _shots[2].Context,
            "blast visual and damage share the same attack context");
    }

    private async Task RunChecks()
    {
        // 重叠范围内按各自父级所属的房间实例判断。所有摆放点使用世界坐标。
        var room = Room("First");
        var other = Room("Second");
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        player.Name = "Owner";
        player.Position = room.ToLocal(new(760, -580));
        room.AddChild(player);
        player.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
        var original = Spawn(room, "Original", new(1080, 110));
        var replacement = Spawn(room, "Replacement", new(-950, -210));
        var outsider = Spawn(other, "OtherInstance", original.GlobalPosition);
        var profile = new AttackProfile(player, original, TargetableFactions.Enemy, allowSelfDamage: false);
        var guard = Spawn(room, "Projection", Vector2.Zero, profile);
        var ally = Spawn(room, "Ally", new(580, 55), new AttackProfile(player, original, TargetableFactions.Enemy));
        int ownerHp = player.CurrentHealth;
        await Frames(6);
        var gun = Template<EnemySimpleMeleeAttack>(guard);
        var grenade = Template<EnemyThrowAttack>(guard);
        Check(guard.CombatTarget == original && original.CombatTarget == player && !guard.IsInGroup("enemies") &&
            original.IsInGroup("enemies"), "independent targets and encounter membership");
        profile.SetTarget(outsider);
        Check(guard.CombatTarget == null && !gun.CanStart() && !grenade.CanStart(), "overlapping room cannot supply a target");
        profile.SetTarget(original);
        GameActor? source = null;
        original.DamageTakenDetailed += (_, _, attacker) => source = attacker;
        var bullet = Fire<EnemyBullet>(guard, gun);
        Vector2 muzzle = bullet.GlobalPosition;
        await Frames(3);
        Check(IsInstanceValid(bullet) && bullet.GlobalPosition.Y > muzzle.Y + 4, "bullet tilts toward enemy, away from owner");
        profile.SetTarget(null);
        await Frames(35);
        Check(original.CurrentHealth == original.MaxHealth - 15 && source == guard && ally.CurrentHealth == ally.MaxHealth &&
            outsider.CurrentHealth == outsider.MaxHealth && player.CurrentHealth == ownerHp, "launched shot hits only the same-room enemy");
        Check(guard.CombatTarget == null && !gun.CanStart() && !grenade.CanStart(), "no owner fallback after target loss");

        profile.SetTarget(original);
        var point = Throw(guard, original).TargetPosition;
        profile.SetTarget(null);
        original.GlobalPosition = new(-900, 0);
        replacement.GlobalPosition = point;
        outsider.GlobalPosition = point;
        guard.GlobalPosition = point + new Vector2(-160, 0);
        ally.GlobalPosition = point + new Vector2(150, 0);
        player.GlobalPosition = point + new Vector2(0, -100);
        var box = GD.Load<PackedScene>("res://scenes/items/Furniture_A_cubeA.tscn").Instantiate<RigidBodyWorldItemEntity>();
        box.MaxHP = 300;
        box.Position = room.ToLocal(point + new Vector2(0, 105));
        room.AddChild(box);
        float boxHp = box.CurrentHP;
        replacement.DamageTakenDetailed += (_, _, attacker) => source = attacker;
        source = null;
        await AwaitLanding(point);
        Check(replacement.CurrentHealth == replacement.MaxHealth, "landing precedes delayed damage");
        await AwaitExplosion();
        Check(replacement.CurrentHealth == replacement.MaxHealth - 60 && source == guard &&
            original.CurrentHealth == original.MaxHealth - 15 && outsider.CurrentHealth == outsider.MaxHealth,
            "locked blast hits a new legal enemy and excludes the other room");
        Check(guard.CurrentHealth == guard.MaxHealth && ally.CurrentHealth == ally.MaxHealth &&
            player.CurrentHealth == ownerHp && box.CurrentHP == boxHp, "projection, owner, ally and furniture protected");

        profile.SetTarget(original);
        point = Throw(guard, original).TargetPosition;
        await AwaitLanding(point);
        profile.Cancel();
        profile.SetTarget(original);
        await Frames(110);
        Check(_shots[0].Context!.IsCancelled && _shots.Count == 2 && !IsInstanceValid(_shots[1].Node) &&
            original.CurrentHealth == original.MaxHealth - 15 && !grenade.CanStart() && guard.CombatTarget == null &&
            ally.CombatTarget == original, "cancelled EmojiBoom cannot explode on exit or change the other deployment");

        // 同场原版依旧走资源配置。将出手者、玩家、另一敌人和同一件家具放进实际散布范围。
        replacement.GlobalPosition = new(-2400, 0);
        point = Throw(original, player).TargetPosition;
        original.GlobalPosition = point + new Vector2(-145, 0);
        outsider.GlobalPosition = new(2400, 0);
        var bystander = Spawn(room, "Bystander", point + new Vector2(155, 0));
        player.GlobalPosition = point;
        box.GlobalPosition = point + new Vector2(0, 100);
        DamageSource? kind = null;
        bystander.DamageTakenDetailed += (_, damageSource, attacker) => (kind, source) = (damageSource, attacker);
        await AwaitLanding(point);
        await AwaitExplosion();
        Check(original.CurrentHealth == original.MaxHealth - 75 && bystander.CurrentHealth == bystander.MaxHealth - 60 &&
            source == original && kind == DamageSource.DirectAttack, "original blast damages self and another enemy as a direct attack");
        Check(player.CurrentHealth < ownerHp && box.CurrentHP < boxHp, "original blast still damages player and furniture");
        await CheckOriginal(room, original, player, ally, replacement);
        await CheckLifetimeAndController(room, player, original, ally);
        await CheckReleasedAttack(room, player);
        await CheckContributions(room, player);
    }

    private async Task CheckContributions(Node2D room, SamplePlayer player)
    {
        var target = Spawn(room, "SharedTarget", new(-1650, 650));
        target.RestoreHealth(1000, 1000);
        target.StateMachine.ProcessMode = ProcessModeEnum.Inherit;
        var ally = Spawn(room, "Temporary", new(-2150, 650),
            new AttackProfile(player, target, TargetableFactions.Enemy));
        var id = ally.GetInstanceId();
        var parts = new List<GameActor.DamagePart>();
        target.ContributionResolved += parts.Add;
        var hpEvents = new List<int>();
        target.DamageTaken += hpEvents.Add;
        target.TakeDamage(1, player.GlobalPosition, player);
        target.TakeDamage(15, ally.GlobalPosition, ally);
        target.TakeDamage(30, player.GlobalPosition, player, DamageSource.AreaEffect);
        await Frames(15);
        Check(parts.Count == 3 && parts[1].Attacker == ally && parts[1].Amount == 15 &&
            parts[1].Source == DamageSource.DirectAttack && parts[2].Attacker == player &&
            parts[2].Amount == 30 && parts[2].Source == DamageSource.AreaEffect &&
            hpEvents.SequenceEqual(new[] { 1, 45 }), "mixed contributions preserve source and one merged health event");

        target.TakeDamage(1, player.GlobalPosition, player);
        target.TakeDamage(35, ally.GlobalPosition, ally);
        ally.CombatProfile!.Cancel();
        ally.QueueFree();
        await Frames(2);
        target.TakeDamage(970, player.GlobalPosition, player);
        Check(!IsInstanceValid(ally) && parts.Count == 6 && parts[4].Attacker == null &&
            parts[4].PlayerCredit && parts[4].AttackerId == id && parts[4].Amount == 35 &&
            target.CurrentHealth == 0 && target.IsDeadOrDying, "recall cannot interrupt a lethal pending settlement");
        await Frames(230);
        Check(!IsInstanceValid(target), "ordinary death removes the victim after the original death animation");

        var elite = Spawn(room, "Elite", new(-1650, 650));
        elite.GrantsCompanionStar = true;
        var killer = Spawn(room, "Partner", new(-2150, 650),
            new AttackProfile(player, elite, TargetableFactions.Enemy));
        int contributions = 0;
        elite.ContributionResolved += part => { if (part.Attacker == killer && part.PlayerCredit) contributions++; };
        elite.TakeDamage(elite.CurrentHealth, killer.GlobalPosition, killer);
        elite.TakeDamage(1, killer.GlobalPosition, killer);
        Check(elite.DefeatedByPlayer && elite.IsDeadOrDying && contributions == 1,
            "elite kill credits the player once with the deployed attacker as source");
    }

    private async Task CheckOriginal(Node2D room, SampleEnemy original, SamplePlayer player, SampleEnemy ally, SampleEnemy other)
    {
        original.GlobalPosition = new(-1230, -1100);
        original.FlipFacing(true);
        player.GlobalPosition = new(-150, -1000);
        ally.GlobalPosition = new(-780, -1050);
        other.GlobalPosition = new(-450, -1028);
        int hp = player.CurrentHealth, otherHp = other.CurrentHealth, selfHp = original.CurrentHealth;
        GameActor? source = null;
        player.DamageTakenDetailed += (_, _, attacker) => source = attacker;
        await Frames(6);
        var shot = Fire<EnemyBullet>(original, Template<EnemySimpleMeleeAttack>(original));
        Check(_shots[0].Context!.ResolveTarget() == player && ally.CombatTarget == original, "original gun keeps its own target");
        await Frames(40);
        Check(!IsInstanceValid(shot) && player.CurrentHealth == hp - 15 && source == original &&
            ally.CurrentHealth == ally.MaxHealth && other.CurrentHealth == otherHp, "original shot passes ally and enemy and hits player");

        var point = Throw(original, player).TargetPosition;
        original.GlobalPosition = point + new Vector2(-145, 0);
        other.GlobalPosition = new(-2400, 0);
        player.GlobalPosition = new(1300, -2100);
        var witness = Spawn(room, "Witness", point);
        await AwaitLanding(point);
        // 只覆盖本次投弹，保留原版资源以及已通过的默认自伤对照。
        var bomb = (EmojiBoomEffect)_shots[1].Node;
        bomb.BoomDmgOverrides = bomb.BoomDmgOverrides.Duplicate();
        bomb.BoomDmgOverrides[nameof(BoomDmgEffect.AllowSelfDamage)] = false;
        await AwaitExplosion();
        Check(original.CurrentHealth == selfHp && witness.CurrentHealth == witness.MaxHealth - 60,
            "self-damage disabled on this bomb still allows another victim");
    }

    private async Task CheckLifetimeAndController(Node2D room, SamplePlayer player, SampleEnemy target, SampleEnemy ally)
    {
        int hp = target.CurrentHealth;
        var profile = new AttackProfile(player, target, TargetableFactions.Enemy);
        var caster = Spawn(room, "Temporary", new(-1600, -1100), profile);
        var flight = Throw(caster, target);
        await Frames(8);
        Check(IsInstanceValid(flight) && flight.GlobalPosition.DistanceTo(flight.LaunchPosition) > 1, "throw is airborne");
        caster.QueueFree();
        await Frames(95);
        Check(profile.IsCancelled && !IsInstanceValid(flight) && _shots.Count == 1 && target.CurrentHealth == hp,
            "unloading the caster removes its in-flight throw without landing");

        // Ready 信号晚于 BoomDmg._Ready 排入的延迟调用注册，早于 Execute 真正结算。
        void CancelOnReady(Node node)
        {
            if (node is BoomDmgEffect boom && boom.Attacker == ally) boom.Ready += ally.CombatProfile!.Cancel;
        }
        await AwaitLanding(Throw(ally, target).TargetPosition);
        GetTree().NodeAdded += CancelOnReady;
        try { await AwaitExplosion(); }
        finally { GetTree().NodeAdded -= CancelOnReady; }
        Check(ally.CombatProfile!.IsCancelled && !IsInstanceValid(_shots[2].Node) && target.CurrentHealth == hp,
            "cancelling after BoomDmg is ready blocks deferred damage");

        // 保留随机权重、移动和完整状态机。玩家位于枪口上方，指定目标位于枪口下方。
        _shots.Clear();
        target.GlobalPosition = new(1280, -1000);
        var auto = Spawn(room, "Autonomous", new(200, -1100),
            new AttackProfile(player, target, TargetableFactions.Enemy), automatic: true);
        for (int i = 0; i < 300 && _shots.Count == 0; i++) await Frames(1);
        Check(_shots.Count == 1 && _shots[0].Attacker == auto && _shots[0].Context is { IsRestricted: true } c &&
            c.Beneficiary == player && c.ResolveTarget() == target, "autonomous controller selects and releases at the assigned enemy");
        var released = (Node2D)_shots[0].Node;
        float y = released.GlobalPosition.Y;
        await Frames(3);
        Check(released is EnemyBullet && released.GlobalPosition.Y > y + 4 ||
            released is EnemyThrowProjectile arc && arc.TargetPosition.DistanceTo(target.GlobalPosition) <= arc.ScatterRadius + .01f,
            "autonomous projectile aims at the enemy independently of the randomly chosen attack");
        auto.QueueFree();
        await Frames(3);
    }

    private async Task CheckReleasedAttack(Node2D room, SamplePlayer player)
    {
        player.GlobalPosition = new(1700, 1500);
        var shooter = Spawn(room, "Retiring", new(680, 1400));
        shooter.OutgoingDamageMultiplier = 1.5f;
        await Frames(5);
        var point = Throw(shooter, player).TargetPosition;
        player.GlobalPosition = new(-1800, -1500);
        shooter.QueueFree();
        var witness = Spawn(room, "AfterRelease", point);
        await AwaitLanding(point);
        await AwaitExplosion();
        Check(!IsInstanceValid(shooter) && witness.CurrentHealth == witness.MaxHealth - 90,
            "a normal throw outlives its shooter and retains the outgoing multiplier once");

        var first = Spawn(room, "FirstAim", new(1200, 985));
        var next = Spawn(room, "NextAim", new(1200, 1120));
        var order = new AttackProfile(player, first, TargetableFactions.Enemy);
        var guard = Spawn(room, "SwitchAim", new(120, 1000), order);
        await Frames(4);
        var shot = Fire<EnemyBullet>(guard, Template<EnemySimpleMeleeAttack>(guard));
        float y = shot.GlobalPosition.Y;
        order.SetTarget(next);
        await Frames(3);
        Check(shot.AttackContext!.ResolveTarget() == next && shot.GlobalPosition.Y > y + 4
            && shot.TargetableFactions == TargetableFactions.Enemy, "tracking switches target without changing allegiance");
        order.Cancel();
        await Frames(25);
        Check(!IsInstanceValid(shot) && first.CurrentHealth == first.MaxHealth && next.CurrentHealth == next.MaxHealth,
            "cancelled bullet cannot hit its old or new target");
    }
}
