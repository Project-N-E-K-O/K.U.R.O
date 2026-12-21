using Godot;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2GuardSkillHandler : P2SupportSkillHandler
{
    [Export(PropertyHint.Range,"0.1,30,0.1")] public float Duration { get; set; } = 3;
    [Export] public Vector2 Size { get; set; } = new(40, 260);
    [Export] public float ForwardOffset { get; set; } = 90;
    [Export(PropertyHint.Range,"1,180,1")] public float ArcDegrees { get; set; } = 150;
    [Export(PropertyHint.Layers2DPhysics)] public uint Layer { get; set; } = 1;
    [Export] public PackedScene? ActiveEffect { get; set; }
    public override string GetHandlerTypeNormalized() => "guard";
    internal override void ScalePower(float scale) => Duration *= scale;
    internal override bool ManualOnly => true;

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        var actor = executor.Actor;
        var facing = actor.GlobalPosition.DirectionTo(choice.Aim);
        detail = "请先让同伴到位，再指定保护方向";
        if (actor.Guard != null || actor.Tasks is { BlocksSupport: true } || facing.IsZeroApprox()
            || !facing.IsFinite() || !Size.IsFinite() || Size.X <= 0 || Size.Y <= 0 || Layer == 0 || !(Duration > 0)) return false;
        var area = new P2GuardArea {
            Actor = actor, Task = actor.Tasks?.TaskId, TopLevel = true,
            CollisionLayer = Layer, CollisionMask = 0, Monitoring = false,
            MinDot = Mathf.Cos(Mathf.DegToRad(ArcDegrees * .5f)),
            Transform = new Transform2D(facing.Angle(), actor.GlobalPosition + facing * ForwardOffset)
        };
        area.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = Size } });
        actor.AddChild(area);
        actor.Guard = area;
        P2SupportExecutor.SpawnVisual(ActiveEffect, area);
        executor.Track(choice.Skill, Duration, () => {
            if (!area.Active) return false;
            area.GlobalPosition = actor.GlobalPosition + facing * ForwardOffset;
            return true;
        }, () => {
            if (GodotObject.IsInstanceValid(actor) && actor.Guard == area) actor.Guard = null;
            if (GodotObject.IsInstanceValid(area)) area.QueueFree();
        });
        detail = choice.Text;
        return true;
    }
}
