using Godot;
using Kuros.Companions;
using Kuros.Core;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Systems.Puzzles;
using System;
using System.Linq;

namespace Kuros.Tests;

/// <summary>所有挑战共用同一个试玩入口。只装配当前选项，离开房间时释放整套试玩对象。</summary>
public partial class ChallengeRoomPreview : Node2D
{
    // 资源里存储的是房型编号，菜单显示顺序由 Rooms 决定。
    public enum Kind { Searchlight, Crossing, MultiLever, Relay, SingleLever, Rotor, Plates, MusicCode, Rail, LobbyLevers, Luggage }
    public enum Layout { ByTier, Base, A, B, C, AB, AC, BC }
    [Export] public Kind StartRoom { get; set; }
    [Export] public Godot.Collections.Array<ChallengeRoomOption> Rooms { get; set; } = new();
    [Export] public PackedScene PlayerScene { get; set; } = null!;
    [Export] public PackedScene CompanionScene { get; set; } = null!;
    [Export] public bool EquipCracking { get; set; }
    [Export] public bool ShowControls { get; set; } = true;
    [ExportGroup("红灯潜行")]
    [Export] public PuzzleTier SearchlightTier { get; set; }
    [Export] public int SearchlightSeed { get; set; } = 103;
    [Export] public Layout SearchlightPreset { get; set; }
    [Export] public bool ShowSweeps { get; set; }
    [Export] public NekoTaskBridge Bridge { get; set; } = null!;
    [Export] public NekoLocalSocket Socket { get; set; } = null!;
    [ExportGroup("限时过坑")]
    [Export] public PuzzleTier CrossingTier { get; set; }
    [Export] public int CrossingSeed { get; set; } = 1;
    [Export] public Layout CrossingPreset { get; set; }
    [ExportGroup("大堂压力踏板")]
    [Export] public PuzzleTier PlateTier { get; set; }
    [Export] public int PlateSeed { get; set; } = 1;
    [Export] public Layout PlatePreset { get; set; }
    [ExportGroup("同步拉杆")]
    [Export] public PuzzleTier MultiLeverTier { get; set; }
    [Export] public int MultiLeverSeed { get; set; } = 1;
    [Export] public Layout MultiLeverPreset { get; set; }
    [ExportGroup("双台接力")]
    [Export] public PuzzleTier RelayTier { get; set; }
    [Export] public int RelaySeed { get; set; } = 1;
    [Export] public Layout RelayPreset { get; set; }
    [ExportGroup("乐器密码")]
    /// <summary>0 每次重开换题。填写面板显示的种子可复现同一题。</summary>
    [Export] public int MusicSeed { get; set; }
    [ExportGroup("试玩面板")]
    [Export] public CanvasLayer Hud { get; set; } = null!;
    [Export] public OptionButton RoomSelector { get; set; } = null!;
    [Export] public OptionButton Selector { get; set; } = null!;
    [Export] public CheckButton Overview { get; set; } = null!;
    [Export] public HSlider ZoomSlider { get; set; } = null!;
    [Export] public Label ZoomValue { get; set; } = null!;
    [Export] public Button ZoomReset { get; set; } = null!;
    private readonly System.Collections.Generic.Dictionary<Kind, float> _zoomByRoom = new();
    private float _displayedZoom;
    [Export] public CheckButton Cracking { get; set; } = null!;
    [Export] public Button Restart { get; set; } = null!;
    [Export] public Label Status { get; set; } = null!;
    [Export] public Label Details { get; set; } = null!;
    [Export] public Label Hint { get; set; } = null!;
    [Export] public Label Keys { get; set; } = null!;
    [Export] public HBoxContainer LightTools { get; set; } = null!;
    [Export] public Button Picker { get; set; } = null!;
    [Export] public Button GaugePreview { get; set; } = null!;
    private UI.TimedChestIndicator? _gauge;

    public ChallengeTrial Trial { get; private set; } = null!;
    public SamplePlayer Player => Trial.Player;
    public P2CompanionController Companion => Trial.Companion;
    public Camera2D Camera => Trial.Camera;
    public Marker2D? Entrance { get => Trial.Entrance; set => Trial.Entrance = value; }
    private bool _queued;
    private string _instruction = "";
    private ChallengeRoomOption Option(Kind kind) => Rooms.Single(o => o.Kind == kind);

