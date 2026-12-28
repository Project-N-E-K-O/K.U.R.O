using System;
using Godot;
using Kuros.Core;
using Kuros.Core.Effects;

namespace Kuros.Fx
{
	/// <summary>
	/// 自动销毁特效：播放完动画（或延迟 DestroyDelay 秒）后自动销毁自身。
	/// 衍生特效生成时机由 SpawnDelay 控制：0 = 销毁时生成（默认），N&gt;0 = 动画开始 N 秒后生成。
	/// 通用动画类特效的挂载器：负责翻转、播放、延迟/动画结束销毁、衍生特效。
	/// </summary>
	public partial class EffectAutoDestroy : AnimatedSprite2D, IAttackContextReceiver
	{
		/// <summary>是否面朝右。false 时水平镜像自身（配合角色朝向左）。</summary>
		public bool FacingRight { get; set; } = true;
		/// <summary>伤害来源（玩家），传递给衍生的伤害特效（BoomDmgEffect/LaserBeamPlayerWeapon）。</summary>
		public GameActor? Attacker { get; set; }
		public AttackContext? AttackContext { get; set; }

		/// <summary>在自身位置生成的特效条目（可多个）。生成时机由 SpawnDelay 决定。
		/// 用 <see cref="EffectSpawnConfig"/> 可在实例化前覆盖被生成场景的导出属性值
		/// （PropertyOverrides；EffectOffset 相对本特效叠加，未配置用外层 SpawnOffset）。</summary>
		[Export] public EffectSpawnConfig[] SpawnOnDestroyEntries { get; set; } = Array.Empty<EffectSpawnConfig>();
		/// <summary>衍生特效的生成偏移（相对本特效位置）。按**未镜像（朝右）姿态**摆——
		/// 本体被水平镜像（Scale.X &lt; 0：自身翻转或生成方外翻都会落到这里）时 X 自动翻，
		/// 偏移始终跟随实际画面朝向。默认 (0,0) = 生成在原点（旧行为）。</summary>
		[Export] public Vector2 SpawnOffset { get; set; } = Vector2.Zero;
		/// <summary>生成衍生特效时按自身缩放等比缩放衍生特效（fx.Scale ×= 自身 Scale）。默认关闭。</summary>
		[Export] public bool ScaleSpawnWithSelf { get; set; } = false;
		/// <summary>衍生特效生成延迟（秒）：0 = 销毁时生成（与销毁同帧）；N&gt;0 = 动画开始 N 秒后生成（不随销毁）。</summary>
		[Export(PropertyHint.Range, "0,10,0.01")] public float SpawnDelay { get; set; } = 0f;
		/// <summary>延迟销毁秒数。&gt;0 时用定时器销毁（不等动画播完）；0 时等动画播完销毁。</summary>
		[Export] public float DestroyDelay { get; set; } = 0f;
		/// <summary>为 true 时销毁 Owner（如挂载的特效根节点）而非自身，生成的子特效挂在 Owner 的父节点下。</summary>
		[Export] public bool QueueFreeOwner { get; set; } = false;

		public override void _Ready()
		{
			// 面朝左：水平镜像（翻转 X 缩放）
			if (!FacingRight)
				Scale = new Vector2(-Scale.X, Scale.Y);

			// 未在播放则手动播放
			if (!IsPlaying())
				Play();

			// 延迟销毁（定时器）或动画播放完成销毁
			if (DestroyDelay > 0f)
				GetTree().CreateTimer(DestroyDelay).Timeout += SpawnAndDestroy;
			else
				AnimationFinished += OnAnimationFinished;

			// SpawnDelay > 0：动画开始 N 秒后提前生成特效（不等销毁，生成后不再重复生成）
			if (SpawnDelay > 0f)
				GetTree().CreateTimer(SpawnDelay).Timeout += SpawnEffects;
		}

		private void OnAnimationFinished()
		{
			AnimationFinished -= OnAnimationFinished;
			SpawnAndDestroy();
		}

		/// <summary>生成衍生特效并销毁本体。SpawnDelay &gt; 0 时特效已提前生成，此处只销毁。</summary>
		private void SpawnAndDestroy()
		{
			if (SpawnDelay <= 0f)
				SpawnEffects();
			DestroySelf();
		}

		/// <summary>在自身当前位置生成所有衍生特效。</summary>
		private void SpawnEffects()
		{
			// 生成父节点：QueueFreeOwner 时挂在 Owner 的父级（衍生特效随场景层级走），否则挂自身父级
			Node? spawnParent = QueueFreeOwner
				? Owner?.GetParent() ?? GetParent()
				: GetParent();

			SecondaryEffectSpawner.Spawn(this, spawnParent, SpawnOnDestroyEntries, SpawnOffset, ScaleSpawnWithSelf, Attacker);
		}

		/// <summary>销毁本体：QueueFreeOwner 时销毁 Owner（自身可能只是挂载的动画），否则销毁自身。</summary>
		private void DestroySelf()
		{
			Node nodeToFree = QueueFreeOwner ? (Owner ?? (Node)this) : this;
			nodeToFree.QueueFree();
		}
	}
}
