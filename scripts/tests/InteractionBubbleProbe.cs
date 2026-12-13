using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.Items.Pickups;
using Kuros.Systems.Challenges;
using Kuros.Systems.Rewards;
using Kuros.UI;
using Kuros.Systems.Shop;
using Kuros.Systems.InputTracking;

public partial class ChallengeRoomProbe
{
    private async Task CheckBubbleAcceptIsolation(InteractionBubblePresenter presenter, Func<bool> unchanged, string source)
    {
        var input = new InputEventKey { Keycode = Key.Space, PhysicalKeycode = Key.Space, Pressed = true };
        Check(input.IsActionPressed("ui_accept") && input.IsActionPressed("dash"),
            source + ": physical Space reproduces the shared dash/UI-accept binding");
        GetViewport().PushInput(input);
        Check(!GetViewport().IsInputHandled(), source + ": the bubble leaves the dash event available to gameplay");
        GetViewport().PushInput(new InputEventKey { Keycode = Key.Space, PhysicalKeycode = Key.Space, Pressed = false });
        await Frames(2);
        Check(unchanged() && presenter.Source != null && presenter.View.IsOpen,
            source + ": Space cannot confirm or close a world bubble");
        presenter._Input(new InputEventAction { Action = "ui_accept", Pressed = true });
        Check(unchanged() && presenter.Source != null && presenter.View.IsOpen,
            source + ": generic UI acceptance is never forwarded as a world confirmation");
        Check(presenter.View.ConfirmButton.FocusMode == Control.FocusModeEnum.None && !presenter.View.ConfirmButton.HasFocus(),
            source + ": the mouse button cannot retain keyboard UI-accept focus");
    }

