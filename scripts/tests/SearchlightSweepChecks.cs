using Godot;
using Kuros.Environments;
using System.Linq;
using System.Threading.Tasks;

public partial class SearchlightProbe
{
    private async Task CheckSweepGeometry()
    {
        // 正式灯的 Sweep 与灯同向。原本的手工矩形不能限制升档后的避让范围。
        foreach (var lamp in Alarm.Beams)
        {
            var area = lamp.GetChildren().OfType<SearchlightSweep>().Single();
            Check(area.AutoFit && area.IsActive == lamp.Enabled && (!lamp.Enabled ||
                area.Position.IsEqualApprox(lamp.TravelOffset * .5f) &&
                area.Size.IsEqualApprox(lamp.TravelOffset.Abs() + 2 * (lamp.SpotRadii + Vector2.One * area.SafetyMargin))),
                $"authored sweep covers the entire enabled route of {lamp.Name}");
        }

        var rig = new Node2D { Position = new(-180, 220), Rotation = .31f, Scale = new(-1.1f, .75f) };
        var rail = new Node2D { Position = new(27, 6), Rotation = -.73f, Scale = new(.9f, 1.6f) };
        var light = new SearchlightBeam { Name = "Scout", Radius = 180, DepthRatio = .5f, TravelOffset = new(-60, 350) };
        var zone = new SearchlightSweep
        {
            Name = "Lane", Alarm = Alarm, Scope = Scope, Lights = new() { light },
            AutoFit = true, SafetyMargin = 9, Size = Vector2.Zero
        };
        var manual = new SearchlightSweep { Alarm = Alarm, Scope = Scope, Lights = new() { light },
            Size = new(57, 81), Position = new(-12, 9) };
        var other = new SearchlightBeam { Name = "Relay", Position = new(920, -200), Enabled = false };
        var foreign = new SearchlightBeam { Name = light.Name, Position = new(3500, 0) };
        AddChild(foreign);
        Alarm.Beams.Add(light);
        Alarm.Beams.Add(other);
        Alarm.Beams.Add(foreign);
        rig.AddChild(rail);
        rail.AddChild(light);
        light.AddChild(zone);
        light.AddChild(manual);
        rig.AddChild(other);
        Room.AddChild(rig);

        Check(zone.Size.IsEqualApprox(new(438, 548)) && zone.Position.IsEqualApprox(new(-30, 175)),
            "auto-fit initializes negative travel, elliptical depth and extra clearance on ready");
        light.TravelOffset = new(270, -130);
        light.Radius = 105;
        light.DepthRatio = .4f;
        Check(zone.IsActive && zone.Position.IsEqualApprox(new(135, -65)) && zone.Size.IsEqualApprox(new(498, 232))
            && manual.IsActive && manual.Position == new Vector2(-12, 9) && manual.Size == new Vector2(57, 81),
            "same-frame route and radius changes leave manual areas untouched");

        // 独立父级下验证两端的整个椭圆。反向检查一圈取样也接近每条边，拒绝过大的保守矩形。
        zone.Reparent(rig, false);
        zone.Rotation = .64f;
        zone.Scale = new(.82f, -1.21f);
        bool TightFit()
        {
            if (!zone.IsActive) return false;
            var half = zone.Size * .5f - Vector2.One * zone.SafetyMargin;
            var farthest = Vector2.Zero;
            foreach (var endpoint in new[] { Vector2.Zero, light.TravelOffset })
                for (int i = 0; i < 128; i++)
                {
                    var edge = endpoint + light.SpotRadii * Vector2.FromAngle(i * Mathf.Tau / 128);
                    farthest = farthest.Max(zone.ToLocal(light.ToGlobal(edge)).Abs());
                }
            return farthest.DistanceTo(half) < .2f && zone.GlobalPosition.DistanceTo(light.ToGlobal(light.TravelOffset * .5f)) < .01f;
        }
        Check(TightFit(), "rotated and mirrored independent parents preserve the ellipse sweep");
        rail.Rotation += .37f;
        rail.Scale = new(1.5f, .55f);
        rig.Rotation -= .22f;
        zone.Lights.Add(other);
        zone.Lights.Add(foreign);
        Check(TightFit(), "updated parent transforms ignore disabled and foreign duplicate lights");
        other.Enabled = true;
        Check(zone.Contains(other.GlobalPosition) && zone.Contains(light.ToGlobal(light.TravelOffset)),
            "an enabled second light expands the shared area");
        other.Hide();
        Check(TightFit(), "hiding the second light releases only its route");
        light.Enabled = false;
        Check(!zone.IsActive, "no remaining local beam leaves no autonomous exclusion");
        light.Enabled = true;
        Check(TightFit(), "reenabling the source reconstructs its original area");

        Alarm.Beams.Remove(foreign);
        Alarm.Beams.Remove(other);
        Alarm.Beams.Remove(light);
        foreign.QueueFree();
        light.QueueFree();
        await Frames(2);
        Check(!zone.IsActive && !zone.RefreshGeometry(), "freed light references cannot substitute another room's hazard");
        rig.QueueFree();
        await Frames(2);
    }
}
