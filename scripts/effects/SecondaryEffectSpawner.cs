using Godot;
using Kuros.Core;
using Kuros.Core.Effects;

namespace Kuros.Fx;

internal static class SecondaryEffectSpawner
{
	public static void Spawn(Node2D source, Node? spawnParent, EffectSpawnConfig[] entries,
		Vector2 offset, bool scaleWithSelf, GameActor? attacker, float shadowScale = 1f)
	{
		if (spawnParent == null || spawnParent.IsQueuedForDeletion() || !source.IsInsideTree()) return;
		var context = (source as IAttackContextReceiver)?.AttackContext;
		if (EnemyAttackLifetime.IsCancelled(source) || context?.IsCancelled == true) return;
		// 预热（ParticleEffectWarmer 全透明）时不生成衍生特效：
		// 衍生脚本（如 FadeInOutDestroy）会每帧驱动 modulate:a 覆盖继承的透明，导致预热时左上角闪现
		if (source.Modulate.A <= 0f) return;

		Vector2 spawnPos = source.GlobalPosition;

		foreach (var entry in entries)
		{
			if (entry?.Scene == null) continue;
			var instantiated = entry.InstantiateNode();
			if (instantiated is not Node2D fx)
			{
				instantiated?.Free();
				continue;
			}

			// 衍生特效偏移：按未镜像（朝右）姿态摆，本体被水平镜像时 X 自动翻——
			// fx.GlobalPosition 是绝对赋值，不翻的话朝左时偏移会留在画面的错误一侧。
			// entry 的 EffectOffset 与自身 offset 叠加，一起参与镜像。
			Vector2 authoredOffset = offset + entry.ResolveOffset(Vector2.Zero);
			Vector2 spawnOffset = source.Scale.X < 0f
				? new Vector2(-authoredOffset.X, authoredOffset.Y)
				: authoredOffset;

			// 仅修改本次生成的地痕，其他衍生效果及共享的生成配置保持原样。
			if (fx is InkScorch && shadowScale != 1f)
				fx.Scale *= shadowScale;

			if (!AttackContext.TryBind(fx, attacker, context)) { fx.Free(); continue; }
			EnemyAttackLifetime.Inherit(fx, source);

			// 自身是"世界锚定"的（TopLevel，如落在滑槽机械旁的爆炸）→ 衍生特效同样锚定：
			// 否则它们会挂在 Mount 这类会移动的父节点下，跟着滑槽一起漂走
			if (source.TopLevel)
				fx.TopLevel = true;

			DestructionVisuals.PlaceAndAdd(fx, spawnParent, spawnPos + spawnOffset);

			// 继承自身调制：预热器（ParticleEffectWarmer）全透明预热时，衍生特效同样透明，
			// 避免预热结束后衍生特效在屏幕左上角闪现；正常游戏（自身 Modulate=1,1,1,1）无变化
			fx.Modulate *= source.Modulate;

			// 按自身缩放等比缩放衍生特效（保留衍生特效自身的原始比例，整体放大/缩小）
			if (scaleWithSelf)
				fx.Scale *= source.Scale;
		}
	}
}
