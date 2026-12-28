using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Core;
using Kuros.Fx;
using Kuros.Scenes;

public partial class ConsoleAllyProbe
{
    // 从实际控制台逐个确认。先等无目标待机，再放入普通敌人；不替友军点招。
    private async Task CheckCatalog(Node2D room)
    {
        var filter = OS.GetCmdlineUserArgs().FirstOrDefault(s => s.StartsWith("--model="))?[8..];
        bool distant = OS.GetCmdlineUserArgs().Contains("--distant");
        bool overlap = OS.GetCmdlineUserArgs().Contains("--overlap");
        ulong seed = ulong.Parse(OS.GetCmdlineUserArgs().Single(s => s.StartsWith("--seed="))[7..]);
        var failures = new List<string>();
        var scenes = _console.GetConfiguredEnemyScenes();
        var excluded = new[] { "Enemy_B1_thin", "Enemy_C1_waiterB", "Enemy_D1_netAdmin" };
        var targetScene = scenes.Single(s => s.ResourcePath.EndsWith("/Enemy_Normal_guard1.tscn"));
        _console.BackEffectScenePath = _console.FrontEffectScenePath = string.Empty;
        _console.EnemyAppearDelay = 0;
        _console.LogSpawnEffects = false;
        var saved = _player.GlobalPosition;
        int allowed = 0, rejected = 0;
        foreach (var scene in scenes)
        {
            var model = System.IO.Path.GetFileNameWithoutExtension(scene.ResourcePath);
            if (filter != null && !model.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            GD.Seed(seed);
            GD.Print($"[ConsoleAlly] BEGIN {model}");
            await Open(friendly: true);
            Count(model).Value = 1;
            if (_window.ConfirmButton!.Disabled || excluded.Contains(model))
            {
                if (!excluded.Contains(model) || !_window.ConfirmButton.Disabled)
                    failures.Add(model + " permission");
                else rejected++;
                _window.CloseWindow();
                continue;
            }
            ++allowed;
            var actor = await Confirm();
            var profile = actor.CombatProfile;
            var id = actor.GetInstanceId();
            int hp = _player.CurrentHealth;
            await Frames(25);
            if (!AttackContext.Live(actor) || profile == null || actor.CombatTarget != null ||
                actor.IsInGroup("enemies") || actor.GrantsScore || actor.GrantsCompanionStar || actor.LootTable != null)
                failures.Add(model + " setup");

            var aim = actor.GlobalPosition + Vector2.Right * (distant ? 1250 : 230);
            SampleEnemy Stationary(Node2D parent)
            {
                var enemy = targetScene.Instantiate<SampleEnemy>();
                enemy.Name = "StationaryHostile";
                enemy.MaxHealth = 5000;
                enemy.Position = parent.ToLocal(aim);
                parent.AddChild(enemy);
                enemy.StateMachine.ProcessMode = ProcessModeEnum.Disabled;
                foreach (var movement in enemy.GetChildren().OfType<EnemyChaseMovement>())
                    movement.ProcessMode = ProcessModeEnum.Disabled;
                return enemy;
            }
            var target = Stationary(room);
            SampleEnemy? foreign = null;
            Node2D? other = null;
            if (overlap)
            {
                // 三者共用一个物理世界、相同落点。只排除身体互推，受击区保持原状。
                other = new Node2D { Position = ToLocal(aim), Rotation = 0.02f };
                AddChild(other);
                other.AddChild(new RoomScope2D { Bounds = new Rect2(-600, -600, 1200, 1200) });
                foreign = Stationary(other);
                foreign.AddCollisionExceptionWith(target);
                target.AddCollisionExceptionWith(foreign);
                foreach (var enemy in new[] { target, foreign })
                {
                    enemy.ActiveImmunities |= ImmunityFlags.ForcedMovement;
                    enemy.AddCollisionExceptionWith(_player);
                    _player.AddCollisionExceptionWith(enemy);
                }
                _player.GlobalPosition = aim;
            }
            GameActor? source = null;
            target.DamageTakenDetailed += (_, _, attacker) => source = attacker;
            var attacks = actor.FindChildren("*", "", true, false).OfType<EnemyAttackTemplate>().ToList();
            var used = new HashSet<string>();
            var overload = overlap ? actor.FindChildren("*", "", true, false).OfType<EnemyF1RogueAIAttackController>().FirstOrDefault() : null;
            int beamFrame = -1;
            void ObserveBeam(Node node)
            {
                // 普通扇形扫射的旋转子束也继承过载光束，不能算成大招。
                if (overload?.ConsumedUltimates > 0 && node is not RogueAIOverloadBeamSpin &&
                    node is RogueAIOverloadBeam { AttackContext: { IsRestricted: true } context } && context.Attacker == actor)
                    beamFrame = 0;
            }
            if (overload != null) GetTree().NodeAdded += ObserveBeam;
            bool locked = false;
            int limit = overload != null ? 2400 : distant ? 960 : 600;
            for (int i = 0; i < limit && AttackContext.Live(actor) && IsInstanceValid(target); ++i)
            {
                if (actor.CombatTarget == target) locked = true;
                if (actor.CombatTarget == _player) failures.Add(model + " owner targeted");
                foreach (var attack in attacks)
                    if (IsInstanceValid(attack) && attack.IsRunning) used.Add(attack.Name);
                if (beamFrame >= 0) ++beamFrame;
                if (source == actor && (overload == null ? i > (overlap ? 210 : 90) : beamFrame > 90)) break;
                await Frames();
            }
            if (overload != null)
            {
                GetTree().NodeAdded -= ObserveBeam;
                if (beamFrame < 90 || overload.ConsumedUltimates == 0) failures.Add(model + " overload");
            }
            bool damaged = IsInstanceValid(target) && target.CurrentHealth < target.MaxHealth && source == actor;
            string state = AttackContext.Live(actor) ? $"{actor.StateMachine?.CurrentState?.Name} {actor.GlobalPosition}" : "gone";
            GD.Print($"[ConsoleAlly] MODEL {model} lock={locked} damage={damaged} playerLoss={hp - _player.CurrentHealth} state={state} attacks={string.Join('/',used)}");
            if (!locked || !damaged || hp != _player.CurrentHealth || !AttackContext.Live(actor))
                failures.Add(model + " combat");
            if (foreign != null)
            {
                if (!AttackContext.Live(foreign) || foreign.CurrentHealth != foreign.MaxHealth ||
                    _player.GlobalPosition.DistanceTo(aim) > 1f) failures.Add(model + " isolation");
                _player.GlobalPosition = saved;
                other!.QueueFree();
            }
            if (IsInstanceValid(target)) target.QueueFree();
            await Frames(3);
            await Open();
            _window.KillAllEnemiesButton!.EmitSignal(Button.SignalName.Pressed);
            _window.CloseWindow();
            await Frames(6);
            if (profile?.IsCancelled != true || IsInstanceValid(actor) || _player.GlobalPosition.DistanceTo(saved) > 1f ||
                GetTree().GetNodesInGroup("enemy_attack_artifacts").Any(n =>
                    n.HasMeta("enemy_attack_owner_id") && n.GetMeta("enemy_attack_owner_id").AsUInt64() == id))
                failures.Add(model + " recall");

            // 同一 PackedScene 再按普通模式生成，确认没有把部署的目标、阵营或 Boss 身份写回资源。
            await Open(pauseAI: true);
            Count(model).Value = 1;
            var ordinary = await Confirm();
            if (ordinary.CombatProfile != null || !ordinary.IsInGroup("enemies") ||
                !ordinary.AcceptsAttackContact || ordinary.CombatTarget != _player ||
                ordinary.IsBoss != (model == "Enemy_F1_rogueAI_part2"))
                failures.Add(model + " ordinary instance");
            ordinary.QueueFree();
            await Frames(4);
        }
        if (filter == null) Check(allowed == 20 && rejected == 3, $"catalog permitted {allowed}, rejected {rejected}");
        Check(allowed + rejected > 0 && failures.Count == 0, failures.Count == 0
            ? "all selected models passed the autonomous deployment checks" : string.Join(", ", failures.Distinct()));
    }
}
