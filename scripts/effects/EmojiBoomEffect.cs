using Godot;
using Kuros.Core;
using Kuros.Fx;

namespace Kuros.Effects
{
    /// <summary>
    /// Emoji 炸弹效果（世界空间 Node2D 效果，非 ActorEffect）。
    /// 到达落点后延迟 Duration 秒生成爆炸表现和伤害。部署或机关主动取消时禁止退树补爆。
    /// 投掷物在入树前传递实际出手者和可选的攻击上下文。
    ///
    /// 使用 Node2D 而非 ActorEffect：不参与 EffectController 的 EffectId 去重与 Actor 生命周期
    /// 绑定——多投掷各自独立爆炸。
    /// </summary>
    [GlobalClass]
    public partial class EmojiBoomEffect : Node2D, IAttackContextReceiver
    {
        [Export] public PackedScene? BoomScene { get; set; }
        [Export] public PackedScene? BoomDmgScene { get; set; }
        [Export] public Godot.Collections.Dictionary<string, Variant> BoomSceneOverrides { get; set; } = new();
        [Export] public Godot.Collections.Dictionary<string, Variant> BoomDmgOverrides { get; set; } = new();
        [Export(PropertyHint.Range, "0,600,0.1")] public float Duration { get; set; } = 5.0f;
        /// <summary>可选。覆盖引信时，让自动播放的表情在引信结束时播完。</summary>
        [Export] public AnimatedSprite2D? FuseAnimation { get; set; }

        /// <summary>投掷者（由投掷系统 IAttackerProvider 注入）。</summary>
        public GameActor? Attacker { get; set; }
        public AttackContext? AttackContext { get; set; }

        private bool _spawned;
        private bool _detonationRequested;
        private float _elapsed;
        private WorldAttackRoom? _origin;

        public override void _Ready()
        {
            // 敌人沿用出手快照。道具炸弹在落地时锁房，等待引信期间投手可以离开。
            if (AttackContext == null && Attacker is not RoomBlastSource)
                _origin = new WorldAttackRoom(this, Attacker);
        }

        internal void SetFuse(float seconds)
        {
            if (seconds == 0) { RequestDetonation(); return; }
            Duration = seconds;
            if (FuseAnimation is not { SpriteFrames: { } frames } sprite || !IsAncestorOf(sprite)
                || !frames.HasAnimation(sprite.Autoplay)) return;
            var animation = sprite.Autoplay;
            double fps = frames.GetAnimationSpeed(animation);
            if (fps <= 0) return;
            double length = 0;
            for (int i = 0; i < frames.GetFrameCount(animation); ++i)
                length += frames.GetFrameDuration(animation, i);
            if (length > 0) sprite.SpeedScale = (float)(length / fps / seconds);
        }

        /// <summary>下一次处理时提前引爆。保留取消检查，避免在入树回调中添加兄弟节点。</summary>
        public void RequestDetonation() => _detonationRequested = true;

        public override void _Process(double delta)
        {
            if (AttackContext?.IsCancelled == true || EnemyAttackLifetime.IsCancelled(this))
            {
                QueueFree();
                return;
            }
            _elapsed += (float)delta;
            if (_detonationRequested || (Duration > 0f && _elapsed >= Duration))
            {
                SpawnChildEffects();
                QueueFree();
            }
        }

        public override void _ExitTree()
        {
            // 兜底：被外部销毁但尚未生成时补生成（时长未到即被移除的场景）
            if (!_spawned && Attacker is not RoomBlastSource && AttackContext?.IsRestricted != true
                && GetParent() is { } parent && !parent.IsQueuedForDeletion() && parent.IsInsideTree())
                SpawnChildEffects();
            base._ExitTree();
        }

        private void SpawnChildEffects()
        {
            if (_spawned || EnemyAttackLifetime.IsCancelled(this)
                || AttackContext is { } context && (context.IsCancelled || !context.Contains(this))) return;
            _spawned = true;

            var world = GetParent();
            if (world == null) return;

            SpawnScene(BoomScene, world, GlobalPosition, BoomSceneOverrides);
            SpawnScene(BoomDmgScene, world, GlobalPosition, BoomDmgOverrides);
        }

        private void SpawnScene(PackedScene? scene, Node world, Vector2 pos, Godot.Collections.Dictionary<string, Variant> overrides)
        {
            if (scene == null) return;

            var node = scene.Instantiate();
            EnemyAttackLifetime.Inherit(node, this);
            if (node is Node2D node2D)
            {
                // 先应用覆盖属性（AddChild 之前），确保子场景 _Ready 时读取到正确值。
                // 若在 AddChild 之后才 Set，_Ready 已按默认值分支执行（如 SpawnDelay=0
                // 时定时器分支未挂载、ScaleSpawnWithSelf 读取到 false），覆盖全部失效
                foreach (var pair in overrides)
                {
                    if (pair.Key == null) continue;
                    try { node2D.Set(pair.Key, pair.Value); }
                    catch (System.Exception ex) { GD.PushWarning($"[EmojiBoomEffect] override '{pair.Key}' failed: {ex.Message}"); }
                }

                if (!AttackContext.TryBind(node2D, Attacker, AttackContext)) { node2D.Free(); return; }
                if (node2D is BoomDmgEffect damage) damage.OriginRoom = _origin;
                if (Attacker is RoomBlastSource)
                {
                    node2D.ZAsRelative = true;
                    node2D.ZIndex = 0;
                }

                DestructionVisuals.PlaceAndAdd(node2D, world, pos);
            }
            else
            {
                node?.QueueFree();
            }
        }
    }
}
