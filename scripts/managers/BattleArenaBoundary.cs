using Godot;
using System;
using System.Collections.Generic;

namespace Kuros.Managers
{
    /// <summary>
    /// 战斗区域边界（"空气墙"）：
    /// 由4个StaticBody2D + CollisionShape2D构成的矩形边界。
    /// 阻挡玩家和敌人离开战斗区域。
    /// </summary>
    [GlobalClass]
    public partial class BattleArenaBoundary : Node2D
    {
        /// <summary>战斗区域矩形（世界坐标）。</summary>
        public Rect2 ArenaRect { get; set; }

        /// <summary>墙体厚度（向内缩进多少）。</summary>
        public float WallThickness { get; set; } = 2f;

        /// <summary>碰撞层。</summary>
        public uint CollisionLayer { get; set; } = 5u;

        /// <summary>碰撞掩码。</summary>
        public uint CollisionMask { get; set; } = 0b101u; // Layer 0 + Layer 2

        /// <summary>房外玩家可入场；完整进入后锁定，敌人始终受墙体阻挡。</summary>
        public bool AllowPlayerEntryFromOutside { get; set; } = true;
        public float PlayerEntryInset { get; set; } = 12f;

        private sealed class Admission
        {
            public PhysicsBody2D Player = null!;
            public bool IgnoringWalls;
        }
        private readonly Dictionary<ulong, Admission> _players = new();
        private readonly List<ulong> _removedPlayers = new();
        private readonly List<StaticBody2D> _walls = new();
        private float _playerRefreshTimer;

        private StaticBody2D? _topWall;
        private StaticBody2D? _bottomWall;
        private StaticBody2D? _leftWall;
        private StaticBody2D? _rightWall;

        public override void _Ready()
        {
            CreateWalls();
            if (AllowPlayerEntryFromOutside) RefreshPlayers();
            SetPhysicsProcess(AllowPlayerEntryFromOutside);
        }

        public override void _PhysicsProcess(double delta)
        {
            _playerRefreshTimer -= (float)delta;
            if (_playerRefreshTimer <= 0f) { RefreshPlayers(); _playerRefreshTimer = .25f; }
            _removedPlayers.Clear();
            foreach (var (id, state) in _players)
            {
                var player = state.Player;
                if (!IsInstanceValid(player) || !player.IsInsideTree() || !player.IsInGroup("player"))
                {
                    SetIgnoringWalls(state, false); _removedPlayers.Add(id); continue;
                }
                UpdateAdmission(state);
            }
            foreach (ulong id in _removedPlayers) _players.Remove(id);
        }

        private void RefreshPlayers()
        {
            foreach (var node in GetTree().GetNodesInGroup("player"))
                if (node is PhysicsBody2D player && !_players.ContainsKey(player.GetInstanceId()))
                {
                    var state = new Admission { Player = player };
                    _players.Add(player.GetInstanceId(), state);
                    // 新出现或尚在门槛上的玩家先获得准入许可，再按实际身体范围确认入场。
                    SetIgnoringWalls(state, true);
                    UpdateAdmission(state);
                }
        }

        private void UpdateAdmission(Admission state)
        {
            if (!TryGetBodyBounds(state.Player, out var bounds)) return;
            float inset = Mathf.Clamp(PlayerEntryInset, 0, Mathf.Max(0, Mathf.Min(ArenaRect.Size.X, ArenaRect.Size.Y) * .5f - 1));
            if (state.IgnoringWalls)
            {
                if (ArenaRect.Grow(-inset).Encloses(bounds)) SetIgnoringWalls(state, false);
            }
            // 已入场者靠近边缘时保持锁定。只有整个身体已在外墙之外（例如传送）才重新准入。
            else if (!ArenaRect.Grow(WallThickness + 2).Intersects(bounds, includeBorders: true))
                SetIgnoringWalls(state, true);
        }

        private static bool TryGetBodyBounds(PhysicsBody2D body, out Rect2 bounds)
        {
            bounds = default;
            bool found = false;
            foreach (uint owner in body.GetShapeOwners())
            {
                if (body.IsShapeOwnerDisabled(owner)) continue;
                var transform = body.GlobalTransform * body.ShapeOwnerGetTransform(owner);
                for (int i = 0; i < body.ShapeOwnerGetShapeCount(owner); i++)
                {
                    var shape = body.ShapeOwnerGetShape(owner, i);
                    var rect = transform * shape.GetRect();
                    bounds = found ? bounds.Merge(rect) : rect;
                    found = true;
                }
            }
            return found;
        }

        private void SetIgnoringWalls(Admission state, bool ignoring)
        {
            if (state.IgnoringWalls == ignoring) return;
            state.IgnoringWalls = ignoring;
            if (!IsInstanceValid(state.Player)) return;
            foreach (var wall in _walls)
            {
                if (!IsInstanceValid(wall)) continue;
                if (ignoring)
                {
                    wall.AddCollisionExceptionWith(state.Player);
                    state.Player.AddCollisionExceptionWith(wall);
                }
                else
                {
                    wall.RemoveCollisionExceptionWith(state.Player);
                    state.Player.RemoveCollisionExceptionWith(wall);
                }
            }
        }

        public override void _ExitTree()
        {
            foreach (var state in _players.Values) SetIgnoringWalls(state, false);
            _players.Clear();
        }

        /// <summary>
        /// 创建四面体边界。
        /// </summary>
        private void CreateWalls()
        {
            Vector2 arenaEnd = ArenaRect.Position + ArenaRect.Size;
            Vector2 arenaCenter = ArenaRect.Position + ArenaRect.Size / 2f;

            // 上墙（Y-）
            _topWall = CreateWall(
                "TopWall",
                new Vector2(arenaCenter.X, ArenaRect.Position.Y - WallThickness / 2f),
                new Vector2(ArenaRect.Size.X, WallThickness)
            );

            // 下墙（Y+）
            _bottomWall = CreateWall(
                "BottomWall",
                new Vector2(arenaCenter.X, arenaEnd.Y + WallThickness / 2f),
                new Vector2(ArenaRect.Size.X, WallThickness)
            );

            // 左墙（X-）
            _leftWall = CreateWall(
                "LeftWall",
                new Vector2(ArenaRect.Position.X - WallThickness / 2f, arenaCenter.Y),
                new Vector2(WallThickness, ArenaRect.Size.Y)
            );

            // 右墙（X+）
            _rightWall = CreateWall(
                "RightWall",
                new Vector2(arenaEnd.X + WallThickness / 2f, arenaCenter.Y),
                new Vector2(WallThickness, ArenaRect.Size.Y)
            );
        }

        /// <summary>
        /// 创建单个墙体。
        /// </summary>
        private StaticBody2D CreateWall(string wallName, Vector2 wallCenter, Vector2 wallSize)
        {
            var body = new StaticBody2D
            {
                Name = wallName,
                CollisionLayer = CollisionLayer,
                CollisionMask = CollisionMask
            };

            var shape = new CollisionShape2D
            {
                Shape = new RectangleShape2D { Size = wallSize }
            };

            body.AddChild(shape);
            AddChild(body);

            body.GlobalPosition = wallCenter;
            _walls.Add(body);

            return body;
        }
    }
}
