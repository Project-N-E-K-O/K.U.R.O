using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Actors.Enemies.States;
using Kuros.Actors.Heroes;
using Kuros.Actors.Heroes.States;
using Kuros.Core.Events;
using Kuros.Systems.Inventory;

public partial class ActionBoundaryProbe : Node2D
{
    public override async void _Ready()
    {
        try
        {
            await Frames(2);
            foreach (var timing in new[] { "normal", "active", "recovery", "melee", "frozen" })
                await CheckGuard(timing);
            await CheckDash(back: false, moving: true);
            await CheckDash(back: true, moving: true);
            await CheckDash(back: true, moving: false);
            await CheckDash(back: false, moving: true, cooldown: true);
            await CheckMovement();
            GD.Print("PROBE PASS");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.Print($"PROBE FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static MainCharacter Hero(Node room)
    {
        var hero = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<MainCharacter>();
        room.AddChild(hero);
        var bar = new InventoryContainer { Name = "ProbeBar", SlotCount = 3 };
        room.AddChild(bar);
        hero.InventoryComponent!.SetQuickBar(bar);
        hero.ConnectQuickBarSignals();
        hero.TrySwitchQuickBarSlot(0);
        hero.FlipFacing(true);
        return hero;
    }

    private async Task CheckGuard(string timing)
    {
        var room = new Node2D { Position = new(310, 150) };
        AddChild(room);
        var player = Hero(room);
        var guard = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard2.tscn").Instantiate<EnemyNormalGuard2>();
        guard.Name = "Guard_" + timing;
        guard.Position = player.Position - Vector2.Right * 180;
        var move = guard.FindChildren("*", "", true, false).OfType<EnemyMoveAttack>().Single();
        // 保留控制器的真实取消链，仅固定选招与阶段推进时间。
        foreach (var child in move.GetParent().GetChildren().OfType<EnemyAttackTemplate>())
            child.SetMeta("attack_weight", child == move ? 100f : 0f);
        move.EnableInterruptSlowMo = false;
        room.AddChild(guard);
        var frozen = guard.StateMachine.GetChildren().OfType<EnemyFrozenState>().Single();
        var stars = frozen.StunEffect!;
        for (int i = 0; i < 110 && !move.IsRunning; i++) await Frames(1);
        Check(move.IsRunning, timing + " did not start");
        move.Tick(move.WarmupDuration + .001);
        if (timing != "active") move.Tick(move.ActiveDuration + .001);
        if (timing is "normal" or "frozen") move.Tick(move.RecoveryDuration + .001);
        if (timing is "recovery" or "melee") move.Tick(move.RecoveryDuration - .005);
        if (timing != "normal")
        {
            guard.TakeDamage(20, player.GlobalPosition, player,
                timing == "melee" ? DamageSource.DirectAttack : DamageSource.ThrowImpact);
            Check(guard.StateMachine.CurrentState is EnemyHitState && !stars.Visible, timing + " leaked into Hit");
        }
        player.GlobalPosition += Vector2.Right * 10000;
        await Frames(35);
        Check((guard.StateMachine.CurrentState == frozen) == (timing != "melee")
            && stars.Visible == (timing != "melee"), timing + " unexpected stun");
        await Frames(220);
        Check(guard.StateMachine.CurrentState != frozen && !stars.Visible && !stars.IsPhysicsProcessing(), timing + " stuck");
        GD.Print($"PROBE Guard {timing} OK");
        room.QueueFree();
        await Frames(4);
    }

    private async Task CheckDash(bool back, bool moving, bool cooldown = false)
    {
        var room = new Node2D();
        AddChild(room);
        var player = Hero(room);
        var dash = player.StateMachine.GetChildren().OfType<PlayerDashState>().Single();
        var item = GD.Load<PackedScene>("res://scenes/weapons/Weapon_Throw_metalSpike.tscn").Instantiate<Node2D>();
        item.Position = player.Position + Vector2.Right * (back ? -155 : 155);
        room.AddChild(item);
        await Frames(8);
        if (!back) Input.ActionPress("move_right");
        Check(player.StateMachine.ChangeState(dash.Name) && dash.LastDashWasBackDash == back, "dash direction");
        await Frames(2);
        Input.ActionPress("take_up");
        await Frames(2);
        Input.ActionRelease("take_up");
        await Frames(2);
        var inventory = player.InventoryComponent!;
        var stack = inventory.GetSelectedQuickBarStack();
        Check(player.StateMachine.CurrentState == dash && stack?.Item.IsThrowable == true, "pickup during burst");
        if (cooldown)
        {
            stack!.ThrowCooldownRemaining = 3;
            inventory.NotifyCombatWeaponResolutionChanged();
        }
        if (moving) Input.ActionPress("move_right");
        await Frames(42);
        var expected = cooldown ? "Walk" : moving ? "RunHolding" : "IdleHolding";
        Check(player.StateMachine.CurrentState.Name == expected, $"missing {expected}");
        Input.ActionPress("attack");
        await Frames(3);
        Input.ActionRelease("attack");
        Input.ActionRelease("move_right");
        Check(player.StateMachine.CurrentState.Name == (cooldown ? "Attack" : "Throw"), "wrong attack");
        GD.Print($"PROBE Dash back={back} {expected} OK");
        room.QueueFree();
        await Frames(4);
    }

    private async Task CheckMovement()
    {
        var room = new Node2D { Position = new(-380, 245), Scale = Vector2.One * .85f };
        AddChild(room);
        var player = Hero(room);
        var inventory = player.InventoryComponent!;
        var spike = GD.Load<Kuros.Items.ItemDefinition>("res://resources/items/Weapon_Throw_MetalSpike.tres");
        inventory.QuickBar!.TryAddItemToSlot(spike, 1, 1);
        Input.ActionPress("move_right");
        await Frames(6);
        Check(player.StateMachine.CurrentState is PlayerWalkState, "unselected throwable blocked walking");
        player.TrySwitchQuickBarSlot(1);
        await Frames(3);
        Check(player.StateMachine.CurrentState is PlayerRunHoldingState, "switch while walking");
        var stack = inventory.GetSelectedQuickBarStack()!;
        stack.ThrowCooldownRemaining = 2;
        inventory.NotifyCombatWeaponResolutionChanged();
        Input.ActionPress("run");
        await Frames(30);
        Check(player.StateMachine.CurrentState is PlayerRunState, "cooldown blocked running");
        stack.ThrowCooldownRemaining = .02f;
        await Frames(5);
        Check(player.StateMachine.CurrentState is PlayerRunHoldingState, "cooldown ended while running");
        Input.ActionRelease("move_right");
        Input.ActionRelease("run");
        room.QueueFree();
        await Frames(4);
        GD.Print("PROBE Movement OK");
    }
}
