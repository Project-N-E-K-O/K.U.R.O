using System.Collections.Generic;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Managers;
using Kuros.Systems.Inventory;
using Kuros.Core.Interactions;
using Kuros.UI;

namespace Kuros.Systems.Shop;

/// <summary>本房商品聚焦与资格缓存。状态变化只标记失效，成交仍由购买服务复查。</summary>
public partial class ShopRoomDisplay : Node2D
{
    [Export] public NodePath InventoryPath { get; set; } = new("../ShopInventory");
    [Export] public Godot.Collections.Array<NodePath> SlotPaths { get; set; } = new();
    [Export] public PackedScene? ProductScene { get; set; }
    [Export(PropertyHint.Range, "50,1000,10")] public float InteractionRadius { get; set; } = 300;
    [Export] public string ActionName { get; set; } = "interact";
    private readonly List<ShopProductDisplay> _products = new();
    public IReadOnlyList<ShopProductDisplay> Products => _products;
    public ShopProductDisplay? FocusedProduct { get; private set; }
    public bool CanPurchaseFocused { get; private set; }
    public string PurchaseLockReason { get; private set; } = "";
    /// <summary>只读诊断计数，用于确认静止查看时不会每帧执行奖励条件检查。</summary>
    public int EligibilityCheckCount { get; private set; }
    private PanelContainer _panel = null!;
    private Label _name = null!, _description = null!, _prompt = null!, _status = null!;
    private SamplePlayer? _player;
    private BuildSelectionManager? _build;
    private GameSettingsManager? _settings;
    private PlayerInventoryComponent? _inventory;
    private InventoryContainer? _backpack, _quickBar;
    private bool _eligibilityDirty = true, _paymentDirty = true, _infoDirty = true;
    private bool _rewardAvailable;
    private string _rewardReason = "";
    private float _messageTime;
    private int _lastScore;
    private (int Limit, int Slots, int Reserved, int Selected, bool ReserveFirst, int ContainerSlots) _capacityStamp;

    public override void _Ready()
    {
        _panel = GetNode<PanelContainer>("Overlay/Info");
        _name = _panel.GetNode<Label>("Margin/Rows/Name");
        _description = _panel.GetNode<Label>("Margin/Rows/Description");
        _prompt = _panel.GetNode<Label>("Margin/Rows/Prompt");
        Kuros.UI.KeyHintPresenter.Attach(_prompt, actionName: ActionName);
        _status = _panel.GetNode<Label>("Margin/Rows/Status");
        _panel.Hide();
        AddToGroup(WorldInteractionFocus.Group);
        InteractionBubblePresenter.Ensure(this);
        var inventory = GetNodeOrNull<ShopInventoryController>(InventoryPath);
        if (inventory == null || ProductScene == null)
        { GD.PushWarning($"[ShopRoomDisplay] {GetPath()} 缺少库存或商品展示场景。"); SetProcess(false); return; }
        inventory.Initialize();
        int count = Mathf.Min(inventory.Offers.Count, SlotPaths.Count);
        for (int i = 0; i < count; i++)
        {
            if (GetNodeOrNull<Node2D>(SlotPaths[i]) is not { } slot)
            { GD.PushWarning($"[ShopRoomDisplay] 商品插槽不存在：{SlotPaths[i]}"); continue; }
            var display = ProductScene.Instantiate<ShopProductDisplay>();
            slot.AddChild(display);
            display.Bind(inventory.Offers[i]);
            display.Offer.StockChanged += OnStockChanged;
            _products.Add(display);
        }
        if (inventory.Offers.Count > SlotPaths.Count) GD.PushWarning("[ShopRoomDisplay] 商品数量超过插槽数量。");
    }

    public override void _Process(double delta)
    {
        BindSources();
        UpdateFocus(_player);
        if (_messageTime > 0)
        { _messageTime = Mathf.Max(0, _messageTime - (float)delta); if (_messageTime == 0) _infoDirty = true; }
        if (FocusedProduct == null || _player == null) return;
        RefreshInfo(_player);
    }

