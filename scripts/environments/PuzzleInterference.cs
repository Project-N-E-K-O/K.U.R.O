using Godot;
using Kuros.Controllers;
using Kuros.Managers;

namespace Kuros.Environments;

/// <summary>解谜房的可选干扰波次。波次负责入场校验、生成和清场，宝箱与战斗没有相互依赖。</summary>
[GlobalClass]
public partial class PuzzleInterference : Node2D
{
    [Export] public Area2D Entry { get; set; } = null!;
    [Export] public WaveSpawnManager Waves { get; set; } = null!;
    [Export] public BattleArena Arena { get; set; } = null!;

    public bool Enabled { get; private set; }
    public bool Started { get; private set; }
    public bool Cleared { get; private set; }
    public bool Locked => IsInstanceValid(Arena) && Arena.IsBattleActive;

    // 房间在入树前选定本次配置。已经开始的战斗只允许由波次自己解锁。
    public void Configure(bool enabled)
    {
        if (Started) return;
        Enabled = enabled;
        if (IsInsideTree()) ApplyEnabled();
    }

    public override void _EnterTree()
    {
        if (!IsInstanceValid(Entry) || !IsInstanceValid(Waves) || !IsInstanceValid(Arena)
            || !IsAncestorOf(Entry) || !IsAncestorOf(Waves) || !IsAncestorOf(Arena))
        {
            GD.PushError($"{GetPath()} 缺少本实例的入口、波次或战区。");
            Enabled = false;
            ProcessMode = ProcessModeEnum.Disabled;
            return;
        }

        // 只由 WaveSpawnManager 通过 RoomScope2D.AcceptsEntry 接受进场。
        // WaveStarted 在波次持锁之后、生成器开始等待前发出，不另设第二个触发器或估算刷怪时间。
        Waves.TriggerArea = Entry;
        Waves.BattleArenaPath = Waves.GetPathTo(Arena);
        Waves.WaveStarted += OnWaveStarted;
        Waves.AllWavesCleared += OnCleared;
        ApplyEnabled();
    }

    private void ApplyEnabled()
    {
        Visible = Enabled;
        ProcessMode = Enabled ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        Entry.Monitoring = Enabled && !Started;
    }

    private void OnWaveStarted(int index)
    {
        Started = true;
        Entry.Monitoring = false;
        Arena.TriggerBattleOnce(0);
    }

    private void OnCleared() => Cleared = true;

    public override void _ExitTree()
    {
        if (!IsInstanceValid(Waves)) return;
        Waves.WaveStarted -= OnWaveStarted;
        Waves.AllWavesCleared -= OnCleared;
    }
}
