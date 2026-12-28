using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Throw;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Fx;
using Kuros.Scenes;
using Kuros.Systems;

/// <summary>用实际构筑卡和家具回归脉冲扩散、节点串联。两个房间在同一物理世界重叠。</summary>
public partial class ThrowAreaProbe : Node2D
{
    private bool _isolated;
    private int _checks;

    public override void _EnterTree()
    {
        _isolated = new[] { "APPDATA", "LOCALAPPDATA" }.All(key =>
            OS.GetEnvironment(key).Replace('\\', '/').Contains("/.godot/throw-area-check/", StringComparison.OrdinalIgnoreCase));
        if (!_isolated) return;
        foreach (var node in GetTree().Root.GetChildren())
        {
            if (node is EnemyStageWarmer enemies) enemies.EnemySceneDirs = new();
            if (node is ParticleEffectWarmer particles) particles.ScenesToWarm = new();
        }
    }

    public override async void _Ready()
    {
        try
        {
            if (!_isolated) throw new InvalidOperationException("Run via RunThrowAreaChecks.ps1");
            await Sync();
            await RunChecks();
            foreach (var node in GetChildren()) node.QueueFree();
            await Sync();
            GD.Print($"[ThrowAreaProbe] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[ThrowAreaProbe] FAIL " + error); GetTree().Quit(1); }
    }

