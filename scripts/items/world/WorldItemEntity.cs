using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Items.Effects;
using Kuros.Items;
using Kuros.Managers;
using Kuros.Systems.Inventory;
using Kuros.UI;
using Kuros.Utils;

namespace Kuros.Items.World
{
	/// <summary>
	/// 地图场景中的物品实体，与具体 <see cref="ItemDefinition"/> 一一对应，
	/// 负责识别物品、暴露属性并在拾取/丢弃时与背包系统交互。
	/// </summary>
	public partial class WorldItemEntity : CharacterBody2D, IWorldItemEntity, IPlayerPickup, ICompanionCarryable, ICommandHighlight, Kuros.Environments.IPlatformPassenger, Kuros.Environments.IGroundFallReceiver
	{
		[Signal] public delegate void ItemTransferredEventHandler(WorldItemEntity entity, GameActor actor, ItemDefinition item, int amount);
		[Signal] public delegate void ItemTransferFailedEventHandler(WorldItemEntity entity, GameActor actor);

		private bool _allowFlyOver = true;
		/// <summary>允许飞行中的玩家穿过本体。不会改变攻击区域或地面碰撞层。</summary>
		[Export] public bool AllowFlyOver
		{
			get => _allowFlyOver;
			set
			{
				_allowFlyOver = value;
				FlightPassage.SetAllowed(this, value);
			}
		}

		[ExportGroup("Item")]
		[Export] public ItemDefinition? ItemDefinition { get; set; }
		[Export(PropertyHint.File, "*.tres,*.res")] public string ItemDefinitionResourcePath { get; set; } = string.Empty;
		[Export] public string ItemIdOverride { get; set; } = string.Empty;
		[Export(PropertyHint.Range, "1,9999,1")] public int Quantity { get; set; } = 1;
		[Export] public CompanionCarryPolicy CompanionCarry { get; set; } = CompanionCarryPolicy.WeaponsOnly;
		private bool _isBeingCarried;
		public bool IsBeingCarried
		{
			get => _isBeingCarried;
			set
			{
				_isBeingCarried = value;
				// 搬运会暂停本节点的 Process，需在暂停前立即收起描边。
				if (value) SetCommandHighlighted(false);
			}
		}
		public Vector2 CarryPoint => PlatformGroundPosition;
		Area2D? ICompanionCarryable.CommandArea => TriggerArea;
		public bool CanCompanionCarry => !IsBeingCarried && Quantity > 0 && IsSettledForExpiry
			&& !Kuros.Systems.Loot.LootDropMotion.IsInFlight(this)
			&& CompanionCarryRules.Allows(CompanionCarry, ItemDefinition);

		[ExportGroup("Pickup")]
		[Export] public Area2D TriggerArea { get; private set; } = null!;
		Area2D? IPlayerPickup.PickupArea => TriggerArea;
		[Export] public bool AutoDisableTriggerOnPickup { get; set; } = true;

		[ExportGroup("Outline Highlight")]
		[Export] public bool EnableGrabAreaOutlineHighlight { get; set; } = true;
		[Export] public NodePath HighlightSpritePath { get; set; } = new("Outline");
		[Export] public Color DefaultOutlineColor { get; set; } = new Color(0f, 0f, 0f, 1f);
		[Export] public Color HighlightOutlineColor { get; set; } = new Color(1f, 1f, 1f, 1f);

		[ExportGroup("World Physics")]
		[Export(PropertyHint.Range, "0,4000,1")] public float ThrowFriction = 600f;
		[Export] public uint BodyCollisionLayer { get; set; } = 0;  // 禁用 body 碰撞
		[Export] public uint BodyCollisionMask { get; set; } = 0;   // 禁用 body 碰撞
		[Export] public uint TriggerCollisionLayer { get; set; } = 1u << 1;  // collision_layer = 2
		[Export] public uint TriggerCollisionMask { get; set; } = 1u;        // collision_mask = 1

