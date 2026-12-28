using Godot;
using Kuros.Actors.Heroes.States;
using Kuros.Environments;
using Kuros.Scenes;
using Kuros.Systems.Puzzles;
using System;
using System.Linq;
using System.Threading.Tasks;
using Layout = Kuros.Tests.ChallengeRoomPreview.Layout;

public partial class PitChallengeProbe
{
    private Kuros.UI.TimedChestIndicator ChestGauge => Trial.Room.FindChildren("*", "", true, false)
        .OfType<Kuros.UI.TimedChestIndicator>().Single();
    private async Task SelectCrossing(Layout layout)
    {
        var selector = _preview.Selector;
        var old = Trial;
        selector.Select((int)layout);
        selector.EmitSignal(OptionButton.SignalName.ItemSelected, selector.Selected);
        await Frames(10);
        Check(!IsInstanceValid(old) && _preview.CrossingPreset == layout && Trial.Room is PitCrossingRoom,
            $"crossing {layout} loaded through shared selector");
    }

    private async Task CheckCrossingLayouts()
    {
        var initial = (PitCrossingRoom)Trial.Room;
        var profile = initial.Profile;
        Check(_preview.Selector.ItemCount == 8 && profile.Kind == PuzzleKind.PitCrossing
            && profile.AvailableTiers(out var notes).SequenceEqual(Enum.GetValues<PuzzleTier>()) && notes == "",
            "crossing offers all tiers, presets and seeded selection");
        Check(!profile.TryForce(["A", "A"], out _, out _) && !profile.TryForce(["A", "B", "C"], out _, out _)
            && !profile.TryForce(["unknown"], out _, out _), "invalid crossing replays are rejected");
        for (int seed = 0; seed < 48; seed++)
        {
            if (!profile.TrySelect(PuzzleTier.Normal, seed, out var normal, out _)
                || !profile.TrySelect(PuzzleTier.Hard, seed, out var hard, out _)
                || !hard.Ids.Contains(normal.Ids.Single()) || hard.Ids.Length != 2
                || !profile.TryForce(hard.Ids.Reverse().ToArray(), out var replay, out _)
                || !replay.Ids.SequenceEqual(hard.Ids))
                throw new InvalidOperationException($"crossing seed {seed} has no stable upgrade");
        }
        var baseline = initial.CorePlatforms.Concat(initial.RemovablePlatforms)
            .OrderBy(p => p.Position.Y).Select(p => (p.Position.Y, p.Speed, Width: Support(p).Size.X)).ToArray();
        float speedScale = profile.Modifiers.Single(m => m.Id == "A" && m.Variable == PuzzleVariable.PlatformSpeedScale).Value;
        Check(baseline.Length == 5 && initial.Lever.ReturnSeconds == profile.BaseLeverSeconds && initial.Selection?.Tier == PuzzleTier.Simple,
            "unmodified crossing keeps five platforms and the original timer");
        float reducedGap = 0;
        foreach (var layout in new[] { Layout.Base, Layout.A, Layout.B, Layout.C, Layout.AB, Layout.AC, Layout.BC })
        {
            await SelectCrossing(layout);
            var room = (PitCrossingRoom)Trial.Room;
            string ids = layout == Layout.Base ? "" : layout.ToString();
            bool reduced = ids.Contains('C');
            int[] rows = reduced ? [1, 3] : [0, 1, 2, 3, 4];
            var platforms = room.FindChildren("*", "", true, false).OfType<FallMovingPlatform>()
                .OrderBy(p => p.Position.Y).ToArray();
            Check(room.Selection is { } selection && string.Concat(selection.Ids) == ids
                && (int)selection.Tier == ids.Length && room.Lever.ReturnSeconds == profile.BaseLeverSeconds && !selection.Has(PuzzleVariable.LeverSeconds)
                && platforms.Length == rows.Length && room.ActivePlatformCount == rows.Length
                && rows.Select((row,i) => platforms[i].Position.Y == baseline[row].Y
                    && Mathf.IsEqualApprox(platforms[i].Speed, baseline[row].Speed * (ids.Contains('A') ? speedScale : 1))
                    && Mathf.IsEqualApprox(Support(platforms[i]).Size.X, baseline[row].Width)).All(b => b)
                && room.FindChildren("*", "", true, false).OfType<FallSupportArea>().Count() == rows.Length
                && room.FindChildren("*", "NavigationRegion2D", true, false).Count == rows.Length + 1,
                $"{layout} correct lanes, unchanged widths, supports, navigation and timing");
            bool staggered = reduced || ids.Contains('B');
            Check(room.Selection!.Has(PuzzleVariable.PlatformPhaseDelay) == ids.Contains('B')
                && (staggered ? platforms.Select(p => p.Phase).Distinct().Count() == platforms.Length
                              : platforms.All(p => p.Phase == 0)),
                $"{layout} applies stagger without changing the selected modifiers");
            if (reduced)
            {
                float gap = Mathf.PosMod(platforms[0].Phase - platforms[1].Phase, 1f);
                if (layout == Layout.C) reducedGap = gap;
                Check(gap is > 0 and < .5f && (layout == Layout.BC ? gap > reducedGap : Mathf.IsEqualApprox(gap, reducedGap)),
                    $"{layout} reduced phase gap {gap:P1} increases only with B");
            }
            var offsets = platforms.Select(p => Mathf.Abs(p.GlobalPosition.X - room.GlobalPosition.X)).ToArray();
            Check(staggered ? offsets.Max() - offsets.Min() > 50 : offsets.All(x => Mathf.IsEqualApprox(x, offsets[0])),
                $"{layout} actual distances from the center reflect the selected timing");
            if (Rendered)
            {
                if (layout is Layout.C or Layout.AB or Layout.BC)
                {
                    _preview.Overview.ButtonPressed = true;
                    await Frames(12);
                    Save("crossing-" + ids);
                    _preview.Overview.ButtonPressed = false;
                }
            }
            else if (layout != Layout.Base)
            {
                await RunCrossingLayout(room, platforms, reduced, ids);
            }
        }
        await Reset();
        await CheckCrossingInstances();
        await FallAndRetry();
        await Reset();
        var lever = ((PitCrossingRoom)Trial.Room).Lever;
        var handle = lever.CompanionHandle!;
        Check(Trial.Companion.Tasks!.TryCommand(handle.Kind, target: handle), "Yui can hold the reduced crossing lever");
        await Until(() => handle.Holder == Trial.Companion);
        await Frames(Mathf.CeilToInt(lever.ReturnSeconds * Engine.PhysicsTicksPerSecond) + 8);
        Check(lever.Held && lever.WindowOpen && !Trial.Chest.IsUnlocked, "held lever keeps the timed window open");
        Check(ChestGauge.Visible && ChestGauge.ShowsOpenLock && ChestGauge.Progress == 1, "held window shows the unlocked padlock");
        Save("crossing-held");
        _preview.Cracking.ButtonPressed = true;
        await Frames(10);
        Check(!IsInstanceValid(handle) && !Trial.Companion.Tasks!.IsHoldingMechanism
            && Trial.Room is PitCrossingRoom { ActivePlatformCount: 2 }, "reloading BC releases the old holder");
        await CheckAdvanceOrder();
        _preview.Cracking.ButtonPressed = false;
        await Frames(10);
    }

