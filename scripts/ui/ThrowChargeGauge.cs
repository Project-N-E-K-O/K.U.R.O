using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Items;

namespace Kuros.UI
{
    /// <summary>扇形充能和反光随外壳变亮，圆心的方块、家具与等级独立显示。</summary>
    [GlobalClass]
    public partial class ThrowChargeGauge : Control
    {
        [Export] public Node2D Art { get; set; } = null!;
        [Export] public ColorRect Sector { get; set; } = null!;
        [Export] public ColorRect Glint { get; set; } = null!;
        [Export] public TextureRect BlockIcon { get; set; } = null!;
        [Export] public ColorRect FurniturePlate { get; set; } = null!;
        [Export] public Sprite2D FurnitureIcon { get; set; } = null!;
        [Export] public Label TierLabel { get; set; } = null!;

        [Export] public Texture2D? SmallBlock { get; set; }
        [Export] public Texture2D? MediumBlock { get; set; }
        [Export] public Texture2D? LargeBlock { get; set; }
        [Export(PropertyHint.Range, "0,1,0.01")] public float LowChargeOpacity { get; set; } = 0.72f;
        [Export(PropertyHint.Range, "0,1,0.01")] public float EmptyBlockOpacity { get; set; } = 0.5f;

        [Export] public ThrowIconBounds FurnitureBounds { get; set; } = null!;
        [Export] public Vector2 FurnitureIconSize { get; set; } = new(28, 18);
        [Export(PropertyHint.Range, "0,3,0.1")] public float FurnitureOutlineWidth { get; set; } = 1f;

        private int _segments;
        private int _tier;

        private void FitFurniture(Texture2D texture)
        {
            var bounds = FurnitureBounds.GetBounds(texture);
            if (!bounds.HasArea()) return;
            var ratio = FurnitureIconSize.Max(Vector2.One) / bounds.Size;
            float scale = Mathf.Min(ratio.X, ratio.Y);
            // 只绘制可见区域和描边，避免对整张图的大块透明留白做采样。
            FurnitureIcon.RegionRect = bounds.Grow((FurnitureOutlineWidth + 1f) / scale);
            FurnitureIcon.Scale = Vector2.One * scale;
            ((ShaderMaterial)FurnitureIcon.Material).SetShaderParameter("outline_width", FurnitureOutlineWidth);
        }

        internal void UpdateCharge(ThrowCoreEffect core, SamplePlayer player)
        {
            int ready = core.ReadyCharges;
            int capacity = core.EffectiveMaxCharges;
            // 串行恢复，每次只有下一格有小数进度。上限缩小时就绪数可能暂时超过容量。
            float charge = ready >= capacity ? 1f : (ready + core.ChargingProgress) / capacity;
            var material = (ShaderMaterial)Sector.Material;
            if (_segments != capacity)
            {
                _segments = capacity;
                material.SetShaderParameter("segment_count", capacity);
            }
            material.SetShaderParameter("charge", charge);
            Art.Modulate = new Color(1, 1, 1, CoreHUD.GaugeOpacity(charge, LowChargeOpacity));

            // 反光盖住图标的左上角，放在独立图层以免受方块自身透明度影响。
            Glint.SelfModulate = Art.Modulate;
            var held = player.LeftHandItem;
            var furniture = held is { IsFurniture: true } ? held : null;
            var icon = furniture?.Icon;
            FurniturePlate.Visible = icon != null;
            FurnitureIcon.Visible = icon != null;
            BlockIcon.Visible = icon == null;
            if (FurnitureIcon.Texture != icon)
            {
                FurnitureIcon.Texture = icon;
                material.SetShaderParameter("holding_furniture", icon != null);
                if (icon != null) FitFurniture(icon);
            }
            if (icon == null)
            {
                var block = core.SpawnTierOverride switch
                {
                    2 => MediumBlock,
                    3 => LargeBlock,
                    _ => SmallBlock
                } ?? core.FurnitureIcon;
                if (BlockIcon.Texture != block) BlockIcon.Texture = block;
                BlockIcon.SelfModulate = new Color(1, 1, 1, ready > 0 ? 1f : EmptyBlockOpacity);
            }

            int tier = furniture == null ? 0 : (int)furniture.EffectiveTier(player.GetThrowableModifiers(), 0);
            if (_tier != tier)
            {
                _tier = tier;
                TierLabel.Visible = tier > 0;
                if (tier > 0) TierLabel.Text = $"LV{tier}";
            }
        }
    }
}
