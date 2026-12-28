using Godot;
using Kuros.Audio;
using Kuros.Companions;
using Kuros.Controllers;
using Kuros.Core.Interactions;
using Kuros.Fx;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Puzzles;

namespace Kuros.Environments;

/// <summary>每个物理帧汇总本房角色和落地家具，再一次性更新踏板。</summary>
[GlobalClass]
public partial class PressurePlateRoom : GridRoomContent
{
    [Export] public RoomScope2D Scope { get; set; } = null!;
    [Export] public bool UseOwningRoomScope { get; set; }
    [Export] public RewardChest Chest { get; set; } = null!;
    /// <summary>场景中配置基础踏板，入树后包含所选的额外踏板。</summary>
    [Export] public Godot.Collections.Array<PressurePlate> Plates { get; set; } = new();
    [Export] public StringName PlayerGroup { get; set; } = "player";
    [Export] public StringName CompanionGroup { get; set; } = "companions";
    [Export] public StringName ItemGroup { get; set; } = "world_items";

    [ExportGroup("Difficulty")]
    [Export] public PuzzleDifficultyProfile? Profile { get; set; }
    [Export] public PuzzleTier Tier { get; set; }
    [Export] public int Seed { get; set; }
    [Export] public PressurePlate? ExtraPlate { get; set; }
    [Export] public PressurePlate? ExtraPlate2 { get; set; }
    [Export] public WaveSpawnManager? EnemyWave { get; set; }
    public string[]? ReplayIds { get; set; }
    public PuzzleSelection? Selection { get; private set; }

    private PressurePlate[] _required = [];
    private bool[] _pressed = [];
    private WaveSpawnManager? _wave;
    public int PlateCount => _required.Length;
    public int LitCount { get; private set; }
    internal bool PlayerPresent { get; private set; }
    public bool AllLit => PlateCount > 0 && LitCount == PlateCount && ValidLayout();

    public override void _EnterTree()
    {
        // 双格内容使用模板提供的唯一范围。只有归属本实例的祖先可提供范围。
        if (UseOwningRoomScope)
            Scope = RoomScope2D.TryResolveMember(this, out var room) && room != null
                && room.GetParent().IsAncestorOf(this) ? room : null!;
        // 入树后删除或替换引用不能减少解锁条件。
        if (_required.Length != 0) return;
        if (!ConfigureLayout(out var error))
        {
            GD.PushError($"{GetPath()} {error}");
            ProcessMode = ProcessModeEnum.Disabled;
            return;
        }
        _required = [.. Plates];
        _pressed = new bool[PlateCount];
    }

    private bool ConfigureLayout(out string error)
    {
        error = "请为压力踏板房配置两块基础踏板、两个独立的追加踏板与本房难度资源。";
        // 旧固定布局无需配置难度资源，所有已绑定踏板均为必需。
        if (Profile == null)
            return ExtraPlate == null && ExtraPlate2 == null && EnemyWave == null && Plates.Count > 0;
        bool Local(Node? node) => IsInstanceValid(node) && IsAncestorOf(node!);
        if (Profile.Kind != PuzzleKind.PressurePlate || Plates.Count != 2 || Plates[0] == Plates[1]
            || !Local(Plates[0]) || !Local(Plates[1]) || !Local(ExtraPlate) || !Local(ExtraPlate2)
            || ExtraPlate == ExtraPlate2 || Plates.Contains(ExtraPlate!) || Plates.Contains(ExtraPlate2!))
            return false;
        bool valid = ReplayIds == null
            ? Profile.TrySelect(Tier, Seed, out var selected, out error)
            : Profile.TryForce(ReplayIds, out selected, out error);
        if (!valid) return false;
        if (error.Length > 0) GD.PushWarning($"{GetPath()} {error}");

        bool interference = selected.Has(PuzzleVariable.PlateEnemies);
        if ((interference || EnemyWave != null) && (!Local(EnemyWave) || EnemyWave!.SpawnOnReady
            || EnemyWave.TriggerArea != null || !EnemyWave.TriggerOnce || !EnemyWave.BattleArenaPath.IsEmpty))
        {
            error = "敌人干扰需要本房的单次波次，由踏板房触发，不绑定锁门或自动触发。";
            return false;
        }
        if (EnemyWave != null)
        {
            EnemyWave.Hide();
            EnemyWave.ProcessMode = ProcessModeEnum.Disabled;
            if (interference) _wave = EnemyWave;
        }
        Selection = selected;
        Plates = Plates.Duplicate();
        ConfigureExtra(ExtraPlate!, selected.Has(PuzzleVariable.ExtraPlate));
        ConfigureExtra(ExtraPlate2!, selected.Has(PuzzleVariable.ExtraPlate2));
        return true;
    }