    // 自动检查也从这个入口读取和组装房间，避免探针维护第二套摆放或场景。
    internal static ChallengeRoomPreview Create(Kind kind)
    {
        var preview = GD.Load<PackedScene>("res://scenes/tests/ChallengeRoomPreview.tscn").Instantiate<ChallengeRoomPreview>();
        preview.StartRoom = kind;
        return preview;
    }

    private static string[]? Replay(Layout layout) => layout switch
    {
        Layout.ByTier => null,
        Layout.Base => [],
        _ => layout.ToString().Select(c => c.ToString()).ToArray()
    };

    private ChallengeTrial BuildTrial(Kind kind)
    {
        var trial = new ChallengeTrial();
        trial.Assemble(Option(kind), PlayerScene, CompanionScene);
        // 房间在 _EnterTree 应用难度和目标，必须在 AddChild 之前赋值。
        if (trial.Room is SearchlightRoom lights)
        {
            lights.Tier = SearchlightTier;
            lights.Seed = SearchlightSeed;
            lights.ReplayIds = Replay(SearchlightPreset);
            lights.Alarm.Player = trial.Player;
            lights.Alarm.Companion = trial.Companion;
            lights.Alarm.Seed = SearchlightSeed;
            if (_inkOverride is bool ink)
                foreach (var beam in lights.Alarm.Beams) beam.HandDrawn = ink;
        }
        else if (trial.Room is PitCrossingRoom crossing)
        {
            crossing.Tier = CrossingTier;
            crossing.Seed = CrossingSeed;
            crossing.ReplayIds = Replay(CrossingPreset);
        }
        else if (trial.Room is PressurePlateRoom { Profile: not null } plates)
        {
            plates.Tier = PlateTier;
            plates.Seed = PlateSeed;
            plates.ReplayIds = Replay(PlatePreset);
        }
        else if (trial.Room is MultiLeverRoom levers)
        {
            levers.Tier = MultiLeverTier;
            levers.Seed = MultiLeverSeed;
            levers.ReplayIds = Replay(MultiLeverPreset);
        }
        else if (trial.Room is PlatformRelayRoom relay)
        {
            relay.Tier = RelayTier;
            relay.Seed = RelaySeed;
            relay.ReplayIds = Replay(RelayPreset);
        }
        else if (trial.Room is RotorRoom rotor)
        {
            rotor.Player = trial.Player;
            rotor.Companion = trial.Companion;
        }
        else if (trial.Room is MusicCodeRoom music)
            music.Seed = MusicSeed;
        return trial;
    }

    internal void PrepareTrial()
    {
        Trial = BuildTrial(StartRoom);
        AddChild(Trial);
    }

    public override void _Ready()
    {
        if (GetTree().CurrentScene == this && StartChecks()) return;
        Hud.Visible = ShowControls;
        foreach (var option in Rooms) RoomSelector.AddItem(option.Title, (int)option.Kind);
        RoomSelector.Select(RoomSelector.GetItemIndex((int)StartRoom));
        Cracking.ButtonPressed = EquipCracking;
        RoomSelector.ItemSelected += index =>
        {
            StartRoom = (Kind)RoomSelector.GetItemId((int)index);
            ScheduleReset();
        };
        Selector.ItemSelected += index =>
        {
            if (Trial.Room is SearchlightRoom) SearchlightPreset = (Layout)index;
            else if (Trial.Room is PitCrossingRoom) CrossingPreset = (Layout)index;
            else if (Trial.Room is PressurePlateRoom) PlatePreset = (Layout)index;
            else if (Trial.Room is MultiLeverRoom) MultiLeverPreset = (Layout)index;
            else if (Trial.Room is PlatformRelayRoom) RelayPreset = (Layout)index;
            ScheduleReset();
        };
        Cracking.Toggled += enabled => { EquipCracking = enabled; ScheduleReset(); };
        Restart.Pressed += ScheduleReset;
        ZoomSlider.ValueChanged += value =>
        {
            _zoomByRoom[StartRoom] = (float)value;
            Overview.ButtonPressed = false;
        };
        ZoomReset.Pressed += () =>
        {
            _zoomByRoom.Remove(StartRoom);
            Overview.ButtonPressed = false;
        };
        GaugePreview.Toggled += enabled =>
        {
            if (IsInstanceValid(_gauge)) _gauge!.Preview = enabled;
        };
        BuildLightTools();
        if (Trial == null) PrepareTrial();
        ActivateTrial();
    }

