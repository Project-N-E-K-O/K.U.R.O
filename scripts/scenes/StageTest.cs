using System;
using System.Linq;
using Godot;
using Kuros.Managers;
using Kuros.Systems.Stage;
using Kuros.UI;

namespace Kuros.Scenes;

public partial class StageTest : Node2D
{
    [Export] public GridLayoutMode LayoutMode { get; set; } = GridLayoutMode.Free;
    /// <summary>仅主干分支布局生效。ExpandIntoEmpty 消耗随机空格并保留基础分支房间数。</summary>
    [Export] public GridBranchLargeRoomMode BranchLargeRoomMode { get; set; }
    [Export(PropertyHint.Range, "3,31,2,or_greater")] public int Columns { get; set; } = 5;
    [Export(PropertyHint.Range, "2,31,1,or_greater")] public int Rows { get; set; } = 5;
    /// <summary>提供缺省样板、墙集、环境光和整层外墙判定方式。布局和抽房规则仍取测试场景。</summary>
    [Export] public GridFloorConfig? RoomGeometryDefaults { get; set; }
    private Godot.Collections.Array<PackedScene> _roomTemplates = new();
    [Export] public Godot.Collections.Array<PackedScene> RoomTemplates
    {
        get => _roomTemplates.Count == 0 && RoomGeometryDefaults != null ? RoomGeometryDefaults.RoomTemplates : _roomTemplates;
        set => _roomTemplates = value;
    }
    [Export] public Godot.Collections.Array<GridLargeRoomRule> LargeRoomRules { get; set; } = new();
    [Export] public RoomCatalog? RoomCatalog { get; set; }
    [Export] public string FloorTheme { get; set; } = "C";
    [Export] public RoomDefinition? BeginRoomDefinition { get; set; }
    [Export] public RoomDefinition? EndRoomDefinition { get; set; }
    [Export] public Godot.Collections.Array<PackedScene> RoomContentScenes { get; set; } = new();
    [Export] public PackedScene? BeginRoomScene { get; set; }
    [Export] public PackedScene? EndRoomScene { get; set; }
    private GridFloorWallSet? _floorWallSet;
    [Export] public GridFloorWallSet? FloorWallSet
    {
        get => _floorWallSet ?? RoomGeometryDefaults?.FloorWallSet;
        set => _floorWallSet = value;
    }
    [Export] public GridHiddenRoomSettings? HiddenRooms { get; set; }
    /// <summary>追加隐藏房的目标数量，0 禁用；候选空格不足时生成可放置的数量并输出警告。</summary>
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int HiddenRoomCount { get; set; } = 1;
    [Export] public long LayoutSeed { get; set; }
    [Export] public Godot.Collections.Array<Vector2I> BlockedCells { get; set; } = new();
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int RandomBlockedMin { get; set; }
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int RandomBlockedMax { get; set; }
    /// <summary>包含 Begin/End 的固定主路占格数。End 从末列非首行中选择；大房间占两格即计 2；0 使用 Columns 格。</summary>
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int MainRouteRoomCount { get; set; }

    // 坐标从左上角 (0, 0) 开始。每条共享边由西侧或北侧格登记一次。
    [Export] public Godot.Collections.Array<Vector2I> ClosedEastEdges { get; set; } = new();
    [Export] public Godot.Collections.Array<Vector2I> ClosedSouthEdges { get; set; } = new();

    [ExportGroup("普通门洞")]
    /// <summary>东西墙每条共享格边沿上下方向最多连续开放的模块数。0 不限。</summary>
    [Export(PropertyHint.Range, "0,16,1,or_greater")] public int EastWestWallMaxOpenModules { get; set; }
    /// <summary>南北墙每条共享格边沿左右方向最多连续开放的模块数。0 不限。</summary>
    [Export(PropertyHint.Range, "0,16,1,or_greater")] public int NorthSouthWallMaxOpenModules { get; set; }

    private bool _debugWallFill;

    [ExportGroup("Debug")]
    /// <summary>加载既有战斗 HUD，为测试玩家提供快捷栏和金币显示。</summary>
    [Export] public bool EnableBattleHUD { get; set; } = true;
    /// <summary>仅独立测试场景使用的初始金币，不计入局内收入。</summary>
    [Export(PropertyHint.Range, "0,999999,1")] public int StartingGold { get; set; } = 100;

    /// <summary>显示没有美术覆盖的默认墙面色块。</summary>
    [Export] public bool DebugWallFill
    {
        get => _debugWallFill;
        set
        {
            _debugWallFill = value;
            if (GetNodeOrNull<Node2D>("World/WallVisuals/DebugWallFills") is { } fills) fills.Visible = value;
        }
    }

    private GridFloorGenerator? _grid;
    private BattleHUD? _ownedHUD;
    private PackedScene? _legacyBaseTemplate;
    private Godot.Collections.Array<PackedScene> _legacyLargeTemplates = new();

    public override bool _Set(StringName property, Variant value)
    {
        // 读取已有测试场景保存的旧模板字段。
        switch (property.ToString())
        {
            case "MinimumRouteLength":
                MainRouteRoomCount = GridFloorConfig.FromLegacyMinimum(value.AsInt32(), Columns);
                return true;
            case "DetourChance":
                return true;
            case "RoomScene":
                _legacyBaseTemplate = value.As<PackedScene>();
                return true;
            case "LargeRoomScenes":
                _legacyLargeTemplates = value.AsGodotArray<PackedScene>();
                return true;
            default:
                return false;
        }
    }

