using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Environments;
using Kuros.Systems.Loot;

public partial class ChallengeRoomProbe
{
    private async Task ChestVisualRules()
    {
        var scene=GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn");
        var chest=scene.Instantiate<RewardChest>();
        var sprite=chest.GetNode<AnimatedSprite2D>("Visual/AnimatedSprite2D");
        var frames=sprite.SpriteFrames;
        Check(frames.GetFrameCount("idle")==1 && frames.GetFrameTexture("idle",0).ResourcePath.EndsWith("unlock_0010.png"),
            "idle uses only frame 0010");
        Check(frames.GetAnimationLoop("proximity") && Enumerable.Range(0,frames.GetFrameCount("proximity"))
            .Select(i=>frames.GetFrameTexture("proximity",i).ResourcePath).Distinct().Count()==2,
            "proximity preserves the authored two-texture sequence and timing");
        int unlockCount=frames.GetFrameCount("unlock");
        Check(unlockCount>=15 && !frames.GetAnimationLoop("unlock")
            && Enumerable.Range(0,15).All(i=>Enumerable.Range(0,unlockCount)
                .Any(j=>frames.GetFrameTexture("unlock",j).ResourcePath.EndsWith($"unlock_{i:0000}.png"))),
            "unlock preserves all authored animation frames including the four new opening frames");
        Vector2 authoredOffset=sprite.Offset,authoredScale=sprite.Scale;
        _player.Position=new Vector2(3000,0);_world.AddChild(chest);await Delay(.1);
        Check(!chest.IsUnlocked && sprite.Animation=="idle" && !sprite.IsPlaying(),"locked distant chest is static frame 0010");
        _player.Position=Vector2.Zero;await Delay(.1);
        Check(sprite.Animation=="proximity" && sprite.IsPlaying() && !chest.CanInteract(_player),
            "real player overlap starts proximity animation without unlocking interaction");
        int changes=0;sprite.FrameChanged+=()=>changes++;
        await Delay(1.1);
        Check(changes>=2,"proximity advances repeatedly rather than restarting at frame zero every update");
        _player.Position=new Vector2(3000,0);await Delay(.1);
        Check(sprite.Animation=="idle" && !sprite.IsPlaying(),"leaving the actual interaction area restores static frame 0010");
        _player.Position=Vector2.Zero;await Delay(.1);
        var seen=new HashSet<int>();
        sprite.FrameChanged+=()=>{if(sprite.Animation=="unlock")seen.Add(sprite.Frame);};
        chest.Unlock();seen.Add(sprite.Frame);
        Check(chest.IsUnlocked && !chest.IsOpened && sprite.Animation=="unlock" && sprite.Frame==0,
            "Unlock starts one full animation without granting the reward");
        await Delay(.25);
        int before=sprite.Frame;chest.Unlock();
        Check(before>0 && sprite.Frame==before,"repeated Unlock does not restart the full sequence");
        GetTree().Paused=true;await Delay(.2);
        Check(sprite.Frame==before,"game pause also pauses the chest sequence");GetTree().Paused=false;
        _player.Position=new Vector2(3000,0);await Delay(.1);
        Check(sprite.Animation=="unlock" && sprite.IsPlaying(),"leaving range cannot interrupt unlock playback");
        _player.Position=Vector2.Zero;await Delay(.1);
        Check(sprite.Animation=="unlock" && sprite.IsPlaying(),"reentering range cannot replace unlock with proximity");

        var dropScene=new PackedScene();var blank=new Node2D{Name="ChestVisualProbeDrop"};dropScene.Pack(blank);blank.Free();
        chest.RewardProfile=null;
        chest.LootTable=new LootDropTable{Pools=new[]{new LootDropPool{
            Presentation=new LootDropPresentation{Animate=false,LandingCollisionMask=0},
            Entries=new[]{new LootDropEntry{Content=new SceneLootContent{Scene=dropScene}}}}}};
        Check(chest.TryOpen(_player) && !chest.TryOpen(_player) && !chest.IsEnabled,
            "claiming during unlock still generates one reward and releases interaction focus");
        Check(sprite.Animation=="unlock" && sprite.IsPlaying(),"claiming a reward does not cut off the unlock sequence");
        for(int i=0;i<200 && sprite.IsPlaying();i++)await Delay(.02);
        Check(seen.OrderBy(i=>i).SequenceEqual(Enumerable.Range(0,unlockCount)),"all authored frames actually play through");
        Check(sprite.Animation=="unlock" && !sprite.IsPlaying() && sprite.Frame==unlockCount-1 && chest.IsOpened,
            "finished sequence holds the authored last opening frame rather than closing the lid");
        Check(sprite.Offset==authoredOffset && sprite.Scale==authoredScale,"playback preserves authored sprite placement and scale");
        chest.Unlock();await Delay(.1);
        Check(sprite.Animation=="unlock" && sprite.Frame==unlockCount-1 && !sprite.IsPlaying(),"opened chest cannot restart unlock or proximity");
        chest.QueueFree();
        foreach(var node in _world.GetChildren().Where(n=>n.Name.ToString().StartsWith("ChestVisualProbeDrop")))node.QueueFree();
        await Frames(3);

        var ready=scene.Instantiate<RewardChest>();ready.StartsLocked=false;_world.AddChild(ready);await Delay(.1);
        var readySprite=ready.GetNode<AnimatedSprite2D>("Visual/AnimatedSprite2D");
        Check(ready.IsUnlocked && readySprite.Animation=="idle" && !readySprite.IsPlaying(),
            "a chest authored as already unlocked does not replay an unlock transition on load");
        ready.QueueFree();await Frames(3);
        var early=scene.Instantiate<RewardChest>();int unlockSignals=0;early.Unlocked+=()=>unlockSignals++;
        early.Unlock();_world.AddChild(early);await Frames(2);
        var earlySprite=early.GetNode<AnimatedSprite2D>("Visual/AnimatedSprite2D");
        Check(early.IsUnlocked && earlySprite.Animation=="unlock" && earlySprite.IsPlaying() && unlockSignals==1,
            "Unlock before entering the tree survives readiness without duplicate playback or unlock notifications");
        early.QueueFree();await Frames(4);
    }
}
