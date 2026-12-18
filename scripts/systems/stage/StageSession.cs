using System.Threading.Tasks;
using System;
using Godot;
using Godot.Collections;
using System.Collections.Generic;
using Kuros.Managers;
using Kuros.Actors.Heroes;
using Kuros.Scenes;
using Kuros.Systems.Cutscene;
using System.Linq;
using Kuros.Utils;
using Kuros.Companions;

namespace Kuros.Systems.Stage
{
    /// <summary>
    /// 关卡会话：持有全部注册的 StageConfig，跟踪当前关卡与所在层（Floor）。
    /// 电梯选关选项 = 下一层的所有分支 + 已解锁隐藏楼层；出舱时应用所选配置（world 内换关）。
    /// </summary>
    [GlobalClass]
    public partial class StageSession : Node
    {
        [ExportCategory("Refs")]
        [Export] public NodePath GeneratorPath { get; set; } = new NodePath("../StageGeneratorManager");
        [Export] public NodePath CameraPath { get; set; } = new NodePath("../World/Camera2D");

        [ExportCategory("Stage Registry")]
        /// <summary>全部注册关卡（层级推导与调试遍历的数据源）。</summary>
        [Export] public Array<StageConfig> AllConfigs { get; set; } = new();
        /// <summary>起始关卡（null = AllConfigs[0]）。</summary>
        [Export] public StageConfig? StartStage { get; set; }

        /// <summary>楼层难度系数（敌人血量/伤害随层数增长）。留空 = 一律 ×1。</summary>
        [Export] public StageDifficultyConfig? Difficulty { get; set; }
        [Export] public P2ProgressionRules? Progression { get; set; }
        [Export] public P2SupportExecutor? CompanionSkills { get; set; }
        [Export] public Node2D? ProgressPlayer { get; set; }
        private FirstFloorProgress? _firstFloor;

        /// <summary>F1/F2 调试键在全部关卡间遍历（数字键已归电梯选关）。</summary>
        [Export] public bool DebugKeysEnabled { get; set; } = true;

        private StageGeneratorManager? _generator;
        private StageConfig? _currentConfig;
        private int _debugIndex = 0;
        private StagePlan? _pendingPlan;
        private Task<IReadOnlyList<PackedScene>?>? _pendingLoad;
        private readonly System.Collections.Generic.Dictionary<string, Task<PackedScene?>> _roomLoads = new();
        private static int _activeRoomLoads;
        public bool PendingReady => _pendingLoad?.IsCompletedSuccessfully == true && _pendingLoad.Result != null;
        public bool PendingFailed => _pendingLoad?.IsCompleted == true && !PendingReady;
        private readonly System.Collections.Generic.Dictionary<StageConfig, StagePlan?> _candidatePlans = new();
        private List<StagePlan> _displayedPlans = new();
        private readonly HashSet<StageConfig> _unlockedHiddenFloors = new();
        private bool _runStarted;
        private StageConfig? _hiddenEntryStage;
        private bool _transitionInProgress;
        private uint _routeRevision;
        private readonly System.Collections.Generic.Dictionary<RoomType, int> _roomTypeMisses = new();
        private StagePlan? _generatingPlan;
        private CanvasLayer? _initialLoadingCover;

        /// <summary>当前会话（同场景只有一个）。敌人生成时据此拿楼层系数；未就绪 = null。</summary>
        public static StageSession? Current { get; private set; }

        internal static bool BlocksEnemyWarmup => _activeRoomLoads > 0 || Current is { _runStarted: false };

        /// <summary>当前关卡配置（未就绪时为 null）。</summary>
        public StageConfig? CurrentConfig => _currentConfig;

        /// <summary>当前层数（未就绪时为 0 = 基准层）。</summary>
        public int CurrentFloor => _currentConfig?.Floor ?? 0;

        /// <summary>本层生效的难度配置：关卡自带覆盖（彩蛋关/Boss 层）优先，否则用会话级默认。
        /// 两边都没有 = 一律 ×1。</summary>
        private StageDifficultyConfig? ResolvedDifficulty => _currentConfig?.DifficultyOverride ?? Difficulty;

        /// <summary>本层敌人血量系数（Floor 0 严格 ×1；地下层走另一套、更强）。</summary>
        public float EnemyHealthMultiplier => ResolvedDifficulty?.HealthMultiplier(CurrentFloor) ?? 1f;

        /// <summary>本层敌人伤害系数（Floor 0 严格 ×1；地下层走另一套、更强）。</summary>
        public float EnemyDamageMultiplier => ResolvedDifficulty?.DamageMultiplier(CurrentFloor) ?? 1f;

