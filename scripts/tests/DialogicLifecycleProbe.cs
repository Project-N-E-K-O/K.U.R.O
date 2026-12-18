using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Npc;
using Kuros.Companions;
using Kuros.Systems.Cutscene;
using Kuros.Utils;

public partial class P2TaskProbe
{
    private async Task CheckDialogueLifecycle()
    {
        const string timeline = "B_begin_timeline";
        var bridge = DialogicUtils.Bridge(this)!;
        var dialogic = GetNode("/root/Dialogic");
        long Active() => bridge.Get("active_id").AsInt64();
        bool Idle() => !bridge.Call("is_busy").AsBool();
        var room = new Node2D { Name = "OtherDialogueRoom", Position = new(320, 80), Scale = new(.8f, 1.2f) };
        AddChild(room);
        var body = new CharacterBody2D { CollisionLayer = 0 };
        body.AddToGroup("player");
        room.AddChild(body);
        var sensor = new Area2D { Name = "GrabArea", CollisionLayer = 0 };
        body.AddChild(sensor);
        var prefab = GD.Load<PackedScene>("res://scenes/actors/npc/Dialogic_Interaction.tscn");
        Area2D Attendant(string name)
        {
            var npc = prefab.Instantiate<DialogicInteraction>();
            npc.Name = name;
            npc.TimelinePath = timeline;
            npc.CharacterPath = "Enemy_Normal_guard2_B_begin_gate";
            npc.PromptText = "";
            room.AddChild(npc);
            return npc.GetChildren().OfType<Area2D>().Single();
        }
        var a = Attendant("Host");
        var b = Attendant("Porter");
        var yui = new P2DialogueController { Name = "PartnerVoice", BubbleAnchorPath = "..", HintDisplaySeconds = .5f };
        room.AddChild(yui);
        int ends = 0;
        var ended = Callable.From(() => ends++);
        dialogic.Connect("timeline_ended", ended);
        a.EmitSignal(Area2D.SignalName.BodyEntered, body);
        var first = Active();
        a.EmitSignal(Area2D.SignalName.AreaEntered, sensor);
        a.EmitSignal(Area2D.SignalName.BodyExited, body);
        await Frames(6);
        Check(first != 0 && Active() == first && ends == 0, "NPC body and area share one dialogue until both leave");
        a.EmitSignal(Area2D.SignalName.AreaExited, sensor);
        a.EmitSignal(Area2D.SignalName.BodyExited, body);
        DialogicUtils.RequestEnd(bridge, first);
        await Until(Idle);
        Check(ends == 1, "duplicate exits submit one Dialogic ending");

        yui.PushHint("combat");
        var hint = Active();
        b.EmitSignal(Area2D.SignalName.BodyExited, body);
        await Frames(5);
        Check(hint != 0 && Active() == hint, "unrelated NPC exit preserves partner bubble");
        a.EmitSignal(Area2D.SignalName.BodyEntered, body);
        var npcA = Active();
        a.EmitSignal(Area2D.SignalName.BodyExited, body);
        b.EmitSignal(Area2D.SignalName.BodyEntered, body);
        var npcB = Active();
        await Frames(40);
        Check(npcB != 0 && npcB != npcA && Active() == npcB && ends == 1,
            "old hint timer and pending NPC end cannot close a replay of the same resource");
        b.GetParent().QueueFree();
        await Until(Idle);
        Check(ends == 2, "unloading the owner ends its active dialogue once");
        dialogic.Disconnect("timeline_ended", ended);

        // 覆盖布局还在加载、正文正在逐字显示、旧布局已经排队销毁时的重入。
        for (int i = 0; i < 15; i++)
        {
            a.EmitSignal(Area2D.SignalName.BodyEntered, body);
            await Frames(i % 5);
            a.EmitSignal(Area2D.SignalName.BodyExited, body);
            if (i % 3 == 0) DialogicUtils.CleanupPersistentState(this);
            await Frames(i % 4);
        }
        await Until(Idle);
        await Frames(3);
        Check(Active() == 0 && Idle(), "rapid re-entry, interrupted reveals and repeated resets leave no pending dialogue");

        var manager = new CutsceneManager();
        room.AddChild(manager);
        var context = new CutsceneContext(manager, new CutsceneSequence());
        var step = new DialogicStep { TimelinePath = timeline, WaitForCompletion = false, TimeoutSeconds = .2f };
        await step.Execute(context);
        await Frames(4);
        var old = Active();
        var replay = DialogicUtils.Play(bridge, timeline);
        await Frames(18);
        Check(old != 0 && replay != old && Active() == replay, "old non-blocking cutscene timeout ignores a new playback");
        DialogicUtils.CleanupPersistentState(this);
        step.WaitForCompletion = true;
        step.TimeoutSeconds = 0;
        var blocking = step.Execute(context);
        await Frames(6);
        Check(!blocking.IsCompleted && Active() != 0 && dialogic.Get("current_timeline").AsGodotObject() != null,
            "new cutscene waits for cross-scene cleanup before playing");
        manager.RequestSkip();
        await Until(() => blocking.IsCompleted && Idle());
        await blocking;
        Check(Idle(), "skipping the active cutscene releases its dialogue");
        room.QueueFree();
        await Frames(3);

        // 故意让带锚点的气泡随进程退出，检查脚本错误和引擎退出码。
        var last = new P2DialogueController { Name = "ExitVoice", BubbleAnchorPath = ".." };
        AddChild(last);
        last.PushHint("combat");
        await Frames(6);
        Check(Active() != 0 && dialogic.Get("current_timeline").AsGodotObject() != null, "quit with a registered active bubble");
    }
}
