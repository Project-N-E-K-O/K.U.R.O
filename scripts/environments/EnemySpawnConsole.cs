using Godot;
using Kuros.Actors.Heroes;
using System;
using System.Collections.Generic;
using System.Linq;
using Kuros.Core;
using Kuros.Managers;
using Kuros.Scenes;
using System.Threading.Tasks;
using Kuros.UI;
using Kuros.Core.Interactions;
using Kuros.Utils;

namespace Kuros.Environments
{
    /// <summary>
    /// 敌人生成控制台交互器。
    /// 挂载到场景中作为独立的敌人生成系统，支持玩家靠近时显示提示，按交互键（interact）打开生成窗口，
    /// 选择敌人并确认后直接生成敌人（不依赖EnemySpawnManager）。
    /// </summary>
    public partial class EnemySpawnConsole : Node2D
    {
        /// <summary>敌人出场的触发模式。</summary>
        public enum BackEffectSpawnGateMode
        {
            Delay,
            BackEffectFrame,
            BackEffectFinished
        }

        /// <summary>敌人生成完成的信号。</summary>
        [Signal] public delegate void SpawnStartedEventHandler();
        /// <summary>单个敌人生成完成的信号。</summary>
        [Signal] public delegate void EnemySpawnedEventHandler(Node enemy, int index);
        /// <summary>所有敌人生成完成的信号。</summary>
        [Signal] public delegate void SpawnCompletedEventHandler();

        [ExportCategory("References")]
        /// <summary>敌人生成的目标父节点。（如果为空则使用当前节点的父节点）</summary>
        [Export] public NodePath SpawnParentPath { get; set; } = new NodePath();

        /// <summary>玩家死亡后的复活点（Node2D）。留空则不移动玩家位置。</summary>
        [Export] public NodePath PlayerRespawnPointPath { get; set; } = new NodePath();

        [ExportCategory("Enemy Configuration")]
        /// <summary>可生成的敌人场景列表。</summary>
        [Export] public PackedScene[]? EnemyScenes { get; set; }

        [ExportCategory("Spawn Area")]
        /// <summary>生成区域路径。（如果为空则尝试自动查找）</summary>
        [Export] public NodePath SpawnAreaPath { get; set; } = new NodePath("SpawnArea");
        
        /// <summary>交互检测区域路径。（如果为空则尝试自动查找）</summary>
        [Export] public NodePath InteractAreaPath { get; set; } = new NodePath("InteractArea");
        
        /// <summary>提示标签路径。（如果为空则尝试自动查找）</summary>
        [Export] public NodePath HintLabelPath { get; set; } = new NodePath("HintLabel");

        /// <summary>敌人限制区域路径。（玩家离开此区域时，区域内的敌人将被清除）</summary>
        [Export] public NodePath TestAreaPath { get; set; } = new NodePath("SpawnArea");

        [ExportCategory("UI")]
        /// <summary>生成窗口的场景路径。</summary>
        [Export] public string SpawnConsoleWindowPath { get; set; } 
            = "res://scenes/ui/windows/EnemySpawnConsoleWindow.tscn";

        [ExportCategory("Effects")]
        /// <summary>背景出场特效场景路径（仅在激活时加载）。</summary>
        [Export] public string BackEffectScenePath { get; set; }
            = "res://scenes/actors/etc/enemy_spaw_back.tscn";

        /// <summary>前景出场特效场景路径（仅在激活时加载）。</summary>
        [Export] public string FrontEffectScenePath { get; set; }
            = "res://scenes/actors/etc/enemy_spawn_front.tscn";

        /// <summary>背景特效的位置偏移。</summary>
        [Export] public Vector2 SpawnBackEffectOffset { get; set; } = Vector2.Zero;

        /// <summary>前景特效的位置偏移。</summary>
        [Export] public Vector2 SpawnFrontEffectOffset { get; set; } = Vector2.Zero;

        /// <summary>敌人生成的位置偏移（相对于计算出的生成点）。</summary>
        [Export] public Vector2 EnemySpawnOffset { get; set; } = Vector2.Zero;

        /// <summary>等待敌人出场的延迟时间（秒）。</summary>
        [Export(PropertyHint.Range, "0,5,0.05")] public float EnemyAppearDelay { get; set; } = 0.2f;

        /// <summary>敌人出场的触发模式。</summary>
        [Export] public BackEffectSpawnGateMode EnemyAppearGateMode { get; set; } = BackEffectSpawnGateMode.Delay;

        /// <summary>在BackEffectFrame模式下，等待背景特效到达的帧数。</summary>
        [Export(PropertyHint.Range, "0,300,1")] public int BackEffectAppearFrame { get; set; } = 8;

        /// <summary>在BackEffectFrame/BackEffectFinished模式下的超时时间（秒）。</summary>
        [Export(PropertyHint.Range, "0,10,0.05")] public float BackEffectGateTimeout { get; set; } = 3f;

        /// <summary>当特效门控失败时，是否回退到延迟模式。</summary>
        [Export] public bool FallbackToDelayWhenGateUnavailable { get; set; } = true;

        /// <summary>是否在敌人生成后自动降低前景特效（使敌人显示在特效前面）。</summary>
        [Export] public bool AutoLowerFrontEffectAfterEnemySpawn { get; set; } = false;

        /// <summary>降低前景特效的延迟时间（秒）。</summary>
        [Export(PropertyHint.Range, "0,5,0.05")] public float FrontEffectLowerDelay { get; set; } = 0f;

        /// <summary>前景特效生成后的Z轴偏移。</summary>
        [Export(PropertyHint.Range, "-1000,1000,1")] public int FrontEffectPostSpawnZOffset { get; set; } = -1;
        
        /// <summary>生成效果是否启用调试日志。</summary>
        [Export] public bool LogSpawnEffects { get; set; } = true;

        [ExportCategory("Spawn Behavior")]
        /// <summary>是否同时生成所有敌人（true 时并行生成，false 时顺序生成）。</summary>
        [Export] public bool SimultaneousSpawn { get; set; } = false;