        public override void _EnterTree()
        {
            Current = this;

            // 兜底：比本节点更早 _Ready 的敌人（关卡里预摆的）也要读得到层数——
            // 先按 StartStage/第一关填上，_Ready 的正常流程随后覆盖。
            _currentConfig ??= StartStage ?? (AllConfigs.Count > 0 ? AllConfigs[0] : null);
        }

        public override void _Ready()
        {
            AddToGroup("stage_session");
            _initialLoadingCover = GetParent().GetNodeOrNull<CanvasLayer>("InitialLoadingCover");
            if (_initialLoadingCover != null && Kuros.UI.CloudSceneTransition.Find(GetTree()) != null)
                _initialLoadingCover.Hide();

            _generator = GetNodeOrNull<StageGeneratorManager>(GeneratorPath);
            if (_generator == null)
            {
                GameLogger.Warn(nameof(StageSession), $"未找到 StageGeneratorManager（路径：{GeneratorPath}）。");
                ShowInitialLoadFailure();
                return;
            }
            _generator.StageGenerated += OnStageGenerated;
            _generator.StageGenerationFailed += OnStageGenerationFailed;

            // 酒店首层由会话规划，加载路线中的房间后生成。
            var first = StartStage ?? (AllConfigs.Count > 0 ? AllConfigs[0] : null);
            if (first != null)
            {
                _currentConfig = first;
                _debugIndex = AllConfigs.IndexOf(first);
                GameLogger.Info(nameof(StageSession), $"首关：{first.StageId}（Floor {first.Floor}）");
                ApplyStageAsync(first);
            }
            else ShowInitialLoadFailure();
        }

        public override void _ExitTree()
        {
            _firstFloor?.Dispose();
            if (Current == this)
                Current = null;

            if (_generator != null)
            {
                _generator.StageGenerated -= OnStageGenerated;
                _generator.StageGenerationFailed -= OnStageGenerationFailed;
            }
        }

#if DEBUG
        internal bool DebugStage(bool hidden, int index = -1)
        {
            if (!DebugKeysEnabled || _generator == null || AllConfigs.Count == 0 || _transitionInProgress) return false;
            if (hidden)
            {
                foreach (var config in AllConfigs)
                    if (config?.IsHiddenFloor == true) UnlockHiddenFloor(config);
                return true;
            }
            if (index < 0) index = (_debugIndex + 1) % AllConfigs.Count;
            if (index >= AllConfigs.Count || AllConfigs[index] == null) return false;
            _debugIndex = index;
            ApplyStageAsync(AllConfigs[index]);
            return true;
        }
#endif

        public int PrepareElevatorOptions()
        {
            _pendingPlan = null;
            _pendingLoad = null;
            _displayedPlans = GetOptions().Select(GetCandidatePlan).OfType<StagePlan>().ToList();
            return _displayedPlans.Count;
        }

        private StagePlan? GetCandidatePlan(StageConfig config)
        {
            if (!_candidatePlans.TryGetValue(config, out var plan))
                _candidatePlans[config] = plan = _generator?.CreatePlan(config, _routeRevision, _roomTypeMisses);
            return plan;
        }

        public bool RefreshRoute(int index)
        {
            if (_transitionInProgress || _generator == null || index < 0 || index >= _displayedPlans.Count)
                return false;
            var config = _displayedPlans[index].Config;
            if (!GetOptions().Contains(config) || config.RouteMode is not (StageRouteMode.RandomMiddleRooms or StageRouteMode.Grid))
                return false;
            var replacement = _generator.CreatePlan(config, ++_routeRevision, _roomTypeMisses);
            if (replacement == null) return false;
            _pendingPlan = null;
            _pendingLoad = null;
            _candidatePlans[config] = replacement;
            _displayedPlans[index] = replacement;
            return true;
        }

        public IReadOnlyList<StagePlan> DisplayedPlans => _displayedPlans;

        public string DescribeOptions() => _displayedPlans.Count == 0
            ? "前方没有可前往的楼层"
            : string.Join("\n", _displayedPlans.Select((plan, index) =>
                $"{index + 1}. {plan.Config.DepartureLabel}　{plan.DescribeRoute()}"));

        public bool SelectStage(int index)
        {
            if (_transitionInProgress || index < 0 || index >= _displayedPlans.Count) return false;
            var plan = _displayedPlans[index];
            if (!GetOptions().Contains(plan.Config)) return false;
            _pendingPlan = plan;
            _pendingLoad = LoadPlanAsync(plan);
            return true;
        }

