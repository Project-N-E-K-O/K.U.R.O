using System;
using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Kuros.Core;

namespace Kuros.Controllers
{
    /// <summary>
    /// 进入触发范围后批量生成敌人的管理器。
    /// 支持选择敌人场景、生成数量、触发范围，以及前后景出场动画。
    /// </summary>
    [Tool]
    [GlobalClass]
    public partial class EnemySpawnManager : Node2D
    {
        public enum BackEffectSpawnGateMode
        {
            Delay,
            BackEffectFrame,
            BackEffectFinished
        }

        public enum EnemySelectionMode
        {
            Sequential,
            Random
        }

        /// <summary>生成队列条目：场景 + 入树前的属性覆盖。无变体配置时 Overrides=null，等价旧行为。</summary>
        private sealed class SpawnEntry
        {
            public PackedScene Scene = null!;
            public EnemyPropertyOverride[]? Overrides;
        }

        [Signal] public delegate void SpawnStartedEventHandler();
        [Signal] public delegate void EnemySpawnedEventHandler(Node enemy, int index);
        [Signal] public delegate void SpawnCompletedEventHandler();

        [ExportCategory("Enemy")]
        [Export] public PackedScene EnemyScene { get; set; } = null!;
        [Export] public Array<PackedScene> EnemyScenes { get; set; } = new();
        /// <summary>生成变体（场景 + 根/子节点属性覆盖）。非空时优先于 EnemyScene/EnemyScenes；
        /// 留空时完全沿用旧的场景列表行为。</summary>
        [Export] public Array<EnemySpawnVariant> EnemyVariants { get; set; } = new();
        [Export] public EnemySelectionMode MultiEnemySelectionMode { get; set; } = EnemySelectionMode.Sequential;
        [Export] public bool SpawnCountPerEnemyType { get; set; } = false;
        [Export(PropertyHint.Range, "1,100,1")] public int SpawnCount { get; set; } = 1;
        [Export(PropertyHint.Range, "0,10,0.05")] public float SpawnInterval { get; set; } = 0.15f;
        [Export] public NodePath SpawnParentPath { get; set; } = new NodePath();
        [Export] public bool SpawnOnReady { get; set; } = false;
        [Export] public bool TriggerOnce { get; set; } = true;
        [Export] public bool SimultaneousSpawn { get; set; } = false;   // 是否同时生成所有敌人
        /// <summary>
        /// 是否启用自动触发器（TriggerArea）。
        /// 作为 WaveSpawnManager 的子波次时应设为 false，由 WaveSpawnManager 统一驱动。
        /// </summary>
        [Export] public bool EnableTrigger { get; set; } = true;

        [ExportCategory("Trigger")]
        [Export] public Area2D? TriggerArea { get; set; }
        [Export] public bool AutoConfigureAssignedTriggerArea { get; set; } = false;
        [Export] public string TriggerGroupName { get; set; } = "player";
        [Export] public Vector2 TriggerOffset { get; set; } = Vector2.Zero;
        [Export] public Vector2 TriggerSize { get; set; } = new Vector2(320, 180);
        [Export] public uint TriggerCollisionLayer { get; set; } = 0;
        [Export] public uint TriggerCollisionMask { get; set; } = uint.MaxValue;

        [ExportCategory("Spawn Placement")]
        [Export] public bool UseExplicitSpawnOffsets { get; set; } = false;
        [Export] public Array<Vector2> SpawnOffsets { get; set; } = new();
        [Export] public Vector2 SpawnAreaExtents { get; set; } = new Vector2(96, 48);
        [Export] public Vector2 EnemySpawnOffset { get; set; } = Vector2.Zero;
        [Export] public bool AlignEnemyFacingToManager { get; set; } = true;
        [Export] public bool FaceRightOnSpawn { get; set; } = false;

        // 智能落点检测：优先生成在无障碍物的位置（默认检测 Layer 1，即家具/环境静态体）
        [Export] public bool EnableSmartSpawnPlacement { get; set; } = true;
        [Export(PropertyHint.Layers2DPhysics)] public uint ObstacleCheckMask { get; set; } = 1u; //检测障碍物的层，默认Layer 1
        [Export(PropertyHint.Range, "1,30,1")] public int MaxSpawnAttempts { get; set; } = 10;
        [Export(PropertyHint.Range, "4,500,2")] public float SpawnCheckRadius { get; set; } = 60f; // 生成点周围这个半径范围内如果有障碍物则视为不合适的落点
        /// <summary>敌人最小间距（px）：智能采样时避开本批已占用/已生成的锚点，防止连续生成叠在一起。0 = 不避让。</summary>
        [Export(PropertyHint.Range, "0,300,2")] public float MinEnemySpacing { get; set; } = 40f;

        private const string DefaultBackEffectPath = "res://scenes/actors/etc/enemy_spaw_back.tscn";
        private const string DefaultFrontEffectPath = "res://scenes/actors/etc/enemy_spawn_front.tscn";

        // 按需加载的运行时特效场景（在 SpawnSequenceAsync 期间加载，结束后释放）
        private PackedScene? _runtimeBackEffectScene;
        private PackedScene? _runtimeFrontEffectScene;

        [ExportCategory("Spawn FX")]
        [Export] public PackedScene? SpawnBackEffectScene { get; set; }
        [Export] public PackedScene? SpawnFrontEffectScene { get; set; }
        [Export] public Vector2 SpawnBackEffectOffset { get; set; } = Vector2.Zero;
        [Export] public Vector2 SpawnFrontEffectOffset { get; set; } = Vector2.Zero;
        [Export(PropertyHint.Range, "0,5,0.05")] public float EnemyAppearDelay { get; set; } = 1.0f;
        [Export] public BackEffectSpawnGateMode EnemyAppearGateMode { get; set; } = BackEffectSpawnGateMode.Delay;
        [Export(PropertyHint.Range, "0,300,1")] public int BackEffectAppearFrame { get; set; } = 8;
        [Export(PropertyHint.Range, "0,10,0.05")] public float BackEffectGateTimeout { get; set; } = 3f;
        [Export] public bool FallbackToDelayWhenGateUnavailable { get; set; } = true;
        [Export] public bool AutoLowerFrontEffectAfterEnemySpawn { get; set; } = false;
        [Export(PropertyHint.Range, "0,5,0.05")] public float FrontEffectLowerDelay { get; set; } = 0f;
        [Export(PropertyHint.Range, "-1000,1000,1")] public int FrontEffectPostSpawnZOffset { get; set; } = -1;