        [ExportCategory("Friendly Spawns")]
        [Export] public Color FriendlyTint { get; set; } = new(0.76f, 1f, 0.92f);
        /// <summary>友军相对普通生成网格的横向偏移，以列间距为单位。</summary>
        [Export(PropertyHint.Range, "-0.75,0.75,0.05")] public float FriendlyColumnShift { get; set; } = -0.5f;
        [Export(PropertyHint.Range, "0.05,2,0.05")] public float FriendlyTargetInterval { get; set; } = 0.2f;

        [ExportCategory("Spawn Rewards")]
        /// <summary>开发者选项：控制台生成的敌人死亡时是否加分。默认 false = 不加分。</summary>
        [Export] public bool SpawnedEnemiesGrantScore { get; set; } = false;
        /// <summary>开发者选项：控制台生成的敌人死亡时是否掉落物品。默认 false = 不掉落。</summary>
        [Export] public bool SpawnedEnemiesDropLoot { get; set; } = false;

        [ExportCategory("Test Area Boundary")]
        /// <summary>是否为 TestArea 创建空气墙边界（阻挡敌人离开）。</summary>
        [Export] public bool CreateTestAreaBoundary { get; set; } = true;

        /// <summary>空气墙的厚度。</summary>
        [Export(PropertyHint.Range, "1,50,1")] public float BoundaryThickness { get; set; } = 2f;

        /// <summary>空气墙的碰撞层（应该包含敌人能碰撞的层）。</summary>
        [Export(PropertyHint.Layers2DPhysics)] public uint BoundaryCollisionLayer { get; set; } = 0;

        /// <summary>空气墙的碰撞掩码（应该包含敌人层 Layer 2）。</summary>
        [Export(PropertyHint.Layers2DPhysics)] public uint BoundaryCollisionMask { get; set; } = 0;

        private Area2D? _interactArea;
        private PlayerInteractionRange? _interactionRange;
        private ProximityOutlineHighlight? _outline;
        private Label? _hintLabel;
        private Area2D? _spawnArea;
        private Area2D? _testArea;
        private Node2D? _testAreaBoundary;  // 空气墙边界
        private EnemySpawnConsoleWindow? _spawnWindow;
        private bool _playerInRange;
        private int _spawnGeneration;
        private readonly List<(SampleEnemy Actor, bool Paused)> _allies = new();
        private double _targetRefresh;
        private GameActor? _playerActor;         // 玩家引用，用于死亡监听
        private bool _playerInSpawnArea;         // 玩家是否在 SpawnArea 内

        public override void _Ready()
        {
#if DEBUG
            AddToGroup("debug_spawn_console");
#endif
            base._Ready();

            _interactArea = GetNodeOrNull<Area2D>(InteractAreaPath);
            _hintLabel = GetNodeOrNull<Label>(HintLabelPath);
            KeyHintPresenter.Attach(_hintLabel, actionName: "interact");
            _outline = GetNodeOrNull<ProximityOutlineHighlight>("OutlineEffect");
            _spawnArea = GetNodeOrNull<Area2D>(SpawnAreaPath);
            _testArea = GetNodeOrNull<Area2D>(TestAreaPath);

            if (_interactArea != null)
            {
                _interactionRange = PlayerInteractionRange.Attach(_interactArea);
                _interactionRange.RangeChanged += OnRangeChanged;
                _playerInRange = _interactionRange.IsPlayerInRange;
            }
            else
            {
                GD.PushWarning($"[{nameof(EnemySpawnConsole)}] InteractArea not found at {InteractAreaPath}");
            }

            if (_spawnArea == null)
            {
                GD.PushWarning($"[{nameof(EnemySpawnConsole)}] SpawnArea not found at {SpawnAreaPath}");
            }

            if (_testArea != null)
            {
                // 为 TestArea 创建空气墙边界（阻挡敌人离开）
                if (CreateTestAreaBoundary)
                {
                    CreateTestAreaBoundaryWalls();
                }
            }
            else
            {
                GD.PushWarning($"[{nameof(EnemySpawnConsole)}] TestArea not found at {TestAreaPath}");
            }

            UpdateHintLabel();

            // 连接 SpawnArea 玩家进出检测（SpawnArea 需设置 collision_mask 包含玩家层）
            if (_spawnArea != null)
            {
                _spawnArea.BodyEntered += OnSpawnAreaBodyEntered;
                _spawnArea.BodyExited += OnSpawnAreaBodyExited;
            }

            // 改键后实时刷新提示文本
            GameSettingsManager.Instance.InputBindingsChanged += OnInputBindingsChanged;
        }

        public override void _ExitTree()
        {
            if (IsInstanceValid(_spawnWindow)) _spawnWindow!.CloseFor(this);
            CancelDeployments();
            base._ExitTree();
            if (GodotObject.IsInstanceValid(_interactionRange)) _interactionRange!.RangeChanged -= OnRangeChanged;

            if (_spawnArea != null)
            {
                _spawnArea.BodyEntered -= OnSpawnAreaBodyEntered;
                _spawnArea.BodyExited -= OnSpawnAreaBodyExited;
            }

            if (_playerActor != null && GodotObject.IsInstanceValid(_playerActor))
                _playerActor.HealthChanged -= OnPlayerHealthChanged;

            if (GameSettingsManager.Instance != null)
                GameSettingsManager.Instance.InputBindingsChanged -= OnInputBindingsChanged;

            // 销毁空气墙
            RemoveTestAreaBoundaryWalls();
        }

        public override void _Process(double delta)
        {
            if (_playerInRange && SamplePlayer.IsActionJustPressedGlobal("interact"))
            {
                // 共享输入只允许当前交互区内唯一的玩家打开本机。
                if (!IsInstanceValid(_interactArea)) return;
                GameActor? player = null;
                foreach (var body in _interactArea!.GetOverlappingBodies())
                {
                    if (body is not GameActor actor || !CanInteract(actor)) continue;
                    if (player != null) return;
                    player = actor;
                }
                if (player != null) OpenSpawnWindow(player);
            }
        }

        // ── 区域检测 ──────────────────────────────────────────────

        private void OnRangeChanged(bool inside)
        {
            _playerInRange = inside;
            UpdateHintLabel();
        }

        private void UpdateHintLabel()
        {
            _outline?.SetFeedbackEnabled(true);
            if (_hintLabel == null) return;
            _hintLabel.Visible = _playerInRange;
            if (_playerInRange)
                _hintLabel.Text = GameSettingsManager.Instance?.FormatActionPrompt("[{KEY}]", "interact") ?? "[{KEY}]";
        }

