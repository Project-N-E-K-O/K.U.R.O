using System.Collections.Generic;
using Godot;
using Kuros.Managers;

namespace Kuros.Systems.Shop;

/// <summary>房间本地商品展示与近距离交互。只读取库存，所有成交走 ShopPurchaseService。</summary>
public partial class ShopRoomDisplay : Node2D
{
    [Export] public NodePath InventoryPath { get; set; } = new("../ShopInventory");
    /// <summary>编辑器中的商品位置；不会扫描或挪动房间家具。</summary>
    [Export] public Godot.Collections.Array<NodePath> SlotPaths { get; set; } = new();
    [Export] public PackedScene? ProductScene { get; set; }
    [Export(PropertyHint.Range, "50,1000,10")] public float InteractionRadius { get; set; } = 300;
    [Export] public string ActionName { get; set; } = "interact";

    private readonly List<ShopProductDisplay> _products = new();
    public IReadOnlyList<ShopProductDisplay> Products => _products;
    public ShopProductDisplay? FocusedProduct { get; private set; }
    private PanelContainer _panel = null!;
    private Label _name = null!, _description = null!, _prompt = null!, _status = null!;
    private SamplePlayer? _player;
    private float _messageTime;

    public override void _Ready()
    {
        _panel = GetNode<PanelContainer>("Overlay/Info");
        _name = _panel.GetNode<Label>("Margin/Rows/Name");
        _description = _panel.GetNode<Label>("Margin/Rows/Description");
        _prompt = _panel.GetNode<Label>("Margin/Rows/Prompt");
        _status = _panel.GetNode<Label>("Margin/Rows/Status");
        _panel.Hide();
        var inventory = GetNodeOrNull<ShopInventoryController>(InventoryPath);
        if (inventory == null || ProductScene == null)
        {
            GD.PushWarning($"[ShopRoomDisplay] {GetPath()} 缺少库存或商品展示场景。");
            SetProcess(false);
            return;
        }
        inventory.Initialize();
        int count = Mathf.Min(inventory.Offers.Count, SlotPaths.Count);
        for (int i = 0; i < count; i++)
        {
            if (GetNodeOrNull<Node2D>(SlotPaths[i]) is not { } slot)
            {
                GD.PushWarning($"[ShopRoomDisplay] 商品插槽不存在：{SlotPaths[i]}");
                continue;
            }
            var display = ProductScene.Instantiate<ShopProductDisplay>();
            slot.AddChild(display);
            display.Bind(inventory.Offers[i]);
            _products.Add(display);
        }
        if (inventory.Offers.Count > SlotPaths.Count)
            GD.PushWarning("[ShopRoomDisplay] 商品数量超过插槽数量，请补充 SlotPaths 或调小 OfferCount。");
    }

    public override void _Process(double delta)
    {
        if (!GodotObject.IsInstanceValid(_player))
            _player = GetTree().GetFirstNodeInGroup("player") as SamplePlayer;
        UpdateFocus(_player);
        _messageTime = Mathf.Max(0, _messageTime - (float)delta);
        if (FocusedProduct == null || _player == null) return;
        RefreshInfo(_player);
        if (SamplePlayer.IsActionJustPressedGlobal(ActionName)) TryPurchaseFocused(_player);
    }

    /// <summary>每房只聚焦最近的一个商品；离开范围、暂停、死亡或禁用玩家时不允许购买。</summary>
    private void UpdateFocus(SamplePlayer? player)
    {
        ShopProductDisplay? nearest = null;
        float distance = InteractionRadius * InteractionRadius;
        if (IsVisibleInTree() && CanProcess() && !GetTree().Paused && GodotObject.IsInstanceValid(player)
            && player!.IsInsideTree() && player.CanProcess() && player.IsVisibleInTree() && !player.IsDeadOrDying)
        {
            foreach (var product in _products)
            {
                if (product.Offer.IsSoldOut || !product.IsVisibleInTree()) continue;
                float candidate = player.GlobalPosition.DistanceSquaredTo(product.InteractionPosition);
                if (candidate > distance) continue;
                distance = candidate;
                nearest = product;
            }
        }
        if (FocusedProduct != nearest)
        {
            FocusedProduct?.SetFocused(false);
            FocusedProduct = nearest;
            nearest?.SetFocused(true);
            _messageTime = 0;
        }
        _panel.Visible = nearest != null;
    }

    public ShopPurchaseResult TryPurchaseFocused(SamplePlayer buyer)
    {
        UpdateFocus(buyer);
        if (FocusedProduct == null)
            return new(ShopPurchaseStatus.Unavailable, "请靠近商品", 0);
        var result = ShopPurchaseService.TryPurchase(FocusedProduct.Offer, buyer, completed: completed =>
        {
            if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return;
            ShowResult(completed);
            if (FocusedProduct != null && GodotObject.IsInstanceValid(buyer)) RefreshInfo(buyer);
        });
        ShowResult(result);
        RefreshInfo(buyer);
        return result;
    }

    private void ShowResult(ShopPurchaseResult result)
    {
        _status.Text = result.Message;
        _status.Modulate = result.Success || result.Status == ShopPurchaseStatus.Pending ? new Color(0.6f, 1, 0.65f) : new Color(1, 0.62f, 0.5f);
        _messageTime = 2;
    }

    private void RefreshInfo(SamplePlayer buyer)
    {
        // 库存事件会立即隐藏售罄商品；同一帧清除其说明和交互，不留售罄面板。
        UpdateFocus(buyer);
        if (FocusedProduct == null) return;
        var offer = FocusedProduct!.Offer;
        _name.Text = offer.DisplayName;
        _description.Text = offer.Description;
        string prompt = GameSettingsManager.Instance?.FormatActionPrompt("[{KEY}] 购买", ActionName) ?? "[E] 购买";
        _prompt.Text = prompt;
        if (_messageTime <= 0) _status.Text = "";
    }
}