        // [ExportCategory("Y-Sort")]
        // [Export] public bool EnableYAxisAutoLayering { get; set; } = false;
        // [Export(PropertyHint.Range, "0.1,20,0.1")] public float YAxisZScale { get; set; } = 1f;
        // [Export(PropertyHint.Range, "-10000,10000,1")] public int YAxisZBase { get; set; } = 0;
        // [Export] public bool ClampYAxisZRange { get; set; } = true;
        // [Export(PropertyHint.Range, "-10000,10000,1")] public int YAxisZMin { get; set; } = -200;
        // [Export(PropertyHint.Range, "-10000,10000,1")] public int YAxisZMax { get; set; } = 400;
        // [Export(PropertyHint.Range, "-1000,1000,1")] public int EnemyZOffset { get; set; } = 0;

        [ExportCategory("Debug")]
        [Export] public bool ShowDebugOverlay { get; set; } = true;
        [Export] public bool ShowDebugOverlayInGame { get; set; } = false;
        /// <summary>生成时序/特效位置调试日志开关（默认关闭——所有关卡实例均已显式 false，调试时临时开启）。</summary>
        [Export] public bool LogSpawnEffectPositions { get; set; } = false;
        [Export] public Color TriggerDebugColor { get; set; } = new Color(0.2f, 0.8f, 1f, 0.9f);
        [Export] public Color SpawnDebugColor { get; set; } = new Color(1f, 0.85f, 0.25f, 0.9f);
        [Export] public Color ExplicitPointDebugColor { get; set; } = new Color(1f, 0.45f, 0.2f, 1f);
        [Export] public Color BackEffectPointColor { get; set; } = new Color(0.4f, 0.9f, 1f, 1f);
        [Export] public Color FrontEffectPointColor { get; set; } = new Color(1f, 0.5f, 0.9f, 1f);
        [Export(PropertyHint.Range, "1,8,0.5")] public float DebugLineWidth { get; set; } = 2f;
        [Export(PropertyHint.Range, "2,16,0.5")] public float DebugPointRadius { get; set; } = 5f;

        private readonly RandomNumberGenerator _rng = new();
        private CollisionShape2D? _triggerShape;
        private bool _hasTriggered;
        private bool _isSpawning;
        private bool _spawningStopped;
        private bool _triggerAreaAutoCreated;
        private CircleShape2D? _spawnCheckShape;
        /// <summary>本批已占用的生成锚点（智能采样避让用，StartSpawnSequence 时清空）。</summary>
        private readonly List<Vector2> _spawnedEnemyPositions = new();

        public override void _Ready()
        {
            _rng.Randomize();

            if (EnableTrigger)
            {
                EnsureTriggerArea();
                UpdateTriggerAreaShape();
            }

            if (Engine.IsEditorHint())
            {
                return;
            }

            if (EnableTrigger && TriggerArea != null)
            {
                TriggerArea.BodyEntered += OnTriggerBodyEntered;
            }

            if (SpawnOnReady)
            {
                StartSpawnSequence();
            }
        }

        public override void _ExitTree()
        {
            if (EnableTrigger && TriggerArea != null)
            {
                TriggerArea.BodyEntered -= OnTriggerBodyEntered;
            }

            base._ExitTree();
        }

        public override void _Process(double delta)
        {
            if (Engine.IsEditorHint() && EnableTrigger)
            {
                EnsureTriggerArea();
                if (ShouldAutoConfigureTriggerArea())
                {
                    UpdateTriggerAreaShape();
                }
            }

            if (ShouldDrawDebugOverlay())
            {
                QueueRedraw();
            }
        }

        public override void _Draw()
        {
            if (!ShouldDrawDebugOverlay())
            {
                return;
            }

            DrawTriggerDebugShape();
            DrawSpawnDebugShape();
            DrawExplicitSpawnPoints();
            DrawEffectOffsetDebugPoints();
        }

        public bool IsSpawning => _isSpawning;

        /// <summary>永久停止本实例后续生成；所有等待出场/间隔中的任务在下一检查点退出。</summary>
        public void StopSpawning() => _spawningStopped = true;

        public void StartSpawnSequence() => _ = TryStartSpawnSequenceAsync(false);

        /// <summary>由波次管理器调用：允许跨波复用 TriggerOnce 生成器，返回真实生成结果。</summary>
        public System.Threading.Tasks.Task<bool> SpawnForWaveAsync() => TryStartSpawnSequenceAsync(true);

        private System.Threading.Tasks.Task<bool> TryStartSpawnSequenceAsync(bool restartForWave)
        {
            if (!CanContinueSpawning() || _isSpawning || (!restartForWave && TriggerOnce && _hasTriggered))
                return System.Threading.Tasks.Task.FromResult(false);

            if (LogSpawnEffectPositions)
            {
                GD.Print($"[{Name}] StartSpawnSequence path={GetPath()}, count={SpawnCount}, interval={SpawnInterval}, enemyDelay={EnemyAppearDelay}, gateMode={EnemyAppearGateMode}, gateFrame={BackEffectAppearFrame}, gateTimeout={BackEffectGateTimeout}, backOffset={SpawnBackEffectOffset}, frontOffset={SpawnFrontEffectOffset}");
            }

            return SpawnSequenceAsync();
        }

        public void ResetTrigger()
        {
            _hasTriggered = false;
        }

        private bool CanContinueSpawning() => !_spawningStopped && GodotObject.IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion();

