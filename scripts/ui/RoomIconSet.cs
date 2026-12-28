using System.Collections.Generic;
using Godot;
using Kuros.Systems.Stage;

namespace Kuros.UI;

/// <summary>小地图和电梯共用的房型图标。只提供图像，由各自的界面决定尺寸和颜色。</summary>
[Tool, GlobalClass]
public partial class RoomIconSet : Resource
{
    private Texture2D? _entrance, _combat, _challenge, _shop, _healing, _hidden, _boss;

    [Export] public Texture2D? EntranceIcon { get => _entrance; set => SetIcon(ref _entrance, value); }
    [Export] public Texture2D? CombatIcon { get => _combat; set => SetIcon(ref _combat, value); }
    [Export] public Texture2D? ChallengeIcon { get => _challenge; set => SetIcon(ref _challenge, value); }
    [Export] public Texture2D? ShopIcon { get => _shop; set => SetIcon(ref _shop, value); }
    [Export] public Texture2D? HealingIcon { get => _healing; set => SetIcon(ref _healing, value); }
    [Export] public Texture2D? HiddenIcon { get => _hidden; set => SetIcon(ref _hidden, value); }
    [Export] public Texture2D? BossIcon { get => _boss; set => SetIcon(ref _boss, value); }

    public Texture2D? GetIcon(RoomType type) => type.Normalize() switch
    {
        RoomType.Begin => EntranceIcon,
        RoomType.Combat => CombatIcon,
        RoomType.Challenge => ChallengeIcon,
        RoomType.Shop => ShopIcon,
        RoomType.Healing => HealingIcon,
        RoomType.Hidden => HiddenIcon,
        RoomType.End or RoomType.Boss or RoomType.BossCore or RoomType.BossWingLeft or RoomType.BossWingRight => BossIcon,
        _ => null
    };

    internal IEnumerable<Texture2D?> Textures =>
        new[] { EntranceIcon, CombatIcon, ChallengeIcon, ShopIcon, HealingIcon, HiddenIcon, BossIcon };

    private void SetIcon(ref Texture2D? slot, Texture2D? value)
    {
        if (slot == value) return;
        slot = value;
        EmitChanged();
    }
}