		[ExportGroup("Platform Carry")]
		/// <summary>允许静置世界物品随平台移动；不要求身体碰撞形状，散落/投掷滑行期间暂不承载。</summary>
		[Export] public bool PlatformCarryEnabled { get; set; } = true;
		/// <summary>相对于物品根节点的可选脚底 Marker；空时使用物品根节点世界位置。</summary>
		[Export] public NodePath PlatformGroundProbePath { get; set; } = new();
		public Node2D PlatformTarget => this;
		public bool CanRidePlatform => PlatformCarryEnabled && !_isPicked && !IsQueuedForDeletion()
			&& IsVisibleInTree() && CanProcess()
			&& _pendingVelocity.LengthSquared() <= 0.0001f && Velocity.LengthSquared() <= 0.0001f;
		public Vector2 PlatformGroundPosition => Kuros.Environments.PlatformCarryPhysics.GroundPosition(this, PlatformGroundProbePath);
		/// <summary>地面滑行仍可坠落，不复用要求静止的 CanRidePlatform。</summary>
		public bool CanFall => !_isPicked && !IsQueuedForDeletion() && IsVisibleInTree() && CanProcess();
		public Vector2 FallGroundPosition => PlatformGroundPosition;
		public void PrepareForFall()
		{
			_isPicked = true; // 立即拒绝拾取，不转移物品到背包。
			_pendingVelocity = Vector2.Zero;
			Velocity = Vector2.Zero;
			_focusedActor = null;
			if (ReferenceEquals(CurrentHighlightedEntity, this)) CurrentHighlightedEntity = null;
		}

		public void ApplyPlatformDisplacement(Vector2 displacement, uint obstacleMask)
		{
			if (!CanRidePlatform || displacement.IsZeroApprox()) return;
			if (Kuros.Environments.PlatformCarryPhysics.HasEnabledBodyShape(this))
				MoveAndCollide(displacement); // 有身体形状时沿用物品原有 CollisionMask，不改变其物理规则。
			else
				GlobalPosition += displacement; // 普通地面武器无身体碰撞，整棵视觉与拾取区域一起移动。
		}

		public InventoryItemStack? CurrentStack { get; private set; }
		public string ItemId => !string.IsNullOrWhiteSpace(ItemIdOverride)
			? ItemIdOverride
			: ItemDefinition?.ItemId ?? DeriveItemIdFromScene();

		private ItemDefinition? _lastTransferredItem;
		private int _lastTransferredAmount;
		private Vector2 _pendingVelocity;
		private GameActor? _focusedActor;
		private Sprite2D? _highlightSprite;
		private ShaderMaterial? _outlineMaterial;
		private Area2D? _cachedPlayerGrabArea;
		private bool _isOutlineHighlighted;
		private bool _isPicked;
		private bool _initialMonitoring;
		private bool _initialMonitorable;
		private uint _initialCollisionLayer;
		private uint _initialCollisionMask;

		public GameActor? LastDroppedBy { get; set; }
		protected Vector2 PendingVelocity => _pendingVelocity;

		/// <summary>
		/// 当前被高亮的实体（由 PlayerItemInteractionComponent 每帧设置，避免 O(N²) 遍历）
		/// </summary>
		internal static WorldItemEntity? CurrentHighlightedEntity { get; set; }

		/// <summary>
		/// 判断此实例是否有资格参与高亮候选（供 PlayerItemInteractionComponent 调用）
		/// </summary>
		internal bool IsHighlightCandidate =>
            EnableGrabAreaOutlineHighlight && !IsBeingCarried && !_isPicked && !Kuros.Systems.Loot.LootDropMotion.IsInFlight(this)
			&& TriggerArea != null && GodotObject.IsInstanceValid(TriggerArea);

		/// <summary>未拾取存活时长（秒，0=禁用）：静止后开始计时，到期前闪烁预警并消失（方案 B）。</summary>
		[Export(PropertyHint.Range, "0,300,1")] public float UnpickedLifetime { get; set; } = 20f;

		/// <summary>过期组件是否允许计时：静止（未拾取且无运动速度）。</summary>
		public bool IsSettledForExpiry =>
			!_isPicked
			&& _pendingVelocity.LengthSquared() <= 0.0001f
			&& Velocity.LengthSquared() <= 0.0001f;

		private Kuros.Fx.WorldItemExpiry? _expiry;