        private void OnInputBindingsChanged()
        {
            UpdateHintLabel();
        }

        // ── SpawnArea 边界 & 玩家死亡处理 ─────────────────────────

        private bool InConsoleRoom(GameActor actor) =>
            RoomScope2D.TryResolveMember(this, out var room) && AttackContext.InRoom(actor, GetWorld2D(), room);

        private bool CanInteract(GameActor player) => _playerInRange && IsVisibleInTree()
            && AttackContext.Live(player) && _interactionRange?.ContainsPlayer(player) == true && InConsoleRoom(player);

        private void BindPlayer(GameActor player)
        {
            if (_playerActor == player) return;
            if (IsInstanceValid(_playerActor)) _playerActor!.HealthChanged -= OnPlayerHealthChanged;
            _playerActor = player;
            _playerActor.HealthChanged += OnPlayerHealthChanged;
        }

        private void OnSpawnAreaBodyEntered(Node2D body)
        {
            if (body is not GameActor player || !player.IsInGroup("player") || !InConsoleRoom(player)) return;
            BindPlayer(player);
            _playerInSpawnArea = true;
        }

        private void OnSpawnAreaBodyExited(Node2D body)
        {
            if (body != _playerActor || !_playerInSpawnArea || IsQueuedForDeletion() || !IsInsideTree()) return;
            _playerInSpawnArea = false;
            KillAllEnemies();

            // 恢复满血（不传送位置）
            if (_playerActor != null && GodotObject.IsInstanceValid(_playerActor))
            {
                int healed = _playerActor.MaxHealth - _playerActor.CurrentHealth;
                _playerActor.RestoreHealth(_playerActor.MaxHealth);
                if (healed > 0)
                    FloatingDamageTextManager.Instance?.ShowFloatingHealing(healed, _playerActor.GlobalPosition, 0f);
            }
        }

        /// <summary>
        /// 玩家血量变化回调：血量归零时同步恢复血量（在 TakeDamage 判断 Die() 之前抢先恢复），
        /// 阻止死亡流程触发，同时消灭所有敌人并传送到复活点。
        /// </summary>
        private void OnPlayerHealthChanged(int current, int max)
        {
            if (current > 0 || !_playerInSpawnArea) return;
            if (_playerActor == null || !GodotObject.IsInstanceValid(_playerActor)) return;

            // 同步恢复满血：此时 TakeDamage 尚未调用 Die()，
            // NotifyHealthChanged 返回后 TakeDamage 检查 CurrentHealth <= 0 时已为 MaxHealth，Die() 不会被调用。
            int healed = _playerActor.MaxHealth - _playerActor.CurrentHealth;
            _playerActor.RestoreHealth(_playerActor.MaxHealth);
            if (healed > 0)
                FloatingDamageTextManager.Instance?.ShowFloatingHealing(healed, _playerActor.GlobalPosition, 0f);

            // 传送到复活点
            if (!PlayerRespawnPointPath.IsEmpty)
            {
                var point = GetNodeOrNull<Node2D>(PlayerRespawnPointPath);
                if (point != null)
                    _playerActor.GlobalPosition = point.GlobalPosition;
            }

            KillAllEnemies();
        }

        // 测试区的物理掩码只检测玩家，选敌和清场按实际区域形状、房间实例过滤。
        private IEnumerable<Node2D> TestEnemies()
        {
            if (!IsInstanceValid(_testArea) || !RoomScope2D.TryResolveMember(this, out var room)) yield break;
            var world = GetWorld2D();
            foreach (var node in GetTree().GetNodesInGroup("enemies"))
                if (node is Node2D enemy && AttackContext.InRoom(enemy, world, room)
                    && WorldActionInteractable.ContainsPoint(_testArea!, enemy.GlobalPosition))
                    yield return enemy;
        }

        private void KillAllEnemies()
        {
            CancelDeployments();
            foreach (var enemy in TestEnemies())
            {
                if (enemy is GameActor actor) actor.KillForced();
                else enemy.QueueFree();
            }
        }

        private static void Recall(SampleEnemy ally)
        {
            if (!IsInstanceValid(ally)) return;
            ally.CombatProfile?.Cancel();
            if (!ally.IsQueuedForDeletion()) ally.QueueFree();
        }

        private void CancelDeployments()
        {
            ++_spawnGeneration;
            foreach (var (ally, _) in _allies) Recall(ally);
            _allies.Clear();
        }

        public override void _PhysicsProcess(double delta)
        {
            if (_allies.Count == 0 || (_targetRefresh -= delta) > 0) return;
            _targetRefresh = FriendlyTargetInterval;
            GameActor[]? candidates = null;
            for (int i = _allies.Count - 1; i >= 0; --i)
            {
                var (ally, paused) = _allies[i];
                if (!AttackContext.Live(ally) || ally.CombatProfile is not { IsCancelled: false } profile
                    || !AttackContext.Live(profile.Beneficiary) || !InConsoleRoom(profile.Beneficiary) || !InConsoleRoom(ally))
                {
                    Recall(ally);
                    _allies.RemoveAt(i);
                    continue;
                }
                if (paused) continue;
                // 维持有效锁定，避免因距离波动打断正在进行的瞄准与投掷。
                if (ally.CombatTarget is { } current && IsInstanceValid(_testArea)
                    && WorldActionInteractable.ContainsPoint(_testArea!, current.GlobalPosition)) continue;
                candidates ??= TestEnemies().OfType<GameActor>()
                    .Where(actor => AttackContext.Live(actor) && actor.CanBeAffected(null)).ToArray();
                profile.SetTarget(candidates.Where(profile.Allows)
                    .MinBy(actor => ally.GlobalPosition.DistanceSquaredTo(actor.GlobalPosition)));
            }
        }

