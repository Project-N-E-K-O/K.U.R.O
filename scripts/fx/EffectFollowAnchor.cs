using Godot;

namespace Kuros.Fx
{
    /// <summary>
    /// AttackEffectEntry.FollowTarget 的通用跟随器：作为特效子节点，每帧把特效根硬对齐到锚点 + 生成时偏移。
    /// 只改坐标（不换父级），不破坏层级/排序；锚点失效时停止跟随，特效生命周期仍由攻击绑定或特效自身管理。
    /// 仅适用于常驻视觉类特效；自行位移的特效（子弹/扫射光束）不要配置跟随。
    /// </summary>
    public partial class EffectFollowAnchor : Node
    {
        /// <summary>跟随锚点（生成管线注入：攻击者根或实际使用的 marker）。</summary>
        public Node2D? Anchor { get; set; }

        /// <summary>相对锚点的固定偏移（生成瞬间的实际相对位置，避免首帧跳变）。</summary>
        public Vector2 Offset { get; set; }

        private Node2D? _effectRoot;

        public override void _Ready()
        {
            _effectRoot = GetParent() as Node2D;
        }

        public override void _Process(double delta)
        {
            if (_effectRoot == null || !IsInstanceValid(_effectRoot)
                || Anchor == null || !IsInstanceValid(Anchor))
            {
                SetProcess(false);
                return;
            }

            _effectRoot.GlobalPosition = Anchor.GlobalPosition + Offset;
        }
    }
}
