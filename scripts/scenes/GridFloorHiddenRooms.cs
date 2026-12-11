using System.Collections.Generic;
using System.Linq;
using Godot;
using Kuros.Environments;
using Kuros.Systems.Stage;

namespace Kuros.Scenes;

internal sealed partial class GridFloorGenerator
{
    private sealed class HiddenConnection
    {
        internal Vector2I HiddenCell { get; init; }
        internal Vector2I ParentCell { get; init; }
        internal GridHiddenAccessProfile Profile { get; init; } = null!;
        internal string SourceAnchor { get; init; } = "";
        internal string DestinationAnchor { get; init; } = "";
        internal bool IsOpen { get; set; }
        private bool _destroyEffectsPlayed;

        internal bool TryClaimDestroyEffects()
        {
            if (_destroyEffectsPlayed) return false;
            _destroyEffectsPlayed = true;
            return true;
        }
    }

    private readonly HashSet<Vector2I> _hiddenRooms = new();
    // 只有物理门洞进入此表，传送连接不会改变空气墙或主路拓扑。
    private readonly Dictionary<(Vector2I First, Vector2I Second), HiddenConnection> _hiddenDoors = new();
    private readonly List<HiddenConnection> _hiddenConnections = new();
    private readonly record struct HiddenCandidate(Vector2I Cell, Vector2I Parent, RoomContentSelection Content,
        string SourceAnchor = "", string DestinationAnchor = "");

    private void PlanHiddenRooms((PackedScene Scene, RoomGeometry Geometry) template, ulong layoutSeed)
    {
        _hiddenRooms.Clear();
        _hiddenDoors.Clear();
        _hiddenConnections.Clear();
        if (_config.HiddenRooms is not { MaxRooms: > 0 } settings) return;
        var configuredProfiles = settings.AccessProfiles.Count > 0
            ? settings.AccessProfiles.ToArray() : new[] { new GridHiddenAccessProfile() };
        var profiles = configuredProfiles.Where(profile => profile != null && float.IsFinite(profile.Weight)
            && profile.Weight > 0 && IsValidHiddenAccessProfile(profile, settings)).ToArray();
        if (profiles.Length == 0)
        {
            GD.PushWarning("[GridFloorGenerator] 隐藏房缺少有效的入口方案：请检查权重、连接方式、解锁条件及场景。");
            return;
        }

        var contents = new List<RoomContentSelection>();
        foreach (var source in _roomSources.Hidden)
        {
            if (source.Definition is not { LayoutKind: RoomLayoutKind.Grid, RoomType: RoomType.Hidden } definition
                || source.LoadScene() is not { } scene || !scene.CanInstantiate()) continue;
            var instance = scene.Instantiate();
            if (instance is GridRoomContent { Footprint: var size } && size == Vector2I.One)
                contents.Add(new RoomContentSelection(scene, definition));
            instance.Free();
        }
        if (contents.Count == 0)
        {
            GD.PushWarning("[GridFloorGenerator] 上层房间来源缺少有效的 1×1 Hidden 候选，请检查统一目录的主题、布局与房型。");
            return;
        }

        var slotCache = new Dictionary<PackedScene, (string Path, string Tag)[]>();
        var usedSlots = new HashSet<(Vector2I Room, string Path)>();
        using var random = new RandomNumberGenerator { Seed = layoutSeed ^ 0x9E3779B97F4A7C15UL };
        for (int count = 0; count < settings.MaxRooms; count++)
        {
            var options = new List<(GridHiddenAccessProfile Profile, List<HiddenCandidate> Candidates)>();
            foreach (var profile in profiles)
            {
                var candidates = new List<HiddenCandidate>();
                foreach (var cell in _blocked.OrderBy(cell => cell.Y).ThenBy(cell => cell.X))
                {
                    if (!IsInsideGrid(cell) || _config.BlockedCells.Contains(cell)) continue;
                    foreach (var direction in Directions)
                    {
                        var parent = cell + direction;
                        if (!_rooms.Contains(parent) || parent == BeginCell || parent == EndCell ||
                            _hiddenRooms.Contains(parent)) continue;
                        // 保留实际相邻占格；大房间只在查找内容和插槽时解析到整个房间。
                        var (first, second) = SharedEdge(cell, parent);
                        if (profile.Connection == HiddenConnectionKind.Doorway)
                        {
                            if (IsForcedClosed(first, second)) continue;
                            foreach (var content in contents) candidates.Add(new HiddenCandidate(cell, parent, content));
                            continue;
                        }
                        Vector2I parentRoom = GetRoomBounds(parent).Position;
                        if (!_plannedContents.TryGetValue(parentRoom, out var source)) continue;
                        foreach (var slot in Slots(source.Scene).Where(slot => slot.Tag == profile.AnchorTag
                                     && !usedSlots.Contains((parentRoom, slot.Path))))
                        foreach (var content in contents)
                        foreach (var destination in Slots(content.Scene).Where(slot => slot.Tag == profile.AnchorTag))
                            candidates.Add(new HiddenCandidate(cell, parent, content, slot.Path, destination.Path));
                    }
                }
                if (candidates.Count > 0) options.Add((profile, candidates));
            }
            if (options.Count == 0) break;
            float roll = random.Randf() * options.Sum(option => option.Profile.Weight);
            var option = options[^1];
            foreach (var entry in options)
            {
                roll -= entry.Profile.Weight;
                if (roll <= 0) { option = entry; break; }
            }
            var chosen = option.Candidates[random.RandiRange(0, option.Candidates.Count - 1)];
            _blocked.Remove(chosen.Cell);
            _rooms.Add(chosen.Cell);
            _hiddenRooms.Add(chosen.Cell);
            _placements.Add(new RoomPlacement(template.Scene, new Rect2I(chosen.Cell, Vector2I.One), template.Geometry.Center));
            _plannedContents.Add(chosen.Cell, chosen.Content);
            var connection = new HiddenConnection
            {
                HiddenCell = chosen.Cell, ParentCell = chosen.Parent, Profile = option.Profile,
                SourceAnchor = chosen.SourceAnchor, DestinationAnchor = chosen.DestinationAnchor
            };
            _hiddenConnections.Add(connection);
            if (option.Profile.Connection == HiddenConnectionKind.Doorway)
                _hiddenDoors.Add(SharedEdge(chosen.Cell, chosen.Parent), connection);
            else
                usedSlots.Add((GetRoomBounds(chosen.Parent).Position, chosen.SourceAnchor));
        }
        if (_hiddenRooms.Count < settings.MaxRooms)
            GD.PushWarning($"[GridFloorGenerator] 隐藏房目标 {settings.MaxRooms} 间，实际生成 {_hiddenRooms.Count} 间：剩余随机空格、合法墙段或未占用传送锚点不足。");

        (string Path, string Tag)[] Slots(PackedScene scene)
        {
            if (slotCache.TryGetValue(scene, out var slots)) return slots;
            var content = scene.Instantiate<GridRoomContent>();
            content.PrepareForGrid();
            slots = content.GetHiddenPortalAnchors().Select(anchor =>
                (content.GetPathTo(anchor).ToString(), anchor.AnchorTag)).ToArray();
            content.Free();
            slotCache.Add(scene, slots);
            return slots;
        }
    }