        public void CommitPending()
        {
            if (_pendingPlan is { } plan && PendingReady) QueueTransition(plan, _pendingLoad!.Result!);
        }

        public void GoToStage(StageConfig config, Vector2? landingPosition = null)
            => ApplyStageAsync(config, landingPosition);

        public void UnlockHiddenFloor(StageConfig config)
        {
            if (config.IsHiddenFloor) _unlockedHiddenFloors.Add(config);
        }

        public StagePlan? ChooseHiddenFloor(IEnumerable<StageConfig> destinations)
        {
            if (_transitionInProgress || _currentConfig?.IsHiddenFloor != false) return null;
            var plans = destinations.Where(config => config?.IsHiddenFloor == true)
                .Distinct().Select(GetCandidatePlan).OfType<StagePlan>().ToArray();
            return plans.Length == 0 ? null : plans[GD.RandRange(0, plans.Length - 1)];
        }

        public async Task<IReadOnlyList<PackedScene>?> LoadPlanAsync(StagePlan plan)
        {
            try
            {
                var rooms = await Task.WhenAll(plan.RoomPaths.Select(GetRoomLoad));
                return rooms.All(room => room?.CanInstantiate() == true)
                    ? rooms.Select(room => room!).ToArray() : null;
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[StageSession] {plan.Config.StageId}: {ex.Message}");
                return null;
            }
        }

        private Task<PackedScene?> GetRoomLoad(string path)
        {
            if (!_roomLoads.TryGetValue(path, out var load))
                _roomLoads[path] = load = LoadRoomAsync(path);
            return load;
        }

        // 只读目标场景导出的首层与目录，不在住宅实例化酒店、生成方案或消耗随机数。
        internal static async Task<PackedScene?[]> WarmEntryAsync(SceneTree tree, PackedScene shell)
        {
            try
            {
                var state = shell.GetState();
                StageConfig? first = null;
                RoomCatalog? catalog = null;
                for (int i = 0; i < state.GetNodeCount(); i++)
                for (int j = 0; j < state.GetNodePropertyCount(i); j++)
                {
                    var name = state.GetNodePropertyName(i, j);
                    if (name == nameof(StartStage) && state.GetNodePropertyValue(i, j).AsGodotObject() is StageConfig config)
                    {
                        if (first != null) return [];
                        first = config;
                    }
                    if (name == nameof(StageGeneratorManager.Catalog) && state.GetNodePropertyValue(i, j).AsGodotObject() is RoomCatalog rooms)
                    {
                        if (catalog != null) return [];
                        catalog = rooms;
                    }
                }
                if (first?.RouteMode != StageRouteMode.Grid || catalog == null) return [];
                var sources = StageGeneratorManager.GridSources(catalog, first);
                var paths = sources.Candidates.Where(c => c.RoomType switch {
                    RoomType.Hidden => first.GridFloor?.HiddenRooms?.MaxRooms > 0,
                    RoomType.Challenge => ChallengeRoomSelection.IsEnabled(c.Definition!, first),
                    RoomType.Begin or RoomType.End => true,
                    _ => c.RoomType.IsRandomMiddle()
                }).Select(c => c.ScenePath).Distinct();
                var loaded = await Task.WhenAll(paths.Select(path => LoadResourceAsync(tree, path, null)));
                GD.Print($"[StageSession] {first.StageId} 首层规划资源预热 {loaded.Count(room => room != null)}/{loaded.Length}");
                return loaded;
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[StageSession] 首层预热失败，保留正常规划加载：{ex.Message}");
                return [];
            }
        }

        private async Task<PackedScene?> LoadRoomAsync(string path)
        {
            try { return await LoadResourceAsync(GetTree(), path, this); }
            finally { _roomLoads.Remove(path); }
        }

        private static async Task<PackedScene?> LoadResourceAsync(SceneTree tree, string path, StageSession? owner)
        {
            bool loadStarted = false;
            try
            {
                // 首次等待后才进入 finally，确保并行请求能先登记。
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                if (owner != null && (!GodotObject.IsInstanceValid(owner) || !owner.IsInsideTree())) return null;
                if (ResourceLoader.LoadThreadedRequest(path, "PackedScene") != Error.Ok) return null;
                loadStarted = true;
                _activeRoomLoads++;
                while (true)
                {
                    switch (ResourceLoader.LoadThreadedGetStatus(path))
                    {
                        case ResourceLoader.ThreadLoadStatus.Loaded:
                            var scene = ResourceLoader.LoadThreadedGet(path) as PackedScene;
                            return owner == null || GodotObject.IsInstanceValid(owner) && owner.IsInsideTree() ? scene : null;
                        case ResourceLoader.ThreadLoadStatus.InProgress:
                            // 即使会话退出，已发出的资源请求也要等到结束才允许同步预热。
                            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                            break;
                        default:
                            GD.PushWarning($"[StageSession] 房间加载失败：{path}");
                            return null;
                    }
                }
            }
            finally
            {
                if (loadStarted) _activeRoomLoads--;
            }
        }

