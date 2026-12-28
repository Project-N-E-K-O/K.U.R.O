using System;
using System.Linq;
using Godot;
using Kuros.Fx;
using Kuros.Environments;
using Kuros.Items;
using Kuros.Items.World;

/// <summary>独立运行的三档破坏反馈检查，不挂载正式关卡。</summary>
public partial class DestroySmokeProbe : Node2D
{
    private int _checks;
    private void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
        _checks++;
        GD.Print("[DestroySmokeProbe] PASS " + label);
    }
    private static int DebrisTotal(DestroySmokeEffect effect) => effect.SelectedLitterParts
        .OfType<GpuParticles2D>().Where(p => p.Visible).Sum(p => p.Amount);
    private static bool OriginalSize(DestroySmokeEffect effect) => effect.SelectedLitterParts
        .OfType<GpuParticles2D>().All(p => p.Scale == new Vector2(10, 10)
            && p.ProcessMaterial is ParticleProcessMaterial m && m.ScaleMin == 0 && m.ScaleMax == .5f);

    private static bool UpwardArcs(DestroySmokeEffect effect)
    {
        foreach (var p in effect.SelectedLitterParts.OfType<GpuParticles2D>().Where(p => p.Visible))
        {
            var m = (ParticleProcessMaterial)p.ProcessMaterial;
            var localUp = new Vector2(m.Direction.X, m.Direction.Y).Normalized();
            if (!p.GlobalTransform.BasisXform(localUp).Normalized().IsEqualApprox(Vector2.Up)
                || m.Spread > 85 || m.Gravity.Y <= 0 || m.DampingMin != 0 || m.DampingMax != 0)
                return false;
            var launch = new Vector2(m.EmissionBoxExtents.X, m.EmissionBoxExtents.Y) * p.Scale.Abs() * 2;
            if (launch.Length() > 15) return false;
            // 覆盖锥形两侧与正上方、最慢与最快初速度；上升后需在寿命内下落回起点高度。
            foreach (float angle in new[] { -m.Spread, 0, m.Spread })
                foreach (float speed in new[] { m.InitialVelocityMin, m.InitialVelocityMax })
                {
                    Vector2 velocity = p.GlobalTransform.BasisXform(localUp.Rotated(Mathf.DegToRad(angle)) * speed);
                    if (velocity.Y >= 0) return false;
                    double peakTime = -velocity.Y / m.Gravity.Y;
                    if (peakTime <= 0 || peakTime * 2 >= p.Lifetime) return false;
                }
        }
        return true;
    }

    public override async void _Ready()
    {
        try
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var world = new Node2D { Name = "World", Position = new Vector2(45, 70), Scale = new Vector2(1.25f, .8f) };
            AddChild(world);
            var scene = GD.Load<PackedScene>("res://shaders/destroy_somke.tscn");
            var source = new Node2D { Position = new Vector2(210, 190), Scale = new Vector2(-1.5f, .7f), Rotation = .15f };
            world.AddChild(source);
            var visual = new Sprite2D { Texture = new GradientTexture2D { Width = 200, Height = 120 }, Offset = new Vector2(35, -25) };
            source.AddChild(visual);
            Rect2 sourceWorld = visual.GlobalTransform * visual.GetRect();
            var small = scene.Instantiate<DestroySmokeEffect>(); small.AutoFree = false;
            DestructionVisuals.Configure(small, source, visual, ThrowableTier.Small);
            DestructionVisuals.PlaceAndAdd(small, world, source.GlobalPosition);
            Check(small.GlobalPosition.IsEqualApprox(source.GlobalPosition), "Ready前最终定位，支持父级变换");
            Check(small.GetNode<GpuParticles2D>("Sparks").GlobalPosition.DistanceTo(sourceWorld.GetCenter()) < .01f,
                "中心保留主体偏移、翻转、缩放与旋转");
            var top = scene.Instantiate<DestroySmokeEffect>(); top.TopLevel = true;
            DestructionVisuals.PlaceAndAdd(top, world, new Vector2(760, 210));
            Check(top.GlobalPosition.IsEqualApprox(new Vector2(760, 210)), "TopLevel不重复转换父级坐标");

            var medium = scene.Instantiate<DestroySmokeEffect>(); medium.AutoFree = false;
            medium.ConfigureDestructionTier(ThrowableTier.Medium);
            medium.ConfigureDestruction(new Rect2(500, 200, 400, 220));
            DestructionVisuals.PlaceAndAdd(medium, this, Vector2.Zero);
            var large = scene.Instantiate<DestroySmokeEffect>(); large.AutoFree = false;
            large.ConfigureDestructionTier(ThrowableTier.Large);
            large.ConfigureDestruction(new Rect2(600, 150, 1200, 150));
            DestructionVisuals.PlaceAndAdd(large, this, Vector2.Zero);
            var effects = new[] { small, medium, large };
            var counts = new[] { 3, 5, 7 }; var smokeCounts = new[] { 3, 4, 5 };
            var lives = new[] { .35, .6, .9 };
            for (int i = 0; i < effects.Length; i++)
            {
                var effect = effects[i];
                Check(DebrisTotal(effect) == counts[i], $"等级{i+1}碎片总数精确为{counts[i]}");
                Check(effect.GetNode<GpuParticles2D>("LargeSmoke").Amount == smokeCounts[i], $"等级{i+1}烟雾总数精确为{smokeCounts[i]}");
                Check(Math.Abs(effect.GetNode<GpuParticles2D>("LargeSmoke").Lifetime - lives[i]) < .001, $"等级{i+1}烟雾寿命按档读取");
                Check(OriginalSize(effect), $"等级{i+1}保留原节点Scale及材质随机尺寸区间");
                Check(UpwardArcs(effect), $"等级{i+1}从中心向上发散，越过顶点后在寿命内回落");
                bool stable = true;
                for (int repeat = 0; repeat < 16; repeat++)
                {
                    effect.ConfigureDestruction(new Rect2(0, 0, repeat % 2 == 0 ? 20 : 5000, repeat % 2 == 0 ? 4000 : 10));
                    effect.ReRandomizeDisplay();
                    stable &= DebrisTotal(effect) == counts[i] && OriginalSize(effect)
                        && effect.GetNode<GpuParticles2D>("LargeSmoke").Amount == smokeCounts[i];
                }
                Check(stable, $"等级{i+1}多次随机和极端美术面积不改变总数与碎片尺寸");
            }
            var sm = (ParticleProcessMaterial)small.GetNode<GpuParticles2D>("LargeSmoke").ProcessMaterial;
            var mm = (ParticleProcessMaterial)medium.GetNode<GpuParticles2D>("LargeSmoke").ProcessMaterial;
            var lm = (ParticleProcessMaterial)large.GetNode<GpuParticles2D>("LargeSmoke").ProcessMaterial;
            Check(sm.EmissionBoxExtents.Length() < mm.EmissionBoxExtents.Length()
                && mm.EmissionBoxExtents.Length() < lm.EmissionBoxExtents.Length(), "低档烟雾范围更集中");
            Check(effects.All(e => e.GetNode<GpuParticles2D>("LargeSmoke").ProcessMaterial is ParticleProcessMaterial m
                && m.RadialVelocityMin > 0 && m.RadialVelocityMax > m.RadialVelocityMin),
                "烟雾沿径向向外散开，速度随机而非挤回中心");
            Check(sm.GetInstanceId() != lm.GetInstanceId(), "实例材质独立");
            var color = lm.Color; sm.Color = Colors.Red;
            Check(lm.Color == color, "一个实例调色不污染另一实例");
            for (int i = 0; i < effects.Length; i++)
            {
                var sparks = effects[i].GetNode<GpuParticles2D>("Sparks");
                var material = (ParticleProcessMaterial)sparks.ProcessMaterial;
                Check(sparks.Amount == counts[i] && Math.Abs(sparks.Lifetime - (.35 + i * .05)) < .001,
                    $"Sparks等级{i+1}按档配置数量与寿命");
                Check(Mathf.IsEqualApprox(material.ScaleMin, .8f) && Mathf.IsEqualApprox(material.ScaleMax, 2),
                    $"Sparks等级{i+1}材质随机尺寸保持0.8到2");
                float minSpeed = material.RadialVelocityMin, maxSpeed = material.RadialVelocityMax;
                var originalScale = sparks.Scale;
                sparks.Scale = Vector2.One; effects[i].ReRandomizeDisplay();
                Check(material.InitialVelocityMin == 0 && material.InitialVelocityMax == 0
                    && minSpeed > 0 && material.RadialVelocityMin == minSpeed && material.RadialVelocityMax == maxSpeed,
                    $"Sparks等级{i+1}改变节点缩放不放大世界运动速度");
                sparks.Scale = originalScale; effects[i].ReRandomizeDisplay();
            }
            var sparkOverride = scene.Instantiate<DestroySmokeEffect>();
            sparkOverride.SparkCount = 2; sparkOverride.SparkLifetime = .6f;
            AddChild(sparkOverride);
            Check(sparkOverride.GetNode<GpuParticles2D>("Sparks").Amount == 2
                && Math.Abs(sparkOverride.GetNode<GpuParticles2D>("Sparks").Lifetime - .6) < .001,
                "根节点显式配置仍能覆盖Sparks档位值");
            Check(!small.GetNode<Sprite2D>("ImpactFlash").Texture.ResourcePath.Contains("SmashEffect"), "闪形不使用地板裂痕素材");

            // 三种实际家具入口；构筑改变有效投掷档位后，视觉仍用原始ThrowTier。
            var paths = new[] { "Furniture_B_garbageCanA", "Furniture_C_tableSquareA", "Furniture_B_sofaA" };
            DestroySmokeEffect? lastFurnitureEffect = null;
            for (int i = 0; i < paths.Length; i++)
            {
                var item = GD.Load<PackedScene>($"res://scenes/items/{paths[i]}.tscn").Instantiate<RigidBodyWorldItemEntity>();
                world.AddChild(item); item.Position = new Vector2(350 + i*200, 420);
                item.Modifiers = item.Modifiers with { TierShift = i == 0 ? 2 : -2 };
                int before = world.GetChildren().OfType<DestroySmokeEffect>().Count();
                item.RequestDestroy();
                var fx = world.GetChildren().OfType<DestroySmokeEffect>().Last(); lastFurnitureEffect = fx;
                Check(world.GetChildren().OfType<DestroySmokeEffect>().Count() == before + 1
                    && (int)fx.ResolvedTier == i+1 && DebrisTotal(fx) == counts[i]
                    && fx.GetNode<GpuParticles2D>("LargeSmoke").Amount == smokeCounts[i],
                    $"实际家具{i+1}自动读取原始ThrowTier，构筑修饰不改变表现档位");
            }
            var wallRoot = GD.Load<PackedScene>("res://scenes/environments/HorIntWalll_Normal_Destroyable.tscn").Instantiate<Node2D>();
            world.AddChild(wallRoot);
            var wall = wallRoot.GetNode<DestructibleWall>("DestructibleWall");
            int beforeWall = world.GetChildren().OfType<DestroySmokeEffect>().Count();
            wall.PlayDestroyEffects(); wall.PlayDestroyEffects();
            var wallFx = world.GetChildren().OfType<DestroySmokeEffect>().Last();
            Check(world.GetChildren().OfType<DestroySmokeEffect>().Count() == beforeWall + 1
                && wallFx.ResolvedTier == ThrowableTier.Large && DebrisTotal(wallFx) == 7
                && wallFx.GetNode<GpuParticles2D>("LargeSmoke").Amount == 5, "隔断可显式选大型档且只生成一次");

            var off = scene.Instantiate<DestroySmokeEffect>();
            off.ShowDebris = false; off.ShowSparks = false; off.ShowLargeSmoke = false; off.ShowImpactFlash = false;
            AddChild(off);
            Check(off.GetChildren().OfType<GpuParticles2D>().All(p => !p.Emitting), "关闭的层不发射粒子");
            await ToSignal(GetTree().CreateTimer(2), SceneTreeTimer.SignalName.Timeout);
            Check(!GodotObject.IsInstanceValid(off) && !GodotObject.IsInstanceValid(lastFurnitureEffect), "关闭及完整播放均自动回收");
            Check(GodotObject.IsInstanceValid(small), "AutoFree=false保留实例");
            small.ReRandomizeDisplay();
            Check(small.IsProcessing() && DebrisTotal(small) == 3, "保留实例重播仍严格按档计数");
            GD.Print($"[DestroySmokeProbe] COMPLETE {_checks} checks"); GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PushError("[DestroySmokeProbe] FAIL " + exception); GetTree().Quit(1);
        }
    }
}