    public override void _Ready()
    {
        var world = GetNode<Node2D>("World");
        var player = world.GetNode<CharacterBody2D>("MainCharacter");
        var templates = RoomTemplates;
        PackedScene? legacyBase = null;
        if (templates.Count == 0 && _legacyBaseTemplate is { } oldBase)
        {
            legacyBase = oldBase;
            templates = new Godot.Collections.Array<PackedScene> { oldBase };
            foreach (var template in _legacyLargeTemplates) templates.Add(template);
        }
        // 测试场景自己的数量不回写共享资源，避免影响其他场景引用的隐藏房设置。
        var hiddenRooms = HiddenRooms?.Duplicate() as GridHiddenRoomSettings;
        if (hiddenRooms != null) hiddenRooms.MaxRooms = Mathf.Max(0, HiddenRoomCount);
        var settings = new GridFloorConfig
        {
            LayoutMode = LayoutMode,
            BranchLargeRoomMode = BranchLargeRoomMode,
            Columns = Columns,
            Rows = Rows,
            RoomTemplates = templates,
            LargeRoomRules = LargeRoomRules,
            FloorWallSet = FloorWallSet,
            AmbientLighting = RoomGeometryDefaults?.AmbientLighting,
            ExteriorBoundaryMode = RoomGeometryDefaults?.ExteriorBoundaryMode ?? GridExteriorBoundaryMode.GridBounds,
            EastWestWallMaxOpenModules = EastWestWallMaxOpenModules,
            NorthSouthWallMaxOpenModules = NorthSouthWallMaxOpenModules,
            HiddenRooms = hiddenRooms,
            RandomBlockedMin = RandomBlockedMin,
            RandomBlockedMax = RandomBlockedMax,
            MainRouteRoomCount = MainRouteRoomCount,
            BlockedCells = BlockedCells,
            ClosedEastEdges = ClosedEastEdges,
            ClosedSouthEdges = ClosedSouthEdges
        };

        var registered = GridFloorGenerator.RoomSources.FromDefinitions(
            RoomCatalog?.Rooms.AsEnumerable() ?? Enumerable.Empty<RoomDefinition>(), FloorTheme, requireEndpoints: false);
        var begins = StandaloneEndpoint(BeginRoomDefinition, BeginRoomScene, RoomType.Begin);
        var ends = StandaloneEndpoint(EndRoomDefinition, EndRoomScene, RoomType.End);
        // 显式场景覆盖普通内容池；已登记的场景保留同一目录的房型、名称和图标。
        var sources = registered.WithTestOverrides(RoomContentScenes.Count > 0
                ? RoomContentScenes.Where(scene => scene != null).Select(scene =>
                    new GridFloorGenerator.RoomSource(registered.Candidates.FirstOrDefault(source =>
                        source.ScenePath == scene.ResourcePath).Definition, scene))
                : null, begins, ends);
        var grid = new GridFloorGenerator(settings, LayoutSeed, sources, legacyBase);
        if (!grid.TryPlan(player, out string error))
        {
            GD.PushError($"[Stage_test] {error}");
            player.ProcessMode = ProcessModeEnum.Disabled;
            SetPhysicsProcess(false);
            GetNode<Label>("HUD/LayoutError").Text = error;
            return;
        }

        DebugWallFill = _debugWallFill;
        grid.Mount(world, player, GetNode<CameraZoneManager>("CameraZoneManager"),
            minimap: GetNode<StageTestMinimap>("HUD/Minimap"));
        _grid = grid;
        if (player is SamplePlayer samplePlayer)
        {
            samplePlayer.SetGold(StartingGold);
            if (EnableBattleHUD && UIManager.Instance is { } ui)
            {
                var existing = ui.GetUI<BattleHUD>("BattleHUD");
                var hud = existing ?? ui.LoadBattleHUD();
                if (hud != null)
                {
                    hud.AttachActor(samplePlayer);
                    if (existing == null) _ownedHUD = hud;
                }
            }
        }
    }

    public override void _PhysicsProcess(double delta) => _grid?.UpdatePlayerRoom();

    public override void _ExitTree()
    {
        // UIManager 是常驻节点，只卸载本测试创建的 HUD。
        if (GodotObject.IsInstanceValid(_ownedHUD) && UIManager.Instance is { } ui
            && ui.GetUI<BattleHUD>("BattleHUD") == _ownedHUD)
        {
            if (GetNodeOrNull<SamplePlayer>("World/MainCharacter") is { } player)
                _ownedHUD!.DetachActor(player);
            ui.UnloadBattleHUD();
        }
        _ownedHUD = null;
    }

    private static GridFloorGenerator.RoomSource[] StandaloneEndpoint(RoomDefinition? definition, PackedScene? scene, RoomType type) =>
        definition != null || scene != null
            ? new[] { new GridFloorGenerator.RoomSource(definition, scene, type) }
            : Array.Empty<GridFloorGenerator.RoomSource>();
}
