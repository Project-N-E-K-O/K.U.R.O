using Godot;
using Kuros.Actors.Enemies.Attacks;
using Kuros.Core;
using Kuros.Effects;
using Kuros.Environments;
using Kuros.Items.World;
using Kuros.Scenes;
using Kuros.Systems.Puzzles;
using System.Linq;
using System.Threading.Tasks;
using Layout = Kuros.Tests.ChallengeRoomPreview.Layout;

public partial class PitChallengeProbe
{
    private async Task CheckPlateLayouts()
    {
        // 探针关闭了正式预热。无窗口下数百帧可能短于首次异步读取出场特效所需的实际时间。
        PackedScene[] effects = Rendered ? [] : [
            GD.Load<PackedScene>("res://scenes/actors/etc/enemy_spaw_back.tscn"),
            GD.Load<PackedScene>("res://scenes/actors/etc/enemy_spawn_front.tscn")
        ];
        var selector = _preview.Selector;
        Check(selector.Visible && selector.ItemCount == 8, "plate selector offers seeded play and seven layouts");
        var profile = ((PressurePlateRoom)Trial.Room).Profile!;
        Check(Enumerable.Range(1, 50).All(seed =>
            profile.TrySelect(PuzzleTier.Normal, seed, out var single, out _) && single.Ids.Length == 1
            && profile.TrySelect(PuzzleTier.Hard, seed, out var pair, out _) && pair.Ids.Length == 2
            && pair.Ids.Contains(single.Ids[0])), "seeded hard layouts retain the normal modifier");
        foreach (var (layout, count, guards) in new[] {
            (Layout.Base, 2, false), (Layout.A, 3, false), (Layout.B, 3, false), (Layout.C, 2, true),
            (Layout.AC, 3, true), (Layout.BC, 3, true), (Layout.AB, 4, false) })
        {
            var previous = Trial;
            selector.Select((int)layout);
            selector.EmitSignal(OptionButton.SignalName.ItemSelected, selector.Selected);
            await Frames(12);
            var room = (PressurePlateRoom)Trial.Room;
            var wave = room.EnemyWave!;
            var ids = layout == Layout.Base ? "" : layout.ToString();
            Check(!IsInstanceValid(previous) && room.Selection != null && string.Concat(room.Selection.Ids) == ids
                && room.PlateCount == count && room.LitCount == 0 && room.Plates.All(p => p.IsVisibleInTree())
                && room.ExtraPlate!.Visible == ids.Contains('A') && room.ExtraPlate2!.Visible == ids.Contains('B')
                && wave.IsVisibleInTree() == guards && (guards || !wave.IsRunning && wave.SpawnedEnemyIds.Count == 0)
                && !Trial.Chest.TryUnlockAndOpen(Player), $"layout {layout} starts with {count} empty plates");
            if (guards)
            {
                await Until(() => wave.SpawnedEnemies.Count == 2);
                System.GC.KeepAlive(effects);
                Check(wave.SpawnedEnemies.All(e => wave.IsAncestorOf(e) && room.InRoom(e)),
                    $"{layout} spawns exactly two local guards");
                foreach (var enemy in wave.SpawnedEnemies)
                {
                    var attacks = enemy.FindChildren("*", "", true, false).OfType<EnemyAttackTemplate>().ToArray();
                    Check(attacks.OfType<EnemyOnePunchAttack>().Single().DestroyFurnitureDuringDash == false
                        && attacks.OfType<EnemySimpleMeleeAttack>().Any()
                        && attacks.All(a => a.TargetableFactions == TargetableFactions.Player),
                        "lobby guards cannot clear furniture with dashes or melee");
                }
                if (Rendered)
                {
                    if (layout == Layout.AC) Save("plates-ac");
                    continue;
                }
                var start = Player.GlobalPosition;
                Player.GlobalPosition = Trial.Scope.ToGlobal(Trial.Scope.Bounds.End + new Vector2(500, 500));
                await Frames(5);
                Check(!wave.Visible && wave.SpawnedEnemies.All(e => !e.CanProcess()), "leaving pauses interference");
                Player.GlobalPosition = start;
                await Frames(6);
                Check(wave.Visible && wave.SpawnedEnemyIds.Count == 2, "re-entry keeps the original wave");
            }
            if (layout == Layout.AB)
            {
                CheckPlateClearances(room);
                if (Rendered)
                {
                    _preview.Overview.ButtonPressed = true;
                    await Frames(12);
                    Save("plates-four");
                    return;
                }
                await RunFourPlateRoute(room);
            }
            else if (!Rendered)
            {
                var chairs = room.GetChildren().OfType<RigidBodyWorldItemEntity>().ToArray();
                for (int i = 0; i < count; i++)
                {
                    Check(!room.AllLit && !room.Chest.TryUnlockAndOpen(Player), $"{layout} still requires plate {i + 1}");
                    chairs[i].GlobalPosition += room.Plates[i].GlobalPosition - chairs[i].PlatformGroundPosition;
                    await Frames(3);
                    CheckPlateGauge(i + 1, count);
                }
                Player.GlobalPosition = room.Chest.GlobalPosition + Vector2.Down * 130;
                await Frames(4);
                Check(room.AllLit && room.Chest.TryUnlockAndOpen(Player), $"{layout} opens without a kill requirement");
                await Until(() => room.Chest.IsOpened);
                if (guards) Check(wave.IsEncounterCompleted && !wave.IsRunning, "opening retires interference");
            }
        }
    }

