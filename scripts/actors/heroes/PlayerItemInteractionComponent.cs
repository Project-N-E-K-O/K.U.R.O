using System;
using Godot;
using Kuros.Actors.Heroes.States;
using Kuros.Scenes;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Items;
using Kuros.Items.World;
using Kuros.Systems.Inventory;
using Kuros.Utils;

namespace Kuros.Actors.Heroes
{
    /// <summary>
    /// 统一处理拾取目标预览、短按拾取、放置和投掷。
    /// </summary>
    public partial class PlayerItemInteractionComponent : Node
    {
        /// <summary>投掷出手事件（含受击脱手，实体已启动运动）。
        /// A_008 进程分叉等玩家侧构筑订阅;投掷者侧不做任何构筑逻辑,零耦合。</summary>
        public static event Action<RigidBodyWorldItemEntity>? PieceThrown;

        [Export(PropertyHint.Range, "0,200,1")]
        public float PlacementMargin = 16f;

        private enum DropDisposition
        {
            Place,
            Throw
        }

        [Export] public PlayerInventoryComponent? InventoryComponent { get; private set; }
        [Export] public PlayerItemAttachment? HoldingAttachment { get; set; }
        [Export] public Vector2 DropOffset = new Vector2(32, 0);
        [Export] public Vector2 ThrowOffset = new Vector2(48, -10);
        [Export(PropertyHint.Range, "0,2000,1")] public float ThrowImpulse = 800f;
        [Export] public bool EnableInput = true;
        [Export] public string ThrowStateName { get; set; } = "Throw";
        [Export] public NodePath? InteractionAreaPath { get; set; }
        [Export] public PlayerPickUpState? PickupState { get; set; }
        [Export(PropertyHint.Range, "50,500,10")] public float PickupRange = 150f; // 拾取范围（像素）

        /// <summary>隔空抓取（BuildThrow_B_009）：>0 时拾取（含高亮）以**瞄准点（鼠标指针世界坐标）**为目标——
        /// 抓取瞄准点该半径内最近一件；瞄准点附近没有可拾取物时回落常规拾取。
        /// 由卡效果在 OnApply 置位、OnRemoved 清零（0 = 关闭，行为与未持卡完全一致）。</summary>
        public float AimInteractRadius { get; set; } = 0f;
        public int PendingThrowFrame { get; set; } = -1;

        private GameActor? _actor;
        private Area2D? _interactionArea;

        public override void _Ready()
        {
            base._Ready();

            // 只绑定所属角色，不能在没有父角色时借用场景中另一个玩家。
            for (Node? parent = GetParent(); parent != null; parent = parent.GetParent())
                if (parent is GameActor actor)
                {
                    _actor = actor;
                    break;
                }

            if (_actor == null)
            {
                GameLogger.Error(nameof(PlayerItemInteractionComponent), $"{Name} 未能找到 GameActor（父节点: {GetParent()?.Name ?? "null"}, Owner: {GetOwner()?.Name ?? "null"}）。");
            }
            else
            {
                GD.Print($"[{Name}] Actor 初始化成功: {_actor.Name}");
            }

            // 查找 InventoryComponent（优先使用 Export 属性，然后是节点查找）
            if (InventoryComponent == null)
            {
                InventoryComponent = GetNodeOrNull<PlayerInventoryComponent>("Inventory");
            }
            
            if (InventoryComponent == null && _actor != null)
            {
                InventoryComponent = _actor.GetNodeOrNull<PlayerInventoryComponent>("Inventory");
            }
            
            if (InventoryComponent == null)
            {
                InventoryComponent = FindChildComponent<PlayerInventoryComponent>(GetParent());
            }

            if (InventoryComponent == null)
            {
                GameLogger.Error(nameof(PlayerItemInteractionComponent), $"{Name} 未能找到 PlayerInventoryComponent。");
            }
            else
            {
                GD.Print($"[{Name}] InventoryComponent 初始化成功: {InventoryComponent.Name}");
            }

            // 尝试解析互动区域
            ResolveInteractionArea();

            SetProcess(true);
        }
        
