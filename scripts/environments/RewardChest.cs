using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Systems.Loot;
using Kuros.Systems.Rewards;
using Kuros.Managers;

namespace Kuros.Environments;

/// <summary>通用宝箱：只管理解锁、一次性打开与指定位置掉落，不依赖挑战房。</summary>
public partial class RewardChest : WorldActionInteractable
{
    [Signal] public delegate void OpenedEventHandler();
    [Export] public bool StartsLocked { get; set; } = true;
    [Export] public LootDropTable? LootTable { get; set; }
    [Export] public ChestRewardProfile? RewardProfile { get; set; }
    public ChestRewardContext RewardContext { get; private set; }
    public ChestRewardSelection? SelectedReward { get; private set; }
    public void ConfigureRewardContext(int difficultyTier, int completedObjectives)
    { if (!IsOpened && SelectedReward == null) RewardContext = new(difficultyTier,completedObjectives); }
    [Export] public long RandomSeed { get; set; }
    public bool IsUnlocked { get; private set; }
    public bool IsOpened { get; private set; }
    private bool _opening;
    private readonly RandomNumberGenerator _random = new();
    private string _message = "";

    public override void _Ready()
    {
        base._Ready();
        if (RandomSeed == 0) _random.Randomize(); else _random.Seed = (ulong)RandomSeed;
        IsUnlocked = !StartsLocked;
        RefreshVisual();
    }
    public void Unlock() { IsUnlocked = true; if (IsNodeReady()) RefreshVisual(); }
    protected override bool CanActivate(GameActor actor) => IsUnlocked && !IsOpened && !_opening && (RewardProfile != null || LootTable != null);
    protected override string GetPrompt(GameActor actor) => IsOpened ? "宝箱已打开" : !IsUnlocked ? "完成挑战后解锁宝箱"
        : string.IsNullOrEmpty(_message) ? "[{KEY}] 打开宝箱" : _message;
    protected override void PerformAction(GameActor actor) => TryOpen(actor);

    public bool TryOpen(GameActor actor)
    {
        if (!CanActivate(actor) || !GodotObject.IsInstanceValid(actor) || actor.IsDeadOrDying || !actor.IsInsideTree()) return false;
        if (GodotObject.IsInstanceValid(BuildSelectionManager.Instance) && BuildSelectionManager.Instance.IsSelectionActive)
        { _message = "请先完成当前选牌"; return false; }
        _opening = true;
        ulong state = _random.State;
        try
        {
            var marker = GetNode<Marker2D>("RewardSpawn");
            var table = LootTable;
            if (RewardProfile != null)
            {
                if (SelectedReward == null)
                {
                    if (!RewardProfile.TrySelect(actor, RewardContext, _random, out var selection, out _message))
                    { _random.State = state; return false; }
                    SelectedReward = selection;
                }
                table = RewardProfile.CreateDropTable(SelectedReward!);
                state = _random.State; // 失败只重试同一份内容与运动，不重新抽奖励。
            }
            int count = LootDropSystem.SpawnLootAt(actor, GetParent(), marker.GlobalPosition, table, _random);
            if (count == 0)
            { _random.State = state; _message = "奖励暂时无法生成，请稍后重试"; return false; }
            IsOpened = true;
            IsEnabled = false; // 已开宝箱不再抢占附近奖励拾取物的交互焦点。
            RefreshVisual();
            EmitSignal(SignalName.Opened);
            return true;
        }
        finally { _opening = false; }
    }

    private void RefreshVisual()
    {
        GetNode<CanvasItem>("Visual/Closed").Visible = !IsOpened;
        GetNode<CanvasItem>("Visual/Opened").Visible = IsOpened;
        GetNode<CanvasItem>("Visual/Lock").Visible = !IsUnlocked && !IsOpened;
    }
}
