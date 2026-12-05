using Godot;

namespace Kuros.Systems.Shop;

/// <summary>一个地面商品的纯视觉节点。商品不是免费拾取物；库存和购买由商店服务处理。</summary>
public partial class ShopProductDisplay : Node2D
{
    /// <summary>自动缩放后的最长边；0 表示禁用，直接使用 Icon 节点自身的 Scale。</summary>
    [Export(PropertyHint.Range, "0,400,1")] public float IconSize { get; set; } = 160;
    [ExportGroup("Proximity Outline")]
    [Export] public Shader? OutlineShader { get; set; }
    /// <summary>以世界像素设置描边宽度，不随原始图标分辨率变化。</summary>
    [Export(PropertyHint.Range, "1,20,0.5")] public float OutlineWidth { get; set; } = 6;
    [Export] public Color CommonOutlineColor { get; set; } = new("#389bff");
    [Export] public Color RareOutlineColor { get; set; } = new("#b55bff");
    public ShopOfferInstance Offer { get; private set; } = null!;
    /// <summary>独立交互锚点的世界坐标，保留场景中配置的位移及父节点变换。</summary>
    public Vector2 InteractionPosition => _interactionAnchor.GlobalPosition;
    private bool _focused;
    private float _priceMultiplier = 1;
    public void SetPriceMultiplier(float multiplier)
    {
        if (Mathf.IsEqualApprox(_priceMultiplier, multiplier)) return;
        _priceMultiplier = multiplier;
        if (Offer != null) Refresh();
    }
    private Sprite2D _icon = null!;
    private Marker2D _interactionAnchor = null!;
    private ShaderMaterial? _outlineMaterial;

    public void Bind(ShopOfferInstance offer)
    {
        if (Offer != null) Offer.StockChanged -= OnStockChanged;
        Offer = offer;
        Offer.StockChanged += OnStockChanged;
        _icon = GetNode<Sprite2D>("Icon");
        _interactionAnchor = GetNode<Marker2D>("InteractionAnchor");
        _icon.Texture = offer.Icon;
        if (IconSize > 0 && _icon.Texture is { } texture)
        {
            _icon.Scale = Vector2.One * IconSize / Mathf.Max(1, Mathf.Max(texture.GetWidth(), texture.GetHeight()));
        }
        _outlineMaterial = OutlineShader == null ? null : new ShaderMaterial { Shader = OutlineShader };
        _outlineMaterial?.SetShaderParameter("outline_color", offer.Rarity == ShopRarity.Rare ? RareOutlineColor : CommonOutlineColor);
        _outlineMaterial?.SetShaderParameter("outline_width", OutlineWidth / Mathf.Max(0.001f, Mathf.Abs(_icon.Scale.X)));
        _focused = false;
        _icon.Material = null;
        Refresh();
    }

    public void SetFocused(bool focused)
    {
        focused = focused && !Offer.IsSoldOut;
        if (_focused == focused) return;
        _focused = focused;
        _icon.Material = focused ? _outlineMaterial : null;
    }

    private void OnStockChanged(ShopOfferInstance _) => Refresh();

    private void Refresh()
    {
        Visible = !Offer.IsSoldOut;
        if (Offer.IsSoldOut) SetFocused(false);
        // 图标中心、价格锚点和两个子节点的位置均由场景设置，金额位数不会重新排版。
        GetNode<Label>("PriceAnchor/Amount").Text = Offer.GetPrice(_priceMultiplier).ToString();
    }

    public override void _ExitTree()
    {
        if (Offer != null) Offer.StockChanged -= OnStockChanged;
    }
}