        private void ResolveInteractionArea()
        {
            if (InteractionAreaPath == null || InteractionAreaPath.IsEmpty) return;
            _interactionArea = GetNodeOrNull<Area2D>(InteractionAreaPath);
            if (_interactionArea == null || _actor?.IsAncestorOf(_interactionArea) != true)
            {
                _interactionArea = null;
                GameLogger.Warn(nameof(PlayerItemInteractionComponent), $"{Name}: 指定的拾取区域无效，已停用近身拾取。");
            }
        }

        public override void _Process(double delta)
        {
            base._Process(delta);
            if (!EnableInput || InventoryComponent?.Backpack == null)
            {
                ShowPickupTarget(null);
                return;
            }

            var player = _actor as SamplePlayer;

            if (player != null && player.WasActionLongPressTriggered("place") && CanPerformItemAction())
            {
                TryPlaceHeldItem();
            }

            if ((_actor is SamplePlayer sp && sp.IsActionJustPressedArbitrated("throw")) && CanPerformItemAction())
            {
                TryHandleDrop(DropDisposition.Throw);
            }

            if ((_actor is SamplePlayer sp2 && sp2.IsActionJustPressedArbitrated("item_select_right")) && CanSwitchEquipment())
            {
                InventoryComponent?.SelectNextBackpackSlot();
            }

            if ((_actor is SamplePlayer sp3 && sp3.IsActionJustPressedArbitrated("item_select_left")) && CanSwitchEquipment())
            {
                InventoryComponent?.SelectPreviousBackpackSlot();
            }

            if (_actor is SamplePlayer sp4 && sp4.IsActionJustPressedArbitrated("item_use"))
            {
                TryUseSelectedItem();
            }

            if (player != null && player.WasActionShortPressed("take_up"))
                TryRequestPickup();
            else
                ShowPickupTarget(GetPickupMode() != PickupMode.Blocked ? FindPickupTarget() : null);
        }

        private void ShowPickupTarget(PickupTarget? target)
        {
            RigidBodyWorldItemEntity.CurrentHighlightedEntity = target?.Node as RigidBodyWorldItemEntity;
            WorldItemEntity.CurrentHighlightedEntity = target?.Node as WorldItemEntity;
            HighlightFallback(target?.Provider);
        }

        private IFallbackPickup? _highlightedFallback;

        public override void _ExitTree() => ShowPickupTarget(null);

        private void HighlightFallback(IFallbackPickup? next)
        {
            if (_highlightedFallback == next) return;
            if (_highlightedFallback is Node node && IsInstanceValid(node))
                _highlightedFallback.HighlightPickup(false);
            _highlightedFallback = next;
            next?.HighlightPickup(true);
        }

        // 只检查两者连线上的实体障碍。跳过角色及物品后继续查找其后方的墙。
        private static bool PickupBlocked(GameActor actor, Node2D target)
        {
            if (actor.GlobalPosition.IsEqualApprox(target.GlobalPosition)) return false;
            var space = actor.GetWorld2D().DirectSpaceState;
            var exclude = new Godot.Collections.Array<Rid> { actor.GetRid() };
            using var ray = PhysicsRayQueryParameters2D.Create(actor.GlobalPosition, target.GlobalPosition, actor.CollisionMask);
            ray.HitFromInside = true;
            while (true)
            {
                ray.Exclude = exclude;
                var hit = space.IntersectRay(ray);
                if (hit.Count == 0) return false;
                var node = hit["collider"].AsGodotObject() as Node;
                while (node != null && node != target && node is not (GameActor or IWorldItemEntity or PickupProperty))
                    node = node.GetParent();
                if (node == null) return true;
                exclude.Add(hit["rid"].AsRid());
            }
        }

        internal bool TryPlaceHeldItem() => TryHandleDrop(DropDisposition.Place);

