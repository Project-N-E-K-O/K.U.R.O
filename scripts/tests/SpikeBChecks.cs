using Godot;
using Kuros.Core;
using Kuros.Effects;
using System;
using System.Linq;

namespace Kuros.Tests;

public partial class SpikeBChecks : Node2D
{
    private static void Check(bool valid, string detail)
    {
        if (!valid) throw new InvalidOperationException(detail);
    }

    private async System.Threading.Tasks.Task Steps(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    public override async void _Ready()
    {
        try
        {
            var single = GD.Load<PackedScene>("res://resources/effects/SpikeB.tscn").Instantiate<SpikeB>();
            var grid = GD.Load<PackedScene>("res://resources/effects/SpikeBGrid.tscn").Instantiate<SpikeB>();
            var bodyFrames = single.Sprite!.SpriteFrames;
            var edgeFrames = single.Outline!.SpriteFrames;
            Check(bodyFrames != edgeFrames, "separate outline frames");
            int frames = bodyFrames.GetFrameCount("default");
            Check(frames == edgeFrames.GetFrameCount("default"), "aligned frame counts");
            for (int i = 0; i < frames; i++)
            {
                var texture = bodyFrames.GetFrameTexture("default", i);
                if (i > 0) Check(texture.ResourcePath.EndsWith($"SpikeB_{i-1:D3}.png"), "body sequence");
                Check(edgeFrames.GetFrameTexture("default", i) ==
                    bodyFrames.GetFrameTexture("default", i < single.FirstOutlineFrame ? 0 : i), "outline sequence");
            }
            var parent = new Node2D { Position = new(250, 120), Rotation = 0.4f, Scale = Vector2.One * 1.2f };
            AddChild(parent);
            grid.Sprite!.Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/materials/sparkling.gdshader") };
            parent.AddChild(grid);
            var visuals = grid.GetChildren().OfType<AnimatedSprite2D>().Where(v => v.Material is ShaderMaterial m && m.Shader == ((ShaderMaterial)grid.Sprite.Material).Shader).ToArray();
            int count = grid.GridSize.X * grid.GridSize.Y;
            Check(visuals.Length == count && visuals.All(v => v.Scale.IsEqualApprox(Vector2.One * 0.33f)), "sprite layout");
            Check(visuals.Select(v => v.Material).Distinct().Count() == count, "independent materials");
            Check(grid.Effect!.HitArea!.GetShapeOwners().Length == count, "grid count");
            single.Sprite!.Name = "Renamed";
            single.SpritePath = new NodePath("Renamed");
            single.Name = "Other";
            single.Effect!.HitArea!.Name = "Different";
            single.Position = new(500, 0);
            parent.AddChild(single);
            Check(single.Effect.HitArea.GetShapeOwners().Length == 1, "single count");

            var actor = new GameActor { CollisionLayer = 4, CollisionMask = 0, MaxHealth = 1000, Speed = 100, Position = single.Position };
            actor.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 5 } });
            int hits = 0;
            single.Effect.DamageDealtTo += _ => hits++;
            parent.AddChild(actor);
            await Steps(5);
            Check(visuals[0].Frame > 0 && visuals[^1].Frame == 0 && single.Sprite.Frame == frames - 1, "animated frames");
            Check(!grid.Outline!.Visible && single.Outline.Visible, "early and permanent outline");
            Check(hits == 1 && actor.Speed == 70, "permanent contact");
            parent.RemoveChild(single);
            Check(actor.Speed == 100, "unload");
            single.Free();

            var wave = GD.Load<PackedScene>("res://resources/effects/SpikeB.tscn").Instantiate<SpikeB>();
            wave.Cells = new() { new(0,0), new(1,0), new(1,1), new(1,0) };
            wave.Permanent = false;
            wave.ReverseOrder = true;
            wave.StepDelay = 0.5f;
            wave.FrameRate = 30;
            wave.HoldSeconds = 0.2f;
            wave.Position = actor.Position;
            parent.AddChild(wave);
            var area = wave.Effect!.HitArea!;
            Check(area.GetShapeOwners().Length == 3, "custom count");
            actor.Position = wave.Position + new Vector2(0,42);
            await Steps(18);
            Check(grid.Outline.Visible && grid.Outline.Frame == grid.Sprite.Frame, "extended outline");
            Check(actor.Speed == 100 && !area.OverlapsBody(actor), "hole");
            actor.Position = wave.Position + wave.CellSize;
            await Steps(4);
            Check(actor.Speed == 70, "reverse wave");
            await Steps(28);
            Check(actor.Speed == 100, "retraction");
            parent.RemoveChild(wave);
            parent.AddChild(wave);
            Check(wave.GetChildren().OfType<AnimatedSprite2D>().Count() == 6, "reentry visuals");
            Check(area.GetShapeOwners().Length == 3, "reentry");
            await Steps(22);
            Check(actor.Speed == 70, "reentry contact");
            wave.QueueFree();
            await Steps(3);
            Check(actor.Speed == 100, "interrupt");
            var pair = GD.Load<PackedScene>("res://resources/effects/SpikeB.tscn").Instantiate<SpikeB>();
            pair.GridSize = new(2, 1);
            pair.CellSize = new(50, 42);
            pair.Position = actor.Position - new Vector2(25, 0);
            hits = 0;
            pair.Effect!.DamageDealtTo += _ => hits++;
            parent.AddChild(pair);
            await Steps(5);
            Check(hits == 1 && actor.Speed == 70, "shared contact");
            await Steps(61);
            Check(hits == 2, "shared tick");
            actor.Position += new Vector2(200, 0);
            await Steps(4);
            Check(actor.Speed == 100, "walk out");
            Check(!grid.Outline.Visible && grid.Outline.Frame == grid.Sprite.Frame, "retracted outline");
            await Steps(76);
            Check(grid.GetChildren().OfType<AnimatedSprite2D>().All(v => !v.Visible && v.Frame == 0), "full grid rest");
            var contacts = grid.Effect.HitArea;
            Check(contacts.GetShapeOwners().All(id => contacts.IsShapeOwnerDisabled((uint)id)), "no resting damage");
            await Steps(35);
            Check(grid.Sprite.Visible && grid.Outline.Visible && grid.Sprite.Frame == frames - 1, "next cycle");
            GD.Print("SpikeB checks passed");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PushError(e.ToString());
            GetTree().Quit(1);
        }
    }
}