		public override void _Ready()
		{
			base._Ready();
		FlightPassage.SetAllowed(this, AllowFlyOver);
			AddToGroup("world_items");  // 将物品添加到 "world_items" 组，用于场景中的物品管理
			AddToGroup("pickables");    // 统一使用 "pickables" 组来标识可拾取对象，方便 PlayerItemInteractionComponent 处理
			InitializeStack();
			ResolveTriggerArea();
			ApplyCollisionSettings();
			UpdateSprite(); // 更新精灵贴图
			ResolveOutlineHighlight();
			UpdateOutlineHighlight(force: true);
			SetProcess(true);
			SetPhysicsProcess(true);

			// 未拾取过期（方案 B）：场景 export 优先，否则读 ItemDefinition 定义级配置（0 = 禁用）
			float lifetime = UnpickedLifetime > 0f
				? UnpickedLifetime
				: ItemDefinition?.UnpickedLifetime ?? 0f;
			if (lifetime > 0f)
			{
				_expiry = new Kuros.Fx.WorldItemExpiry { UnpickedLifetime = lifetime };
				_expiry.Name = "WorldItemExpiry";
				AddChild(_expiry);
			}
		}

		public override void _ExitTree()
		{
			base._ExitTree();
			if (TriggerArea != null)
			{
				var entered = new Callable(this, MethodName.OnBodyEntered);
				var exited = new Callable(this, MethodName.OnBodyExited);
				if (TriggerArea.IsConnected(Area2D.SignalName.BodyEntered, entered))
				{
					TriggerArea.BodyEntered -= OnBodyEntered;
				}

				if (TriggerArea.IsConnected(Area2D.SignalName.BodyExited, exited))
				{
					TriggerArea.BodyExited -= OnBodyExited;
				}
			}
		}

		public override void _Process(double delta)
		{
			base._Process(delta);

			// 注意：拾取逻辑已移至 PlayerItemInteractionComponent 统一处理
			// 这里不再监听 take_up 输入，避免多个物品同时被拾取的问题
			// WorldItemEntity 只负责追踪哪个 Actor 在范围内（_focusedActor）
			UpdateOutlineHighlight();
			
			if (_isPicked || _focusedActor == null)
			{
				return;
			}

			if (!GodotObject.IsInstanceValid(_focusedActor))
			{
				_focusedActor = null;
				return;
			}
		}

		public override void _PhysicsProcess(double delta)
		{
			base._PhysicsProcess(delta);

			if (_pendingVelocity.LengthSquared() > 0.0001f)
			{
				Velocity = _pendingVelocity;
				MoveAndSlide();
				float decel = ThrowFriction * (float)delta;
				_pendingVelocity = _pendingVelocity.MoveToward(Vector2.Zero, decel);
				if (_pendingVelocity.LengthSquared() <= 0.0001f)
				{
					Velocity = Vector2.Zero;
				}
			}
			else if (Velocity.LengthSquared() > 0.0001f)
			{
				Velocity = Vector2.Zero;
			}
		}

		public Dictionary<string, float> GetAttributeSnapshot()
		{
			if (CurrentStack != null)
			{
				return CurrentStack.Item.GetAttributeSnapshot(CurrentStack.Quantity);
			}

			return ItemDefinition != null
				? ItemDefinition.GetAttributeSnapshot(Math.Max(1, Quantity))
				: new Dictionary<string, float>();
		}

		public void InitializeFromStack(InventoryItemStack stack)
		{
			if (stack == null) throw new ArgumentNullException(nameof(stack));

			ItemDefinition = stack.Item;
			Quantity = stack.Quantity;
			CurrentStack = new InventoryItemStack(stack.Item, stack.Quantity);
			
			// 更新精灵贴图
			UpdateSprite();
		}

		public void InitializeFromItem(ItemDefinition definition, int quantity)
		{
			if (definition == null) throw new ArgumentNullException(nameof(definition));
			quantity = Math.Max(1, quantity);

			ItemDefinition = definition;
			Quantity = quantity;
			CurrentStack = new InventoryItemStack(definition, quantity);
			
			// 更新精灵贴图
			UpdateSprite();
		}

		/// <summary>
		/// 根据物品定义更新精灵贴图
		/// </summary>
		private void UpdateSprite()
		{
			var sprite = GetNodeOrNull<Sprite2D>("Sprite2D");
			if (sprite == null)
			{
				return;
			}

			// 如果物品定义有图标，使用它；否则保持默认贴图
			// 注意：保持场景中设置的缩放，不重置
			if (ItemDefinition?.Icon != null)
			{
				sprite.Texture = ItemDefinition.Icon;
			}
		}