        internal void DropFurnitureOnHit(SamplePlayer player)
        {
            if (_actor != player || InventoryComponent != player.InventoryComponent ||
                InventoryComponent?.FurnitureSlotStack is not { IsEmpty: false, Binding: null, Item.IsFurniture: true })
                return;

            var origin = player.GlobalPosition;
            float? heldY = HoldingAttachment?.TryGetAttackAnchorGlobalPosition(out var anchor) == true ? anchor.Y : null;
            var modifiers = player.GetThrowableModifiers();
            if (!InventoryComponent.TryExtractFromFurnitureSlot(1, out var stack, player) || stack == null) return;
            PendingThrowFrame = -1;
            ClearThrowVisual();

            // 碰撞回调中不能挂载新物理体。槽位和减速立即解除，实体在本帧安全时点生成，触地才命中。
            var scene = GetTree().CurrentScene;
            void Release()
            {
                if (!WorldInteractionFocus.Valid(this) || !WorldInteractionFocus.Valid(player)
                    || GetTree().CurrentScene != scene || !WorldInteractionFocus.Valid(InventoryComponent)) return;
                var entity = SpawnDroppedItem(stack, origin, placed: false);
                if (entity is RigidBodyWorldItemEntity dropped)
                {
                    dropped.Modifiers = modifiers;
                    dropped.ThrowCountUsed++;
                    // 重物与玩家同处一行，落下时让玩家的受击和闪避姿势保持可见。
                    dropped.ZIndex = player.ZIndex - 1;
                    dropped.DropOnHit(origin, heldY);
                    if (!dropped.IsQueuedForDeletion()) PieceThrown?.Invoke(dropped);
                }
                else (entity as Node)?.QueueFree();
                InventoryComponent.NotifyItemRemoved(stack.Item.ItemId);
            }
            if (Engine.IsInPhysicsFrame())
                Callable.From(Release).CallDeferred();
            else Release();
        }

        public bool TryTriggerThrowAfterAnimation()
        {
            bool result = TryHandleDrop(DropDisposition.Throw, skipAnimation: true);
            if (result) ClearThrowVisual();
            return result;
        }

        private void ClearThrowVisual()
        {
            // 抑制后摇中因回落到快捷栏而重新举起武器。
            HoldingAttachment?.SetThrowInProgress(false);
            HoldingAttachment?.ClearHeldVisual();
        }

        private bool TryHandleDrop(DropDisposition disposition)
        {
            return TryHandleDrop(disposition, skipAnimation: false);
        }

