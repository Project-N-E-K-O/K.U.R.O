using Godot;
using System.Linq;

namespace Kuros.Systems.Puzzles;

// 已写入 .tres 的枚举值保持稳定。
public enum PuzzleKind { MultiLever = 0, Searchlight = 1, PitCrossing = 2, PlatformRelay = 3, PressurePlate = 4 }
public enum PuzzleVariable
{
    ExtraLever = 0, LeverSeconds = 1, EnemyWave = 2, // 旧波次编号保留，不再参与抽取。
    ExtraLights = 3, LightSpeedScale = 4, LightRadiusScale = 5,
    ExtraLever2 = 6, PlatformSpeedScale = 7, RemovePlatforms = 8, PlatformPhaseDelay = 9,
    ExtraPlate = 10, ExtraPlate2 = 11, PlateEnemies = 12
}

/// <summary>一项改动只调整一个变量，依赖和冲突按稳定 ID 关联，不按数组下标关联。</summary>
[Tool, GlobalClass]
public partial class PuzzleModifier : Resource
{
    [Export] public string Id { get; set; } = "";
    [Export] public PuzzleVariable Variable { get; set; }
    /// <summary>开关使用 1。计时填写回弹秒数，速度和半径填写倍率，相位延迟填写完整往返周期的比例。</summary>
    [Export] public float Value { get; set; } = 1;
    [Export] public string[] Requires { get; set; } = [];
    [Export] public string[] Conflicts { get; set; } = [];

    internal bool IsValid(PuzzleDifficultyProfile profile) => !string.IsNullOrWhiteSpace(Id) && Id == Id.Trim()
        && Requires != null && Conflicts != null && !Requires.Contains(Id) && !Conflicts.Contains(Id)
        && float.IsFinite(Value) && (profile.Kind, Variable) switch
        {
            (PuzzleKind.MultiLever, PuzzleVariable.ExtraLever or PuzzleVariable.ExtraLever2) => Value == 1,
            (PuzzleKind.MultiLever or PuzzleKind.PlatformRelay, PuzzleVariable.LeverSeconds) => Value >= .1f && Value < profile.BaseLeverSeconds,
            (PuzzleKind.PitCrossing or PuzzleKind.PlatformRelay, PuzzleVariable.PlatformSpeedScale) => Value > 1,
            (PuzzleKind.PitCrossing or PuzzleKind.PlatformRelay, PuzzleVariable.PlatformPhaseDelay) => Value is > 0 and < 1,
            (PuzzleKind.PitCrossing, PuzzleVariable.RemovePlatforms) => Value == 1,
            (PuzzleKind.Searchlight, PuzzleVariable.ExtraLights) => Value == 1,
            (PuzzleKind.Searchlight, PuzzleVariable.LightSpeedScale or PuzzleVariable.LightRadiusScale) => Value > 1,
            (PuzzleKind.PressurePlate, PuzzleVariable.ExtraPlate or PuzzleVariable.ExtraPlate2 or PuzzleVariable.PlateEnemies) => Value == 1,
            _ => false
        };

    internal bool Equivalent(PuzzleModifier other) => Variable == other.Variable && Value == other.Value
        && Requires.ToHashSet().SetEquals(other.Requires) && Conflicts.ToHashSet().SetEquals(other.Conflicts);

    internal bool CanPair(PuzzleModifier other) => Variable != other.Variable
        && !Conflicts.Contains(other.Id) && !other.Conflicts.Contains(Id)
        && Requires.All(id => id == other.Id) && other.Requires.All(id => id == Id)
        && (Requires.Length == 0 || other.Requires.Length == 0);
}
