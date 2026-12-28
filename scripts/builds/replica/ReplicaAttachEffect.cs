using Godot;

namespace Kuros.Builds.Replica;

[GlobalClass]
public partial class ReplicaAttachEffect : ReplicaCardEffect
{
    [Export] public Rect2 Selection { get; set; } = new(-320, -1280, 640, 1312);
}