		private void ResolveOutlineHighlight()
		{
			if (!EnableGrabAreaOutlineHighlight)
			{
				_outlineMaterial = null;
				return;
			}

			if (_highlightSprite == null || !GodotObject.IsInstanceValid(_highlightSprite))
			{
				_highlightSprite = !HighlightSpritePath.IsEmpty
					? GetNodeOrNull<Sprite2D>(HighlightSpritePath)
					: null;

				_highlightSprite ??= GetNodeOrNull<Sprite2D>("Sprite2D");
			}

			if (_highlightSprite?.Material is ShaderMaterial spriteMaterial)
			{
				if (!ReferenceEquals(spriteMaterial, _outlineMaterial))
				{
					_outlineMaterial = spriteMaterial.Duplicate() as ShaderMaterial;
					if (_outlineMaterial != null)
					{
						_outlineMaterial.ResourceLocalToScene = true;
						_highlightSprite.Material = _outlineMaterial;
					}
				}
			}
			else
			{
				_outlineMaterial = null;
			}
		}

		private Area2D? ResolvePlayerGrabArea()
		{
			if (_cachedPlayerGrabArea != null && GodotObject.IsInstanceValid(_cachedPlayerGrabArea))
			{
				return _cachedPlayerGrabArea;
			}

			GameActor? actor = _focusedActor;
			if ((actor == null || !GodotObject.IsInstanceValid(actor)) && GetTree() != null)
			{
				actor = GetTree().GetFirstNodeInGroup("player") as GameActor;
			}

			if (actor == null || !GodotObject.IsInstanceValid(actor))
			{
				return null;
			}

			_cachedPlayerGrabArea = actor.GetNodeOrNull<Area2D>("GrabArea")
				?? actor.GetNodeOrNull<Area2D>("SpineCharacter/GrabArea")
				?? actor.FindChild("GrabArea", recursive: true, owned: false) as Area2D;

			return _cachedPlayerGrabArea;
		}

		private bool _commandHighlighted;
		public void SetCommandHighlighted(bool highlighted)
		{
			_commandHighlighted = highlighted;
			if (IsInsideTree() && !IsQueuedForDeletion()) UpdateOutlineHighlight();
		}

		private void UpdateOutlineHighlight(bool force = false)
		{
			ResolveOutlineHighlight();
			if (_outlineMaterial == null)
			{
				return;
			}

			// 鼠标只影响表现，不改变玩家拾取焦点。
			bool shouldHighlight = (_commandHighlighted || ReferenceEquals(this, CurrentHighlightedEntity))
				&& IsHighlightCandidate;

			if (!force && _isOutlineHighlighted == shouldHighlight)
			{
				return;
			}

			_outlineMaterial.SetShaderParameter("outline_color", shouldHighlight ? HighlightOutlineColor : DefaultOutlineColor);
			_isOutlineHighlighted = shouldHighlight;
		}

		public virtual void ApplyThrowImpulse(Vector2 velocity)
		{
			_pendingVelocity = velocity;
			Velocity = velocity;
		}

		/// <inheritdoc/>
		public virtual void ApplyScatterImpulse(Vector2 velocity)
		{
			// 仅做物理弹出，不进入投掷状态机
			_pendingVelocity = velocity;
			Velocity = velocity;
		}

		/// <summary>物品本身的可拾取状态，与玩家剩余容量无关。</summary>
		internal bool IsPickupAvailable => !_isPicked && !IsBeingCarried && !IsQueuedForDeletion()
			&& !Kuros.Systems.Loot.LootDropMotion.IsInFlight(this);

		public bool CanPickupByActor(GameActor actor) => IsPickupAvailable
			&& CurrentStack is { IsEmpty: false } stack && ResolveInventoryComponent(actor)?.GetSmartAddCapacity(stack.Item) > 0;

		public bool TryPickupByActor(GameActor actor)
		{
			if (!CanPickupByActor(actor) || !TryTransferToActor(actor))
			{
				return false;
			}

			ApplyItemEffects(actor, ItemEffectTrigger.OnPickup);
			
			// 同步玩家的左手物品和快捷栏显示
			SyncPlayerHandAndQuickBar(actor);

			// 检查是否为部分转移（地面仍有剩余物品）
			if (Quantity > 0)
			{
				// 部分转移 - 发出信号但保持实体可交互
				if (_lastTransferredItem != null && _lastTransferredAmount > 0)
				{
					EmitSignal(SignalName.ItemTransferred, this, actor, _lastTransferredItem, _lastTransferredAmount);
				}
				return true;
			}

			// 完整转移 - 继续正常的拾取完成流程
			_isPicked = true;
			if (AutoDisableTriggerOnPickup)
			{
				// 使用 CallDeferred 避免在信号回调期间修改监控状态
				CallDeferred(MethodName.DisableTriggerArea);
			}

			OnPicked(actor);
			return true;
		}
		
