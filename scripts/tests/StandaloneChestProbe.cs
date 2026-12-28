using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Core.Interactions;
using Kuros.Environments;
using Kuros.Items.Pickups;
using Kuros.Systems.InputTracking;
using Kuros.UI;

public partial class ChallengeRoomProbe
{
    private async Task StandaloneChestRules()
    {
        await UnlockedChallengeChestRules();
        var scene=GD.Load<PackedScene>("res://scenes/levels/Test_begin.tscn");
        var room=scene.Instantiate<Node2D>();
        var chest=room.GetChildren().OfType<RewardChest>().Single();
        Check(!chest.StartsLocked && chest.GetNodeOrNull<ChestAccessPolicy>("AccessPolicy")==null,
            "Test_begin authors an ordinary unlocked chest without a challenge access policy");
        // 单独保留实际实例及其场景变换，避免测试退出时销毁同房武器触发无关的爆炸特效。
        var authoredTransform=chest.GlobalTransform;
        room.RemoveChild(chest);room.Free();
        room=new Node2D{Name="StandaloneChestFixture"};room.AddChild(chest);chest.Transform=authoredTransform;
        _world.AddChild(room);
        _player.GlobalPosition=chest.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;
        await Delay(.2);
        Check(chest.IsUnlocked && chest.CanInteract(_player) && WorldInteractionFocus.Resolve(_player)==chest
            && chest.GetNode<Label>("HintLabel").Visible && InteractionBubblePresenter.For(chest)?.Source!=chest,
            $"actual Test_begin chest shows a world key and can interact (unlocked={chest.IsUnlocked}, available={chest.IsInteractionAvailable(_player)}, focus={WorldInteractionFocus.Resolve(_player)?.InteractionNode.Name}, hint={chest.GetNode<Label>("HintLabel").Visible}, suspended={WorldInteractionFocus.Suspended(chest)})");
        int opened=0;chest.Opened+=()=>opened++;
        var tracker=(InputHoldTracker)typeof(SamplePlayer).GetField("_holdTracker",PrivateMembers)!.GetValue(_player)!;
        tracker.Register(chest.ActionName);
        try
        {
            Input.ActionPress(chest.ActionName);tracker.Process(1f/60);chest._Process(1d/60);
            Check(WorldInteractionFocus.IsConsumed(chest.ActionName)
                && chest.GetNode<AnimatedSprite2D>("Visual/AnimatedSprite2D").IsPlaying(),
                "one actual arbitrated interaction starts the authored opening animation");
        }
        finally { Input.ActionRelease(chest.ActionName);tracker.Unregister(chest.ActionName);tracker.ResetTransientState(); }
        for(int i=0;i<250 && !chest.IsOpened;i++) await Delay(.02);
        Check(chest.IsOpened && opened==1 && room.GetChildren().Any(n=>n is RewardPickup or Coin),
            "ordinary Test_begin chest spawns an actual configured reward after its opening animation");
        Check(!chest.TryOpen(_player) && !chest.TryUnlockAndOpen(_player) && !chest.IsEnabled,
            "ordinary chest pays once and releases interaction focus after opening");
        room.QueueFree();await Frames(4);

        // 初始锁定没有暗含开锁许可：必须先由外部机关/许可解锁，再按键开箱。
        var locked=GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<RewardChest>();
        locked.StartsLocked=true;locked.Position=new Vector2(70000,12000);_world.AddChild(locked);
        _player.GlobalPosition=locked.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;await Delay(.2);
        Check(!locked.CanInteract(_player) && !locked.IsUnlocked,"a standalone StartsLocked chest refuses unpermitted interaction");
        locked.Unlock();await Delay(.1);
        Check(locked.IsUnlocked && locked.CanInteract(_player),"an external Unlock makes the same standalone chest interactable without any challenge");
        locked.QueueFree();await Frames(4);
    }

    private async Task UnlockedChallengeChestRules()
    {
        // 正式红灯房的宝箱仍可直接交互，开箱后停机。
        var room = GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_03.tscn").Instantiate<Node2D>();
        room.Position = new Vector2(90000, 12000);
        var chest = room.GetNode<RewardChest>("RewardChest");
        _world.AddChild(room);
        _player.GlobalPosition = chest.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;
        await Delay(.2);
        Check(chest.GetNodeOrNull<ChestAccessPolicy>("AccessPolicy") == null
            && room.GetNodeOrNull<Kuros.Systems.Challenges.ChallengeRoomController>("Challenge") == null,
            "the searchlight room does not depend on a challenge configuration or access policy");
        Check(chest.IsUnlocked && !chest.AutoOpenBubble && chest.CanInteract(_player),
            "the authored Stage_test searchlight chest is already unlocked and directly interactable");
        int opened = 0; chest.Opened += () => opened++;
        chest.Interact(_player);
        for (int i = 0; i < 200 && !chest.IsOpened; i++) await Delay(.02);
        Check(chest.IsOpened && opened == 1 && room.GetChildren().Any(n => n is RewardPickup or Coin),
            "an already-unlocked Stage_test searchlight chest opens and drops rewards independently");
        Check(room is SearchlightRoom { Alarm.Completed: true }, "opening the C03 chest stops its searchlights");
        Check(!chest.TryUnlockAndOpen(_player) && !chest.TryOpen(_player),
            "the Stage_test chest cannot pay a second reward");
        room.QueueFree(); await Frames(4);

        // 无有效挑战控制器时仍不能自行解锁；外部已明确解锁后则不再检查开锁许可。
        var locked = GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<RewardChest>();
        locked.Position = new Vector2(110000, 12000);
        locked.AddChild(new ChallengeChestAccess { Name = "AccessPolicy" });
        _world.AddChild(locked); await Frames(3);
        Check(!locked.TryUnlockAndOpen(_player) && !locked.IsUnlocked,
            "a locked chest with an unavailable policy still refuses an unlock request");
        locked.Unlock();
        Check(locked.TryUnlockAndOpen(_player),
            "an explicit external Unlock permits later opening even if its old policy is unavailable");
        for (int i = 0; i < 200 && !locked.IsOpened; i++) await Delay(.02);
        Check(locked.IsOpened, "the externally unlocked chest finishes its animation and pays its reward");
        locked.QueueFree();
        foreach (var node in _world.GetChildren().Where(n => n is RewardPickup or Coin)) node.QueueFree();
        await Frames(4);
    }
}
