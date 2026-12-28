#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Core;
using Kuros.Managers;
using Kuros.Systems;
using Kuros.UI;

public partial class ReplicaCoreProbe
{
    private async Task EnemyCardChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core, ReplicaGauge panel)
    {
        var face = panel.Disk;
        var disk = (ShaderMaterial)face.Material;
        var manager = BuildSelectionManager.Instance;
        BuildEffectDefinition Card(int n) => manager.FindEffectById($"BuildReplica_C_{n:000}")!;
        void Pick(int n, string family = "C")
        {
            var def = manager.FindEffectById($"BuildReplica_{family}_{n:000}")!;
            Check(manager.DebugPick(player, manager.EffectPool.IndexOf(def))
                && player.EffectController.GetEffect(def.EffectId) != null, $"picked {def.EffectId}");
        }
        var cards = manager.EffectPool.Where(c => c.EffectId.StartsWith("BuildReplica_C_")).ToArray();
        Check(cards.Length == 7 && cards.Select(c => c.FamilyKey).Distinct().Count() == 7
            && cards.Count(c => c.Rarity == BuildRarity.Common) == 3 && cards.Count(c => c.Rarity == BuildRarity.Rare) == 2
            && cards.Count(c => c.Rarity == BuildRarity.Epic) == 2 && cards.All(c =>
                c.BuildClass == "Replica" && c.Weight == 10 && c.GetTierValues()?.Length == c.MaxStacks &&
                !c.BuildDescriptionWithValues(0).Contains('{') && c.Icon?.ResourcePath == "res://assets/art/godot_icon.png"),
            "seven C cards in live pool with distinct families, resolved descriptions and 3/2/2 rarity");
        await PreviewCards(Card, "enemy-cards", 1, 4, 5);
        var models = core.Catalog!.Models;
        Check(models.Count(m => m.Scannable) == 15, "15 ordinary models available");
        foreach (var model in models.Where(m => !m.Scannable))
        {
            var actor = model.EnemyScene.Instantiate<SampleEnemy>();
            Check(actor.SupportsCombatProfile && core.Catalog.Find(actor) == null, $"{model.Label} still supports allies but cannot be scanned");
            actor.Free();
        }

        Vector2 Optimization() => disk.GetShaderParameter("optimization").AsVector2();
        int Portrait() => disk.GetShaderParameter("portrait_index").AsInt32();
        bool Deployed() => disk.GetShaderParameter("deployed").AsBool();
        async Task DropSample(int index)
        {
            var victim = Guard(room, player.GlobalPosition + Vector2.Right * 108, index);
            victim.LootTable = null;
            victim.StateMachine.ProcessMode = ProcessModeEnum.Inherit;
            victim.TakeDamage(victim.MaxHealth, victim.GlobalPosition, null);
            await Frames(6);
            Check(core.CanScan, $"guard{index} leaves scan marker");
        }
        async Task Scan(int index, bool interrupt = false)
        {
            await DropSample(index);
            if (interrupt)
            {
                Input.ActionPress(InputActions.CoreSkill);
                await Frames(35);
                Check(core.ScanProgress is > .5f and < 1, "scan started before interruption");
                Input.ActionRelease(InputActions.CoreSkill);
                await Frames(3);
                Check(!core.Deployed && core.CanScan && core.ScanSavings == 0 && core.Calibrations == 0 &&
                    core.State.Sample == null, "interrupted scan awards nothing");
                Check(Optimization() == new Vector2(0, 10), "interrupted scan leaves C003 empty at tier I");
            }
            await Key(54);
            Check(!core.CanScan && core.State.Sample?.EnemyScene.ResourcePath.EndsWith($"guard{index}.tscn") == true,
                $"completed guard{index} scan (markers={core.SampleCount}, state={player.StateMachine.CurrentState?.Name}, saved={core.SampleLabel})");
        }

        Check(Optimization() == Vector2.Zero, "C003 has no gauge before the card is acquired");
        Pick(3);
        Pick(4);
        await Frames(2);
        Check(Optimization() == new Vector2(0, 10), "acquiring C003 unlocks the first 10 percent");
        Capture("savings-empty");
        await Scan(3, true);
        Check(core.ScanSavings == 2 && core.Calibrations == 0, "first scan optimizes but does not calibrate");
        Check(Optimization() == new Vector2(2, 10), "first scan shows 2 of 10 percent saved");
        Capture("savings-first");
        await Scan(3);
        Check(core.ScanSavings == 4 && core.Calibrations == 1, "repeat grants both effects");
        Check(Optimization() == new Vector2(4, 10) && disk.GetShaderParameter("calibrations").AsInt32() == 1,
            "repeat scan shows 4 of 10 percent and one calibration separately");
        for (int i = 0; i < 4; ++i) await Scan(3);
        Check(core.ScanSavings == 10 && core.Calibrations == 2, "tier I caps, no banking excess scans");
        Check(Optimization() == new Vector2(10, 10), "extra scans keep C003 at the first cap");
        Capture("savings-cap1");
        Pick(3);
        Pick(4);
        await Frames(2);
        Check(Optimization() == new Vector2(10, 20), "tier II increases capacity without losing prior savings");
        Capture("savings-upgrade");
        await Scan(3);
        Check(core.ScanSavings == 12 && core.Calibrations == 3, "upgrade extends both limits");
        int gunnerPortrait = core.State.Sample!.PortraitIndex;
        Pick(6);
        Aim(player, new(350, 0));
        core.State.Battery = 1;
        await Key(32);
        SampleEnemy[] Allies() => room.GetChildren().OfType<SampleEnemy>()
            .Where(a => a.CombatProfile != null && AttackContext.Live(a)).ToArray();
        var pair = Allies();
        Check(pair.Length == 2 && pair.All(a => a.SceneFilePath == core.State.Sample!.EnemyScene.ResourcePath
            && Mathf.IsEqualApprox(a.CombatProfile!.DamageMultiplier, 1.45f)) &&
            Mathf.Abs(pair[0].GlobalPosition.Y - pair[1].GlobalPosition.Y) > 30,
            $"two calibrated gunners in adjacent lanes at full damage: {core.ActiveLabel} / " +
            string.Join(", ", pair.Select(a => $"{a.SceneFilePath} {a.GlobalPosition} {a.CombatProfile!.DamageMultiplier}")));
        float start = core.Battery;
        await Frames(60);
        Check(Mathf.Abs(start - core.Battery - .08f * .88f * 1.2f) < .0005f,
            "two gunners consume one optimized group rate");
        Check(disk.GetShaderParameter("calibrations").AsInt32() == 3 && Optimization() == new Vector2(12, 20)
            && Deployed() && Portrait() == gunnerPortrait,
            "C006 pair shares one portrait with three calibration marks and 12 of 20 percent saved");
        Capture("enemy-pair");
        await Scan(1);
        Check(core.ScanSavings == 14 && core.Calibrations == 0 && pair.All(a => AttackContext.Live(a)
            && Mathf.IsEqualApprox(a.CombatProfile!.DamageMultiplier, 1)),
            "different sample clears calibration immediately without changing deployed pair");
        Check(disk.GetShaderParameter("calibrations").AsInt32() == 0 && Optimization() == new Vector2(14, 20)
            && Deployed() && Portrait() == gunnerPortrait && Portrait() != core.State.Sample!.PortraitIndex,
            "replacing the sample clears C004 and advances C003 while the active gunner portrait stays");
        Capture("enemy-pair-replaced");
        await Key();
        int savedPortrait = core.State.Sample!.PortraitIndex;
        Check(!Deployed() && Portrait() == savedPortrait && Optimization() == new Vector2(14, 20),
            "recall reveals the new sample with accumulated savings");
        Pick(3);
        await Frames(2);
        Check(Optimization() == new Vector2(14, 30), "tier III opens the final segment without a free scan");
        for (int i = 0; i < 9; ++i) await Scan(1);
        Check(core.ScanSavings == 30 && core.Calibrations == 3, "tier III savings cap and tier II calibration cap");
        Check(Optimization() == new Vector2(30, 30) && disk.GetShaderParameter("calibrations").AsInt32() == 3,
            "both C003 and C004 visibly reach their final caps");
        Capture("savings-full");

        Pick(1, "A");
        Pick(7);
        Pick(5);
        Pick(1);
        Pick(1);
        Pick(1);
        Pick(2);
        core.State.Battery = 1;
        await Key(32);
        pair = Allies();
        Check(pair.Length == 2 && pair.All(a => a.CombatProfile!.DamageMultiplier is > 2.15f and <= 2.25f),
            "C001 III starts at +80% additive with +45% calibration for both");
        await Key();
        start = core.Battery;
        await Key(32);
        Check(core.Deployed && Mathf.Abs(start - core.Battery - .12f) < .02f && core.NextEnemyPercent == 24
            && core.NextPlayerPercent == 20, $"C006 pays double surcharge, player stays single: {start - core.Battery}");
        start = core.Battery;
        await Frames(60);
        Check(Mathf.Abs(start - core.Battery - .065f * .9f * .7f * 1.2f * 1.4f) < .0005f,
            "A001, C003, C006, C007 multiply only sustained drain");
        await Key();
        await Frames(60);
        Aim(player, new(-360, 0));
        await Key();
        start = core.Battery;
        await Frames(30);
        Check(core.Projection is PlayerReplica && room.GetChildren().OfType<PlayerReplica>().Count() == 1
            && Mathf.Abs(start - core.Battery - .045f) < .0005f, "C branch does not buff or duplicate player");
        Check(Deployed() && Portrait() == 0 && core.State.Sample!.PortraitIndex == savedPortrait,
            "deploying self shows the player icon without losing the stored enemy");
        Capture("savings-player");
        await Key();
        Check(!Deployed() && Portrait() == savedPortrait && Optimization() == new Vector2(30, 30),
            "recalling self restores the saved portrait and savings");
        await Frames(65);
        player.Reparent(other);
        await Frames(4);
        player.Reparent(room);
        await Frames(4);
        manager.RestoreBuildState(player);
        core = player.EffectController.GetEffect<ReplicaCoreEffect>()!;
        Check(core.ScanSavings == 30 && core.Calibrations == 3 && !core.Deployed &&
            core.State.Sample!.EnemyScene.ResourcePath.EndsWith("guard1.tscn"), "scan progression survives room restoration");
        await Frames(2);
        Check(Optimization() == new Vector2(30, 30) && Portrait() == savedPortrait
            && disk.GetShaderParameter("calibrations").AsInt32() == 3,
            "room restoration preserves the portrait and both bonuses");
        Aim(player, new(350, 0));
        core.State.Battery = 1;
        await Key(32);
        Check(Allies().Length == 2 && Allies().All(a => a.CombatProfile!.DamageMultiplier > 2.15f && a.AttackSpeedMultiplier == 1.5f),
            "restored card tiers apply on both new instances");
        await Key();
        await Frames(65);
        var wall = new StaticBody2D();
        wall.Position = room.ToLocal(Vector2.Zero);
        void Block(Vector2 position, Vector2 size) => wall.AddChild(new CollisionShape2D
            { Position = position, Shape = new RectangleShape2D { Size = size } });
        // 为本体和主落点各留独立脚位，防止测试墙推动玩家。
        Block(new(-420, 0), new(620, 1200));
        Block(new(190, 0), new(160, 1200));
        Block(new(640, 0), new(420, 1200));
        Block(new(150, 315), new(1200, 520));
        Block(new(150, -315), new(1200, 520));
        room.AddChild(wall);
        await Frames(5);
        Check(player.GlobalPosition.DistanceTo(Vector2.Zero) < 1, "fixture leaves player free");
        // 首次部署后先观察 30 帧耗电。延长过载窗口并冻结自然回电，确保第二次长按时只够付单体费用。
        core.OverloadSeconds = 2;
        core.RechargePerSecond = 0;
        await Key(32);
        Check(Allies().Length == 1, $"blocked reinforcement uses single slot: {Allies().Length}");
        start = core.Battery;
        await Frames(30);
        Check(Mathf.Abs(start - core.Battery - .065f * .9f * .7f * 1.4f * .5f) < .0005f,
            "no double drain for single fallback");
        await Key();
        Check(core.OverloadRemaining > .6 && core.NextEnemyPercent == 12, "pair price still applies before placement");
        core.State.Battery = .11f;
        await Key(26);
        Check(Allies().Length == 1 && core.Battery is > 0 and < .01f, $"single fallback pays 10%, even with only 11% charge: {core.Battery}");
        await Key();
        wall.QueueFree();
        await Frames(125);
        core.OverloadSeconds = 1;
        foreach (var model in models.Where(m => m.Scannable))
        {
            core.State.Battery = 1;
            core.State.Sample = model;
            await Key(32);
            var allies = Allies();
            Check(allies.Length == 2 && allies.All(a => a.SceneFilePath == model.EnemyScene.ResourcePath)
                && allies[0].GlobalPosition.DistanceTo(allies[1].GlobalPosition) > 1,
                $"C006 {model.Label} creates a distinct pair on open ground");
            var toward = allies[1].GlobalPosition - allies[0].GlobalPosition;
            Check(allies[0].MoveAndCollide(toward, true)?.GetCollider() == allies[1]
                && allies[1].MoveAndCollide(-toward, true)?.GetCollider() == allies[0]
                && allies.All(a => !a.IsInGroup("enemies") && !a.AcceptsAttackContact),
                $"C006 {model.Label} blocks both ways without becoming hostile or a damage target");
            await Key();
            await Frames(60);
        }

        // 检查右侧绿点、底部计时条和头像右侧的玻璃底色，确认扫描期间上沿没有锁图标。
        void CheckScanIndicators(Image frame)
        {
            var scale = (Vector2)frame.GetSize() / GetViewportRect().Size;
            var transform = face.GetGlobalTransformWithCanvas();
            int green = 0, amber = 0, topIcon = 0, glass = 0;
            for (int y = 0; y < face.Size.Y; y++)
            for (int x = 0; x < face.Size.X; x++)
            {
                var local = new Vector2(x + .5f, y + .5f);
                var uv = local / face.Size;
                var color = frame.GetPixelv((Vector2I)((transform * local) * scale));
                if (uv.X > .78f && Mathf.Abs(uv.Y - .5f) < .15f && color.G > .75f && color.B < .6f) green++;
                if (uv.X is > .715f and < .75f && uv.Y is > .41f and < .55f
                    && (core.Exhausted ? color.R > color.B * 1.5f && color.R < .55f : color.B > color.R * 1.5f))
                    glass++;
                if (Mathf.Abs(uv.X - .5f) > .15f) continue;
                if (uv.Y > .8f && color.R > .9f && color.G > .55f && color.B < .5f) amber++;
                if (uv.Y < .31f && color.R > .76f && color.G < .5f && color.B < .5f) topIcon++;
            }
            Check(green >= 9 && amber > 0 && topIcon == 0 && glass >= 10,
                $"scan keeps bonuses and battery tint without a lock (green={green}, amber={amber}, top={topIcon}, glass={glass})");
        }

        // 同一次长按跨过断电时刻。过载继续倒计时，松开前尚未完成换型。
        core.RechargePerSecond = .1f;
        core.State.Battery = .05f;
        await Key();
        await DropSample(3);
        var rest = panel.Art.Position;
        bool stable = true;
        async Task ScanFrames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                await Frames();
                stable &= panel.Art.Position.IsEqualApprox(rest);
            }
        }
        float Overload() => disk.GetShaderParameter("overload").AsSingle();
        float beforeScan = Overload();
        Input.ActionPress(InputActions.CoreSkill);
        await ScanFrames(22);
        float duringScan = Overload();
        Check(core.ScanProgress is > .3f and < .6f && Deployed() && Portrait() == gunnerPortrait
            && disk.GetShaderParameter("calibrations").AsInt32() == 3 && duringScan > 0 && duringScan < beforeScan,
            "scanning previews the gunner while calibration remains and overload counts down");
        Capture("scan-calibrated-overload", CheckScanIndicators);
        await ScanFrames(20);
        Check(core.ScanProgress is > .8f and < 1 && core.Exhausted && !Deployed()
            && disk.GetShaderParameter("exhausted").AsBool() && Portrait() == gunnerPortrait
            && disk.GetShaderParameter("calibrations").AsInt32() == 3 && Overload() > 0 && Overload() < duringScan,
            "exhaustion preserves the target portrait, calibration and live timer during the same scan");
        Capture("scan-exhausted", CheckScanIndicators);
        Input.ActionRelease(InputActions.CoreSkill);
        await ScanFrames(3);
        Check(!core.Scanning && core.Exhausted && core.Calibrations == 3 && core.CanScan,
            "interrupting the locked scan preserves calibration and the sample opportunity");
        Check(stable, "exhaustion during a scan and interrupting it do not shake the HUD");

        // 仍在断电期间，重新长按应正常完成扫描，按下和松开都不能误报召唤失败。
        Input.ActionPress(InputActions.CoreSkill);
        await ScanFrames(54);
        Input.ActionRelease(InputActions.CoreSkill);
        await ScanFrames(3);
        Check(stable && core.Exhausted && !core.Deployed && !core.Scanning && !core.CanScan
            && core.State.Sample?.PortraitIndex == gunnerPortrait && Portrait() == gunnerPortrait,
            "holding to scan while locked saves the gunner without deploying or shaking the HUD");

        Check(manager.EquipCore(player, manager.CorePool.Single(c => c.CoreId == "MachineCore"))
            && manager.EquipCore(player, manager.CorePool.Single(c => c.CoreId == "ReplicaCore"))
            && player.EffectController.GetEffect<ReplicaCoreEffect>()?.ScanSavings == 30,
            "run-wide savings retained across core replacement");
        await Frames(2);
        Check(Optimization() == new Vector2(30, 30) && disk.GetShaderParameter("calibrations").AsInt32() == 0
            && Portrait() == 0 && !Deployed(), "reinstall keeps C003 while clearing the sample and C004");
        Capture("savings-reinstalled");
        manager.ClearBuildState();
    }
}
#endif
