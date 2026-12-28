using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems.Stage;

public partial class GridRoomRulesProbe : Node
{
    private int _checks;

    private void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        _checks++;
        GD.Print("[GridRoomRules] PASS " + label);
    }

    public override void _Ready()
    {
        try
        {
            CheckRoomContour();
            CheckQuotas();
            CheckWeights();
            CheckHotelPlans(GD.Load<StageConfig>("res://resources/stages/stage_2a.tres"));
            CheckHotelPlans(GD.Load<StageConfig>("res://resources/stages/stage_3a.tres"));
            GD.Print($"[GridRoomRules] COMPLETE {_checks} checks");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PushError("[GridRoomRules] FAIL " + e);
            GetTree().Quit(1);
        }
    }

    private void CheckRoomContour()
    {
        var size = new Vector2I(5, 5);
        var center = new Vector2I(2, 2);
        var rooms = new HashSet<Vector2I> { new(1, 2), new(3, 2), new(2, 1), new(2, 3) };
        var outside = GridFloorGenerator.FindExteriorEmptyCells(size, rooms);
        Check(outside.Count == 20 && !outside.Contains(center) && !outside.Overlaps(rooms),
            "a diagonal gap does not expose an enclosed courtyard");

        rooms.Remove(new Vector2I(2, 1));
        outside = GridFloorGenerator.FindExteriorEmptyCells(size, rooms);
        Check(outside.Count == 22 && outside.Contains(center) && !outside.Overlaps(rooms),
            "a one-cell opening exposes recessed walls");

        rooms.UnionWith(Enumerable.Range(0, 5).Select(y => new Vector2I(2, y)));
        outside = GridFloorGenerator.FindExteriorEmptyCells(size, rooms);
        Check(outside.Count == 18 && outside.Contains(new Vector2I(0, 2)) && outside.Contains(new Vector2I(4, 2)),
            "both sides of a floor spanning the grid reach the exterior");
    }

    private void CheckHotelPlans(StageConfig config)
    {
        var hotel = GD.Load<PackedScene>("res://scenes/Stage_hotel.tscn").Instantiate();
        try
        {
            var generator = hotel.GetNode<StageGeneratorManager>("StageGeneratorManager");
            var sources = StageGeneratorManager.GridSources(generator.Catalog, config);
            var loaded = sources.Candidates.Select(source => source.LoadScene()).ToArray();
            var branchOnly = new HashSet<RoomType>();
            bool separate = config.GridFloor?.LayoutMode == GridLayoutMode.MainAndBranch;
            bool sawMain = false, sawBranch = false;
            foreach (int seed in Enumerable.Range(4952, 32))
            {
                generator.RandomSeed = seed;
                var plan = generator.CreatePlan(config);
                if (plan?.GridLayout is not { } grid)
                    throw new InvalidOperationException($"{config.StageId} seed {seed} failed to plan");
                var rooms = grid.PlannedMiddleRooms.ToArray();
                if (!plan.RoomTypes.SequenceEqual(grid.MainRouteDefinitions.Select(d => d.RoomType))
                    || rooms.Any(r => !plan.RoomPaths.Contains(r.ScenePath)))
                    throw new InvalidOperationException($"Preview or loading list mismatch for seed {seed}");
                foreach (var rule in config.MiddleRoomRules)
                {
                    int count = rooms.Count(r => r.RoomType == rule.RoomType);
                    if (count < rule.MinCount || rule.MaxCount >= 0 && count > rule.MaxCount)
                        throw new InvalidOperationException($"{config.StageId} {rule.RoomType} quota for seed {seed}");
                }
                if (separate)
                {
                    foreach (var group in rooms.GroupBy(r => r))
                    {
                        bool main = group.Key.RouteTags.Contains("Main", StringComparer.OrdinalIgnoreCase);
                        bool branch = group.Key.RouteTags.Contains("Branch", StringComparer.OrdinalIgnoreCase);
                        if (main == branch) continue;
                        int onRoute = grid.MainRouteDefinitions.Count(r => r == group.Key);
                        if (onRoute != (main ? group.Count() : 0))
                            throw new InvalidOperationException($"Wrong position for {group.Key.ScenePath} at seed {seed}");
                        sawMain |= main;
                        sawBranch |= branch;
                    }
                }
                branchOnly.UnionWith(rooms.Select(r => r.RoomType).Except(plan.RoomTypes));
                if (seed == 4961)
                {
                    var replay = generator.CreatePlan(config)!.GridLayout!;
                    Check(rooms.Select(r => r.ScenePath).SequenceEqual(replay.PlannedMiddleRooms.Select(r => r.ScenePath)),
                        $"{config.StageId} seed 4961 repeats the same rooms");
                }
            }
            GC.KeepAlive(loaded);
            if (separate)
                Check(sawMain && sawBranch, $"{config.StageId} both exclusive tags exercised and respected");
            Check(branchOnly.Contains(RoomType.Shop) && branchOnly.Contains(RoomType.Healing),
                $"{config.StageId} quotas and preview match, healing and shop can appear off the main route");
        }
        finally { hotel.Free(); }
    }

    private void CheckQuotas()
    {
        // 测试可缺席规则时使用独立配置，正式楼层可自行调整最小数量。
        var config = new StageConfig { MiddleRoomRules = {
            new RoomTypeRule { RoomType = RoomType.Shop, MaxCount = 1 },
            new RoomTypeRule { RoomType = RoomType.Healing, MaxCount = 1 }
        } };

        var combat = new Dictionary<RoomType, int> { [RoomType.Combat] = 1 };
        var heal = new Dictionary<RoomType, int> { [RoomType.Healing] = 2 };
        var shop = new Dictionary<RoomType, int> { [RoomType.Shop] = 1 };
        var mixed = new Dictionary<RoomType, int> { [RoomType.Combat] = 1, [RoomType.Shop] = 1, [RoomType.Healing] = 2 };
        using var rng = new RandomNumberGenerator { Seed = 4961 };
        List<RoomType>? Plan(StageConfig stage, int main, params IReadOnlyDictionary<RoomType, int>[] slots)
            => RoomRoutePlanner.PlanGrid(stage, slots, main, rng);

        Check(Plan(config, 1, combat, combat) is [RoomType.Combat, RoomType.Combat],
            "both optional types may be absent");
        Check(Plan(config, 1, heal, shop, mixed, mixed) is [RoomType.Healing, RoomType.Shop, RoomType.Combat, RoomType.Combat],
            "main and branch picks use the same quotas across all remaining branches");
        Check(Plan(config, 1, mixed, shop, heal) is [RoomType.Combat, RoomType.Shop, RoomType.Healing],
            "both types may be reserved for branches with restricted candidates");
        Check(Plan(config, 1, combat, heal, heal) == null, "two forced healing branches exceed the cap even with two variants");

        var rules = new StageConfig { MiddleRoomRules = {
            new RoomTypeRule { RoomType = RoomType.Shop, MinCount = 1, MaxCount = 1 },
            new RoomTypeRule { RoomType = RoomType.Healing, MaxCount = 0 }
        } };
        Check(Plan(rules, 1, combat, mixed, combat) is [RoomType.Combat, RoomType.Shop, RoomType.Combat],
            "a branch can satisfy a minimum when no main slot is compatible");
        Check(Plan(rules, 1, combat, combat) == null, "an impossible minimum fails planning");
        Check(Plan(rules, 1, shop, heal) == null, "a zero maximum also forbids the type on branches");
        var limit = new StageConfig { MaxConsecutiveRoomType = 1 };
        Check(Plan(limit, 1, combat, combat, combat)?.Count == 3, "branch slots have no consecutive limit");
        Check(Plan(limit, 2, combat, combat, combat) == null, "main slots still enforce the consecutive limit");

        var linear = new StageConfig { RouteMode = StageRouteMode.RandomMiddleRooms, MiddleRoomCount = 2 };
        var scenes = new Dictionary<string, RoomType> { ["a"] = RoomType.Combat, ["b"] = RoomType.Shop };
        Check(RoomRoutePlanner.Plan(linear, scenes, rng, null)?.Distinct().Count() == 2,
            "linear routes still consume each available scene only once");
    }

    private void CheckWeights()
    {
        var plain = new StageConfig();
        var capped = new StageConfig { MiddleRoomRules = { new RoomTypeRule { RoomType = RoomType.Shop, MaxCount = 2 } } };
        var many = new Dictionary<RoomType, int> { [RoomType.Combat] = 9, [RoomType.Shop] = 1 };
        var few = new Dictionary<RoomType, int> { [RoomType.Combat] = 1, [RoomType.Shop] = 1 };
        using var rng = new RandomNumberGenerator();
        List<RoomType> Draw(StageConfig stage, ulong seed, Dictionary<RoomType, int> main, Dictionary<RoomType, int> branch)
        {
            rng.Seed = seed;
            return RoomRoutePlanner.PlanGrid(stage, new[] { main, branch }, 1, rng)
                ?? throw new InvalidOperationException($"Unexpected planning failure for seed {seed}");
        }

        int mainGain = 0;
        for (ulong seed = 1; seed <= 64; seed++)
        {
            var baseline = Draw(plain, seed, many, few);
            var actual = Draw(capped, seed, many, many);
            if (!actual.SequenceEqual(baseline)) throw new InvalidOperationException($"Grid weights changed for seed {seed}");
            if (actual[0] == RoomType.Combat && Draw(plain, seed, few, few)[0] == RoomType.Shop) mainGain++;
        }
        Check(mainGain > 0, "neutral caps preserve main scene-count weighting and equal branch type weighting");
    }
}
