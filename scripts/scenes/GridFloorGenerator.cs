using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Core;
using Kuros.Fx;
using Kuros.Managers;
using Kuros.Systems.Stage;
using Kuros.Systems.Cutscene;
using Kuros.UI;
using WallBoundary = Kuros.Scenes.GridWallVisual.BoundaryKind;
using WallSide = Kuros.Scenes.GridWallVisual.WallSide;

namespace Kuros.Scenes;

internal sealed partial class GridFloorGenerator
{
    private const float PlayerClearance = 1f;
    private const float HorizontalWallModuleLength = 1600f;
    private const float VerticalWallModuleLength = 1100f;
    private const float ExtraPassageChance = 0.25f;
    private const int BlockLayoutAttempts = 8;
    private const int RoomTypeLayoutAttempts = 4;
    private static readonly Color WallColor = new("#627460");
    private static readonly Vector2I[] Directions = { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down };

    private readonly HashSet<Vector2I> _rooms = new();
    private HashSet<Vector2I>? _exteriorEmptyCells;
    private readonly HashSet<(Vector2I First, Vector2I Second)> _passages = new();
    private readonly List<Rect2> _solidWallBounds = new();
    private readonly Dictionary<(Vector2I Cell, Vector2I Side), Vector2> _interiorWallArtRanges = new();
    private readonly List<(Vector2 Start, Vector2 End, Vector2I FirstRoom, Vector2I SecondRoom)> _mapWalls = new();
    private readonly Dictionary<Vector2I, GridRoomContent> _contents = new();
    internal IEnumerable<(Node Root, RoomType Type)> MountedContents =>
        _contents.Where(pair => _plannedContents[pair.Key].Definition != null)
            .Select(pair => ((Node)pair.Value, _plannedContents[pair.Key].Definition!.RoomType));
    private readonly Dictionary<Vector2I, IReadOnlyList<CameraZoneArea>> _roomCameraAreas = new();
    private readonly HashSet<(Vector2I Cell, Vector2I Direction)> _fixedWallFaces = new();
    private readonly HashSet<(Vector2I Cell, Vector2I Direction)> _drawnExteriorSideWalls = new();

    private readonly GridFloorConfig _config;
    private readonly long _seed;
    private readonly RoomSources _roomSources;
    private readonly PackedScene? _baseTemplateOverride;
    private readonly List<RoomPlacement> _placements = new();
    private readonly Dictionary<Vector2I, RoomContentSelection> _plannedContents = new();
    private readonly List<Node> _mountedRoots = new();
    private ulong _wallRandomSeed;
    private ulong _wallRandomState;
    private int _placedBlocked;
    private int _requestedBlocked;
    private Node2D _world = null!;
    private Node2D _roomContainer = null!;
    private CharacterBody2D _player = null!;
    private StaticBody2D _walls = null!;
    private Node2D _wallVisuals = null!;
    private Node2D _debugWallFills = null!;
    private Node2D _interiorWallVisuals = null!;
    private StageTestMinimap _minimap = null!;
    private CameraZoneManager _cameraZones = null!;
    private CutsceneManager? _cutscenes;
    private bool _ownsMinimap;
    private HashSet<Vector2I> _blocked = null!;
    private HashSet<Vector2I> _closedEast = null!;
    private HashSet<Vector2I> _closedSouth = null!;
    private Vector2 _cellSize;
    private readonly Dictionary<Vector2I, LargeRoomPlacement> _largeRoomsByCell = new();
    private Vector2 _beginDoorSpan;
    private Vector2 _endDoorSpan;
    private RoomContentSelection? _beginRoom;
    private RoomContentSelection? _endRoom;
    private FixedRoomGeometry? _beginRoomGeometry;
    private FixedRoomGeometry? _endRoomGeometry;
    private Rect2 _playerFootprint;
    private Vector2 MinimumFloorSize => _playerFootprint.Size + Vector2.One * (2f * PlayerClearance);
    private Vector2I _currentRoom;
    private Vector2I BeginCell => new(0, _config.Rows / 2);
    private Vector2I _endCell;
    private Vector2I EndCell => _endCell;
    private bool SeparateBranches => _config.LayoutMode == GridLayoutMode.MainAndBranch;
    private bool ExpandBranches => SeparateBranches &&
        _config.BranchLargeRoomMode == GridBranchLargeRoomMode.ExpandIntoEmpty;
    private int TargetMainRouteCellCount => _config.MainRouteRoomCount == 0 ? _config.Columns : _config.MainRouteRoomCount;

    private readonly record struct RoomGeometry(Vector2 Size, Vector2 Center, Rect2 Floor,
        Vector2 BeginEastDoorSpan, Vector2 EndWestDoorSpan, bool IsBaseTemplate);
    private readonly record struct FixedRoomGeometry(Vector2 Anchor, Vector2 DoorSpan, float JoinDepth);
    private readonly record struct LargeRoomTemplate(PackedScene Scene, RoomGeometry Geometry, Vector2I Footprint,
        int ChancePercent, int MaxCount);
    private readonly record struct LargeRoomPlacement(LargeRoomTemplate Template, Rect2I Bounds);
    private readonly record struct RoomPlacement(PackedScene Scene, Rect2I Bounds, Vector2 Center);
    private readonly record struct RoomContentSelection(PackedScene Scene, RoomDefinition? Definition);
    private readonly record struct ContentKey(Vector2I Size, bool Branch);

    // 自由模式相同尺寸共用候选与测试轮选队列，保留原有顺序。
    private ContentKey PoolKey(Vector2I size, bool onMainRoute) => new(size, SeparateBranches && !onMainRoute);

    internal readonly record struct RoomSource(RoomDefinition? Definition, PackedScene? Scene = null,
        RoomType? TypeOverride = null)
    {
        internal string ScenePath => Definition?.ScenePath ?? Scene?.ResourcePath ?? "";
        internal RoomType RoomType => TypeOverride ?? Definition?.RoomType ?? RoomType.Combat;

        internal PackedScene? LoadScene()
        {
            if (Definition == null) return Scene;
            string path = Definition.ScenePath;
            if (string.IsNullOrWhiteSpace(path) || !ResourceLoader.Exists(path, "PackedScene")) return null;
            return RoomSceneLoader.Load(path);
        }
    }

    /// <summary>上层提供的候选快照。网格生成器只消费候选，不再查找目录或会话节点。</summary>
    internal sealed record RoomSources(IReadOnlyList<RoomSource> Candidates, bool RequireEndpoints = true)
    {
        // 这些是消费视图，不是传参时写死的四个池；完整集合保留所有房型。
        internal IEnumerable<RoomSource> Contents => Candidates.Where(source => source.RoomType.IsRandomMiddle());
        internal IReadOnlyList<RoomSource> Begins => OfType(RoomType.Begin);
        internal IReadOnlyList<RoomSource> Ends => OfType(RoomType.End);
        internal IReadOnlyList<RoomSource> Hidden => OfType(RoomType.Hidden);
        internal RoomSource[] OfType(RoomType type) => Candidates.Where(source => source.RoomType == type).ToArray();

        internal static RoomSources FromDefinitions(IEnumerable<RoomDefinition> definitions, string floorTheme,
            string middleRoomRouteTag = "", bool requireEndpoints = true)
        {
            var rooms = definitions.Where(room => room != null && room.LayoutKind == RoomLayoutKind.Grid
                && room.FloorTheme == floorTheme && !string.IsNullOrWhiteSpace(room.ScenePath)
                && (!room.RoomType.IsRandomMiddle() || string.IsNullOrWhiteSpace(middleRoomRouteTag)
                    || room.RouteTags.Contains(middleRoomRouteTag)));
            return new RoomSources(rooms.Select(room => new RoomSource(room)).ToArray(), requireEndpoints);
        }

        internal RoomSources WithTestOverrides(IEnumerable<RoomSource>? contents,
            IReadOnlyList<RoomSource> begins, IReadOnlyList<RoomSource> ends)
        {
            var candidates = Candidates.Where(source => !(contents != null && source.RoomType.IsRandomMiddle())
                && !(begins.Count > 0 && source.RoomType == RoomType.Begin)
                && !(ends.Count > 0 && source.RoomType == RoomType.End));
            return new RoomSources(candidates.Concat(contents ?? System.Array.Empty<RoomSource>())
                .Concat(begins).Concat(ends).ToArray(), RequireEndpoints);
        }
    }

    private enum RoomSeam { None, HorizontalWall, VerticalWall }
    private readonly record struct WallFace(Vector2 Inset, GridWallVisual? Visual, Vector2 ArtRange = default, bool Draw = true);
    private readonly record struct WallModules(float Start, float Length, int Count)
    {
        public float BoundaryAt(int index) => Start + index * Length;

        public static WallModules CenteredIn(float from, float to, float length)
        {
            float available = Mathf.Max(0f, to - from);
            int count = Mathf.FloorToInt(available / length);
            return new WallModules(from + (available - count * length) * 0.5f, length, count);
        }

        public (int From, int To)? PickOpening(float minimumWidth, int maxOpenModules, RandomNumberGenerator random)
        {
            // 模块等长且完整落在共同净长内。保持按起点、终点枚举，所有合法位置组合等概率。
            int required = Mathf.CeilToInt(minimumWidth / Length);
            if (required > Count) return null;
            int limit = maxOpenModules == 0 ? Count : Mathf.Min(Count, maxOpenModules);
            if (limit < required)
            {
                GD.PushWarning($"[GridFloorGenerator] 门洞上限 {limit} 个模块不足以通行，使用最少可通行的 {required} 个模块。");
                limit = required;
            }
            var openings = new List<(int From, int To)>();
            for (int from = 0; from < Count; from++)
            for (int to = from + required; to <= Count && to - from <= limit; to++)
                openings.Add((from, to));
            return openings[random.RandiRange(0, openings.Count - 1)];
        }
    }
    private readonly record struct WallEdge(
        (Vector2I First, Vector2I Second) Cells, WallFace First, WallFace Second, WallBoundary Boundary,
        WallModules? Modules);

    internal IReadOnlyList<PackedScene> PlannedScenes { get; private set; } = System.Array.Empty<PackedScene>();
    internal IReadOnlyList<string> RoomPaths { get; private set; } = System.Array.Empty<string>();
    internal IReadOnlyList<Vector2I> MainRoute { get; private set; } = System.Array.Empty<Vector2I>();
    internal IReadOnlyList<int> MainRouteCellCounts => MainRoute.Select(GetRoomCellCount).ToArray();
    internal IReadOnlyList<RoomDefinition> MainRouteDefinitions { get; private set; } = System.Array.Empty<RoomDefinition>();
    // 每个已规划的普通房间一项，包含支路，复用同一场景时仍逐间计数。
    internal IEnumerable<RoomDefinition> PlannedMiddleRooms => _plannedContents.Values
        .Select(content => content.Definition).OfType<RoomDefinition>().Where(room => room.RoomType.IsRandomMiddle());

    internal GridFloorGenerator(GridFloorConfig config, long seed, RoomSources roomSources,
        PackedScene? baseTemplateOverride = null)
    {
        _config = config;
        _seed = seed;
        _roomSources = roomSources;
        _baseTemplateOverride = baseTemplateOverride;
        _endCell = new Vector2I(config.Columns - 1, config.Rows / 2);
    }

