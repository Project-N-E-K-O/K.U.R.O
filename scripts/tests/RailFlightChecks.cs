using Godot;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Core.Events;
using System.Linq;
using System.Threading.Tasks;

public partial class PitChallengeProbe
{
    private async Task CheckRailFlight()
    {
        var target = Trial.Room.FindChildren("*", "", true, false).OfType<SampleEnemy>().Single();
        var chest = Trial.Chest;
        var ally = Trial.Companion;
        var commands = ally.GetChildren().OfType<P2CommandController>().Single();
        Player.Position = new(380, chest.Position.Y);
        ally.Position = Player.Position + Vector2.Left * 260;
        await Frames(6);

        // 从玩家指挥轮盘主动起飞，过隔断后再次轻按同一动作落地。
        var cursor = commands.VirtualCursor;
        try
        {
            commands.VirtualCursor = GetViewport().GetVisibleRect().GetCenter();
            Input.ActionPress(commands.ActionName);
            await Frames(32);
            Check(commands.Menu.Visible && commands.Skill.IsVisibleInTree()
                && commands.Skills?.GetSlot(0)?.Handler is P2FlightSkillHandler,
                "rail preview equips flight on the command wheel");
            commands.VirtualCursor = commands.Skill.GetGlobalRect().GetCenter();
            await Frames(3);
            Input.ActionRelease(commands.ActionName);
            await Until(() => Player.InCompanionFlight);
            Input.ActionPress("move_right");
            await Until(() => Player.Position.X >= 1380);
            Check(Player.InCompanionFlight && ally.InCarryPose && !chest.IsUnlocked,
                "Yui carries the player over the closed divider without unlocking the chest");
            Save("rail-flight");
            await Until(() => Player.GlobalPosition.X >= target.GlobalPosition.X - 175);
            Input.ActionRelease("move_right");
            await Tap(commands.ActionName);
            await Until(() => !Player.InCompanionFlight && ally.Flight == null);
        }
        finally
        {
            Input.ActionRelease("move_right");
            Input.ActionRelease(commands.ActionName);
            commands.VirtualCursor = cursor;
        }
        Check(Player.Position.X > 1480 && Player.GlobalPosition.X < target.GlobalPosition.X
            && !target.IsDeadOrDying && !chest.IsUnlocked, "landing east of the divider still requires a kill");

        // 让轨道将目标送到拳头前，核实实际致死伤害来自玩家普攻。
        bool meleeKill = false;
        void Track(GameActor attacker, GameActor victim, int damage, DamageSource source)
        {
            if (attacker == Player && victim == target && damage > 0 && source == DamageSource.DirectAttack
                && victim.IsDeadOrDying) meleeKill = true;
        }
        DamageEventBus.SubscribeWithSource(Track);
        try
        {
            await Until(() => Mathf.Abs(target.GlobalPosition.Y - Player.GlobalPosition.Y) < 110, 540);
            Input.ActionPress("attack");
            await Until(() => chest.IsUnlocked, 1500);
        }
        finally
        {
            Input.ActionRelease("attack");
            DamageEventBus.UnsubscribeWithSource(Track);
        }
        Check(meleeKill && !chest.IsOpened && !chest.CanInteract(Player),
            "player melee kills the moving enemy and leaves the distant reward unopened");
        await Run("move_left", () => chest.CanInteract(Player), 300);
        Check(!Player.InCompanionFlight && Player.Position.X < 1300, "walk back through the opened divider");
        await Open();
    }
}
