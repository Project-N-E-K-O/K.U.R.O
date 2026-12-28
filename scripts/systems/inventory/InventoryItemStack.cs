using System;
using System.Collections.Generic;
using Godot;
using Kuros.Core;
using Kuros.Items;
using Kuros.Items.Attributes;
using Kuros.Items.Durability;
using Kuros.Items.Effects;

namespace Kuros.Systems.Inventory
{
    internal enum FurnitureTransformState { Unchecked, StayFurniture, Transforming }

    /// <summary>
    /// 表示背包中的一组同类物品。
    /// </summary>
    public class InventoryItemStack
    {
        public ItemDefinition Item { get; }
        public int Quantity { get; private set; }
        public ItemDurabilityState? DurabilityState { get; }

        public bool IsFull => Quantity >= Item.MaxStackSize;
        public bool IsEmpty => Quantity <= 0;
        public float ThrowCooldownRemaining { get; set; }
        public bool IsThrowOnCooldown => ThrowCooldownRemaining > 0f;
        internal IBoundFurniture? Binding { get; init; }
        internal Kuros.Items.World.FurnitureIssue? Issue { get; set; }
        /// <summary>运行期来源标记(跨拾取携带的生成身份,如"投掷核心件");放置出口消费后清除。</summary>
        public string? RuntimeSourceTag { get; set; }
        public string? CoreSource { get; set; }
        /// <summary>是否投掷核心的 A_007 复制件(跨拾取携带;重新生成时恢复乱码滤镜与复制身份)。</summary>
        public bool RuntimeIsThrowCoreCopy { get; set; }
        /// <summary>投掷耐久已用次数（B_006 对象撤回）：随件跨"拾取→放置→投掷"传递——
        /// 出手时 +1 并带到实体，落地保留/拾取时带回栈；达到卡上限后落地即销毁。
        /// 存"已用"而非"剩余"：卡上限改动时已有件无需迁移。</summary>
        public int RuntimeThrowCountUsed { get; set; }
        /// <summary>属于单件家具。靠近判定失败后，拾取和重新生成都不能再次判定。</summary>
        internal FurnitureTransformState TransformState { get; set; }
        private readonly Dictionary<string, float> _runtimeAttributeAdditions = new(StringComparer.OrdinalIgnoreCase);

        public InventoryItemStack(ItemDefinition item, int quantity)
        {
            Item = item;
            Quantity = Math.Max(0, quantity);
            if (item.DurabilityConfig != null)
            {
                DurabilityState = new ItemDurabilityState(item.DurabilityConfig);
            }
        }

        /// <summary>
        /// 复制构造：完整克隆堆叠状态（含投掷冷却、耐久、运行时属性）——
        /// 用于槽位换位/移动等整体搬迁场景，避免运行时状态（如投掷武器 CD）丢失。
        /// 拆分请用 <see cref="Split"/>（不复制运行时属性与 CD，保持"新堆叠全新"语义）。
        /// </summary>
        public InventoryItemStack(InventoryItemStack other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Item = other.Item;
            Quantity = other.Quantity;
            ThrowCooldownRemaining = other.ThrowCooldownRemaining;
            RuntimeSourceTag = other.RuntimeSourceTag;
            CoreSource = other.CoreSource;
            RuntimeIsThrowCoreCopy = other.RuntimeIsThrowCoreCopy;
            RuntimeThrowCountUsed = other.RuntimeThrowCountUsed;
            TransformState = other.TransformState;
            Issue = other.Issue;
            if (other.DurabilityState != null)
            {
                DurabilityState = new ItemDurabilityState(other.DurabilityState.Config);
                DurabilityState.Reset();
                DurabilityState.ApplyDamage(other.DurabilityState.Config.MaxDurability - other.DurabilityState.CurrentDurability);
            }
            if (other._runtimeAttributeAdditions.Count > 0)
            {
                foreach (var kv in other._runtimeAttributeAdditions)
                    _runtimeAttributeAdditions[kv.Key] = kv.Value;
            }
        }

        public int Add(int amount)
        {
            if (amount <= 0) return 0;

            int space = Item.MaxStackSize - Quantity;
            int added = Math.Clamp(amount, 0, space);
            Quantity += added;
            return added;
        }

        public int Remove(int amount)
        {
            if (amount <= 0) return 0;

            int removed = Math.Clamp(amount, 0, Quantity);
            Quantity -= removed;
            return removed;
        }

