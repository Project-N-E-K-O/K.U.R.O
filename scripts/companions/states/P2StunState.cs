using Godot;
using Kuros.Effects;

namespace Kuros.Companions.States
{
    /// <summary>眩晕时循环播放 stun 并启用可选特效。</summary>
    public partial class P2StunState : P2State
    {
        [Export] public StunVisualEffect? StunEffect { get; set; }
        private readonly StunVisualPlayback _visual = new();

        public override void Enter()
        {
            PlayAnimation("stun", loop: true);
            _visual.Start(P2, StunEffect);
        }

        public override void Exit()
        {
            _visual.Stop();
        }
    }
}
