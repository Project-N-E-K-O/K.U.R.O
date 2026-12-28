using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;

namespace Kuros.Environments;

/// <summary>设备读取控制源的可用性和激活状态。控制源无需登记或查找设备。</summary>
public interface IRunControl
{
    bool Available { get; }
    bool Active { get; }

    // 有效开关的断开状态与接线失效分开处理，避免失效时意外启动设备。
    static bool TryGetActive(Node2D device, Node2D source, out bool active)
    {
        active = false;
        if (source is not IRunControl control || !WorldInteractionFocus.Valid(source)
            || !source.CanProcess() || !source.IsVisibleInTree() || !control.Available
            || !AttackContext.SameRoom(device, source)) return false;
        active = control.Active;
        return true;
    }

    // 未接线时自动运行。已接线的实例失效或离开本房间时停机。
    static bool Allows(Node2D device, Node2D? source) =>
        source is null || (TryGetActive(device, source, out bool active) && active);
}
