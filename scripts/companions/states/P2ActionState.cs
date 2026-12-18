using Godot;

namespace Kuros.Companions.States
{
    /// <summary>一次性机关操作、开箱或技能表现，播放完成后回到 Idle。</summary>
    public partial class P2ActionState : P2State
    {
        [Export] public string ActionAnimation { get; set; } = "action";
        /// <summary>无法读取动画进度时的备用时长。</summary>
        [Export(PropertyHint.Range, "0.1,5,0.1")] public float ActionDuration { get; set; } = 1.0f;

        private float _elapsed;
        internal float Elapsed => _elapsed;

        public override void Enter() => PlayOnce();

        internal void PlayOnce()
        {
            _elapsed = 0f;
            PlayAnimation(ActionAnimation, loop: false);
        }

        public override void PhysicsUpdate(double delta)
        {
            _elapsed += (float)delta;
            if (P2.ActionFinished() ?? _elapsed >= ActionDuration)
                ChangeState("Idle");
        }
    }
}