    private void BindSources()
    {
        var settings = GodotObject.IsInstanceValid(GameSettingsManager.Instance) ? GameSettingsManager.Instance : null;
        if (_settings != settings)
        {
            if (GodotObject.IsInstanceValid(_settings)) _settings!.InputBindingsChanged -= OnBindingsChanged;
            _settings = settings;
            if (_settings != null) _settings.InputBindingsChanged += OnBindingsChanged;
            OnBindingsChanged();
        }
        if (!GodotObject.IsInstanceValid(_player) || !_player!.IsInsideTree())
        {
            UnbindPlayer();
            _player = GetTree().GetFirstNodeInGroup("player") as SamplePlayer;
            if (_player != null)
            {
                _player.GoldChanged += OnGoldChanged;
                _player.HealthChanged += OnHealthChanged;
                _player.ShopCouponsChanged += OnCouponsChanged;
                _lastScore = _player.Score;
                _player.StatsUpdated += OnPlayerStatsUpdated;
                OnCouponsChanged();
            }
            InvalidateReward();
        }
        var build = GodotObject.IsInstanceValid(BuildSelectionManager.Instance) ? BuildSelectionManager.Instance : null;
        if (_build != build)
        {
            if (GodotObject.IsInstanceValid(_build)) _build!.RewardAvailabilityChanged -= InvalidateReward;
            _build = build;
            if (_build != null) _build.RewardAvailabilityChanged += InvalidateReward;
            InvalidateReward();
        }
        var inventory = _player?.InventoryComponent;
        if (_inventory != inventory)
        {
            UnbindInventory(); _inventory = inventory;
            if (_inventory != null)
            {
                _inventory.QuickBarAssigned += InvalidateReward;
                _inventory.FurnitureSlotChanged += InvalidateReward;
                _inventory.CombatWeaponResolutionChanged += InvalidateReward;
                _inventory.QuickBarSlotChanged += OnInventorySlotChanged;
            }
            InvalidateReward();
        }
        BindContainer(ref _backpack, inventory?.Backpack);
        BindContainer(ref _quickBar, inventory?.QuickBar);
        // 只比较几个整数，兼容直接改解锁上限及投掷预占槽；不遍历卡池或背包。
        int reserved = 0;
        if (inventory != null)
            foreach (int slot in inventory.ReservedQuickBarSlots) if (slot is >= 0 and < 32) reserved |= 1 << slot;
        (int,int,int,int,bool,int) stamp = inventory == null ? default : (inventory.MaxCarriedWeaponCount,
            inventory.MaxCarriedWeaponSlots,reserved,inventory.SelectedQuickBarSlot,inventory.ReserveQuickBarSlot0ForDefaultWeapon,
            inventory.QuickBar?.SlotCount ?? 0);
        if (_capacityStamp != stamp) { _capacityStamp = stamp; InvalidateReward(); }
    }
    private void BindContainer(ref InventoryContainer? previous, InventoryContainer? next)
    {
        if (previous == next) return;
        if (GodotObject.IsInstanceValid(previous)) previous!.InventoryChanged -= InvalidateReward;
        previous = next;
        if (GodotObject.IsInstanceValid(previous)) previous!.InventoryChanged += InvalidateReward;
        InvalidateReward();
    }
    private void OnGoldChanged(int gold) { _paymentDirty = _infoDirty = true; }
    private void OnBindingsChanged() { _infoDirty = true; }
    private void OnHealthChanged(int health, int maximum) => InvalidateReward();
    private void OnPlayerStatsUpdated(int health, int maximum, int score)
    { if (_lastScore != score) { _lastScore = score; InvalidateReward(); } }
    private void OnInventorySlotChanged(int slot) => InvalidateReward();
    private void OnCouponsChanged()
    {
        foreach (var product in _products) product.SetPriceMultiplier(_player?.NextShopPriceMultiplier ?? 1);
        _paymentDirty = _infoDirty = true;
    }
    private void OnStockChanged(ShopOfferInstance offer) => InvalidateReward();
    public void InvalidateReward() { _eligibilityDirty = _paymentDirty = _infoDirty = true; }

    private void UpdateFocus(SamplePlayer? player)
    {
        ShopProductDisplay? nearest = null;
        float distance = InteractionRadius * InteractionRadius;
        if (IsVisibleInTree() && CanProcess() && !GetTree().Paused && GodotObject.IsInstanceValid(player)
            && player!.IsInsideTree() && player.CanProcess() && player.IsVisibleInTree() && !player.IsDeadOrDying)
            foreach (var product in _products)
            {
                if (product.Offer.IsSoldOut || !product.IsVisibleInTree()) continue;
                float candidate = player.GlobalPosition.DistanceSquaredTo(product.InteractionPosition);
                if (candidate > distance) continue;
                distance = candidate; nearest = product;
            }
        if (FocusedProduct != nearest)
        {
            FocusedProduct?.SetFocused(false); FocusedProduct = nearest; nearest?.SetFocused(true);
            _messageTime = 0; InvalidateReward();
        }
        _panel.Hide(); // 已由统一说明气泡显示，保留旧节点用于兼容场景及状态缓存。
        if (nearest == null) { CanPurchaseFocused = false; PurchaseLockReason = ""; }
    }