    private async Task Sync()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        _checks++;
        GD.Print("[ThrowAreaProbe] PASS " + message);
    }

    private Node2D Room(string name, Vector2 offset)
    {
        var room = new Node2D { Name = name, Position = offset };
        AddChild(room);
        room.AddChild(new RoomScope2D { Bounds = new Rect2(-6000, -6000, 12000, 12000) });
        return room;
    }

    private static SampleEnemy Guard(Node2D room, Vector2 point, AttackProfile? profile = null)
    {
        var enemy = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard3.tscn").Instantiate<SampleEnemy>();
        enemy.Position = room.ToLocal(point);
        enemy.MaxHealth = 1000;
        if (profile != null) enemy.ConfigureCombat(profile);
        foreach (var ai in enemy.FindChildren("*", "", true, false).OfType<EnemyAttackController>())
            ai.PlayerDetectionAreaPath = new NodePath();
        room.AddChild(enemy);
        enemy.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
        foreach (var movement in enemy.GetChildren().OfType<EnemyChaseMovement>())
            movement.ProcessMode = ProcessModeEnum.Disabled;
        enemy.DamageMergeWindow = 0;
        enemy.IgnoreHitStateOnDamage = true;
        enemy.CollisionMask = 0;
        return enemy;
    }

    private static int Loss(GameActor target) => target.MaxHealth - target.CurrentHealth;

    private async Task RunChecks()
    {
        var home = Room("Home", Vector2.Zero);
        var other = Room("Other", new Vector2(145, -80));
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        player.Position = new Vector2(-4000, -4000);
        home.AddChild(player);
        player.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
        var controller = player.EffectController;
        controller.SetProcess(false); // 精确推进真实卡牌的 Tick，避免测试结果受帧率影响。
        var core = GD.Load<PackedScene>("res://scenes/builds/ThrowCore.tscn").Instantiate<ThrowCoreEffect>();
        player.ApplyEffect(core);
        T Card<T>(string id) where T : ActorEffect
        {
            var card = GD.Load<BuildEffectDefinition>($"res://resources/builds/BuildThrow_A_{id}.tres");
            var effect = (T)card.EffectEntries.Single().InstantiateEffect()!;
            player.ApplyEffect(effect);
            return effect;
        }

        var origin = core.SpawnPieceAt(Vector2.Zero)!;
        var local = Guard(home, Vector2.Zero);
        var foreign = Guard(other, Vector2.Zero);
        var ally = Guard(home, Vector2.Zero, new AttackProfile(player, local, TargetableFactions.Enemy));
        var edge = Guard(home, new Vector2(370, 0));
        var immune = Guard(home, new Vector2(-200, 0));
        immune.ActiveImmunities |= ImmunityFlags.NonThrowableDamage;
        var pulse = Card<ThrowPulseBurstEffect>("002");
        await Sync();
        pulse.Tick(pulse.PulseInterval); // 消除首波的随机相位，后续逐段检查扩散前沿。
        Check(Loss(local) == 10 && Loss(edge) == 10, "one hit per target on the first pulse");
        Check(Loss(foreign) == 0 && Loss(ally) == 0 && Loss(immune) == 0, "pulse respects room, ally and immunity");
        immune.ActiveImmunities &= ~ImmunityFlags.NonThrowableDamage;
        pulse.Tick(.95);
        pulse.Tick(.06);
        Check(Loss(local) == 20 && Loss(edge) == 10, "second pulse reaches the center before the edge");
        origin.QueueFree();
        await Sync();
        pulse.Tick(.20);
        pulse.Tick(.22);
        Check(!IsInstanceValid(origin) && Loss(local) == 20 && Loss(edge) == 20 && Loss(immune) == 10,
            "released pulse finishes once after its source is gone");

        // 在另一房间直接放置同款家具，避免改挂已有家具破坏其独立的地形探测生命周期。
        var endpoint = new Vector2(390, 2000);
        var remote = core.FurnitureScene!.Instantiate<Node2D>();
        remote.Position = other.ToLocal(endpoint);
        remote.AddToGroup(ThrowCoreEffect.ThrowCoreFurnitureGroup);
        other.AddChild(remote);
        var atRemote = Guard(other, endpoint);
        var doomed = core.SpawnPieceAt(endpoint)!;
        var atHome = Guard(home, endpoint);
        await Sync();
        doomed.QueueFree();
        pulse.Tick(pulse.PulseInterval);
        Check(Loss(atHome) == 0 && Loss(atRemote) == 0, "foreign and queued pieces cannot emit pulses");
        controller.RemoveEffect(pulse);

        core.SpawnPieceAt(new Vector2(-390, 2000));
        var line = Guard(home, new Vector2(0, 2000));
        var otherLine = Guard(other, line.GlobalPosition);
        var noSlow = Guard(home, new Vector2(-175, 2000));
        var noDamage = Guard(home, new Vector2(175, 2000));
        noSlow.ActiveImmunities |= ImmunityFlags.SpeedSlow;
        noDamage.ActiveImmunities |= ImmunityFlags.NonThrowableDamage;
        line.CombatHitArea!.CollisionLayer |= 2u; // 本体与受击区同时穿线。
        float speed = line.Speed;
        var link = Card<ThrowLinkObstacleEffect>("003");
        void Scan(int count = 1)
        {
            for (int i = 0; i < count; i++) link.Tick(link.ScanInterval);
        }
        await Sync();
        Scan();
        Check(Loss(line) == 0 && line.Speed == speed, "endpoints in separate rooms never link");
        var right = core.SpawnPieceAt(endpoint)!;
        await Sync();
        Scan();
        Check(Loss(line) == 10 && line.Speed == speed * .5f, "body and hit area count once per link");
        Check(Loss(otherLine) == 0 && otherLine.Speed == speed, "link excludes foreign targets");
        Check(Loss(noSlow) == 10 && noSlow.Speed == speed && Loss(noDamage) == 0 && noDamage.Speed == speed * .5f,
            "damage and slow immunities are independent");
        right.RemoveFromGroup(ThrowCoreEffect.ThrowCoreFurnitureGroup);
        Scan(65);
        Check(line.Speed == speed, "slow expires after disconnection");
        right.AddToGroup(ThrowCoreEffect.ThrowCoreFurnitureGroup);
        Scan();
        Check(Loss(line) == 20 && line.Speed == speed * .5f, "same endpoints immediately hit on reconnection");
        line.QueueFree();
        await Sync();
        Scan(22);
        Check(!IsInstanceValid(line) && Loss(noSlow) == 30, "scans continue after a linked target is freed");
        controller.RemoveEffect(link);
        Check(noDamage.Speed == speed, "removing the card releases its slow");
        controller.RemoveEffect(core);
    }
}
