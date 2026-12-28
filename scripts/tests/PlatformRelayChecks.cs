using Godot;
using Kuros.Environments;
using Kuros.Systems.Puzzles;
using System;
using System.Linq;
using System.Threading.Tasks;
using Layout = Kuros.Tests.ChallengeRoomPreview.Layout;

public partial class PitChallengeProbe
{
    private async Task CheckRelayLayouts()
    {
        var initial = (PlatformRelayRoom)Trial.Room;
        var profile = initial.Profile;
        Check(_preview.Selector.ItemCount == 8 && profile.Kind == PuzzleKind.PlatformRelay
            && profile.AvailableTiers(out var notes).SequenceEqual(Enum.GetValues<PuzzleTier>()) && notes == ""
            && profile.TrySelect(PuzzleTier.Normal, 103, out var normal, out _)
            && profile.TrySelect(PuzzleTier.Hard, 103, out var hard, out _)
            && hard.Ids.Contains(normal.Ids.Single()) && hard.Ids.Length == 2,
            "relay provides three tiers and keeps the first change when upgrading the same seed");

        var authored = GD.Load<PackedScene>(initial.SceneFilePath).Instantiate<PlatformRelayRoom>();
        var lead = (authored.LeadPlatform.Speed, authored.LeadPlatform.Phase);
        var delayed = (authored.DelayedPlatform.Speed, authored.DelayedPlatform.Phase);
        authored.Free();
        float speedScale = profile.Modifiers.Single(m => m.Id == "A" && m.Variable == PuzzleVariable.PlatformSpeedScale).Value;
        float shorter = profile.Modifiers.Single(m => m.Id == "B" && m.Variable == PuzzleVariable.LeverSeconds).Value;
        float delay = profile.Modifiers.Single(m => m.Id == "C" && m.Variable == PuzzleVariable.PlatformPhaseDelay).Value;
        foreach (var layout in new[] { Layout.Base, Layout.A, Layout.B, Layout.C, Layout.AB, Layout.AC, Layout.BC })
        {
            var old = Trial;
            var selector = _preview.Selector;
            selector.Select((int)layout);
            selector.EmitSignal(OptionButton.SignalName.ItemSelected, selector.Selected);
            await Frames(10);
            Trial.Chest.RandomSeed = 123;
            string ids = layout == Layout.Base ? "" : layout.ToString();
            var room = (PlatformRelayRoom)Trial.Room;
            float speed = ids.Contains('A') ? speedScale : 1;
            float phase = ids.Contains('C') ? Mathf.PosMod(delayed.Phase - delay, 1) : delayed.Phase;
            Check(!IsInstanceValid(old) && _preview.RelayPreset == layout && room.Selection is { } choice
                && string.Concat(choice.Ids) == ids && (int)choice.Tier == ids.Length
                && room.Access.Scope == Trial.Scope && room.Access.Levers.Count == 2
                && room.Access.Levers.All(l => l.ReturnSeconds == (ids.Contains('B') ? shorter : profile.BaseLeverSeconds) && !l.WindowOpen)
                && Mathf.IsEqualApprox(room.LeadPlatform.Speed, lead.Speed * speed)
                && Mathf.IsEqualApprox(room.DelayedPlatform.Speed, delayed.Speed * speed)
                && Mathf.IsEqualApprox(room.LeadPlatform.Phase, lead.Phase)
                && Mathf.IsEqualApprox(room.DelayedPlatform.Phase, phase),
                $"relay {layout} applies the right speed, window and phase to its own pair");
            if (!Rendered) await Relay();
            else if (layout == Layout.AC)
            {
                _preview.Overview.ButtonPressed = true;
                await Frames(15);
                Save("relay-AC");
                _preview.Overview.ButtonPressed = false;
            }
        }
    }
}
