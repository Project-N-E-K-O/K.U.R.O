using Godot;

namespace Kuros.Environments;

/// <summary>罐体的单一时间线与碰撞表现，不决定配对、交互、玩家状态或传送目的地。</summary>
public partial class HiddenPortalPodVisual : Node
{
    public enum CollisionMode { Hidden, Rising, Open }
    public CollisionMode Mode { get; private set; }
    public AnimationPlayer Timeline { get; private set; } = null!;
    public CollisionShape2D LiftShape { get; private set; } = null!;
    public StaticBody2D LiftBody { get; private set; } = null!;
    public StaticBody2D CabinWalls { get; private set; } = null!;
    public AnimatedSprite2D Front { get; private set; } = null!;
    public AnimatedSprite2D Back { get; private set; } = null!;
    public AnimatedSprite2D ObstructionWarning { get; private set; } = null!;

    public override void _Ready()
    {
        var root = GetParent();
        Timeline = root.GetNode<AnimationPlayer>("AnimationPlayer");
        Front = root.GetNode<AnimatedSprite2D>("FrontSort/front");
        Back = root.GetNode<AnimatedSprite2D>("BackSort/back");
        ObstructionWarning = root.GetNode<AnimatedSprite2D>("ObstructionWarning");
        LiftBody = root.GetNode<StaticBody2D>("LiftBlock");
        LiftShape = LiftBody.GetNode<CollisionShape2D>("CollisionShape2D");
        CabinWalls = root.GetNode<StaticBody2D>("CabinWalls");
        Front.Stop(); Back.Stop();
    }

    public void SetObstructionWarning(bool show)
    {
        if (show)
        {
            if (ObstructionWarning.Visible && ObstructionWarning.IsPlaying()) return;
            ObstructionWarning.Frame = 0;
            ObstructionWarning.FrameProgress = 0;
            ObstructionWarning.Show();
            ObstructionWarning.Play("blocked");
        }
        else { ObstructionWarning.Stop(); ObstructionWarning.Hide(); }
    }

    public void PlayHidden() { SetObstructionWarning(false); SetCollisionMode(CollisionMode.Hidden); Play("idle_hidden"); }
    public void PlayRise() { SetObstructionWarning(false); SetCollisionMode(CollisionMode.Rising); Play("up"); }
    public void PlayDescent()
    {
        SetObstructionWarning(false);
        // 玩家尚在罐内，下降期间不能把完整圆挡重新套在玩家身上。
        SetCollisionMode(CollisionMode.Open);
        Play("down");
    }
    public void ShowOpen()
    {
        Play("up");
        Timeline.Seek(Timeline.CurrentAnimationLength, true);
        Timeline.Pause();
        SetCollisionMode(CollisionMode.Open);
    }

    private void Play(StringName animation)
    {
        Front.Stop(); Back.Stop();
        Timeline.SpeedScale = 1f;
        Timeline.Play(animation);
        Timeline.Advance(0);
    }

    private void SetCollisionMode(CollisionMode mode)
    {
        Mode = mode;
        LiftShape.SetDeferred(CollisionShape2D.PropertyName.Disabled, mode != CollisionMode.Rising);
        foreach (var node in CabinWalls.GetChildren())
            if (node is CollisionShape2D shape)
                shape.SetDeferred(CollisionShape2D.PropertyName.Disabled, mode != CollisionMode.Open);
    }

    public bool IsLiftFootprintClear(uint collisionMask, PhysicsBody2D? enteringActor = null, bool ignoreTravelers = false)
    {
        if (LiftShape.Shape == null) return false;
        var excluded = new Godot.Collections.Array<Rid> { LiftBody.GetRid(), CabinWalls.GetRid() };
        if (GodotObject.IsInstanceValid(enteringActor)) excluded.Add(enteringActor!.GetRid());
        if (ignoreTravelers)
            foreach (var node in GetTree().GetNodesInGroup("player"))
                if (node is PhysicsBody2D player) excluded.Add(player.GetRid());
        if (ignoreTravelers || GodotObject.IsInstanceValid(enteringActor))
        {
            foreach (var node in GetTree().GetNodesInGroup("companions"))
                if (node is PhysicsBody2D companion) excluded.Add(companion.GetRid());
        }
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = LiftShape.Shape, Transform = LiftShape.GlobalTransform, CollisionMask = collisionMask,
            CollideWithAreas = false, CollideWithBodies = true, Margin = 1f,
            Exclude = excluded
        };
        return LiftBody.GetWorld2D().DirectSpaceState.IntersectShape(query, 1).Count == 0;
    }
}
