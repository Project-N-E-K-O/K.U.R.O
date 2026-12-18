using Godot;

namespace Kuros.Companions.States
{
    /// <summary>P2 受击状态：播 hit 动画 + 短暂硬直（停止移动），到时回 Idle。
    /// 受击免疫窗口在 P2CompanionController.TakeDamage 中处理。</summary>
    public partial class P2HitState : P2State
    {
        /// <summary>无法读取 Spine 进度时的普通受击时长。</summary>
        [Export(PropertyHint.Range, "0.1,2,0.01")] public float HitDuration { get; set; } = 0.43f;
        [Export] public string FlightCarryHitAnimation { get; set; } = "hit";
        /// <summary>无法读取 Spine 进度时的脱手时长。</summary>
        [Export(PropertyHint.Range, "0.1,2,0.01")] public float FlightCarryHitDuration { get; set; } = 0.73f;

        private float _elapsed;
        private float _fallbackDuration;
        private string _animation = "hit";

        public override void Enter()
        {
            _elapsed = 0f;
            P2.StopMoving(); // 硬直期间停止移动
            // 进入时确定动画，避免会话中断时切换到普通受击的计时。
            bool release = P2.Flight is { Dropped: true } && !string.IsNullOrWhiteSpace(FlightCarryHitAnimation);
            _animation = release ? FlightCarryHitAnimation : "hit";
            _fallbackDuration = _animation == "hit" ? HitDuration : FlightCarryHitDuration;
            PlayAnimation(_animation, loop: false);
        }

        public override void PhysicsUpdate(double delta)
        {
            _elapsed += (float)delta;
            if (P2.ActionFinished(_animation) ?? _elapsed >= _fallbackDuration)
                ChangeState("Idle");
        }
    }
}
