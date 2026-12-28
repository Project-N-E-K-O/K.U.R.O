using Godot;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Systems.Puzzles;
using Kuros.Tests;
using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class SearchlightProbe
{
    private async Task CheckDifficultyPreview()
    {
        long[] Seeds() => Alarm.Beams.Where(b => b.Enabled)
            .Select(b => b.GetChildren(true).OfType<SearchlightProjection>().Single().EffectiveStrokeSeed).ToArray();
        var initialSeeds = Seeds();
        var scene = GD.Load<PackedScene>(Room.SceneFilePath);
        var original = scene.Instantiate<SearchlightRoom>();
        float speedScale = original.Profile.Modifiers.Single(m => m.Variable == PuzzleVariable.LightSpeedScale).Value;
        float radiusScale = original.Profile.Modifiers.Single(m => m.Variable == PuzzleVariable.LightRadiusScale).Value;
        var seeded = scene.Instantiate<SearchlightRoom>();
        seeded.Name = "AnotherHall";
        seeded.Tier = PuzzleTier.Hard;
        seeded.Seed = -64;
        seeded.Position = new(19000, 1700);
        seeded.Rotation = .22f;
        seeded.Scale = new(-.9f, 1.1f);
        AddChild(seeded);
        Check(seeded.Profile.TrySelect(PuzzleTier.Normal, seeded.Seed, out var normal, out _)
            && seeded.Selection is { Tier: PuzzleTier.Hard } roll && roll.Ids.Contains(normal.Ids.Single())
            && seeded.Profile == ((SearchlightRoom)_preview.Trial.Room).Profile && !seeded.Alarm.Active,
            "the room itself selects a seeded pair before any player or preview is attached");
        // 游戏返回已探索房间时角色离开再回来，整房及其家具始终留在场景树中。
        var saved = seeded.Alarm.Beams.Select(l => (l.Enabled, l.Radius, l.Speed)).ToArray();
        var entry = seeded.ToGlobal(Room.ToLocal(_preview.Entrance!.GlobalPosition));
        var initial = Player.GlobalPosition;
        seeded.Alarm.Player = Player;
        for (int i = 0; i < 2; i++)
        {
            Player.GlobalPosition = entry;
            await Frames(3);
            Check(seeded.Alarm.Active && !Alarm.Active && saved.SequenceEqual(seeded.Alarm.Beams.Select(l => (l.Enabled, l.Radius, l.Speed))),
                "entering the transformed instance does not apply multipliers twice");
            Player.GlobalPosition = initial;
            await Frames(3);
            Check(Alarm.Active && !seeded.Alarm.Active, "only the occupied room keeps patrolling");
        }
        seeded.QueueFree();
        Check(Seeds().SequenceEqual(initialSeeds), "recreating projections on room re-entry keeps the original stroke seeds");

        var start = Scope.ToLocal(_preview.Entrance!.GlobalPosition);
        var bridge = _preview.Bridge;
        var selector = _preview.Selector;
        _preview.InkToggle.EmitSignal(BaseButton.SignalName.Pressed);
        Check(Alarm.Beams.Where(b => b.Enabled).All(b => !b.GetChildren(true).OfType<SearchlightProjection>().Single().HandDrawn),
            "the preview can turn off the ink on all live lamps");
        _preview.InkToggle.EmitSignal(BaseButton.SignalName.Pressed);
        Check(Alarm.Beams.All(b => b.HandDrawn) && Seeds().SequenceEqual(initialSeeds),
            "the preview restores hand-drawn outlines without rolling new strokes");
        Check(selector.ItemCount == 8 && bridge.SimulateMove(Alarm.Beams[0].SpotGlobalPosition, true),
            "seven presets plus a tier roll are available with a pending external proposal");
        string proposal = bridge.PendingId;
        try
        {
            foreach (var layout in Enum.GetValues<ChallengeRoomPreview.Layout>())
            {
                if (layout == ChallengeRoomPreview.Layout.ByTier) continue;
                var old = _preview.Trial;
                int version = bridge.ContextVersion;
                selector.Select((int)layout);
                selector.EmitSignal(OptionButton.SignalName.ItemSelected, selector.Selected);
                await Until(() => _preview.Trial != old);
                await Frames(6);
                var room = (SearchlightRoom)_preview.Trial.Room;
                var ids = layout == ChallengeRoomPreview.Layout.Base ? "" : layout.ToString();
                Check(!IsInstanceValid(old) && room.Selection != null && string.Concat(room.Selection.Ids) == ids
                    && (int)room.Selection.Tier == ids.Length && Alarm.Active && !Alarm.IsAlarming
                    && Scope.ToLocal(Player.GlobalPosition).DistanceTo(start) < 1 && bridge.ContextVersion > version
                    && bridge.PendingId == "" && !bridge.ApprovePending(proposal) && bridge.Companion == Companion
                    && bridge.Scope == Scope, layout + " resets the right trial, entrance and NEKO context");

                int n = ids.Contains('A') ? 10 : 8;
                var enabled = Alarm.Beams.Where(l => l.Enabled).ToArray();
                Check(enabled.Length == n && room.ExtraLights.Count == 2
                    && Alarm.AlarmSeconds == original.Alarm.AlarmSeconds && Alarm.ShotInterval == original.Alarm.ShotInterval
                    && Throw.ThrowScene == ((AlarmThrowAttack)original.Alarm.Attack!).ThrowScene, layout + " leaves the Guard3 penalty unchanged");
                var mask = (ShaderMaterial)Cover.Material;
                var radii = mask.GetShaderParameter("light_radii").AsFloat32Array();
                using var observation = JsonDocument.Parse(bridge.HandleJson("{\"op\":\"kuro_observe\"}"));
                var hazards = observation.RootElement.GetProperty("hazards");
                var spots = hazards.GetProperty("spots");
                Check(mask.GetShaderParameter("light_count").AsInt32() == n + 1 && spots.GetArrayLength() == n
                    && hazards.GetProperty("avoid").GetArrayLength() == n && Companion.ActiveRoamExclusions.Count == n,
                    layout + " mask, NEKO and Yui see exactly the active lights");
                for (int i = 0; i < Alarm.Beams.Count; i++)
                {
                    var lamp = Alarm.Beams[i];
                    var source = original.Alarm.Beams[i];
                    bool on = source.Enabled || (ids.Contains('A') && room.ExtraLights.Contains(lamp));
                    float speed = source.Speed * (on && ids.Contains('B') ? speedScale : 1);
                    float radius = source.Radius * (on && ids.Contains('C') ? radiusScale : 1);
                    var area = lamp.GetChildren().OfType<SearchlightSweep>().Single();
                    bool valid = lamp.Enabled == on && lamp.Radius == radius && lamp.Speed == speed
                        && lamp.DepthRatio == source.DepthRatio && lamp.TravelOffset == source.TravelOffset
                        && lamp.Position == source.Position && lamp.Phase == source.Phase && area.IsActive == on;
                    if (on)
                    {
                        int index = Array.IndexOf(enabled, lamp);
                        var spot = spots[index];
                        Vector2 Axis(string key) => new(spot.GetProperty(key)[0].GetSingle(), spot.GetProperty(key)[1].GetSingle());
                        var projection = lamp.GetChildren(true).OfType<HealingParticles>().Single();
                        valid &= radii[index + 1] == radius && projection.Radius == radius && projection.DepthRatio == lamp.DepthRatio
                            && Mathf.Abs(Axis("axis_x").DistanceTo(Axis("center")) - radius) < .01f
                            && Mathf.Abs(Axis("axis_y").DistanceTo(Axis("center")) - radius * lamp.DepthRatio) < .01f
                            && area.Size.IsEqualApprox(lamp.TravelOffset.Abs() + 2 * (lamp.SpotRadii + Vector2.One * area.SafetyMargin))
                            && lamp.ContainsSpot(lamp.SpotGlobalPosition + Vector2.Right * (radius - 1))
                            && !lamp.ContainsSpot(lamp.SpotGlobalPosition + Vector2.Right * (radius + 1));
                    }
                    if (!valid) throw new InvalidOperationException($"{layout}: inconsistent beam {lamp.Name}");
                }
                Check(!Companion.TryPlanRoam(enabled[0].SpotGlobalPosition, out _)
                    && !bridge.SimulateMove(enabled[0].SpotGlobalPosition, false),
                    layout + " beam geometry matches presentation, contact and autonomous avoidance");

                if (layout == ChallengeRoomPreview.Layout.AC)
                {
                    _preview.ShowSweeps = true;
                    await Frames(3);
                    Capture("difficulty-ac");
                    _preview.ShowSweeps = false;
                }
            }

            // 在加速且扩大的真实接触边缘触警，随后重开，不保留弹幕、灯的旧倍率和请求。
            Player.TestInvincible = true;
            var active = Alarm.Beams.First(l => l.Enabled);
            Player.GlobalPosition = active.SpotGlobalPosition + Vector2.Right * (active.Radius * .95f);
            await Until(() => Throw.ShotsFired > 0);
            var previous = Alarm;
            var beforeRestart = Seeds();
            _preview.Restart.EmitSignal(BaseButton.SignalName.Pressed);
            await Until(() => previous != Alarm);
            await Frames(7);
            Check(Seeds().Length == beforeRestart.Length && !Seeds().SequenceEqual(beforeRestart),
                "a new instance of the same room refreshes its strokes");
            Check(!IsInstanceValid(previous) && Alarm.Active && Throw.ShotsFired == 0 && Alarm.AlarmCount == 0
                && Throw.PendingShots == 0 && Alarm.Beams[0].Speed == original.Alarm.Beams[0].Speed * speedScale
                && Alarm.Beams[0].Radius == original.Alarm.Beams[0].Radius * radiusScale, "restart during an alarm uses fresh base values");
        }
        finally { original.Free(); }
    }
}
