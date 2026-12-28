using Godot;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Core.Effects;

namespace Kuros.Builds.Throw
{
    /// <summary>
    /// 进程锁定（BuildThrow_B_005）：持有投掷道具(holding)期间获得霸体状态与伤害减免。
    /// 霸体 = ForcedMovement|Stun 免疫 + IgnoreHitStateOnDamage(受击不进入硬直,同时抑制击退标记,
    /// 与 MachineGearJointEffect 同模式);减伤 = IncomingDamageMultiplier 按层压缩(层1 15%/层2 30%)。
    /// 持有判定 = 家具槽或当前快捷栏选中物为投掷物且未在投掷冷却(与 IdleHolding/RunHolding 同源)。
    /// 原值暂存,离手/效果移除时还原。
    /// </summary>
    [GlobalClass]
    public partial class ThrowProcessLockEffect : ActorEffect
    {
        /// <summary>各层伤害减免百分比(B_005 注入 [15, 30])。</summary>
        [Export] public float[] TierValues { get; set; } = { 15f, 30f };

        private int _tier = 1;
        private bool _applied;
        private PlayerInventoryComponent? _inventory;
        private ImmunityFlags _storedImmunities;
        private bool _storedIgnoreHitState;
        private float _storedDamageMultiplier = 1f;

        protected override void OnApply() => RefreshHolding();

        protected override void OnStackRefreshed()
        {
            _tier = Mathf.Min(_tier + 1, TierValues.Length);
            // 持有时升级:立即按新层重算减伤
            if (_applied && IsInstanceValid(Actor))
                Actor.IncomingDamageMultiplier = _storedDamageMultiplier * ReductionFactor;
        }

        // 家具入槽和离手必须在同帧生效。保留轮询处理快捷栏切换、武器冷却和背包晚于效果就绪。
        protected override void OnTick(double delta) => RefreshHolding();

        private void RefreshHolding()
        {
            if (!IsInstanceValid(Actor) || !IsInsideTree() || IsQueuedForDeletion()) return;

            var inventory = (Actor as SamplePlayer)?.InventoryComponent;
            BindInventory(IsInstanceValid(inventory) && inventory!.IsInsideTree() && !inventory.IsQueuedForDeletion()
                ? inventory : null);

            // 与 PlayerState 使用同一持物判定，GetSelectedQuickBarStack 已优先返回家具。
            if (_inventory?.GetSelectedQuickBarStack() is
                { IsEmpty: false, IsThrowOnCooldown: false, Item.IsThrowable: true })
                Apply();
            else
                Restore();
        }

        private void BindInventory(PlayerInventoryComponent? inventory)
        {
            if (ReferenceEquals(_inventory, inventory)) return;
            if (_inventory != null) _inventory.FurnitureSlotChanged -= RefreshHolding;
            _inventory = inventory;
            if (_inventory != null) _inventory.FurnitureSlotChanged += RefreshHolding;
        }

        /// <summary>当前减伤倍率(1 = 无减免)。</summary>
        private float ReductionFactor
        {
            get
            {
                if (TierValues.Length == 0) return 1f;
                float percent = TierValues[Mathf.Clamp(_tier, 1, TierValues.Length) - 1];
                return 1f - Mathf.Clamp(percent, 0f, 100f) / 100f;
            }
        }

        private void Apply()
        {
            if (_applied) return;
            _storedImmunities = Actor.ActiveImmunities;
            _storedIgnoreHitState = Actor.IgnoreHitStateOnDamage;
            _storedDamageMultiplier = Actor.IncomingDamageMultiplier;
            Actor.ActiveImmunities |= ImmunityFlags.ForcedMovement | ImmunityFlags.Stun;
            Actor.IgnoreHitStateOnDamage = true;
            Actor.IncomingDamageMultiplier = _storedDamageMultiplier * ReductionFactor;
            _applied = true;
        }

        private void Restore()
        {
            if (!_applied || !IsInstanceValid(Actor)) return;
            Actor.ActiveImmunities = _storedImmunities;
            Actor.IgnoreHitStateOnDamage = _storedIgnoreHitState;
            Actor.IncomingDamageMultiplier = _storedDamageMultiplier;
            _applied = false;
        }

        public override void OnRemoved()
        {
            BindInventory(null);
            Restore(); // 效果被移除(死亡清理/换核心)时兜底还原
            base.OnRemoved();
        }
    }
}
