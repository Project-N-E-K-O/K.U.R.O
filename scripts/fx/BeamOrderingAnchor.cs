using Godot;

namespace Kuros.Fx;

/// <summary>把光束视觉作为整体排在发射者地面位置前方，保持光束与判定区的世界坐标不变。</summary>
[Tool]
public partial class BeamOrderingAnchor : Node2D
{
    [Export] public bool SortInFrontOfAttacker { get; set; } = true;
    [Export(PropertyHint.Range, "0.1,100,0.1,or_greater")] public float SortYOffset { get; set; } = 1f;

    // 附着型 ActorEffect 的 C# 基类是 Node，施加时才知道持有者。
    internal Node2D? AttachedActor { private get; set; }

    private Node2D? _effect;
    private IAttackerProvider? _source;
    private Node2D _visual = null!;
    private Vector2 _neutralPosition;

    public override void _Ready()
    {
        var parent = GetParent();
        _effect = parent as Node2D;
        _source = parent as IAttackerProvider;
        _visual = GetNode<Node2D>("Visual");
        _neutralPosition = Position;
        ProcessPriority = parent.ProcessPriority + 1;
        Synchronize();
    }

    public override void _Process(double delta) => Synchronize();

    private void Synchronize()
    {
        // 排序只移动原点。避免每帧重写视觉的旋转和缩放，长光束会放大矩阵往返的误差。
        Vector2 previous = Position;
        Vector2 visualPosition = _visual.GlobalPosition;
        var attacker = AttachedActor ?? _source?.Attacker;
        if (!Engine.IsEditorHint() && SortInFrontOfAttacker
            && GodotObject.IsInstanceValid(attacker) && !attacker!.IsQueuedForDeletion())
            GlobalPosition = new Vector2(_effect?.GlobalPosition.X ?? visualPosition.X,
                attacker.GlobalPosition.Y + SortYOffset);
        else
            Position = _neutralPosition;
        if (Position != previous) _visual.GlobalPosition = visualPosition;
    }
}