    internal bool TryPlan(CharacterBody2D player, out string error, StageConfig? stageConfig = null)
    {
        _challengeSettings = stageConfig?.ChallengeSettings == null ? null
            : (Kuros.Systems.Challenges.ChallengeSettings)stageConfig.ChallengeSettings.Duplicate();
        error = "";
        if (!System.Enum.IsDefined(_config.LayoutMode))
        {
            error = $"未知的网格布局模式 {_config.LayoutMode}。";
            return false;
        }
        if (!System.Enum.IsDefined(_config.ExteriorBoundaryMode))
        {
            error = $"未知的外墙判定模式 {_config.ExteriorBoundaryMode}。";
            return false;
        }
        if (SeparateBranches && !System.Enum.IsDefined(_config.BranchLargeRoomMode))
        {
            error = $"未知的分支大房间模式 {_config.BranchLargeRoomMode}。";
            return false;
        }
        if (_config.Columns < 3 || _config.Columns % 2 == 0 || _config.Rows < 2)
        {
            error = "列数须为至少 3 的奇数；End 不允许位于第一行，因此至少需要 2 行。";
            return false;
        }
        if (_config.RandomBlockedMin < 0 || _config.RandomBlockedMax < _config.RandomBlockedMin)
        {
            error = "随机留空范围须满足 0 ≤ Random Blocked Min ≤ Random Blocked Max。";
            return false;
        }
        if (_config.EastWestWallMaxOpenModules < 0 || _config.NorthSouthWallMaxOpenModules < 0)
        {
            error = "普通门洞的最大开放模块数不能为负数，0 表示不限。";
            return false;
        }

        if (player.GetNodeOrNull<CollisionShape2D>("CollisionShape2D") is not { Shape: { } collision } playerShape)
        {
            error = "网格楼层需要玩家的 CollisionShape2D。";
            return false;
        }
        _playerFootprint = playerShape.Transform * collision.GetRect();
        string? roomError = ReadTemplates(out var baseTemplate, out var largeRooms);
        if (roomError != null)
        {
            error = roomError;
            return false;
        }
        RoomGeometry roomGeometry = baseTemplate.Geometry;
        _cellSize = roomGeometry.Size;
        using var random = new RandomNumberGenerator();
        if (_seed == 0)
            random.Randomize();
        else
            random.Seed = unchecked((ulong)_seed);

        // 首尾候选的抽取使用单独的随机状态，网格布局仍由原种子生成。
        using var endpointRandom = new RandomNumberGenerator { Seed = random.Seed };
        roomError = SelectEndpoint(_roomSources.Begins, begin: true, roomGeometry.Floor, endpointRandom,
                out _beginRoom, out _beginRoomGeometry)
            ?? SelectEndpoint(_roomSources.Ends, begin: false, roomGeometry.Floor, endpointRandom,
                out _endRoom, out _endRoomGeometry);
        if (roomError != null)
        {
            error = roomError;
            return false;
        }
        _beginDoorSpan = _beginRoomGeometry?.DoorSpan ?? roomGeometry.BeginEastDoorSpan;
        _endDoorSpan = _endRoomGeometry?.DoorSpan ?? roomGeometry.EndWestDoorSpan;
        if (!FitsEndpointDoor(_beginDoorSpan, roomGeometry.Floor.Position.Y, roomGeometry.Floor.End.Y) ||
            !FitsEndpointDoor(_endDoorSpan, roomGeometry.Floor.Position.Y, roomGeometry.Floor.End.Y))
        {
            error = "Begin 东门或 End 西门的门位超出可通行区域，或宽度不足，请检查样板的 Endpoint Doors。";
            return false;
        }
        _closedEast = new HashSet<Vector2I>(_config.ClosedEastEdges);
        _closedSouth = new HashSet<Vector2I>(_config.ClosedSouthEdges);
        var contentPools = LoadContentPools(stageConfig);
        if (!TryPlanLayoutAndContents(baseTemplate, largeRooms, contentPools, stageConfig, random, out error)) return false;
        PlanHiddenRooms(baseTemplate, random.Seed);

        PlannedScenes = _placements.Select(placement => placement.Scene)
            .Concat(_plannedContents.Values.Select(content => content.Scene))
            .Append(_beginRoom?.Scene)
            .Append(_endRoom?.Scene)
            .OfType<PackedScene>()
            .Where(scene => !string.IsNullOrEmpty(scene.ResourcePath))
            .DistinctBy(scene => scene.ResourcePath)
            .ToArray();
        RoomPaths = PlannedScenes.Select(scene => scene.ResourcePath).ToArray();
        // 墙体开口使用规划结束时的随机状态，提交候选方案时无需重新抽布局。
        _wallRandomSeed = random.Seed;
        _wallRandomState = random.State;
        return true;
    }

    private List<Vector2I> GetEndCellCandidates()
    {
        var candidates = new List<Vector2I>();
        for (int row = 1; row < _config.Rows; row++)
        {
            var end = new Vector2I(_config.Columns - 1, row);
            var entrance = end + Vector2I.Left;
            int directCells = Mathf.Abs(end.X - BeginCell.X) + Mathf.Abs(end.Y - BeginCell.Y) + 1;
            if (TargetMainRouteCellCount < directCells || (TargetMainRouteCellCount - directCells) % 2 != 0 ||
                _config.BlockedCells.Contains(end) || _config.BlockedCells.Contains(entrance) ||
                _closedEast.Contains(entrance))
                continue;
            candidates.Add(end);
        }
        return candidates;
    }

    private bool TryPlanLayoutAndContents((PackedScene Scene, RoomGeometry Geometry) baseTemplate,
        IReadOnlyList<LargeRoomTemplate> largeRooms, Dictionary<ContentKey, List<RoomContentSelection>> contentPools,
        StageConfig? stageConfig, RandomNumberGenerator random, out string error)
    {
        error = "";
        Vector2I begin = BeginCell;
        var endCandidates = GetEndCellCandidates();
        if (endCandidates.Count == 0)
        {
            error = $"固定主路 {TargetMainRouteCellCount} 格找不到合法的 End 位置：End 必须位于最末列且不能位于第一行，"
                + "还须满足路径奇偶性、距离及西侧入口可通行的要求。请调整主路格数、行数或手动禁放格／封边。";
            return false;
        }

        // 每份方案只抽一次，切换候选终点或重试房型时不重复抽取。
        var mergeOrder = RollLargeRooms(largeRooms, random.Seed);
        int attempts = stageConfig == null ? 1 : RoomTypeLayoutAttempts;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            for (int i = endCandidates.Count - 1; i > 0; i--)
            {
                int pick = random.RandiRange(0, i);
                (endCandidates[i], endCandidates[pick]) = (endCandidates[pick], endCandidates[i]);
            }
            // 每个候选都尝试一次，避免抽到被封边或拓扑限制的行时整层直接失败。
            foreach (var end in endCandidates)
            {
                _endCell = end;
                _blocked = new HashSet<Vector2I>(_config.BlockedCells);
                _largeRoomsByCell.Clear();
                var mainCells = new HashSet<Vector2I>();
                if (!TryGenerateLayout(begin, end, random, mainCells, out _placedBlocked, out _requestedBlocked, out error))
                    continue;

                var optionalRooms = ExpandBranches ? new Stack<Rect2I>() : null;
                foreach (var template in mergeOrder)
                {
                    bool allowMain = contentPools.ContainsKey(PoolKey(template.Footprint, true));
                    bool allowBranch = contentPools.ContainsKey(PoolKey(template.Footprint, false));
                    // 自由模式的独立测试可只验证几何，不要求提供每种尺寸的内容。
                    if (!allowMain && !allowBranch && (stageConfig != null || SeparateBranches)) continue;
                    for (int i = 0; i < template.MaxCount; i++)
                    {
                        if (PlaceLargeRoom(begin, end, template, baseTemplate.Geometry.Floor, random,
                                mainCells, allowMain, allowBranch) is not { } selected) break;
                        optionalRooms?.Push(selected);
                    }
                }

                // 扩展模式不改原通道。若配额无解，按放置逆序撤回可选大房，直至基础布局。
                while (true)
                {
                    if (TryAssignContents(out error))
                    {
                        // 选房通过后再占用随机空格，后续隐藏房只从剩余空格中选取。
                        if (ExpandBranches)
                        {
                            foreach (var cell in _largeRoomsByCell.Keys)
                                if (_blocked.Remove(cell)) _rooms.Add(cell);
                        }
                        return true;
                    }
                    if (optionalRooms == null || !optionalRooms.TryPop(out var removed)) break;
                    foreach (var cell in CellsIn(removed)) _largeRoomsByCell.Remove(cell);
                }
            }
        }
        return false;