        private bool TryHandleDrop(DropDisposition disposition, bool skipAnimation)
        {
            if (InventoryComponent == null)
            {
                GD.PrintErr($"[PlayerItemInteractionComponent] TryHandleDrop 失败: InventoryComponent 为 null");
                return false;
            }

            var selectedStack = InventoryComponent.GetSelectedQuickBarStack();
            if (selectedStack == null || selectedStack.IsEmpty || selectedStack.Item.ItemId == "empty_item")
                return false;

            if (!skipAnimation && disposition == DropDisposition.Throw)
            {
                if (TryTriggerThrowState())
                    return false;
                return TryHandleDrop(disposition, skipAnimation: true);
            }

            bool isThrowWeapon = disposition == DropDisposition.Throw && selectedStack.Item.IsThrowWeapon;
            if (isThrowWeapon && selectedStack.IsThrowOnCooldown)
                return false;

            if (disposition == DropDisposition.Place
                && selectedStack.Item.IsThrowable
                && selectedStack.Item.IsThrowWeapon
                && selectedStack.Item.PreventDropDuringCooldown
                && selectedStack.IsThrowOnCooldown)
                return false;

            InventoryItemStack extracted;
            bool extractedFromInventory;
            float savedCd = selectedStack.ThrowCooldownRemaining;

            var binding = selectedStack.Binding;
            if (binding != null)
            {
                if (_actor == null || InventoryComponent.FurnitureSlotStack != selectedStack) return false;
                if (disposition == DropDisposition.Place)
                    return binding.TryPlace(_actor, ComputeDropPosition(disposition, null));
                // 临时家具由原实例接管，出手失败时保留原栈。
                extracted = selectedStack;
                extractedFromInventory = false;
            }
            else if (isThrowWeapon)
            {
                selectedStack.ThrowCooldownRemaining = selectedStack.Item.ThrowWeaponCooldown;
                // CD 开始：战斗武器解析变化（武器飞行中按空手处理，技能控制器切空手回退）
                InventoryComponent.NotifyCombatWeaponResolutionChanged();
                extracted = new InventoryItemStack(selectedStack.Item, 1);
                extractedFromInventory = false;
            }
            else
            {
                if (!InventoryComponent.TryExtractFromSelectedQuickBarSlot(selectedStack.Quantity, out var invExtracted, _actor)
                    || invExtracted == null || invExtracted.IsEmpty)
                    return false;
                extracted = invExtracted;
                extractedFromInventory = true;
            }

            var entity = SpawnDroppedItem(extracted, ComputeDropPosition(disposition, null), disposition == DropDisposition.Place);
            if (entity is Node2D entityNode)
            {
                entityNode.GlobalPosition = ComputeDropPosition(disposition, entityNode);
            }

            if (entity == null)
            {
                if (extractedFromInventory)
                    InventoryComponent.TryReturnStackToSelectedQuickBarSlot(extracted, out _);
                return false;
            }

            if (entity is RigidBodyWorldItemEntity re && savedCd > 0f)
                re.ThrowCooldownRemaining = savedCd;

            if (disposition == DropDisposition.Throw)
            {
                if (entity is RigidBodyWorldItemEntity rigidEntity)
                {
                    // 构筑修饰：投掷者实现 IThrowableModifierProvider 时携带其构筑对投掷参数的修饰
                    if (_actor is IThrowableModifierProvider modProvider)
                        rigidEntity.Modifiers = modProvider.GetThrowableModifiers();

                    rigidEntity.IsDisposableCopy = isThrowWeapon;
                    rigidEntity.ThrowHoldFrame = PendingThrowFrame;
                    PendingThrowFrame = -1;
                    rigidEntity.ThrowCountUsed++;
                }
                var impulse = GetFacingDirection() * ThrowImpulse;
                if (binding != null)
                {
                    if (entity is RigidBodyWorldItemEntity bound)
                    {
                        bound.Modifiers = binding.FilterModifiers(bound.Modifiers);
                        bound.ZIndex = extracted.Item.ThrowZIndex;
                        if (binding.TryLaunch(_actor!, bound, impulse)) return true;
                    }
                    (entity as Node)?.QueueFree();
                    return false;
                }
                entity.ApplyThrowImpulse(impulse);
                if (isThrowWeapon) ThrowWeaponLauncher.PlayRelease(_actor, extracted.Item);
                if (entity is RigidBodyWorldItemEntity thrownRigid)
                    PieceThrown?.Invoke(thrownRigid); // 出手瞬间钩子(A_008 分裂散射)
                if (entity is Node2D eNode)
                    eNode.ZIndex = extracted.Item.ThrowZIndex;
            }
            else if (entity is RigidBodyWorldItemEntity placed)
                placed.PlayPlacementSound();

            if (extractedFromInventory)
                InventoryComponent.NotifyItemRemoved(extracted.Item.ItemId);
            return true;
        }

        // 放置、主动投出和受击脱手共用来源与耐久。落地留场后才恢复脉冲组。
        private IWorldItemEntity? SpawnDroppedItem(InventoryItemStack stack, Vector2 position, bool placed)
        {
            var entity = WorldItemSpawner.SpawnFromStack(this, stack, position);
            if (entity == null) return null;
            entity.LastDroppedBy = _actor;
            if (entity is RigidBodyWorldItemEntity rigid)
                rigid.ThrowCountUsed = stack.RuntimeThrowCountUsed;
            if (entity is Node2D piece)
            {
                if (stack.RuntimeSourceTag == RigidBodyWorldItemEntity.ThrowCorePieceTag)
                {
                    piece.AddToGroup(RigidBodyWorldItemEntity.ThrowCorePieceIdentityTag);
                    if (stack.CoreSource != null) piece.SetMeta(RigidBodyWorldItemEntity.CoreSourceMeta, stack.CoreSource);
                    piece.SetMeta("throwcore_born_ms", Time.GetTicksMsec());
                    if (placed) piece.AddToGroup(RigidBodyWorldItemEntity.ThrowCorePieceTag);
                }
                if (stack.RuntimeIsThrowCoreCopy)
                {
                    piece.AddToGroup(RigidBodyWorldItemEntity.ThrowCoreCopyTag);
                    Kuros.Fx.PieceCopyGlitchDecorator.Apply(piece);
                }
            }
            return entity;
        }