    internal static bool Isolated(string suite) => ProjectSettings.GlobalizePath("user://").Replace('\\', '/')
        .Contains($"/.godot/{suite}-check/", StringComparison.OrdinalIgnoreCase);

    private bool StartChecks()
    {
        var args = OS.GetCmdlineUserArgs();
        Node? probe = args.Contains("--check-searchlight") ? new SearchlightProbe()
            : args.Contains("--check-multi-lever") ? new MultiLeverProbe { CreateTrial = () => BuildTrial(Kind.MultiLever) }
            : args.Contains("--check-audio") ? new AudioProbe()
            : args.Contains("--check-pit") ? new PitChallengeProbe() : null;
        if (probe == null) return false;
        Hud.Visible = false;
        SetProcess(false);
        var tree = GetTree();
        // 自动检查在首帧前停用无关的资源预热，避免预热实例混入房间。
        foreach (var node in tree.Root.GetChildren())
        {
            if (node is EnemyStageWarmer enemies) enemies.EnemySceneDirs = new();
            if (node is ParticleEffectWarmer particles) particles.ScenesToWarm = new();
        }
        // 探针自行管理 World，投掷物和掉落等系统会从当前场景查找它。
        // 等根节点完成入树后再挂载，保留此入口提供的房间配置。
        Callable.From(() =>
        {
            tree.Root.AddChild(probe);
            tree.CurrentScene = probe;
        }).CallDeferred();
        return true;
    }

