using Godot;
using Kuros.Scenes;
using System;
using System.Linq;

namespace Kuros.Environments;

/// <summary>一次装配对应一份谜面。重新进入、取消输入和输错密码都不重抽。</summary>
[GlobalClass]
public partial class MusicCodeRoom : GridRoomContent, IChestCodeSource
{
    internal const int DigitCount = ChestCodeLock.DigitCount;
    /// <summary>0 为每次创建随机出题，其余值用于复现同一题。</summary>
    [Export] public int Seed { get; set; }
    public int EffectiveSeed { get; private set; }
    [Export] public ChestCodeLock Access { get; set; } = null!;
    [Export] public Godot.Collections.Array<MusicCodeStage> Stages { get; set; } = new();
    [Export] public Godot.Collections.Array<PackedScene> Instruments { get; set; } = new();
    [Export] public PackedScene PianoScene { get; set; } = null!;
    public int StageCount => Stages.Count;
    public bool EnteringCode => IsInstanceValid(Access) && Access.EnteringCode;

    public override void _Ready()
    {
        if (!IsInstanceValid(Access) || Access.GetParent() is not RewardChest chest || !IsAncestorOf(chest)
            || chest.AccessPolicy != Access || !chest.StartsLocked || chest.AllowCompanionOpen
            || StageCount != DigitCount || Stages.Any(s => !IsInstanceValid(s) || !IsAncestorOf(s) || !s.HasNumberVisual)
            || Stages.Distinct().Count() != DigitCount
            || Instruments.Count == 0 || Instruments.Any(t => !IsInstanceValid(t) || !t.CanInstantiate()))
        {
            GD.PushError($"{GetPath()} 需要四座各自绑定号牌的独立舞台、乐器场景和本房禁止代开的密码箱。");
            return;
        }

        var repeatable = Instruments.Where(scene => scene != PianoScene).ToArray();
        if (repeatable.Length == 0 || repeatable.Length == Instruments.Count)
        {
            GD.PushError($"{GetPath()} 乐器列表需要包含指定的钢琴和至少一种可重复的乐器。");
            return;
        }

        EffectiveSeed = Seed == 0 ? Random.Shared.Next(1, int.MaxValue) : Seed;
        var random = new Random(EffectiveSeed);
        var numbers = new[] { 1, 2, 3, 4 };
        for (int i = numbers.Length - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (numbers[i], numbers[j]) = (numbers[j], numbers[i]);
        }
        for (int i = 0; i < StageCount; i++)
        {
            var instruments = new PackedScene[random.Next(10)];
            // 每个位置只抽一次，避免改变同一种子下后续舞台的件数。
            bool hasPiano = false;
            for (int j = 0; j < instruments.Length; j++)
            {
                instruments[j] = hasPiano
                    ? repeatable[random.Next(repeatable.Length)]
                    : Instruments[random.Next(Instruments.Count)];
                hasPiano |= instruments[j] == PianoScene;
            }
            Stages[i].Arrange(numbers[i], instruments);
        }
        Access.Source = this;
    }

    public bool IsReadyFor(ChestCodeLock target) => target == Access && IsAncestorOf(target);

    // 直接按屏幕上各台的编号和实际乐器数量核对，不将密码转为整数。
    public bool Matches(int[] digits) => digits.Length == DigitCount && Stages.Count == DigitCount
        && Stages.All(s => IsInstanceValid(s) && !s.IsQueuedForDeletion() && IsAncestorOf(s) && s.IsVisibleInTree()
            && s.HasNumberVisual && s.NumberVisual.IsVisibleInTree()
            && s.Number is >= 1 and <= DigitCount && digits[s.Number - 1] == s.InstrumentCount)
        && Stages.Select(s => s.Number).Distinct().Count() == DigitCount;
}