    private async Task CheckCrossingInstances()
    {
        var original = (PitCrossingRoom)Trial.Room;
        var host = new Node2D { Position = new(16000, 3200), Rotation = -.3f };
        host.AddChild(new RoomScope2D { Bounds = Trial.Scope.Bounds });
        var copy = GD.Load<PackedScene>(original.SceneFilePath).Instantiate<PitCrossingRoom>();
        copy.Name = "AlternativeRoute";
        var target = copy.CorePlatforms[1];
        target.Name = "Shuttle";
        target.Speed *= .9f;
        float expected = target.Speed * copy.Profile.Modifiers.Single(m => m.Variable == PuzzleVariable.PlatformSpeedScale).Value;
        copy.ReplayIds = ["A"];
        host.AddChild(copy);
        AddChild(host);
        await Frames(6);
        var current = target.GlobalPosition;
        var selection = copy.Selection;
        _preview.GaugePreview.ButtonPressed = true;
        await Frames(2);
        current = target.GlobalPosition;
        Check(ChestGauge.Visible && !copy.FindChildren("*", "", true, false)
            .OfType<Kuros.UI.TimedChestIndicator>().Single().Visible, "only the player's room displays a chest gauge");
        _preview.GaugePreview.ButtonPressed = false;
        Check(copy.ActivePlatformCount == 5 && original.ActivePlatformCount == 2
            && copy.Lever.ReturnSeconds == original.Lever.ReturnSeconds && target.Phase == 0 && original.CorePlatforms.Select(p => p.Phase).Distinct().Count() == 2 && Mathf.IsEqualApprox(target.Speed, expected),
            "rotated neighbouring copy scales its own authored speed and retains all rows");
        host.RemoveChild(copy);
        host.AddChild(copy);
        Check(target.GlobalPosition.IsEqualApprox(current) && copy.Selection == selection && Mathf.IsEqualApprox(target.Speed, expected),
            "re-entering preserves motion and never applies a second multiplier");
        host.QueueFree();
        await Frames(4);
        Check(!IsInstanceValid(copy) && original.CorePlatforms.All(p => p.CanAttachEffects), "unloading a neighbour preserves BC");
    }

