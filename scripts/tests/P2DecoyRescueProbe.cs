using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Companions;
using Kuros.Managers;

public partial class P2TaskProbe
{
    private async Task CheckDecoyRescue()
    {
        var saves = SaveManager.Instance!;
        var previous = saves.CurrentGameData;
        var playerScene = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn");
        var allyScene = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn");
        var enemyScene = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_Normal_guard1.tscn");
        foreach (var (branch, action) in new[] {
            ("flash", "flight"), ("explode", "flight"), ("explode", "fall"), ("flash", "revival")
        })
        {
            var root = new Node2D { Name = "DecoyRescue", Position = new(4200, -1500) };
            AddChild(root);
            try
            {
                saves.SetCurrentGameData(new GameSaveData());
                saves.BeginRun();
                var hero = playerScene.Instantiate<SamplePlayer>();
                hero.Name = "Patient";
                root.AddChild(hero);
                var ally = allyScene.Instantiate<P2CompanionController>();
                ally.PlayerPath = new NodePath("../Patient");
                ally.EnableFreeRoam = false;
                ally.GetNode<P2DialogueController>("AI_Dialogue").EnableHints = false;
                root.AddChild(ally);
                var tasks = ally.Tasks!;
                var support = tasks.Skills!;
                var decoy = support.SupportSkills.Single(s => s.Handler is P2DecoySkillHandler).CreateSkill(branch);
                var flight = support.SupportSkills.Single(s => s.Handler is P2FlightSkillHandler);
                var heal = support.SupportSkills.Single(s => s.Handler is P2HealSkillHandler);
                var rescue = flight.CreateSkill(flight.Branches.Single(b => b.OverrideHandler is P2FlightSkillHandler { RescueOnFall: true }).Id);
                var revive = heal.CreateSkill(heal.Branches.Single(b => b.OverrideHandler is P2ReviveSkillHandler).Id);
                var label = $"decoy {branch} / {action}";
                support.Progression = new() { Skills = new() { decoy, rescue, revive } };
                support.AllowLoadoutChanges = true;
                Check(support.EquipSlot(0, decoy.SkillId) && support.EquipSlot(1, rescue.SkillId)
                    && support.EquipSlot(2, revive.SkillId), label + " equip production branches");
                await Frames(3);

                // 只手动推进技能时钟，保留正式分支的冷却、预警和救援动作参数。
                support.SetPhysicsProcess(false);
                var slot = support.GetSlot(0)!;
                var settings = (P2DecoySkillHandler)slot.Handler!;
                double wait = Mathf.Min(settings.Duration, settings.CommandWarningSeconds);
                if (wait <= 0 && action != "flight") continue;
                var origin = hero.GlobalPosition + Vector2.Right * 850;
                ally.GlobalPosition = origin;
                var guard = enemyScene.Instantiate<SampleEnemy>();
                guard.Position = root.ToLocal(origin + Vector2.Right * Mathf.Min(400, settings.Radius * .8f));
                root.AddChild(guard);
                guard.SetPhysicsProcess(false);
                guard.StateMachine!.ProcessMode = ProcessModeEnum.Disabled;
                support.CastAutomatic(slot);
                Check(ally.IsDecoyActive && guard.CombatTarget == ally, label + " attracts before command");
                int hp = guard.CurrentHealth, spawned = 0;
                void Count(Node node)
                {
                    if (node is Node2D effect && settings.EndEffects.Any(e => e.Scene!.ResourcePath == effect.SceneFilePath))
                        spawned++;
                }
                root.ChildEnteredTree += Count;
                float Cooldown() => support.GetSupportSkillCooldownRemainingSeconds(rescue.SkillId);
                double deadline = support.SkillTime + wait;
                Check(action == "fall" ? tasks.TryCommand(P2TaskKind.Recall)
                    : support.TryManual(support.ManualChoices(hero.GlobalPosition).Single(c => c.Skill.Handler is P2FlightSkillHandler)),
                    label + " accepts player command");
                if (wait > 0)
                {
                    // 飞行检查到截止前一帧，紧急救援则在预警中途接管。
                    double remaining = action == "flight" ? System.Math.Min(wait * .5, 1.0 / 60) : wait * .5;
                    support._PhysicsProcess(wait - remaining);
                    await Frames(2);
                    Check(ally.IsDecoyActive && guard.CombatTarget == ally && ally.GlobalPosition.IsEqualApprox(origin)
                        && (action != "fall" || tasks.HasPlayerOrder && tasks.Kind == P2TaskKind.Recall)
                        && ally.Flight == null && !hero.InCompanionFlight && Cooldown() == 0 && spawned == 0,
                        label + " holds position and aggro without starting flight or cooldown");
                }

                if (action == "flight")
                {
                    if (wait > 0) support._PhysicsProcess(deadline - support.SkillTime);
                    Check(!ally.IsDecoyActive && !guard.Distracted && spawned == settings.EndEffects.Length
                        && ally.Flight != null && Mathf.IsEqualApprox(Cooldown(), rescue.CooldownSeconds),
                        label + " detonates once and starts manual flight with full cooldown at deadline");
                }
                else
                {
                    bool rescued = action == "fall"
                        ? hero.RequestFlightRescue?.Invoke() == true && hero.InCompanionFlight
                        : hero.TakeDamage(10000, bypassMergeWindow: true) && hero.IsDowned && ally.Treatment?.Downed != null;
                    Check(rescued && !ally.IsDecoyActive && !guard.Distracted && !tasks.Active && spawned == 0,
                        label + " emergency immediately takes over without detonation");
                    if (action == "revival")
                    {
                        ally.TakeDamage(1, attacker: guard);
                        ally.Stun(.2f);
                        Check(!ally.IsHit && !ally.IsStunned && ally.Treatment?.Downed != null,
                            "revival rejects both ordinary damage and explicit stun");
                    }
                    support._PhysicsProcess(deadline - support.SkillTime);
                    await Frames(2);
                    Check(!tasks.Active && spawned == 0 && guard.CurrentHealth == hp
                        && guard.EffectController?.GetEffect("yui_decoy_stun") == null,
                        label + " no delayed attack or recall at original deadline");
                }
                guard.Free();
                support.SetPhysicsProcess(true);
                if (action == "revival")
                {
                    await Until(() => !hero.IsDowned);
                    Check(support.TotalHealFromSkills > 0 && ally.Flight == null && Cooldown() == 0,
                        label + " revival discards queued manual flight");
                }
                else
                {
                    await Until(() => hero.InCompanionFlight);
                    ally.Flight!.RequestLanding();
                    await Until(() => ally.Flight == null);
                }
                root.ChildEnteredTree -= Count;
                Check(!tasks.Active && !hero.InCompanionFlight && spawned == (action == "flight" ? settings.EndEffects.Length : 0),
                    label + " no stale command or extra detonation after recovery");
            }
            finally
            {
                root.Free();
                saves.SetCurrentGameData(previous);
                await Frames(2);
            }
        }
    }
}
