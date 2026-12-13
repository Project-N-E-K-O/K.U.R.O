using Godot;

namespace Kuros.Controllers;

/// <summary>覆盖值的类型：编辑器里用 ValueKind 选择，填入对应字段。</summary>
public enum OverrideValueKind
{
    Int,
    Float,
    Bool,
    String,
    Vector2,
    Vector2I,
    Color,
}

/// <summary>
/// EnemySpawnManager 生成时的属性覆盖条目：入树前（_Ready 之前）对实例的根/子节点 Set 属性。
/// TargetPath 相对敌人根节点，留空 = 根节点；Property 为导出属性名。
/// 注意：不要在这里导出裸 Variant（Godot .NET 打开该资源 Inspector 时会崩溃），
/// 值用 ValueKind + 分类型字段存储；代码侧可用不导出的 <see cref="Value"/> 直接赋值。
/// </summary>
[GlobalClass]
public partial class EnemyPropertyOverride : Resource
{
    [Export] public NodePath TargetPath { get; set; } = new NodePath();
    [Export] public string Property { get; set; } = "";

    [ExportGroup("Value")]
    /// <summary>使用下面哪个字段作为覆盖值。</summary>
    [Export] public OverrideValueKind ValueKind { get; set; } = OverrideValueKind.Int;
    [Export] public int IntValue { get; set; }
    [Export] public float FloatValue { get; set; }
    [Export] public bool BoolValue { get; set; }
    [Export] public string StringValue { get; set; } = "";
    [Export] public Vector2 Vector2Value { get; set; }
    [Export] public Vector2I Vector2IValue { get; set; }
    [Export] public Color ColorValue { get; set; } = Colors.White;

    /// <summary>代码侧直接赋值 Variant 的便捷入口（**不导出**，避免编辑器崩溃）。存在时优先于 ValueKind 字段。</summary>
    public Variant Value { get; set; }

    public Variant ResolveValue()
    {
        if (Value.VariantType != Variant.Type.Nil) return Value;

        return ValueKind switch
        {
            OverrideValueKind.Bool => BoolValue,
            OverrideValueKind.Float => FloatValue,
            OverrideValueKind.String => StringValue,
            OverrideValueKind.Vector2 => Vector2Value,
            OverrideValueKind.Vector2I => Vector2IValue,
            OverrideValueKind.Color => ColorValue,
            _ => IntValue,
        };
    }
}
