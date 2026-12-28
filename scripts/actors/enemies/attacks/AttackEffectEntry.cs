using Godot;
using Kuros.Core.Effects;

namespace Kuros.Actors.Enemies.Attacks
{
    /// <summary>仅由随招式播放的预警、连发器接收。倍率在入树前写入，不传给已离手的弹体。</summary>
    public interface IAttackActionRateReceiver
    {
        float ActionRate { set; }
    }

    /// <summary>攻击特效的跟随目标（生成管线统一接线，无需特效自带跟随脚本）。</summary>
    public enum EffectFollowTarget
    {
        /// <summary>不额外跟随（默认）：生成时摆好位置；已实现 IFollowAnchor 的特效保持原有注入行为。</summary>
        None = 0,
        /// <summary>每帧跟随攻击者根节点（敌人/玩家）。</summary>
        Attacker = 1,
        /// <summary>每帧跟随实际使用的生成锚点（marker 常挂在骨骼/跟随容器上）；解析失败回退攻击者根。</summary>
        SpawnMarker = 2,
    }

    /// <summary>攻击专用特效条目：通用生成参数继承自 EffectSpawnConfig。</summary>
    [GlobalClass]
    public partial class AttackEffectEntry : EffectSpawnConfig
    {
        /// <summary>场上唯一性组；非空时阻止同组特效重复生成。</summary>
        [Export] public string UniqueGroup { get; set; } = string.Empty;

        /// <summary>跟随目标：None 保持现状；Attacker/SpawnMarker 由生成管线统一挂跟随。
        /// 特效已实现 IFollowAnchor 时优先用它自己的实现（只切换注入的锚点），否则自动挂通用跟随器。
        /// 只适合常驻视觉类特效；会自行位移的特效（子弹/扫射光束）不要配置跟随。</summary>
        [Export] public EffectFollowTarget FollowTarget { get; set; } = EffectFollowTarget.None;
        /// <summary>攻击生成时机；Inherit 回退 OnActive，保留已有序列化值。</summary>
        [Export] public EffectSpawnTiming SpawnTiming = EffectSpawnTiming.Inherit;
        /// <summary>开启后在玩家父节点生成世界特效，使其与玩家成为兄弟节点。未找到玩家时使用原父级选择。</summary>
        [Export] public bool SpawnToWorld { get; set; } = false;
        /// <summary>攻击选择时检查的阻塞特效组；空表示不限制。</summary>
        [Export] public string BlockedByFxGroup { get; set; } = string.Empty;
        /// <summary>绑定攻击阶段结束时销毁；None 表示特效自行管理。</summary>
        [Export] public EffectLifecycleBinding LifecycleBinding { get; set; } = EffectLifecycleBinding.None;

        public EffectSpawnTiming ResolveTiming(EffectSpawnTiming fallback)
            => SpawnTiming == EffectSpawnTiming.Inherit ? fallback : SpawnTiming;

        public string ResolveBlockedGroup(string fallback)
            => string.IsNullOrEmpty(BlockedByFxGroup) ? fallback : BlockedByFxGroup;
    }
}