        /// <summary>
        /// 为 TestArea 创建空气墙边界（由4个 StaticBody2D + CollisionShape2D 组成）。
        /// 阻挡敌人离开测试区域。
        /// 使用与 BattleArenaBoundary 完全相同的坐标计算方式。
        /// </summary>
        private void CreateTestAreaBoundaryWalls()
        {
            if (_testArea == null || !GodotObject.IsInstanceValid(_testArea))
                return;

            if (_testAreaBoundary != null && GodotObject.IsInstanceValid(_testAreaBoundary))
                return; // 已经存在

            // 获取 TestArea 的 CollisionShape2D
            var collisionShape = _testArea.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
            if (collisionShape == null || collisionShape.Shape is not RectangleShape2D rectShape)
            {
                GD.PushWarning("[EnemySpawnConsole] TestArea must have a CollisionShape2D with RectangleShape2D");
                return;
            }

            // 使用与 BattleArenaBoundary 完全相同的坐标计算方式
            Vector2 arenaSize = rectShape.Size;
            Vector2 testAreaGlobalCenter = _testArea.GlobalPosition;
            Vector2 arenaPosition = testAreaGlobalCenter - arenaSize / 2f;  // Rect2 的 Position
            
            Vector2 arenaEnd = arenaPosition + arenaSize;
            Vector2 arenaCenter = arenaPosition + arenaSize / 2f;

            // 创建边界容器（作为 EnemySpawnConsole 的子节点）
            _testAreaBoundary = new Node2D
            {
                Name = "TestAreaBoundary",
                GlobalPosition = Vector2.Zero
            };

            AddChild(_testAreaBoundary);

            // 按 BattleArenaBoundary 的完全相同方式创建4面墙体
            
            // 上墙（Y-）
            CreateTestAreaWall(
                "TopWall",
                new Vector2(arenaCenter.X, arenaPosition.Y - BoundaryThickness / 2f),
                new Vector2(arenaSize.X, BoundaryThickness)
            );

            // 下墙（Y+）
            CreateTestAreaWall(
                "BottomWall",
                new Vector2(arenaCenter.X, arenaEnd.Y + BoundaryThickness / 2f),
                new Vector2(arenaSize.X, BoundaryThickness)
            );

            // 左墙（X-）
            CreateTestAreaWall(
                "LeftWall",
                new Vector2(arenaPosition.X - BoundaryThickness / 2f, arenaCenter.Y),
                new Vector2(BoundaryThickness, arenaSize.Y)
            );

            // 右墙（X+）
            CreateTestAreaWall(
                "RightWall",
                new Vector2(arenaEnd.X + BoundaryThickness / 2f, arenaCenter.Y),
                new Vector2(BoundaryThickness, arenaSize.Y)
            );

            if (LogSpawnEffects)
                GD.Print($"[EnemySpawnConsole] TestArea boundary walls created: arenaPosition={arenaPosition}, arenaSize={arenaSize}, arenaCenter={arenaCenter}");
        }

        /// <summary>
        /// 创建单个测试区域墙体。
        /// 使用与 BattleArenaBoundary.CreateWall() 完全相同的方式。
        /// </summary>
        private void CreateTestAreaWall(string wallName, Vector2 wallCenter, Vector2 wallSize)
        {
            var body = new StaticBody2D
            {
                Name = wallName,
                CollisionLayer = BoundaryCollisionLayer,
                CollisionMask = BoundaryCollisionMask
            };

            var shape = new CollisionShape2D
            {
                Shape = new RectangleShape2D { Size = wallSize }
            };

            body.AddChild(shape);
            _testAreaBoundary?.AddChild(body);

            // 设置全局位置（关键步骤，确保墙体位置正确）
            body.GlobalPosition = wallCenter;

            if (LogSpawnEffects)
                GD.Print($"[EnemySpawnConsole] Wall '{wallName}' created at GlobalPosition={wallCenter} with size {wallSize}");
        }

        /// <summary>
        /// 移除 TestArea 的空气墙边界。
        /// </summary>
        private void RemoveTestAreaBoundaryWalls()
        {
            if (_testAreaBoundary != null && GodotObject.IsInstanceValid(_testAreaBoundary))
            {
                _testAreaBoundary.QueueFree();
                _testAreaBoundary = null;

                if (LogSpawnEffects)
                    GD.Print("[EnemySpawnConsole] TestArea boundary walls removed");
            }
        }

        // ── 窗口打开 ──────────────────────────────────────────────

#if DEBUG
        internal bool DebugOpen(SamplePlayer player) => CanInteract(player) && OpenSpawnWindow(player);
#endif

        private bool OpenSpawnWindow(GameActor player)
        {
            BindPlayer(player);
            var scenes = GetConfiguredEnemyScenes();
            if (scenes.Count == 0)
            {
                // 不拦截开窗：窗口内有"未配置敌人"空状态占位（EnemySpawnConsoleWindow.PopulateEnemyList），
                // 且"消灭全部敌人"按钮在没有敌人列表时依然可用，窗口仍有一定用途。
                GD.PushWarning("[EnemySpawnConsole] No enemy scenes configured in EnemyScenes!");
            }

            EnsureSpawnWindow();
            if (!IsInstanceValid(_spawnWindow)) return false;

            // 只检查已选中的型号。探测实例不入树、不运行 AI，缓存随本次窗口关闭一起释放。
            var support = new Dictionary<PackedScene, bool>();
            bool SupportsFriendly(PackedScene scene)
            {
                if (support.TryGetValue(scene, out bool supported)) return supported;
                if (!scene.CanInstantiate()) return false;
                var probe = scene.Instantiate();
                supported = probe is SampleEnemy { SupportsCombatProfile: true };
                probe?.Free();
                return support[scene] = supported;
            }

            _spawnWindow!.ShowWindow(scenes, this, config =>
            {
                if (CanInteract(player))
                    _ = ProcessSpawnRequestsAsync(config, scenes, player);
            }, KillAllEnemies, SupportsFriendly);
            return _spawnWindow.Visible;
        }

        private void EnsureSpawnWindow()
        {
            if (_spawnWindow != null && GodotObject.IsInstanceValid(_spawnWindow))
                return;

            if (UIManager.Instance == null)
            {
                GD.PushError("[EnemySpawnConsole] UIManager not initialized!");
                return;
            }

            _spawnWindow = UIManager.Instance.LoadUI<EnemySpawnConsoleWindow>(
                SpawnConsoleWindowPath, UILayer.GameUI, "EnemySpawnConsoleWindow");

            if (_spawnWindow == null)
                GD.PushError("[EnemySpawnConsole] Failed to load EnemySpawnConsoleWindow!");
        }

