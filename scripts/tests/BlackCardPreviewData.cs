#if DEBUG
using System.Linq;
using Godot;
using Kuros.Managers;
using Kuros.Systems;

/// <summary>桌面展示使用固定的一对示例牌，沿用框架回归中的可撤销测试效果。</summary>
internal static class BlackCardPreviewData
{
    public static void Load(BuildSelectionManager builds)
    {
        builds.BlackCardPool = new();
        BlackCardProbe.AddTestCards(builds);
        var sample = builds.BlackCardPool.First(c => c.BuildClass == BuildClassConstants.Machine);
        BuildEffectDefinition Example(string source, string name, string copy) => new()
        {
            Rarity = BuildRarity.Black, BuildClass = sample.BuildClass, BlackSourceCardId = source,
            EffectId = "Preview_" + source, DisplayName = name, Description = copy, EffectEntries = sample.EffectEntries
        };
        builds.BlackCardPool = new()
        {
            Example("BuildThrow_A_002", "脉冲扩散", "放热时，每秒向周围释放脉冲\n直至热量耗尽"),
            Example("BuildReplica_B_002", "背身接应", "放热时，若正面挥空\n残影会反击身后的敌人")
        };
    }
}
#endif
