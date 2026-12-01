using Godot;

namespace Kuros.Fx
{
	/// <summary>
	/// 光束末端溅射（粒子节点，挂在束场景内、随束复制——扇束 N 条束 = N 个溅射）：
	/// 每帧把自己定位到父束的**当前视觉末端**（<see cref="LaserBeamVisualBase.CurrentLength"/> 已含命中截断）——
	/// 打中目标时火花自动喷在截断点上并持续粘着目标，目标消失自动跟回自由端，全程无需检测。
	/// 朝向：**不随束角旋转**——保持场景里节点摆好的朝向（本场景摆 -90° = 朝正上方喷），束角只影响溅射位置；
	/// 扇束逐帧改 AngleDegrees 张开时溅射方向不跟着转。锥角/速度/重力在场景的粒子材质里调。
	/// 状态：前摇（<see cref="LaserBeamVisualBase.BeamPhaseElapsed"/> &lt; 0）内不发射；
	/// 父束被截断（<see cref="RogueAIOverloadBeam.IsTruncated"/>）期间发射量/速度加强——推导，无导出。
	/// </summary>
	public partial class BeamTipSplash : GpuParticles2D
	{
		// 命中加强：AmountRatio 只能 0~1，所以用"平时欠发射、命中拉满"做量差
		private const float IdleAmountRatio = 0.7f;
		private const float HitSpeedScale = 1.5f;

		private RogueAIOverloadBeam? _beam;
		private Node2D? _visual;

		public override void _Ready()
		{
			for (Node? ancestor = GetParent(); ancestor != null; ancestor = ancestor.GetParent())
			{
				if (ancestor is not RogueAIOverloadBeam beam) continue;
				_beam = beam;
				_visual = beam.GetNodeOrNull<Node2D>(beam.VisualPath);
				ProcessPriority = beam.ProcessPriority + 2; // 光束更新 → Ordering 补偿 → 末端定位。
				break;
			}
			Emitting = false;
			if (_beam == null)
				GD.PushWarning($"{Name}: 未找到 RogueAIOverloadBeam 祖先，溅射不跟随末端");
		}

		public override void _Process(double delta)
		{
			// 父束销毁后本节点也会一起销毁，这里只兜住极端帧
			if (_beam == null || !GodotObject.IsInstanceValid(_beam) || _beam.IsQueuedForDeletion())
			{
				Emitting = false;
				return;
			}

			// 前摇内（阶段时钟为负）光束还没开始 → 不喷
			if (_beam.BeamPhaseElapsed < 0f)
			{
				Emitting = false;
				return;
			}

			// 粒子与 Visual 同属 Ordering，但不放在会旋转的 Visual 下，保留场景中的喷射方向。
			// 使用世界终点，排序锚点的平移不会改变溅射位置。
			float length = Mathf.Max(_beam.CurrentLength, 0f);
			GlobalPosition = _visual != null
				? _visual.ToGlobal(new Vector2(length, 0f))
				: _beam.ToGlobal(_beam.VisualOriginOffset + Vector2.FromAngle(Mathf.DegToRad(_beam.AngleDegrees)) * length);
			// 朝向不写：保持场景里摆的朝向（本场景 90° = 朝正下方）——
			// 扇束逐帧改 AngleDegrees 张开时溅射方向不跟着转

			bool hit = _beam.IsTruncated;
			AmountRatio = hit ? 1f : IdleAmountRatio;
			SpeedScale = hit ? HitSpeedScale : 1f;
			Emitting = true;
		}
	}
}
