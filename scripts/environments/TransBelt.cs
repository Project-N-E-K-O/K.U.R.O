using Godot;
using Kuros.Actors.Enemies;
using Kuros.Actors.Heroes;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Items;
using Kuros.Items.Tags;
using Kuros.Items.World;
using Kuros.Systems.Loot;
using System.Collections.Generic;

namespace Kuros.Environments;

/// <summary>固定在地板上的传送带。只施加本帧位移，不改变地形、角色速度或父子关系。</summary>
[Tool, GlobalClass]
public partial class TransBelt : Node2D
{
    public enum BeltControlMode { RunWhileActive, PauseWhileActive, ReverseWhileActive }

    [Export] public Area2D? BeltArea { get; set; }
    private Sprite2D? _surface;
    [Export] public Sprite2D? Surface
    {
        get => _surface;
        set { _surface = value; UpdateLines(); }
    }
    [Export] public bool Enabled { get; set; } = true;
    /// <summary>可拖入回弹拉杆或压力踏板。留空时自动运行。</summary>
    [Export] public Node2D? ControlSource { get; set; }
    /// <summary>控制源激活期间启动、暂停或反向。拉杆回弹后恢复，未接控制源时始终沿 Direction 运行。</summary>
    [Export] public BeltControlMode ControlMode { get; set; } = BeltControlMode.RunWhileActive;
    /// <summary>本地输送方向。反向时取负，长度不影响带速。</summary>
    [Export] public Vector2 Direction { get; set; } = Vector2.Down;
    /// <summary>每秒移动的本地像素数。</summary>
    [Export(PropertyHint.Range, "0,2000,1,or_greater")] public float Speed { get; set; } = 180;
    [Export(PropertyHint.Range, "48,512,1,or_greater")] public float MarkSpacing { get; set; } = 192;
    [ExportGroup("Belt Lines")]
    private float _seamWidth = 3.5f, _highlightWidth = 2.25f;
    private Color _seamColor = new(0, 0, 0, .53f), _highlightColor = new(1, 1, 1, .08f);
    /// <summary>接缝宽度（贴图像素）。设为 0 可单独隐藏接缝。</summary>
    [Export(PropertyHint.Range, "0,32,0.05,or_greater,suffix:px")]
    public float SeamWidth
    {
        get => _seamWidth;
        set { _seamWidth = value; UpdateLines(); }
    }
    [Export] public Color SeamColor
    {
        get => _seamColor;
        set { _seamColor = value; UpdateLines(); }
    }
    /// <summary>接缝每侧的高光宽度（贴图像素）。设为 0 可单独隐藏高光。</summary>
    [Export(PropertyHint.Range, "0,32,0.05,or_greater,suffix:px")]
    public float HighlightWidth
    {
        get => _highlightWidth;
        set { _highlightWidth = value; UpdateLines(); }
    }
    [Export] public Color HighlightColor
    {
        get => _highlightColor;
        set { _highlightColor = value; UpdateLines(); }
    }

    [ExportGroup("Passengers")]
    [Export] public bool CarryPlayers { get; set; } = true;
    [Export] public bool CarryEnemies { get; set; } = true;
    [Export] public bool CarryFurniture { get; set; } = true;
    /// <summary>输送落稳的普通武器和投掷武器。出手、滑行或掉落动画期间由武器自身控制。</summary>
    [Export] public bool CarryWeapons { get; set; } = true;
    /// <summary>按地面锚点输送已接入地面组件的特效，连同视觉和伤害区域一起移动。</summary>
    [Export] public bool CarryGroundEffects { get; set; } = true;
    [Export] public string ExcludedGroup { get; set; } = "platform_carry_excluded";
    [Export(PropertyHint.Layers2DPhysics)] public uint FurnitureObstacleMask { get; set; } = 7;

    /// <summary>本物理帧的世界输送位移。停机时为零。</summary>
    public Vector2 Motion { get; private set; }

    private float _phase;
    private HashSet<ulong> _movingObstacles = new(), _previousObstacles = new();

    // 移动平台先处理承托。传送带在玩家输入前运行，共享每帧一次的承载限制。
    public override void _Ready()
    {
        UpdateLines();
        if (Engine.IsEditorHint()) SetPhysicsProcess(false);
        else ProcessPhysicsPriority = -90;
    }

