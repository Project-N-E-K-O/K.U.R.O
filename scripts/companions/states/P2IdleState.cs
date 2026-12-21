using Godot;

namespace Kuros.Companions.States
{
    /// <summary>P2 站立状态：播 walk 循环（无 idle 动画，用户确认用 walk 代替）。</summary>
    public partial class P2IdleState : P2State
    {
        [Godot.Export(Godot.PropertyHint.Range, "0,1,0.01")]
        public float DropRecoveryMix { get; set; } = 0.3f;

        public override void Enter()
        {
            // 脱手动画停在高处，在恢复跟随时逐步消除骨骼的高度偏移。
            if (P2.Flight is { Dropped: true })
                P2.PlaySpineAnimation("walk", loop: true, mixDuration: DropRecoveryMix);
            else
                PlayAnimation("walk", loop: true);
        }
    }
}
