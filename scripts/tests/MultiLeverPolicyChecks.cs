using Godot;
using Kuros.Companions;
using Kuros.Core.Effects;
using Kuros.Environments;
using Kuros.Scenes;
using System.Linq;
using System.Threading.Tasks;

public partial class MultiLeverProbe
{
    private async Task CheckPolicy()
    {
        var fixture = new Node2D { Rotation = .27f, Scale = new(-.82f, 1.15f), Position = new(4900, -5700) };
        var room = new Node2D { Name = "Atrium", Position = new(360, -180) };
        var scope = new RoomScope2D { Name = "Range", Bounds = new Rect2(-1700, -1300, 3400, 2600) };
        fixture.AddChild(room);
        room.AddChild(scope);
        var deck = new Node2D { Name = "Landing", Rotation = -.15f, Position = new(-30, 80) };
        room.AddChild(deck);
        var prototype = GD.Load<PackedScene>("res://scenes/environments/rebound_lever.tscn");
        ReboundLever CreateLever(Node2D owner, string name, Vector2 at, float seconds)
        {
            var lever = prototype.Instantiate<ReboundLever>();
            lever.Name = name;
            lever.Position = at;
            lever.ReturnSeconds = seconds;
            owner.AddChild(lever);
            return lever;
        }
        var left = CreateLever(deck, "Ruby", new(-900, 70), 4);
        var right = CreateLever(deck, "Amber", new(900, 120), 3);
        var upper = CreateLever(deck, "Jade", new(80, -650), 2);
        var chest = GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<RewardChest>();
        chest.Name = "Prize";
        chest.AccessPolicyPath = "Gate";
        var access = new MultiLeverChestAccess { Name = "Gate", Scope = scope };
        chest.AddChild(access);
        room.AddChild(chest);
        var target = chest.GetChildren().OfType<CompanionChestTarget>().Single();
        var actor = new ChallengeProbePlayer { Name = "Agent", MaxHealth = 500, CollisionLayer = 4,
            CollisionMask = 0, Position = new(200, 250) };
        actor.AddChild(new EffectController { Name = "EffectController" });
        actor.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 30 } });
        room.AddChild(actor);
        var yui = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn").Instantiate<P2CompanionController>();
        yui.PlayerPath = "../Agent";
        foreach (var dialogue in yui.GetChildren().OfType<P2DialogueController>()) dialogue.EnableHints = false;
        room.AddChild(yui);
        // 将另一实例的同名杆放到相同世界坐标，单靠位置检查会误接受。
        var other = new Node2D { Transform = room.Transform };
        fixture.AddChild(other);
        var foreign = CreateLever(other, left.Name, deck.Transform * left.Position, 4);
        AddChild(fixture);
        yui.SetPhysicsProcess(false);
        await Frames(2);

        void Press(ReboundLever lever, bool hold = false)
        {
            var handle = lever.CompanionHandle!;
            yui.GlobalPosition = handle.Point;
            if (!handle.TryActivate(yui)) throw new System.InvalidOperationException("Could not operate " + lever.Name);
            if (!hold) handle.Release(yui);
        }
        bool Denied() => !access.WindowOpen && target.Window == null && !chest.TryUnlockAndOpen(actor);
        Check(Denied(), "empty required set fails closed");
        access.Levers = new() { left, left };
        Press(left);
        Check(Denied(), "one physical lever cannot count twice");
        access.Levers = new() { left, right, upper };
        var first = target.Window;
        Press(right);
        Check(first.HasValue && !access.WindowOpen && access.OpenCount == 2
            && !chest.TryUnlockAndOpen(actor) && access.UrgentLever == right,
            "a partial set allows advance booking but cannot open the chest");
        Press(upper, hold: true);
        await Frames(4);
        Check(access.Cycle == 1 && target.Window == first && access.CanUnlock(actor)
            && upper.Fraction == 1 && access.UrgentLever == right,
            "all three windows overlap and the held lever does not take countdown priority");
        upper.CompanionHandle!.Release(yui);
        Check(access.UrgentLever == upper, "released lever rejoins the earliest-expiry selection");
        Press(right);
        Check(access.Cycle == 1 && target.Window == first && right.Fraction == 1,
            "refilling a running lever preserves the current delegation");
        var secondScope = new RoomScope2D { Bounds = scope.Bounds };
        other.AddChild(secondScope);
        actor.Reparent(other);
        Check(access.WindowOpen && !access.CanUnlock(actor), "another room cannot redeem a geometrically overlapping window");
        actor.Reparent(room);
        secondScope.QueueFree();
        Check(access.CanUnlock(actor), "the original room still accepts its own actor");

        // 不让任务轮询夹在两个事件之间。即使下一次查询发生在再次全开后，旧委托仍然作废。
        upper._Process(upper.ReturnSeconds + .1);
        Press(upper);
        Check(access.WindowOpen && access.Cycle == 2 && target.Window != first,
            "same-frame expiry and reopening cannot revive a stale order");
        var current = target.Window;
        right.IsEnabled = false;
        Check(Denied(), "disabled required lever blocks both access paths immediately");
        right.IsEnabled = true;
        Check(access.WindowOpen && target.Window != current, "reenabling never resurrects the cancelled window");
        right.ProcessMode = ProcessModeEnum.Disabled;
        Check(Denied(), "a stopped lever cannot extend access forever");
        right.ProcessMode = ProcessModeEnum.Inherit;
        right.Hide();
        Check(Denied(), "a hidden layout member cannot silently reduce the required count");
        right.Show();
        Press(foreign);
        access.Levers[0] = foreign;
        Check(left.GlobalPosition.DistanceTo(foreign.GlobalPosition) < .01f && Denied(),
            "an overlapping renamed instance cannot substitute its lever");
        access.Levers[0] = left;
        actor.GlobalPosition = scope.ToGlobal(scope.Bounds.End + Vector2.One * 100);
        Check(access.WindowOpen && !chest.TryUnlockAndOpen(actor), "an actor outside the bound room cannot consume a window");
        actor.GlobalPosition = chest.GlobalPosition;
        current = target.Window;
        deck.RemoveChild(upper);
        Check(Denied(), "detached required member revokes permission");
        deck.AddChild(upper);
        Check(target.Window != current && access.CanUnlock(actor), "re-entry rechecks the actual lever and issues a fresh permission");

        // 使用真实的破解、玩家交互和委托路径，手动推进最后一杆和任务，固定两者的先后顺序。
        var tasks = yui.Tasks!;
        var skills = tasks.Skills!;
        skills.AllowLoadoutChanges = true;
        Check(skills.EquipSlot(0, skills.SupportSkills.Single(s => s.Handler is P2IntrusionSkillHandler).SkillId),
            "cracking equipped for missed-window checks");
        actor.GlobalPosition = upper.GlobalPosition;
        await Until(() => upper.IsInteractionAvailable(actor));
        Press(left);
        Press(right);
        upper._Process(upper.ReturnSeconds + .1);
        Check(!access.WindowOpen && tasks.TryCommand(P2TaskKind.OpenChest, target: target),
            "a distant companion can accept a locked chest in advance");
        upper.Interact(actor);
        Check(access.WindowOpen && tasks.Tick(1f / 60) == target.Point
            && yui.GlobalPosition.DistanceTo(target.Point) > target.Reach,
            "companion is still approaching during the first full overlap");
        upper._Process(upper.ReturnSeconds + .1);
        tasks.Tick(1f / 60);
        Check(!access.WindowOpen && !tasks.Active && tasks.Stage == P2TaskStage.Failed && !chest.IsUnlocked,
            "expiry in transit cancels the delegated opening");
        yui.GlobalPosition = target.Point;
        Check(tasks.TryCommand(P2TaskKind.OpenChest, target: target), "fresh delegation after expiry");
        tasks.Tick(1f / 60);
        Check(tasks.Stage == P2TaskStage.Waiting, "companion waits at the locked chest");
        current = target.Window;
        upper.Interact(actor);
        upper._Process(upper.ReturnSeconds + .1);
        upper.Interact(actor);
        tasks.Tick(1f / 60);
        Check(access.WindowOpen && current != target.Window && !tasks.Active && tasks.Stage == P2TaskStage.Failed
            && !chest.IsUnlocked, "missing a complete overlap between ticks cannot redeem the next one");

        left.QueueFree();
        Check(Denied(), "queued deletion fails closed in the same frame");
        await Frames(3);
        Check(Denied() && !chest.IsUnlocked && !chest.IsOpened, "freed references remain locked without a fallback instance");
        fixture.QueueFree();
        await Frames(3);
    }
}
