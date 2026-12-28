using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;

namespace Kuros.Actors.Heroes.States
{
    /// <summary>只有已确定目标的拾取请求才能入场。中断丢弃请求，正常结束时复核并提交一次。</summary>
    public partial class PlayerPickUpState : PlayerState
    {
        [Export] public string SpinePickAnimation = string.Empty;
        [Export] public string PickAnimation = "animations/pickup";
        [Export(PropertyHint.Range, "0.01,5,0.01")] public float PickUpAnimationSpeed = 1f;
        [Export(PropertyHint.Range, "0.01,10,0.01")] public float PickUpAnimationTotalTime = 0.3f;

        private PlayerItemInteractionComponent? _interaction;
        private PlayerItemInteractionComponent.PickupTarget? _target;
        private float _remaining;
        private float _originalSpeedScale;

        internal bool TryBegin(PlayerItemInteractionComponent interaction, GameActor actor,
            PlayerItemInteractionComponent.PickupTarget target)
        {
            if (actor != Actor || actor.StateMachine != Machine || Machine.CurrentState == this
                || interaction.PickupState != this || !WorldInteractionFocus.Valid(target.Node)) return false;

            _interaction = interaction;
            _target = target;
            target.Node.TreeExiting += ClearRequest;
            if (Machine.ChangeState(Name) && Machine.CurrentState == this) return true;
            ClearRequest();
            return false;
        }

        public override bool CanEnterFrom(string? currentStateName) =>
            Machine.CurrentState != this && _target.HasValue && WorldInteractionFocus.Valid(_interaction);

        public override void Enter()
        {
            _remaining = 0f;
            Actor.Velocity = Vector2.Zero;
            float speed = Mathf.Max(PickUpAnimationSpeed, .01f);
            if (Player is MainCharacter main)
            {
                // 留空时仍经过 PickUp，在下一物理帧提交，保留未来的动作播放入口。
                if (string.IsNullOrWhiteSpace(SpinePickAnimation)) return;
                main.PlaySpineAnimation(SpinePickAnimation, loop: false, timeScale: speed);
                _remaining = PickUpAnimationTotalTime / speed;
            }
            else if (Actor.AnimPlayer is { } animator)
            {
                _originalSpeedScale = animator.SpeedScale;
                if (!animator.HasAnimation(PickAnimation)) return;
                animator.SpeedScale = speed;
                animator.Play(PickAnimation);
                _remaining = (float)animator.CurrentAnimationLength / speed;
            }
        }

        public override void PhysicsUpdate(double delta)
        {
            if (Machine.CurrentState != this) return;
            _remaining -= (float)delta;
            if (_remaining > 0 && (Player is MainCharacter || Actor.AnimPlayer?.IsPlaying() == true)) return;

            if (_target is { } target && WorldInteractionFocus.Valid(_interaction))
            {
                var interaction = _interaction!;
                ClearRequest();
                interaction.CompletePickup(this, target);
            }
            // 入槽通知可能同步切换状态。
            if (Machine.CurrentState == this) ChangeState("Idle");
        }

        public override void Exit()
        {
            if (Player is not MainCharacter && Actor.AnimPlayer != null)
                Actor.AnimPlayer.SpeedScale = _originalSpeedScale;
            ClearRequest();
        }

        public override void _ExitTree() => ClearRequest();

        private void ClearRequest()
        {
            if (_target is { } target && IsInstanceValid(target.Node))
                target.Node.TreeExiting -= ClearRequest;
            _target = null;
            _interaction = null;
        }
    }
}
