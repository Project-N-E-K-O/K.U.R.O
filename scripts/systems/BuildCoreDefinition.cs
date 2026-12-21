using Godot;

namespace Kuros.Systems
{
    /// <summary>
    /// 实体核心的描述、装配权限、效果和独立外观。
    /// </summary>
    [GlobalClass]
    public partial class BuildCoreDefinition : Resource
    {
        [ExportGroup("基础信息")]
        [Export] public string CoreId { get; set; } = string.Empty;
        [Export] public string DisplayName { get; set; } = "未命名核心";
        [Export(PropertyHint.MultilineText)] public string Description { get; set; } = string.Empty;

        [ExportGroup("构筑")]
        [Export] public string BuildClass { get; set; } = string.Empty;

        [ExportGroup("卡池过滤")]
        [Export] public Godot.Collections.Array<string> AllowedEffectClasses { get; set; } = new();

        [ExportGroup("效果")]
        [Export] public PackedScene? CoreEffectScene { get; set; }

        [ExportGroup("表现")]
        [Export] public Texture2D? Icon { get; set; }
        [Export] public PackedScene? OrbScene { get; set; }
        [Export] public bool Equippable { get; set; } = true;
        [Export] public string LockedReason { get; set; } = "开发中";
    }
}
