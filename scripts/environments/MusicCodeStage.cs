using Godot;

namespace Kuros.Environments;

/// <summary>舞台上的乐器只作为线索，不生成可拾取、破坏或搬走的家具。</summary>
[GlobalClass]
public partial class MusicCodeStage : Node2D
{
    public int Number { get; private set; }
    public int InstrumentCount { get; private set; }
    [Export] public Vector2 Spacing { get; set; } = new(475, 320);
    [Export] public Vector2 BaseCenter { get; set; } = new(0, 115);
    [Export] public MusicStageNumberVisual NumberVisual { get; set; } = null!;
    internal bool HasNumberVisual => IsInstanceValid(NumberVisual) && IsAncestorOf(NumberVisual)
        && !NumberVisual.IsQueuedForDeletion();

    internal void Arrange(int number, PackedScene[] instruments)
    {
        Number = number;
        NumberVisual.ShowNumber(Number);
        // 按底座定位，末排居中。场景自身负责贴图、阴影和碰撞。
        int rows = (instruments.Length + 2) / 3;
        for (int row = 0; row < rows; row++)
        {
            int columns = Mathf.CeilToInt((instruments.Length - InstrumentCount) / (float)(rows - row));
            for (int col = 0; col < columns; col++)
            {
                var body = instruments[InstrumentCount].Instantiate<StaticBody2D>();
                body.Position = BaseCenter + Spacing * new Vector2(col - (columns - 1) / 2f, row - (rows - 1) / 2f);
                AddChild(body);
                InstrumentCount++;
            }
        }
    }
}