    public ShopPurchaseResult TryPurchaseFocused(SamplePlayer buyer, ShopOfferInstance? expectedOffer = null)
    {
        UpdateFocus(buyer);
        if(expectedOffer!=null && !ReferenceEquals(FocusedProduct?.Offer,expectedOffer))
            return new(ShopPurchaseStatus.Unavailable,"商品焦点已改变，请重新确认",0);
        if (FocusedProduct == null) return new(ShopPurchaseStatus.Unavailable, "请靠近商品", 0);
        // 显示缓存不能决定是否扣款；即使调用者绕过界面，也走服务的实时复查。
        var result = ShopPurchaseService.TryPurchase(FocusedProduct.Offer, buyer, completed: completed =>
        {
            if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return;
            InvalidateReward(); ShowResult(completed);
        });
        InvalidateReward(); ShowResult(result); RefreshInfo(buyer); return result;
    }
    private void ShowResult(ShopPurchaseResult result)
    {
        _status.Text = result.Message;
        _status.Modulate = result.Success || result.Status == ShopPurchaseStatus.Pending ? new Color(.6f,1,.65f) : new Color(1,.62f,.5f);
        _messageTime = 2; _infoDirty = true;
    }
    private void RefreshInfo(SamplePlayer buyer)
    {
        UpdateFocus(buyer);
        if (FocusedProduct == null) return;
        var offer = FocusedProduct.Offer;
        if (_eligibilityDirty)
        {
            _eligibilityDirty = false; EligibilityCheckCount++;
            _rewardAvailable = offer.Product.CanGrant(buyer, out _rewardReason);
            _paymentDirty = _infoDirty = true;
        }
        if (_paymentDirty)
        {
            _paymentDirty = false;
            int price = offer.GetPrice(buyer.NextShopPriceMultiplier);
            PurchaseLockReason = !_rewardAvailable ? _rewardReason : offer.IsPurchasing ? "正在处理购买"
                : buyer.GetGold() < price ? "金币不足" : "";
            CanPurchaseFocused = PurchaseLockReason.Length == 0 && !offer.IsSoldOut;
            _infoDirty = true;
        }
        if (!_infoDirty) return;
        _infoDirty = false;
        _name.Text = offer.DisplayName; _description.Text = offer.Description;
        _prompt.Text = CanPurchaseFocused
            ? GameSettingsManager.Instance?.FormatActionPrompt("[{KEY}] 购买", ActionName) ?? "[E] 购买"
            : PurchaseLockReason;
        if (_messageTime <= 0) _status.Text = "";
    }
    private void UnbindInventory()
    {
        BindContainer(ref _backpack, null); BindContainer(ref _quickBar, null);
        if (GodotObject.IsInstanceValid(_inventory))
        {
            _inventory!.QuickBarAssigned -= InvalidateReward;
            _inventory.FurnitureSlotChanged -= InvalidateReward;
            _inventory.CombatWeaponResolutionChanged -= InvalidateReward;
            _inventory.QuickBarSlotChanged -= OnInventorySlotChanged;
        }
        _inventory = null;
    }
    private void UnbindPlayer()
    {
        UnbindInventory();
        if (GodotObject.IsInstanceValid(_player))
        {
            _player!.GoldChanged -= OnGoldChanged; _player.HealthChanged -= OnHealthChanged;
            _player.ShopCouponsChanged -= OnCouponsChanged;
            _player.StatsUpdated -= OnPlayerStatsUpdated;
        }
        _player = null;
    }
    public override void _ExitTree()
    {
        UnbindPlayer();
        if (GodotObject.IsInstanceValid(_build)) _build!.RewardAvailabilityChanged -= InvalidateReward;
        _build = null;
        if (GodotObject.IsInstanceValid(_settings)) _settings!.InputBindingsChanged -= OnBindingsChanged;
        _settings = null;
        foreach (var product in _products) product.Offer.StockChanged -= OnStockChanged;
    }
}