    private void ConfigureExtra(PressurePlate plate, bool enabled)
    {
        plate.Visible = enabled;
        plate.ProcessMode = enabled ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        if (enabled) Plates.Add(plate);
    }

    // 已出场的敌人随玩家离房暂停。波次自行记录首次触发和死亡，开箱由房间收尾组件处理。
    private void SetEncounterActive(bool active)
    {
        if (!IsInstanceValid(_wave) || !IsAncestorOf(_wave!) || _wave!.IsEncounterCompleted
            || _wave.Visible == active) return;
        _wave.Visible = active;
        _wave.ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        if (active) _wave.StartWaves();
        else EnemyAttackLifetime.Clear(GetTree(), _wave.SpawnedEnemyIds);
    }

    public override void _ExitTree()
    {
        PlayerPresent = false;
        SetEncounterActive(false);
        if (UseOwningRoomScope) Scope = null!;
    }

    private bool Owns(Node2D node) => WorldInteractionFocus.Valid(node) && IsAncestorOf(node)
        && node.GetWorld2D() == Scope.GetWorld2D() && node.IsVisibleInTree() && node.CanProcess()
        && Scope.Contains(node.GlobalPosition);

    private bool ValidLayout()
    {
        if (!WorldInteractionFocus.Valid(this) || !WorldInteractionFocus.Valid(Scope)
            || !(UseOwningRoomScope ? Scope.GetParent().IsAncestorOf(this) : IsAncestorOf(Scope))
            || !Owns(Chest) || Plates.Count != PlateCount) return false;
        for (int i = 0; i < PlateCount; i++)
        {
            var plate = _required[i];
            if (plate != Plates[i] || !Owns(plate) || Plates.IndexOf(plate) != i)
                return false;
        }
        return true;
    }

    internal bool InRoom(Node2D actor) => WorldInteractionFocus.Valid(Scope) && WorldInteractionFocus.Valid(actor)
        && actor.IsVisibleInTree() && actor.CanProcess() && actor.GetWorld2D() == Scope.GetWorld2D()
        && Scope.Contains(actor.GlobalPosition) && RoomScope2D.TryResolveMember(actor, out var room) && room == Scope;

    public override void _PhysicsProcess(double delta)
    {
        if (WorldInteractionFocus.Suspended(this)) return;
        if (!ValidLayout())
        {
            PlayerPresent = false;
            SetEncounterActive(false);
            return;
        }
        System.Array.Clear(_pressed);
        bool occupied = false;
        foreach (var node in GetTree().GetNodesInGroup(PlayerGroup))
            if (node is SamplePlayer player && InRoom(player))
            {
                occupied = true;
                if (player is { IsDeadOrDying: false, IsDowned: false, IsFalling: false, InCompanionFlight: false })
                    Sample(PlatformCarryPhysics.CharacterGroundPosition(player));
            }
        PlayerPresent = occupied;
        SetEncounterActive(occupied);
        foreach (var node in GetTree().GetNodesInGroup(CompanionGroup))
            if (node is P2CompanionController { IsCompanionAvailable: true, Flight: null, Player: { } partner } companion
                && InRoom(partner) && InRoom(companion)) Sample(PlatformCarryPhysics.CharacterGroundPosition(companion));
        foreach (var node in GetTree().GetNodesInGroup(ItemGroup))
            if (node is RigidBodyWorldItemEntity { ItemDefinition.IsFurniture: true, CanRidePlatform: true } item
                && !Kuros.Systems.Loot.LootDropMotion.IsInFlight(item) && InRoom(item))
                Sample(item.PlatformGroundPosition);

        bool wasFull = LitCount == PlateCount;
        LitCount = 0;
        for (int i = 0; i < PlateCount; i++)
        {
            _required[i].SetPressed(_pressed[i]);
            if (_pressed[i]) LitCount++;
        }
        if (!wasFull && LitCount == PlateCount && !Chest.IsUnlocked
            && AudioManager.Instance is { } audio && audio.Cooperation?.ChestReady is { } cue)
            audio.PlayAt(cue, Chest);
    }

    private void Sample(Vector2 foot)
    {
        if (!Scope.Contains(foot)) return;
        for (int i = 0; i < PlateCount; i++)
            _pressed[i] |= _required[i].ContainsFoot(foot);
    }
}
