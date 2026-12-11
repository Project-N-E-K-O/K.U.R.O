using System;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Kuros.Core;
using Kuros.Fx;
using Kuros.Items;
using Kuros.Items.World;

/// <summary>使用真实家具/武器场景，回归近距离直击、贯穿扫描和实际落点的击退请求。</summary>
public partial class ThrowKnockbackProbe : Node2D
{
    private int _checks;
    private bool _isolated;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public override void _EnterTree()
    {
        _isolated=OS.GetEnvironment("APPDATA").Replace('\\','/').Contains("/.godot/throw-knockback-check/",StringComparison.OrdinalIgnoreCase);
        if (!_isolated) return;
        if (GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is {} enemies) enemies.EnemySceneDirs=new();
        if (GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is {} particles) particles.ScenesToWarm=new();
    }

    public override async void _Ready()
    {
        if (!_isolated) { GD.PushError("Use RunThrowKnockbackChecks.ps1 to isolate normal save data.");GetTree().Quit(1);return; }
        try
        {
            await Frame(); // 等主场景入树完成后再触发真实伤害事件和飘字。
            var weapon=GD.Load<ItemDefinition>("res://resources/items/Weapon_Throw_Briefcase.tres");
            var paths=new[]{"res://scenes/items/Furniture_B_counterA.tscn","res://scenes/items/Furniture_B_CounterB.tscn",weapon.WorldScenePath};
            foreach (var path in paths)
            {
                foreach (float direction in new[]{1f,-1f})
                {
                    await Direct(path,direction,50,direction*400);
                    await Direct(path,direction,900,direction*400);
                    await Direct(path,direction,50,0); // 停止/速度清零后仍保留本次投掷方向。
                    await Direct(path,direction,50,-direction*400); // 碰撞时速度优先于旧的出手速度。
                    await Scan(path,direction,landing:false);
                    if (path!=weapon.WorldScenePath) await Scan(path,direction,landing:true);
                }
            }
            await ForcedMovementGate(paths[0]);
            await ToSignal(GetTree().CreateTimer(1.5),SceneTreeTimer.SignalName.Timeout);
            GD.Print($"[ThrowKnockbackProbe] COMPLETE {_checks} checks");GetTree().Quit();
        }
        catch (Exception error) { GD.PushError("[ThrowKnockbackProbe] FAIL "+error);GetTree().Quit(1); }
    }

    private void Check(bool condition,string message)
    { if (!condition) throw new InvalidOperationException(message);_checks++;GD.Print("[ThrowKnockbackProbe] PASS "+message); }
    private static void SetVelocity(RigidBodyWorldItemEntity item,float velocity)
        => typeof(RigidBodyWorldItemEntity).GetField("_throwHorizontalVelocity",Private)!.SetValue(item,velocity);
    private static void Invoke(RigidBodyWorldItemEntity item,string method,params object?[] args)
        => typeof(RigidBodyWorldItemEntity).GetMethod(method,Private)!.Invoke(item,args);

    private (Node2D Fixture,RigidBodyWorldItemEntity Item,GameActor Owner) Fixture(string path,float direction)
    {
        var fixture=new Node2D();AddChild(fixture);
        var owner=Actor(fixture,Vector2.Zero,false);owner.RemoveFromGroup("enemies");
        typeof(GameActor).GetProperty(nameof(GameActor.FacingRight))!.SetValue(owner,direction<0);
        var item=GD.Load<PackedScene>(path).Instantiate<RigidBodyWorldItemEntity>();
        // 本专项验证物体命中，不运行销毁美术预热（公文包开箱的ExitTree会额外生成展示特效）。
        item.ItemDefinition=(ItemDefinition)item.ItemDefinition!.Duplicate();item.ItemDefinition.EffectEntries=new();
        item.Position=new Vector2(direction*800,0); // 根节点在近距离敌人的另一侧，与实际飞行体脱离。
        item.KnockbackDistance=120;item.KnockbackDuration=.24f;item.StopOnHit=false;item.ShowThrowPenetrationDebug=false;
        item.LastDroppedBy=owner;fixture.AddChild(item);item.SetPhysicsProcess(false);item.SetProcess(false);
        item.GetNode<RigidBody2D>(item.RigidBodyPath).GlobalPosition=Vector2.Zero;
        item.GetNode<Area2D>(item.HitboxAreaPath).GlobalPosition=Vector2.Zero;
        SetVelocity(item,direction*400);
        return (fixture,item,owner);
    }

