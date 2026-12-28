using Godot;
using Godot.Collections;

namespace Kuros.Environments;

/// <summary>在侧向机实例上直接编辑两个机器口。属性类型、提示、设置和运行状态均来自原口。</summary>
[Tool, GlobalClass]
public partial class TransBeltMachineFwd : Node2D
{
    [ExportGroup("Ports")]
    [Export] private TransBeltMachine? LeftPort { get; set; }
    [Export] private TransBeltMachine? RightPort { get; set; }

    public override void _ValidateProperty(Dictionary property)
    {
        // 关卡实例不应重新绑定机身内部的两个口。
        if (Owner != null && property["name"].AsString() is nameof(LeftPort) or nameof(RightPort))
            property["usage"] = (int)PropertyUsageFlags.Storage;
    }

    // 机身碰撞体属于机器内部接线，关卡只覆盖各口的行为和检测范围。
    private static bool IsSetting(string name) => name is
        nameof(TransBeltMachine.Mode) or nameof(TransBeltMachine.InactiveMode)
        or nameof(TransBeltMachine.Enabled) or nameof(TransBeltMachine.ControlSource)
        or nameof(TransBeltMachine.IntervalSeconds) or nameof(TransBeltMachine.FurniturePool)
        or nameof(TransBeltMachine.IntakeSeconds) or nameof(TransBeltMachine.SpawnPoint)
        or nameof(TransBeltMachine.ObstacleMask) or nameof(TransBeltMachine.ClearanceShape)
        or nameof(TransBeltMachine.IntakeShape);

    public override Array<Dictionary> _GetPropertyList()
    {
        var list = new Array<Dictionary>();
        AddPort(LeftPort, "Left");
        AddPort(RightPort, "Right");
        return list;

        void AddPort(TransBeltMachine? port, string prefix)
        {
            if (!IsInstanceValid(port) || !IsAncestorOf(port!)) return;
            list.Add(new Dictionary
            {
                ["name"] = prefix + " Port", ["type"] = (int)Variant.Type.Nil,
                ["hint_string"] = prefix, ["usage"] = (int)PropertyUsageFlags.Group
            });
            foreach (var property in port!.GetPropertyList())
            {
                string name = property["name"].AsString();
                if (!IsSetting(name)) continue;
                property["name"] = prefix + name;
                // 在原场景中由两个口保存默认配置，避免把它再序列化一遍到根。
                if (Engine.IsEditorHint() && Owner == null)
                    property["usage"] = property["usage"].AsInt32() & ~(int)PropertyUsageFlags.Storage;
                list.Add(property);
            }
        }
    }

    private TransBeltMachine? Resolve(string property, out string key)
    {
        bool left = property.StartsWith("Left", System.StringComparison.Ordinal);
        bool right = property.StartsWith("Right", System.StringComparison.Ordinal);
        key = left ? property["Left".Length..] : right ? property["Right".Length..] : "";
        var port = left ? LeftPort : RightPort;
        return IsSetting(key) && IsInstanceValid(port) && IsAncestorOf(port!) ? port : null;
    }

    public override Variant _Get(StringName property) =>
        Resolve(property, out var key)?.Get(key) ?? default;

    public override bool _Set(StringName property, Variant value)
    {
        var port = Resolve(property, out var key);
        if (port == null) return false;
        port.Set(key, value);
        return true;
    }
}
