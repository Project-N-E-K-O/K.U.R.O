using Godot;

namespace Kuros.Fx;

/// <summary>把光束视觉作为整体排在发射者地面位置前方，保持光束与判定区的世界坐标不变。</summary>
[Tool]
public partial class BeamOrderingAnchor : Node2D
{
    [Export] public bool SortInFrontOfAttacker { get; set; } = true;
    [Export(PropertyHint.Range, "0.1,100,0.1,or_greater")] public float SortYOffset { get; set; } = 1f;

    private Node2D? _effect;
    private IAttackerProvider? _source;
    private Node2D _visual = null!;
    private Vector2 _neutralPosition;

    public override void _Ready()
    {
        _effect = GetParent() as Node2D;
        _source = _effect as IAttackerProvider;
        _visual = GetNode<Node2D>("Visual");
        _neutralPosition = Position;
        if (_effect != null) ProcessPriority = _effect.ProcessPriority + 1;
        Synchronize();
    }

    public override void _Process(double delta) => Synchronize();

    private void Synchronize()
    {
        // 保存全局变换后调整排序点，反向补偿视觉；物理区始终在 effect 根下。
        Transform2D visualTransform = _visual.GlobalTransform;
        var attacker = _source?.Attacker;
        if (!Engine.IsEditorHint() && SortInFrontOfAttacker && _effect != null
            && GodotObject.IsInstanceValid(attacker) && !attacker!.IsQueuedForDeletion())
            GlobalPosition = new Vector2(_effect.GlobalPosition.X, attacker.GlobalPosition.Y + SortYOffset);
        else
            Position = _neutralPosition;
        _visual.GlobalTransform = visualTransform;
    }
}
