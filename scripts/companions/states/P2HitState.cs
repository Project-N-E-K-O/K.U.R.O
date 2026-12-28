using Godot;

namespace Kuros.Companions.States
{
    /// <summary>普通受击与飞行脱手共用一次性动画，只有普通受击会打断任务。</summary>
    public partial class P2HitState : P2State
    {
        /// <summary>普通 hit 最大后仰的时间点。击退未结束时在此停帧，结束后续播回正段。</summary>
        [Export(PropertyHint.Range, "0,2,0.001,or_greater")] public float HitImpactDuration { get; set; } = 5f / 30f;
        /// <summary>无法读取 Spine 进度时的普通受击时长。</summary>
        [Export(PropertyHint.Range, "0.1,2,0.01")] public float HitDuration { get; set; } = 0.43f;
        [Export] public string FlightCarryHitAnimation { get; set; } = "hit";
        /// <summary>无法读取 Spine 进度时的脱手时长。</summary>
        [Export(PropertyHint.Range, "0.1,2,0.01")] public float FlightCarryHitDuration { get; set; } = 0.73f;

        private float _elapsed;
        private float _fallbackDuration;
        private float? _heldTimeScale;
        private string _animation = "hit";
        internal bool IsFlightRelease { get; private set; }

        public override void Enter()
        {
            _elapsed = 0f;
            // 进入时固定原因。即使提前结束飞行，也不能把脱手变成普通受击。
            IsFlightRelease = P2.Flight is { Dropped: true };
            if (IsFlightRelease) P2.StopMoving();
            _animation = IsFlightRelease && !string.IsNullOrWhiteSpace(FlightCarryHitAnimation)
                ? FlightCarryHitAnimation : "hit";
            _fallbackDuration = _animation == "hit" ? HitDuration : FlightCarryHitDuration;
            PlayAnimation(_animation, loop: false);
        }

        public override void PhysicsUpdate(double delta)
        {
            _elapsed += (float)delta;
            if (!IsFlightRelease && P2.CombatReaction?.IsKnockedBack == true)
            {
                // Spine 按实际轨道进度停帧，备用计时器也保留完整的回正时间。
                float impact = Mathf.Max(0f, HitImpactDuration);
                _elapsed = Mathf.Min(_elapsed, impact);
                if (!_heldTimeScale.HasValue && P2.AnimationEntry(_animation) is { } entry
                    && entry.HasMethod("get_track_time") && entry.Call("get_track_time").AsSingle() >= impact
                    && entry.HasMethod("set_time_scale"))
                {
                    _heldTimeScale = entry.HasMethod("get_time_scale") ? entry.Call("get_time_scale").AsSingle() : 1f;
                    if (entry.HasMethod("set_track_time")) entry.Call("set_track_time", impact);
                    entry.Call("set_time_scale", 0f);
                }
                return;
            }

            ResumeHit();
            if (!(P2.ActionFinished(_animation) ?? _elapsed >= _fallbackDuration)) return;
            if (IsFlightRelease) ChangeState("Idle");
            else P2.FinishOrdinaryHit();
        }

        // 复活、眩晕、脱手重入和卸载都可能在停帧期间发生。
        public override void Exit() => ResumeHit();
        public override void _ExitTree() => ResumeHit();

        private void ResumeHit()
        {
            if (_heldTimeScale is not { } speed) return;
            _heldTimeScale = null;
            if (IsInstanceValid(Owner) && P2.AnimationEntry(_animation) is { } entry && entry.HasMethod("set_time_scale"))
                entry.Call("set_time_scale", speed);
        }
    }
}