        private bool TryUseSelectedItem()
        {
            if (InventoryComponent == null)
            {
                return false;
            }

            return InventoryComponent.TryConsumeSelectedItem(_actor);
        }

        private Vector2 ComputeDropPosition(DropDisposition disposition, Node2D? spawnedEntity)
        {
            var origin = _actor?.GlobalPosition ?? Vector2.Zero;
            var direction = GetFacingDirection();

            Vector2 baseOffset = disposition == DropDisposition.Throw ? ThrowOffset : DropOffset;
            float halfWidth = baseOffset.X;
            if (spawnedEntity != null)
            {
                var shape = GetPickableCollisionShape(spawnedEntity);
                if (shape != null)
                    halfWidth = GetCollisionHalfWidth(shape) + PlacementMargin + baseOffset.X;
            }

            return origin + new Vector2(direction.X * halfWidth, baseOffset.Y);
        }

        private enum PickupMode { Blocked, Animated, Immediate }

        private PickupMode GetPickupMode()
        {
            if (!PickupEnabled() || WorldInteractionFocus.Suspended(this)) return PickupMode.Blocked;
            return _actor!.StateMachine?.CurrentState switch
            {
                PlayerDashState => PickupMode.Immediate,
                PlayerIdleState or PlayerWalkState or PlayerRunState or PlayerIdleHoldingState or PlayerRunHoldingState
                    or MainCharacterIdleState or MainCharacterWalkState or MainCharacterRunState => PickupMode.Animated,
                _ => PickupMode.Blocked
            };
        }

        private bool PickupEnabled() => EnableInput && WorldInteractionFocus.Valid(this)
            && _actor is SamplePlayer player && WorldInteractionFocus.Valid(player)
            && !player.IsDeadOrDying && !player.IsDowned && !player.IsFalling && !player.InCompanionFlight
            && !player.SuppressInteractInput && !WorldInteractionFocus.Reserved(player)
            && WorldInteractionFocus.Valid(InventoryComponent) && InventoryComponent == player.InventoryComponent;

        internal bool TryRequestPickup()
        {
            ShowPickupTarget(null);
            var mode = GetPickupMode();
            if (mode == PickupMode.Blocked || FindPickupTarget() is not { } target) return false;

            // 只有闪避允许跳过动画。切换失败、缺少状态或重复按键均不得直接入手。
            if (mode == PickupMode.Immediate) return ApplyPickup(target);
            return WorldInteractionFocus.Valid(PickupState) && PickupState!.TryBegin(this, _actor!, target);
        }

        internal readonly record struct PickupTarget(Node2D Node, RoomScope2D? Room,
            IFallbackPickup? Provider = null, Vector2? Aim = null);

        internal bool CompletePickup(PlayerPickUpState state, PickupTarget target)
        {
            if (!PickupEnabled() || WorldInteractionFocus.Suspended(this)
                || PickupState != state || _actor!.StateMachine.CurrentState != state
                || !RoomScope2D.TryResolveMember(_actor, out var room) || room != target.Room
                || !IsEligible(target)) return false;
            return ApplyPickup(target);
        }

        private bool ApplyPickup(PickupTarget target)
        {
            return target.Provider != null ? target.Provider.TryPickup(_actor!)
                : ((IPlayerPickup)target.Node).TryPickupByActor(_actor!);
        }

        private bool CanPerformItemAction()
        {
            var currentState = _actor?.StateMachine?.CurrentState?.Name ?? string.Empty;
            if (currentState == "Attack" || currentState == "Throw")
            {
                return false;
            }
            return true;
        }

