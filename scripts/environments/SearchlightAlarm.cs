using Godot;
using Kuros.Companions;
using Kuros.Scenes;

namespace Kuros.Environments;

/// <summary>管理本房激活、逐灯警报和开箱停机。每次触警只调用显式指定的攻击组件。</summary>
[GlobalClass]
public partial class SearchlightAlarm : Node2D
{
    [Export] public RoomScope2D? Scope { get; set; }
    [Export] public RewardChest? Chest { get; set; }
    [Export] public SamplePlayer? Player { get; set; }
    [Export] public P2CompanionController? Companion { get; set; }
    [Export] public Godot.Collections.Array<SearchlightBeam> Beams { get; set; } = new();
    [Export] public int Seed { get; set; } = 1;
    [ExportGroup("Alarm")]
    [Export(PropertyHint.Range, "0.1,30,0.1,or_greater")] public float AlarmSeconds { get; set; } = 3.5f;
    [Export(PropertyHint.Range, "0.05,5,0.05,or_greater")] public float ShotInterval { get; set; } = .7f;
    /// <summary>本警报下的单个攻击组件。留空仅巡逻、警示。</summary>
    [Export] public AlarmAttack? Attack { get; set; }

    public bool Active { get; private set; }
    public bool IsAlarming => Remaining > 0;
    public bool Completed { get; private set; }
    public float Remaining { get; private set; }
    public int AlarmCount { get; private set; }
    public Node2D? LastTrigger { get; private set; }
    internal AlarmAttack? ActiveAttack { get; private set; }

    private readonly RandomNumberGenerator _random = new();
    private RoomScope2D? _currentScope;
    private RewardChest? _boundChest;
    private SamplePlayer? _currentPlayer;

    public override void _EnterTree()
    {
        ProcessPhysicsPriority = 150; // 玩家、同伴和地面事件更新后。
        BindChest();
    }

    public override void _Ready()
    {
        _random.Seed = unchecked((ulong)Seed);
    }

    private void BindChest()
    {
        if (_boundChest == Chest) return;
        if (IsInstanceValid(_boundChest)) _boundChest!.Opened -= Complete;
        Stop();
        _boundChest = Chest;
        if (!IsInstanceValid(_boundChest)) return;
        _boundChest!.Opened += Complete;
        if (_boundChest.IsOpened) Complete();
    }

    private void Complete()
    {
        if (Completed) return;
        Completed = true;
        Stop();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_boundChest)) _boundChest!.Opened -= Complete;
        _boundChest = null;
        Stop();
    }

    private void Stop()
    {
        Active = false;
        LastTrigger = _currentPlayer = null;
        Remaining = 0;
        _currentScope = null;
        BindAttack(null);
        foreach (var beam in Beams)
            if (IsInstanceValid(beam)) beam.Stop();
    }

    private void BindAttack(AlarmAttack? next)
    {
        if (next == ActiveAttack) return;
        if (IsInstanceValid(ActiveAttack)) ActiveAttack!.Cancel();
        ActiveAttack = next;
    }

    private bool Present(Node2D? node) => IsInstanceValid(node) && node!.IsInsideTree()
        && !node.IsQueuedForDeletion() && node.GetWorld2D() == GetWorld2D();

    private bool InRoom(Node2D? node) => Present(node) && Scope!.Contains(node!.GlobalPosition);

    public override void _PhysicsProcess(double delta)
    {
        BindChest();
        if (Completed) return;
        if (IsInstanceValid(Chest) && Chest!.IsOpened) { Complete(); return; }
        if (Active && (_currentPlayer != Player || _currentScope != Scope)) Stop();
        if (!Present(Scope) || !InRoom(Chest) || !InRoom(Player)
            || Player!.IsDeadOrDying || Player.IsDowned || !Player.IsVisibleInTree() || !Player.CanProcess())
        {
            if (Active) Stop();
            return;
        }

        Active = true;
        _currentPlayer = Player;
        _currentScope = Scope;
        BindAttack(Present(Attack) && IsAncestorOf(Attack!) && Attack!.CanProcess() ? Attack : null);
        float dt = (float)delta;
        var player = Player.GlobalPosition;
        Vector2? partner = InRoom(Companion) && Companion!.IsVisibleInTree() && Companion.CanProcess()
            ? Companion.GlobalPosition : null;
        ActiveAttack?.Advance(dt);
        Remaining = 0;
        foreach (var beam in Beams)
        {
            if (!Present(beam)) continue;
            if (!beam.Enabled || !beam.CanProcess() || !beam.IsVisibleInTree()) { beam.Stop(); continue; }
            var contact = beam.Advance(dt, player, partner);
            bool occupied = beam.ContainsSpot(player) || (partner.HasValue && beam.ContainsSpot(partner.Value));
            var alarm = beam.TickAlarm(dt, contact.player || contact.companion, occupied, AlarmSeconds, ShotInterval);
            if (alarm.started)
            {
                AlarmCount++;
                LastTrigger = contact.player ? Player : Companion;
            }
            // 房间倒计时只供 HUD 和 NEKO 观察，不限制其他探灯开火。
            Remaining = Mathf.Max(Remaining, beam.AlarmRemaining);
            for (int i = 0; i < alarm.shots; i++) ActiveAttack?.Fire(Scope!, Player, _random);
        }
    }
}