    private async Task CheckReturnBridge(PitCrossingRoom room)
    {
        var platforms = room.CorePlatforms.Concat(room.RemovablePlatforms).ToArray();
        var hazard = room.FindChildren("*", "", true, false).OfType<FallHazardArea>().Single()
            .GetChildren().OfType<CollisionShape2D>().Single();
        float center = (hazard.GlobalTransform * hazard.Shape.GetRect()).GetCenter().X;
        bool Centered() => platforms.All(p => Mathf.IsEqualApprox(p.GlobalPosition.X, center));
        await Until(Centered);
        await Frames(12);
        Check(platforms.Length == 5 && Centered(), "all five rows stay parked at the pit center");
        Check(platforms.All(p => p.SupportArea!.GetChildren().OfType<CollisionShape2D>().Count() == 1),
            "parked platforms retain only their original support shape");
    }

    private static Rect2 Support(FallMovingPlatform platform)
    {
        var shape = platform.SupportArea!.GetChildren().OfType<CollisionShape2D>().Single(s => !s.Disabled);
        return shape.GlobalTransform * shape.Shape.GetRect();
    }

    private async Task RunCrossingLayout(PitCrossingRoom room, FallMovingPlatform[] platforms, bool reduced, string ids)
    {
        var hazard = room.FindChildren("*", "", true, false).OfType<FallHazardArea>().Single()
            .GetChildren().OfType<CollisionShape2D>().Single();
        var pit = hazard.GlobalTransform * hazard.Shape.GetRect();
        var dash = Player.StateMachine.GetChildren().OfType<PlayerDashState>().Single();
        var lever = room.Lever;
        var chest = Trial.Chest;
        var gauge = ChestGauge;
        Check(!gauge.Visible, "idle lever has no chest indicator");
        if (Rendered)
        {
            _preview.GaugePreview.ButtonPressed = true;
            await Frames(2);
            Check(gauge.Visible && gauge.Offscreen && !lever.WindowOpen, "preview leaves the lever idle");
            Save("crossing-preview");
            var ink = gauge.FrameIrregularity;
            gauge.FrameIrregularity = 0;
            await Frames(2);
            Save("crossing-smooth");
            gauge.FrameIrregularity = ink;
        }
        int initialHp = Player.CurrentHealth;
        await Run("move_back", () => lever.CanInteract(Player));
        await Tap(lever.ActionName);

        async Task Align(float x)
        {
            int side = Math.Sign(x - Player.GlobalPosition.X);
            if (side != 0)
                await Run(side > 0 ? "move_right" : "move_left", () => (x - Player.GlobalPosition.X) * side < 18);
        }

        Task Advance(float y) => Run("move_back", () => Player.GlobalPosition.Y >= y);
        async Task JumpGap(string direction = "move_back")
        {
            Input.ActionPress(direction);
            try { await Tap("dash"); }
            finally { Input.ActionRelease(direction); }
            await Until(() => Player.StateMachine.CurrentState != dash, 60);
        }

        await Align(pit.GetCenter().X);
        await Advance(pit.Position.Y - 95);
        float edgeProgress = gauge.Progress;
        Check(!gauge.Preview && gauge.Visible && gauge.Offscreen && gauge.ShowsOpenLock && edgeProgress < 1,
            "offscreen countdown shows the open lock with a draining ring");
        Save("crossing-edge-timer");
        await Until(() => dash.CanDash);
        await Until(() => Mathf.Abs(platforms[0].GlobalPosition.X - pit.GetCenter().X) < 335, 500);
        await JumpGap();
        for (int i = 0; i < platforms.Length; i++)
        {
            var current = platforms[i];
            Check(!Fall.IsFalling && PlatformCarryPhysics.IsOnPlatform(Player.GetWorld2D(),
                PlatformCarryPhysics.CharacterGroundPosition(Player), current),
                $"{ids} out boarded {current.Name} by input");
            if (reduced || i == platforms.Length - 1)
            {
                var bounds = Support(current);
                await Advance(bounds.End.Y - (reduced && i == platforms.Length - 1 ? 40 : 100));
                await Until(() => dash.CanDash);
            }
            if (i + 1 < platforms.Length)
            {
                var next = platforms[i + 1];
                await Until(() => Mathf.Abs(next.GlobalPosition.X - current.GlobalPosition.X) < 770, 480);
                await Align((current.GlobalPosition.X + next.GlobalPosition.X) * .5f);
                if (reduced) await JumpGap();
                else await Advance(Support(next).GetCenter().Y);
            }
            else
            {
                await Align(reduced ? current.GlobalPosition.X : pit.GetCenter().X);
                await JumpGap();
            }
        }
        await Align(pit.GetCenter().X);
        await Run("move_back", () => chest.CanInteract(Player));
        Check(lever.WindowOpen && !Trial.Companion.Tasks!.Active && Player.CurrentHealth == initialHp,
            $"{ids} solo reached the chest with {lever.Remaining:F2}s left");
        Check(gauge.Visible && !gauge.Offscreen && gauge.ShowsOpenLock && gauge.Progress < edgeProgress,
            "ring shrinks while the open lock moves beside the visible chest");
        Save("crossing-chest-timer");
        await Open(lever);
        await CheckReturnBridge(room);
        Check(!gauge.Visible, "opening removes the timer");
        await Run("move_forward", () => Player.GlobalPosition.Y <= pit.End.Y + 95);
        await Until(() => dash.CanDash);
        await JumpGap("move_forward");
        var north = room.RemovablePlatforms.Concat(room.CorePlatforms).MinBy(p => p.GlobalPosition.Y)!;
        await Run("move_forward", () => Player.GlobalPosition.Y <= Support(north).Position.Y + 100, 300);
        Check(!Fall.IsFalling && PlatformCarryPhysics.IsOnPlatform(Player.GetWorld2D(),
            PlatformCarryPhysics.CharacterGroundPosition(Player), north), $"{ids} walked across the parked rows");
        await Until(() => dash.CanDash);
        await JumpGap("move_forward");
        await Run("move_forward", () => Player.GlobalPosition.Y <= lever.GlobalPosition.Y + 300, 300);
        Check(!Fall.IsFalling && chest.IsOpened && Player.CurrentHealth == initialHp, $"{ids} solo returned after opening");
    }
}