        private async void ApplyStageAsync(StageConfig config, Vector2? landingPosition = null)
        {
            if (_transitionInProgress) return;
            if (GetCandidatePlan(config) is not { } plan)
            {
                ShowInitialLoadFailure();
                return;
            }
            var source = _currentConfig;
            _transitionInProgress = true;
            var rooms = await LoadPlanAsync(plan);
            if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return;
            // 命中预热缓存时，不把首层整批装配挤在酒店入树的同一帧。
            if (!_runStarted && plan.GridLayout != null && rooms != null)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return;
            }
            _transitionInProgress = false;
            if (rooms != null && source == _currentConfig)
            {
                if (!QueueTransition(plan, rooms, landingPosition)) ShowInitialLoadFailure();
            }
            else ShowInitialLoadFailure();
        }

        public bool QueueTransition(StagePlan plan, IReadOnlyList<PackedScene> rooms,
            Vector2? landingPosition = null, Func<bool>? stillValid = null)
        {
            if (_transitionInProgress || _generator == null
                || _generator.GetNodeOrNull<Node2D>(_generator.WorldNodePath) == null
                || (plan.Config.RouteMode == StageRouteMode.Grid && plan.GridLayout == null)
                || rooms.Count != plan.RoomPaths.Count || !rooms.All(room => room.CanInstantiate()))
                return false;
            _transitionInProgress = true;
            Callable.From(() => ApplyStage(plan, rooms, landingPosition, stillValid)).CallDeferred();
            return true;
        }

        private void ApplyStage(StagePlan plan, IReadOnlyList<PackedScene> rooms,
            Vector2? landingPosition, Func<bool>? stillValid)
        {
            if (stillValid?.Invoke() == false)
            {
                _transitionInProgress = false;
                return;
            }
            var cutscene = GetParent()?.GetNodeOrNull<CutsceneManager>("CutsceneManager");
            if (cutscene?.IsPlaying == true)
            {
                _ = WaitForCutsceneAsync(cutscene, plan, rooms, landingPosition, stillValid);
                return;
            }

            var config = plan.Config;
            if (config.IsHiddenFloor)
                _hiddenEntryStage ??= _currentConfig;
            else
                _hiddenEntryStage = null;
            _currentConfig = config;
            _pendingPlan = null;
            _pendingLoad = null;
            _candidatePlans.Clear();
            _displayedPlans.Clear();

            foreach (var root in GetTree().GetNodesInGroup(CutsceneManager.SpawnedRootsGroup))
                if (GodotObject.IsInstanceValid(root)) root.QueueFree();

            _firstFloor?.Dispose();
            _firstFloor = null;
            _generator!.ClearWorldRemnants();
            Kuros.Items.World.WorldItemSpawner.ClearStageWorldItems(this);
            _generatingPlan = plan;
            _generator.Regenerate(plan, rooms, landingPosition);
        }

