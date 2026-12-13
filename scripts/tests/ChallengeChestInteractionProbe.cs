using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Items.Pickups;
using Kuros.Systems.Challenges;
using Kuros.Systems.Loot;
using Kuros.Systems.Rewards;
using Kuros.UI;

public partial class ChallengeRoomProbe
{
    private async Task ChestAccessRules()
    {
        var scene=GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_01.tscn");
        int fixtureIndex=0;
        Node2D Fixture()
        {
            var room=scene.Instantiate<Node2D>();
            room.Position=new Vector2(12000+fixtureIndex++*10000,12000);
            var challenge=room.GetNode<ChallengeRoomController>("Challenge");
            challenge.Definitions=new(){Definition(ChallengeObjectiveKind.External)};
            challenge.Settings=new ChallengeSettings{MaximumObjectives=1};
            return room;
        }
        async Task Approach(RewardChest chest)
        {
            _player.GlobalPosition=chest.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;
            await Delay(.1);
        }
        async Task FinishOpening(RewardChest chest)
        {
            var sprite=chest.GetNode<AnimatedSprite2D>("Visual/AnimatedSprite2D");
            for(int i=0;i<200 && (sprite.IsPlaying() || !chest.IsUnlocked);i++)await Delay(.02);
            await Frames(1);
        }
        async Task ConfirmPreview(RewardChest chest)
        {
            var preview=InteractionBubblePresenter.For(chest)!;
            for(int i=0;i<100 && !preview.View.IsOpen;i++) await Delay(.02);
            await Frames(2);
            Check(preview.Source==chest && preview.View.IsOpen,"approaching the actual challenge chest automatically opens its description");
            preview.View.ConfirmButton.EmitSignal(Button.SignalName.Pressed);
            Check(chest.GetParent().GetNode<ChallengeRoomController>("Challenge").Run?.State==ChallengeState.Running,
                "one click on the bubble button starts the previewed challenge");
        }

        var room=Fixture();var controller=room.GetNode<ChallengeRoomController>("Challenge");
        var chest=room.GetNode<RewardChest>("RewardChest");
        Check(room.GetNodeOrNull("ChallengeConsole")==null && chest.GetNodeOrNull<ChallengeChestAccess>("AccessPolicy")!=null,
            "the authored room has one interaction entrance at the chest and a separate challenge adapter");
        Check(chest.RewardProfile!.Validate(out _) && chest.RewardProfile.Entries.All(e=>e.Reward!=null)
            && chest.RewardProfile.Presentation!=null,"the actual chest profile binds all rewards and the chest drop presentation");
        _world.AddChild(room);await Approach(chest);
        Check(chest.CanInteract(_player) && !chest.IsUnlocked,"the actual locked chest can start its challenge from the authored interaction area");
        Check(controller.Run?.State==ChallengeState.Ready && !controller.CombatActive && !chest.IsOpened,
            "approaching automatically describes the challenge without starting combat or paying a reward");
        chest.Interact(_player);
        Check(controller.Run?.State==ChallengeState.Ready,"repeating the world interaction cannot bypass the bubble start button");
        await ConfirmPreview(chest);
        Check(controller.Run?.State==ChallengeState.Running && !chest.IsOpened,"bubble confirmation starts the independent challenge without giving a reward");
        chest.Interact(_player);
        Check(!chest.CanInteract(_player) && !chest.TryUnlockAndOpen(_player) && !chest.IsUnlocked,
            "repeat interaction and an external unlock request cannot bypass a running challenge");
        int opened=0;chest.Opened+=()=>opened++;
        controller.CompleteExternalObjective("puzzle_complete");
        Check(chest.IsUnlocked && !chest.IsOpened && chest.SelectedReward==null,
            "challenge success requests opening but does not spawn before the animation finishes");
        await FinishOpening(chest);
        Check(chest.IsOpened && opened==1 && chest.SelectedReward!=null
            && room.GetChildren().Any(n=>n is RewardPickup or Coin),
            "challenge success automatically spawns an actual profile reward after the animation without another key press");
        Check(chest.RewardContext.CompletedObjectives==1 && !chest.IsEnabled && !chest.TryUnlockAndOpen(_player)
            && !chest.TryOpen(_player),"reward context is preserved and the opened chest cannot pay twice or keep interaction focus");
        room.QueueFree();await Frames(4);

        // 无效生成场景模拟生成失败：不得消耗箱子或在重试时重新抽奖励。
        room=Fixture();controller=room.GetNode<ChallengeRoomController>("Challenge");chest=room.GetNode<RewardChest>("RewardChest");
        var profile=(ChestRewardProfile)chest.RewardProfile!.Duplicate();
        profile.RarityMode=RewardRarityMode.Fixed;profile.BaseRareChance=0;
        profile.Entries=new(){new(){EntryId="retry_exp",Reward=new ExperienceRewardDefinition{RewardId="retry_exp",Amount=77}}};
        var invalidScene=new PackedScene();var blank=new Node2D();invalidScene.Pack(blank);blank.Free();profile.PickupScene=invalidScene;
        chest.RewardProfile=profile;_world.AddChild(room);await Approach(chest);
        await ConfirmPreview(chest);controller.CompleteExternalObjective("puzzle_complete");await FinishOpening(chest);
        Check(!chest.IsOpened && chest.IsUnlocked && chest.IsEnabled && chest.SelectedReward!=null && chest.CanInteract(_player),
            "a failed automatic drop leaves an unlocked retryable chest and a fixed reward");
        var selected=chest.SelectedReward;profile.PickupScene=GD.Load<PackedScene>("res://scenes/environments/reward_pickup.tscn");
        chest.Interact(_player);
        Check(chest.IsOpened && ReferenceEquals(selected,chest.SelectedReward),"interaction retries the same resolved reward after fixing the spawn scene");
        room.QueueFree();await Frames(4);

        room=Fixture();controller=room.GetNode<ChallengeRoomController>("Challenge");chest=room.GetNode<RewardChest>("RewardChest");
        int successes=0;controller.ChallengeSucceeded+=()=>successes++;
        _world.AddChild(room);await Approach(chest);
        Check(chest.TryUnlockAndOpen(_player) && controller.EntryClosed && !controller.CanStart && !controller.StartChallenge(_player),
            "an authorized external unlock before starting closes the challenge entrance without spawning enemies");
        Check(controller.Run?.State==ChallengeState.Ready && controller.Run.CompletedObjectives==0 && successes==0,
            "the future key entry does not forge completed objectives or a challenge success");
        await FinishOpening(chest);
        Check(chest.IsOpened && successes==0 && !controller.StartChallenge(_player),"external opening pays once and cannot then farm the challenge");
        room.QueueFree();await Frames(4);

        room=Fixture();controller=room.GetNode<ChallengeRoomController>("Challenge");
        room.GetNode<RewardChest>("RewardChest").Free();
        _world.AddChild(room);await Frames(3);
        _player.GlobalPosition=room.GetNode<Node2D>("BattleArena").GlobalPosition;
        Check(controller.StartChallenge(_player),"challenge controller can run without a chest or reward configuration");
        controller.CompleteExternalObjective("puzzle_complete");
        Check(controller.Run?.State==ChallengeState.Succeeded,"standalone challenge result does not require a reward container");
        room.QueueFree();await Frames(4);

        var standalone=GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<RewardChest>();
        standalone.StartsLocked=false;
        // 与前序奖励检查留下的拾取物隔开，独立验证普通箱的世界按键焦点。
        standalone.Position=new Vector2(12000+fixtureIndex*10000,12000);
        var standaloneSprite=standalone.GetNode<AnimatedSprite2D>("Visual/AnimatedSprite2D");
        standaloneSprite.SpriteFrames=(SpriteFrames)standaloneSprite.SpriteFrames.Duplicate();
        standaloneSprite.SpriteFrames.RemoveAnimation("unlock");
        _world.AddChild(standalone);await Approach(standalone);
        Check(!standalone.AutoOpenBubble && standalone.GetNode<Label>("HintLabel").Visible
            && InteractionBubblePresenter.For(standalone)?.Source!=standalone,
            "an ordinary unlocked chest keeps its original world key prompt without an automatic challenge description");
        standalone.Interact(_player);
        Check(standalone.IsOpened,
            "a generic chest has no challenge dependency and a missing opening animation cannot strand its reward");
        standalone.QueueFree();
        foreach(var node in _world.GetChildren().Where(n=>n is RewardPickup or Coin))node.QueueFree();
        await Frames(4);
    }
}