        private async System.Threading.Tasks.Task<bool> SpawnSequenceAsync()
        {
            _isSpawning = true;
            _hasTriggered = true;
            _spawnedEnemyPositions.Clear(); // 新一批：重置已占用锚点避让记录
            try
            {
                EmitSignal(SignalName.SpawnStarted);
                List<SpawnEntry> spawnQueue = BuildSpawnQueueEntries();
                if (spawnQueue.Count == 0)
                {
                    GD.PushWarning($"{Name}: 未设置可生成的敌人场景，无法开始生成。");
                    return false;
                }
                await LoadSpawnEffectScenesAsync();
                if (!CanContinueSpawning()) return false;

                int spawnTotal = spawnQueue.Count;

                if (SimultaneousSpawn)
                {
                    var tasks = new System.Threading.Tasks.Task<bool>[spawnTotal];
                    for (int i = 0; i < spawnTotal; i++)
                        tasks[i] = SpawnSingleEnemyAsync(spawnQueue[i], i, spawnTotal);
                    bool[] results = await System.Threading.Tasks.Task.WhenAll(tasks);
                    return !System.Array.Exists(results, success => !success);
                }
                for (int i = 0; i < spawnTotal; i++)
                {
                    if (!CanContinueSpawning() || !await SpawnSingleEnemyAsync(spawnQueue[i], i, spawnTotal))
                        return false;
                    if (i < spawnTotal - 1 && SpawnInterval > 0f)
                    {
                        var intervalTimer = GetTree().CreateTimer(SpawnInterval);
                        await intervalTimer.ToSignal(intervalTimer, SceneTreeTimer.SignalName.Timeout);
                    }
                }
                return true;
            }
            catch (Exception exception)
            {
                if (CanContinueSpawning()) GD.PushWarning($"{Name}: 敌人生成失败：{exception.Message}");
                return false;
            }
            finally
            {
                _isSpawning = false;
                ReleaseSpawnEffectScenes();
                if (CanContinueSpawning()) EmitSignal(SignalName.SpawnCompleted);
            }
        }

        private async System.Threading.Tasks.Task LoadSpawnEffectScenesAsync()
        {
            bool needBack  = SpawnBackEffectScene == null;
            bool needFront = SpawnFrontEffectScene == null;

            if (!needBack && !needFront)
                return;

            if (needBack)
                ResourceLoader.LoadThreadedRequest(DefaultBackEffectPath);
            if (needFront)
                ResourceLoader.LoadThreadedRequest(DefaultFrontEffectPath);

            if (needBack)
            {
                while (CanContinueSpawning() && ResourceLoader.LoadThreadedGetStatus(DefaultBackEffectPath) == ResourceLoader.ThreadLoadStatus.InProgress)
                    await GetTree().ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!CanContinueSpawning()) return;
                _runtimeBackEffectScene = ResourceLoader.LoadThreadedGet(DefaultBackEffectPath) as PackedScene;
            }

