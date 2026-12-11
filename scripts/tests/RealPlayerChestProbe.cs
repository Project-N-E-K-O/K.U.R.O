using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Core.Interactions;
using Kuros.Environments;
using Kuros.Items.Pickups;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.UI;

public partial class ChallengeRoomProbe
{
    private async Task RealPlayerChestRules()
    {
        _player.QueueFree();await Frames(4);
        var authored=GD.Load<PackedScene>("res://scenes/levels/Test_begin.tscn").Instantiate<Node2D>();
        var chest=authored.GetNode<RewardChest>("RewardChest");var transform=chest.GlobalTransform;
        authored.RemoveChild(chest);authored.Free();
        var host=new BattleSceneManager{Name="RealPlayerChestHost",AutoShowLevelName=false};
        var player=GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<MainCharacter>();
        player.Name="Player";host.AddChild(player);host.AddChild(chest);chest.Transform=transform;
        _world.AddChild(host);
        var camera=new Camera2D{Position=chest.GlobalPosition+new Vector2(0,-250),Zoom=Vector2.One*.65f};
        host.AddChild(camera);
        player.GlobalPosition=chest.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition+new Vector2(0,180);
        await Delay(.6);await Frames(5);
        var skill=UIManager.Instance.GetUI<SkillWindow>("SkillWindow");
        var challengeHud=UIManager.Instance.GetUI<BattleHUD>("BattleHUD").GetNode<ChallengeHUD>("ChallengeHUD");
        Check(challengeHud.Viewer==player && !challengeHud.IsVisibleInTree(),
            "the real BattleHUD binds its single challenge component to the actor and hides it outside a challenge");
        var area=chest.GetNode<Area2D>("InteractArea");
        Check(skill!=null && skill.IsOpen && skill.IsVisibleInTree(),"production battle UI loads the persistent visible skill bar");
        Check(area.OverlapsBody(player) && chest.IsInteractionAvailable(player),"the actual MainCharacter body overlaps the authored chest interaction area");
        GD.Print($"[RealPlayerChest] unlocked={chest.IsUnlocked}, suspended={WorldInteractionFocus.Suspended(chest)}, skillBarOpen={skill!.IsOpen}, paused={PauseManager.Instance.IsPaused}, selection={_build.IsSelectionActive}, focus={WorldInteractionFocus.Resolve(player)?.InteractionNode.Name}");
        Check(!WorldInteractionFocus.Suspended(chest) && WorldInteractionFocus.Resolve(player)==chest
            && chest.GetNode<Label>("HintLabel").Visible,
            "persistent skill HUD must allow chest focus and its world interaction key");

        // 技能详情是真正的模态窗口，应继续通过原暂停管理器阻止交互。
        skill.GetNode<Button>("MainPanel/DetailButton").EmitSignal(Button.SignalName.Pressed);await Frames(4);
        var detail=skill.GetParent().GetChildren().OfType<SkillDetailWindow>().Single();
        Check(detail.IsOpen && PauseManager.Instance.IsPaused && WorldInteractionFocus.Resolve(player)==null,
            "opening actual skill details still pauses and blocks world interaction");
        detail.CloseButton.EmitSignal(Button.SignalName.Pressed);await Frames(4);
        Check(!PauseManager.Instance.IsPaused && !WorldInteractionFocus.Suspended(chest)
            && chest.GetNode<Label>("HintLabel").Visible,"closing skill details restores world interaction while the skill HUD remains visible");
        player.GlobalPosition+=new Vector2(1000,0);await Delay(.15);
        Check(!chest.GetNode<Label>("HintLabel").Visible,"actual player leaving retracts the chest key");
        player.GlobalPosition=area.GetNode<CollisionShape2D>("CollisionShape2D").GlobalPosition+new Vector2(0,180);await Delay(.25);
        if(DisplayServer.GetName()!="headless")
        {
            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng("res://.godot/challenge-check/real-player-chest-ready.png");
        }
        int opened=0;chest.Opened+=()=>opened++;
        // 在下一帧_Process之前注入动作；FramePostDraw之后的edge会在节点轮询前过期。
        await Frames(1);
        Input.ActionPress(chest.ActionName);await Frames(3);Input.ActionRelease(chest.ActionName);
        // 不手动驱动仲裁器或chest._Process，使用正式玩家和场景的正常帧循环。
        for(int i=0;i<250 && !chest.IsOpened;i++)await Delay(.02);
        Check(chest.IsOpened && opened==1 && host.GetChildren().Any(n=>n is RewardPickup or Coin),
            "one input action through the real player process opens the ordinary chest and drops a reward");
        Check(!chest.TryOpen(player) && !chest.IsEnabled,"the real-player flow still pays once and releases chest focus");
        host.QueueFree();await Frames(6);
    }
}