        // ── 生成处理 ──────────────────────────────────────────────

        // 不同批次可同时处于出场动画中。每批独立保存玩家、阵营、AI 开关与特效。
        private sealed record SpawnBatch(int Generation, GameActor Player, bool Friendly, bool DisableAI,
            PackedScene? Back, PackedScene? Front);

        private bool IsCurrent(int generation, GameActor player) =>
            generation == _spawnGeneration && IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion()
            && player == _playerActor && AttackContext.Live(player) && InConsoleRoom(player);

        private async Task ProcessSpawnRequestsAsync(EnemySpawnConfig config, List<PackedScene> scenes, GameActor player)
        {
            var queue = new List<PackedScene>();
            foreach (var (index, count) in config.Requests)
            {
                if (index < 0 || index >= scenes.Count) return;
                for (int i = 0; i < count; i++) queue.Add(scenes[index]);
            }
            if (queue.Count == 0) return;

            int generation = _spawnGeneration;
            EmitSignal(SignalName.SpawnStarted);
            var back = LoadEffectAsync(BackEffectScenePath);
            var front = LoadEffectAsync(FrontEffectScenePath);
            var batch = new SpawnBatch(generation, player, config.Friendly, config.DisableAI, await back, await front);
            if (!IsCurrent(generation, player)) return;
            if (SimultaneousSpawn)
            {
                await Task.WhenAll(queue.Select((scene, i) => SpawnSingleEnemyAsync(scene, i, queue.Count, batch)));
            }
            else
            {
                for (int i = 0; i < queue.Count && IsCurrent(generation, player); i++)
                    await SpawnSingleEnemyAsync(queue[i], i, queue.Count, batch);
            }
            if (IsCurrent(generation, player)) EmitSignal(SignalName.SpawnCompleted);
        }

        private async Task<PackedScene?> LoadEffectAsync(string path)
        {
            if (string.IsNullOrEmpty(path) || ResourceLoader.LoadThreadedRequest(path) != Error.Ok) return null;
            var tree = GetTree();
            while (ResourceLoader.LoadThreadedGetStatus(path) == ResourceLoader.ThreadLoadStatus.InProgress)
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            return ResourceLoader.LoadThreadedGet(path) as PackedScene;
        }

        private async Task SpawnSingleEnemyAsync(PackedScene enemyScene, int spawnIndex, int totalCount, SpawnBatch batch)
        {
            var anchor = ResolveSpawnPosition(spawnIndex, totalCount, batch.Friendly);
            var effects = PlaySpawnEffects(anchor + SpawnBackEffectOffset, anchor + SpawnFrontEffectOffset, batch);
            await WaitForEnemyAppearGateAsync(effects.BackAnimatedSprite);
            if (!IsCurrent(batch.Generation, batch.Player)) return;

            var enemy = SpawnEnemyDirect(enemyScene, anchor + EnemySpawnOffset, spawnIndex, batch);
            if (enemy == null) return;
            if (batch.DisableAI && !batch.Friendly) DisableEnemyAI(enemy);
            EmitSignal(SignalName.EnemySpawned, enemy, spawnIndex);
            if (AutoLowerFrontEffectAfterEnemySpawn && effects.FrontEffectInstance != null)
                LowerFrontEffectAfterEnemySpawn(effects.FrontEffectInstance, enemy);
        }

        /// <summary>
        /// 根据 SpawnArea 的 CollisionShape2D 尺寸计算均匀分布的生成位置。
        /// 将生成位置在矩形区域内均匀分布，避免所有敌人重叠。
        /// </summary>
        private Vector2 ResolveSpawnPosition(int spawnIndex, int totalCount, bool friendly)
        {
            if (_spawnArea == null) return GlobalPosition;
            var shape = _spawnArea.GetChildren().OfType<CollisionShape2D>()
                .FirstOrDefault(s => !s.Disabled && s.Shape is RectangleShape2D);
            if (shape?.Shape is not RectangleShape2D rect) return _spawnArea.GlobalPosition;

            int cols = Mathf.CeilToInt(Mathf.Sqrt(totalCount));
            int rows = Mathf.CeilToInt((float)totalCount / cols);
            // 沿用普通批次的均匀网格。友军默认向左错开半格，避免与单只或双只敌人重叠。
            float x = (spawnIndex % cols + 1f + (friendly ? FriendlyColumnShift : 0f)) / (cols + 1);
            float y = (spawnIndex / cols + 1f) / (rows + 1);
            return shape.ToGlobal((new Vector2(x, y) - Vector2.One / 2f) * rect.Size);
        }

        private SpawnEffectRefs PlaySpawnEffects(Vector2 backEffectPos, Vector2 frontEffectPos, SpawnBatch batch)
        {
            SpawnEffectRefs effectRefs = new();

            if (batch.Back == null && batch.Front == null)
                return effectRefs;

            Node? parent = GetParent() ?? GetTree().Root;
            if (parent == null) return effectRefs;

            if (batch.Back != null)
            {
                var backInstance = batch.Back.Instantiate<Node2D>();
                if (backInstance != null)
                {
                    parent.AddChild(backInstance);
                    backInstance.GlobalPosition = backEffectPos;
                    var backAnimSprite = ConfigureAndPlayEffect(backInstance);

                    effectRefs.BackEffectInstance = backInstance;
                    effectRefs.BackAnimatedSprite = backAnimSprite;

                    if (LogSpawnEffects)
                    {
                        GD.Print($"[EnemySpawnConsole] Back effect spawned at {backEffectPos}");
                    }
                }
            }

            if (batch.Front != null)
            {
                var frontInstance = batch.Front.Instantiate<Node2D>();
                if (frontInstance != null)
                {
                    parent.AddChild(frontInstance);
                    frontInstance.GlobalPosition = frontEffectPos;

                    // 应用Z偏移
                    if (FrontEffectPostSpawnZOffset != 0 && frontInstance is CanvasItem canvasItem)
                    {
                        canvasItem.ZIndex += FrontEffectPostSpawnZOffset;
                    }

                    var frontAnimSprite = ConfigureAndPlayEffect(frontInstance);
                    effectRefs.FrontEffectInstance = frontInstance;
                    effectRefs.FrontAnimatedSprite = frontAnimSprite;

                    if (LogSpawnEffects)
                    {
                        GD.Print($"[EnemySpawnConsole] Front effect spawned at {frontEffectPos}, z offset={FrontEffectPostSpawnZOffset}");
                    }
                }
            }

            return effectRefs;
        }