		/// <summary>
		/// 同步玩家的左手物品和快捷栏显示
		/// </summary>
		private void SyncPlayerHandAndQuickBar(GameActor actor)
		{
			if (actor is SamplePlayer player)
			{
				// 同步左手物品
				player.SyncLeftHandItemFromSlot();
				player.UpdateHandItemVisual();
				
				// 刷新 BattleHUD 快捷栏显示
				var battleHUD = UIManager.Instance?.GetUI<BattleHUD>("BattleHUD");
				if (battleHUD == null)
				{
					battleHUD = GetTree().GetFirstNodeInGroup("ui") as BattleHUD;
				}
				
				if (battleHUD != null)
				{
					battleHUD.CallDeferred("UpdateQuickBarDisplay");
					int leftHandSlot = player.IsQuickSlotAvailable(player.LeftHandSlotIndex)
						? player.LeftHandSlotIndex
						: (player.InventoryComponent?.SelectedQuickBarSlot ?? -1);
					if (!player.IsQuickSlotAvailable(leftHandSlot))
					{
						leftHandSlot = -1;
					}
					battleHUD.CallDeferred("UpdateHandSlotHighlight", leftHandSlot, -1);
				}
			}
		}

		private void ResolveTriggerArea()
		{
			if (TriggerArea == null)
			{
				TriggerArea = GetNodeOrNull<Area2D>("TriggerArea")
					?? GetNodeOrNull<Area2D>("CollisionArea")
					?? throw new InvalidOperationException($"{Name} 缺少 TriggerArea、CollisionArea2D 或 CollisionArea 节点。");
			}

			_initialMonitoring = TriggerArea.Monitoring;
			_initialMonitorable = TriggerArea.Monitorable;
			TriggerArea.BodyEntered += OnBodyEntered;
			TriggerArea.BodyExited += OnBodyExited;

			TriggerArea.CollisionLayer = TriggerCollisionLayer;
			TriggerArea.CollisionMask = TriggerCollisionMask;
			_initialCollisionLayer = TriggerArea.CollisionLayer;
			_initialCollisionMask = TriggerArea.CollisionMask;
		}

		private void ApplyCollisionSettings()
		{
			CollisionLayer = BodyCollisionLayer;
			CollisionMask = BodyCollisionMask;
		}

		private void OnBodyEntered(Node2D body)
		{
			if (body is GameActor actor)
			{
				// 只有在没有聚焦 actor 时才设置新的，避免多人模式下焦点被抢夺
				if (_focusedActor == null)
				{
					_focusedActor = actor;
				}
			}
		}

		private void OnBodyExited(Node2D body)
		{
			if (_focusedActor == null)
			{
				return;
			}

			if (body == _focusedActor)
			{
				_focusedActor = null;
			}
		}

		private void HandlePickupRequest(GameActor actor)
		{
			if (!TryPickupByActor(actor))
			{
				EmitSignal(SignalName.ItemTransferFailed, this, actor);
			}
		}

		private void DisableTriggerArea()
		{
			if (TriggerArea == null)
			{
				return;
			}

			// 使用 SetDeferred 避免在信号回调期间修改监控状态
			TriggerArea.SetDeferred(Area2D.PropertyName.Monitoring, false);
			TriggerArea.SetDeferred(Area2D.PropertyName.Monitorable, false);
			TriggerArea.CollisionLayer = 0;
			TriggerArea.CollisionMask = 0;
		}

		private void RestoreTriggerArea()
		{
			if (TriggerArea == null)
			{
				return;
			}

			// 使用 SetDeferred 避免在信号回调期间修改监控状态
			TriggerArea.SetDeferred(Area2D.PropertyName.Monitoring, _initialMonitoring);
			TriggerArea.SetDeferred(Area2D.PropertyName.Monitorable, _initialMonitorable);
			TriggerArea.CollisionLayer = _initialCollisionLayer;
			TriggerArea.CollisionMask = _initialCollisionMask;
		}

		private void OnPicked(GameActor actor)
		{
			if (_lastTransferredItem != null && _lastTransferredAmount > 0)
			{
				EmitSignal(SignalName.ItemTransferred, this, actor, _lastTransferredItem, _lastTransferredAmount);
			}

			QueueFree();
		}

