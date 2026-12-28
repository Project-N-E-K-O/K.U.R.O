using Godot;
using Kuros.Companions;
using Kuros.Core.Interactions;
using Kuros.Items.World;
using System.Collections.Generic;
using System.Linq;

namespace Kuros.Environments;

/// <summary>两端共用在途警戒灯上限。玩家或同伴在过道内被照到，触发一次完整的开合。</summary>
public partial class LuggageRoom : PressurePlateRoom
{
    [Export] public TransBeltMachine LeftPort { get; set; } = null!;
    [Export] public TransBeltMachine RightPort { get; set; } = null!;
    [Export] public CollisionShape2D Shield { get; set; } = null!;
    [Export] public InkTrapdoor Passage { get; set; } = null!;
    /// <summary>两端机器共用的在途警戒灯数量上限。吞入动画结束前仍占一个名额。</summary>
    [Export(PropertyHint.Range, "1,6,1,or_greater")] public int MaxLamps { get; set; } = 1;
    /// <summary>从地板完全展开开始计时。若玩家仍在坠落，等回岸后再收起。</summary>
    [Export(PropertyHint.Range, "0,10,0.05,or_greater,suffix:s")] public float HoldOpenSeconds { get; set; } = 1;
    public bool OpenPit => IsInstanceValid(Passage) && Passage.IsOpen;
    private readonly List<(RigidBodyWorldItemEntity Item, BeltSearchlight? Scanner)> _lamps = [];
    internal IReadOnlyList<(RigidBodyWorldItemEntity Item, BeltSearchlight? Scanner)> Lamps => _lamps;
    private RoamExclusion2D _sweep = null!;
    private SamplePlayer? _triggerPlayer;
    private double _openElapsed;
    private bool _wasLit;
    private bool _finished;

    public override void _Ready()
    {
        // 输送带、机器与角色更新后采样，早于 FallController 的脚底查询。
        ProcessPhysicsPriority = 80;
        if (!Local(Passage) || !Local(Shield) || !Local(LeftPort) ||
            !Local(RightPort) || LeftPort == RightPort)
        {
            GD.PushError($"{GetPath()} 需要本房的两端机器口、遮光隔断和开合坑。");
            ProcessMode = ProcessModeEnum.Disabled;
            return;
        }
        LeftPort.FurnitureDispensed += OnDispensed;
        RightPort.FurnitureDispensed += OnDispensed;
        // 灯会扫过整条过道，任一角色触发时整块地板都危险。仅约束同伴自主路线。
        _sweep = new RoamExclusion2D { Scope = Scope, Size = Passage.PitSize };
        Passage.AddChild(_sweep);
    }

    private bool Local(Node node) => WorldInteractionFocus.Valid(node) && IsAncestorOf(node);

    private void OnDispensed(RigidBodyWorldItemEntity item)
    {
        var scanner = item.GetChildren().OfType<BeltSearchlight>().SingleOrDefault();
        if (scanner != null) scanner.Shield = Shield;
        _lamps.Add((item, scanner));
        // 出货回调内立即同步，另一端在同一物理帧也不能多出一盏。
        UpdateDispenseLimit();
    }

    private void UpdateDispenseLimit() =>
        LeftPort.DispenseBlocked = RightPort.DispenseBlocked = _lamps.Count >= Mathf.Max(1, MaxLamps);

    private void ReleaseLamps()
    {
        foreach (var (item, _) in _lamps)
            if (IsInstanceValid(item)) item.QueueFree();
        _lamps.Clear();
    }

    private bool InLight(Node2D actor)
    {
        var foot = PlatformCarryPhysics.CharacterGroundPosition(actor);
        if (!Passage.ContainsPoint(foot)) return false;
        foreach (var (item, scanner) in _lamps)
            if (scanner != null && InRoom(scanner) && item.IsAncestorOf(scanner) && scanner.Illuminates(foot))
                return true;
        return false;
    }

    private SamplePlayer? FindTriggerPlayer()
    {
        if (!PlayerPresent || _lamps.Count == 0) return null;
        bool Eligible(SamplePlayer player) => InRoom(player) && !player.IsDeadOrDying && !player.IsDowned
            && !player.IsFalling && !player.InCompanionFlight;
        foreach (var node in GetTree().GetNodesInGroup(PlayerGroup))
            if (node is SamplePlayer player && Eligible(player) && InLight(player)) return player;
        foreach (var node in GetTree().GetNodesInGroup(CompanionGroup))
            if (node is P2CompanionController { IsCompanionAvailable: true, Flight: null, Player: { } partner } companion
                && Eligible(partner) && InRoom(companion) && InLight(companion)) return partner;
        return null;
    }

    private void TickPassage(double delta)
    {
        var player = FindTriggerPlayer();
        bool entered = player != null && !_wasLit;
        _wasLit = player != null;
        // 持续照射或多盏灯重叠不重置计时，也不打断收拢动画。
        if (Passage.IsClosed && entered)
        {
            _triggerPlayer = player;
            _openElapsed = 0;
            Passage.Open();
        }
        if (!Passage.IsOpen) return;
        _openElapsed += delta;
        // 用导出值的精度比较，避免 0.6 秒在 60 Hz 下多保持一帧。
        if ((float)_openElapsed < HoldOpenSeconds || IsInstanceValid(_triggerPlayer) && _triggerPlayer!.IsFalling) return;
        _triggerPlayer = null;
        Passage.Close();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(LeftPort)) LeftPort.FurnitureDispensed -= OnDispensed;
        if (IsInstanceValid(RightPort)) RightPort.FurnitureDispensed -= OnDispensed;
        _triggerPlayer = null;
        _wasLit = false;
        ReleaseLamps();
        base._ExitTree();
    }

    public override void _PhysicsProcess(double delta)
    {
        base._PhysicsProcess(delta);
        if (_finished || WorldInteractionFocus.Suspended(this)) return;
        if (!Local(LeftPort) || !Local(RightPort) || !Local(Chest) || Chest.IsOpened || !Local(Passage))
        {
            if (Local(LeftPort)) LeftPort.Enabled = false;
            if (Local(RightPort)) RightPort.Enabled = false;
            ReleaseLamps();
            if (IsInstanceValid(_sweep)) _sweep.Enabled = false;
            if (Local(Passage)) Passage.Close();
            _triggerPlayer = null;
            _finished = true;
            return;
        }
        // 吞入时只熄灭对应的光束，家具完全回收后才释放名额。
        for (int i = _lamps.Count - 1; i >= 0; i--)
        {
            var (item, scanner) = _lamps[i];
            if (!IsInstanceValid(item)) _lamps.RemoveAt(i);
            else if (IsInstanceValid(scanner) && item.IsAncestorOf(scanner!)) scanner!.Visible = item.CanRidePlatform;
        }
        UpdateDispenseLimit();
        _sweep.Size = Passage.PitSize;
        TickPassage(delta);
    }
}
