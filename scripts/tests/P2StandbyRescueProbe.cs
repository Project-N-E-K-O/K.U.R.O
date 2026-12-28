using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Companions;
using Kuros.Managers;

public partial class P2TaskProbe
{
    private async Task CheckStandbyRescue()
    {
        var saves = SaveManager.Instance!;
        var previous = saves.CurrentGameData;
        var root = new Node2D { Name = "StandbyRescue", Position = new(4200, -1500) };
        AddChild(root);
        try
        {
            saves.SetCurrentGameData(new GameSaveData());
            saves.BeginRun();
            var hero = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
            hero.Name = "Patient";
            root.AddChild(hero);
            var ally = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn").Instantiate<P2CompanionController>();
            ally.PlayerPath = new NodePath("../Patient");
            ally.EnableFreeRoam = false;
            ally.GetNode<P2DialogueController>("AI_Dialogue").EnableHints = false;
            root.AddChild(ally);
            var tasks = ally.Tasks!;
            var support = tasks.Skills!;
            var heal = support.SupportSkills.Single(s => s.Handler is P2HealSkillHandler);
            var flight = support.SupportSkills.Single(s => s.Handler is P2FlightSkillHandler);
            var revive = heal.CreateSkill(heal.Branches.Single(b => b.OverrideHandler is P2ReviveSkillHandler).Id);
            var rescue = flight.CreateSkill(flight.Branches.Single(b => b.OverrideHandler is P2FlightSkillHandler { RescueOnFall: true }).Id);
            // 只缩短夹具副本的飞行周期，仍由正常的起飞、降落、分离流程结束救援。
            rescue.CooldownSeconds = 0;
            ((P2FlightSkillHandler)rescue.Handler!).Duration = .5f;
            support.Progression = new() { Skills = new() { revive, rescue } };
            support.AllowLoadoutChanges = true;
            Check(support.EquipSlot(0, revive.SkillId) && support.EquipSlot(1, rescue.SkillId),
                "equip isolated standby revival and automatic flight rescue");
            await Frames(3);

            var point = hero.GlobalPosition + new Vector2(850, 160);
            bool Holding() => tasks.CanSupportInPlace && tasks.OrderPosition.IsEqualApprox(point);
            bool Away(long order) => tasks.TaskId == order && tasks.IsRescuing && !tasks.CanSupportInPlace
                && tasks.OrderPosition.IsEqualApprox(point) && ally.GlobalPosition.DistanceTo(point) > ally.ArriveDistance;
            async Task ReturnToPost(long order, string reason)
            {
                await Until(() => tasks.Stage == P2TaskStage.Returning);
                Check(tasks.Active && tasks.TaskId == order && !hero.IsDowned && !hero.InCompanionFlight
                    && ally.Flight == null && ally.Treatment == null, reason + " releases the player before returning");
                await Until(Holding);
                Check(tasks.TaskId == order && tasks.HasPlayerOrder && ally.GlobalPosition.DistanceTo(point) <= ally.ArriveDistance,
                    reason + " resumes the same standby order at its original point");
            }

            Check(tasks.TryCommand(P2TaskKind.HoldPosition, point, allowStandbySupport: true), "order standby before rescue");
            await Until(Holding);
            long original = tasks.TaskId;
            ally.Stun(ally.StunDuration);
            Check(hero.TakeDamage(10000, bypassMergeWindow: true) && hero.IsDowned && tasks.IsRescuing,
                "lethal damage temporarily suspends standby for revival even during stun");
            await Until(() => ally.Treatment is { Acting: true });
            Check(Away(original) && hero.IsDowned, "revival leaves the post while retaining its task ID");
            await ReturnToPost(original, "revival");
            Check(hero.CurrentHealth > 0 && support.TotalHealFromSkills > 0 && saves.ActiveRun!.UsedRevivals.Count == 1,
                "companion completes the reserved revival exactly once");

            Check(hero.RequestFlightRescue?.Invoke() == true && hero.InCompanionFlight && Away(original),
                "automatic fall rescue leaves the post with the standby order intact");
            await ReturnToPost(original, "automatic fall rescue");

            var manual = support.ManualChoices(hero.GlobalPosition).Single(c => c.Skill.Handler is P2FlightSkillHandler);
            Check(support.TryManual(manual) && !tasks.Active && ally.Flight != null,
                "manual flight cancels standby instead of temporarily suspending it");
            await Until(() => hero.InCompanionFlight);
            await Until(() => ally.Flight == null);
            Check(!tasks.Active && !hero.InCompanionFlight, "manual landing does not restore the old post");

            Check(tasks.TryCommand(P2TaskKind.HoldPosition, point, allowStandbySupport: true), "stand by for rescue replacement");
            await Until(Holding);
            long replaced = tasks.TaskId;
            var other = hero.GlobalPosition + Vector2.Left * 600;
            Check(hero.RequestFlightRescue?.Invoke() == true && Away(replaced)
                && tasks.TryCommand(P2TaskKind.HoldPosition, other, allowStandbySupport: true),
                "a new player order supersedes standby during automatic rescue");
            await Until(() => ally.Flight == null && tasks.CanSupportInPlace);
            Check(tasks.TaskId != replaced && tasks.OrderPosition.IsEqualApprox(other) && !hero.InCompanionFlight
                && ally.GlobalPosition.DistanceTo(other) <= ally.ArriveDistance, "only the new post survives rescue cleanup");
        }
        finally
        {
            root.Free();
            saves.SetCurrentGameData(previous);
            await Frames(2);
        }
    }
}
