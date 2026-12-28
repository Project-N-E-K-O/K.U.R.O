using System;
using Godot;
using Kuros.Core;
using Kuros.Items.World;

namespace Kuros.Fx
{
	public partial class MeetingBarrier : DestructibleObject, IAttackContextReceiver
	{
		public GameActor? Attacker { get; set; }
		public AttackContext? AttackContext { get; set; }

		[ExportCategory("Layers")]
		[Export] public NodePath CoreWallPath { get; set; } = new("CoreWall");
		[Export] public NodePath BuildMaskPath { get; set; } = new("BuildMask");
		[Export] public NodePath GlowWallPath { get; set; } = new("GlowWall");
		[Export] public NodePath ScanFXPath { get; set; } = new("ScanFX");

		[ExportCategory("Build Animation")]
		[Export(PropertyHint.Range, "0.1,3,0.05")] public float BuildDuration = 0.5f;
		[Export(PropertyHint.Range, "0.1,3,0.05")] public float DespawnDuration = 0.8f;

		private ShaderMaterial? _buildMaterial;
		private ShaderMaterial? _coreMaterial;
		private ShaderMaterial? _glowMaterial;
		private ShaderMaterial? _scanMaterial;
		private Sprite2D? _coreSprite;
		private Sprite2D? _buildSprite;
		private Sprite2D? _glowSprite;
		private Sprite2D? _scanSprite;

		private bool _despawning;
		private bool _destructionStarted;
		private float _despawnTimer;
		private StaticBody2D? _deploymentBody;

		// 已部署的墙体会被动画平移、旋转和缩放，按真实物理形状复核房间边界。
		private static bool FitsRoom(StaticBody2D body, AttackContext context)
		{
			foreach (uint owner in body.GetShapeOwners())
			{
				if (body.IsShapeOwnerDisabled(owner)) continue;
				var transform = body.GlobalTransform * body.ShapeOwnerGetTransform(owner);
				for (int i = 0; i < body.ShapeOwnerGetShapeCount(owner); i++)
				{
					var rect = body.ShapeOwnerGetShape(owner, i).GetRect();
					if (!context.InSourceBounds(transform * rect.Position)
						|| !context.InSourceBounds(transform * rect.End)
						|| !context.InSourceBounds(transform * new Vector2(rect.End.X, rect.Position.Y))
						|| !context.InSourceBounds(transform * new Vector2(rect.Position.X, rect.End.Y))) return false;
				}
			}
			return true;
		}

		protected override bool CanEnableCollision(StaticBody2D body)
			=> !_despawning && (AttackContext is not { IsRestricted: true } context
				|| !context.IsCancelled && context.Contains(this) && FitsRoom(body, context));

		public override void _Ready()
		{
			if (AttackContext is { IsRestricted: true } context)
			{
				// 受限墙只阻挡同房对手，墙体延迟打开碰撞时仍保留实例例外。
				if (context.IsCancelled || !context.Contains(this) || StaticBodyPath.IsEmpty
					|| GetNodeOrNull<StaticBody2D>(StaticBodyPath) is not { } body)
				{
					QueueFree();
					return;
				}
				_deploymentBody = body;
				body.AddCollisionExceptionWith(context.Beneficiary);
				body.AddCollisionExceptionWith(context.Attacker);
			}
			ScanlineEnabled = false;
			base._Ready();
			ResolveSprites();
			ResolveMaterials();
			PlaySpawnAnimation();
		}

		public override void _Process(double delta)
		{
			if (AttackContext is { IsRestricted: true } context && (context.IsCancelled || !context.Contains(this)))
			{
				QueueFree();
				return;
			}
			if (_deploymentBody != null && !_despawning && IsInstanceValid(_deploymentBody)
				&& _deploymentBody.CollisionLayer != 0 && !FitsRoom(_deploymentBody, AttackContext!))
				DisableCollision();
			base._Process(delta);

			if (MaxHP > 0f)
			{
				float level = 1.0f - CurrentHP / MaxHP;
				_scanMaterial?.SetShaderParameter("damage_level", level);
				_coreMaterial?.SetShaderParameter("damage_level", level);
			}

			if (_despawning && !_destructionStarted)
			{
				_despawnTimer -= (float)delta;
				if (_despawnTimer <= 0f)
				{
					SetLayerVisibility(false);
					DoBaseDestroy();
				}
				else
				{
					float t = Mathf.Max(0f, _despawnTimer / DespawnDuration);
					_coreMaterial?.SetShaderParameter("alpha", t);
					_glowMaterial?.SetShaderParameter("alpha", t);
					_scanMaterial?.SetShaderParameter("alpha", t);
				}
			}
		}