    private async Task BubbleRules()
    {
        var room=GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_02.tscn").Instantiate<Node2D>();
        room.Position=new Vector2(80000,12000);
        var challenge=room.GetNode<ChallengeRoomController>("Challenge");
        challenge.Definitions=new(){Definition(ChallengeObjectiveKind.External)};
        challenge.Settings=new ChallengeSettings{MaximumObjectives=1};
        var chest=room.GetNode<RewardChest>("RewardChest");
        _world.AddChild(room);
        Input.ActionPress(chest.ActionName);
        _player.GlobalPosition=chest.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;
        await Delay(.4);
        var p=InteractionBubblePresenter.For(chest)!;
        // 首次加载房间/字形的图形资源可能占满一帧；等真实展开状态，不把计时器到期等同于Tween完成。
        async Task WaitForChestBubble()
        { for(int i=0;i<100 && !(p.Source==chest && p.View.IsOpen);i++) await Delay(.02); }
        await WaitForChestBubble();
        Check(chest.AutoOpenBubble && p.Source==chest && p.View.IsOpen && !chest.GetNode<Label>("HintLabel").Visible,
            $"approaching a challenge chest directly opens its description without an extra world key prompt (auto={chest.AutoOpenBubble}, source={p.Source?.InteractionNode.Name}, open={p.View.IsOpen}, hint={chest.GetNode<Label>("HintLabel").Visible}, inRange={chest.IsInteractionAvailable(_player)})");
        var run=challenge.Run ?? throw new System.InvalidOperationException("bubble fixture must initialize its challenge");
        var title=p.View.GetNode<Label>("Body/Rows/Title");
        var description=p.View.GetNode<RichTextLabel>("Body/Rows/Description");
        int originalReasonSize=p.View.GetNode<Label>("Body/Rows/Reason").GetThemeFontSize("font_size");
        Check(title.Text==challenge.ChallengeName && description.Text==challenge.StatusDescription
            && title.Text!="挑战说明" && p.View.ConfirmButton.IsVisibleInTree(),
            "ready challenge uses its name as the title and shows its objective only once with an actionable button");
        long stale=p.SessionVersion;
        Check(!p.TryConfirm(stale) && run.State==ChallengeState.Ready && !challenge.CombatActive && !chest.IsUnlocked,
            "holding interact while entering cannot start a challenge, lock combat, or unlock its chest");
        Input.ActionRelease(chest.ActionName);await Frames(3);
        Check(run.State==ChallengeState.Ready,"releasing the entry gesture cannot automatically start the challenge");
        await CheckBubbleAcceptIsolation(p, () => run.State == ChallengeState.Ready && !chest.IsUnlocked, "challenge chest");
        _player.GlobalPosition+=new Vector2(6000,0);await Delay(.7);
        Check(p.Source==null && !p.TryConfirm(stale) && ReferenceEquals(run,challenge.Run) && run!.State==ChallengeState.Ready,
            "leaving the automatic preview cancels its session and old start callback without rerolling");
        _player.GlobalPosition=chest.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;await Delay(.4);
        Check(p.Source==chest && p.View.IsOpen && !p.TryConfirm(stale),"a reopened bubble rejects the previous session token");
        var camera=new Camera2D{Position=chest.BubbleAnchor.GlobalPosition};_world.AddChild(camera);
        var body=p.View.GetNode<Control>("Body");var fixedSize=body.Size;
        foreach(float zoom in new[]{1f,.43f,.2f})
        {
            camera.Zoom=Vector2.One*zoom;await Frames(4);
            var anchor=chest.BubbleAnchor.GetGlobalTransformWithCanvas().Origin;
            Check(p.View.GetNode<Line2D>("Surface/Tail").Points.Last().DistanceTo(anchor)<.1f && body.Size.IsEqualApprox(fixedSize),
                $"bubble tail follows the authored chest anchor at zoom {zoom:0.00} while text stays screen-sized");
        }
        foreach(var point in new[]{new Vector2(0,0),new Vector2(GetViewportRect().Size.X,0),GetViewportRect().Size,new Vector2(0,GetViewportRect().Size.Y)})
        {
            p.View.LayoutAt(point);var bounds=body.GetRect();var screen=GetViewportRect();
            Check(bounds.Position.X>=0 && bounds.Position.Y>=0 && bounds.End.X<=screen.End.X && bounds.End.Y<=screen.End.Y,
                $"bubble panel stays within the viewport near screen corner {point}");
        }
        await Frames(2);
        float originalFollow=p.View.FollowSpeed;
        p.View.FollowSpeed=0;
        p.View.LayoutAt(chest.BubbleAnchor.GetGlobalTransformWithCanvas().Origin);await Frames(2);
        var motionTail=p.View.GetNode<Line2D>("Surface/Tail");
        var originalCamera=camera.GlobalPosition;
        var oldBody=body.Position;var oldTip=motionTail.Points.Last();
        p.View.FollowSpeed=5;
        // 沿远离当前气泡偏移的一侧移动尾尖，兼容作者将气泡改为左/右非对称布局。
        camera.GlobalPosition+=new Vector2(p.View.ScreenOffset.X<0 ? -1500 : 1500,0);camera.ForceUpdateScroll();await Frames(3);
        var tipMovement=motionTail.Points.Last()-oldTip;var bodyMovement=body.Position-oldBody;
        Check(tipMovement.Length()>100 && bodyMovement.Length()>1 && bodyMovement.Length()<tipMovement.Length()*.9f
            && bodyMovement.Dot(tipMovement)>0,
            "tail tip follows a moving camera immediately while the bubble body eases behind it");
        float stretched=motionTail.Points[0].DistanceTo(motionTail.Points.Last());
        await Delay(.6);
        Check(motionTail.Points[0].DistanceTo(motionTail.Points.Last())<stretched,
            "stretched tail contracts as the bubble body catches up with its target");
        var originalOffset=p.View.ScreenOffset;float originalCurvature=p.View.TailCurvature;
        p.View.FollowSpeed=0;p.View.ScreenOffset=new Vector2(200,-80);p.View.TailCurvature=0;
        p.View.LayoutAt(chest.BubbleAnchor.GetGlobalTransformWithCanvas().Origin);
        var lineStart=motionTail.Points[0];var lineDirection=(motionTail.Points.Last()-lineStart).Normalized();
        Check(motionTail.Points.All(point=>Mathf.Abs((point-lineStart).Cross(lineDirection))<.1f),
            "zero curvature keeps the moving tail straight without changing its anchor");
        p.View.TailCurvature=1;p.View.LayoutAt(chest.BubbleAnchor.GetGlobalTransformWithCanvas().Origin);
        Check(motionTail.Points.Any(point=>Mathf.Abs((point-lineStart).Cross(lineDirection))>1)
            && motionTail.Points.Last().DistanceTo(chest.BubbleAnchor.GetGlobalTransformWithCanvas().Origin)<.1f,
            "curvature controls the bend independently of follow lag and keeps the tip fixed");
        p.View.ScreenOffset=originalOffset;p.View.TailCurvature=originalCurvature;
        camera.GlobalPosition=originalCamera;camera.ForceUpdateScroll();
        p.View.LayoutAt(chest.BubbleAnchor.GetGlobalTransformWithCanvas().Origin);p.View.FollowSpeed=originalFollow;
        float closeSeconds=p.View.CloseSeconds;p.View.CloseSeconds=.5f;
        _player.GlobalPosition+=new Vector2(6000,0);await Delay(.08);
        camera.GlobalPosition+=new Vector2(120,60);await Frames(3);
        var tail=p.View.GetNode<Line2D>("Surface/Tail");
        var tailRoot=tail.GetGlobalTransformWithCanvas()*tail.Points[0];
        var inBody=body.GetGlobalTransformWithCanvas().AffineInverse()*tailRoot;
        Check(p.Source==null && !p.View.IsOpen && p.View.Visible && body.Scale.X<1
            && new Rect2(Vector2.Zero,body.Size).HasPoint(inBody),
            "leaving disables confirmation immediately while the shrinking tail stays attached inside the transformed bubble");
        Check((tail.GetGlobalTransformWithCanvas()*tail.Points.Last()).DistanceTo(chest.BubbleAnchor.GetGlobalTransformWithCanvas().Origin)<.1f,
            "closing tail still points at its world object after the camera moves with no active interaction session");
        await Delay(.55);
        Check(!p.View.Visible && !p.TryConfirm(p.SessionVersion),"bubble and tail finish closing without reviving the interaction");
        p.View.CloseSeconds=closeSeconds;
        camera.QueueFree();await Frames(2);
        _player.GlobalPosition=chest.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;await Delay(.12);
        p.Dismiss(); await Delay(.3);
        Check(p.Source==null && challenge.Run==run && !chest.GetNode<Label>("HintLabel").Visible && run.State==ChallengeState.Ready,
            "dismissing automatic description suppresses immediate reopening without consuming an attempt or restoring a duplicate world key");
        _player.GlobalPosition+=new Vector2(6000,0);await Delay(.1);
        Input.ActionPress(chest.ActionName);
        _player.GlobalPosition=chest.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;await Delay(.4);
        Check(p.View.IsOpen && !p.TryConfirm(p.SessionVersion) && run.State==ChallengeState.Ready,
            "reentering while holding interact still requires a new press after the automatic preview opens");
        Input.ActionRelease(chest.ActionName);await Frames(3);
        var tracker=(InputHoldTracker)typeof(SamplePlayer).GetField("_holdTracker",PrivateMembers)!.GetValue(_player)!;
        tracker.Register(chest.ActionName);
        try
        {
            Input.ActionPress(chest.ActionName);tracker.Process(1f/60);
            p._Process(1d/60);
            Check(run.State==ChallengeState.Running && p.Source==null,
                "one fresh interaction press through the actual player input arbitrator starts the challenge without a preview-opening press");
        }
        finally { Input.ActionRelease(chest.ActionName);tracker.Unregister(chest.ActionName);tracker.ResetTransientState(); }
        await Delay(.3);
        Check(p.Source==null && !chest.AutoOpenBubble,"a running challenge cannot reopen its automatic start description");
        run.Fail("probe failure");await Delay(.4);await WaitForChestBubble();
        Check(p.Source==chest && p.View.IsOpen && p.View.ConfirmButton.Disabled && !p.TryConfirm(p.SessionVersion)
            && run.State==ChallengeState.Failed && !chest.IsUnlocked,
            $"failed challenge automatically shows a read-only result and cannot retry or grant a reward (source={p.Source?.InteractionNode.Name}, open={p.View.IsOpen}, disabled={p.View.ConfirmButton.Disabled}, state={run.State}, unlocked={chest.IsUnlocked}, auto={chest.AutoOpenBubble}, inRange={chest.IsInteractionAvailable(_player)})");
        var reason=p.View.GetNode<Label>("Body/Rows/Reason");
        var reasonColor=reason.GetThemeColor("font_color");
        Check(title.Text=="哎呀，出错了" && !description.Visible && reason.Text=="无论出现什么问题，有可能是我们的错误，无法重试"
            && title.GetThemeFontSize("font_size")>p.View.FontSize+3 && title.GetThemeConstant("outline_size")>=1
            && reason.GetThemeFontSize("font_size")<title.GetThemeFontSize("font_size") && reason.GetLineCount()==1
            && reasonColor.R>reasonColor.G*2,
            "failure replaces objectives and technical reasons with a larger bold title and smaller red message");
        Check(!p.View.ConfirmButton.IsVisibleInTree(),"read-only failure hides its action row rather than showing a disabled interaction key");
        room.QueueFree();await Frames(4);

        var reward=GD.Load<PackedScene>("res://scenes/environments/reward_pickup.tscn").Instantiate<RewardPickup>();
        reward.Reward=new ExperienceRewardDefinition{RewardId="bubble_exp",DisplayName="预览经验",Amount=13};
        reward.Position=new Vector2(90000,12000); _world.AddChild(reward);
        Input.ActionPress("ui_accept");
        _player.GlobalPosition=reward.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;
        int score=_player.Score; await Delay(.4);
        Check(p.Source==reward && p.View.IsOpen && _player.Score==score,"nearby fixed reward automatically describes itself without granting");
        Check(!p.View.ConfirmButton.Disabled, "holding the unrelated accept action while approaching does not block the real interaction action");
        Input.ActionRelease("ui_accept");
        Check(p.View.ConfirmButton.IsVisibleInTree() && description.Visible
            && title.GetThemeFontSize("font_size")==p.View.FontSize+3 && reason.GetThemeFontSize("font_size")==originalReasonSize,
            "switching from failure to a reward restores its body, regular title style and action row");
        await CheckBubbleAcceptIsolation(p, () => !reward.IsClaimed && _player.Score == score, "reward pickup");
        p.Dismiss(); await Delay(.4);
        Check(p.Source==null && !reward.IsClaimed && _player.Score==score,"closing an automatic reward description does not grant or abandon it and does not reopen every frame");
        _player.GlobalPosition+=new Vector2(6000,0);await Delay(.1);
        _player.GlobalPosition=reward.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;await Delay(.4);
        long claim=p.SessionVersion;
        var settings=GameSettingsManager.Instance;
        int originalBinding=settings.InputBindings.TryGetValue(reward.ActionName,out var customBinding) ? customBinding : 0;
        tracker.Register(reward.ActionName);
        try
        {
            settings.SetActionBinding(reward.ActionName,(int)Key.Space);
            Check(new InputEventKey{PhysicalKeycode=Key.Space,Pressed=true}.IsActionPressed(reward.ActionName),
                "explicitly rebinding interact to Space still maps the real action instead of banning a physical key");
            Input.ActionPress(reward.ActionName);tracker.Process(1f/60);p._Process(1d/60);
            Check(reward.IsClaimed && _player.Score==score+13,
                "a fresh rebound interaction grants a reward through the existing claim service");
        }
        finally
        {
            Input.ActionRelease(reward.ActionName);tracker.Unregister(reward.ActionName);tracker.ResetTransientState();
            settings.SetActionBinding(reward.ActionName,originalBinding);
        }
        await Frames(3);
        Check(!GodotObject.IsInstanceValid(reward) && !p.TryConfirm(claim),"consumed reward disappears and stale confirms cannot grant twice");

        var inventory=new ShopInventoryController{Name="BubbleInventory",Catalog=new ShopCatalog{OfferCount=2,Offers=new(){
            new(){OfferId="bubble_a",Product=new ExperienceRewardDefinition{RewardId="bubble_a",Amount=7},BasePrice=10,Stock=1},
            new(){OfferId="bubble_b",Product=new ExperienceRewardDefinition{RewardId="bubble_b",Amount=9},BasePrice=10,Stock=1}}}};
        _world.AddChild(inventory);_player.SetGold(100);
        var shop=GD.Load<PackedScene>("res://scenes/environments/shop_room_display.tscn").Instantiate<ShopRoomDisplay>();
        shop.InventoryPath="../BubbleInventory";shop.Position=new Vector2(110000,12000);_world.AddChild(shop);
        _player.GlobalPosition=shop.Products[0].InteractionPosition;await Delay(.4);
        var oldOffer=shop.FocusedProduct!.Offer;long oldSession=p.SessionVersion;
        Check(p.Source==shop && p.View.IsOpen,"a shop item automatically displays the shared explanation bubble");
        int beforeDashGold = _player.GetGold(); int beforeDashScore = _player.Score;
        await CheckBubbleAcceptIsolation(p, () => _player.GetGold() == beforeDashGold && _player.Score == beforeDashScore
            && ReferenceEquals(shop.FocusedProduct?.Offer, oldOffer), "shop product");
        _player.GlobalPosition=shop.Products[1].InteractionPosition;await Delay(.4);
        int gold=_player.GetGold();
        Check(p.SessionVersion!=oldSession && !p.TryConfirm(oldSession) && _player.GetGold()==gold,"changing products invalidates the old bubble action token");
        Check(!shop.TryPurchaseFocused(_player,oldOffer).Success && _player.GetGold()==gold,"an expected-offer guard cannot buy the newly focused product through an old callback");
        var target=shop.FocusedProduct!;var targetOffer=target.Offer;
        p.View.ConfirmButton.EmitSignal(Button.SignalName.Pressed);await Frames(3);
        Check(targetOffer.IsSoldOut && !target.Visible && _player.GetGold()==gold-10,"real purchase Button consumes one stock and hides the complete product through the existing service");
        shop.QueueFree();inventory.QueueFree();await Frames(3);
        Check(p.Source==null,"unloading a shop invalidates its current bubble owner");
    }
}
