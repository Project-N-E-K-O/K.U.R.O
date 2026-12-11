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
        var room=GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_03.tscn").Instantiate<Node2D>();
        var manager=room.GetNode<EnemySpawnManager>("EnemySpawnManager_BaseWave1_type1");
        room.RemoveChild(manager);room.Free();
        var variants=manager.EnemyVariants;
        Check(variants.Count==2 && variants.All(v=>v.Scene!=null && v.Overrides.Count==1
            && v.Overrides[0].TargetPath.IsEmpty && v.Overrides[0].Property=="Speed" && v.Overrides[0].Value.AsDouble()==0),
            "both authored challenge 03 candidates independently override root Speed to zero");
        Check(!ReferenceEquals(variants[0].Overrides[0],variants[1].Overrides[0]),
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
        for(int i=0;i<variants.Count;i++)
        {
            var variant=variants[i];var baseline=variant.Scene!.Instantiate<GameActor>();
            float original=baseline.Speed;baseline.Free();
            Check(original==250,$"candidate {i+1} source scene retains Speed=250");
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
        foreach(var variant in variants)
        {
            var unchanged=variant.Scene!.Instantiate<GameActor>();
            Check(unchanged.Speed==250,"spawning overrides does not mutate the original packed scene");unchanged.Free();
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
