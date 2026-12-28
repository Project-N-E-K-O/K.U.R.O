using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Controllers;
using Kuros.Core;

public partial class ChallengeRoomProbe
{
    private async Task SpawnVariantRules()
    {
        var room=GD.Load<PackedScene>("res://scenes/tests/BarrageCorridorFixture.tscn").Instantiate<Node2D>();
        var manager=room.GetNode<EnemySpawnManager>("EnemySpawnManager_BaseWave1_type1");
        room.RemoveChild(manager);room.Free();
        var variants=manager.EnemyVariants;
        Check(variants.Count==2 && variants.All(v=>v.Scene!=null
            && v.Overrides.Single(o => o.TargetPath.IsEmpty && o.Property=="Speed").ResolveValue().AsDouble()==0
            && v.Overrides.Single(o => o.TargetPath.IsEmpty && o.Property=="ScoreValue").ResolveValue().AsDouble()==0),
            "both barrage fixture candidates independently override root Speed to zero");
        Check(!variants[0].Overrides.Intersect(variants[1].Overrides).Any(),
            "the two candidates retain independently editable override resources");
        Check(manager.GetConfiguredEnemyScenes().SequenceEqual(variants.Select(v=>v.Scene!)),
            "challenge eligibility sees the same variant-only enemy pool as spawning");
        var probe=GD.Load<PackedScene>("res://scenes/tests/ChallengeProbeEnemy.tscn");
        manager.EnemyScenes.Add(probe);
        Check(manager.GetConfiguredEnemyScenes().SequenceEqual(variants.Select(v=>v.Scene!)),
            "configured variants take priority over the legacy scene list in eligibility queries");
        manager.EnemyScenes.Clear();
        var blank=new PackedScene();var effect=new Node2D();blank.Pack(effect);effect.Free();
        manager.SpawnBackEffectScene=blank;manager.SpawnFrontEffectScene=blank;
        manager.EnemyAppearDelay=0;manager.EnableSmartSpawnPlacement=false;
        _world.AddChild(manager);
        var enemies=new List<GameActor>();
        int[] sourceSpeeds = { 200, 250 }; // WaiterA、Guard3
        for(int i=0;i<variants.Count;i++)
        {
            var variant=variants[i];var baseline=variant.Scene!.Instantiate<GameActor>();
            float original=baseline.Speed;baseline.Free();
            Check(original==sourceSpeeds[i],$"candidate {i+1} source scene retains Speed={sourceSpeeds[i]}");
            var enemy=(GameActor)manager.SpawnEnemy(variant.Scene,new Vector2(15000+i*2000,12000),i,variant.Overrides.ToArray())!;
            enemies.Add(enemy);
            Check(enemy.IsNodeReady() && enemy.Speed==0,$"candidate {i+1} has Speed=0 after its actual _Ready");
        }
        await Frames(4);
        Check(enemies.All(e=>e.Speed==0),"both real enemy types retain zero speed after processing");
        foreach(var enemy in enemies)enemy.QueueFree();enemies.Clear();await Frames(4);
        manager.EnemySpawned+=(enemy,_)=>enemies.Add((GameActor)enemy);
        Check(await manager.SpawnForWaveAsync() && enemies.Count==manager.SpawnCount && enemies.All(e=>e.Speed==0),
            "the authored random simultaneous wave applies overrides to every spawned enemy");
        foreach(var enemy in enemies)enemy.QueueFree();await Frames(4);
        for(int i=0;i<variants.Count;i++)
        {
            var unchanged=variants[i].Scene!.Instantiate<GameActor>();
            Check(unchanged.Speed==sourceSpeeds[i],"spawning overrides does not mutate the original packed scene");unchanged.Free();
        }
        manager.QueueFree();await Frames(4);

        var legacy=new EnemySpawnManager{Name="LegacyVariantProbe",EnableTrigger=false,EnemyScene=probe};_world.AddChild(legacy);
        Check(legacy.GetConfiguredEnemyScenes().Count==1 && legacy.GetConfiguredEnemyScenes()[0]==probe,
            "empty variants preserve the legacy single-scene pool");
        var normal=(GameActor)legacy.SpawnEnemy(probe,new Vector2(20000,12000),0)!;
        Check(normal.Speed==100,"legacy spawn overload keeps the authored speed");normal.QueueFree();
        var health=(GameActor)legacy.SpawnEnemy(probe,new Vector2(21000,12000),1,
            new[]{new EnemyPropertyOverride{Property="MaxHealth",Value=37}})!;
        Check(health.MaxHealth==37 && health.CurrentHealth==37,"overrides run before _Ready initializes dependent health");
        health.QueueFree();legacy.QueueFree();await Frames(4);
    }
}