		public void PlaySpawnAnimation()
		{
			_despawning = false;
			SetShaderAlpha(1f);
			SetBuildProgress(0f);
			SetLayerVisibility(true);

			if (_buildMaterial == null) return;

			var tree = GetTree();
			if (tree == null) return;

			var tween = CreateTween();
			tween.TweenMethod(
				Callable.From<float>(pos => _buildMaterial.SetShaderParameter("build_progress", pos)),
				0f, 1f, BuildDuration);
			tween.SetEase(Tween.EaseType.Out);
			tween.SetTrans(Tween.TransitionType.Cubic);
		}

		protected override void Destroy()
		{
			if (_despawning) return;
			_despawning = true;
			_despawnTimer = DespawnDuration;
			DisableCollision();
		}

		private void DoBaseDestroy()
		{
			_destructionStarted = true;
			Vector2 spawnPos = GlobalPosition;
			if (DestroyEffectScene != null)
			{
				var effect = DestroyEffectScene.Instantiate();
				if (effect is Node2D node2D)
				{
					if (!AttackContext.TryBind(node2D, Attacker, AttackContext)) { node2D.Free(); QueueFree(); return; }
					EnemyAttackLifetime.Inherit(node2D, this);
					DestructionVisuals.PlaceAndAdd(node2D, GetParent(), spawnPos);
				}
				else
				{
					effect.QueueFree();
				}
			}

			AnimationPlayer? animPlayer = null;
			if (!DestructionAnimationPlayerPath.IsEmpty)
				animPlayer = GetNodeOrNull<AnimationPlayer>(DestructionAnimationPlayerPath);
			animPlayer ??= FindChild("AnimationPlayer", recursive: true) as AnimationPlayer;

			if (animPlayer != null && animPlayer.HasAnimation(DestructionAnimationName))
			{
				animPlayer.Play(DestructionAnimationName);
				animPlayer.AnimationFinished += _ => QueueFree();
				return;
			}

			if (DestructionAnimationDuration > 0f)
				GetTree().CreateTimer(DestructionAnimationDuration).Timeout += () => QueueFree();
			else
				QueueFree();
		}

		private void ResolveSprites()
		{
			_coreSprite = GetSprite(CoreWallPath);
			_buildSprite = GetSprite(BuildMaskPath);
			_glowSprite = GetSprite(GlowWallPath);
			_scanSprite = GetSprite(ScanFXPath);
		}

		private Sprite2D? GetSprite(NodePath path)
		{
			if (path.IsEmpty) return null;
			return GetNodeOrNull<Sprite2D>(path);
		}

		private void ResolveMaterials()
		{
			if (_coreSprite?.Material is ShaderMaterial smc)
			{
				_coreMaterial = (ShaderMaterial)smc.Duplicate();
				_coreSprite.Material = _coreMaterial;
			}
			if (_buildSprite?.Material is ShaderMaterial sm)
			{
				_buildMaterial = (ShaderMaterial)sm.Duplicate();
				_buildSprite.Material = _buildMaterial;
			}
			if (_glowSprite?.Material is ShaderMaterial smg)
			{
				_glowMaterial = (ShaderMaterial)smg.Duplicate();
				_glowSprite.Material = _glowMaterial;
			}
			if (_scanSprite?.Material is ShaderMaterial sm2)
			{
				_scanMaterial = (ShaderMaterial)sm2.Duplicate();
				_scanSprite.Material = _scanMaterial;
			}
		}

		private void SetBuildProgress(float progress)
		{
			_buildMaterial?.SetShaderParameter("build_progress", progress);
		}

		private void SetShaderAlpha(float a)
		{
			_coreMaterial?.SetShaderParameter("alpha", a);
			_glowMaterial?.SetShaderParameter("alpha", a);
			_scanMaterial?.SetShaderParameter("alpha", a);
		}

		private void SetLayerVisibility(bool visible)
		{
			SetSpriteVisible(_coreSprite, visible);
			SetSpriteVisible(_buildSprite, visible);
			SetSpriteVisible(_glowSprite, visible);
			SetSpriteVisible(_scanSprite, visible);
		}

		private static void SetSpriteVisible(CanvasItem? sprite, bool visible)
		{
			if (sprite != null) sprite.Visible = visible;
		}
	}
}