        private bool CanSwitchEquipment()
        {
            return CanPerformItemAction();
        }

        // 先选隔空抓取目标，再比较本地物品与同伴。同距时物品优先。
        private PickupTarget? FindPickupTarget()
        {
            if (!RoomScope2D.TryResolveMember(_actor!, out var room)) return null;
            PickupTarget? best = null;
            float distance = float.PositiveInfinity;

            void Consider(PickupTarget candidate)
            {
                float d = (candidate.Aim ?? _actor!.GlobalPosition).DistanceSquaredTo(candidate.Node.GlobalPosition);
                if (d >= distance || !IsEligible(candidate)) return;
                best = candidate;
                distance = d;
            }

            if (AimInteractRadius > 0 && TryResolveAimWorldPoint(out var aim))
            {
                foreach (var node in GetTree().GetNodesInGroup("pickables"))
                    if (node is Node2D item && item is IPlayerPickup
                        && aim.DistanceSquaredTo(item.GlobalPosition) <= AimInteractRadius * AimInteractRadius)
                        Consider(new(item, room, Aim: aim));
                if (best != null) return best;
            }

            if (WorldInteractionFocus.Valid(_interactionArea) && _interactionArea!.Monitoring)
            {
                foreach (var area in _interactionArea.GetOverlappingAreas())
                {
                    for (var parent = area.GetParent(); parent != null; parent = parent.GetParent())
                    {
                        if (parent is not IPlayerPickup pickup) continue;
                        if (pickup.PickupArea == area && parent is Node2D item)
                            Consider(new(item, room));
                        break;
                    }
                }
            }
            else if (InteractionAreaPath == null || InteractionAreaPath.IsEmpty)
            {
                foreach (var node in GetTree().GetNodesInGroup("pickables"))
                    if (node is Node2D item && item is IPlayerPickup
                        && item.GlobalPosition.DistanceSquaredTo(_actor!.GlobalPosition) <= PickupRange * PickupRange)
                        Consider(new(item, room));
            }

            if (!InventoryComponent!.HasFurnitureItem && GetTree().HasGroup(IFallbackPickup.Group))
                foreach (var node in GetTree().GetNodesInGroup(IFallbackPickup.Group))
                    if (node is IFallbackPickup provider && provider.PickupTarget(_actor!) is { } companion)
                        Consider(new(companion, room, provider));
            return best;
        }

        // 提交时只复核原目标，不再按距离改选。隔空抓取使用按下时的瞄准点。
        private bool IsEligible(PickupTarget target)
        {
            var node = target.Node;
            if (!WorldInteractionFocus.Valid(node) || !node.IsVisibleInTree() || !node.CanProcess()
                || node.GetWorld2D() != _actor!.GetWorld2D()
                || !RoomScope2D.TryResolveMember(node, out var room) || room != target.Room) return false;

            if (target.Provider is { } provider)
                return provider is Node source && WorldInteractionFocus.Valid(source)
                    && source.IsInGroup(IFallbackPickup.Group) && !InventoryComponent!.HasFurnitureItem
                    && provider.PickupTarget(_actor) == node
                    && (node.GlobalPosition.DistanceSquaredTo(_actor.GlobalPosition) <= PickupRange * PickupRange
                        || WorldInteractionFocus.Valid(_interactionArea)
                            && WorldActionInteractable.ContainsPoint(_interactionArea!, node.GlobalPosition))
                    && !PickupBlocked(_actor, node);

            if (node is not IPlayerPickup item || !item.CanPickupByActor(_actor)) return false;
            if (target.Aim is Vector2 aim)
            {
                if (AimInteractRadius <= 0 || aim.DistanceSquaredTo(node.GlobalPosition) > AimInteractRadius * AimInteractRadius)
                    return false;
            }
            else if (InteractionAreaPath != null && !InteractionAreaPath.IsEmpty)
            {
                var area = item.PickupArea;
                if (!WorldInteractionFocus.Valid(_interactionArea) || !_interactionArea!.Monitoring
                    || !_actor.IsAncestorOf(_interactionArea) || !WorldInteractionFocus.Valid(area)
                    || !node.IsAncestorOf(area!) || !_interactionArea.OverlapsArea(area!)) return false;
            }
            else if (_actor.GlobalPosition.DistanceSquaredTo(node.GlobalPosition) > PickupRange * PickupRange)
                return false;

            return !IsBlockedByOtherItem(node, room);
        }