    private void CheckPlateClearances(PressurePlateRoom room)
    {
        var option = _preview.Rooms.Single(o => o.Kind == _preview.StartRoom);
        var template = option.Template!.Instantiate<GridRoomTemplate>();
        var walkable = template.GetWalkableBounds(Trial.Scope.Bounds);
        template.Free();
        // 黄区左右各留 400、南北各留 300。检查实物边界，包括偏移和缩放。
        var inner = walkable.GrowIndividual(-400, -300, -400, -300);
        var local = Trial.Scope.GlobalTransform.AffineInverse();
        Rect2 Bounds(CollisionShape2D c) => local * c.GlobalTransform * c.Shape.GetRect();
        var walls = room.FindChildren("*", "StaticBody2D", true, false).OfType<StaticBody2D>()
            .Where(b => b.IsInGroup("navigation_polygon_source_geometry_group"))
            .SelectMany(b => b.GetChildren().OfType<CollisionShape2D>()).Select(Bounds).ToArray();
        Check(walls.Length > 0 && walls.All(inner.Encloses), "all solid partitions clear both reserved bands");
        var plates = room.Plates.Select(p => Bounds(p.InteractArea!.GetChildren().OfType<CollisionShape2D>().Single())).ToArray();
        Check(plates.Length == 4 && plates.All(p => inner.Encloses(p) && walls.All(w => !w.Intersects(p))),
            "four complete pressure areas fit within the interior and clear solid walls");
        foreach (var spikes in room.GetChildren().OfType<SpikeB>())
        {
            var area = spikes.Effect!.HitArea!;
            var owners = area.GetShapeOwners();
            Check(owners.Length > 0 && owners.All(id => {
                var tile = local * area.GlobalTransform * area.ShapeOwnerGetTransform((uint)id)
                    * area.ShapeOwnerGetShape((uint)id, 0).GetRect();
                return inner.Encloses(tile) && walls.Concat(plates).All(r => !r.Intersects(tile));
            }), "every spike footprint clears the ring, partitions and pressure surfaces");
        }
        Check(inner.HasPoint(Trial.Scope.ToLocal(room.Chest.GlobalPosition))
            && room.GetChildren().OfType<RigidBodyWorldItemEntity>().All(c => inner.HasPoint(Trial.Scope.ToLocal(c.PlatformGroundPosition))),
            "all lobby furniture and the chest start in the interior");
    }

    private async Task MoveAcrossLobby(float x)
    {
        if (Player.GlobalPosition.X < x) await Run("move_right", () => Player.GlobalPosition.X >= x, 550);
        else await Run("move_left", () => Player.GlobalPosition.X <= x, 550);
    }

    private async Task CarryLobbyChair(PressurePlateRoom room, PressurePlate plate, float aisle)
    {
        bool south = aisle > plate.GlobalPosition.Y;
        var chair = room.GetChildren().OfType<RigidBodyWorldItemEntity>()
            .Where(c => Mathf.Abs(c.Position.X) > 100 && c.Position.X * plate.Position.X > 0)
            .MinBy(c => Mathf.Abs(c.PlatformGroundPosition.Y - aisle))!;
        var foot = chair.PlatformGroundPosition;
        await MoveAcrossLobby(foot.X);
        if (south) await Run("move_forward", () => Player.GlobalPosition.Y <= foot.Y + 165);
        else await Run("move_back", () => Player.GlobalPosition.Y >= foot.Y - 165);
        await Frames(5);
        await Tap("take_up");
        await Until(() => Player.InventoryComponent!.HasFurnitureItem, 90);
        await Frames(35);
        Check(!IsInstanceValid(chair), "picked up the intended lounge chair");
        async Task ReturnToAisle()
        {
            if (south) await Run("move_back", () => Player.GlobalPosition.Y >= aisle, 170);
            else await Run("move_forward", () => Player.GlobalPosition.Y <= aisle, 170);
        }
        await ReturnToAisle();
        var spikes = room.GetChildren().OfType<SpikeB>().SingleOrDefault(s =>
            Mathf.Abs(s.GlobalPosition.X - plate.GlobalPosition.X) < 500);
        float entry = room.ToGlobal(new Vector2(south ? -3418 : 3418, 409)).X;
        float turn = room.ToGlobal(new Vector2(south ? -4498 : 4498, 409)).X;
        float farLane = room.ToGlobal(new Vector2(0, south ? -1 : 819)).Y;
        if (spikes != null)
        {
            await MoveAcrossLobby(plate.GlobalPosition.X);
            var area = spikes.Effect!.HitArea!;
            bool Extended() => area.GetShapeOwners().Any(id => !area.IsShapeOwnerDisabled((uint)id));
            await Until(Extended, 360);
            await Until(() => !Extended(), 360);
            await MoveAlongLobby(plate.GlobalPosition.Y);
        }
        else
        {
            // 从外侧开口穿过岔路，到对面再折返，不能直接越过横向绿篱。
            await MoveAcrossLobby(entry);
            await MoveAlongLobby(farLane);
            await MoveAcrossLobby(turn);
            await MoveAlongLobby(plate.GlobalPosition.Y);
            await MoveAcrossLobby(plate.GlobalPosition.X);
        }
        Input.ActionPress("place");
        try { await Until(() => !Player.InventoryComponent!.HasFurnitureItem, 90); }
        finally { Input.ActionRelease("place"); }
        await Frames(40);
        if (spikes == null)
        {
            await MoveAcrossLobby(turn);
            await MoveAlongLobby(farLane);
            await MoveAcrossLobby(entry);
        }
        await ReturnToAisle();
        Check(plate.Lit, $"placed furniture holds {plate.Name} when player returns to the aisle");
    }