        /// <summary>
        /// 配置特效：重置动画状态，禁用循环播放，并在动画完成后自动销毁。
        /// </summary>
        private AnimatedSprite2D? ConfigureAndPlayEffect(Node2D effectInstance)
        {
            // 查找 AnimatedSprite2D 组件
            AnimatedSprite2D? animatedSprite = effectInstance as AnimatedSprite2D;
            if (animatedSprite == null)
            {
                // 如果不是 AnimatedSprite2D，在子节点中查找
                foreach (Node child in effectInstance.FindChildren("*", "AnimatedSprite2D", true, false))
                {
                    if (child is AnimatedSprite2D foundSprite)
                    {
                        animatedSprite = foundSprite;
                        break;
                    }
                }
            }

            if (animatedSprite != null && animatedSprite.SpriteFrames != null)
            {
                var animationName = animatedSprite.Animation;
                if (!string.IsNullOrEmpty(animationName.ToString()))
                {
                    // 重置动画状态到初始状态
                    animatedSprite.Visible = true;
                    animatedSprite.Frame = 0;
                    animatedSprite.FrameProgress = 0f;
                    animatedSprite.SpeedScale = 1f;
                    
                    // 禁用循环
                    animatedSprite.SpriteFrames.SetAnimationLoop(animationName, false);
                    
                    // 开始播放
                    animatedSprite.Play(animationName);

                    // 动画完成后销毁
                    animatedSprite.AnimationFinished += () =>
                    {
                        if (GodotObject.IsInstanceValid(effectInstance))
                        {
                            effectInstance.QueueFree();
                        }
                    };

                    if (LogSpawnEffects)
                    {
                        GD.Print($"[EnemySpawnConsole] Effect configured: anim={animationName}, loop=false, frames={animatedSprite.SpriteFrames.GetFrameCount(animationName)}, speedScale={animatedSprite.SpeedScale}");
                    }
                    return animatedSprite;
                }
                
                GD.PushWarning($"[EnemySpawnConsole] AnimatedSprite2D found but animation is invalid. anim={animatedSprite.Animation}");
            }
            else if (animatedSprite == null)
            {
                GD.PushWarning($"[EnemySpawnConsole] Effect scene does not contain AnimatedSprite2D");
            }

            effectInstance.Visible = true;

            // 如果没有找到有效的 AnimatedSprite2D 或动画，设置超时自动销毁
            var timer = GetTree().CreateTimer(Mathf.Max(EnemyAppearDelay, 0.5f));
            timer.Timeout += () =>
            {
                if (GodotObject.IsInstanceValid(effectInstance))
                {
                    effectInstance.QueueFree();
                }
            };
            
            return animatedSprite;
        }

        /// <summary>
        /// 等待敌人出场，根据配置的模式选择等待方式。
        /// </summary>
        private async System.Threading.Tasks.Task WaitForEnemyAppearGateAsync(AnimatedSprite2D? backAnimatedSprite)
        {
            switch (EnemyAppearGateMode)
            {
                case BackEffectSpawnGateMode.BackEffectFrame:
                    if (await WaitForBackEffectFrameAsync(backAnimatedSprite))
                        return;
                    break;
                    
                case BackEffectSpawnGateMode.BackEffectFinished:
                    if (await WaitForBackEffectFinishedAsync(backAnimatedSprite))
                        return;
                    break;
            }

            // Fallback或Delay模式
            if (EnemyAppearGateMode == BackEffectSpawnGateMode.Delay || FallbackToDelayWhenGateUnavailable)
            {
                await System.Threading.Tasks.Task.Delay((int)(EnemyAppearDelay * 1000));
            }
        }

        /// <summary>
        /// 等待背景特效到达指定帧数。
        /// </summary>
        private async System.Threading.Tasks.Task<bool> WaitForBackEffectFrameAsync(AnimatedSprite2D? backAnimatedSprite)
        {
            if (!GodotObject.IsInstanceValid(backAnimatedSprite) || backAnimatedSprite == null)
                return false;

            int targetFrame = Mathf.Max(0, BackEffectAppearFrame);
            var animationName = backAnimatedSprite.Animation;
            
            if (backAnimatedSprite.SpriteFrames != null && !string.IsNullOrEmpty(animationName.ToString()))
            {
                int frameCount = backAnimatedSprite.SpriteFrames.GetFrameCount(animationName);
                if (frameCount > 0)
                {
                    targetFrame = Mathf.Clamp(targetFrame, 0, frameCount - 1);
                }
            }

            double timeout = Mathf.Max(0f, BackEffectGateTimeout);
            double start = Time.GetTicksMsec() / 1000.0;

            while (GodotObject.IsInstanceValid(backAnimatedSprite))
            {
                if (backAnimatedSprite.Frame >= targetFrame)
                {
                    if (LogSpawnEffects)
                        GD.Print($"[EnemySpawnConsole] Back effect frame gate reached: {backAnimatedSprite.Frame}/{targetFrame}");
                    return true;
                }

                if (timeout > 0 && (Time.GetTicksMsec() / 1000.0 - start) >= timeout)
                {
                    if (LogSpawnEffects)
                        GD.PushWarning($"[EnemySpawnConsole] Back effect frame gate timeout after {BackEffectGateTimeout}s");
                    return false;
                }

                await System.Threading.Tasks.Task.Delay(16); // ~60fps
            }

            return false;
        }

