using Godot;
using Kuros.Core.Interactions;

namespace Kuros.Utils
{
    /// <summary>
    /// 通用玩家靠近高亮脚本。
    /// 消费指定 Area2D 的共用 PlayerInteractionRange，切换 Sprite2D 的 outline_color。
    /// 业务控制器通过 SetFeedbackEnabled 暂停忙碌期间的高亮，不重复检测玩家子 Area。
    ///
    /// 使用方式：
    ///   1. 将此脚本挂到场景内任意节点。
    ///   2. 在 Inspector 中设置 DetectionAreaPath（检测玩家的 Area2D）。
    ///   3. 设置 OutlineSpritePath（带 sprite_outline shader 的 Sprite2D）。
    ///   4. 按需调整 DefaultOutlineColor / HighlightOutlineColor。
    /// </summary>
    [GlobalClass]
    public partial class ProximityOutlineHighlight : Node, ICommandHighlight
    {
        [ExportCategory("References")]
        /// <summary>检测玩家进出的 Area2D 路径（collision_mask 需包含玩家层）。</summary>
        [Export] public NodePath DetectionAreaPath { get; set; } = new NodePath("../InteractArea");

        /// <summary>带 sprite_outline ShaderMaterial 的 Sprite2D 路径。</summary>
        [Export] public NodePath OutlineSpritePath { get; set; } = new NodePath("../Environments/Outline");

        [ExportCategory("Detection")]
        [Export] public string PlayerGroup { get; set; } = "player";

        [ExportCategory("Colors")]
        /// <summary>默认描边颜色（通常 alpha=0 即透明）。</summary>
        [Export] public Color DefaultOutlineColor   { get; set; } = new Color(0.02f, 0.02f, 0.02f, 0f);

        /// <summary>玩家靠近后的描边颜色。</summary>
        [Export] public Color HighlightOutlineColor { get; set; } = new Color(1f, 1f, 1f, 1f);

        // ── 内部 ──────────────────────────────────────────────────

        private PlayerInteractionRange? _range;
        private ShaderMaterial? _material;
        private bool _feedbackEnabled = true;
        private bool _commandHighlighted;

        public override void _Ready()
        {
            var area = GetNodeOrNull<Area2D>(DetectionAreaPath);
            if (area == null)
            {
                GD.PushWarning($"[ProximityOutlineHighlight] 未找到 DetectionArea，路径：{DetectionAreaPath}");
                return;
            }

            // CanvasItem：兼容 Sprite2D 与 AnimatedSprite2D（只用到 Material）。
            var sprite = GetNodeOrNull<CanvasItem>(OutlineSpritePath);
            if (sprite?.Material is ShaderMaterial sm)
            {
                // Duplicate 确保每个实例拥有独立材质，互不干扰
                _material = sm.Duplicate() as ShaderMaterial;
                if (_material != null)
                {
                    _material.ResourceLocalToScene = true;
                    sprite.Material = _material;
                    _material.SetShaderParameter("outline_color", DefaultOutlineColor);
                }
            }
            else
            {
                GD.PushWarning($"[ProximityOutlineHighlight] Sprite2D 未找到或无 ShaderMaterial，路径：{OutlineSpritePath}");
            }

            _range = PlayerInteractionRange.Attach(area, PlayerGroup);
            _range.RangeChanged += OnRangeChanged;
            ApplyHighlight();
        }

        public override void _ExitTree()
        {
            if (GodotObject.IsInstanceValid(_range)) _range!.RangeChanged -= OnRangeChanged;
        }

        // ── 事件 ──────────────────────────────────────────────────

        public void SetFeedbackEnabled(bool enabled)
        {
            if (_feedbackEnabled == enabled) return;
            _feedbackEnabled = enabled;
            ApplyHighlight();
        }

        private void OnRangeChanged(bool inside) => ApplyHighlight();

        public void SetCommandHighlighted(bool highlighted)
        {
            _commandHighlighted = highlighted;
            if (IsInsideTree()) ApplyHighlight();
        }

        private void ApplyHighlight() => _material?.SetShaderParameter("outline_color",
            _feedbackEnabled && (_commandHighlighted || _range?.IsPlayerInRange == true)
                ? HighlightOutlineColor : DefaultOutlineColor);
    }
}
