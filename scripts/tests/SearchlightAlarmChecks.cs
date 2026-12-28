using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Events;
using Kuros.Effects;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Systems.Rewards;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class SearchlightProbe : Node2D
{
    private static IEnumerable<Node> AlarmEffects(Node parent)
    {
        foreach (var child in parent.GetChildren(true))
        {
            yield return child;
            foreach (var effect in AlarmEffects(child)) yield return effect;
        }
    }

    private async Task CheckBombSettings()
    {
        Player.TestInvincible = true;
        var lamp = Alarm.Beams.First(b => b.Enabled);
        lamp.Speed = 0;
        lamp.GlobalPosition += Player.GlobalPosition - lamp.SpotGlobalPosition;
        Alarm.AlarmSeconds = 1.25f;
        Alarm.ShotInterval = .5f;
        Throw.BombFuseSeconds = .3f;
        Throw.BombDamage = 17;
        await Until(() => Throw.ShotsFired > 0);
        var layer = AlarmEffects(Alarm).OfType<EnemyThrowProjectile>().Single().GetParent();
        var hits = new List<int>();
        layer.ChildEnteredTree += child => { if (child is BoomDmgEffect hit) hits.Add(hit.Damage); };
        await Until(() => Throw.ShotsLanded == 1);
        var first = AlarmEffects(Alarm).OfType<EmojiBoomEffect>().Single();
        Check(Mathf.IsEqualApprox(first.Duration, .3f) && Mathf.IsEqualApprox(first.FuseAnimation!.SpeedScale, 4),
            "alarm fuse synchronizes its own animation without changing the shared frames");
        first.FuseAnimation!.Stop();
        Throw.BombFuseSeconds = Throw.BombDamage = -1;
        await Frames(12);
        Check(hits.Count == 0, "stopped sprite cannot detonate the bomb");
        await Frames(10);
        Check(hits.SequenceEqual(new[] { 17 }), "landed bomb keeps its configured fuse and damage");
        await Until(() => Throw.ShotsLanded == 2);
        var second = AlarmEffects(Alarm).OfType<EmojiBoomEffect>().Single();
        Check(Mathf.IsEqualApprox(second.Duration, 1.3f) && second.FuseAnimation!.SpeedScale == 1,
            "next bomb inherits the unmodified scene");
        second.RequestDetonation();
        second.RequestDetonation();
        await Frames(3);
        Check(hits.SequenceEqual(new[] { 17, 60 }), "early detonation resolves once with native damage");
        Throw.BombFuseSeconds = 0;
        Throw.BombDamage = 0;
        await Until(() => Throw.ShotsLanded == 3);
        await Frames(3);
        Check(hits.SequenceEqual(new[] { 17, 60, 0 }) && Throw.Blasts.Count > 0,
            "zero fuse detonates on landing with zero base damage");
    }

    private async Task CheckRestaurantThrow()
    {
        // 使用餐厅实际配置，不用延时测试的引信覆盖。
        var lamp = Alarm.Beams.First(b => b.Enabled);
        lamp.Speed = 0;
        lamp.GlobalPosition += Player.GlobalPosition - lamp.SpotGlobalPosition;
        await Until(() => Throw.ShotsFired > 0);
        var shot = AlarmEffects(Alarm).OfType<EnemyThrowProjectile>().Single();
        var hits = new List<int>();
        shot.GetParent().ChildEnteredTree += child => { if (child is BoomDmgEffect hit) hits.Add(hit.Damage); };
        await Until(() => Throw.ShotsLanded > 0);
        await Frames(3);
        Check(Throw.BombFuseSeconds == 0 && Throw.BombDamage == 20 && hits.SequenceEqual(new[] { 20 })
            && Throw.Blasts.Count == 1 && !AlarmEffects(Alarm).OfType<EmojiBoomEffect>().Any(),
            "restaurant scene keeps immediate Guard3 detonation and 20 base damage");
    }

    private const string TeapotPath = "res://resources/effects/EnemyWaiterAThrowEffect.tscn";

    private async Task CheckAttackBinding()
    {
        var original = Throw;
        var replacement = new AlarmThrowAttack { Name = "OtherThrower", ThrowScene = GD.Load<PackedScene>(TeapotPath) };
        Room.AddChild(replacement);
        Alarm.Attack = null;
        Alarm.AlarmSeconds = 4;
        Alarm.ShotInterval = .3f;
        var lamp = Alarm.Beams.First(b => b.Enabled);
        lamp.Speed = 0;
        lamp.GlobalPosition += Player.GlobalPosition - lamp.SpotGlobalPosition;
        await Until(() => Alarm.IsAlarming);
        Check(original.ShotsFired == 0 && replacement.ShotsFired == 0, "missing attack only warns without borrowing another component");
        Alarm.Attack = replacement;
        await Frames(22);
        Check(Alarm.ActiveAttack == null && original.ShotsFired == 0 && replacement.ShotsFired == 0,
            "a component outside this alarm cannot fire");
        replacement.Reparent(Alarm);
        replacement.Position = new Vector2(20, -15);
        replacement.Rotation = .15f;
        replacement.Scale = new Vector2(-1, .8f);
        await Until(() => replacement.ShotsFired == 1, 30);
        var shot = AlarmEffects(replacement).OfType<EnemyThrowProjectile>().Single();
        Check(shot.SceneFilePath == TeapotPath && original.ShotsFired == 0
            && replacement.ToLocal(shot.LaunchPosition).DistanceTo(replacement.ToLocal(shot.TargetPosition)
                + replacement.LaunchOffset) < .1f, "renamed replacement uses its own transform and projectile");
        Alarm.Attack = original;
        await Frames(3);
        Check(!IsInstanceValid(shot) && replacement.PendingShots == 0
            && !AlarmEffects(replacement).OfType<LandingIndicator>().Any(), "replacing the attack cancels the old flight and marker");
        await Until(() => original.PendingShots > 0, 30);
        Check(AlarmEffects(original).OfType<EnemyThrowProjectile>().Single().SceneFilePath == original.ThrowScene!.ResourcePath,
            "the next shot uses the reselected attack");
        original.QueueFree();
        await Frames(3);
        Check(Alarm.ActiveAttack == null && Alarm.IsAlarming && !AlarmEffects(Alarm).OfType<LandingIndicator>().Any(),
            "unloading the selected component keeps detection active and clears the warning marker");
    }

    private async Task CheckTeapot()
    {
        Throw.ThrowScene = GD.Load<PackedScene>(TeapotPath);
        Alarm.AlarmSeconds = .2f;
        Alarm.ShotInterval = 1;
        var lamp = Alarm.Beams.First(b => b.Enabled);
        lamp.Speed = 0;
        Companion.SetPhysicsProcess(false);
        Companion.GlobalPosition = lamp.SpotGlobalPosition;
        await Until(() => Throw.ShotsFired == 1);
        var pot = AlarmEffects(Alarm).OfType<EnemyThrowProjectile>().Single();
        var mark = AlarmEffects(Alarm).OfType<LandingIndicator>().Single();
        var target = pot.TargetPosition;
        Check(Alarm.LastTrigger == Companion && pot.SceneFilePath == Throw.ThrowScene.ResourcePath
            && pot.PeakHeight == 1000 && pot.ScatterRadius == 250 && target.DistanceTo(Player.GlobalPosition) <= 250.1f
            && mark.GlobalPosition.DistanceTo(target) < .1f && mark.WarningDuration == pot.Duration
            && !mark.ZAsRelative && mark.ZIndex == Throw.ThrowZIndex, "Yui triggers native WaiterA flight at the player");
        await Frames(35);
        Capture("teapot-flight");
        Player.GlobalPosition = target;
        var other = new GameActor { CollisionLayer = 4, CollisionMask = 0, MaxHealth = 1000, Speed = 100 };
        other.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 5 } });
        Room.AddChild(other);
        other.GlobalPosition = target;
        Player.AddCollisionExceptionWith(other);
        int otherHealth = other.CurrentHealth;
        int health = Player.CurrentHealth;
        float speed = Player.Speed;
        await Until(() => Throw.ShotsLanded == 1);
        await Frames(5);
        var pool = AlarmEffects(Alarm).OfType<SlowHitAreaEffect>().Single();
        Check(!Alarm.IsAlarming && !IsInstanceValid(mark) && pool.GlobalPosition.DistanceTo(target) < .1f
            && pool.Attacker is RoomBlastSource source && source.Player == Player && source.Scope == Scope
            && !pool.ZAsRelative && pool.ZIndex == 1 && pool.DamagePerTick == 10 && Throw.Blasts.Count == 0
            && !AlarmEffects(Alarm).OfType<EmojiBoomEffect>().Any(),
            "teapot leaves its own damage area after the alert expires without bomb overrides or blast");
        Capture("teapot-pool");
        Check(Player.CurrentHealth < health && SharedSpeedSlowManager.IsSlowed(Player)
            && Mathf.IsEqualApprox(Player.Speed, speed * .7f), "real teapot contact hurts and slows the player");
        Check(pool.GetChildren().OfType<Area2D>().Single().OverlapsBody(other) && other.CurrentHealth == otherHealth
            && other.Speed == 100, "teapot ignores other bodies on the player collision layer");
        int afterFirst = Player.CurrentHealth;
        await Frames(35);
        Check(Player.CurrentHealth == afterFirst, "teapot respects its damage interval");
        await Until(() => Player.CurrentHealth < afterFirst, 45);
        Check(Throw.ShotsFired == 1, "one teapot deals repeated damage");
        Player.GlobalPosition = Chest.GetChildren().OfType<Area2D>().Single()
            .GetChildren().OfType<CollisionShape2D>().Single().GlobalPosition;
        Check(Chest.TryOpen(Player) && !pool.IsVisibleInTree(), "opening cancels the active teapot area");
        await Frames(3);
        Check(!IsInstanceValid(pool) && !SharedSpeedSlowManager.IsSlowed(Player) && Mathf.IsEqualApprox(Player.Speed, speed),
            "teapot cleanup restores player speed");
    }

    private async Task CheckVolleys()
    {
        Throw.BombFuseSeconds = -1; // 此处检查待爆期的排序和中断，餐厅即时引爆另测。
        var lamp = Alarm.Beams.First(b => b.Enabled);
        var health = Player.CurrentHealth;
        lamp.Speed = 0;
        lamp.GlobalPosition += Player.GlobalPosition - lamp.SpotGlobalPosition;
        await Until(() => Throw.ShotsFired > 0);
        var shot = AlarmEffects(Alarm).OfType<EnemyThrowProjectile>().Single();
        var mark = AlarmEffects(Alarm).OfType<LandingIndicator>().Single();
        var layer = shot.GetParent<Node2D>();
        Check(!shot.ZAsRelative && shot.ZIndex == 3
            && Cover.ZIndex == shot.ZIndex && Cover.GlobalPosition.Y < shot.GlobalPosition.Y,
            "flight renders above the mask at Z 3");
        var target = shot.TargetPosition;
        Check(shot.SceneFilePath == "res://resources/effects/EnemyGuard3ThrowEffect.tscn"
            && shot.GlobalPosition.DistanceTo(target) > shot.ScatterRadius && shot.Duration == 1
            && shot.PeakHeight == 600 && shot.ScatterRadius == 150,
            "a single Guard3 scene supplies flight time, arc and scatter");
        Check(mark.SceneFilePath == "res://scenes/actors/etc/LandingIndicatorA.tscn"
            && mark.GlobalPosition.DistanceTo(target) < .1f && mark.WarningDuration == shot.Duration,
            "LandingIndicatorA marks the fixed landing point for the native flight duration");
        await Frames(34);
        Capture("throw");
        if (DisplayServer.GetName() != "headless")
        {
            // 灯移走后，原落点仍应在暗幕前。用同一帧强制前置和后置的画面作对照。
            var origin = lamp.GlobalPosition;
            lamp.GlobalPosition += Vector2.Right * lamp.Radius * 3;
            await Frames(3);
            Capture("landing-shadow");
            using var actual = GetViewport().GetTexture().GetImage();
            var z = mark.ZIndex;
            mark.ZIndex = Cover.ZIndex + 1;
            RenderingServer.ForceDraw(false);
            using var front = GetViewport().GetTexture().GetImage();
            mark.ZIndex = Cover.ZIndex - 1;
            RenderingServer.ForceDraw(false);
            using var behind = GetViewport().GetTexture().GetImage();
            mark.ZIndex = z;
            lamp.GlobalPosition = origin;
            int samples = 0, dimmed = 0;
            for (int y = 0; y < front.GetHeight(); y += 2)
            for (int x = 0; x < front.GetWidth(); x += 2)
            {
                float red = front.GetPixel(x, y).R;
                if (red - behind.GetPixel(x, y).R < .1f) continue;
                samples++;
                if (red - actual.GetPixel(x, y).R > .04f) dimmed++;
            }
            Check(samples > 30 && dimmed == 0, $"alarm landing indicator in shadow ({dimmed}/{samples} dimmed)");
        }
        Check(!mark.ZAsRelative && mark.ZIndex == Throw.ThrowZIndex && mark.GlobalPosition.Y > Cover.GlobalPosition.Y,
            "alarm landing indicator shares the flight layer in front of the mask");
        await Until(() => Throw.ShotsLanded == 1);
        await Frames(3);
        var bomb = AlarmEffects(Alarm).OfType<EmojiBoomEffect>().Single();
        Check(bomb.GetParent() == layer && bomb.ZAsRelative && bomb.ZIndex == 0
            && !layer.ZAsRelative && layer.ZIndex == 2 && layer.ZIndex == Player.ZIndex
            && layer.YSortEnabled && Alarm.YSortEnabled && Room.YSortEnabled && _preview.Trial.YSortEnabled,
            "fuse joins the player's Y-sorted Z 2 through the entire room hierarchy");
        float fuse = Throw.BombFuseSeconds >= 0 ? Throw.BombFuseSeconds : 1.3f;
        Check(!IsInstanceValid(mark) && bomb.GlobalPosition.DistanceTo(target) < .1f
            && Mathf.IsEqualApprox(bomb.Duration, fuse) && bomb.BoomDmgScene != null
            && Player.CurrentHealth == health, "landing starts the intact fuse without contact damage");
        Capture("fuse");
        if (DisplayServer.GetName() != "headless") CheckBombDepth(bomb);
        var pending = AlarmEffects(Alarm).OfType<EnemyThrowProjectile>().Single();
        Player.GlobalPosition = Chest.GetChildren().OfType<Area2D>().Single()
            .GetChildren().OfType<CollisionShape2D>().Single().GlobalPosition;
        int blasts = 0;
        bomb.GetParent().ChildEnteredTree += node => { if (node is BoomDmgEffect or ExplosionEffect) blasts++; };
        Check(Chest.TryOpen(Player) && Alarm.Completed && Throw.PendingShots == 0
            && !bomb.IsVisibleInTree() && !pending.IsVisibleInTree(), "opening cancels both the fuse and incoming bomb");
        await Frames(155);
        Check(!IsInstanceValid(bomb) && !IsInstanceValid(pending) && blasts == 0 && Throw.Blasts.Count == 0
            && Throw.ShotsLanded == 1 && Player.CurrentHealth == health, "no explosion on exit or after the original deadline");
    }

    private void CheckBombDepth(EmojiBoomEffect bomb)
    {
        // 同帧让实际炸弹跨过脚点，分别和强制置于角色背后的画面比较。
        var origin = bomb.GlobalPosition;
        int Difference(float offset)
        {
            bomb.GlobalPosition = Player.GlobalPosition + Vector2.Down * offset;
            Capture(offset > 0 ? "bomb-front" : "bomb-back");
            using var normal = GetViewport().GetTexture().GetImage();
            bomb.ZIndex = -1;
            RenderingServer.ForceDraw(false);
            using var behind = GetViewport().GetTexture().GetImage();
            bomb.ZIndex = 0;
            int changed = 0;
            for (int y = 0; y < normal.GetHeight(); y += 2)
            for (int x = 0; x < normal.GetWidth(); x += 2)
                if (Mathf.Abs(normal.GetPixel(x, y).R - behind.GetPixel(x, y).R) > .04f) changed++;
            return changed;
        }
        int back = Difference(-8), front = Difference(8);
        bomb.GlobalPosition = origin;
        Check(back == 0 && front > 10, $"bomb crosses the player's feet in Y order (back {back}, front {front})");
    }

    private void CheckProjection(SearchlightBeam lamp)
    {
        var projection = lamp.GetChildren(true).OfType<HealingParticles>().Single();
        Check(projection.CrossCount == 0 && projection.ShowRing && projection.Radius == lamp.Radius
            && projection.DepthRatio == lamp.DepthRatio && lamp.DepthRatio < 1
            && projection.GlobalPosition.IsEqualApprox(lamp.SpotGlobalPosition),
            "projection and ellipse share the real lamp center and radii without healing particles");
        using var observation = JsonDocument.Parse(_preview.Bridge.HandleJson("{\"op\":\"kuro_observe\"}"));
        var spot = observation.RootElement.GetProperty("hazards").GetProperty("spots")[0];
        Vector2 Read(string key)
        {
            var p = spot.GetProperty(key);
            return lamp.ToLocal(Scope.ToGlobal(new Vector2(p[0].GetSingle(), p[1].GetSingle())));
        }
        var center = Read("center");
        Check((Read("axis_x") - center).DistanceTo(Vector2.Right * lamp.Radius) < .01f
            && (Read("axis_y") - center).DistanceTo(Vector2.Down * lamp.Radius * lamp.DepthRatio) < .01f,
            "external observation reports the ellipse, including its shorter depth axis");

        var fixture = new SearchlightBeam { Scale = new Vector2(.8f, 1.25f), Rotation = .41f, Radius = lamp.Radius };
        Room.AddChild(fixture);
        Vector2 At(float x, float y) => fixture.ToGlobal(new Vector2(x, y) * fixture.Radius);
        float depth = lamp.DepthRatio;
        float outside = (1 + depth) / 2;
        Check(fixture.ContainsSpot(At(0, outside)), "a lamp without projection settings retains circular detection");
        fixture.DepthRatio = depth;
        Check(!fixture.ContainsSpot(At(0, outside)) && fixture.ContainsSpot(At(.99f, 0))
            && fixture.ContainsSpot(At(0, depth * .99f)), "elliptical detection follows rotation and nonuniform scale");
        fixture.Advance(0, At(-2, outside), At(-2, depth * .98f));
        var hit = fixture.Advance(0, At(2, outside), At(2, depth * .98f));
        Check(!hit.player && hit.companion, "one-frame sweeps distinguish crossing the ellipse from crossing only the old circle");
        fixture.QueueFree();
    }

    private async Task CheckIndependentLights()
    {
        Player.TestInvincible = true;
        Companion.SetPhysicsProcess(false);
        Companion.GlobalPosition = Player.GlobalPosition + Vector2.Left * 350;
        var a = Alarm.Beams[0];
        var b = Alarm.Beams[1];
        foreach (var lamp in Alarm.Beams) lamp.Enabled = false;
        a.Speed = b.Speed = 0;
        a.GlobalPosition += Player.GlobalPosition - a.SpotGlobalPosition;
        var next = Player.GlobalPosition + Vector2.Right * (a.Radius + b.Radius + 50);
        b.GlobalPosition += next - b.SpotGlobalPosition;
        Alarm.AlarmSeconds = .8f;
        Alarm.ShotInterval = .5f;
        a.Enabled = b.Enabled = true;
        bool Warning(SearchlightBeam lamp) => lamp.GetChildren(true).OfType<FollowAndDestroy>().Any(n => n.IsVisibleInTree());
        await Frames(20);
        Check(Warning(a) && !Warning(b) && Throw.ShotsFired == 1, "first lamp starts its own attack");
        Player.GlobalPosition = next;
        await Frames(3);
        Check(Warning(a) && Warning(b) && Alarm.AlarmCount == 2 && Throw.PendingShots == 2
            && Throw.LastTarget.DistanceTo(Player.GlobalPosition) <= Throw.ScatterRadius + .1f,
            "moving straight to the next lamp starts another attack while the first shot is airborne");
        Capture("overlap");
        await Frames(32);
        Check(!Warning(a) && Warning(b) && Throw.ShotsFired == 4 && Alarm.IsAlarming,
            "both lamps fire again on independent schedules and only the first expires");
        await Frames(20);
        Check(!Alarm.IsAlarming && Alarm.AlarmCount == 2 && !Warning(b), "standing still does not restart the same lamp");
        a.Enabled = b.Enabled = false;
        a.GlobalPosition += Player.GlobalPosition - a.SpotGlobalPosition;
        b.GlobalPosition += Player.GlobalPosition - b.SpotGlobalPosition;
        a.Enabled = b.Enabled = true;
        await Frames(2);
        Check(Alarm.AlarmCount == 4 && Warning(a) && Warning(b) && Throw.ShotsFired == 6,
            "simultaneous contact with two lamps starts both even with pending shots");
        Player.GlobalPosition = Scope.ToGlobal(Scope.Bounds.End + Scope.Bounds.Size);
        await Frames(3);
        Check(!Warning(a) && !Warning(b) && Throw.PendingShots == 0 && !Alarm.IsAlarming,
            "leaving cancels all concurrent attacks and clears both warnings");
    }

    private async Task CheckConcurrentFlashes()
    {
        Throw.BombFuseSeconds = -1;
        Player.TestInvincible = true;
        Alarm.AlarmSeconds = .1f;
        Alarm.ShotInterval = 1;
        foreach (var lamp in Alarm.Beams)
        {
            lamp.Speed = 0;
            lamp.GlobalPosition += Player.GlobalPosition - lamp.SpotGlobalPosition;
        }
        // 十灯、宝箱和十枚同时起爆的炸弹。暗幕本身的变换不应挪动爆心。
        Cover.Rotation = .2f;
        Cover.Scale = new Vector2(-.92f, 1.16f);
        var mat = (ShaderMaterial)Cover.Material;
        await Until(() => Throw.ShotsLanded == 10);
        Check(Throw.Blasts.Count == 0 && mat.GetShaderParameter("flash_count").AsInt32() == 0,
            "a full volley produces no flash during flight or at landing");
        await Until(() => Throw.Blasts.Count == 10);
        await Frames(3);
        var flashes = mat.GetShaderParameter("flashes").AsVector4Array();
        Check(mat.GetShaderParameter("light_count").AsInt32() == 11 && mat.GetShaderParameter("flash_count").AsInt32() == 10
            && Throw.Blasts.All(b => flashes.Take(10).Any(f =>
                Cover.ToGlobal(new Vector2(f.X, f.Y)).DistanceTo(b.GlobalPosition) < .1f)),
            "all concurrent flashes align with their own explosions and preserve ten lamps and the chest");
        Cover.FlashRadius = 0;
        await Frames(2);
        Check(mat.GetShaderParameter("flash_count").AsInt32() == 0 && Throw.Blasts.Count == 10,
            "disabling room flashes leaves the original explosions playing");
        Player.GlobalPosition = Scope.ToGlobal(Scope.Bounds.End + Scope.Bounds.Size);
        await Frames(3);
        Check(Throw.Blasts.Count == 0 && !Cover.Visible, "leaving retires live explosion references");
    }

    private void CheckFlashPixels(InkBlast blast, ShaderMaterial mat)
    {
        if (DisplayServer.GetName() == "headless") return;
        Capture("blast-flash");
        using var lit = GetViewport().GetTexture().GetImage();
        mat.SetShaderParameter("flash_count", 0);
        Capture("blast-baseline");
        using var dark = GetViewport().GetTexture().GetImage();
        mat.SetShaderParameter("flash_count", 1);
        var local = (GetViewport().GetFinalTransform() * blast.GetGlobalTransformWithCanvas()).AffineInverse();
        var axes = new Vector2(Cover.FlashRadius, Cover.FlashRadius * Cover.FlashDepthRatio);
        int brighter = 0, leaks = 0;
        for (int y = 0; y < lit.GetHeight(); y += 4)
        for (int x = 0; x < lit.GetWidth(); x += 4)
        {
            float change = lit.GetPixel(x, y).R - dark.GetPixel(x, y).R;
            if (change < .06f) continue;
            float d = (local * new Vector2(x + .5f, y + .5f) / axes).Length();
            if (d > 1.02f) leaks++;
            else if (d > .5f) brighter++;
        }
        Check(brighter > 100 && leaks == 0,
            $"same-frame flash visibly lights the surroundings ({brighter} samples, {leaks} leaks outside ellipse)");
    }

    private async Task CheckAlarm()
    {
        // 这条路线覆盖警报结束后仍待爆、代开失败再重试等跨帧时序，使用炸弹原生引信。
        // 当前房间的引信覆盖由 CheckRestaurantThrow 验证，短引信与即时引爆另见 CheckBombSettings。
        Throw.BombFuseSeconds = -1;
        var entrance = Player.GlobalPosition;
        var tasks = Companion.Tasks!;
        var first = Alarm.Beams.First(b => b.Enabled);
        var second = Alarm.Beams.First(b => b.Enabled && b != first);
        var spot = first.SpotGlobalPosition;
        var bounds = Throw.LandingBounds;
        Check(Chest.IsUnlocked && Chest.AllowCompanionOpen && !Chest.IsOpened && !first.ContainsSpot(entrance),
            "ordinary chest is accessible and the actual entrance is outside the light");
        CheckProjection(first);
        foreach (var light in Alarm.Beams) light.Enabled = false;
        await Frames(2);
        Check(Companion.ActiveRoamExclusions.Count == 0, "disabled patrols release their routes");

        // 检查共享避让区，再用单灯验证真实驻守和爆炸伤害。
        first.Speed = second.Speed = 0;
        second.GlobalPosition = spot;
        second.Phase = 0;
        first.Enabled = second.Enabled = true;
        var zone = first.GetChildren().OfType<SearchlightSweep>().Single();
        zone.Lights.Add(second);
        first.Enabled = false;
        Check(zone.IsActive, "one live light retains a shared exclusion");
        second.Enabled = false;
        Check(!zone.IsActive, "the last disabled light releases a shared exclusion");
        first.Enabled = true;
        Alarm.AlarmSeconds = .2f;
        Alarm.ShotInterval = 1;
        int health = Player.CurrentHealth;
        int damageEvents = 0;
        GameActor? source = null;
        void Damage(int amount, DamageSource kind, GameActor? attacker)
        {
            if (amount > 0) damageEvents++;
            if (amount > 0 && kind == DamageSource.AreaEffect) source = attacker;
        }
        Player.DamageTakenDetailed += Damage;
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, spot), "a local order may enter an active sweep");
        await Until(() => Alarm.AlarmCount > 0);
        var warned = Throw.LastTarget;
        var icon = first.GetChildren(true).OfType<FollowAndDestroy>().Single();
        Check(icon.GlobalPosition.IsEqualApprox(first.SpotGlobalPosition)
            && !second.GetChildren(true).OfType<FollowAndDestroy>().Any(),
            "only the enabled lamp shows its warning");
        Check(Alarm.LastTrigger == Companion && Alarm.AlarmCount == 1 && Throw.ShotsFired == 1
            && Throw.PendingShots == 1 && Throw.ShotsLanded == 0 && Player.CurrentHealth == health
            && warned.DistanceTo(Player.GlobalPosition) <= Throw.ScatterRadius + .1f && Scope.Contains(warned),
            "a light on Yui warns once at the player before dealing any damage");
        await Until(() => Throw.ShotsLanded == 1);
        await Frames(55);
        Check(damageEvents == 0 && AlarmEffects(Alarm).OfType<EmojiBoomEffect>().Any(),
            "a landed bomb remains armed after the alarm ends");
        await Until(() => damageEvents == 1);
        await Frames(5);
        var blast = Throw.Blasts.Single().Visual!;
        var explosion = Throw.Blasts.Single();
        Check(!explosion.ZAsRelative && explosion.ZIndex == 3 && explosion.GlobalPosition.Y > Cover.GlobalPosition.Y
            && blast.ZAsRelative && blast.ZIndex == 0, "actual InkBlast renders in front of the Z 3 mask");
        var mat = (ShaderMaterial)Cover.Material;
        var flash = mat.GetShaderParameter("flashes").AsVector4Array()[0];
        Check(!Alarm.IsAlarming && mat.GetShaderParameter("flash_count").AsInt32() == 1
            && flash.W > .85f && Cover.ToGlobal(new Vector2(flash.X, flash.Y)).DistanceTo(warned) < .1f,
            "the actual delayed detonation lights its own position after the alert expires");
        CheckFlashPixels(blast, mat);
        await Frames(11);
        float fading = mat.GetShaderParameter("flashes").AsVector4Array()[0].W;
        Check(fading > 0 && fading < flash.W, "flash fades with the live explosion");
        Check(AlarmEffects(Alarm).Any(n => n.SceneFilePath == "res://resources/effects/ScatterShadow.tscn"
            && n is CanvasItem { ZAsRelative: false, ZIndex: 1 }),
            "the native blast creates its own crater");
        Capture("blast");
        await Frames(12);
        Check(mat.GetShaderParameter("flash_count").AsInt32() == 0 && IsInstanceValid(blast)
            && blast.Progress < 1, "darkness returns while the original smoke finishes");
        Check(!IsInstanceValid(icon), "ending the alarm removes the warning while patrols continue");
        Check(Player.CurrentHealth < health && source != null && Alarm.IsAncestorOf(source)
            && Throw.LastImpact.DistanceTo(warned) < .1f, "the advertised point hits through the actual room damage source");
        await Until(() => tasks.Stage == P2TaskStage.Holding);
        await Frames(90);
        Player.DamageTakenDetailed -= Damage;
        Check(damageEvents == 1, "one Guard3 fuse deals damage only once");
        Check(Player.GlobalPosition.DistanceTo(entrance) > 1 && tasks.Active && first.ContainsSpot(Companion.GlobalPosition)
            && !Alarm.IsAlarming && Alarm.AlarmCount == 1, "knockback works and continuous exposure does not retrigger or cancel standby");

        // 暂停同伴自身的位移以精确重放跨帧位置，角色仍然在真实场景里。
        tasks.Cancel();
        Companion.SetPhysicsProcess(false);
        Companion.GlobalPosition = entrance;
        await Frames(3);
        // 灯心在警戒带附近。保留实体碰撞和家具，以修正后的实际可站位置对齐测试灯。
        first.Enabled = second.Enabled = false;
        Player.GlobalPosition = spot + first.GlobalTransform.X * (first.Radius * .66f);
        await Frames(4);
        spot = Player.GlobalPosition;
        first.GlobalPosition += spot - first.SpotGlobalPosition;
        second.GlobalPosition += spot - second.SpotGlobalPosition;
        first.Enabled = true;
        await Until(() => Alarm.AlarmCount == 2);
        warned = Throw.LastTarget;
        health = Player.CurrentHealth;
        // 以玩家经过实体碰撞修正后的实际脚点为准，不能把灯心当作散布中心。
        var playerAtWarning = Player.GlobalPosition;
        Check(Alarm.LastTrigger == Player && Throw.ShotsFired == 2 && warned.DistanceTo(playerAtWarning) <= Throw.ScatterRadius + .1f
            && Scope.Contains(warned), $"player re-entry samples around {playerAtWarning}, target {warned}, trigger {Alarm.LastTrigger?.Name}");
        Player.GlobalPosition = entrance;
        await Until(() => Throw.ShotsLanded == 2);
        // 关掉原探灯，让玩家躲过的爆炸单独照亮落点。伤害未命中也应有暖光。
        first.Enabled = false;
        var camera = _preview.Camera;
        var zoom = camera.Zoom;
        _preview.SetProcess(false);
        camera.Zoom = Vector2.One * .75f;
        camera.GlobalPosition = warned;
        camera.ForceUpdateScroll();
        await Until(() => Throw.Blasts.Count == 1);
        await Frames(6);
        Check(mat.GetShaderParameter("flash_count").AsInt32() == 1 && !Alarm.IsAlarming
            && Throw.Blasts.Single().GlobalPosition.DistanceTo(warned) < .1f,
            "a missed explosion lights the landing point even with all patrols off");
        Capture("blast-dodge");
        if (DisplayServer.GetName() != "headless")
        {
            mat.SetShaderParameter("flash_count", 0);
            Capture("blast-dodge-baseline");
            mat.SetShaderParameter("flash_count", 1);
        }
        first.Enabled = true;
        camera.Zoom = zoom;
        _preview.SetProcess(true);
        await Frames(6);
        Check(Player.CurrentHealth == health && Throw.LastImpact.DistanceTo(warned) < .1f,
            "stepping out dodges the fixed impact without retargeting");

        Throw.LandingBounds = new Rect2(Throw.ToLocal(entrance) + Vector2.One * Scope.Bounds.Size.Length(), Vector2.One);
        var stride = Vector2.Right * first.Radius * 2;
        Companion.GlobalPosition = spot - stride;
        await Frames(2);
        Companion.GlobalPosition = spot + stride;
        await Frames(2);
        Check(!first.ContainsSpot(Companion.GlobalPosition) && Alarm.AlarmCount == 3 && Alarm.LastTrigger == Companion
            && Throw.ShotsFired == 2, "a single step through the live ellipse is detected but impossible targets are skipped");
        await Until(() => !Alarm.IsAlarming);
        Throw.LandingBounds = bounds;
        Companion.GlobalPosition = spot;
        await Until(() => Throw.PendingShots == 1);
        var interrupted = AlarmEffects(Alarm).Where(n => n is EnemyThrowProjectile or LandingIndicator).ToArray();

        // 另一间同场景房间有独立的名字、父级变换、灯与箱。测试高速灯单帧到端点折返。
        var parent = new Node2D { Rotation = .31f, Scale = new Vector2(1.15f, .9f) };
        AddChild(parent);
        parent.GlobalPosition = Scope.ToGlobal(Scope.Bounds.End + Scope.Bounds.Size);
        var copy = GD.Load<PackedScene>(Room.SceneFilePath).Instantiate<Node2D>();
        copy.Name = "RotatedCopy";
        var other = copy.GetChildren().OfType<SearchlightAlarm>().Single();
        var otherThrow = (AlarmThrowAttack)other.Attack!;
        otherThrow.ThrowZIndex = Throw.ThrowZIndex + 1;
        var fast = other.Beams[0];
        foreach (var light in other.Beams) light.Enabled = light == fast;
        fast.Name = "ReturningLamp";
        fast.Speed = fast.Phase = 0;
        fast.Radius = fast.TravelOffset.Length() * .1f;
        other.Player = Player;
        parent.AddChild(copy);
        // 在副本的实际入口测试高速折返。保留场景里的家具和碰撞体，让灯路经过安全站位。
        Player.GlobalPosition = copy.ToGlobal(Room.ToLocal(entrance));
        fast.GlobalPosition += Player.GlobalPosition - fast.ToGlobal(fast.TravelOffset * .5f);
        await Frames(3);
        Check(!Alarm.Active && !Alarm.IsAlarming && Throw.PendingShots == 0 && Alarm.LastTrigger == null
            && interrupted.Length == 2 && interrupted.All(n => !IsInstanceValid(n))
            && other.Active && other.AlarmCount == 0 && !fast.ContainsSpot(Player.GlobalPosition),
            "changing rooms clears the old warning and does not copy contact history");
        fast.Speed = fast.TravelOffset.Length() * 2 * Engine.PhysicsTicksPerSecond;
        await Frames(2);
        var transformedShot = AlarmEffects(other).OfType<EnemyThrowProjectile>().Single();
        var transformedMark = AlarmEffects(other).OfType<LandingIndicator>().Single();
        Check(!transformedMark.ZAsRelative && transformedMark.ZIndex == otherThrow.ThrowZIndex
            && transformedShot.ZIndex == transformedMark.ZIndex, "the second room applies its own flight layer to the warning");
        Check(other.AlarmCount == 1 && otherThrow.PendingShots == 1 && !fast.ContainsSpot(Player.GlobalPosition)
            && transformedMark.GlobalPosition.DistanceTo(otherThrow.LastTarget) < .1f
            && transformedShot.TargetPosition.DistanceTo(otherThrow.LastTarget) < .1f
            && otherThrow.ToLocal(transformedShot.LaunchPosition).DistanceTo(otherThrow.ToLocal(otherThrow.LastTarget) + otherThrow.LaunchOffset) < .1f
            && other.Scope!.Contains(otherThrow.LastTarget) && !Scope.Contains(otherThrow.LastTarget),
            "moving light detects a complete out-and-back sweep between two clear samples on a transformed parent");
        parent.QueueFree();
        foreach (var light in Alarm.Beams) light.Enabled = false;
        Player.GlobalPosition = entrance;
        Companion.GlobalPosition = entrance;
        await Frames(70);
        Check(!IsInstanceValid(other) && Alarm.Active && Throw.ShotsLanded == 2 && Player.CurrentHealth == health,
            "unloading mid-warning cannot hit a re-entered room");

        // 先让 Yui 代开。有效奖励已选定，但测试场景故意不能生成领取物，玩家修复后重试。
        var production = Chest.RewardProfile!;
        var invalid = new PackedScene();
        var blank = new Node2D();
        invalid.Pack(blank);
        blank.Free();
        Chest.RewardProfile = new ChestRewardProfile
        {
            ProfileId = "alarm_retry", BaseRareChance = 0, PickupScene = invalid,
            CoinScene = production.CoinScene, Presentation = production.Presentation,
            Entries = new() { production.Entries.First(e => e.Rarity == RewardRarity.Common && e.Reward is ExperienceRewardDefinition) }
        };
        int starts = 0, opens = 0, drops = 0;
        Chest.OpeningStarted += _ => starts++;
        Chest.Opened += () => opens++;
        Chest.DropSpawned += _ => drops++;
        var skills = tasks.Skills!;
        skills.AllowLoadoutChanges = true;
        Check(skills.EquipSlot(0, skills.SupportSkills.Single(s => s.Handler is P2IntrusionSkillHandler).SkillId),
            "enable delegation on the production companion");
        var target = Chest.GetChildren().OfType<CompanionChestTarget>().Single();
        Player.GlobalPosition = Chest.GetChildren().OfType<Area2D>().Single()
            .GetChildren().OfType<CollisionShape2D>().Single().GlobalPosition;
        Companion.GlobalPosition = target.Point;
        Companion.SetPhysicsProcess(true);
        first.GlobalPosition = Player.GlobalPosition;
        first.Phase = 0;
        first.Enabled = true;
        Alarm.AlarmSeconds = 5;
        Check(tasks.TryCommand(P2TaskKind.OpenChest, target: target), "the specified red-light chest accepts Yui's order");
        await Until(() => starts == 1 && Throw.PendingShots > 0);
        Check(!Alarm.Completed && !Chest.IsOpened && !Chest.TryUnlockAndOpen(Player),
            "opening acceptance keeps patrols alive and rejects duplicate requests");
        await Until(() => !tasks.Active && !Chest.IsOpening);
        var selected = Chest.SelectedReward;
        Check(selected != null && !Chest.IsOpened && drops == 0 && opens == 0 && Chest.CanInteract(Player)
            && Alarm.IsAlarming && Throw.PendingShots > 0, "failed delivery preserves both the hazard and the selected reward");
        int fired = Throw.ShotsFired, landed = Throw.ShotsLanded;
        Chest.RewardProfile.PickupScene = production.PickupScene;
        Chest.Interact(Player);
        Check(Chest.IsOpened && ReferenceEquals(selected, Chest.SelectedReward) && opens == 1 && drops == 1
            && Alarm.Completed && !Alarm.Active && !Alarm.IsAlarming && Throw.PendingShots == 0
            && !zone.IsActive && !Chest.TryOpen(Player), "actual retry pays once and immediately retires warnings and exclusions");
        Player.GlobalPosition = Scope.ToGlobal(Scope.Bounds.End + Vector2.One * 500);
        await Frames(3);
        Player.GlobalPosition = entrance;
        await Frames(160);
        Check(!Alarm.Active && Alarm.Completed && Throw.ShotsFired == fired && Throw.ShotsLanded == landed
            && Player.CurrentHealth == health && opens == 1 && drops == 1,
            "finished room stays safe on re-entry beyond all remaining deadlines");
    }
}
