using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Managers;
using Kuros.Systems.Cutscene;
using Kuros.UI;

public partial class KeyHintProbe
{
    private async Task HomeSkipHudLayoutRules()
    {
        await Frames(1);
        var settings=GameSettingsManager.Instance;
        settings.SetActionBinding("cutscene_skip",(int)Key.C);
        var home=GD.Load<PackedScene>("res://scenes/Stage_home.tscn").Instantiate<Node2D>();
        var generator=home.GetNode<StageGeneratorManager>("StageGeneratorManager");
        bool generated=false;
        generator.StageGenerated+=()=>generated=true;
        GetTree().Root.AddChild(home);
        GetTree().CurrentScene=home;
        for(int i=0;i<1200&&!generated;i++) await Frames(1);
        Check(generated,"actual Stage_home uses its existing room generation");
        var manager=home.GetNode<CutsceneManager>("CutsceneManager");
        await ToSignal(GetTree().CreateTimer(1),SceneTreeTimer.SignalName.Timeout);
        for(int i=0;i<240&&manager.IsPlaying;i++) {manager.RequestSkip();await Frames(1);}
        Check(!manager.IsPlaying,"home arrival has completed before taxi departure");
        var original=GD.Load<CutsceneSequence>("res://resources/cutscene/A_end_intro.tres");
        var sequence=(CutsceneSequence)original.Duplicate(true);
        // 使用正式的出租车镜头、动画和HUD；最终换场改为相同长度的等待，保留场景用于读数。
        sequence.Steps=new Godot.Collections.Array<CutsceneStep>(sequence.Steps.Select(s=>s is ChangeSceneStep change
            ? new WaitStep{Duration=change.DelayBeforeChange} : s));
        var hud=manager.GetNode<CutsceneSkipHUD>("CutsceneSkipLayer/CutsceneSkipHUD");
        var play=manager.PlayCutscene(sequence);
        for(int cycle=0;cycle<3;cycle++)
        {
            await ToSignal(GetTree().CreateTimer(.6),SceneTreeTimer.SignalName.Timeout);
            Check(hud.IsVisibleInTree(),"actual taxi departure is still displaying its skip HUD");
            var hint=hud.GetNode<Label>("BottomRight/KeyHint").GetNode<KeyHintPresenter>("KeyHintPresenter").Display;
            var badge=hint.Badges.Single();
            var center=badge.GetGlobalTransformWithCanvas()*(badge.Size*.5f);
            var ring=hud.Ring!.GetGlobalRect();
            GD.Print($"[HomeSkipLayout] cycle={cycle}, center={center}, ring={ring}, display={hint.GetRect()}, rows={hint.GetNode<Control>("Rows").GetRect()}, contentHeight={hint.ContentHeight}");
            if(OS.GetCmdlineUserArgs().Contains("--render"))
            {
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng($"res://.godot/key-hint-check/home-skip-layout-{cycle}.png");
            }
            Check(center.DistanceTo(ring.GetCenter())<2,"actual home taxi departure keeps the badge centered at sample "+cycle);
        }
        manager.RequestSkip(); await play;
        // 主动卸载场景UI，避免原SkillWindow在整个SceneTree退出、Autoload已释放后才取消订阅。
        home.GetNode<Kuros.Scenes.BattleSceneManager>(".").UnloadAllUI();
        await Frames(4);
        GetTree().CurrentScene=this;
        home.QueueFree(); await Frames(6);
    }

    private async Task SkipHudLayoutRules()
    {
        var host=new Node2D{Name="SkipLayoutWorld"};_view.AddChild(host);
        host.AddChild(new Node2D{Name="Player"});host.AddChild(new Camera2D{Name="Camera",Enabled=false});
        var manager=new CutsceneManager{Name="SkipLayoutCutscene",PlayerPath="../Player",CameraPath="../Camera"};host.AddChild(manager);
        await ToSignal(GetTree().CreateTimer(.4),SceneTreeTimer.SignalName.Timeout);
        var hud=manager.GetNode<CutsceneSkipHUD>("CutsceneSkipLayer/CutsceneSkipHUD");
        var label=hud.GetNode<Label>("BottomRight/KeyHint");
        var hint=label.GetNode<KeyHintPresenter>("KeyHintPresenter").Display;
        var settings=GameSettingsManager.Instance;
        int oldKey=settings.GetActionKeycode("cutscene_skip");
        settings.SetActionBinding("cutscene_skip",(int)Key.C);
        for(int cycle=0;cycle<3;cycle++)
        {
            if(cycle==2) _view.Size=new Vector2I(1280,720);
            var sequence=new CutsceneSequence{SequenceId="skip_layout_"+cycle,DisablePlayerInput=false,HidePlayer=false,
                Steps=new(){new WaitStep{Duration=1.2f}}};
            var play=manager.PlayCutscene(sequence);
            if(cycle==1) hint.RefreshBinding();
            await ToSignal(GetTree().CreateTimer(.75),SceneTreeTimer.SignalName.Timeout);
            var badge=hint.Badges.Single();
            var center=badge.GetGlobalTransformWithCanvas()*(badge.Size*.5f);
            var ring=hud.Ring!.GetGlobalRect();
            GD.Print($"[SkipLayout] cycle={cycle}, ring={ring}, badgeCenter={center}, label={label.GetRect()}, display={hint.GetRect()}, offsets={hint.OffsetTop}/{hint.OffsetBottom}, parent={hint.GetParent().Name}");
            if(OS.GetCmdlineUserArgs().Contains("--render"))
            {
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                _view.GetTexture().GetImage().SavePng($"res://.godot/key-hint-check/skip-layout-{cycle}.png");
            }
            Check(center.DistanceTo(ring.GetCenter())<2,$"skip glyph stays centered in its ring on cutscene play {cycle+1}");
            Check(new Rect2(Vector2.Zero,_view.Size).Encloses(new Rect2(center-badge.Size*.5f,badge.Size)),
                "skip glyph remains inside the viewport");
            await play;await ToSignal(GetTree().CreateTimer(.4),SceneTreeTimer.SignalName.Timeout);
            settings.SetActionBinding("cutscene_skip",(int)Key.Space);
            await Frames(3);
            settings.SetActionBinding("cutscene_skip",(int)Key.C);
            hint.RefreshBinding();
            await Frames(3);
        }
        settings.SetActionBinding("cutscene_skip",oldKey);
        host.QueueFree();await Frames(4);_view.Size=new Vector2I(960,640);
    }
}
