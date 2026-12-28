using Godot;
using Kuros.Core;

namespace Kuros.Effects;

/// <summary>由受击方显式指定无人机破坏时允许眩晕的角色。</summary>
[GlobalClass]
public partial class DroneStunTarget : Area2D
{
    [Export] public GameActor? Recipient { get; set; }

    public GameActor? Resolve(Node2D source)
        => AttackContext.Live(Recipient) && Recipient.IsAncestorOf(this)
            && AttackContext.SameRoom(source, Recipient) && !IsQueuedForDeletion()
            ? Recipient : null;
}