    private async Task MoveAlongLobby(float y)
    {
        if (Player.GlobalPosition.Y < y) await Run("move_back", () => Player.GlobalPosition.Y >= y, 270);
        else await Run("move_forward", () => Player.GlobalPosition.Y <= y, 270);
    }

    private async Task WalkLobbyRoutes(PressurePlateRoom room)
    {
        // 走完整圈预留通道，再从中央分别走两条不经过地刺的回路。
        var health = Player.CurrentHealth;
        var start = Player.GlobalPosition;
        float X(float x) => room.ToGlobal(new Vector2(x, 0)).X;
        float Y(float y) => room.ToGlobal(new Vector2(0, y)).Y;
        await MoveAcrossLobby(X(-5090));
        await MoveAlongLobby(Y(-560));
        await MoveAcrossLobby(X(0));
        await MoveAcrossLobby(X(5090));
        await MoveAlongLobby(start.Y);
        await MoveAcrossLobby(X(720));
        Check(Player.CurrentHealth == health && room.LitCount == 0, "the outer ring is walkable without hazards or pressure");
        await MoveAlongLobby(Y(409));
        foreach (var plate in room.Plates.Except([room.ExtraPlate!, room.ExtraPlate2!]))
        {
            int side = Mathf.Sign(plate.Position.X);
            await MoveAcrossLobby(X(side * 1474));
            await MoveAlongLobby(Y(409 + side * 410));
            await MoveAcrossLobby(X(side * 1906));
            await MoveAlongLobby(Y(409));
            await MoveAcrossLobby(plate.GlobalPosition.X);
            await MoveAlongLobby(plate.GlobalPosition.Y);
            await Frames(3);
            Check(plate.Lit && room.LitCount == 1, $"safe path from the lounge reaches {plate.Name}");
            await MoveAlongLobby(Y(409));
            await MoveAcrossLobby(X(side * 2338));
            await MoveAlongLobby(Y(409 - side * 410));
            await MoveAcrossLobby(X(side * 1474));
            await MoveAlongLobby(Y(409));
            await MoveAcrossLobby(X(side * 720));
            Check(room.LitCount == 0 && Player.CurrentHealth == health, $"second branch from {plate.Name} returns safely");
        }
        await MoveAlongLobby(start.Y);
        await MoveAcrossLobby(start.X);
    }

    private async Task RunFourPlateRoute(PressurePlateRoom room)
    {
        var start = Player.GlobalPosition;
        var health = Player.CurrentHealth;
        Check(Trial.Companion.Tasks!.TryCommand(Kuros.Companions.P2TaskKind.HoldPosition, Trial.Companion.GlobalPosition),
            "Yui stays off the plates for a solo four-chair route");
        await WalkLobbyRoutes(room);
        var ordered = room.Plates.OrderBy(p => p.GlobalPosition.X).ToArray();
        await CarryLobbyChair(room, ordered[2], start.Y);
        await CarryLobbyChair(room, ordered[0], start.Y);
        await MoveAcrossLobby(start.X - 440);
        float north = Trial.Scope.ToGlobal(Trial.Scope.Bounds.Position).Y + 1120;
        await Run("move_forward", () => Player.GlobalPosition.Y <= north, 240);
        await CarryLobbyChair(room, ordered[1], north);
        Check(room.LitCount == 3 && !room.Chest.TryUnlockAndOpen(Player), "three chairs cannot solve four plates");
        await CarryLobbyChair(room, ordered[3], north);
        await MoveAcrossLobby(room.Chest.GlobalPosition.X);
        await Run("move_back", () => room.Chest.CanInteract(Player), 140);
        Check(room.AllLit && Player.CurrentHealth == health, "four-chair route clears both spike gates without damage");
        await Open();
        foreach (var placed in GetChildren().OfType<RigidBodyWorldItemEntity>().Where(c => c.ItemDefinition!.IsFurniture))
            placed.QueueFree();
        await Frames(5);
    }
}