        /// <summary>瞄准点世界坐标：优先 A_010 的 AimPointResolver（设备无关：鼠标/手柄/键盘回退，
        /// 且不会因本卡而创建它）；未装解析器时直接用鼠标世界坐标。</summary>
        private bool TryResolveAimWorldPoint(out Vector2 point)
        {
            point = Vector2.Zero;
            if (_actor == null || !GodotObject.IsInstanceValid(_actor)) return false;

            var resolver = AimPointResolver.Find(_actor);
            if (resolver != null && GodotObject.IsInstanceValid(resolver))
                return resolver.TryGetAimWorldPoint(out point);

            point = Kuros.Companions.P2CommandController.AimWorld(_actor);
            return true;
        }
        
        /// <summary>
        /// 从 CollisionShape2D 提取 X 轴半宽（用于放置偏移计算）。
        /// </summary>
        private static float GetCollisionHalfWidth(CollisionShape2D shape)
        {
            if (shape?.Shape == null) return 32f;
            if (shape.Shape is RectangleShape2D rect) return rect.Size.X * 0.5f;
            if (shape.Shape is CircleShape2D circle) return circle.Radius;
            return 32f;
        }

        private static bool AreCollisionShapesOverlapping(CollisionShape2D shapeA, CollisionShape2D shapeB)
        {
            if (shapeA.Shape == null || shapeB.Shape == null)
                return false;

            var aabbA = shapeA.GlobalTransform * shapeA.Shape.GetRect();
            var aabbB = shapeB.GlobalTransform * shapeB.Shape.GetRect();
            return aabbA.Intersects(aabbB, true);
        }

        /// <summary>遮挡判定（叠层拾取）：家具类候选若被"Y 更大（更靠前）"且形状重叠的另一件家具压住,
        /// 则不参与高亮/拾取——模拟"先拿桌子上的苹果,而不是先拿桌子"。仅家具参与（武器无 StaticBody2D）；
        /// 形状用**拿取判定区**（CollisionArea）而非 StaticBody2D 底座：底座是导航用的大盒子,
        /// 相邻两件仅一个角相碰就会互相遮挡,叠层意图被误伤。</summary>
        private static bool IsBlockedByOtherItem(Node2D candidate, RoomScope2D? room)
        {
            if (!IsFurnitureItem(candidate))
                return false;

            var candidateShape = GetOcclusionShape(candidate);
            if (candidateShape == null) return false;

            float candidateY = candidate.GlobalPosition.Y;

            foreach (var entry in candidate.GetTree().GetNodesInGroup("world_items"))
            {
                if (entry is not Node2D other || other == candidate || !IsFurnitureItem(other)
                    || other.IsQueuedForDeletion() || !other.IsVisibleInTree() || other.GetWorld2D() != candidate.GetWorld2D()
                    || other is RigidBodyWorldItemEntity { IsPickupAvailable: false }
                    || other is WorldItemEntity { IsPickupAvailable: false }
                    || Kuros.Systems.Loot.LootDropMotion.IsInFlight(other)) continue;

                var otherShape = GetOcclusionShape(other);
                if (otherShape == null) continue;

                // 只检查 Y 轴在 candidate 之下的物品（更靠前）
                if (other.GlobalPosition.Y <= candidateY) continue;

                if (AreCollisionShapesOverlapping(candidateShape, otherShape)
                    && RoomScope2D.TryResolveMember(other, out var otherRoom) && otherRoom == room)
                    return true;
            }

            return false;
        }