    private static bool IsValidHiddenAccessProfile(GridHiddenAccessProfile profile, GridHiddenRoomSettings settings)
    {
        if (profile.Connection == HiddenConnectionKind.Doorway)
            return profile.Unlock == HiddenUnlockKind.Destroy
                && IsDestructibleWallScene(profile.HorizontalWallScene ?? settings.HorizontalWallScene)
                && IsDestructibleWallScene(profile.VerticalWallScene ?? settings.VerticalWallScene);
        if (profile.Connection != HiddenConnectionKind.Teleport ||
            profile.Unlock is not (HiddenUnlockKind.Interact or HiddenUnlockKind.Mechanism) ||
            profile.PortalScene?.CanInstantiate() != true) return false;
        var portal = profile.PortalScene.Instantiate();
        bool valid = portal is HiddenRoomPortal && portal.GetNodeOrNull<Marker2D>("ArrivalPoint") != null
            && portal.GetNodeOrNull<Area2D>("InteractArea") != null && portal.GetNodeOrNull<Label>("HintLabel") != null
            && portal.GetNodeOrNull<HiddenPortalPodVisual>("PodVisual") != null
            && portal.GetNodeOrNull<AnimationPlayer>("AnimationPlayer") != null
            && portal.GetNodeOrNull<AnimatedSprite2D>("FrontSort/front") != null
            && portal.GetNodeOrNull<AnimatedSprite2D>("BackSort/back") != null
            && portal.GetNodeOrNull<AnimatedSprite2D>("ObstructionWarning") != null
            && portal.GetNodeOrNull<CollisionShape2D>("EnterArea/CollisionShape2D")?.Shape != null
            && portal.GetNodeOrNull<CollisionShape2D>("LiftBlock/CollisionShape2D")?.Shape != null
            && portal.GetNodeOrNull<StaticBody2D>("CabinWalls") != null;
        portal.Free();
        return valid;
    }

