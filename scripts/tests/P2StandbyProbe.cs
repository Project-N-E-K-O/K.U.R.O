using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Companions;
using Kuros.Scenes;

public partial class P2TaskProbe
{
    private async Task CheckStandbySupport(Node2D world, SamplePlayer player, P2CompanionController partner,
        P2CommandController commands)
    {
        var tasks = partner.Tasks!;
        var cursor = commands.VirtualCursor;
        var origin = player.GlobalPosition;
        var initialHealth = player.CurrentHealth;
        var room = new RoomScope2D { Bounds = new Rect2(-1200, -800, 2400, 1600) };
        world.AddChild(room);
        room.GlobalPosition = origin;
        async Task Tap(Vector2 destination)
        {
            commands.VirtualCursor = partner.GetCanvasTransform() * destination;
            Input.ActionPress(commands.ActionName);
            await Frames(2);
            Input.ActionRelease(commands.ActionName);
            await Frames(2);
        }

        var point = origin + Vector2.Right * 680;
        await Tap(point);
        long order = tasks.TaskId;
        await Until(() => tasks.Stage == P2TaskStage.Holding);
        var at = partner.GlobalPosition;
        bool Stationary() => tasks.HasPlayerOrder && tasks.TaskId == order && tasks.Stage == P2TaskStage.Holding
            && tasks.OrderPosition.IsEqualApprox(point) && partner.GlobalPosition.IsEqualApprox(at);
        Check(Stationary() && tasks.Kind == P2TaskKind.HoldPosition && at.DistanceTo(point) <= partner.ArriveDistance,
            "tap sends Yui to the selected standby point");

        var enemy = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn").Instantiate<SampleEnemy>();
        enemy.Position = world.ToLocal(at + Vector2.Right * 260);
        world.AddChild(enemy);
        enemy.SetPhysicsProcess(false);
        foreach (var movement in enemy.GetChildren().OfType<EnemyChaseMovement>()) movement.ProcessMode = ProcessModeEnum.Disabled;
        enemy.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
        var original = tasks.Skills!;
        var skills = original.SupportSkills;
        var heal = skills.Single(s => s.Handler is P2HealSkillHandler);
        var shield = skills.Single(s => s.Handler is P2ShieldSkillHandler);
        async Task CheckNearbySupport(P2SupportSkillDefinition source, float radius)
        {
            // 分开装配，用不同的近身半径验证待命时不会拿默认距离或敌人警戒范围代替施法范围。
            var skill = source.CreateSkill("");
            skill.CooldownSeconds = 5;
            var handler = (P2PlayerSupportHandler)skill.Handler!;
            handler.SupportRadius = radius;
            handler.ActionImpact = .25f;
            if (handler is P2ShieldSkillHandler guarding)
            {
                skill.CastRange = 600;
                guarding.AutoDangerRadius = 400;
            }
            player.RestoreHealth(1);
            player.GlobalPosition = at + Vector2.Down * 260;
            var defense = new P2SupportExecutor { EquippedSkills = new() { skill }, AutoCheckSeconds = .05f };
            partner.AddChild(defense);
            await Frames(10);
            Check(Stationary() && partner.Treatment == null && defense.TotalDecisionApplied == 0
                && defense.GetSupportSkillCooldownRemainingSeconds() == 0,
                $"{skill.SkillId} waits outside its standby radius without claiming the action or spending cooldown");
            if (handler is P2ShieldSkillHandler)
            {
                player.GlobalPosition = at + Vector2.Left * (radius - 10);
                await Frames(10);
                Check(Stationary() && partner.Treatment == null && defense.TotalDecisionApplied == 0,
                    "standby shield still requires a threat near the player");
            }
            player.GlobalPosition = at + Vector2.Down * (radius - 10);
            await Until(() => !Stationary() || partner.Treatment?.Acting == true);
            Check(Stationary() && partner.Treatment?.Settings == defense.GetSlot(0)?.Handler
                && defense.TotalDecisionApplied == 0 && defense.GetSupportSkillCooldownRemainingSeconds() == 0,
                $"{skill.SkillId} winds up in place when the player approaches");
            // 仍在同一房间，离开原地半径和护盾响应距离，已起手的动作应只结算一次。
            player.GlobalPosition = at + Vector2.Left * 750;
            await Until(() => !Stationary() || partner.Treatment == null);
            Check(Stationary() && defense.TotalDecisionApplied == 1 && defense.GetSupportSkillCooldownRemainingSeconds() > 0
                && (handler is P2ShieldSkillHandler ? defense.GetActiveShieldPoints() > 0 : player.CurrentHealth > 1),
                $"{skill.SkillId} completes without following the player out of range");
            defense.Free();
            await Until(() => !PlayingOnPartner(partner, "action"));
        }
        await CheckNearbySupport(heal, 120);
        await CheckNearbySupport(shield, 210);

        var field = heal.CreateSkill(heal.Branches.Single(b => b.OverrideHandler is P2HealingFieldHandler).Id);
        var area = (P2HealingFieldHandler)field.Handler!;
        area.Radius = 300;
        area.DepthRatio = .5f;
        area.ArrivalDistance = 60;
        var outside = at + Vector2.Down * 200;
        var inside = at + Vector2.Left * 200;
        player.RestoreHealth(1);
        player.GlobalPosition = outside;
        var circle = new P2SupportExecutor { EquippedSkills = new() { field } };
        tasks.Skills = circle;
        partner.AddChild(circle);
        await Frames(12);
        Check(Stationary() && !circle.HasHealingField && !circle.ShouldFollowForHealing()
            && circle.GetSupportSkillCooldownRemainingSeconds() == 0,
            "standby field waits outside its ellipse even within the horizontal radius");
        player.GlobalPosition = inside;
        await Until(() => !Stationary() || circle.HasHealingField);
        Check(Stationary() && circle.HasHealingField && circle.TotalDecisionApplied == 1,
            "standby field opens inside the ellipse beyond free follow arrival distance");
        player.GlobalPosition = outside;
        await Frames(10);
        circle._PhysicsProcess(1);
        Check(Stationary() && circle.HasHealingField && !circle.ShouldFollowForHealing() && player.CurrentHealth == 1,
            "the field stays at the standby point and skips a tick outside");
        player.GlobalPosition = inside;
        circle._PhysicsProcess(1);
        Check(Stationary() && player.CurrentHealth == 1 + area.HealPerSecond && circle.TotalDecisionApplied == 1,
            "standby field heals once on reentry without catching up");
        tasks.Skills = original;
        circle.Free();

        player.GlobalPosition = at + Vector2.Right * 30;
        var decoy = skills.Single(s => s.Handler is P2DecoySkillHandler).CreateSkill("");
        decoy.CooldownSeconds = 0;
        var settings = (P2DecoySkillHandler)decoy.Handler!;
        settings.Duration = .25f;
        settings.ActionImpact = .1f;
        var probe = new P2SupportExecutor { EquippedSkills = new() { decoy }, AutoCheckSeconds = .05f };
        partner.AddChild(probe);
        await Until(() => !Stationary() || probe.TotalDecisionApplied >= 2);
        Check(Stationary() && probe.TotalDecisionApplied == 2 && partner.IsDecoyActive && enemy.CombatTarget == partner,
            "consecutive decoys preserve the order and actual position on every frame");
        var next = at + Vector2.Down * 180;
        await Tap(next);
        Check(tasks.TaskId == order + 1 && tasks.OrderPosition.IsEqualApprox(next)
            && !partner.IsDecoyActive && !enemy.Distracted, "new tap ends the active decoy and releases enemies");
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, next), "replace standby with a strict scripted hold");
        await Until(() => tasks.Stage == P2TaskStage.Holding && !PlayingOnPartner(partner, "action"));
        await Frames(10);
        Check(partner.Treatment == null && !partner.IsDecoyActive && probe.TotalDecisionApplied == 2,
            "strict hold does not inherit standby permission");
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, next, allowStandbySupport: true), "opt in to in-place support");
        await Until(() => partner.IsDecoyActive);
        probe.Free();
        Check(!partner.IsDecoyActive && !enemy.Distracted && tasks.Active && tasks.Stage == P2TaskStage.Holding,
            "executor unload releases the decoy without cancelling standby");

        // 起手后允许玩家走远，但同一地点的新指令不能继承或结算上一次的治疗。
        player.GlobalPosition = partner.GlobalPosition;
        player.RestoreHealth(1);
        var interrupted = new P2SupportExecutor { EquippedSkills = new() { heal } };
        partner.AddChild(interrupted);
        await Until(() => partner.Treatment is { Acting: true });
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, next), "replace standby during a healing action");
        await Until(() => partner.Treatment == null && !PlayingOnPartner(partner, "action"));
        await Frames(12);
        Check(tasks.Stage == P2TaskStage.Holding && partner.Treatment == null && player.CurrentHealth == 1
            && interrupted.TotalDecisionApplied == 0 && interrupted.GetSupportSkillCooldownRemainingSeconds() == 0,
            "the new strict hold cancels the previous heal without spending cooldown");
        interrupted.Free();
        enemy.QueueFree();
        room.QueueFree();
        player.RestoreHealth(initialHealth);
        player.GlobalPosition = origin;
        commands.VirtualCursor = cursor;
        await Frames(3);
        Check(!tasks.Active, "unloading the standby room clears the order");
    }
}