        /// <summary>遮挡判定专用形状：拿取判定区（CollisionArea）的形状——精确表达"可拿取的那一层"；
        /// 缺拿取区时回退实体底座（StaticBody2D），再回退物品触发区。
        /// 与 <see cref="GetPickableCollisionShape"/> 分开：后者供放置落点计算用（需按物理底座留出间距）。</summary>
        private static CollisionShape2D? GetOcclusionShape(Node2D pickable)
        {
            if (pickable is RigidBodyWorldItemEntity rigidItem)
            {
                var grabArea = rigidItem.GrabArea;
                if (grabArea != null)
                {
                    var grabShape = FindFirstShape(grabArea);
                    if (grabShape != null) return grabShape;
                }
                var parent = grabArea?.GetParent();
                return parent?.GetNodeOrNull<CollisionShape2D>("StaticBody2D/CollisionShape2D");
            }
            return GetPickableCollisionShape(pickable);
        }

        /// <summary>区域内首个可用碰撞形状（子节点命名不统一时的兜底：先找默认名 CollisionShape2D）。</summary>
        private static CollisionShape2D? FindFirstShape(Node area)
        {
            var named = area.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
            if (named?.Shape != null) return named;
            foreach (var child in area.GetChildren())
            {
                if (child is CollisionShape2D cs && cs.Shape != null)
                    return cs;
            }
            return null;
        }

        /// <summary>
        /// 判断是否为家具类物品（一次性的投掷物，非投掷武器）。
        /// 只有家具有 StaticBody2D 碰撞体，武器没有，需要区分处理。
        /// </summary>
        private static bool IsFurnitureItem(Node2D pickable)
        {
            ItemDefinition? def = null;
            if (pickable is WorldItemEntity worldItem)
                def = worldItem.ItemDefinition;
            else if (pickable is RigidBodyWorldItemEntity rigidItem)
                def = rigidItem.ItemDefinition;

            return def != null && def.IsThrowable && !def.IsThrowWeapon;
        }

        /// <summary>
        /// 获取可拾取物品的物理底座形状（放置落点计算用：按底座宽度留出与玩家的间距）。
        /// RigidBodyWorldItemEntity 使用 StaticBody2D 的碰撞形状（导航底座，比视觉大），
        /// WorldItemEntity/PickupProperty 使用 TriggerArea 的碰撞形状。
        /// 遮挡判定不要用这个（底座过大会误判叠层）——见 <see cref="GetOcclusionShape"/>。
        /// </summary>
        private static CollisionShape2D? GetPickableCollisionShape(Node2D pickable)
        {
            if (pickable is RigidBodyWorldItemEntity rigidItem)
            {
                var grabArea = rigidItem.GrabArea;
                if (grabArea == null) return null;
                // 从 GrabArea 路径推导 StaticBody2D 的位置：同级 StaticBody2D
                var parent = grabArea.GetParent();
                if (parent != null)
                    return parent.GetNodeOrNull<CollisionShape2D>("StaticBody2D/CollisionShape2D");
                return null;
            }
            if (pickable is WorldItemEntity worldItem)
                return worldItem.TriggerArea?.GetNodeOrNull<CollisionShape2D>("CollisionShape2D");
            if (pickable is PickupProperty { PickupArea: { } area })
                return FindFirstShape(area);
            return null;
        }

        private Vector2 GetFacingDirection()
        {
            if (_actor == null)
            {
                return Vector2.Right;
            }

            return _actor.FacingRight ? Vector2.Right : Vector2.Left;
        }

        private bool TryTriggerThrowState()
        {
            if (_actor?.StateMachine == null)
            {
                GD.PrintErr($"[PlayerItemInteractionComponent] TryTriggerThrowState 失败: StateMachine 为 null (_actor={_actor?.Name ?? "null"})");
                return false;
            }

            if (!_actor.StateMachine.HasState(ThrowStateName))
            {
                GD.PrintErr($"[PlayerItemInteractionComponent] TryTriggerThrowState 失败: StateMachine 中不存在 '{ThrowStateName}' 状态");
                return false;
            }

            _actor.StateMachine.ChangeState(ThrowStateName);
            return true;
        }

        private static T? FindChildComponent<T>(Node? root) where T : Node
        {
            if (root == null)
            {
                return null;
            }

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