    private static GameActor Actor(Node parent,Vector2 position,bool withHitArea)
    {
        var actor=new GameActor{Position=position,MaxHealth=10000,CollisionLayer=0,CollisionMask=0,DamageMergeWindow=0};
        actor.AddToGroup("enemies");
        if (withHitArea)
        {
            var area=new Area2D{Name="HitArea",CollisionLayer=1,CollisionMask=0,Monitoring=false};
            area.AddChild(new CollisionShape2D{Shape=new CircleShape2D{Radius=8}});actor.AddChild(area);
        }
        parent.AddChild(actor);return actor;
    }

    private void CheckRequest(GameActor actor,float expected,string context)
    {
        Check(actor.CurrentHealth<actor.MaxHealth,context+": damage still settles");
        bool exists=actor.TryConsumeKnockbackRequest(out var direction,out float distance,out float duration,.2f);
        Check(exists && direction.IsEqualApprox(new Vector2(expected,0)),context+": correct horizontal knockback");
        Check(Mathf.IsEqualApprox(distance,120) && Mathf.IsEqualApprox(duration,.24f),context+": distance and duration preserved");
    }

    private async Task Direct(string path,float direction,float targetX,float impactX)
    {
        var (fixture,item,owner)=Fixture(path,direction);
        var actor=Actor(fixture,new Vector2(direction*targetX,0),false);
        Invoke(item,"TryDealImpactDamage",actor,new Vector2(impactX,500));
        CheckRequest(actor,impactX==0?direction:Mathf.Sign(impactX),$"{item.Name} direct target={direction*targetX} speed={impactX} ownerFacesRight={owner.FacingRight}");
        fixture.QueueFree();await Frame();
    }

    private async Task Scan(string path,float direction,bool landing)
    {
        var (fixture,item,_)=Fixture(path,direction);
        var origin=landing?new Vector2(1000,0):Vector2.Zero;
        item.GetNode<RigidBody2D>(item.RigidBodyPath).GlobalPosition=origin;
        item.GetNode<Area2D>(item.HitboxAreaPath).GlobalPosition=origin;
        float[] offsets=landing?new[]{-50f,0f,50f}:new[]{direction*25,direction*70};
        var targets=Array.ConvertAll(offsets,x=>Actor(fixture,origin+new Vector2(x,0),true));
        await ToSignal(GetTree(),SceneTree.SignalName.PhysicsFrame);await Frame();
        if (landing) Invoke(item,"DealDamageOnLanding");
        else Invoke(item,"DealDamageAlongThrowPath",new Vector2(direction*400,0));
        for (int i=0;i<targets.Length;i++)
            CheckRequest(targets[i],landing && offsets[i]!=0?Mathf.Sign(offsets[i]):direction,
                $"{item.Name} {(landing?"landing":"penetration")} offset={offsets[i]}");
        fixture.QueueFree();await Frame();
    }

    private async Task ForcedMovementGate(string path)
    {
        var (fixture,item,_)=Fixture(path,1);
        var immune=Actor(fixture,new Vector2(50,0),false);immune.ActiveImmunities=ImmunityFlags.ForcedMovement;
        Invoke(item,"TryDealImpactDamage",immune,new Vector2(400,0));
        Check(immune.CurrentHealth<immune.MaxHealth && !immune.TryConsumeKnockbackRequest(out _,out _,out _,.2f),
            "forced-movement immunity remains enforced by GameActor while damage still settles");
        var stationary=Actor(fixture,new Vector2(-50,0),false);SetVelocity(item,0);
        Invoke(item,"ApplyKnockback",stationary,Vector2.Zero,null);
        Check(!stationary.TryConsumeKnockbackRequest(out _,out _,out _,.2f),"missing flight direction does not force arbitrary rightward knockback");
        fixture.QueueFree();await Frame();
    }
    private async Task Frame() => await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
}