		private void InitializeStack()
		{
			// 如果 CurrentStack 已经被 InitializeFromStack() 初始化，跳过
			if (CurrentStack != null)
			{
				return;
			}
			
			var definition = ResolveItemDefinition();
			if (definition == null)
			{
				// 如果没有配置 ItemDefinition 或 ItemDefinitionResourcePath，
				// 可能是通过 WorldItemSpawner 动态生成的，等待 InitializeFromStack() 调用
				if (ItemDefinition == null && string.IsNullOrWhiteSpace(ItemDefinitionResourcePath))
				{
					// 静默等待，不报错
					return;
				}
				
				GameLogger.Error(nameof(WorldItemEntity), $"{Name} 无法解析物品定义，路径：{ItemDefinitionResourcePath}, 推断 Id：{ItemId}");
				QueueFree();
				return;
			}

			Quantity = Math.Max(1, Quantity);
			CurrentStack = new InventoryItemStack(definition, Quantity);
		}

		private bool TryTransferToActor(GameActor actor)
		{
			var stack = CurrentStack;
			if (stack == null)
			{
				return false;
			}

			var inventory = ResolveInventoryComponent(actor);
			if (inventory == null)
			{
				GameLogger.Warn(nameof(WorldItemEntity), $"Actor {actor.Name} 缺少 PlayerInventoryComponent，无法拾取 {ItemId}。");
				return false;
			}

			// 不能入槽的剩余部分保留在地面。
			int accepted = inventory.AddItemSmart(stack.Item, stack.Quantity, actor, showPopupIfFirstTime: true);
			if (accepted <= 0)
			{
				GameLogger.Info(nameof(WorldItemEntity), $"Actor {actor.Name} 的物品栏已满，无法拾取 {ItemId}。");
				return false;
			}

			if (accepted < stack.Quantity)
			{
				stack.Remove(accepted);
				Quantity = stack.Quantity;
				_lastTransferredItem = stack.Item;
				_lastTransferredAmount = accepted;
				GameLogger.Info(nameof(WorldItemEntity), $"{actor.Name} 仅拾取了 {accepted} 个 {ItemId}，剩余 {Quantity} 个保留在地面。");
				// 使用 CallDeferred 避免在信号回调期间修改监控状态
				CallDeferred(MethodName.RestoreTriggerArea);
				_isPicked = false;
				return true;
			}

			_lastTransferredItem = stack.Item;
			_lastTransferredAmount = accepted;
			CurrentStack = null;
			Quantity = 0;
			return true;
		}

		private ItemDefinition? ResolveItemDefinition()
		{
			if (ItemDefinition != null)
			{
				return ItemDefinition;
			}

			if (!string.IsNullOrWhiteSpace(ItemDefinitionResourcePath))
			{
				var loaded = ResourceLoader.Load<ItemDefinition>(ItemDefinitionResourcePath);
				if (loaded != null)
				{
					ItemDefinition = loaded;
					return ItemDefinition;
				}
			}

			return ItemDefinition;
		}

		private string DeriveItemIdFromScene()
		{
			if (!string.IsNullOrEmpty(SceneFilePath))
			{
				return Path.GetFileNameWithoutExtension(SceneFilePath);
			}

			return Name;
		}

		private static PlayerInventoryComponent? ResolveInventoryComponent(GameActor actor)
		{
			if (actor == null)
			{
				return null;
			}

			if (actor is SamplePlayer samplePlayer && samplePlayer.InventoryComponent != null)
			{
				return samplePlayer.InventoryComponent;
			}

			var direct = actor.GetNodeOrNull<PlayerInventoryComponent>("Inventory");
			if (direct != null)
			{
				return direct;
			}

			return FindChildComponent<PlayerInventoryComponent>(actor);
		}

		private void ApplyItemEffects(GameActor actor, ItemEffectTrigger trigger)
		{
			ItemDefinition?.ApplyEffects(actor, trigger);
		}

		private static T? FindChildComponent<T>(Node root) where T : Node
		{
			foreach (Node child in root.GetChildren())
			{
				if (child is T typed)
				{
					return typed;
				}

				if (child.GetChildCount() > 0)
				{
					var nested = FindChildComponent<T>(child);
					if (nested != null)
					{
						return nested;
					}
				}
			}

			return null;
		}
	}
}
