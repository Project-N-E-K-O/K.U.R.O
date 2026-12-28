using Godot;

namespace Kuros.Tests;

/// <summary>统一试玩场景中的一项布局。只保存编辑配置，运行时状态归本次 ChallengeTrial。</summary>
[GlobalClass]
public partial class ChallengeRoomOption : Resource
{
    [Export] public ChallengeRoomPreview.Kind Kind { get; set; }
    [Export] public string Title { get; set; } = "";
    [Export] public string Instruction { get; set; } = "";
    [Export] public PackedScene RoomScene { get; set; } = null!;
    [Export] public NodePath ChestPath { get; set; } = new("RewardChest");
    [Export] public NodePath EntrancePath { get; set; } = new("");
    [Export] public Vector2 PlayerStart { get; set; }
    [Export] public Vector2 CompanionStart { get; set; }
    /// <summary>零向量保留同伴场景本身的跟随偏移。</summary>
    [Export] public Vector2 CompanionOffset { get; set; }
    /// <summary>仅放在本轮试玩的独立快捷栏，不改正式物品或房间掉落。</summary>
    [Export] public Kuros.Items.ItemDefinition? TrialWeapon { get; set; }

    [ExportGroup("镜头")]
    [Export(PropertyHint.Range, "0.01,2,0.005,or_greater")] public float Zoom { get; set; } = 1;
    [Export(PropertyHint.Range, "0,50,0.5,or_greater")] public float Smoothing { get; set; }
    [Export] public bool FixedCamera { get; set; }
    [Export] public bool CombatCamera { get; set; }
    [Export] public Vector2 CameraCenter { get; set; }

    [ExportGroup("试玩边界")]
    /// <summary>房间已有范围时指定相对路径。需要外部装配范围时留空，改用样板。</summary>
    [Export] public NodePath ScopePath { get; set; } = new("");
    [Export] public PackedScene? Template { get; set; }
    [Export] public NodePath TemplateBoundsPath { get; set; } = new("AreaSize/CollisionShape2D");
    [Export] public PackedScene? NorthWall { get; set; }
    [Export] public Texture2D? SideWall { get; set; }

    [ExportGroup("可往返的南门")]
    /// <summary>开口宽度和门外走廊长度，零向量表示没有试玩走廊。</summary>
    [Export] public Vector2 ExitSize { get; set; }
    [Export] public Texture2D? ExitTexture { get; set; }
    [Export] public Material? ExitMaterial { get; set; }
    [Export] public float WallThickness { get; set; }
    [Export] public float NorthInset { get; set; }
    [Export] public float NorthWallY { get; set; }
    [Export] public float ExitMargin { get; set; } = 145;
}