        /// <summary>
        /// 等待背景特效播放完成。
        /// </summary>
        private async System.Threading.Tasks.Task<bool> WaitForBackEffectFinishedAsync(AnimatedSprite2D? backAnimatedSprite)
        {
            if (!GodotObject.IsInstanceValid(backAnimatedSprite) || backAnimatedSprite == null)
                return false;

            if (!backAnimatedSprite.IsPlaying())
                return true;

            double timeout = Mathf.Max(0f, BackEffectGateTimeout);
            double start = Time.GetTicksMsec() / 1000.0;

            while (GodotObject.IsInstanceValid(backAnimatedSprite))
            {
                if (!backAnimatedSprite.IsPlaying())
                {
                    if (LogSpawnEffects)
                        GD.Print($"[EnemySpawnConsole] Back effect finished gate reached");
                    return true;
                }

                if (timeout > 0 && (Time.GetTicksMsec() / 1000.0 - start) >= timeout)
                {
                    if (LogSpawnEffects)
                        GD.PushWarning($"[EnemySpawnConsole] Back effect finished gate timeout after {BackEffectGateTimeout}s");
                    return false;
                }

                await System.Threading.Tasks.Task.Delay(16); // ~60fps
            }

            return false;
        }

        /// <summary>
        /// 敌人生成后，降低前景特效使其显示在敌人后面。
        /// </summary>
        private async void LowerFrontEffectAfterEnemySpawn(Node2D frontEffectNode, Node enemy)
        {
            if (frontEffectNode == null || !GodotObject.IsInstanceValid(frontEffectNode))
                return;

            if (enemy is not Node2D enemyNode || !GodotObject.IsInstanceValid(enemyNode))
                return;

            // 等待降低延迟
            if (FrontEffectLowerDelay > 0f)
            {
                await System.Threading.Tasks.Task.Delay((int)(FrontEffectLowerDelay * 1000));
            }

            if (!GodotObject.IsInstanceValid(frontEffectNode) || !GodotObject.IsInstanceValid(enemyNode))
                return;

            // 将前景特效的Z设置为敌人Z - 1（在敌人后面）
            if (frontEffectNode is CanvasItem frontCanvas && enemyNode is CanvasItem enemyCanvas)
            {
                frontCanvas.ZIndex = enemyCanvas.ZIndex - 1;
                
                if (LogSpawnEffects)
                {
                    GD.Print($"[EnemySpawnConsole] Front effect lowered: {frontCanvas.Name} z={frontCanvas.ZIndex} (enemy z={enemyCanvas.ZIndex})");
                }
            }
        }

        /// <summary>
        /// 特效引用容器。
        /// </summary>
        private sealed class SpawnEffectRefs
        {
            public Node2D? BackEffectInstance;
            public AnimatedSprite2D? BackAnimatedSprite;
            public Node2D? FrontEffectInstance;
            public AnimatedSprite2D? FrontAnimatedSprite;
        }

        /// <summary>
        /// 获取配置的敌人场景列表。
        /// </summary>
        public List<PackedScene> GetConfiguredEnemyScenes()
        {
            List<PackedScene> scenes = new();
            if (EnemyScenes == null) return scenes;
            
            foreach (var scene in EnemyScenes)
            {
                if (scene != null)
                {
                    scenes.Add(scene);
                }
            }
            return scenes;
        }

        /// <summary>
        /// 直接生成敌人（不依赖EnemySpawnManager）。
        /// </summary>
        public Node? SpawnEnemyDirect(PackedScene enemyScene, Vector2 spawnPosition, int spawnIndex) =>
            SpawnEnemyDirect(enemyScene, spawnPosition, spawnIndex, null);

        private Node? SpawnEnemyDirect(PackedScene enemyScene, Vector2 spawnPosition, int spawnIndex, SpawnBatch? batch)
        {
            if (enemyScene == null)
            {
                GD.PushWarning($"[{nameof(EnemySpawnConsole)}] EnemyScene 未设置，无法生成敌人。");
                return null;
            }

            var instance = enemyScene.Instantiate();
            if (instance == null)
            {
                GD.PushWarning($"[{nameof(EnemySpawnConsole)}] 敌人场景实例化失败。scene={enemyScene.ResourcePath}");
                return null;
            }

            bool friendly = batch?.Friendly == true;
            if (friendly)
            {
                // 入树前再次核对真实实例。即使场景在确认后变化，也绝不能退回普通敌人生成。
                if (instance is not SampleEnemy { SupportsCombatProfile: true } ally)
                {
                    GD.PushWarning($"[{nameof(EnemySpawnConsole)}] 该型号不支持友军：{enemyScene.ResourcePath}");
                    instance.Free();
                    return null;
                }
                ally.ConfigureCombat(new AttackProfile(batch!.Player, null, TargetableFactions.Enemy));
                ally.Modulate *= FriendlyTint;
            }

            DisableEnemySpawnState(instance);
            if (friendly || !SpawnedEnemiesDropLoot) DisableEnemyLoot(instance);
            if (instance is SampleEnemy sampleEnemy) sampleEnemy.GrantsScore = !friendly && SpawnedEnemiesGrantScore;

            var parent = ResolveSpawnParent();
            if (instance is Node2D actorNode)
                actorNode.Position = parent is Node2D parent2D && !actorNode.TopLevel
                    ? parent2D.ToLocal(spawnPosition) : spawnPosition;
            parent.AddChild(instance);
            if (instance is Node2D node2D) StabilizeSpawnedEnemyVisualAsync(node2D);
            EnsureSpawnedEnemyVisible(instance);
            if (instance is GameActor actor) actor.FlipFacing(false);
            instance.Name = $"{instance.Name}_{spawnIndex + 1}";
            if (friendly)
            {
                _allies.Add(((SampleEnemy)instance, batch!.DisableAI));
                _targetRefresh = 0;
            }

            Kuros.Core.Events.CombatFeedbackEvents.ReportSpawn(instance);
            return instance;
        }

        /// <summary>
        /// 获取敌人应该添加到的父节点。
        /// </summary>
        private Node ResolveSpawnParent()
        {
            if (!SpawnParentPath.IsEmpty)
            {
                var customParent = GetNodeOrNull<Node>(SpawnParentPath);
                if (customParent != null)
                {
                    return customParent;
                }
            }

            return GetParent() ?? this;
        }