    private async void ScheduleReset()
    {
        if (_queued) return;
        _queued = true;
        // 合并同一帧内的多次切换，并等待 Dialogic 完成在途的气泡样式切换。
        foreach (var dialogue in Companion.GetChildren().OfType<P2DialogueController>())
            dialogue.EnableHints = false;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion())
            Callable.From(ReplaceTrial).CallDeferred();
    }

    private void ReplaceTrial()
    {
        if (!IsInsideTree() || IsQueuedForDeletion()) return;
        var next = BuildTrial(StartRoom);
        if (Trial.Room is SearchlightRoom)
        {
            bool same = next.Room is SearchlightRoom;
            if (same && IsInstanceValid(Entrance) && Trial.IsAncestorOf(Entrance))
                next.Entrance = next.GetNodeOrNull<Marker2D>(Trial.GetPathTo(Entrance));
            UnbindLights(leaveRoom: !same);
        }
        Trial.QueueFree();
        RemoveChild(Trial);
        Trial = next;
        AddChild(Trial);
        ActivateTrial();
        _queued = false;
    }

    private void ActivateTrial()
    {
        bool lights = Trial.Room is SearchlightRoom;
        Picker.Visible = false;
        LightTools.Visible = lights;
        _gauge = Trial.Room is PitCrossingRoom
            ? Trial.Room.FindChildren("*", "", true, false).OfType<UI.TimedChestIndicator>().SingleOrDefault()
            : null;
        GaugePreview.Visible = _gauge != null;
        GaugePreview.SetPressedNoSignal(false);
        Cracking.Visible = Trial.Chest.AllowCompanionOpen;
        Details.Text = "";
        Details.Modulate = new Color("ffd692");
        Hint.Text = _instruction = Option(StartRoom).Instruction;
        ConfigureSelector();
        if (lights) BindLights();
        if (StartRoom == Kind.Rail)
        {
            if (!Trial.EquipSupport<P2FlightSkillHandler>()) GD.PushError("试玩角色无法装备飞行支援。");
        }
        else if (EquipCracking && !Trial.EquipCracking()) GD.PushError("试玩角色无法装备破解。");
        static string Key(StringName action) => InputMap.ActionGetEvents(action).FirstOrDefault() switch
        {
            InputEventMouseButton { ButtonIndex: MouseButton.Left } => "鼠标左键",
            InputEventMouseButton { ButtonIndex: MouseButton.Right } => "鼠标右键",
            { } input => input.AsText().Split(" (")[0],
            _ => "未绑定"
        };
        Keys.Text = $"{Key(Trial.Chest.ActionName)}  交互     {Key(InputActions.CompanionCommand)}  指挥 Yui";
        if (StartRoom == Kind.Rail)
        {
            Keys.Text = $"{Key("take_up")}  拾取    {Key("throw")}  投掷    {Key("attack")}  攻击    长按 {Key(InputActions.CompanionCommand)}  飞行支援    {Key(Trial.Chest.ActionName)}  开箱";
            Details.Text = "飞行中再按指挥键落地";
            if (Trial.TrialWeaponSlot >= 0)
                Details.Text = $"{Key(InputActions.QuickSlot(Trial.TrialWeaponSlot))}  切换{Option(StartRoom).TrialWeapon!.DisplayName}    ·    " + Details.Text;
        }
        else if (Trial.Room is PitCrossingRoom crossing)
        {
            Keys.Text += $"     {Key("run")}  奔跑     {Key("dash")}  冲刺";
            ConfigureCrossing(crossing);
        }
        else if (Trial.Room is LuggageRoom)
            Keys.Text += $"     {Key("run")}  奔跑     {Key("take_up")}  拾取     长按 {Key("place")}  放下";
        else if (Trial.Room is PressurePlateRoom plates)
        {
            Keys.Text += $"     短按 {Key("take_up")}  拾取     长按 {Key("place")}  放下";
            if (plates.Selection is { } selection)
            {
                string ids = PlatePreset == Layout.ByTier && selection.Ids.Length > 0
                    ? string.Join("+", selection.Ids) + "  ·  " : "";
                Details.Text = ids + (selection.Has(PuzzleVariable.PlateEnemies) ? "敌人干扰，无需清场" : "小心地刺");
            }
        }
        else if (Trial.Room is PlatformRelayRoom { Selection: { } choice })
        {
            Keys.Text += $"     {Key("run")}  奔跑";
            string ids = RelayPreset == Layout.ByTier && choice.Ids.Length > 0 ? string.Join("+", choice.Ids) + "  ·  " : "";
            float speed = choice.GetValue(PuzzleVariable.PlatformSpeedScale, 1f);
            bool delayed = choice.Has(PuzzleVariable.PlatformPhaseDelay);
            Details.Text = $"{ids}{(delayed ? "错开" : "同步")}  ·  速度 ×{speed:0.##}";
            if (delayed) Hint.Text = "先登南台压杆，回中央等北台靠近。压下北杆后回中央开箱";
            if (speed > 1)
            {
                Keys.Text += $"     {Key("dash")}  冲刺";
                Hint.Text = delayed
                    ? "沿下方护栏冲刺，先压南杆。回中央等北台靠近，压下北杆再开箱"
                    : "沿下方护栏冲刺赶上南台，绕过宝箱压下北杆，再回中央开箱";
            }
        }
        else if (Trial.Chest.AccessPolicy is MultiLeverChestAccess)
        {
            Keys.Text += $"     {Key("run")}  奔跑";
        }
        else if (Trial.Room is RotorRoom rotor)
        {
            Keys.Text += $"     {Key("run")}  奔跑     {Key("dash")}  冲刺";
            var arm = rotor.Arm;
            Details.Text = arm.MaxTrackingSpeed > arm.DegreesPerSecond
                ? $"转速 {arm.DegreesPerSecond:0.#}–{arm.MaxTrackingSpeed:0.#}°/秒"
                : $"转速 {arm.DegreesPerSecond:0.#}°/秒";
        }
        else if (Trial.Room is MusicCodeRoom music)
        {
            Details.Text = $"{music.StageCount} 个舞台  ·  #{music.EffectiveSeed}";
            Keys.Text = $"靠近显示  {Key(Trial.Chest.ActionName)} 确认";
        }
        UpdateCamera();
        Camera.ResetSmoothing();
    }

    private void UpdateCamera()
    {
        Trial.SetOverview(Overview.ButtonPressed, _zoomByRoom.TryGetValue(StartRoom, out var zoom) ? zoom : null);
        var current = Camera.Zoom.X;
        if (Mathf.IsEqualApprox(current, _displayedZoom)) return;
        _displayedZoom = current;
        ZoomSlider.SetValueNoSignal(current);
        ZoomValue.Text = $"{current:0.000}";
    }

    private void ConfigureSelector()
    {
        Selector.Clear();
        Selector.Visible = true;
        switch (Trial.Room)
        {
            case SearchlightRoom:
                Populate(SearchlightTier, SearchlightSeed, SearchlightPreset,
                    ["简单   基础巡逻", "普通   A 加灯", "普通   B 提速", "普通   C 扩大范围",
                     "困难   A+B 加灯、提速", "困难   A+C 加灯、扩大范围", "困难   B+C 提速、扩大范围"]);
                break;
            case PitCrossingRoom:
                Populate(CrossingTier, CrossingSeed, CrossingPreset,
                    ["简单   基础五台", "普通   A 提速", "普通   B 平台错开", "普通   C 撤台、错开",
                     "困难   A+B 提速、错开", "困难   A+C 双台提速", "困难   B+C 双台加大错开"]);
                break;
            case PressurePlateRoom { Profile: not null }:
                Populate(PlateTier, PlateSeed, PlatePreset,
                    ["简单   基础双板", "普通   A 西侧加板", "普通   B 东侧加板", "普通   C 敌人干扰",
                     "困难   A+B 四板同步", "困难   A+C 西侧加板、敌人", "困难   B+C 东侧加板、敌人"]);
                break;
            case MultiLeverRoom:
                Populate(MultiLeverTier, MultiLeverSeed, MultiLeverPreset,
                    ["简单   基础双杆", "普通   A 北侧加杆", "普通   B 缩时", "普通   C 南侧加杆",
                     "困难   A+B 北杆、缩时", "困难   A+C 四杆同步", "困难   B+C 南杆、缩时"]);
                break;
            case PlatformRelayRoom:
                Populate(RelayTier, RelaySeed, RelayPreset,
                    ["简单   双台同步", "普通   A 双台提速", "普通   B 双杆缩时", "普通   C 错开到站",
                     "困难   A+B 提速、缩时", "困难   A+C 提速、错开", "困难   B+C 缩时、错开"]);
                break;
            default:
                Selector.Visible = false;
                break;
        }

        void Populate(PuzzleTier tier, int seed, Layout selected, string[] labels)
        {
            string name = tier switch
            {
                PuzzleTier.Simple => "简单", PuzzleTier.Normal => "普通", _ => "困难"
            };
            Selector.AddItem($"按档抽取 · {name}  #{seed}");
            foreach (string label in labels) Selector.AddItem(label);
            Selector.Select((int)selected);
        }
    }

    private void ConfigureCrossing(PitCrossingRoom crossing)
    {
        if (crossing.Selection is not { } choice) return;
        bool reduced = choice.Has(PuzzleVariable.RemovePlatforms);
        string timing = crossing.ActivePhaseDelay > 0 ? $"错开{crossing.ActivePhaseDelay:0.##%}" : "同步";
        string ids = CrossingPreset == Layout.ByTier && choice.Ids.Length > 0 ? string.Join("+", choice.Ids) + "  ·  " : "";
        float speed = choice.GetValue(PuzzleVariable.PlatformSpeedScale, 1f);
        Details.Text = $"{ids}{crossing.ActivePlatformCount} 台{timing}  ·  速度 ×{speed:0.##}";
        if (choice.Tier != PuzzleTier.Simple)
            Hint.Text = reduced
                ? "压下北杆，等平台靠近，分三次冲刺到 2 号台、4 号台和南岸"
                : "压下北杆，随台移动，等相邻平台靠拢再换台，到南岸开箱";
    }

    public override void _Process(double delta)
    {
        if (_queued || !IsInstanceValid(Trial)) return;
        if (IsInstanceValid(_gauge))
        {
            GaugePreview.Disabled = Trial.Chest.IsUnlocked || Trial.Chest.IsOpening || Trial.Chest.IsOpened
                || _gauge!.Access is TimedChestAccess { Lever.WindowOpen: true };
            GaugePreview.SetPressedNoSignal(_gauge!.Preview);
        }
        UpdateCamera();
        if (Trial.Room is SearchlightRoom) UpdateLights(delta);
        else if (ShowControls) UpdateRoomStatus();
    }

    private void UpdateRoomStatus()
    {
        var chest = Trial.Chest;
        void Describe(string progress, bool ready = false, bool warning = false, string unlocked = "请重试开箱")
        {
            Status.Text = chest.IsOpened ? "宝箱已开启" : chest.IsOpening ? "正在开箱" :
                chest.IsUnlocked ? unlocked : progress;
            Status.Modulate = new Color(warning ? "ff977c" : ready || chest.IsUnlocked ? "86f7d1" : "fff3dc");
        }
        switch (Trial.Room)
        {
            case RotorRoom rotor:
                Describe(rotor.RearOpen ? "背面可开箱" : rotor.Tracking ? "追踪中" : "等待入场", rotor.RearOpen);
                return;
            case LuggageRoom luggage:
                Describe(luggage.Passage.IsOpening ? "地板正在打开" : Player.IsFalling ? "触发坠落" :
                    luggage.OpenPit ? "坑口已打开" : !luggage.Passage.IsClosed ? "地板正在收拢" :
                    luggage.AllLit ? "踏板已压下　→" : "踏板已抬起　←", luggage.AllLit, luggage.OpenPit || luggage.Passage.IsOpening);
                Hint.Text = chest.IsOpened ? "挑战完成" :
                    Player.IsFalling ? $"回岸时扣除最大生命值的 {luggage.Passage.DamageRatio:0.##%}，从左侧重试" :
                    luggage.Passage.IsOpening ? "地板全黑前跑出坑口可避免坠落伤害" :
                    luggage.OpenPit ? "整条过道都已打开，在岸边等待地板收拢" :
                    luggage.AllLit ? "避开红光，利用中央隔断掩护，到右侧开箱" : _instruction;
                return;
            case PressurePlateRoom plates:
                if (plates.Profile != null && plates.Selection == null) { Status.Text = "配置无效，请检查输出"; return; }
                Describe($"{(plates.AllLit ? "可开箱" : "已压住")}   {plates.LitCount} / {plates.PlateCount}", plates.AllLit);
                return;
            case MusicCodeRoom music:
                Describe(music.EnteringCode ? "输入中" : "四位密码");
                return;
        }
        int count, total;
        ReboundLever? timer;
        switch (chest.AccessPolicy)
        {
            case RailTargetAccess:
                Describe("击败轨道敌人", unlocked: "已解锁，返回开箱");
                if (chest.IsUnlocked)
                {
                    Details.Text = "";
                    Hint.Text = chest.IsOpened ? "挑战完成。可重开尝试另一种打法" : "中央隔断已打开，回到左侧宝箱前交互";
                }
                return;
            case TimedChestAccess single:
                total = 1;
                count = single.Lever?.WindowOpen == true ? 1 : 0;
                timer = count == 1 && !single.Lever!.Held ? single.Lever : null;
                break;
            case MultiLeverChestAccess multi:
                total = multi.Levers.Count;
                count = multi.OpenCount;
                timer = multi.UrgentLever;
                if (StartRoom == Kind.LobbyLevers)
                {
                    Hint.Text = chest.IsOpened ? "挑战完成" : chest.IsOpening ? "正在领取奖励" :
                        multi.WindowOpen ? "四杆已压下，沿右带向上，从中间缺口左转开箱" :
                        count > 0 ? "顺着传送带奔跑，四杆同时生效才能开箱" :
                        _instruction;
                }
                break;
            default:
                Status.Text = "未配置机关";
                return;
        }

        string time = timer != null ? $"    {Mathf.Ceil(timer.Remaining * 10) / 10:0.0} 秒"
            : count > 0 ? "    持续压杆" : "";
        if (Trial.Room is MultiLeverRoom room)
        {
            if (room.Selection == null) { Status.Text = "配置无效，请检查输出"; return; }
            if (count == 0) time = $"    回弹 {room.Selection.LeverSeconds:0.#} 秒";
        }
        else if (Trial.Room is PitCrossingRoom crossing)
        {
            if (crossing.Selection == null || !IsInstanceValid(crossing.Lever)) { Status.Text = "配置无效，请检查输出"; return; }
            if (count == 0) time = $"    回弹 {crossing.Lever.ReturnSeconds:0.#} 秒";
        }
        else if (Trial.Room is PlatformRelayRoom relay)
        {
            if (relay.Selection == null) { Status.Text = "配置无效，请检查输出"; return; }
            if (count == 0) time = $"    回弹 {relay.Access.Levers[0].ReturnSeconds:0.#} 秒";
        }
        else if (count == 0 && chest.AccessPolicy is MultiLeverChestAccess { Levers.Count: > 0 } fixedLevers)
            time = $"    回弹 {fixedLevers.Levers[0].ReturnSeconds:0.#} 秒";
        string state = count == total ? "可开箱" : "已压下";
        Describe($"{state}   {count} / {total}{time}", count == total, timer?.IsWarning == true);
    }
}
