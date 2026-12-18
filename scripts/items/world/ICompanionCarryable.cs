using Godot;

namespace Kuros.Items.World;

/// <summary>搬运期间保留原节点及堆叠状态。具体物件决定何时可搬、是否仍可由玩家拾取。</summary>
public interface ICompanionCarryable
{
    bool CanCompanionCarry { get; }
    bool IsBeingCarried { get; set; }
    Vector2 CarryPoint { get; }
    Area2D? CommandArea => null;
}

public enum CompanionCarryPolicy { WeaponsOnly, Allow, Deny }

internal static class CompanionCarryRules
{
    public static bool Allows(CompanionCarryPolicy policy, ItemDefinition? item) =>
        item != null && policy switch {
            CompanionCarryPolicy.WeaponsOnly => item.IsThrowWeapon ||
                string.Equals(item.Category, "Weapon", System.StringComparison.OrdinalIgnoreCase),
            CompanionCarryPolicy.Allow => true,
            _ => false
        };
}