        bool TryAssignContents(out string reason)
        {
            _placements.Clear();
            _plannedContents.Clear();
            if (!TryFindMainRoute(begin, EndCell, out var mainRoute))
            {
                reason = "当前布局未能确定符合固定占格数的唯一最短主路。";
                return false;
            }
            MainRoute = mainRoute;

            foreach (var (cell, placement) in _largeRoomsByCell)
                if (cell == placement.Bounds.Position)
                    _placements.Add(new RoomPlacement(placement.Template.Scene, placement.Bounds, placement.Template.Geometry.Center));

            foreach (Vector2I cell in _rooms)
                if (GetFixedRoomGeometry(cell) == null && !_largeRoomsByCell.ContainsKey(cell))
                    _placements.Add(new RoomPlacement(baseTemplate.Scene, new Rect2I(cell, Vector2I.One), baseTemplate.Geometry.Center));

            if (stageConfig == null)
                return TrySelectStandaloneRoomContents(contentPools, out reason);
            using var contentRandom = new RandomNumberGenerator { Seed = random.Seed, State = random.State };
            return TrySelectPlannedRoomContents(stageConfig, contentPools, contentRandom, out reason);
        }
    }

    internal void Mount(Node2D world, CharacterBody2D player, CameraZoneManager cameraZones,
        Vector2? landingPosition = null, StageTestMinimap? minimap = null)
    {
        _world = world;
        _player = player;
        _cameraZones = cameraZones;
        _cutscenes = world.GetParent().GetNodeOrNull<CutsceneManager>("CutsceneManager");
        _ownsMinimap = minimap == null;
        BindContainers(minimap);

        Vector2I begin = BeginCell;
        Vector2I end = EndCell;
        ReportLayout(_placedBlocked, _requestedBlocked);

        using var random = new RandomNumberGenerator { Seed = _wallRandomSeed, State = _wallRandomState };
        var roomInstances = BuildRooms();
        foreach (var (cell, selection) in _plannedContents)
        {
            var content = selection.Scene.Instantiate<GridRoomContent>();
            content.PrepareForGrid();
            _contents.Add(cell, content);
        }
        Node2D? beginRoom = null;
        Node2D? endRoom = null;
        if (_beginRoom is { } start && _beginRoomGeometry is { } beginGeometry)
            beginRoom = MountFixedRoom(start.Scene, begin, beginGeometry, FixedRoomNodeName(start, "CBegin", "Begin"), eastDoor: true);
        if (_endRoom is { } finish && _endRoomGeometry is { } endGeometry)
            endRoom = MountFixedRoom(finish.Scene, end, endGeometry, FixedRoomNodeName(finish, "CEnd", "End"), eastDoor: false);
        // 大房间扩展和隐藏房已落位。固定墙、生成墙、转角和地面共用这份轮廓。
        _exteriorEmptyCells = _config.ExteriorBoundaryMode == GridExteriorBoundaryMode.RoomContour
            ? FindExteriorEmptyCells(new Vector2I(_config.Columns, _config.Rows), _rooms) : null;
        ConfigureFixedWalls(roomInstances, beginRoom, endRoom);
        BuildWalls(roomInstances, random);
        BuildWallCornerAnchors(roomInstances);
        ConfigureRoomFloors(roomInstances, beginRoom, endRoom);
        MountRoomContents(roomInstances);
        MountHiddenPortals(roomInstances);
        if (_config.AmbientLighting is { } profile)
        {
            var lighting = AddRoot(_world, new AmbientLighting2D { Name = "AmbientLighting", Profile = profile });
            foreach (var owner in roomInstances.Values.Distinct().Cast<Node2D>().Append(beginRoom).Append(endRoom))
            {
                if (owner?.GetChildren(true).OfType<RoomScope2D>().FirstOrDefault() is not { } scope) continue;
                var relative = lighting.GlobalTransform.AffineInverse() * scope.GlobalTransform;
                lighting.AddRoom(owner, relative * scope.Bounds);
            }
        }

        _player.GetNodeOrNull<Kuros.Actors.Heroes.PlayerFallController>("FallController")?.ResetSafeHistory();
        if (landingPosition is { } target)
            _player.GlobalPosition = target;
        else if (beginRoom != null)
            _player.GlobalPosition = beginRoom.GetNode<Node2D>("PlayerSpawnPoint").GlobalPosition;
        else
        {
            var beginFloor = GetRoomFloor(roomInstances[begin], begin);
            var clearance = Vector2.One * PlayerClearance;
            _player.Position = CellCenter(begin).Clamp(
                beginFloor.Position - _playerFootprint.Position + clearance,
                beginFloor.End - _playerFootprint.End - clearance);
        }
        _player.ForceUpdateTransform();
        _player.ResetPhysicsInterpolation();
        foreach (var node in _world.GetTree().GetNodesInGroup("companions"))
            if (node is Kuros.Companions.P2CompanionController companion &&
                _world.IsAncestorOf(companion) && companion.Player == _player)
                companion.SnapToPlayer();
        _minimap.Configure(new Vector2I(_config.Columns, _config.Rows), begin, end, _rooms, _mapWalls,
            GetMinimapRooms(), _passages.Concat(_hiddenDoors.Keys).ToArray(), _hiddenDoors.Keys.ToArray());
        _currentRoom = begin;
        SwitchRoomCamera(begin);
        if (landingPosition.HasValue) UpdatePlayerRoom();
        if (_cameraZones.TargetCamera is CameraFollow cameraFollow)
        {
            cameraFollow.SnapToTarget();
            cameraFollow.ResetPhysicsInterpolation();
        }
        _cameraZones.TargetCamera?.ForceUpdateScroll();
    }

    internal void UpdatePlayerRoom(bool committedPortalTransfer = false)
    {
        bool cutscenePlaying = _cutscenes?.IsPlaying == true;
        if (_ownsMinimap) _minimap.Visible = !cutscenePlaying;
        if (cutscenePlaying && !committedPortalTransfer) return;

        Vector2 gridPosition = _player.Position / _cellSize;
        var cell = new Vector2I(Mathf.FloorToInt(gridPosition.X), Mathf.FloorToInt(gridPosition.Y));
        if (!_rooms.Contains(cell))
        {
            // End 东侧电梯在格网外。回到格内时恢复本房间的相机区。
            if (_endRoomGeometry.HasValue && _currentRoom == EndCell && cell.X >= _config.Columns)
                _currentRoom = new Vector2I(-1, -1);
            return;
        }
        Vector2I room = GetRoomBounds(cell).Position;
        if (!CanEnterHiddenRoom(room)) return;
        if (room == _currentRoom) return;
        _currentRoom = room;
        SwitchRoomCamera(room);
        _minimap.EnterRoom(GetRoomBounds(room));
    }

    internal void Clear()
    {
        if (GodotObject.IsInstanceValid(_cameraZones))
        {
            _cameraZones.ClearRoomCameraAreas();
            foreach (var areas in _roomCameraAreas.Values)
                foreach (var zone in areas)
                    _cameraZones.UnregisterZone(zone.ZoneName);
            _cameraZones.UnregisterZone("Stage_Global");
        }

        foreach (var content in _contents.Values)
            if (GodotObject.IsInstanceValid(content) && content.GetParent() == null)
                content.Free();

        foreach (Node node in _mountedRoots)
            if (GodotObject.IsInstanceValid(node))
                node.Free();
        _mountedRoots.Clear();
        _roomCameraAreas.Clear();
        _contents.Clear();
        _mapWalls.Clear();
        _solidWallBounds.Clear();
        _fixedWallFaces.Clear();
        _drawnExteriorSideWalls.Clear();
        _exteriorEmptyCells = null;
        _interiorWallArtRanges.Clear();
        _hiddenRooms.Clear();
        _hiddenDoors.Clear();
        _hiddenConnections.Clear();
    }

    private void BindContainers(StageTestMinimap? minimap)
    {
        if (minimap != null)
        {
            _roomContainer = _world.GetNode<Node2D>("Rooms");
            _walls = _world.GetNode<StaticBody2D>("Walls");
            _walls.AddToGroup(ThrowWallCollision.GroupName);
            _wallVisuals = _world.GetNode<Node2D>("WallVisuals");
            _interiorWallVisuals = _world.GetNode<Node2D>("InteriorWallVisuals");
            _debugWallFills = _wallVisuals.GetNode<Node2D>("DebugWallFills");
            _minimap = minimap;
            return;
        }

        _roomContainer = AddRoot(_world, new Node2D { Name = "Rooms", YSortEnabled = true });
        _walls = AddRoot(_world, new StaticBody2D { Name = "Walls", CollisionMask = 0 });
        _walls.AddToGroup(ThrowWallCollision.GroupName);
        _wallVisuals = AddRoot(_world, new Node2D { Name = "WallVisuals", YSortEnabled = true });
        _interiorWallVisuals = AddRoot(_world, new Node2D { Name = "InteriorWallVisuals", YSortEnabled = true });
        _debugWallFills = new Node2D { Name = "DebugWallFills", Visible = false };
        _wallVisuals.AddChild(_debugWallFills);

        var hud = AddRoot(_world.GetParent(), new CanvasLayer { Name = "GridFloorHUD", Layer = 20 });
        _minimap = GD.Load<PackedScene>("res://scenes/ui/hud/GridMinimap.tscn").Instantiate<StageTestMinimap>();
        hud.AddChild(_minimap);
    }

    private T AddRoot<T>(Node parent, T node) where T : Node
    {
        parent.AddChild(node);
        _mountedRoots.Add(node);
        return node;
    }

    private string? ReadTemplates(out (PackedScene Scene, RoomGeometry Geometry) baseTemplate,
        out List<LargeRoomTemplate> largeRooms)
    {
        baseTemplate = default;
        largeRooms = new List<LargeRoomTemplate>();
        var templates = new List<(PackedScene Scene, RoomGeometry Geometry)>();
        foreach (var scene in _config.RoomTemplates)
        {
            if (scene == null) continue;
            if (ReadRoomTemplate(scene, out var geometry) is { } error)
                return $"房间样板 {scene.ResourcePath} 配置有误。{error}";
            templates.Add((scene, geometry));
        }

        var bases = templates.Where(template => _baseTemplateOverride == null
            ? template.Geometry.IsBaseTemplate : template.Scene == _baseTemplateOverride).ToArray();
        if (bases.Length != 1)
            return "RoomTemplates 须包含一个 IsBaseTemplate 基础格样板。";

        baseTemplate = bases[0];
        var rules = new Dictionary<PackedScene, GridLargeRoomRule>();
        foreach (var rule in _config.LargeRoomRules)
        {
            if (rule?.Template is not { } target || target == baseTemplate.Scene || !_config.RoomTemplates.Contains(target))
                return "LargeRoomRules 须引用 RoomTemplates 中的非基础模板。";
            if (!rules.TryAdd(target, rule))
                return $"大房间模板 {target.ResourcePath} 重复配置了合并规则。";
            if (rule.ChancePercent is < 0 or > 100 || rule.MaxCount < 0)
                return $"大房间模板 {target.ResourcePath} 的概率须为 0～100%，数量上限不能为负数。";
        }
        foreach (var (scene, geometry) in templates)
        {
            if (scene == baseTemplate.Scene) continue;
            if (largeRooms.Any(template => template.Scene == scene)) continue;
            if (!GridRoomTemplate.TryGetFootprint(geometry.Size, baseTemplate.Geometry.Size, out var rounded) ||
                rounded == Vector2I.One)
                return $"房间样板 {scene.ResourcePath} 的 AreaSize 须占用两个或更多完整基础格。";
            rules.TryGetValue(scene, out var rule);
            largeRooms.Add(new LargeRoomTemplate(scene, geometry, rounded, rule?.ChancePercent ?? 100, rule?.MaxCount ?? 1));
        }
        return null;
    }

    private string? ReadRoomTemplate(PackedScene scene, out RoomGeometry geometry)
    {
        geometry = default;
        if (!scene.CanInstantiate()) return "房间样板场景无效。";
        var instance = scene.Instantiate();

        try
        {
            if (instance is not GridRoomTemplate sample)
                return "房间样板根节点须挂载 GridRoomTemplate。";

            var cameraZone = sample.GetNodeOrNull<CameraZoneArea>("CameraZone");
            if (!sample.TryGetAreaSize(out var center, out var size) ||
                cameraZone?.GetNodeOrNull<CollisionShape2D>("CollisionShape2D")?.Shape is not RectangleShape2D)
                return "房间样板须含有效的矩形 AreaSize 和 CameraZone。";

            if (!sample.HasPositiveWallDepths)
                return "房间四边的墙深须大于 0。";

            Rect2 floor = sample.GetWalkableBounds(new Rect2(Vector2.Zero, size));
            Vector2 floorSize = floor.Size;
            if (!(floorSize.X >= MinimumFloorSize.X && floorSize.Y >= MinimumFloorSize.Y))
                return "房间墙深过大，剩余地板无法容纳玩家碰撞体。";

            geometry = new RoomGeometry(size, center, floor,
                sample.BeginEastDoorSpan, sample.EndWestDoorSpan, sample.IsBaseTemplate);
            return null;
        }
        finally
        {
            instance.Free();
        }
    }

    private Vector2 CellCenter(Vector2I cell) => ((Vector2)cell + Vector2.One * 0.5f) * _cellSize;

    private string? SelectEndpoint(IReadOnlyList<RoomSource> candidates, bool begin, Rect2 floor,
        RandomNumberGenerator random, out RoomContentSelection? selection, out FixedRoomGeometry? geometry)
    {
        selection = null;
        geometry = null;
        string role = begin ? "Begin" : "End";
        if (candidates.Count == 0)
            return _roomSources.RequireEndpoints ? $"房间目录缺少匹配的网格 {role} 候选。" : null;

        var order = candidates.ToArray();
        for (int i = order.Length - 1; i > 0; i--)
        {
            int other = random.RandiRange(0, i);
            (order[i], order[other]) = (order[other], order[i]);
        }

        string? error = null;
        foreach (var candidate in order)
        {
            if (candidate.LoadScene() is { } scene && scene.CanInstantiate())
            {
                error = ReadFixedRoom(scene, floor, begin, out geometry);
                if (error == null)
                {
                    selection = new RoomContentSelection(scene, candidate.Definition);
                    return null;
                }
            }
            else
                error = $"网格 {role} 的场景无效：{candidate.ScenePath}";

            if (order.Length > 1) GD.PushWarning($"[GridFloorGenerator] {error}");
        }
        return error;
    }

    private string? ReadFixedRoom(PackedScene scene, Rect2 floor, bool begin, out FixedRoomGeometry? geometry)
    {
        geometry = null;

        Node instance = scene.Instantiate();
        try
        {
            if (instance is not Node2D room ||
                room.GetNodeOrNull<Marker2D>("GridConnection") is not { } anchor ||
                anchor.GetNodeOrNull<Marker2D>("Top") is not { } top ||
                anchor.GetNodeOrNull<Marker2D>("Bottom") is not { } bottom ||
                room.GetNodeOrNull<CameraZoneArea>("CameraZone")?
                    .GetNodeOrNull<CollisionShape2D>("CollisionShape2D")?.Shape is not RectangleShape2D ||
                (begin && room.GetNodeOrNull<Node2D>("PlayerSpawnPoint") == null))
                return $"固定房 {scene.ResourcePath} 缺少 GridConnection/Top、Bottom、CameraZone 或入口出生点。";

            // 锚点对齐格边中点。门洞为固定房开口与普通房可通行范围的交集。
            Vector2 span = new(Mathf.Max(floor.Position.Y, _cellSize.Y * 0.5f + top.Position.Y),
                Mathf.Min(floor.End.Y, _cellSize.Y * 0.5f + bottom.Position.Y));
            if (!FitsEndpointDoor(span, floor.Position.Y, floor.End.Y))
                return $"固定房 {scene.ResourcePath} 的门洞与相邻格没有足够的共同通行宽度。";

            float joinDepth = begin ? _cellSize.X - floor.End.X : floor.Position.X;
            geometry = new FixedRoomGeometry(anchor.Position, span, joinDepth);
            return null;
        }
        finally
        {
            instance.Free();
        }
    }

    private static string FixedRoomNodeName(RoomContentSelection? selection, string fallback, string suffix)
    {
        string theme = selection?.Definition?.FloorTheme ?? "";
        return string.IsNullOrWhiteSpace(theme) ? fallback : theme + suffix;
    }

    private Node2D MountFixedRoom(PackedScene scene, Vector2I cell, FixedRoomGeometry geometry, string name, bool eastDoor)
    {
        var room = scene.Instantiate<Node2D>();
        // 过场资源从 CutsceneManager 定位 World/<主题>Begin 与 World/<主题>End（如 BBegin/CBegin、BEnd/CEnd）。
        ChallengeRoomSelection.ConfigureContext(room, _challengeSettings);
        room.Name = name;
        room.Position = CellCenter(cell) + Vector2.Right * (_cellSize.X * (eastDoor ? 0.5f : -0.5f)) - geometry.Anchor;
        var zone = room.GetNode<CameraZoneArea>("CameraZone");
        var areas = new List<CameraZoneArea> { zone };
        CollectCameraAreas(room);
        void CollectCameraAreas(Node parent)
        {
            foreach (Node child in parent.GetChildren())
            {
                if (child is CameraZoneArea area && area != zone) areas.Add(area);
                CollectCameraAreas(child);
            }
        }
        for (int i = 0; i < areas.Count; i++)
        {
            areas[i].UseLocalVerticalLimits = true;
            areas[i].ZoneName = i == 0 ? GetZoneName(cell) : $"{GetZoneName(cell)}_Sub{i}";
            areas[i].IsRoomManaged = true;
            areas[i].Monitoring = false;
        }
        AddRoot(_world, room);
        RoomScope2D.Attach(room, new Rect2((Vector2)cell * _cellSize, _cellSize), extensions: areas,
            footprint: room.GetNodeOrNull<CollisionShape2D>("AreaSize/CollisionShape2D"));
        RegisterRoomCameras(cell, areas);
        return room;
    }

    private FixedRoomGeometry? GetFixedRoomGeometry(Vector2I cell) =>
        cell == BeginCell ? _beginRoomGeometry : cell == EndCell ? _endRoomGeometry : null;

    private Rect2I GetRoomBounds(Vector2I cell) =>
        _largeRoomsByCell.TryGetValue(cell, out var placement) ? placement.Bounds : new Rect2I(cell, Vector2I.One);

    private Dictionary<Vector2I, (Rect2I Bounds, RoomDefinition? Definition)> GetMinimapRooms()
    {
        var rooms = new Dictionary<Vector2I, (Rect2I Bounds, RoomDefinition? Definition)>();
        foreach (var placement in _placements)
        {
            Vector2I cell = placement.Bounds.Position;
            rooms[cell] = (placement.Bounds, _plannedContents.GetValueOrDefault(cell).Definition);
        }
        rooms[BeginCell] = (GetRoomBounds(BeginCell), _beginRoom?.Definition);
        rooms[EndCell] = (GetRoomBounds(EndCell), _endRoom?.Definition);
        return rooms;
    }

    private string GetZoneName(Vector2I cell) => $"GridFloor_{_roomContainer.GetInstanceId()}_R{cell.Y}_C{cell.X}";

    private void RegisterRoomCamera(Vector2I cell, CameraZoneArea zone)
    {
        zone.IsRoomManaged = true;
        RegisterRoomCameras(cell, new[] { zone });
    }

    private void RegisterRoomCameras(Vector2I cell, IReadOnlyList<CameraZoneArea> areas)
    {
        _roomCameraAreas.Add(cell, areas);
        foreach (var zone in areas)
            _cameraZones.RegisterZone(zone.ZoneName, zone.ComputeWorldBounds(), zone.ZoomLevel);
    }

    private void SwitchRoomCamera(Vector2I cell)
    {
        _cameraZones.ActivateRoomCameraAreas(_roomCameraAreas[cell]);
    }

    private Dictionary<Vector2I, GridRoomTemplate> BuildRooms()
    {
        var instances = new Dictionary<Vector2I, GridRoomTemplate>(_rooms.Count);
        foreach (var (scene, bounds, center) in _placements)
        {
            Vector2I cell = bounds.Position;
            var room = scene.Instantiate<GridRoomTemplate>();
            room.Name = $"Room_R{cell.Y}_C{cell.X}";
            room.Position = ((Vector2)cell + (Vector2)bounds.Size * 0.5f) * _cellSize - center;
            var zone = room.GetNode<CameraZoneArea>("CameraZone");
            zone.ZoneName = GetZoneName(cell);
            // 以跨格为切换时机，包含 AreaSize 和 CameraZone 之间的接缝。
            zone.Monitoring = false;
            _roomContainer.AddChild(room);
            RoomScope2D.Attach(room, new Rect2((Vector2)cell * _cellSize, (Vector2)bounds.Size * _cellSize));
            RegisterRoomCamera(cell, zone);
            foreach (var occupied in CellsIn(bounds))
                instances.Add(occupied, room);
        }

        return instances;
    }

    private bool IsInsideGrid(Vector2I cell) => cell.X >= 0 && cell.X < _config.Columns && cell.Y >= 0 && cell.Y < _config.Rows;

    private Dictionary<ContentKey, List<RoomContentSelection>> LoadContentPools(StageConfig? config = null)
    {
        var contentPools = new Dictionary<ContentKey, List<RoomContentSelection>>();
        foreach (var candidate in _roomSources.Contents)
        {
            if (config != null && candidate.Definition is { RoomType: RoomType.Challenge } challenge
                && !ChallengeRoomSelection.IsEnabled(challenge,config)) continue;
            // 显式场景是测试适配器的输入；有定义的房间必须属于普通房型。
            if (candidate.Definition is { } definition && !definition.RoomType.IsRandomMiddle()) continue;
            if (candidate.LoadScene() is not { } scene || !scene.CanInstantiate())
            {
                GD.PushWarning($"[GridFloorGenerator] 房间内容的场景无效：{candidate.ScenePath}");
                continue;
            }

            var instance = scene.Instantiate();
            if (instance is GridRoomContent content && content.Footprint.X > 0 && content.Footprint.Y > 0)
            {
                var selection = new RoomContentSelection(scene, candidate.Definition);
                if (!SeparateBranches || candidate.Definition?.AllowsGridPosition(true) != false)
                    Add(PoolKey(content.Footprint, true), selection);
                if (SeparateBranches && candidate.Definition?.AllowsGridPosition(false) != false)
                    Add(PoolKey(content.Footprint, false), selection);
            }
            else
                GD.PushWarning($"[GridFloorGenerator] 房间内容 {scene.ResourcePath} 须使用 GridRoomContent 并设置正数占格尺寸。");
            instance.Free();
        }
        return contentPools;

        void Add(ContentKey key, RoomContentSelection selection)
        {
            if (!contentPools.TryGetValue(key, out var pool))
                contentPools.Add(key, pool = new List<RoomContentSelection>());
            pool.Add(selection);
        }
    }

    private string MissingContent(ContentKey key)
    {
        string position = SeparateBranches ? (key.Branch ? "分支" : "主干") : "网格";
        return $"{position}房间缺少 {key.Size.X}×{key.Size.Y} 的可用内容，请检查占格尺寸和路线标签。";
    }

    private bool TrySelectStandaloneRoomContents(Dictionary<ContentKey, List<RoomContentSelection>> contentPools,
        out string error)
    {
        error = "";
        var rotations = contentPools.ToDictionary(pair => pair.Key, pair => new Queue<RoomContentSelection>(pair.Value));
        foreach (var placement in _placements)
        {
            Rect2I bounds = placement.Bounds;
            Vector2I cell = bounds.Position;
            if (cell == BeginCell || cell == EndCell) continue;
            var key = PoolKey(bounds.Size, MainRoute.Contains(cell));
            if (!rotations.TryGetValue(key, out var pool))
            {
                if (!SeparateBranches) continue;
                error = MissingContent(key);
                return false;
            }

            var selection = pool.Dequeue();
            pool.Enqueue(selection);
            _plannedContents.Add(cell, selection);
        }
        return true;
    }

    private bool TrySelectPlannedRoomContents(StageConfig config,
        Dictionary<ContentKey, List<RoomContentSelection>> contentPools, RandomNumberGenerator random, out string error)
    {
        error = "";
        if (_beginRoom?.Definition is not { } begin || _endRoom?.Definition is not { } end)
        {
            error = "主路线需要目录中的 Begin 和 End 房间定义。";
            return false;
        }

        var typedPools = contentPools.ToDictionary(pair => pair.Key, pair => pair.Value
            .Where(selection => selection.Definition != null)
            .GroupBy(selection => selection.Definition!.RoomType)
            .ToDictionary(group => group.Key, group => group.DistinctBy(selection => selection.Scene).ToArray()));
        var typeCounts = typedPools.ToDictionary(pair => pair.Key,
            pair => (IReadOnlyDictionary<RoomType, int>)pair.Value.ToDictionary(type => type.Key, type => type.Value.Length));
        // 主路按通行顺序，支路按装配顺序。合并后的大房间只提供一个槽。
        var mainRooms = MainRoute.ToHashSet();
        var slots = MainRoute.Skip(1).SkipLast(1).Select(GetRoomBounds).ToList();
        int mainRouteCount = slots.Count;
        slots.AddRange(_placements.Select(p => p.Bounds).Where(bounds => !mainRooms.Contains(bounds.Position)));
        var slotCandidates = new List<IReadOnlyDictionary<RoomType, int>>(slots.Count);
        var keys = slots.Select((slot, index) => PoolKey(slot.Size, index < mainRouteCount)).ToArray();
        foreach (var key in keys)
        {
            if (!typeCounts.TryGetValue(key, out var pool) || pool.Count == 0)
            {
                error = MissingContent(key);
                return false;
            }
            slotCandidates.Add(pool);
        }
        var types = RoomRoutePlanner.PlanGrid(config, slotCandidates, mainRouteCount, random);
        if (types == null)
        {
            error = "网格房型候选无法满足全层数量、权重或主路连续限制。";
            return false;
        }

        var remaining = new Dictionary<(Vector2I Size, RoomType Type, ChallengeKind Kind), List<RoomContentSelection>>();
        var definitions = new List<RoomDefinition>(MainRoute.Count) { begin };
        for (int i = 0; i < slots.Count; i++)
        {
            Vector2I room = slots[i].Position;
            Vector2I size = slots[i].Size;
            RoomType type = types[i];
            var source = typedPools[keys[i]][type];
            var kind = ChallengeKind.Combat;
            if (type == RoomType.Challenge)
            {
                if (ChallengeRoomSelection.PickKind(source.Select(s => s.Definition!), config, random) is not { } selected)
                {
                    error = "挑战房子类型没有正权重候选。";
                    return false;
                }
                kind = selected;
                source = source.Where(s => s.Definition!.ChallengeKind == kind).ToArray();
            }

            // 支路仍可直接复用场景，不占用电梯预览的位置。
            if (i >= mainRouteCount)
            {
                _plannedContents.Add(room, source[random.RandiRange(0, source.Length - 1)]);
                continue;
            }
            if (!remaining.TryGetValue((size, type, kind), out var available))
                remaining.Add((size, type, kind), available = new List<RoomContentSelection>());
            if (available.Count == 0) available.AddRange(source);

            int pick = random.RandiRange(0, available.Count - 1);
            RoomContentSelection selection = available[pick];
            available.RemoveAt(pick);
            _plannedContents.Add(room, selection);
            definitions.Add(selection.Definition!);
        }
        definitions.Add(end);
        MainRouteDefinitions = definitions.AsReadOnly();
        return true;
    }

    private Kuros.Systems.Challenges.ChallengeSettings? _challengeSettings;
    private void MountRoomContents(Dictionary<Vector2I, GridRoomTemplate> rooms)
    {
        foreach (var (cell, content) in _contents)
        {
            ChallengeRoomSelection.ConfigureContext(content, _challengeSettings);
            rooms[cell].AddChild(content);
            content.BindFloorMap(_plannedContents[cell].Definition?.RoomType, rooms[cell], _player, _minimap);
        }
    }

    private void ConfigureRoomFloors(Dictionary<Vector2I, GridRoomTemplate> rooms, Node2D? beginRoom, Node2D? endRoom)
    {
        foreach (var (cell, room) in rooms)
            if (cell == GetRoomBounds(cell).Position)
                Apply(room, HasNorthExteriorWall(GetRoomBounds(cell)));
        // 内容此时尚未入树，与几何样板分别配置，避免依赖地面节点的名字或固定路径。
        foreach (var (cell, content) in _contents)
            Apply(content, HasNorthExteriorWall(GetRoomBounds(cell)));
        if (beginRoom != null) Apply(beginRoom, HasNorthExteriorWall(GetRoomBounds(BeginCell)));
        if (endRoom != null) Apply(endRoom, HasNorthExteriorWall(GetRoomBounds(EndCell)));

        static void Apply(Node root, bool northExterior)
        {
            if (root is GridRoomFloorVisual floor) floor.ApplyNorthExterior(northExterior);
            foreach (Node child in root.GetChildren()) Apply(child, northExterior);
        }
    }

    private bool HasNorthExteriorWall(Rect2I bounds)
    {
        // 只检查整间房的北边界；大房间内部的分格线不作为北墙。
        for (int x = bounds.Position.X; x < bounds.End.X; x++)
            if (ClassifyWallBoundary(new Vector2I(x, bounds.Position.Y) + Vector2I.Up) == WallBoundary.Exterior)
                return true;
        return false;
    }

    private void ConfigureFixedWalls(Dictionary<Vector2I, GridRoomTemplate> rooms, Node2D? beginRoom, Node2D? endRoom)
    {
        var walls = new List<(GridFixedWall Wall, Vector2I Direction, List<Vector2I> Cells)>();
        // 内容场景可以在相同格段提供比房间骨架更具体的固定美术。
        foreach (var (cell, content) in _contents) Collect(content, GetRoomBounds(cell));
        foreach (var (cell, room) in rooms)
        {
            var bounds = GetRoomBounds(cell);
            if (cell == bounds.Position) Collect(room, bounds);
        }
        if (beginRoom != null) Collect(beginRoom, GetRoomBounds(BeginCell));
        if (endRoom != null) Collect(endRoom, GetRoomBounds(EndCell));

        // 先确认所有房间自己的墙面，再处理对侧背面。邻居的独立墙面优先于背面素材。
        foreach (var (wall, direction, cells) in walls)
        {
            if (wall.BackFace is not { } backFace) continue;
            backFace.Visible = wall.ReplaceOppositeFace && cells.TrueForAll(cell =>
                _rooms.Contains(cell + direction) && !_fixedWallFaces.Contains((cell + direction, -direction)));
        }

        foreach (var (wall, direction, cells) in walls)
            if (wall.ReplaceOppositeFace)
                foreach (var cell in cells)
                    _fixedWallFaces.Add((cell + direction, -direction));

        void Collect(Node2D room, Rect2I bounds)
        {
            if (room.GetNodeOrNull<Node2D>("FixedWalls") is not { Visible: true } container) return;
            foreach (var child in container.GetChildren())
            {
                if (child is not GridFixedWall wall || !wall.Visible) continue;
                Vector2I direction = wall.Side switch
                {
                    WallSide.North => Vector2I.Up,
                    WallSide.East => Vector2I.Right,
                    WallSide.South => Vector2I.Down,
                    _ => Vector2I.Left
                };
                bool horizontal = direction.X == 0;
                int length = horizontal ? bounds.Size.X : bounds.Size.Y;
                int count = wall.SegmentCount == 0 ? length - wall.FirstSegment : wall.SegmentCount;
                if (wall.FirstSegment < 0 || wall.FirstSegment >= length || count <= 0 || count > length - wall.FirstSegment)
                {
                    wall.Hide();
                    GD.PushWarning($"[Stage_test] {room.Name}/{wall.Name} 的固定墙覆盖范围超出了房间边界。");
                    continue;
                }

                Vector2I firstCell = bounds.Position + new Vector2I(
                    direction == Vector2I.Right ? bounds.Size.X - 1 : 0,
                    direction == Vector2I.Down ? bounds.Size.Y - 1 : 0);
                Vector2I along = horizontal ? Vector2I.Right : Vector2I.Down;
                var cells = new List<Vector2I>(count);
                for (int i = 0; i < count; i++)
                    cells.Add(firstCell + along * (wall.FirstSegment + i));

                if (wall.Boundary != WallBoundary.Any &&
                    cells.Exists(cell => ClassifyWallBoundary(cell + direction) != wall.Boundary))
                {
                    wall.Hide();
                    continue;
                }

                // 固定美术整块使用。覆盖范围有门洞时把这块交还给常规墙面生成。
                if (cells.Exists(cell => _passages.Contains(SharedEdge(cell, cell + direction)) ||
                    _hiddenDoors.ContainsKey(SharedEdge(cell, cell + direction))))
                {
                    wall.Hide();
                    continue;
                }
                if (cells.Exists(cell => _fixedWallFaces.Contains((cell, direction))))
                {
                    wall.Hide();
                    GD.PushWarning($"[Stage_test] {room.Name}/{wall.Name} 与同一面上的固定墙重复覆盖。");
                    continue;
                }

                walls.Add((wall, direction, cells));
                foreach (var cell in cells)
                    _fixedWallFaces.Add((cell, direction));
            }
        }
    }

    private bool IsAvailableCell(Vector2I cell) => IsInsideGrid(cell) && !_blocked.Contains(cell);

    private static (Vector2I First, Vector2I Second) SharedEdge(Vector2I cell, Vector2I neighbor) =>
        cell.X > neighbor.X || cell.Y > neighbor.Y ? (neighbor, cell) : (cell, neighbor);

    private bool IsForcedClosed(Vector2I first, Vector2I second) =>
        (first.Y == second.Y ? _closedEast : _closedSouth).Contains(first);

    private bool CanOpenEdge(Vector2I cell, Vector2I neighbor)
    {
        var (first, second) = SharedEdge(cell, neighbor);
        return IsAvailableCell(neighbor) && !IsForcedClosed(first, second);
    }

    private bool TryGenerateLayout(Vector2I begin, Vector2I end, RandomNumberGenerator random,
        HashSet<Vector2I> mainCells, out int placed, out int requestedBlocked, out string error)
    {
        error = "";
        placed = 0;
        requestedBlocked = 0;
        if (!IsAvailableCell(begin) || !IsAvailableCell(end))
        {
            error = "入口和 Boss／出口不能设为禁放格。";
            return false;
        }

        var beginExit = begin + Vector2I.Right;
        if (!CanOpenEdge(begin, beginExit))
        {
            error = $"Begin 房通过东侧接入地图，请保留东邻格 {beginExit} 并解除两房之间的封边。";
            return false;
        }

        var bossEntrance = end + Vector2I.Left;
        if (!CanOpenEdge(end, bossEntrance))
        {
            error = $"Boss 房只能从西侧进入，请保留西邻格 {bossEntrance} 并解除两房之间的封边。";
            return false;
        }

        int roomCount = 2;
        for (int y = 0; y < _config.Rows; y++)
        for (int x = 0; x < _config.Columns; x++)
        {
            var cell = new Vector2I(x, y);
            if (cell == begin || cell == end || !IsAvailableCell(cell)) continue;
            roomCount++;
        }

        var manualDistances = FindRoomDistances(beginExit, passagesOnly: false, excludeEndpoints: true);
        if (manualDistances.Count != roomCount - 2)
        {
            error = "绕开 Begin 和 Boss 房时，有普通房间无法从 Begin 东邻格到达，请检查手动禁放格和封闭边。";
            return false;
        }

        int mainRouteCells = TargetMainRouteCellCount;
        int directCells = Mathf.Abs(end.X - begin.X) + Mathf.Abs(end.Y - begin.Y) + 1;
        // 先在单格拓扑中保留固定主路；四向网格每次绕路增加偶数格，不能静默向上取整。
        if (mainRouteCells < directCells || mainRouteCells > roomCount || (mainRouteCells - directCells) % 2 != 0)
        {
            error = $"Main Route Room Count = {mainRouteCells} 不可用：包含 Begin、End 的主路须为 {directCells}～{roomCount} 格，"
                + $"且与直线主路 {directCells} 格的差须为偶数。";
            return false;
        }
        // 随机留空是硬约束：先与路线所需的可用格数取交集，不能降到配置下限以下。
        int maxBlocked = Mathf.Min(_config.RandomBlockedMax, roomCount - mainRouteCells);
        if (_config.RandomBlockedMin > maxBlocked)
        {
            error = $"随机留空范围 {_config.RandomBlockedMin}～{_config.RandomBlockedMax} 格与固定主路 {mainRouteCells} 格冲突："
                + $"当前 {roomCount} 个可用格至少须保留 {mainRouteCells} 格，最多只能随机留空 {maxBlocked} 格。";
            return false;
        }
        // 每个主干中间格已用两条边连接前后房。实际可接分支的邻格还受边界、封边和共用邻格限制。
        int minBlocked = _config.RandomBlockedMin;
        if (SeparateBranches)
        {
            minBlocked = Mathf.Max(minBlocked, roomCount - mainRouteCells - 2 * (mainRouteCells - 2));
            if (minBlocked > maxBlocked)
            {
                error = $"直连主干的分支容量不足，至少需要 {minBlocked} 个随机空格，当前上限为 {maxBlocked}。";
                return false;
            }
        }
        requestedBlocked = minBlocked == maxBlocked ? minBlocked : random.RandiRange(minBlocked, maxBlocked);
        int targetBlocked = requestedBlocked;
        var fixedBlocked = new HashSet<Vector2I>(_blocked);
        // 重试不同布局，必要时在合法范围内减小目标；找不到时明确失败，不降低下限。
        int lowerBound = SeparateBranches ? targetBlocked : minBlocked;
        for (int blockTarget = targetBlocked; blockTarget >= lowerBound; blockTarget--)
        {
            for (int attempt = 0; attempt < BlockLayoutAttempts; attempt++)
            {
                _blocked.Clear();
                _blocked.UnionWith(fixedBlocked);
                if (TryGenerateReservedLayout(begin, end, beginExit, bossEntrance,
                        roomCount - blockTarget, roomCount - maxBlocked, random, mainCells))
                {
                    placed = roomCount - _rooms.Count;
                    return true;
                }
            }
        }

        error = $"本次生成未能同时满足随机留空 {_config.RandomBlockedMin}～{_config.RandomBlockedMax} 格"
            + $"和固定主路 {mainRouteCells} 格。请检查手动禁放格、封闭边或重新生成。";
        return false;
    }

    /// <summary>先保留固定占格数的主路，再长出分支，最后封锁剩余格。</summary>
    private bool TryGenerateReservedLayout(Vector2I begin, Vector2I end, Vector2I beginExit, Vector2I bossEntrance,
        int targetRoomCount, int minimumRoomCount, RandomNumberGenerator random, HashSet<Vector2I> mainCells)
    {
        int pathRoomCount = TargetMainRouteCellCount - 2; // 固定主路去掉 Begin/End 后的格数。
        if (targetRoomCount < TargetMainRouteCellCount) return false;
        var path = new List<Vector2I> { beginExit };
        mainCells.Clear();
        mainCells.Add(beginExit);
        int searchBudget = 8192;
        if (!FindPath(beginExit)) return false;

        var available = new List<Vector2I>();
        for (int y = 0; y < _config.Rows; y++)
        for (int x = 0; x < _config.Columns; x++)
        {
            var cell = new Vector2I(x, y);
            if (cell != begin && cell != end && IsAvailableCell(cell)) available.Add(cell);
        }

        _rooms.Clear();
        _rooms.UnionWith(path);
        _rooms.Add(begin);
        _rooms.Add(end);
        _passages.Clear();
        _passages.Add(SharedEdge(begin, beginExit));
        _passages.Add(SharedEdge(bossEntrance, end));
        for (int i = 1; i < path.Count; i++)
            _passages.Add(SharedEdge(path[i - 1], path[i]));

        // 分支只接入一条已有边，保证所有保留格连通，且不会缩短已保留的主路线。
        var frontier = new List<(Vector2I Cell, Vector2I Parent)>();
        while (_rooms.Count < targetRoomCount)
        {
            frontier.Clear();
            foreach (var cell in available)
            {
                if (_rooms.Contains(cell)) continue;
                foreach (var direction in Directions)
                {
                    var parent = cell + direction;
                    if (parent != begin && parent != end && (SeparateBranches ? mainCells : _rooms).Contains(parent)
                        && CanOpenEdge(cell, parent))
                        frontier.Add((cell, parent));
                }
            }
            if (frontier.Count == 0) return false;
            var branch = frontier[random.RandiRange(0, frontier.Count - 1)];
            _rooms.Add(branch.Cell);
            _passages.Add(SharedEdge(branch.Cell, branch.Parent));
        }
        foreach (var cell in available)
            if (!_rooms.Contains(cell)) _blocked.Add(cell);
        if (!SeparateBranches) AddExtraPassages(begin, end, random);
        return true;

        bool HasBranchCapacity()
        {
            var neighbors = new HashSet<Vector2I>();
            foreach (var parent in path)
            foreach (var direction in Directions)
            {
                var next = parent + direction;
                if (next != begin && next != end && !mainCells.Contains(next) && CanOpenEdge(parent, next))
                    neighbors.Add(next);
            }
            int capacity = TargetMainRouteCellCount + neighbors.Count;
            if (capacity < minimumRoomCount) return false;
            // 只在配置允许的范围内增加留空数，无法满足上限时继续回溯主路。
            targetRoomCount = Mathf.Min(targetRoomCount, capacity);
            return true;
        }

        bool FindPath(Vector2I cell)
        {
            if (--searchBudget < 0) return false;
            if (cell == bossEntrance)
                return path.Count == pathRoomCount && (!SeparateBranches || HasBranchCapacity());
            int remainingDistance = Mathf.Abs(cell.X - bossEntrance.X) + Mathf.Abs(cell.Y - bossEntrance.Y);
            if (path.Count >= pathRoomCount || path.Count + remainingDistance > pathRoomCount) return false;
            var neighbors = new List<Vector2I>(Directions.Length);
            foreach (var direction in Directions)
            {
                var next = cell + direction;
                if (next == begin || next == end || mainCells.Contains(next) || !CanOpenEdge(cell, next)) continue;
                if (next == bossEntrance && path.Count + 1 != pathRoomCount) continue;
                neighbors.Add(next);
            }
            for (int i = 0; i < neighbors.Count; i++)
            {
                int pick = random.RandiRange(i, neighbors.Count - 1);
                (neighbors[i], neighbors[pick]) = (neighbors[pick], neighbors[i]);
            }
            foreach (var next in neighbors)
            {
                mainCells.Add(next);
                path.Add(next);
                if (FindPath(next)) return true;
                path.RemoveAt(path.Count - 1);
                mainCells.Remove(next);
                if (searchBudget <= 0) break;
            }
            return false;
        }
    }

    private Dictionary<Vector2I, int> FindRoomDistances(Vector2I begin, bool passagesOnly, bool excludeEndpoints = false)
    {
        var distances = new Dictionary<Vector2I, int> { [begin] = 0 };
        var pending = new Queue<Vector2I>();
        pending.Enqueue(begin);
        while (pending.TryDequeue(out Vector2I cell))
        {
            int nextDistance = distances[cell] + 1;
            foreach (Vector2I direction in Directions)
            {
                var next = cell + direction;
                if (excludeEndpoints && (next == BeginCell || next == EndCell)) continue;
                bool hasPassage = passagesOnly ? _passages.Contains(SharedEdge(cell, next)) : CanOpenEdge(cell, next);
                if (!hasPassage || !distances.TryAdd(next, nextDistance)) continue;
                pending.Enqueue(next);
            }
        }

        return distances;
    }

    private void AddExtraPassages(Vector2I begin, Vector2I end, RandomNumberGenerator random)
    {
        foreach (var room in _rooms)
        {
            TryAddPassage(room, room + Vector2I.Right);
            TryAddPassage(room, room + Vector2I.Down);
        }

        void TryAddPassage(Vector2I first, Vector2I second)
        {
            var edge = (first, second);
            if (first == begin || second == begin || first == end || second == end || !CanOpenEdge(first, second) ||
                _passages.Contains(edge) || random.Randf() >= ExtraPassageChance)
                return;

            _passages.Add(edge);
            if (!TryFindMainRoute(begin, end, out _))
                _passages.Remove(edge);
        }
    }

    private int GetRoomCellCount(Vector2I cell)
    {
        Vector2I size = GetRoomBounds(cell).Size;
        return size.X * size.Y;
    }

    private bool TryFindMainRoute(Vector2I begin, Vector2I end, out IReadOnlyList<Vector2I> route) =>
        GridRoomRoute.TryFind(begin, end, _passages, cell => GetRoomBounds(cell).Position, out route, out bool unique,
            GetRoomCellCount) && unique && route.Sum(GetRoomCellCount) == TargetMainRouteCellCount;

    private void ReportLayout(int placed, int requestedBlocked)
    {
        int remaining = _blocked.Count(cell => !_config.BlockedCells.Contains(cell));
        int expanded = placed - remaining - _hiddenRooms.Count;
        GD.Print($"[GridFloorGenerator] Begin {BeginCell}，End {EndCell}。唯一最短主路共 {MainRouteCellCounts.Sum()} 格（含 Begin、End），实际场景 {MainRoute.Count} 个。"
            + $"普通布局随机留空配置 {_config.RandomBlockedMin}～{_config.RandomBlockedMax} 格，目标 {requestedBlocked} 格，实际预留 {placed} 格。"
            + $"其中分支扩展占用 {expanded} 格，隐藏房占用 {_hiddenRooms.Count} 格，最终随机空格 {remaining} 格。"
            + $"隐藏入口：传送 {_hiddenConnections.Count(connection => connection.Profile.Connection == HiddenConnectionKind.Teleport)} 处，可破坏隔断 {_hiddenDoors.Count} 处。");
    }

    private static IEnumerable<Vector2I> CellsIn(Rect2I bounds)
    {
        for (int y = bounds.Position.Y; y < bounds.End.Y; y++)
        for (int x = bounds.Position.X; x < bounds.End.X; x++)
            yield return new Vector2I(x, y);
    }

    private static List<LargeRoomTemplate> RollLargeRooms(IReadOnlyList<LargeRoomTemplate> templates, ulong layoutSeed)
    {
        // 独立随机序列，调整合并概率不改变基础布局。先独立抽取，再打乱尝试顺序。
        using var random = new RandomNumberGenerator { Seed = layoutSeed ^ 0xD1B54A32D192ED03UL };
        var selected = new List<LargeRoomTemplate>();
        foreach (var template in templates)
            if (random.RandiRange(1, 100) <= template.ChancePercent && template.MaxCount > 0)
                selected.Add(template);
        for (int i = selected.Count - 1; i > 0; i--)
        {
            int pick = random.RandiRange(0, i);
            (selected[i], selected[pick]) = (selected[pick], selected[i]);
        }
        return selected;
    }

    private Rect2I? PlaceLargeRoom(Vector2I begin, Vector2I end, LargeRoomTemplate template, Rect2 normalFloor,
        RandomNumberGenerator random, HashSet<Vector2I> mainCells, bool allowMain, bool allowBranch)
    {
        var candidates = new List<Rect2I>();
        // 向左或向上扩展时，样板左上角可能是空格。每个矩形只枚举一次。
        IEnumerable<Vector2I> origins = ExpandBranches && allowBranch
            ? CellsIn(new Rect2I(0, 0, _config.Columns, _config.Rows)) : _rooms;
        foreach (Vector2I cell in origins)
        {
            var bounds = new Rect2I(cell, template.Footprint);
            if (bounds.End.X > _config.Columns || bounds.End.Y > _config.Rows || bounds.HasPoint(begin) || bounds.HasPoint(end))
                continue;
            bool onMain = mainCells.Contains(cell);
            if (SeparateBranches && (!(onMain ? allowMain : allowBranch)
                || CellsIn(bounds).Any(part => mainCells.Contains(part) != onMain))) continue;
            if (!CanUseLargeRoomBounds(bounds, normalFloor, template.Geometry.Floor, ExpandBranches && !onMain)) continue;

            // 分支始终是单入口的末端，扩展保留原入口，旧合并模式在提交时收起多余入口。
            if (SeparateBranches && !onMain)
            {
                candidates.Add(bounds);
                continue;
            }
            var candidate = new LargeRoomPlacement(template, bounds);
            RememberLargeRoom(candidate);
            if (TryFindMainRoute(begin, end, out _))
                candidates.Add(bounds);
            foreach (var occupied in CellsIn(bounds))
                _largeRoomsByCell.Remove(occupied);
        }

        if (candidates.Count == 0) return null;
        var selected = candidates[random.RandiRange(0, candidates.Count - 1)];
        if (SeparateBranches && !ExpandBranches && !mainCells.Contains(selected.Position))
        {
            // 单格分支各自已有一条合法通道。仅在合并提交时移除多余通道，不改动候选试算的房间图。
            var entrances = _passages.Where(edge => selected.HasPoint(edge.First) != selected.HasPoint(edge.Second)).ToArray();
            int keep = random.RandiRange(0, entrances.Length - 1);
            for (int i = 0; i < entrances.Length; i++)
                if (i != keep) _passages.Remove(entrances[i]);
        }
        RememberLargeRoom(new LargeRoomPlacement(template, selected));
        return selected;
    }

    private void RememberLargeRoom(LargeRoomPlacement placement)
    {
        foreach (var cell in CellsIn(placement.Bounds))
            _largeRoomsByCell.Add(cell, placement);
    }

    private bool CanUseLargeRoomBounds(Rect2I bounds, Rect2 normalFloor, Rect2 largeFloor, bool expand)
    {
        int occupied = 0;
        foreach (var cell in CellsIn(bounds))
        {
            if (_largeRoomsByCell.ContainsKey(cell) ||
                (cell.X + 1 < bounds.End.X && IsForcedClosed(cell, cell + Vector2I.Right)) ||
                (cell.Y + 1 < bounds.End.Y && IsForcedClosed(cell, cell + Vector2I.Down)))
                return false;
            if (_rooms.Contains(cell)) occupied++;
            else if (!expand || !_blocked.Contains(cell) || _config.BlockedCells.Contains(cell)) return false;
        }
        // 扩展只能覆盖一个原分支，其余格必须全部来自随机留空。
        if (expand && occupied != 1) return false;

        largeFloor.Position += (Vector2)bounds.Position * _cellSize;
        foreach (var (first, second) in _passages)
        {
            bool firstInside = bounds.HasPoint(first);
            if (firstInside == bounds.HasPoint(second)) continue;

            Vector2 along = first.X == second.X ? Vector2.Right : Vector2.Down;
            Vector2 start = (Vector2)second * _cellSize;
            Vector2I otherCell = firstInside ? second : first;
            var otherFloor = normalFloor;
            if (_largeRoomsByCell.TryGetValue(otherCell, out var other))
            {
                otherCell = other.Bounds.Position;
                otherFloor = other.Template.Geometry.Floor;
            }
            otherFloor.Position += (Vector2)otherCell * _cellSize;
            var (from, to) = GetPassageRange(start, start + along * _cellSize, along, largeFloor, otherFloor);
            if (to - from < MinimumFloorSize.Dot(along)) return false;
            if (TryGetEndpointDoor(first, second, out Vector2 door) &&
                !FitsEndpointDoor(door, from - start.Y, to - start.Y))
                return false;
        }
        return true;
    }

    private bool FitsEndpointDoor(Vector2 span, float from, float to) =>
        span == Vector2.Zero || (span.X >= from && span.Y <= to && span.Y - span.X >= MinimumFloorSize.Y);

    private bool TryGetEndpointDoor(Vector2I first, Vector2I second, out Vector2 span)
    {
        if (first == BeginCell && second == first + Vector2I.Right)
            span = _beginDoorSpan;
        else if (second == EndCell && first == second + Vector2I.Left)
            span = _endDoorSpan;
        else
        {
            span = default;
            return false;
        }

        return true;
    }

    private static (float Start, float End) GetPassageRange(Vector2 start, Vector2 end, Vector2 along, Rect2 firstFloor,
        Rect2 secondFloor)
    {
        float from = Mathf.Max(start.Dot(along), Mathf.Max(firstFloor.Position.Dot(along), secondFloor.Position.Dot(along)));
        float to = Mathf.Min(end.Dot(along), Mathf.Min(firstFloor.End.Dot(along), secondFloor.End.Dot(along)));
        return (from, to);
    }

    private Rect2 GetRoomFloor(GridRoomTemplate template, Vector2I cell)
    {
        Rect2I bounds = GetRoomBounds(cell);
        return template.GetWalkableBounds(new Rect2((Vector2)bounds.Position * _cellSize, (Vector2)bounds.Size * _cellSize));
    }

    private void BuildWalls(Dictionary<Vector2I, GridRoomTemplate> rooms, RandomNumberGenerator random)
    {
        for (int y = 0; y < _config.Rows; y++)
        for (int x = 0; x <= _config.Columns; x++)
        {
            var west = new Vector2I(x - 1, y);
            var east = new Vector2I(x, y);
            var start = new Vector2(x, y);
            AddEdge(start, start + Vector2.Down, (west, east), rooms, random);
        }

        for (int y = 0; y <= _config.Rows; y++)
        for (int x = 0; x < _config.Columns; x++)
        {
            var north = new Vector2I(x, y - 1);
            var south = new Vector2I(x, y);
            var start = new Vector2(x, y);
            AddEdge(start, start + Vector2.Right, (north, south), rooms, random);
        }
    }

    private void BuildWallCornerAnchors(Dictionary<Vector2I, GridRoomTemplate> rooms)
    {
        var wallSpans = new Dictionary<(Vector2I First, Vector2I Second), List<Vector2>>();
        foreach (var (start, end, first, second) in _mapWalls)
        {
            var edge = (first, second);
            if (!wallSpans.TryGetValue(edge, out var spans))
            {
                spans = new List<Vector2>();
                wallSpans.Add(edge, spans);
            }
            spans.Add(first.X == second.X ? new Vector2(start.X, end.X) : new Vector2(start.Y, end.Y));
        }

        foreach (var (cell, room) in rooms)
        {
            Rect2I cells = GetRoomBounds(cell);
            if (cell != cells.Position) continue;

            var bounds = new Rect2((Vector2)cell * _cellSize, (Vector2)cells.Size * _cellSize);
            float west = bounds.Position.X + room.WestWallDepth * 0.5f;
            float east = bounds.End.X - room.EastWallDepth * 0.5f;
            float north = bounds.Position.Y + room.NorthWallDepth * 0.5f;
            float south = bounds.End.Y - room.SouthWallDepth * 0.5f;
            var container = new Node2D { Name = "WallCornerAnchors" };
            room.AddChild(container);
            AddCorner("NorthWest", new Vector2(west, north), Vector2I.Up, Vector2I.Left);
            AddCorner("NorthEast", new Vector2(east, north), Vector2I.Up, Vector2I.Right);
            AddCorner("SouthWest", new Vector2(west, south), Vector2I.Down, Vector2I.Left);
            AddCorner("SouthEast", new Vector2(east, south), Vector2I.Down, Vector2I.Right);

            // 横向大房间的每条分格线只与北墙、南墙各形成一对素材接缝。
            for (int x = cells.Position.X + 1; x < cells.End.X; x++)
            {
                float seam = x * _cellSize.X;
                float left = seam - room.EastWallDepth * 0.5f;
                float right = seam + room.WestWallDepth * 0.5f;
                int index = x - cells.Position.X;
                AddCorner($"NorthSeam{index}Left", new Vector2(left, north), Vector2I.Up, Vector2I.Right, RoomSeam.HorizontalWall);
                AddCorner($"NorthSeam{index}Right", new Vector2(right, north), Vector2I.Up, Vector2I.Left, RoomSeam.HorizontalWall);
                AddCorner($"SouthSeam{index}Left", new Vector2(left, south), Vector2I.Down, Vector2I.Right, RoomSeam.HorizontalWall);
                AddCorner($"SouthSeam{index}Right", new Vector2(right, south), Vector2I.Down, Vector2I.Left, RoomSeam.HorizontalWall);
            }

            // 纵向大房间沿东西墙分段，分格线仍由同一个房间贯通。
            for (int y = cells.Position.Y + 1; y < cells.End.Y; y++)
            {
                float seam = y * _cellSize.Y;
                float upper = seam - room.SouthWallDepth * 0.5f;
                float lower = seam + room.NorthWallDepth * 0.5f;
                int index = y - cells.Position.Y;
                AddCorner($"WestSeam{index}Upper", new Vector2(west, upper), Vector2I.Down, Vector2I.Left, RoomSeam.VerticalWall);
                AddCorner($"WestSeam{index}Lower", new Vector2(west, lower), Vector2I.Up, Vector2I.Left, RoomSeam.VerticalWall);
                AddCorner($"EastSeam{index}Upper", new Vector2(east, upper), Vector2I.Down, Vector2I.Right, RoomSeam.VerticalWall);
                AddCorner($"EastSeam{index}Lower", new Vector2(east, lower), Vector2I.Up, Vector2I.Right, RoomSeam.VerticalWall);
            }

            void AddCorner(string name, Vector2 position, Vector2I horizontalDirection, Vector2I verticalDirection,
                RoomSeam seam = RoomSeam.None)
            {
                Vector2 grid = position / _cellSize;
                var horizontalCell = new Vector2I(
                    Mathf.Clamp(Mathf.FloorToInt(grid.X), cells.Position.X, cells.End.X - 1),
                    horizontalDirection == Vector2I.Up ? cells.Position.Y : cells.End.Y - 1);
                var verticalCell = new Vector2I(
                    verticalDirection == Vector2I.Left ? cells.Position.X : cells.End.X - 1,
                    Mathf.Clamp(Mathf.FloorToInt(grid.Y), cells.Position.Y, cells.End.Y - 1));
                var horizontalNeighbor = horizontalCell + horizontalDirection;
                var verticalNeighbor = verticalCell + verticalDirection;
                WallBoundary horizontal = seam == RoomSeam.VerticalWall
                    ? WallBoundary.Interior : ClassifyWallBoundary(horizontalNeighbor);
                WallBoundary vertical = seam == RoomSeam.HorizontalWall
                    ? WallBoundary.Interior : ClassifyWallBoundary(verticalNeighbor);
                bool horizontalExterior = horizontal == WallBoundary.Exterior;
                bool verticalExterior = vertical == WallBoundary.Exterior;
                string kind = horizontalExterior && verticalExterior ? "Exterior"
                    : horizontalExterior || verticalExterior ? "Mixed" : "Interior";
                Vector2? horizontalSpan = seam == RoomSeam.VerticalWall
                    ? null : FindWallAt(SharedEdge(horizontalCell, horizontalNeighbor), grid.X);
                Vector2? verticalSpan = seam == RoomSeam.HorizontalWall
                    ? null : FindWallAt(SharedEdge(verticalCell, verticalNeighbor), grid.Y);
                bool hasIntersection = horizontalSpan.HasValue && verticalSpan.HasValue;
                // 跨格房间的长边分段处只有沿边的墙，房内没有垂直相交的墙。
                bool hasSeamWall = (seam == RoomSeam.HorizontalWall && horizontalSpan.HasValue) ||
                    (seam == RoomSeam.VerticalWall && verticalSpan.HasValue);
                // 同侧两段外墙的接缝独立于横向门洞，两个墙段各自保留遮掩锚点。
                bool hasExteriorSideJoint = verticalExterior &&
                    _drawnExteriorSideWalls.Contains((verticalCell, verticalDirection)) &&
                    _drawnExteriorSideWalls.Contains((verticalCell + horizontalDirection, verticalDirection));
                bool usesFixedWallArt =
                    (horizontalSpan.HasValue && _fixedWallFaces.Contains((horizontalCell, horizontalDirection))) ||
                    (verticalSpan.HasValue && _fixedWallFaces.Contains((verticalCell, verticalDirection)));

                Vector2I exteriorSide = verticalExterior ? verticalDirection : horizontalDirection;
                string coverKind = "None";
                string? interiorCoverKind = null;
                if (hasExteriorSideJoint)
                    coverKind = "ExteriorT";
                else if (usesFixedWallArt)
                    coverKind = "None";
                else if (!horizontalExterior && !verticalExterior)
                {
                    if (hasIntersection && horizontal == WallBoundary.Interior && vertical == WallBoundary.Interior)
                    {
                        coverKind = "Interior";
                        interiorCoverKind = "Corner";
                    }
                }
                // 南外墙沿线跳过遮掩。
                else if ((hasIntersection || hasSeamWall) && !(horizontalExterior && horizontalDirection == Vector2I.Down))
                {
                    if (horizontalExterior && verticalExterior)
                        coverKind = "ExteriorL";
                    else
                    {
                        // 从当前墙段沿边取下一格。凹角处即使有邻房，它的同向墙也可能已转为内墙。
                        Vector2I adjacentCell = horizontalExterior
                            ? horizontalCell + verticalDirection : verticalCell + horizontalDirection;
                        bool continuesExterior = rooms.ContainsKey(adjacentCell) &&
                            ClassifyWallBoundary(adjacentCell + exteriorSide) == WallBoundary.Exterior;
                        if (horizontalExterior && continuesExterior)
                            coverKind = "ExteriorT";
                        else if (!continuesExterior && (horizontalExterior ? vertical : horizontal) == WallBoundary.Interior)
                            coverKind = horizontalExterior ? "ExteriorNorthEnd" : "ExteriorSideEnd";
                    }
                }

                var marker = new Marker2D { Name = name, Position = room.ToLocal(_walls.ToGlobal(position)) };
                marker.SetMeta("corner_type", kind);
                marker.SetMeta("horizontal_boundary", seam == RoomSeam.VerticalWall ? "RoomSeam" : horizontal.ToString());
                marker.SetMeta("vertical_boundary", seam == RoomSeam.HorizontalWall ? "RoomSeam" : vertical.ToString());
                marker.SetMeta("has_intersection", hasIntersection);
                if (usesFixedWallArt) marker.SetMeta("has_fixed_wall_art", true);
                marker.SetMeta("cover_kind", coverKind);
                if (interiorCoverKind != null) marker.SetMeta("interior_cover_kind", interiorCoverKind);
                if (coverKind is "ExteriorL" or "ExteriorT" or "ExteriorNorthEnd" or "ExteriorSideEnd")
                    marker.SetMeta("exterior_side", exteriorSide == Vector2I.Up ? "North"
                        : exteriorSide == Vector2I.Left ? "West" : "East");
                container.AddChild(marker);
                if (usesFixedWallArt && !hasExteriorSideJoint) return;

                // 普通 WallCap 已处理美术范围内的余段。房角这里只检查实体单墙
                // 留在该范围之外的端头，避免在已有绿植或门洞上再放一块。
                if (!horizontalExterior && !verticalExterior && horizontalSpan.HasValue != verticalSpan.HasValue)
                {
                    bool isHorizontal = horizontalSpan.HasValue;
                    Vector2I wallCell = isHorizontal ? horizontalCell : verticalCell;
                    Vector2I side = isHorizontal ? horizontalDirection : verticalDirection;
                    if (_interiorWallArtRanges.TryGetValue((wallCell, side), out Vector2 artRange))
                    {
                        bool atEnd = isHorizontal ? verticalDirection == Vector2I.Right : horizontalDirection == Vector2I.Down;
                        float depth = horizontalDirection == Vector2I.Up ? room.NorthWallDepth : room.SouthWallDepth;
                        if (!isHorizontal)
                            depth = verticalDirection == Vector2I.Left ? room.WestWallDepth : room.EastWallDepth;
                        Vector2 wallSpan = horizontalSpan ?? verticalSpan.GetValueOrDefault();
                        Rect2 endBounds = GetUncoveredWallEnd(wallCell, position, wallSpan, artRange,
                            isHorizontal, atEnd, depth);
                        string endKind = isHorizontal ? "HorizontalEnd" : "VerticalEnd";
                        if (endBounds.HasArea() && TryMountInteriorWallCap(endBounds, endKind))
                        {
                            marker.SetMeta("cover_kind", "Interior");
                            marker.SetMeta("interior_cover_kind", endKind);
                            var endAnchor = new Marker2D
                            {
                                Name = "WallEndAnchor",
                                Position = room.ToLocal(_walls.ToGlobal(endBounds.GetCenter())) - marker.Position
                            };
                            endAnchor.SetMeta("max_footprint_size", endBounds.Size);
                            marker.AddChild(endAnchor);
                        }
                    }
                    return;
                }

                MountWallCover(room.Name, marker, coverKind, interiorCoverKind, exteriorSide,
                    mirrorNorth: verticalDirection == Vector2I.Right);
            }
        }

        Vector2? FindWallAt((Vector2I First, Vector2I Second) edge, float axis)
        {
            if (!wallSpans.TryGetValue(edge, out var spans)) return null;
            foreach (Vector2 span in spans)
                if (axis >= span.X && axis <= span.Y) return span;
            return null;
        }
    }

    private Rect2 GetUncoveredWallEnd(Vector2I cell, Vector2 corner, Vector2 wallSpan, Vector2 artRange,
        bool horizontal, bool atEnd, float depth)
    {
        Vector2 along = horizontal ? Vector2.Right : Vector2.Down;
        Vector2 across = horizontal ? Vector2.Down : Vector2.Right;
        float length = _cellSize.Dot(along);
        float edge = (((Vector2)cell).Dot(along) + (atEnd ? 1f : 0f)) * length;
        float innerEdge = 2f * corner.Dot(along) - edge;
        float from = Mathf.Max(Mathf.Min(edge, innerEdge), wallSpan.X * length);
        float to = Mathf.Min(Mathf.Max(edge, innerEdge), wallSpan.Y * length);
        if (atEnd)
            from = Mathf.Max(from, artRange.Y);
        else
            to = Mathf.Min(to, artRange.X);
        if (to <= from) return default;
        return new Rect2(along * from + across * (corner.Dot(across) - depth * 0.5f),
            along * (to - from) + across * depth);
    }

    private void MountWallCover(StringName roomName, Marker2D corner, string coverKind, string? interiorKind,
        Vector2I exteriorSide, bool mirrorNorth)
    {
        PackedScene? scene = coverKind switch
        {
            "ExteriorL" => _config.FloorWallSet?.ExteriorCornerCover,
            "ExteriorT" or "ExteriorNorthEnd" or "ExteriorSideEnd" => _config.FloorWallSet?.ExteriorJointCover,
            "Interior" => _config.FloorWallSet?.InteriorWallCover,
            _ => null
        };
        if (scene?.CanInstantiate() != true) return;

        Node instance = scene.Instantiate();
        if (instance is not Node2D cover)
        {
            instance.Free();
            return;
        }

        bool interior = coverKind == "Interior";
        bool mirror = !interior && (exteriorSide == Vector2I.Right ||
            (exteriorSide == Vector2I.Up && mirrorNorth));
        string? variant = coverKind switch
        {
            "ExteriorT" => exteriorSide == Vector2I.Up ? "North" : "Side",
            "ExteriorNorthEnd" => "North",
            "ExteriorSideEnd" => "Side",
            _ => interiorKind
        };
        if (variant != null && cover.GetNodeOrNull<Node2D>("Variants") is { } variants && variants.HasNode(variant))
        {
            foreach (Node node in variants.GetChildren())
                if (node is CanvasItem item) item.Visible = item.Name == variant;
        }

        cover.Name = $"{cover.Name}_{roomName}_{corner.Name}";
        cover.SetMeta("cover_kind", coverKind);
        if (interiorKind != null) cover.SetMeta("interior_cover_kind", interiorKind);
        if (corner.HasMeta("exterior_side")) cover.SetMeta("exterior_side", corner.GetMeta("exterior_side"));
        var parent = interior ? _interiorWallVisuals : _wallVisuals;
        var anchor = cover.GetNodeOrNull<Marker2D>("WallAnchor");
        Vector2 localAnchor = anchor != null ? cover.Transform * anchor.Position : Vector2.Zero;
        Vector2 position = parent.ToLocal(corner.GlobalPosition);
        if (interior && !HasSolidWallSupport(cover, anchor, parent, position, localAnchor))
        {
            corner.SetMeta("cover_kind", "None");
            corner.RemoveMeta("interior_cover_kind");
            cover.Free();
            return;
        }
        AddWallArt(cover, position, localAnchor, new Vector2(mirror ? -1f : 1f, 1f), interior);
    }

    private bool HasSolidWallSupport(Node2D cover, Marker2D? anchor, Node2D parent,
        Vector2 position, Vector2 localAnchor)
    {
        Transform2D toWall = GetWallSpaceTransform(parent);
        Vector2 wallPoint = toWall * position;
        if (anchor?.HasMeta("wall_footprint") != true)
        {
            // 旧素材只有对齐点，使用实际墙体内部的点判定。
            foreach (Rect2 wall in _solidWallBounds)
                if (wall.HasPoint(wallPoint)) return true;
            return false;
        }

        // 墙脚占地与贴图的透视、叶片及阴影分开，按生成后的碰撞矩形检查。
        Rect2 footprint = GetWallCoverFootprint(cover, anchor, toWall, position, localAnchor);
        if (!footprint.HasArea()) return false;

        var uncovered = new List<Rect2> { footprint };
        foreach (Rect2 wall in _solidWallBounds)
        {
            if (!wall.Intersects(footprint)) continue;
            for (int i = uncovered.Count - 1; i >= 0; i--)
            {
                Rect2 piece = uncovered[i];
                Rect2 overlap = piece.Intersection(wall);
                if (!overlap.HasArea()) continue;

                uncovered.RemoveAt(i);
                // 扣掉实体墙覆盖的部分，允许两面相接的墙共同支撑一个角柱。
                Keep(piece.Position.X, piece.Position.Y, piece.End.X, overlap.Position.Y);
                Keep(piece.Position.X, overlap.End.Y, piece.End.X, piece.End.Y);
                Keep(piece.Position.X, overlap.Position.Y, overlap.Position.X, overlap.End.Y);
                Keep(overlap.End.X, overlap.Position.Y, piece.End.X, overlap.End.Y);
            }
            if (uncovered.Count == 0) return true;
        }
        return false;

        void Keep(float left, float top, float right, float bottom)
        {
            if (!Mathf.IsEqualApprox(left, right) && !Mathf.IsEqualApprox(top, bottom))
                uncovered.Add(new Rect2(left, top, right - left, bottom - top));
        }
    }

    // 碰撞与遮掩共用坐标系时避免往返世界坐标。父级缩放的舍入误差会误拒刚好等宽的墙脚。
    private Transform2D GetWallSpaceTransform(Node2D parent) =>
        _walls.GlobalTransform == parent.GlobalTransform ? Transform2D.Identity
            : _walls.GlobalTransform.AffineInverse() * parent.GlobalTransform;

    private static Rect2 GetWallCoverFootprint(Node2D cover, Marker2D anchor, Transform2D toWall,
        Vector2 position, Vector2 localAnchor)
    {
        Transform2D mounted = cover.Transform;
        mounted.Origin += position - localAnchor;
        return toWall * mounted * anchor.Transform * anchor.GetMeta("wall_footprint").AsRect2();
    }

    private void AddEdge(Vector2 start, Vector2 end, (Vector2I First, Vector2I Second) cells,
        Dictionary<Vector2I, GridRoomTemplate> rooms, RandomNumberGenerator random)
    {
        rooms.TryGetValue(cells.First, out var first);
        rooms.TryGetValue(cells.Second, out var second);
        if (first != null && first == second) return;
        bool hasFirst = _rooms.Contains(cells.First);
        bool hasSecond = _rooms.Contains(cells.Second);
        if (!hasFirst && !hasSecond) return;

        bool vertical = start.X == end.X;
        Vector2 along = vertical ? Vector2.Down : Vector2.Right;
        Vector2 across = vertical ? Vector2.Right : Vector2.Down;
        Vector2 worldStart = start * _cellSize;
        Vector2 worldEnd = end * _cellSize;
        if (first == null && second == null)
        {
            // 固定房的外围保留小地图边线，实体墙由固定场景提供。
            _mapWalls.Add((start, end, cells.First, cells.Second));
            return;
        }

        bool hasHiddenDoor = _hiddenDoors.TryGetValue(cells, out var hiddenDoor);
        bool hasPassage = hasFirst && hasSecond && (_passages.Contains(cells) || hasHiddenDoor);
        // 门洞两端的接缝碰撞伸入固定房，与原有南北空气墙相接。
        float firstJoinDepth = hasPassage ? GetFixedRoomGeometry(cells.First)?.JoinDepth ?? 0f : 0f;
        float secondJoinDepth = hasPassage ? GetFixedRoomGeometry(cells.Second)?.JoinDepth ?? 0f : 0f;
        float firstDepth = (vertical ? first?.EastWallDepth : first?.SouthWallDepth) ?? firstJoinDepth;
        float secondDepth = (vertical ? second?.WestWallDepth : second?.NorthWallDepth) ?? secondJoinDepth;
        WallBoundary boundary = ClassifyWallBoundary(hasFirst ? cells.Second : cells.First);
        bool drawFirst = first != null && !_fixedWallFaces.Contains((cells.First, (Vector2I)across));
        bool drawSecond = second != null && !_fixedWallFaces.Contains((cells.Second, -(Vector2I)across));
        var firstFace = new WallFace(-across * firstDepth,
            FindWallVisual(cells.First, vertical ? WallSide.East : WallSide.South, boundary), Draw: drawFirst);
        var secondFace = new WallFace(across * secondDepth,
            FindWallVisual(cells.Second, vertical ? WallSide.West : WallSide.North, boundary), Draw: drawSecond);

        (float Start, float End) walkablePassageRange = default;
        (float Start, float End) passageRange = default;
        WallModules? moduleLayout = null;
        if (boundary == WallBoundary.Interior)
        {
            var firstFloor = first != null ? GetRoomFloor(first, cells.First) : GetRoomFloor(second!, cells.Second);
            var secondFloor = first != null && second != null ? GetRoomFloor(second, cells.Second) : firstFloor;
            walkablePassageRange = GetPassageRange(worldStart, worldEnd, along, firstFloor, secondFloor);
            passageRange = walkablePassageRange;
            var firstArtRange = new Vector2(firstFloor.Position.Dot(along), firstFloor.End.Dot(along));
            var secondArtRange = new Vector2(secondFloor.Position.Dot(along), secondFloor.End.Dot(along));
            bool reserveCellEnds = !vertical || GetRoomBounds(cells.First).Size.Y > 1 ||
                GetRoomBounds(cells.Second).Size.Y > 1;
            if (reserveCellEnds)
            {
                // 每个墙段的两端保留本格墙深，包括长边经过的房内分格处。
                Vector2 firstSlot = ReserveWallEnds(firstArtRange, first ?? second!);
                Vector2 secondSlot = ReserveWallEnds(secondArtRange, second ?? first!);
                float from = Mathf.Max(firstSlot.X, secondSlot.X);
                float to = Mathf.Min(firstSlot.Y, secondSlot.Y);
                if (to - from >= MinimumFloorSize.Dot(along))
                    (passageRange, firstArtRange, secondArtRange) = ((from, to), firstSlot, secondSlot);
            }
            // 两侧都有房间时采用共同净长，否则沿有房间的一侧排完整内墙。
            firstFace = firstFace with { ArtRange = firstArtRange };
            secondFace = secondFace with { ArtRange = secondArtRange };
            if (drawFirst) _interiorWallArtRanges[(cells.First, (Vector2I)across)] = firstArtRange;
            if (drawSecond) _interiorWallArtRanges[(cells.Second, -(Vector2I)across)] = secondArtRange;
            float moduleLength = vertical ? VerticalWallModuleLength : HorizontalWallModuleLength;
            moduleLayout = WallModules.CenteredIn(passageRange.Start, passageRange.End, moduleLength);
        }
        var edge = new WallEdge(cells, firstFace, secondFace, boundary, moduleLayout);

        if (!hasPassage)
        {
            AddWall(worldStart, worldEnd, edge);
            return;
        }

        var (gapFrom, gapTo) = passageRange;
        if (hasHiddenDoor && moduleLayout is { Count: > 0 } hiddenModules)
        {
            int module = hiddenModules.Count / 2;
            gapFrom = hiddenModules.BoundaryAt(module);
            gapTo = hiddenModules.BoundaryAt(module + 1);
        }
        else if (TryGetEndpointDoor(cells.First, cells.Second, out Vector2 door))
        {
            // 零向量使用相邻房间共同可通行的整段边界。
            if (door == Vector2.Zero)
                (gapFrom, gapTo) = walkablePassageRange;
            else
            {
                gapFrom = worldStart.Y + door.X;
                gapTo = worldStart.Y + door.Y;
            }
        }
        else if (!hasHiddenDoor && moduleLayout is { } modules)
        {
            int limit = vertical ? _config.EastWestWallMaxOpenModules : _config.NorthSouthWallMaxOpenModules;
            // 无足够整模块时沿用共同净宽，保留已规划的通道。
            if (modules.PickOpening(MinimumFloorSize.Dot(along), limit, random) is { } opening)
            {
                gapFrom = Mathf.Max(passageRange.Start, modules.BoundaryAt(opening.From));
                gapTo = Mathf.Min(passageRange.End, modules.BoundaryAt(opening.To));
                // T 形接缝只有一侧有东西墙，另一侧保留墙端的实体支撑。
                if (!vertical && opening.From == 0)
                    gapFrom = IsTJoint(Vector2I.Left) ? passageRange.Start : worldStart.X;
                if (!vertical && opening.To == modules.Count)
                    gapTo = IsTJoint(Vector2I.Right) ? passageRange.End : worldEnd.X;
            }
        }
        Vector2 gapStart = vertical ? new Vector2(worldStart.X, gapFrom) : new Vector2(gapFrom, worldStart.Y);
        Vector2 gapEnd = vertical ? new Vector2(worldStart.X, gapTo) : new Vector2(gapTo, worldStart.Y);
        AddWall(worldStart, gapStart, edge);
        AddWall(gapEnd, worldEnd, edge);
        if (hasHiddenDoor) MountHiddenDoor(hiddenDoor!, gapStart, gapEnd, edge);

        bool IsTJoint(Vector2I side)
        {
            bool firstContinues = GetRoomBounds(cells.First).HasPoint(cells.First + side);
            bool secondContinues = GetRoomBounds(cells.Second).HasPoint(cells.Second + side);
            // 两房同时跨过格线时没有垂直墙，连续门洞之间也无需孤立墙柱。
            return firstContinues != secondContinues;
        }

        Vector2 ReserveWallEnds(Vector2 artRange, GridRoomTemplate room)
        {
            float startDepth = vertical ? room.NorthWallDepth : room.WestWallDepth;
            float endDepth = vertical ? room.SouthWallDepth : room.EastWallDepth;
            return new Vector2(Mathf.Max(artRange.X, worldStart.Dot(along) + startDepth),
                Mathf.Min(artRange.Y, worldEnd.Dot(along) - endDepth));
        }
    }

    private GridWallVisual? FindWallVisual(Vector2I cell, WallSide side, WallBoundary boundary)
    {
        _contents.TryGetValue(GetRoomBounds(cell).Position, out var content);
        return GridWallVisual.Resolve(content?.WallVisuals, _config.FloorWallSet, side, boundary);
    }

    // 从网格四边的空格向内搜索。仅角点相接的空格不连通，封闭空洞保留内墙。
    internal static HashSet<Vector2I> FindExteriorEmptyCells(Vector2I size, IReadOnlySet<Vector2I> occupied)
    {
        var grid = new Rect2I(Vector2I.Zero, size);
        var exterior = new HashSet<Vector2I>();
        var pending = new Queue<Vector2I>();
        void Visit(Vector2I cell)
        {
            if (grid.HasPoint(cell) && !occupied.Contains(cell) && exterior.Add(cell))
                pending.Enqueue(cell);
        }

        for (int x = 0; x < size.X; x++)
        {
            Visit(new Vector2I(x, 0));
            Visit(new Vector2I(x, size.Y - 1));
        }
        for (int y = 1; y < size.Y - 1; y++)
        {
            Visit(new Vector2I(0, y));
            Visit(new Vector2I(size.X - 1, y));
        }
        while (pending.TryDequeue(out var cell))
            foreach (var direction in Directions)
                Visit(cell + direction);
        return exterior;
    }

    private WallBoundary ClassifyWallBoundary(Vector2I neighbor)
    {
        if (!IsInsideGrid(neighbor)) return WallBoundary.Exterior;
        if (_rooms.Contains(neighbor)) return WallBoundary.Interior;
        if (_config.BlockedCells.Contains(neighbor)) return WallBoundary.FixedVoid;
        return _exteriorEmptyCells?.Contains(neighbor) == true ? WallBoundary.Exterior : WallBoundary.Interior;
    }

    private void AddWall(Vector2 start, Vector2 end, WallEdge edge)
    {
        if (start.IsEqualApprox(end)) return;
        _mapWalls.Add((start / _cellSize, end / _cellSize, edge.Cells.First, edge.Cells.Second));
        var span = end - start;
        var bounds = new Rect2(start + edge.First.Inset, span + edge.Second.Inset - edge.First.Inset);
        _solidWallBounds.Add(bounds);
        var wall = new CollisionShape2D
        {
            Position = bounds.GetCenter(),
            Shape = new RectangleShape2D { Size = bounds.Size }
        };
        if (edge.Boundary == WallBoundary.FixedVoid) wall.SetMeta("borders_fixed_void", true);
        _walls.AddChild(wall);
        if (edge.Modules is { } modules)
        {
            Vector2 along = span.X == 0f ? Vector2.Down : Vector2.Right;
            AddInteriorWallFace(start, end, edge.Second, modules, along);
            AddInteriorWallFace(start, end, edge.First, modules, along);
            return;
        }
        Vector2? exteriorCenter = edge.Boundary == WallBoundary.Exterior ? wall.Position : null;
        bool isExteriorSide = exteriorCenter.HasValue && span.X == 0f;
        if (AddWallFace(start, span, edge.First, exteriorCenter: exteriorCenter) && isExteriorSide)
            _drawnExteriorSideWalls.Add((edge.Cells.First, Vector2I.Right));
        if (AddWallFace(start, span, edge.Second, exteriorCenter: exteriorCenter) && isExteriorSide)
            _drawnExteriorSideWalls.Add((edge.Cells.Second, Vector2I.Left));
    }

    private void AddInteriorWallFace(Vector2 start, Vector2 end, WallFace face, WallModules modules, Vector2 along)
    {
        if (!face.Draw) return;
        if (face.Inset == Vector2.Zero) return;
        float edgeStart = start.Dot(along);
        float visibleStart = Mathf.Max(edgeStart, face.ArtRange.X);
        float visibleEnd = Mathf.Min(end.Dot(along), face.ArtRange.Y);
        float capStart = visibleStart;
        for (int i = 0; i < modules.Count; i++)
        {
            float moduleStart = modules.BoundaryAt(i);
            float moduleEnd = modules.BoundaryAt(i + 1);
            if (moduleStart < visibleStart || moduleEnd > visibleEnd) continue;

            AddWallCap(start + along * (capStart - edgeStart), along * (moduleStart - capStart), face);
            AddWallFace(start + along * (moduleStart - edgeStart), along * modules.Length, face, centerOnModule: true);
            capStart = moduleEnd;
        }
        AddWallCap(start + along * (capStart - edgeStart), along * (visibleEnd - capStart), face);
    }

    private void AddWallCap(Vector2 start, Vector2 span, WallFace face)
    {
        if (span.X <= 0f && span.Y <= 0f) return;
        var bounds = GridWallRenderer.GetBounds(start, span, face.Inset);
        if (!TryMountInteriorWallCap(bounds))
            GridWallRenderer.Fill(_debugWallFills, bounds, WallColor, "WallCap");
    }

    private bool TryMountInteriorWallCap(Rect2 bounds, string interiorKind = "WallCap")
    {
        if (_config.FloorWallSet?.InteriorWallCover is not { } scene || !scene.CanInstantiate()) return false;
        Node instance = scene.Instantiate();
        if (instance is not Node2D cover ||
            cover.GetNodeOrNull<Marker2D>("WallAnchor") is not { } anchor ||
            !anchor.HasMeta("wall_footprint"))
        {
            instance.Free();
            return false;
        }

        var parent = _interiorWallVisuals;
        Transform2D toWall = GetWallSpaceTransform(parent);
        Vector2 position = toWall.AffineInverse() * bounds.GetCenter();
        Vector2 localAnchor = cover.Transform * anchor.Position;
        Rect2 footprint = GetWallCoverFootprint(cover, anchor, toWall, position, localAnchor);
        if (!footprint.HasArea() || !bounds.Encloses(footprint))
        {
            cover.Free();
            return false;
        }

        cover.Name = $"{cover.Name}_{interiorKind}";
        cover.SetMeta("cover_kind", "Interior");
        cover.SetMeta("interior_cover_kind", interiorKind);
        cover.SetMeta("wall_cap_bounds", bounds);
        AddWallArt(cover, position, localAnchor, Vector2.One, interior: true);
        return true;
    }

    private bool AddWallFace(Vector2 start, Vector2 span, WallFace face, bool centerOnModule = false, Vector2? exteriorCenter = null)
    {
        if (!face.Draw || face.Inset == Vector2.Zero) return false;
        var parent = centerOnModule ? _interiorWallVisuals : _wallVisuals;
        // 纯色墙面始终挂在普通墙层，内墙美术单独排序。
        if (GridWallRenderer.Draw(parent, start, span, face.Inset, face.Visual, centerOnModule, exteriorCenter, _wallVisuals))
            return true;

        GridWallRenderer.Fill(_debugWallFills, GridWallRenderer.GetBounds(start, span, face.Inset), WallColor, "WallFallback");
        return false;
    }

    private void AddWallArt(Node2D visual, Vector2 anchor, Vector2 localAnchor, Vector2 mirror, bool interior) =>
        GridWallRenderer.Place(interior ? _interiorWallVisuals : _wallVisuals, visual, anchor, localAnchor, mirror);
}
