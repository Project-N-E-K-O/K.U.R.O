using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Fx;

public partial class TempGeishaDodgeProbe : Node
{
    private bool HasDebugDraw()
    {
        foreach (var child in GetChildren())
            if (child is BlinkStrikeCorridorDebug) return true;
        return false;
    }

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        AddChild(player);
        player.GlobalPosition = new Vector2(800, 0);
        player.SetPhysicsProcess(false);
        player.SetProcess(false);
        player.FlipFacing(true);
        player.ForceUpdateTransform();
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var geisha = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_E1_geishaB.tscn").Instantiate<EnemyE1GeishaBase>();
        geisha.GetNode("StateMachine/Attack/AttackController/Attack").SetMeta("attack_weight", 0f);
        geisha.GetNode("StateMachine/Attack/AttackController/Skill2").SetMeta("attack_weight", 0f);
        var skill3 = geisha.GetNode<EnemyE1GeishaBlinkStrikeAttack>("StateMachine/Attack/AttackController/Skill3");
        skill3.SetMeta("attack_weight", 1f);
        AddChild(geisha);
        geisha.GlobalPosition = Vector2.Zero;
        geisha.EnterSpiderForm();
        geisha.Speed = 0;
        geisha.StateMachine.SetPhysicsProcess(false);
        geisha.GetNode<EnemyAttackController>("StateMachine/Attack/AttackController").SetPhysicsProcess(false);
        for (int i = 0; i < 3; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        GD.Print($"PROBE config lead={skill3.SnapshotLeadSeconds} warmup={skill3.WarmupDuration} half={skill3.CorridorHalfWidth} debug={skill3.DrawCorridorDebug}");
        int hp0 = player.CurrentHealth;
        bool started = skill3.TryStart();

        bool moved = false;
        for (int i = 0; i < 200 && skill3.CurrentPhase != EnemyAttackTemplate.AttackPhase.Active; i++)
        {
            skill3.Tick(1f / 60f);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

            if (!moved && i >= 48)
            {
                moved = true;
                player.GlobalPosition = new Vector2(800, 600);
                player.ForceUpdateTransform();
            }
        }

        Vector2 pos = geisha.GlobalPosition;
        bool debug = HasDebugDraw();
        skill3.TriggerAnimationHit();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        GD.Print($"PROBE dodge started={started} phase={skill3.CurrentPhase} moved={moved} blinkPos={pos} player={player.GlobalPosition} hpBefore={hp0} hpAfter={player.CurrentHealth} debugDraw={debug}");

        skill3.Cancel(true);
        geisha.QueueFree();
        player.QueueFree();
        GetTree().Quit();
    }
}