        /// <summary>
        /// 确保敌人及其子节点可见且不透明。
        /// </summary>
        private void EnsureSpawnedEnemyVisible(Node enemyRoot)
        {
            EnsureCanvasItemVisible(enemyRoot as CanvasItem);

            Node? spineNode = enemyRoot is GameActor actor
                ? actor.ResolveSpineSprite() : enemyRoot.GetNodeOrNull("SpineSprite");
            if (spineNode is CanvasItem spineCanvas)
            {
                EnsureCanvasItemVisible(spineCanvas);
            }

            Node? spriteNode = enemyRoot.GetNodeOrNull("Sprite2D");
            if (spriteNode is CanvasItem spriteCanvas)
            {
                EnsureCanvasItemVisible(spriteCanvas);
            }

            if (LogSpawnEffects)
            {
                string spineInfo = DescribeCanvasItem(spineNode as CanvasItem);
                string spriteInfo = DescribeCanvasItem(spriteNode as CanvasItem);
                GD.Print($"[{nameof(EnemySpawnConsole)}] Enemy visual restore: root={DescribeCanvasItem(enemyRoot as CanvasItem)}, spine={spineInfo}, sprite={spriteInfo}");
            }
        }

        /// <summary>
        /// 确保单个CanvasItem可见且透明度为1。
        /// </summary>
        private static void EnsureCanvasItemVisible(CanvasItem? item)
        {
            if (item == null || !GodotObject.IsInstanceValid(item))
            {
                return;
            }

            item.Visible = true;
            Color modulate = item.Modulate;
            if (modulate.A < 1f)
            {
                modulate.A = 1f;
                item.Modulate = modulate;
            }

            Color selfModulate = item.SelfModulate;
            if (selfModulate.A < 1f)
            {
                selfModulate.A = 1f;
                item.SelfModulate = selfModulate;
            }
        }

        /// <summary>
        /// 获取CanvasItem的描述信息（用于日志）。
        /// </summary>
        private static string DescribeCanvasItem(CanvasItem? item)
        {
            if (item == null || !GodotObject.IsInstanceValid(item))
            {
                return "null";
            }

            return $"{item.Name}(visible={item.Visible}, modA={item.Modulate.A:0.##}, selfA={item.SelfModulate.A:0.##}, z={item.ZIndex})";
        }

        /// <summary>
        /// 异步稳定敌人的视觉效果（多帧等待确保正确渲染）。
        /// </summary>
        private async void StabilizeSpawnedEnemyVisualAsync(Node2D enemyNode2D)
        {
            if (!GodotObject.IsInstanceValid(enemyNode2D))
            {
                return;
            }

            for (int i = 0; i < 3; i++)
            {
                if (!IsInstanceValid(this) || !IsInsideTree()) return;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

                if (!GodotObject.IsInstanceValid(enemyNode2D))
                {
                    return;
                }

                EnsureSpawnedEnemyVisible(enemyNode2D);
            }

            if (LogSpawnEffects)
            {
                GD.Print($"[{nameof(EnemySpawnConsole)}] Enemy visual stabilization complete: {DescribeCanvasItem(enemyNode2D)}");
            }
        }

        /// <summary>
        /// 禁用敌人 EnemySpawn 状态（所有测试敌人都不能召唤其他敌人）。
        /// </summary>
        private void DisableEnemySpawnState(Node enemy)
        {
            if (enemy == null || !GodotObject.IsInstanceValid(enemy))
                return;

            var stateMachine = enemy.GetNodeOrNull<Node>("StateMachine");
            if (stateMachine == null)
                return;

            var enemySpawnState = stateMachine.GetNodeOrNull<Node>("EnemySpawn");
            if (enemySpawnState != null)
            {
                stateMachine.RemoveChild(enemySpawnState);
                enemySpawnState.QueueFree();
            }
        }

        /// <summary>
        /// 禁用敌人AI（暂停所有AI行为）。
        /// </summary>
        private void DisableEnemyAI(Node enemy)
        {
            if (enemy == null || !GodotObject.IsInstanceValid(enemy))
                return;

            // 策略：禁用 ControllerDetectionArea、AttackDetectionArea 和 AttackArea 的碰撞检测
            // 直接将collision_mask设置为0，让它们无法检测任何东西（包括玩家）
            bool aiDisabled = false;

            // 禁用 ControllerDetectionArea（用于AttackController的玩家检测）
            var controllerDetectionArea = enemy.GetNodeOrNull<Area2D>("Sprite2D/ControllerDetectionArea");
            if (controllerDetectionArea != null)
            {
                controllerDetectionArea.CollisionMask = 0;
                if (LogSpawnEffects)
                    GD.Print($"[EnemySpawnConsole] Disabled ControllerDetectionArea collision_mask for enemy: {enemy.Name}");
                aiDisabled = true;
            }

            // 禁用 AttackDetectionArea（用于某些攻击的玩家检测）
            var attackDetectionArea = enemy.GetNodeOrNull<Area2D>("Sprite2D/AttackDetectionArea");
            if (attackDetectionArea != null)
            {
                attackDetectionArea.CollisionMask = 0;
                if (LogSpawnEffects)
                    GD.Print($"[EnemySpawnConsole] Disabled AttackDetectionArea collision_mask for enemy: {enemy.Name}");
                aiDisabled = true;
            }

            // 禁用 AttackArea（用于发起攻击的伤害判定区域）
            var attackArea = enemy.GetNodeOrNull<Area2D>("Sprite2D/AttackArea");
            if (attackArea != null)
            {
                attackArea.CollisionMask = 0;
                if (LogSpawnEffects)
                    GD.Print($"[EnemySpawnConsole] Disabled AttackArea collision_mask for enemy: {enemy.Name}");
                aiDisabled = true;
            }

            if (aiDisabled)
            {
                if (LogSpawnEffects)
                    GD.Print($"[EnemySpawnConsole] AI disabled for enemy: {enemy.Name}");
            }
            else
            {
                GD.PushWarning($"[EnemySpawnConsole] Could not find detection areas for enemy: {enemy.Name}");
            }
        }

        /// <summary>
        /// 禁用敌人掉落物品（清空LootDropTable）。
        /// </summary>
        private void DisableEnemyLoot(Node enemy)
        {
            if (enemy == null || !GodotObject.IsInstanceValid(enemy))
                return;

            // 尝试获取 GameActor 并清空其 LootTable
            if (enemy is Core.GameActor gameActor)
            {
                gameActor.LootTable = null;
                if (LogSpawnEffects)
                    GD.Print($"[EnemySpawnConsole] Disabled loot for enemy: {enemy.Name}");
                return;
            }

            GD.PushWarning($"[EnemySpawnConsole] Could not disable loot for enemy: {enemy.Name}");
        }
    }
}