        private async System.Threading.Tasks.Task WaitForCutsceneAsync(
            CutsceneManager cutscene, StagePlan plan, IReadOnlyList<PackedScene> rooms,
            Vector2? landingPosition, Func<bool>? stillValid)
        {
            while (GodotObject.IsInstanceValid(cutscene) && cutscene.IsPlaying)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return;
            }
            Callable.From(() => ApplyStage(plan, rooms, landingPosition, stillValid)).CallDeferred();
        }

        private List<StageConfig> GetOptions()
        {
            var list = new List<StageConfig>();
            var current = _currentConfig;
            if (current == null) return list;

            var baseConfig = current.IsHiddenFloor && _hiddenEntryStage != null ? _hiddenEntryStage : current;
            int upFloor = baseConfig.UpFloorTarget != 0 ? baseConfig.UpFloorTarget : baseConfig.Floor + 1;
            int downFloor = baseConfig.DownFloorTarget;

            foreach (var config in AllConfigs)
            {
                if (config == null || config == current) continue;

                if (!config.IsHiddenFloor)
                {
                    if (config.Floor == upFloor || (downFloor != 0 && config.Floor == downFloor))
                        list.Add(config);
                }
                else if (!current.IsHiddenFloor && IsHiddenFloorAccessible(config))
                {
                    list.Add(config);
                }
            }
            return list;
        }

        private bool IsHiddenFloorAccessible(StageConfig config)
        {
            if (_unlockedHiddenFloors.Contains(config)) return true;
            if (!string.IsNullOrWhiteSpace(config.RequiredStoryFlag)
                && SaveManager.Instance?.CurrentGameData?.StoryFlags?.Contains(config.RequiredStoryFlag) == true)
                return true;

            string key = config.RequiredRoomKeyItemId;
            if (string.IsNullOrWhiteSpace(key)) return false;
            var inventory = (GetTree().GetFirstNodeInGroup("player") as SamplePlayer)?.InventoryComponent;
            if (inventory == null) return false;
            return inventory.Backpack?.Slots.Any(stack => stack?.Item.ItemId == key) == true
                || inventory.QuickBar?.Slots.Any(stack => stack?.Item.ItemId == key) == true
                || inventory.SpecialSlots.Values.Any(slot => slot.Stack?.Item.ItemId == key);
        }

        private void OnStageGenerationFailed()
        {
            _generatingPlan = null;
            _transitionInProgress = false;
            ShowInitialLoadFailure();
        }

        private void ShowInitialLoadFailure()
        {
            if (_initialLoadingCover == null) return;
            if (_initialLoadingCover.GetNodeOrNull<Label>("Message") is { } label)
                label.Text = "楼层加载失败，请返回主菜单后重试";
            _initialLoadingCover.Show();
            Kuros.UI.CloudSceneTransition.Find(GetTree())?.QueueFree();
        }

        private async Task RevealInitialStageAsync()
        {
            if (_initialLoadingCover == null) return;
            var tree = GetTree();
            // 等待传送后的区域检测与相机更新，避免解除遮罩时仍显示旧视口。
            for (int i = 0; i < 2; i++)
            {
                await ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
                if (!IsInstanceValid(this) || !IsInsideTree()) return;
            }
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            // 此时入场过场可能已接管相机，不再强行 SnapToTarget。
            if (_initialLoadingCover != null && IsInstanceValid(_initialLoadingCover))
                _initialLoadingCover.QueueFree();
            _initialLoadingCover = null;
            if (Kuros.UI.CloudSceneTransition.Find(tree) is { } cloud)
                await cloud.RevealAsync();
        }

        private void OnStageGenerated()
        {
            if (!_runStarted)
            {
                _runStarted = true;
                var saves = SaveManager.Instance;
                saves?.BeginRun(Progression);
                if (Progression != null && saves?.CurrentGameData is { } data && saves.HasActiveRun)
                    CompanionSkills?.ApplyRunLoadout(Progression, P2Progress.Read(data));
            }
            if (_generatingPlan is { } plan && SaveManager.Instance?.ActiveRun is { } run
                && run.EnterFloor(plan.Config) && ProgressPlayer != null)
                _firstFloor = new FirstFloorProgress(run, ProgressPlayer, _generator!.MountedRooms(plan));
            RecordRoomHistory();
            _transitionInProgress = false;
            if (_currentConfig is { } config && GetParent() is BattleSceneManager { AutoShowLevelName: true } manager)
                manager.ShowLevelNamePopup(config.ArrivalName);

            // 玩家被传送到新关起点，相机直接跟随（避免平滑滑过整关）
            var camera = GetNodeOrNull<CameraFollow>(CameraPath);
            if (camera != null && GodotObject.IsInstanceValid(camera))
                camera.SnapToTarget();
            _ = RevealInitialStageAsync();
        }

        private void RecordRoomHistory()
        {
            var plan = _generatingPlan;
            _generatingPlan = null;
            if (plan == null || plan.Config.IsHiddenFloor
                || plan.Config.RouteMode != StageRouteMode.RandomMiddleRooms) return;
            var tracked = AllConfigs.Where(config => config != null)
                .SelectMany(config => config.MiddleRoomRules)
                .Where(rule => rule != null && rule.GuaranteeAfter > 0)
                .Select(rule => rule.RoomType).Distinct();
            foreach (var type in tracked)
            {
                if (plan.RoomTypes.Contains(type))
                {
                    _roomTypeMisses[type] = 0;
                    continue;
                }
                bool eligible = _generator?.HasMiddleRoomCandidate(plan.Config, type) == true;
                var rule = plan.Config.MiddleRoomRules.FirstOrDefault(item => item?.RoomType == type);
                if (eligible && plan.Config.MiddleRoomCount > 0 && rule?.MaxCount != 0)
                    _roomTypeMisses[type] = _roomTypeMisses.GetValueOrDefault(type) + 1;
            }
        }
    }
}