            if (needFront)
            {
                while (CanContinueSpawning() && ResourceLoader.LoadThreadedGetStatus(DefaultFrontEffectPath) == ResourceLoader.ThreadLoadStatus.InProgress)
                    await GetTree().ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!CanContinueSpawning()) return;
                _runtimeFrontEffectScene = ResourceLoader.LoadThreadedGet(DefaultFrontEffectPath) as PackedScene;
            }
        }

        private void ReleaseSpawnEffectScenes()
        {
            _runtimeBackEffectScene  = null;
            _runtimeFrontEffectScene = null;
        }

        private async System.Threading.Tasks.Task<bool> SpawnSingleEnemyAsync(SpawnEntry entry, int index, int spawnTotal)
        {
            if (!CanContinueSpawning()) return false;
            Vector2 spawnAnchorPosition = ResolveSpawnPosition(index, spawnTotal);
            Vector2 enemySpawnPosition = spawnAnchorPosition + EnemySpawnOffset;
            SpawnEffectRefs effectRefs = PlaySpawnEffects(spawnAnchorPosition);

            await GetTree().ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!CanContinueSpawning()) return false;

            ulong waitStart = Time.GetTicksMsec();
            await WaitForEnemyAppearGateAsync(effectRefs.BackEffectInstance);
            if (!CanContinueSpawning()) return false;
            ulong waitedMs = Time.GetTicksMsec() - waitStart;

            if (LogSpawnEffectPositions)
            {
                GD.Print($"[{Name}] Spawn index={index + 1}/{spawnTotal}, gateMode={EnemyAppearGateMode}, actualWait={waitedMs}ms");
            }

            var enemy = SpawnEnemy(entry.Scene, enemySpawnPosition, index, entry.Overrides);
            if (enemy != null)
            {
                if (LogSpawnEffectPositions)
                {
                    GD.Print($"[{Name}] Enemy spawned index={index + 1}/{spawnTotal}, anchor={spawnAnchorPosition}, enemyPos={enemySpawnPosition}, enemyOffset={EnemySpawnOffset}, root={DescribeCanvasItem(enemy as CanvasItem)}");
                }

                if (AutoLowerFrontEffectAfterEnemySpawn)
                {
                    LowerFrontEffectAfterEnemySpawn(effectRefs.FrontEffect, enemy);
                }

                EmitSignal(SignalName.EnemySpawned, enemy, index);
            }
            return enemy != null;
        }

        public Node? SpawnEnemy(PackedScene enemyScene, Vector2 spawnPosition, int spawnIndex)
            => SpawnEnemy(enemyScene, spawnPosition, spawnIndex, null);

        /// <summary>生成敌人；overrides 在 AddChild（_Ready）之前应用，保证依赖 _Ready 换算的值
        /// （如 MaxHealth→CurrentHealth、缓存的速度等）使用覆盖后的数据。</summary>
        public Node? SpawnEnemy(PackedScene enemyScene, Vector2 spawnPosition, int spawnIndex,
            IReadOnlyList<EnemyPropertyOverride>? overrides)
        {
            if (enemyScene == null)
            {
                GD.PushWarning($"{Name}: EnemyScene 未设置，无法生成敌人。");
                return null;
            }

            var instance = enemyScene.Instantiate();
            if (instance == null)
            {
                GD.PushWarning($"{Name}: 敌人场景实例化失败。scene={enemyScene.ResourcePath}");
                return null;
            }

            ApplyPropertyOverrides(instance, overrides);

            var parent = ResolveSpawnParent();
            parent.AddChild(instance);

            if (instance is Node2D node2D)
            {
                node2D.GlobalPosition = spawnPosition;
                // 保留 enemy 自身场景里的 ZIndex / ZAsRelative / YSort 设置，不在生成器里接管。
                // int baseZ = node2D.ZIndex;
                // ApplyNodeZIndex(node2D, spawnPosition, baseZ, EnemyZOffset);
                node2D.Visible = true;

                // Some enemy sub-controllers may toggle visibility/modulate in their own _Ready,
                // so we only re-apply visibility here and do not override z ordering.
                StabilizeSpawnedEnemyVisualAsync(node2D);
            }

            EnsureSpawnedEnemyVisible(instance);

            if (instance is GameActor actor && AlignEnemyFacingToManager)
            {
                actor.FlipFacing(FaceRightOnSpawn);
            }

            if (instance is Node node)
            {
                node.Name = $"{node.Name}_{spawnIndex + 1}";
            }

            Kuros.Core.Events.CombatFeedbackEvents.ReportSpawn(instance);
            return instance;
        }

        /// <summary>入树前应用根/子节点属性覆盖；路径或属性不存在时告警跳过，不中断生成。</summary>
        private void ApplyPropertyOverrides(Node instance, IReadOnlyList<EnemyPropertyOverride>? overrides)
        {
            if (overrides == null || overrides.Count == 0) return;

            foreach (var entry in overrides)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.Property)) continue;

                Node? target = entry.TargetPath.IsEmpty
                    ? instance
                    : instance.GetNodeOrNull(entry.TargetPath);
                if (target == null)
                {
                    GD.PushWarning($"{Name}: 变体覆盖失败，路径不存在 \"{entry.TargetPath}\"（{entry.Property}）");
                    continue;
                }

                // "metadata/键名"：写节点元数据（如 attack_weight），走 SetMeta 而不是属性系统。
                const string metaPrefix = "metadata/";
                if (entry.Property.StartsWith(metaPrefix, StringComparison.Ordinal))
                {
                    string metaKey = entry.Property[metaPrefix.Length..];
                    if (metaKey.Length == 0) continue;
                    try
                    {
                        target.SetMeta(metaKey, entry.ResolveValue());
                    }
                    catch (Exception ex)
                    {
                        GD.PushWarning($"{Name}: 变体元数据覆盖失败，相对路径 \"{entry.TargetPath}\":{entry.Property} - {ex.Message}");
                    }
                    continue;
                }

                if (!HasProperty(target, entry.Property))
                {
                    GD.PushWarning($"{Name}: 变体覆盖失败，相对路径 \"{entry.TargetPath}\" 无属性 \"{entry.Property}\"");
                    continue;
                }

                try
                {
                    target.Set(entry.Property, entry.ResolveValue());
                }
                catch (Exception ex)
                {
                    GD.PushWarning($"{Name}: 变体覆盖失败，相对路径 \"{entry.TargetPath}\":{entry.Property} - {ex.Message}");
                }
            }
        }

        private static bool HasProperty(GodotObject target, string property)
        {
            foreach (var info in target.GetPropertyList())
                if (info.TryGetValue("name", out Variant name) && name.AsString() == property)
                    return true;
            return false;
        }

        /// <summary>生成队列：变体非空时按变体规则排队；否则走旧的 EnemyScene/EnemyScenes 路径，
        /// 行为与改动前完全一致（Overrides=null）。</summary>
        private List<SpawnEntry> BuildSpawnQueueEntries()
        {
            if (EnemyVariants != null && EnemyVariants.Count > 0)
            {
                if (EnemyScene != null || (EnemyScenes != null && EnemyScenes.Count > 0))
                    GD.PushWarning($"{Name}: 同时配置了 EnemyVariants 与 EnemyScene(s)，将优先使用 Variants。");
                return BuildVariantQueue();
            }

            List<PackedScene> legacyQueue = BuildSpawnQueue();
            var entries = new List<SpawnEntry>(legacyQueue.Count);
            foreach (PackedScene scene in legacyQueue)
                entries.Add(new SpawnEntry { Scene = scene });
            return entries;
        }

        /// <summary>变体队列：选择模式/每种生成数的语义与旧 BuildSpawnQueue 保持一致。</summary>
        private List<SpawnEntry> BuildVariantQueue()
        {
            var variants = new List<EnemySpawnVariant>();
            foreach (var variant in EnemyVariants)
                if (variant?.Scene != null)
                    variants.Add(variant);

            var queue = new List<SpawnEntry>();
            if (variants.Count == 0) return queue;

            int clampedSpawnCount = Mathf.Max(1, SpawnCount);

            if (SpawnCountPerEnemyType && variants.Count > 1)
            {
                foreach (EnemySpawnVariant variant in variants)
                    for (int i = 0; i < clampedSpawnCount; i++)
                        queue.Add(MakeSpawnEntry(variant));

                if (MultiEnemySelectionMode == EnemySelectionMode.Random)
                    ShuffleEntryQueue(queue);
                return queue;
            }

            for (int i = 0; i < clampedSpawnCount; i++)
            {
                EnemySpawnVariant variant = MultiEnemySelectionMode == EnemySelectionMode.Random && variants.Count > 1
                    ? variants[_rng.RandiRange(0, variants.Count - 1)]
                    : variants[i % variants.Count];
                queue.Add(MakeSpawnEntry(variant));
            }

            return queue;
        }

        private static SpawnEntry MakeSpawnEntry(EnemySpawnVariant variant)
        {
            EnemyPropertyOverride[]? overrides = null;
            if (variant.Overrides is { Count: > 0 })
            {
                overrides = new EnemyPropertyOverride[variant.Overrides.Count];
                for (int i = 0; i < overrides.Length; i++)
                    overrides[i] = variant.Overrides[i];
            }

            return new SpawnEntry { Scene = variant.Scene!, Overrides = overrides };
        }

        private void ShuffleEntryQueue(List<SpawnEntry> queue)
        {
            for (int i = queue.Count - 1; i > 0; i--)
            {
                int swapIndex = _rng.RandiRange(0, i);
                (queue[i], queue[swapIndex]) = (queue[swapIndex], queue[i]);
            }
        }

        private List<PackedScene> BuildSpawnQueue()
        {
            List<PackedScene> configuredScenes = GetConfiguredEnemyScenes();
            List<PackedScene> queue = new();

            if (configuredScenes.Count == 0)
            {
                return queue;
            }

            int clampedSpawnCount = Mathf.Max(1, SpawnCount);

            if (SpawnCountPerEnemyType && configuredScenes.Count > 1)
            {
                foreach (PackedScene scene in configuredScenes)
                {
                    for (int i = 0; i < clampedSpawnCount; i++)
                    {
                        queue.Add(scene);
                    }
                }

                if (MultiEnemySelectionMode == EnemySelectionMode.Random)
                {
                    ShuffleSpawnQueue(queue);
                }

                return queue;
            }

            for (int i = 0; i < clampedSpawnCount; i++)
            {
                if (MultiEnemySelectionMode == EnemySelectionMode.Random && configuredScenes.Count > 1)
                {
                    int randomIndex = _rng.RandiRange(0, configuredScenes.Count - 1);
                    queue.Add(configuredScenes[randomIndex]);
                }
                else
                {
                    queue.Add(configuredScenes[i % configuredScenes.Count]);
                }
            }

            return queue;
        }

        public List<PackedScene> GetConfiguredEnemyScenes()
        {
            List<PackedScene> scenes = new();

            // 与实际生成队列使用同一优先级，供挑战的波次有效性检查读取。
            if (EnemyVariants is { Count: > 0 })
            {
                foreach (var variant in EnemyVariants)
                    if (variant?.Scene != null)
                        scenes.Add(variant.Scene);
                return scenes;
            }

            foreach (PackedScene scene in EnemyScenes)
            {
                if (scene != null)
                {
                    scenes.Add(scene);
                }
            }

            if (scenes.Count == 0 && EnemyScene != null)
            {
                scenes.Add(EnemyScene);
            }

            return scenes;
        }

        private void ShuffleSpawnQueue(List<PackedScene> queue)
        {
            for (int i = queue.Count - 1; i > 0; i--)
            {
                int swapIndex = _rng.RandiRange(0, i);
                (queue[i], queue[swapIndex]) = (queue[swapIndex], queue[i]);
            }
        }

        private async void StabilizeSpawnedEnemyVisualAsync(Node2D enemyNode2D)
        {
            if (!GodotObject.IsInstanceValid(enemyNode2D))
            {
                return;
            }

            for (int i = 0; i < 3; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

                if (!GodotObject.IsInstanceValid(enemyNode2D))
                {
                    return;
                }

                // 保留 enemy 自身场景里的排序设置，不再在这里刷新 ZIndex。
                EnsureSpawnedEnemyVisible(enemyNode2D);
            }

            if (LogSpawnEffectPositions)
            {
                GD.Print($"[{Name}] Enemy visual stabilization complete: {DescribeCanvasItem(enemyNode2D)}");
            }
        }

        private void EnsureSpawnedEnemyVisible(Node enemyRoot)
        {
            // Ensure common render nodes are visible and opaque after instantiation.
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

            if (LogSpawnEffectPositions)
            {
                string spineInfo = DescribeCanvasItem(spineNode as CanvasItem);
                string spriteInfo = DescribeCanvasItem(spriteNode as CanvasItem);
                GD.Print($"[{Name}] Enemy visual restore: root={DescribeCanvasItem(enemyRoot as CanvasItem)}, spine={spineInfo}, sprite={spriteInfo}");
            }
        }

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

        private static string DescribeCanvasItem(CanvasItem? item)
        {
            if (item == null || !GodotObject.IsInstanceValid(item))
            {
                return "null";
            }

            return $"{item.Name}(visible={item.Visible}, modA={item.Modulate.A:0.##}, selfA={item.SelfModulate.A:0.##}, z={item.ZIndex})";
        }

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

        private Vector2 ResolveSpawnPosition(int index, int spawnTotal)
        {
            if (UseExplicitSpawnOffsets && index < SpawnOffsets.Count)
            {
                return GlobalPosition + SpawnOffsets[index];
            }

            if (UseExplicitSpawnOffsets && SpawnOffsets.Count > 0)
            {
                return GlobalPosition + SpawnOffsets[index % SpawnOffsets.Count];
            }

            if (EnableSmartSpawnPlacement && !Engine.IsEditorHint() && IsInsideTree())
            {
                return FindClearSpawnPosition(index, spawnTotal);
            }

            float x = _rng.RandfRange(-SpawnAreaExtents.X, SpawnAreaExtents.X);
            float y = _rng.RandfRange(-SpawnAreaExtents.Y, SpawnAreaExtents.Y);
            return GlobalPosition + new Vector2(x, y);
        }

        /// <summary>
        /// 分层采样：按本批敌人总数把生成区域切成近似均匀的网格（行列比例贴近区域宽高比），
        /// 第 index 个敌人在第 index 个格子内采样——覆盖整片区域，避免独立随机采样的聚簇（敌人全挤在一侧）。
        /// 格子内失败（障碍/间距冲突）后以格子为中心向全区域线性扩展搜索，仍失败回退第一次候选点。
        /// </summary>
        private Vector2 FindClearSpawnPosition(int index, int spawnTotal)
        {
            var spaceState = GetWorld2D().DirectSpaceState;
            int total = Mathf.Max(1, spawnTotal);

            // 网格布局：rows×cols ≥ total，行列比例贴近区域宽高比；末行过空时压缩行数（10 敌人 3×4 → 4/4/2 比 4/4/1/1 均匀）
            float aspect = SpawnAreaExtents.Y / Mathf.Max(1f, SpawnAreaExtents.X);
            int rows = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(total * aspect)));
            int cols = Mathf.Max(1, Mathf.CeilToInt(total / (float)rows));
            if ((rows - 1) * cols >= total)
            {
                rows = Mathf.Max(1, rows - 1);
                cols = Mathf.Max(1, Mathf.CeilToInt(total / (float)rows));
            }

            float cellW = SpawnAreaExtents.X * 2f / cols;
            float cellH = SpawnAreaExtents.Y * 2f / rows;
            int cellX = index % cols;
            int cellY = Mathf.Min(rows - 1, index / cols);
            Vector2 cellCenter = GlobalPosition + new Vector2(
                -SpawnAreaExtents.X + cellW * (cellX + 0.5f),
                -SpawnAreaExtents.Y + cellH * (cellY + 0.5f));
            Vector2 cellHalf = new(cellW * 0.5f, cellH * 0.5f);
            Vector2 areaMin = GlobalPosition - SpawnAreaExtents;
            Vector2 areaMax = GlobalPosition + SpawnAreaExtents;
            Vector2 fallback = GlobalPosition;

            // 阶段 1：格子内均匀随机（主路径——正常情况下敌人覆盖整片区域）
            for (int attempt = 0; attempt < MaxSpawnAttempts; attempt++)
            {
                Vector2 candidate = cellCenter + new Vector2(
                    _rng.RandfRange(-cellHalf.X, cellHalf.X),
                    _rng.RandfRange(-cellHalf.Y, cellHalf.Y));

                if (attempt == 0)
                {
                    fallback = candidate;
                }

                if (IsPositionClear(spaceState, candidate) && IsClearOfSpawnedEnemies(candidate))
                {
                    if (LogSpawnEffectPositions && attempt > 0)
                    {
                        GD.Print($"[{Name}] 智能落点：格子({cellX},{cellY}) 第 {attempt + 1} 次尝试找到空闲位置 {candidate}");
                    }
                    _spawnedEnemyPositions.Add(candidate);
                    return candidate;
                }
            }

            // 阶段 2：格子矩形向全区域线性扩展（格子内被占满时就近寻找，保持整体分散；clamp 防止超出区域）
            for (int attempt = 0; attempt < MaxSpawnAttempts; attempt++)
            {
                float t = (attempt + 1f) / (MaxSpawnAttempts + 1f);
                Vector2 half = new(
                    Mathf.Lerp(cellHalf.X, SpawnAreaExtents.X, t),
                    Mathf.Lerp(cellHalf.Y, SpawnAreaExtents.Y, t));
                Vector2 candidate = cellCenter + new Vector2(
                    _rng.RandfRange(-half.X, half.X),
                    _rng.RandfRange(-half.Y, half.Y));
                candidate = new Vector2(
                    Mathf.Clamp(candidate.X, areaMin.X, areaMax.X),
                    Mathf.Clamp(candidate.Y, areaMin.Y, areaMax.Y));

                if (IsPositionClear(spaceState, candidate) && IsClearOfSpawnedEnemies(candidate))
                {
                    if (LogSpawnEffectPositions)
                    {
                        GD.Print($"[{Name}] 智能落点：格子({cellX},{cellY}) 扩展搜索第 {attempt + 1} 次命中 {candidate}");
                    }
                    _spawnedEnemyPositions.Add(candidate);
                    return candidate;
                }
            }

            if (LogSpawnEffectPositions)
            {
                GD.PushWarning($"[{Name}] 智能落点：格子({cellX},{cellY}) 扩展搜索也失败，使用第一次候选点 {fallback}");
            }
            _spawnedEnemyPositions.Add(fallback); // 占位：后续敌人至少避开此失败点
            return fallback;
        }

        /// <summary>候选点与本批已占用的生成锚点距离是否 ≥ MinEnemySpacing（防止连续生成叠在一起）。</summary>
        private bool IsClearOfSpawnedEnemies(Vector2 position)
        {
            if (MinEnemySpacing <= 0f || _spawnedEnemyPositions.Count == 0) return true;

            foreach (Vector2 occupied in _spawnedEnemyPositions)
            {
                if (position.DistanceTo(occupied) < MinEnemySpacing) return false;
            }
            return true;
        }

        private bool IsPositionClear(PhysicsDirectSpaceState2D spaceState, Vector2 position)
        {
            _spawnCheckShape ??= new CircleShape2D();
            _spawnCheckShape.Radius = SpawnCheckRadius;

            var query = new PhysicsShapeQueryParameters2D
            {
                Shape = _spawnCheckShape,
                Transform = new Transform2D(0f, position),
                CollisionMask = ObstacleCheckMask,
                CollideWithBodies = true,
                CollideWithAreas = false,
            };

            var results = spaceState.IntersectShape(query, 1);
            return results.Count == 0;
        }

        private void OnTriggerBodyEntered(Node2D body)
        {
            if (!string.IsNullOrWhiteSpace(TriggerGroupName) && !body.IsInGroup(TriggerGroupName))
            {
                return;
            }

            if (Kuros.Scenes.RoomScope2D.AcceptsEntry(TriggerArea, body))
                StartSpawnSequence();
        }

        private void EnsureTriggerArea()
        {
            if (TriggerArea == null || !GodotObject.IsInstanceValid(TriggerArea))
            {
                TriggerArea = GetNodeOrNull<Area2D>("TriggerArea");
                _triggerAreaAutoCreated = false;
            }

            if (TriggerArea == null || !GodotObject.IsInstanceValid(TriggerArea))
            {
                TriggerArea = new Area2D
                {
                    Name = "TriggerArea",
                    Monitoring = true,
                    Monitorable = false
                };
                AddChild(TriggerArea);
                _triggerAreaAutoCreated = true;
                if (Engine.IsEditorHint())
                {
                    TriggerArea.Owner = GetTree().EditedSceneRoot;
                }
            }

            bool shouldAutoConfigure = ShouldAutoConfigureTriggerArea();
            if (!shouldAutoConfigure)
            {
                TriggerArea.Monitoring = true;
                _triggerShape = TriggerArea.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
                return;
            }

            TriggerArea.Position = TriggerOffset;
            TriggerArea.CollisionLayer = TriggerCollisionLayer;
            TriggerArea.CollisionMask = TriggerCollisionMask;
            TriggerArea.Monitoring = true;

            _triggerShape = TriggerArea.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
            if (_triggerShape == null)
            {
                _triggerShape = new CollisionShape2D
                {
                    Name = "CollisionShape2D"
                };
                TriggerArea.AddChild(_triggerShape);
                if (Engine.IsEditorHint())
                {
                    _triggerShape.Owner = GetTree().EditedSceneRoot;
                }
            }
        }

        private void UpdateTriggerAreaShape()
        {
            if (!ShouldAutoConfigureTriggerArea())
            {
                return;
            }

            if (_triggerShape == null)
            {
                return;
            }

            if (_triggerShape.Shape is not RectangleShape2D rectangle)
            {
                rectangle = new RectangleShape2D();
                _triggerShape.Shape = rectangle;
            }

            rectangle.Size = new Vector2(Mathf.Max(1f, TriggerSize.X), Mathf.Max(1f, TriggerSize.Y));
            _triggerShape.Position = Vector2.Zero;
            _triggerShape.Disabled = false;
        }

        private SpawnEffectRefs PlaySpawnEffects(Vector2 spawnPosition)
        {
            SpawnEffectRefs effectRefs = new();
            Vector2 backEffectPos = spawnPosition + SpawnBackEffectOffset;
            Vector2 frontEffectPos = spawnPosition + SpawnFrontEffectOffset;

            if (LogSpawnEffectPositions)
            {
                GD.Print($"[{Name}] SpawnFX base={spawnPosition}, backOffset={SpawnBackEffectOffset}, backPos={backEffectPos}, frontOffset={SpawnFrontEffectOffset}, frontPos={frontEffectPos}");
            }

            PackedScene? backScene  = SpawnBackEffectScene  ?? _runtimeBackEffectScene;
            PackedScene? frontScene = SpawnFrontEffectScene ?? _runtimeFrontEffectScene;

            var backEffectInstance = SpawnEffect(backScene, backEffectPos);
            var frontEffectInstance = SpawnEffect(frontScene, frontEffectPos);

            effectRefs.BackEffect = backEffectInstance?.Root;
            effectRefs.BackAnimatedSprite = backEffectInstance?.AnimatedSprite;
            effectRefs.BackEffectInstance = backEffectInstance;
            effectRefs.FrontEffect = frontEffectInstance?.Root;
            return effectRefs;
        }

        private SpawnEffectInstance? SpawnEffect(PackedScene? effectScene, Vector2 spawnPosition)
        {
            if (effectScene == null)
            {
                return null;
            }

            var instance = effectScene.Instantiate();
            if (instance == null)
            {
                return null;
            }

            var effectInstance = new SpawnEffectInstance
            {
                Root = instance as Node2D
            };

            var parent = ResolveSpawnParent();
            parent.AddChild(instance);

            if (instance is Node2D node2D)
            {
                node2D.GlobalPosition = spawnPosition;
                // 保留出生特效自身场景里的排序设置，不在生成器里强制修改 Z。
                node2D.Visible = true;
            }

            AnimatedSprite2D? animatedSprite = instance as AnimatedSprite2D;
            if (animatedSprite == null)
            {
                foreach (Node child in instance.FindChildren("*", "AnimatedSprite2D", true, false))
                {
                    if (child is AnimatedSprite2D foundSprite)
                    {
                        animatedSprite = foundSprite;
                        break;
                    }
                }
            }

            if (animatedSprite != null)
            {
                var animationName = animatedSprite.Animation;
                if (!string.IsNullOrEmpty(animationName.ToString()) && animatedSprite.SpriteFrames != null)
                {
                    animatedSprite.Visible = true;
                    animatedSprite.Frame = 0;
                    animatedSprite.FrameProgress = 0f;
                    animatedSprite.SpeedScale = 1f;
                    animatedSprite.SpriteFrames.SetAnimationLoop(animationName, false);
                    animatedSprite.Play(animationName);

                    if (LogSpawnEffectPositions)
                    {
                        GD.Print($"[{Name}] Spawn FX started: scene={effectScene.ResourcePath}, anim={animationName}, pos={spawnPosition}, z={animatedSprite.ZIndex}, frames={animatedSprite.SpriteFrames.GetFrameCount(animationName)}");
                    }

                    animatedSprite.AnimationFinished += () =>
                    {
                        effectInstance.Finished = true;

                        if (GodotObject.IsInstanceValid(instance))
                        {
                            instance.QueueFree();
                        }
                    };
                    return effectInstance;
                }

                GD.PushWarning($"{Name}: Spawn FX found AnimatedSprite2D but animation is invalid. scene={effectScene.ResourcePath}, anim={animationName}");
            }
            else
            {
                GD.PushWarning($"{Name}: Spawn FX scene does not contain AnimatedSprite2D. scene={effectScene.ResourcePath}");
            }

            effectInstance.AnimatedSprite = animatedSprite;

            var timer = GetTree().CreateTimer(Mathf.Max(EnemyAppearDelay, 0.5f));
            timer.Timeout += () =>
            {
                if (GodotObject.IsInstanceValid(instance))
                {
                    instance.QueueFree();
                }
            };

            return effectInstance;
        }

        private async System.Threading.Tasks.Task WaitForEnemyAppearGateAsync(SpawnEffectInstance? backEffectInstance)
        {
            switch (EnemyAppearGateMode)
            {
                case BackEffectSpawnGateMode.BackEffectFrame:
                    if (await WaitForBackEffectFrameAsync(backEffectInstance))
                    {
                        return;
                    }
                    break;
                case BackEffectSpawnGateMode.BackEffectFinished:
                    if (await WaitForBackEffectFinishedAsync(backEffectInstance))
                    {
                        return;
                    }
                    break;
                default:
                    break;
            }

            if (CanContinueSpawning() && (EnemyAppearGateMode == BackEffectSpawnGateMode.Delay || FallbackToDelayWhenGateUnavailable))
            {
                await WaitSecondsAsync(EnemyAppearDelay);
            }
        }

        private async System.Threading.Tasks.Task<bool> WaitForBackEffectFrameAsync(SpawnEffectInstance? backEffectInstance)
        {
            AnimatedSprite2D? backAnimatedSprite = backEffectInstance?.AnimatedSprite;
            if (!GodotObject.IsInstanceValid(backAnimatedSprite) || backAnimatedSprite == null)
            {
                return false;
            }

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

            while (CanContinueSpawning() && GodotObject.IsInstanceValid(backAnimatedSprite))
            {
                if (backEffectInstance?.Finished == true)
                {
                    return true;
                }

                if (backAnimatedSprite.Frame >= targetFrame)
                {
                    return true;
                }

                if (timeout > 0 && (Time.GetTicksMsec() / 1000.0 - start) >= timeout)
                {
                    GD.PushWarning($"{Name}: WaitForBackEffectFrame timeout, frame={backAnimatedSprite.Frame}, target={targetFrame}");
                    return false;
                }

                await GetTree().ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }

            return false;
        }

        private async System.Threading.Tasks.Task<bool> WaitForBackEffectFinishedAsync(SpawnEffectInstance? backEffectInstance)
        {
            AnimatedSprite2D? backAnimatedSprite = backEffectInstance?.AnimatedSprite;
            if (!GodotObject.IsInstanceValid(backAnimatedSprite) || backAnimatedSprite == null)
            {
                return false;
            }

            if (backEffectInstance?.Finished == true || !backAnimatedSprite.IsPlaying())
            {
                return true;
            }

            double timeout = Mathf.Max(0f, BackEffectGateTimeout);
            double start = Time.GetTicksMsec() / 1000.0;

            while (CanContinueSpawning() && GodotObject.IsInstanceValid(backAnimatedSprite))
            {
                if (backEffectInstance?.Finished == true || !backAnimatedSprite.IsPlaying())
                {
                    return true;
                }

                if (timeout > 0 && (Time.GetTicksMsec() / 1000.0 - start) >= timeout)
                {
                    GD.PushWarning($"{Name}: WaitForBackEffectFinished timeout.");
                    return false;
                }

                await GetTree().ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }

            return backEffectInstance?.Finished == true;
        }

        private async System.Threading.Tasks.Task WaitSecondsAsync(float seconds)
        {
            float waitSeconds = Mathf.Max(0f, seconds);
            if (waitSeconds <= 0f)
            {
                return;
            }

            var timer = GetTree().CreateTimer(waitSeconds);
            // 等待绑定计时器本身，生成器被释放后仍能恢复任务并返回失败结果。
            await timer.ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
        }

        private async void LowerFrontEffectAfterEnemySpawn(Node2D? frontEffectNode, Node enemy)
        {
            if (frontEffectNode == null || !GodotObject.IsInstanceValid(frontEffectNode))
            {
                return;
            }

            if (enemy is not Node2D enemyNode || !GodotObject.IsInstanceValid(enemyNode))
            {
                return;
            }

            float delay = Mathf.Max(0f, FrontEffectLowerDelay);
            if (delay > 0f)
            {
                var timer = GetTree().CreateTimer(delay);
                await ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
            }

            if (!GodotObject.IsInstanceValid(frontEffectNode) || !GodotObject.IsInstanceValid(enemyNode))
            {
                return;
            }

            frontEffectNode.ZAsRelative = false;
            frontEffectNode.ZIndex = enemyNode.ZIndex + FrontEffectPostSpawnZOffset;

            if (LogSpawnEffectPositions)
            {
                GD.Print($"[{Name}] Front FX lowered after spawn: enemyZ={enemyNode.ZIndex}, frontFXZ={frontEffectNode.ZIndex}, offset={FrontEffectPostSpawnZOffset}, delay={delay:0.###}s");
            }
        }

        private sealed class SpawnEffectRefs
        {
            public Node2D? BackEffect;
            public AnimatedSprite2D? BackAnimatedSprite;
            public SpawnEffectInstance? BackEffectInstance;
            public Node2D? FrontEffect;
        }

        private sealed class SpawnEffectInstance
        {
            public Node2D? Root;
            public AnimatedSprite2D? AnimatedSprite;
            public bool Finished;
        }

        private bool ShouldDrawDebugOverlay()
        {
            if (!ShowDebugOverlay)
            {
                return false;
            }

            if (Engine.IsEditorHint())
            {
                return true;
            }

            return ShowDebugOverlayInGame;
        }

        private void DrawTriggerDebugShape()
        {
            if (!ShouldAutoConfigureTriggerArea() && TryDrawAssignedTriggerAreaShape())
            {
                return;
            }

            var triggerRect = new Rect2(TriggerOffset - TriggerSize * 0.5f, TriggerSize);
            DrawRect(triggerRect, TriggerDebugColor, filled: false, width: DebugLineWidth);
        }

        private bool TryDrawAssignedTriggerAreaShape()
        {
            if (TriggerArea == null || !GodotObject.IsInstanceValid(TriggerArea))
            {
                return false;
            }

            CollisionShape2D? shapeNode = TriggerArea.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
            if (shapeNode == null)
            {
                foreach (Node child in TriggerArea.GetChildren())
                {
                    if (child is CollisionShape2D collisionShape)
                    {
                        shapeNode = collisionShape;
                        break;
                    }
                }
            }

            if (shapeNode?.Shape is not RectangleShape2D rectangle)
            {
                return false;
            }

            Vector2 half = rectangle.Size * 0.5f;
            var worldCorners = new[]
            {
                shapeNode.GlobalTransform * new Vector2(-half.X, -half.Y),
                shapeNode.GlobalTransform * new Vector2(half.X, -half.Y),
                shapeNode.GlobalTransform * new Vector2(half.X, half.Y),
                shapeNode.GlobalTransform * new Vector2(-half.X, half.Y),
                shapeNode.GlobalTransform * new Vector2(-half.X, -half.Y)
            };

            var localPoints = new Vector2[worldCorners.Length];
            for (int i = 0; i < worldCorners.Length; i++)
            {
                localPoints[i] = ToLocal(worldCorners[i]);
            }

            DrawPolyline(localPoints, TriggerDebugColor, DebugLineWidth, antialiased: true);
            return true;
        }

        private bool ShouldAutoConfigureTriggerArea()
        {
            return _triggerAreaAutoCreated || AutoConfigureAssignedTriggerArea;
        }

        private void DrawSpawnDebugShape()
        {
            if (UseExplicitSpawnOffsets)
            {
                return;
            }

            var size = SpawnAreaExtents * 2f;
            var spawnRect = new Rect2(-SpawnAreaExtents, size);
            DrawRect(spawnRect, SpawnDebugColor, filled: false, width: DebugLineWidth);
        }

        private void DrawExplicitSpawnPoints()
        {
            if (!UseExplicitSpawnOffsets)
            {
                return;
            }

            foreach (var offset in SpawnOffsets)
            {
                DrawCircle(offset, DebugPointRadius, ExplicitPointDebugColor);
            }
        }

        private void DrawEffectOffsetDebugPoints()
        {
            if (!UseExplicitSpawnOffsets)
            {
                DrawCircle(SpawnBackEffectOffset, DebugPointRadius, BackEffectPointColor);
                DrawCircle(SpawnFrontEffectOffset, DebugPointRadius, FrontEffectPointColor);
                return;
            }

            foreach (var baseOffset in SpawnOffsets)
            {
                DrawCircle(baseOffset + SpawnBackEffectOffset, DebugPointRadius, BackEffectPointColor);
                DrawCircle(baseOffset + SpawnFrontEffectOffset, DebugPointRadius, FrontEffectPointColor);
            }
        }
    }
}