    private void UpdateLines()
    {
        if (!IsInsideTree() || !IsInstanceValid(_surface) || !IsAncestorOf(_surface!)
            || _surface!.Material is not ShaderMaterial material) return;
        void SetLineParameter(StringName name, Variant value)
        {
            // 编辑器只更新渲染结果，避免把根节点的配置重复保存到材质中。
            if (Engine.IsEditorHint()) RenderingServer.MaterialSetParam(material.GetRid(), name, value);
            else material.SetShaderParameter(name, value);
        }
        SetLineParameter("seam_width", SeamWidth);
        SetLineParameter("seam_color", SeamColor);
        SetLineParameter("highlight_width", HighlightWidth);
        SetLineParameter("highlight_color", HighlightColor);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Engine.IsEditorHint()) return;
        _movingObstacles.Clear();
        Advance((float)delta);
        // 只在家具或屏障开始或停止移动时请求更新。每帧续期会推迟其他房间的导航烘焙。
        if (!_movingObstacles.SetEquals(_previousObstacles)) NavigationRebakeCoordinator.RequestRebake(this);
        (_previousObstacles, _movingObstacles) = (_movingObstacles, _previousObstacles);
    }

    public override void _ExitTree()
    {
        if (_previousObstacles.Count > 0) NavigationRebakeCoordinator.RequestRebake(this);
        _previousObstacles.Clear();
    }

    private float TravelSign()
    {
        if (ControlSource is null) return 1;
        if (!IRunControl.TryGetActive(this, ControlSource, out bool active)) return 0;
        return ControlMode switch
        {
            BeltControlMode.PauseWhileActive => active ? 0 : 1,
            BeltControlMode.ReverseWhileActive => active ? -1 : 1,
            _ => active ? 1 : 0
        };
    }

    private void Advance(float delta)
    {
        Motion = Vector2.Zero;
        if (!Enabled || Speed <= 0 || !IsVisibleInTree() || IsQueuedForDeletion()
            || !WorldInteractionFocus.Valid(BeltArea) || !IsAncestorOf(BeltArea!)) return;
        // 物理输送和接缝滚动使用同一段有符号位移。保留原方向轴，换向时接缝从当前位置退回。
        float distance = Speed * delta * TravelSign();
        if (distance == 0) return;
        var direction = Direction.Normalized();
        var motion = GlobalTransform.BasisXform(direction * distance);
        if (motion.IsZeroApprox()) return;
        Motion = motion;
        if (IsInstanceValid(Surface) && IsAncestorOf(Surface!) && Surface!.Material is ShaderMaterial material && MarkSpacing > 0)
        {
            _phase = Mathf.PosMod(_phase + distance, MarkSpacing);
            material.SetShaderParameter("flow", new Vector4(direction.X, direction.Y, _phase, MarkSpacing));
        }
        if (CarryPlayers) Carry("player", motion);
        if (CarryEnemies) Carry("enemies", motion);
        if (CarryFurniture || CarryWeapons) Carry("world_items", motion);
        if (CarryGroundEffects) Carry(GroundObjectController.EffectGroup, motion);
    }

    private bool AcceptsItem(ItemDefinition? item)
    {
        if (item == null) return false;
        if (item.IsFurniture) return CarryFurniture;
        return CarryWeapons && (item.IsThrowWeapon || item.HasTag(ItemTagIds.Weapon)
            || string.Equals(item.Category, "Weapon", System.StringComparison.OrdinalIgnoreCase));
    }

    private bool CanTransport(Node2D target, GroundContactSensor? sensor)
    {
        // 只有接入地面检测的敌人参与。飞行单位也可能有启用的身体碰撞。
        bool eligible = target switch
        {
            SamplePlayer player => !player.InCompanionFlight && !player.IsDeadOrDying && !player.IsDowned,
            SampleEnemy enemy => !enemy.IsDeadOrDying && sensor?.GetParent() is EnemyFallController { IsFalling: false },
            WorldItemEntity item => item.IsPickupAvailable && AcceptsItem(item.ItemDefinition),
            RigidBodyWorldItemEntity item => AcceptsItem(item.ItemDefinition) && !LootDropMotion.IsInFlight(item),
            _ => false
        };
        return eligible && PlatformCarryPhysics.CanStand(target, sensor);
    }

    private void Carry(string group, Vector2 motion)
    {
        foreach (var node in GetTree().GetNodesInGroup(group))
        {
            var effect = node as GroundObjectController;
            if (effect != null && (effect.IsQueuedForDeletion() || !effect.CanProcess() || !effect.CanRideBelt)) continue;
            var target = effect?.PlatformTarget ?? node as Node2D;
            if (target == null || target.IsQueuedForDeletion() || !target.CanProcess()
                || !target.IsVisibleInTree() || !string.IsNullOrEmpty(ExcludedGroup) && target.IsInGroup(ExcludedGroup))
                continue;
            var sensor = effect == null ? GroundContactSensor.For(target) : null;
            if (effect == null && !CanTransport(target, sensor)) continue;
            var foot = effect?.PlatformGroundPosition ?? sensor?.GroundPosition ?? PlatformCarryPhysics.CharacterGroundPosition(target);
            if (!WorldActionInteractable.ContainsPoint(BeltArea!, foot) || !AttackContext.SameRoom(this, target)) continue;

            var before = target.GlobalPosition;
            PlatformCarryPhysics.ApplyMotion(node as IPlatformPassenger, target, motion, FurnitureObstacleMask);
            if (target is not (RigidBodyWorldItemEntity { ItemDefinition.IsFurniture: true } or DestructibleObject)
                || target.GlobalPosition.IsEqualApprox(before)) continue;
            ulong id = target.GetInstanceId();
            if (_previousObstacles.Contains(id) || NavigationRebakeCoordinator.HasNavigationSourceGeometry(target))
                _movingObstacles.Add(id);
        }
    }
}