    private static bool IsDestructibleWallScene(PackedScene? scene)
    {
        if (scene?.CanInstantiate() != true) return false;
        var instance = scene.Instantiate();
        bool valid = instance is Node2D && instance.GetNodeOrNull<DestructibleWall>("DestructibleWall") != null
            && instance.GetNodeOrNull<Marker2D>("WallAnchor") != null;
        instance.Free();
        return valid;
    }

    private bool CanEnterHiddenRoom(Vector2I room) => !_hiddenRooms.Contains(room)
        || _hiddenConnections.Any(connection => connection.HiddenCell == room && connection.IsOpen);

    private void MountHiddenPortals(Dictionary<Vector2I, GridRoomTemplate> rooms)
    {
        foreach (var connection in _hiddenConnections.Where(connection => connection.Profile.Connection == HiddenConnectionKind.Teleport))
        {
            Vector2I parentRoom = GetRoomBounds(connection.ParentCell).Position;
            var source = _contents[parentRoom].GetNode<HiddenPortalAnchor>(connection.SourceAnchor);
            var destination = _contents[connection.HiddenCell].GetNode<HiddenPortalAnchor>(connection.DestinationAnchor);
            var first = Mount(source, GetRoomFloor(rooms[connection.ParentCell], connection.ParentCell));
            var second = Mount(destination, GetRoomFloor(rooms[connection.HiddenCell], connection.HiddenCell));
            first.PairWith(second);
            foreach (var portal in new[] { first, second })
            {
                portal.IsUnlocked = connection.Profile.Unlock == HiddenUnlockKind.Interact;
                portal.CanUseConnection = () => _cutscenes?.IsPlaying != true;
                portal.Unlocked += () => connection.IsOpen = true;
                portal.Teleported += actor =>
                {
                    if (actor != _player) return;
                    connection.IsOpen = true;
                    UpdatePlayerRoom(committedPortalTransfer: true);
                };
            }

            HiddenRoomPortal Mount(HiddenPortalAnchor anchor, Rect2 floor)
            {
                var portal = connection.Profile.PortalScene!.Instantiate<HiddenRoomPortal>();
                portal.Name = "HiddenRoomPortal";
                anchor.AddChild(portal);
                portal.ConfigureArrival(anchor.GetArrivalPosition(), _world.GlobalTransform * floor);
                return portal;
            }
        }
    }

    private void MountHiddenDoor(HiddenConnection connection, Vector2 start, Vector2 end, WallEdge edge)
    {
        bool vertical = start.X == end.X;
        var scene = vertical ? connection.Profile.VerticalWallScene ?? _config.HiddenRooms!.VerticalWallScene!
            : connection.Profile.HorizontalWallScene ?? _config.HiddenRooms!.HorizontalWallScene!;
        var gates = new List<DestructibleWall>();
        foreach (var face in new[] { edge.First, edge.Second })
        {
            var wall = scene.Instantiate<Node2D>();
            var bounds = new Rect2(start + face.Inset.Min(Vector2.Zero), end - start + face.Inset.Abs());
            Vector2 localAnchor = wall.Transform * wall.GetNode<Marker2D>("WallAnchor").Position;
            AddWallArt(wall, bounds.GetCenter(), localAnchor, Vector2.One, interior: true);
            var gate = wall.GetNode<DestructibleWall>("DestructibleWall");
            Rect2 localBounds = gate.GlobalTransform.AffineInverse() * (_walls.GlobalTransform * bounds);
            gate.ConfigureFootprint(localBounds);
            gates.Add(gate);
        }
        foreach (var gate in gates)
        {
            // 两面同时被范围攻击打碎时，也只生成一组破坏反馈。
            gate.TryClaimDestroyEffects = connection.TryClaimDestroyEffects;
            gate.PassageOpened += () =>
            {
                connection.IsOpen = true;
                _passages.Add(edge.Cells);
                foreach (var other in gates)
                    if (GodotObject.IsInstanceValid(other) && !other.IsOpen && !other.IsDeadOrDying)
                        other.KillForced();
            };
        }
    }
}