        public InventoryItemStack Split(int amount)
        {
            int removed = Remove(amount);
            var newStack = new InventoryItemStack(Item, removed);
            if (DurabilityState != null && newStack.DurabilityState != null)
            {
                int durabilityPerUnit = DurabilityState.CurrentDurability;
                newStack.DurabilityState.Reset();
                newStack.DurabilityState.ApplyDamage(DurabilityState.Config.MaxDurability - durabilityPerUnit);
            }
            // Runtime 属性视为当前堆叠的“单体武器强化”状态，不在分堆时复制，
            // 以避免一份强化被重复克隆到多个堆叠。若未来需要更复杂的拆分逻辑，可在此处细化。
            return newStack;
        }

        public bool CanMerge(ItemDefinition other) => other == Item;

        public bool TryGetAttribute(string attributeId, out ResolvedItemAttribute attribute)
        {
            attribute = ResolvedItemAttribute.Empty;
            if (string.IsNullOrWhiteSpace(attributeId))
            {
                return false;
            }

            bool hasBase = Item.TryResolveAttribute(attributeId, Quantity, out var baseAttribute) && baseAttribute.IsValid;
            float runtimeBonus = GetRuntimeAttributeValue(attributeId, 0f);

            bool hasRuntime = !Mathf.IsZeroApprox(runtimeBonus);

            if (!hasBase && !hasRuntime)
            {
                return false;
            }

            if (!hasBase && hasRuntime)
            {
                attribute = new ResolvedItemAttribute(attributeId, runtimeBonus, ItemAttributeOperation.Add);
                return true;
            }

            if (hasBase && !hasRuntime)
            {
                attribute = baseAttribute;
                return true;
            }

            float combinedValue = baseAttribute.Value + runtimeBonus;
            attribute = new ResolvedItemAttribute(attributeId, combinedValue, baseAttribute.Operation);
            return true;
        }

        public float GetAttributeValue(string attributeId, float defaultValue = 0f)
        {
            return TryGetAttribute(attributeId, out var attribute) ? attribute.Value : defaultValue;
        }

        public IEnumerable<ResolvedItemAttribute> GetAllAttributes()
        {
            foreach (var attributeValue in Item.GetAttributeValues())
            {
                var resolved = attributeValue.Resolve(Quantity);
                if (resolved.IsValid)
                {
                    yield return resolved;
                }
            }

            foreach (var pair in _runtimeAttributeAdditions)
            {
                if (Mathf.IsZeroApprox(pair.Value)) continue;
                yield return new ResolvedItemAttribute(pair.Key, pair.Value, ItemAttributeOperation.Add);
            }
        }

        public bool HasTag(string tagId) => Item.HasTag(tagId);

        public bool HasAnyTag(IEnumerable<string> tagIds) => Item.HasAnyTag(tagIds);

        public IReadOnlyCollection<string> GetTags() => Item.GetTags();

        public bool HasDurability => DurabilityState != null;

        public bool ApplyDurabilityDamage(int amount, GameActor? owner = null, bool triggerEffects = true)
        {
            if (DurabilityState == null) return false;
            bool broke = DurabilityState.ApplyDamage(amount);
            if (broke && triggerEffects && owner != null)
            {
                Item.ApplyEffects(owner, ItemEffectTrigger.OnBreak);
            }
            return broke;
        }

        public void ApplyEquipEffects(GameActor owner)
        {
            Item.ApplyEffects(owner, ItemEffectTrigger.OnEquip);
        }

        public void RepairDurability(int amount)
        {
            DurabilityState?.Repair(amount);
        }

        public float GetRuntimeAttributeValue(string attributeId, float defaultValue = 0f)
        {
            if (string.IsNullOrWhiteSpace(attributeId)) return defaultValue;
            return _runtimeAttributeAdditions.TryGetValue(attributeId, out var value) ? value : defaultValue;
        }

        public float AddRuntimeAttributeValue(string attributeId, float delta)
        {
            if (string.IsNullOrWhiteSpace(attributeId) || Mathf.IsZeroApprox(delta))
            {
                return GetRuntimeAttributeValue(attributeId, 0f);
            }

            float updated = GetRuntimeAttributeValue(attributeId, 0f) + delta;
            SetRuntimeAttributeValue(attributeId, updated);
            return updated;
        }

        public float SetRuntimeAttributeValue(string attributeId, float value)
        {
            if (string.IsNullOrWhiteSpace(attributeId))
            {
                return 0f;
            }

            if (Mathf.IsZeroApprox(value))
            {
                _runtimeAttributeAdditions.Remove(attributeId);
                return 0f;
            }

            _runtimeAttributeAdditions[attributeId] = value;
            return value;
        }

        public void ClearRuntimeAttribute(string attributeId)
        {
            if (string.IsNullOrWhiteSpace(attributeId)) return;
            _runtimeAttributeAdditions.Remove(attributeId);
        }

        public void ClearAllRuntimeAttributes()
        {
            _runtimeAttributeAdditions.Clear();
        }

    }
}

