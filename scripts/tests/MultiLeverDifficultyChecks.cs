using Godot;
using Kuros.Systems.Puzzles;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class MultiLeverProbe : Node2D
{
    private void CheckDifficulty()
    {
        var profile = GD.Load<PuzzleDifficultyProfile>("res://resources/puzzles/MultiLeverDifficulty.tres");
        var lights = GD.Load<PuzzleDifficultyProfile>("res://resources/puzzles/SearchlightDifficulty.tres");
        Check(profile.Kind == PuzzleKind.MultiLever && lights.Kind == PuzzleKind.Searchlight,
            "authored profiles preserve distinct puzzle kinds including legacy assets");
        string notes;
        foreach (var authored in new[] { profile, lights })
        {
            Check(authored.AvailableTiers(out notes).SequenceEqual(Enum.GetValues<PuzzleTier>()) && notes == "",
                $"{authored.Kind} has all three difficulty tiers");
            CheckReplay(authored);
        }
        var a = profile.Modifiers.Single(m => m.Id == "A");
        var c = profile.Modifiers.Single(m => m.Id == "C");
        var lightSpeed = lights.Modifiers.Single(m => m.Id == "B").Value;
        var lightRadius = lights.Modifiers.Single(m => m.Id == "C").Value;
        string[][] cases = [[], ["A"], ["B"], ["C"], ["A", "B"], ["A", "C"], ["B", "C"]];
        foreach (var ids in cases)
        {
            Check(profile.TryForce(ids.Reverse().ToArray(), out var selected, out _) && selected.Ids.SequenceEqual(ids)
                && (int)selected.Tier == ids.Length && selected.Has(PuzzleVariable.ExtraLever) == ids.Contains("A")
                && selected.Has(PuzzleVariable.ExtraLever2) == ids.Contains("C")
                && !selected.Has(PuzzleVariable.EnemyWave)
                && selected.GetValue(PuzzleVariable.LeverSeconds, profile.BaseLeverSeconds) == (ids.Contains("B") ? 4f : profile.BaseLeverSeconds)
                && !selected.Has(PuzzleVariable.ExtraLights),
                $"canonical lever changes for [{string.Join("+", ids)}]");
            Check(lights.TryForce(ids.Reverse().ToArray(), out selected, out _) && selected.Ids.SequenceEqual(ids)
                && (int)selected.Tier == ids.Length && selected.Has(PuzzleVariable.ExtraLights) == ids.Contains("A")
                && selected.GetValue(PuzzleVariable.LightSpeedScale, 1f) == (ids.Contains("B") ? lightSpeed : 1f)
                && selected.GetValue(PuzzleVariable.LightRadiusScale, 1f) == (ids.Contains("C") ? lightRadius : 1f)
                && !selected.TryGetValue(PuzzleVariable.LeverSeconds, out _),
                $"canonical searchlight changes for [{string.Join("+", ids)}]");
        }
        Check(!profile.TryForce(["A", "B", "C"], out _, out _) && !profile.TryForce(["B", "B"], out _, out _)
            && !profile.TryForce(["absent"], out _, out _) && !profile.TrySelect((PuzzleTier)9, 0, out _, out _),
            "triple, repeated, missing and invalid tier inputs never silently downgrade");

        using var prerequisite = new PuzzleModifier { Id = "needsA", Variable = PuzzleVariable.ExtraLever2, Requires = ["A"] };
        using var incompatible = new PuzzleModifier { Id = "blocked", Variable = PuzzleVariable.LeverSeconds, Value = 2, Conflicts = ["A"] };
        using var alternate = new PuzzleModifier { Id = "alternate", Variable = PuzzleVariable.LeverSeconds, Value = 3 };
        using var custom = new PuzzleDifficultyProfile { Modifiers = new() { a, prerequisite, incompatible } };
        Check(!custom.TryForce(["needsA"], out _, out _) && !custom.TryForce(["A", "blocked"], out _, out _)
            && custom.TryForce(["A", "needsA"], out _, out _) && Enumerable.Range(0, 24).All(seed =>
                custom.TrySelect(PuzzleTier.Hard, seed, out var both, out _) && both.Ids.SequenceEqual(["A", "needsA"])),
            "dependencies and one-way conflicts exclude first choices without any legal partner");
        custom.Modifiers = new() { incompatible, alternate };
        Check(custom.AvailableTiers(out notes).SequenceEqual([PuzzleTier.Simple, PuzzleTier.Normal]) && notes.Length > 0
            && !custom.TrySelect(PuzzleTier.Hard, 0, out _, out _) && !custom.TryForce(["alternate", "blocked"], out _, out _),
            "two changes to one variable cannot enable hard difficulty");
        using var contradictory = new PuzzleModifier { Id = "A", Variable = PuzzleVariable.ExtraLever2 };
        custom.Modifiers = new() { a, contradictory, prerequisite };
        Check(custom.AvailableTiers(out notes).SequenceEqual([PuzzleTier.Simple]) && notes.Contains("A"),
            "different values under the same stable ID and their dependants are excluded");
        custom.Modifiers = new() { alternate, c, prerequisite };
        Check(custom.AvailableTiers(out notes).Length == 3 && notes.Contains("needsA")
            && !custom.TryForce(["needsA", "alternate"], out _, out _),
            "a missing prerequisite is diagnosed even when all tiers have other valid choices");
        using var oldWave = new PuzzleModifier { Id = "oldWave", Variable = PuzzleVariable.EnemyWave };
        using var invalidLever = new PuzzleModifier { Id = "invalidLever", Variable = PuzzleVariable.ExtraLever2, Value = 2 };
        custom.Modifiers = new() { a, oldWave, invalidLever };
        Check(custom.AvailableTiers(out notes).SequenceEqual([PuzzleTier.Simple, PuzzleTier.Normal])
            && notes.Contains("[oldWave]") && notes.Contains("[invalidLever]")
            && !custom.TryForce(["oldWave"], out _, out _) && !custom.TryForce(["A", "invalidLever"], out _, out _),
            "retired guard waves and invalid second-lever switches cannot enter a lever layout");
        custom.BaseLeverSeconds = float.NaN;
        Check(custom.AvailableTiers(out notes).Length == 0 && notes.Length > 0
            && !custom.TryForce([], out _, out _) && !custom.TrySelect(PuzzleTier.Simple, 0, out _, out _),
            "an invalid base profile yields a diagnostic and no legal tier");

        using var speed = new PuzzleModifier { Id = "speed", Variable = PuzzleVariable.LightSpeedScale, Value = 1.3f };
        using var radius = new PuzzleModifier { Id = "radius", Variable = PuzzleVariable.LightRadiusScale, Value = float.PositiveInfinity };
        custom.Kind = PuzzleKind.Searchlight;
        custom.Modifiers = new() { speed, radius, c, oldWave };
        Check(custom.AvailableTiers(out notes).SequenceEqual([PuzzleTier.Simple, PuzzleTier.Normal])
            && notes.Contains("radius") && notes.Contains("[C]") && notes.Contains("[oldWave]")
            && !custom.TryForce(["C"], out _, out _),
            "searchlights ignore lever duration and reject non-finite multipliers, extra levers and enemy waves");
        bool obtained = custom.TryForce(["speed"], out var snapshot, out _);
        speed.Value = 1;
        Check(obtained && snapshot.TryGetValue(PuzzleVariable.LightSpeedScale, out float multiplier) && multiplier == 1.3f
            && !custom.TryForce(["speed"], out _, out notes) && notes.Contains("speed"),
            "a selection retains its values after a shared modifier becomes invalid");
        custom.Kind = PuzzleKind.MultiLever;
        custom.BaseLeverSeconds = profile.BaseLeverSeconds;
        custom.Modifiers = lights.Modifiers;
        Check(custom.AvailableTiers(out notes).SequenceEqual([PuzzleTier.Simple]) && notes.Contains("[A]")
            && !custom.TryForce(["B"], out _, out _), "lever profiles exclude searchlight variables even when IDs match");
        custom.Kind = (PuzzleKind)99;
        Check(custom.AvailableTiers(out notes).Length == 0 && notes.Length != 0, "unknown puzzle kinds have no legal tier");
    }

    private void CheckReplay(PuzzleDifficultyProfile profile)
    {
        // 同一资源重排、重复引用，不能改变同种子的结果。
        using var reordered = new PuzzleDifficultyProfile { Kind = profile.Kind, BaseLeverSeconds = profile.BaseLeverSeconds };
        foreach (var change in profile.Modifiers.AsEnumerable().Reverse()) reordered.Modifiers.Add(change);
        reordered.Modifiers.Add(profile.Modifiers[1]);
        var seen = new HashSet<string>();
        bool stable = true;
        for (int seed = -40; seed < 40; seed++)
        {
            if (!profile.TrySelect(PuzzleTier.Normal, seed, out var one, out _)
                || !profile.TrySelect(PuzzleTier.Hard, seed, out var two, out _)
                || !reordered.TrySelect(PuzzleTier.Hard, seed, out var replay, out _))
            {
                stable = false;
                break;
            }
            stable &= two.Ids.Contains(one.Ids.Single()) && two.Ids.SequenceEqual(replay.Ids);
            seen.Add(string.Join("+", one.Ids));
            seen.Add(string.Join("+", two.Ids));
        }
        Check(stable && seen.SetEquals(["A", "B", "C", "A+B", "A+C", "B+C"]),
            $"{profile.Kind} same-seed hard preserves the normal change even with reordered and duplicated modifiers");
    }
}
