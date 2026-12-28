using Godot;
using System;
using System.Collections.Generic;
using Kuros.Core;
using Kuros.Fx;

namespace Kuros.Managers
{
    /// <summary>
    /// 战斗区域边界（"空气墙"）：
    /// 由4个StaticBody2D + CollisionShape2D构成的矩形边界。
    /// 阻挡玩家和敌人离开战斗区域；可选地为被墙挡住的 actor 生成贴墙警告特效。
    /// </summary>
    [GlobalClass]
    public partial class BattleArenaBoundary : Node2D
    {
        /// <summary>直接创建时为世界坐标。BattleArena 创建的边界使用局部矩形。</summary>
        public Rect2 ArenaRect { get; set; }
        internal bool RectIsLocal { get; init; }

        /// <summary>墙体厚度（向内缩进多少）。</summary>
        public float WallThickness { get; set; } = 2f;

        /// <summary>碰撞层。</summary>
        public uint CollisionLayer { get; set; } = 5u;

        /// <summary>碰撞掩码。</summary>
        public uint CollisionMask { get; set; } = 0b101u; // Layer 0 + Layer 2

        /// <summary>房外玩家可入场；完整进入后锁定，敌人始终受墙体阻挡。</summary>
        public bool AllowPlayerEntryFromOutside { get; set; } = true;
        public float PlayerEntryInset { get; set; } = 12f;

        /// <summary>被墙阻挡时生成的接触特效，null 时不启用。</summary>
        public PackedScene? BlockedWarningScene { get; set; }
        /// <summary>警告位置相对接触点的额外偏移（世界坐标）。</summary>
        public Vector2 BlockedWarningOffset { get; set; }
        /// <summary>沿墙面向外的法线内缩距离，避免特效埋进墙里。</summary>
        public float BlockedWarningInset { get; set; }
        /// <summary>离开墙面后的淡出时长（秒）。</summary>
        public float BlockedWarningFadeSeconds { get; set; } = 0.25f;
        /// <summary>不再推墙但身体仍贴墙该距离内时，保持警告不淡出。</summary>
        public float BlockedWarningStayDistance { get; set; } = 8f;

        private sealed class Admission
        {
            public PhysicsBody2D Player = null!;
            public bool IgnoringWalls;
        }
        private sealed class WarningFx
        {
            public Node2D Root = null!;
            public Color Tint;
            public StaticBody2D? Wall;
            public float FadeRemaining = -1f;
        }
        private readonly Dictionary<ulong, Admission> _players = new();
        private readonly List<ulong> _removedPlayers = new();
        private readonly List<StaticBody2D> _walls = new();
        private readonly Dictionary<ulong, WarningFx> _warnings = new();
        private readonly List<CharacterBody2D> _warningActors = new();
        private readonly HashSet<ulong> _contactedThisFrame = new();
        private readonly List<ulong> _fadeScratch = new();
        private float _playerRefreshTimer;

        private StaticBody2D? _topWall;
        private StaticBody2D? _bottomWall;
        private StaticBody2D? _leftWall;
        private StaticBody2D? _rightWall;

        public override void _Ready()
        {
            CreateWalls();
            if (AllowPlayerEntryFromOutside) RefreshPlayers();
            if (BlockedWarningScene != null) RefreshWarningActors();
            SetPhysicsProcess(AllowPlayerEntryFromOutside || BlockedWarningScene != null);
        }

        public override void _PhysicsProcess(double delta)
        {
            _playerRefreshTimer -= (float)delta;
            if (_playerRefreshTimer <= 0f)
            {
                _playerRefreshTimer = .25f;
                if (AllowPlayerEntryFromOutside) RefreshPlayers();
                if (BlockedWarningScene != null) RefreshWarningActors();
            }

            if (AllowPlayerEntryFromOutside)
            {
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

            if (BlockedWarningScene != null) UpdateBlockedWarnings((float)delta);
        }

        private void RefreshWarningActors()
        {
            _warningActors.Clear();
            foreach (Node node in GetTree().GetNodesInGroup("player"))
                if (node is CharacterBody2D player) _warningActors.Add(player);
            foreach (Node node in GetTree().GetNodesInGroup("enemies"))
                if (node is CharacterBody2D enemy && enemy is not GameActor { IsDeadOrDying: true })
                    _warningActors.Add(enemy);
        }

        /// <summary>读取 actor 上一次 MoveAndSlide 与空气墙的滑行碰撞。
        /// 注意 GetLastMotion 是滑行后的实际位移（被墙吃掉的分量不保留），不能用来判断推墙方向；
        /// 只要与墙存在滑行碰撞即视为接触，并优先保持上一帧的同一面墙，避免转角处来回跳。</summary>
        private bool TryGetWallContact(CharacterBody2D actor, StaticBody2D? preferred,
            out StaticBody2D wall, out Vector2 point)
        {
            wall = null!;
            point = default;
            StaticBody2D? first = null;
            Vector2 firstPoint = default;

            int count = actor.GetSlideCollisionCount();
            for (int i = 0; i < count; i++)
            {
                var collision = actor.GetSlideCollision(i);
                if (collision.GetCollider() is not StaticBody2D candidate || !_walls.Contains(candidate)) continue;
                Vector2 contact = collision.GetPosition() + collision.GetNormal() * BlockedWarningInset;
                if (candidate == preferred)
                {
                    wall = candidate;
                    point = contact;
                    return true;
                }
                if (first == null)
                {
                    first = candidate;
                    firstPoint = contact;
                }
            }

            if (first == null) return false;
            wall = first;
            point = firstPoint;
            return true;
        }

        private float DistanceToWall(CharacterBody2D actor, StaticBody2D wall)
        {
            if (!TryGetBodyBounds(actor, out var bounds)) return float.MaxValue;
            if (wall == _topWall) return Mathf.Max(0f, bounds.Position.Y - ArenaRect.Position.Y);
            if (wall == _bottomWall) return Mathf.Max(0f, ArenaRect.End.Y - bounds.End.Y);
            if (wall == _leftWall) return Mathf.Max(0f, bounds.Position.X - ArenaRect.Position.X);
            if (wall == _rightWall) return Mathf.Max(0f, ArenaRect.End.X - bounds.End.X);
            return float.MaxValue;
        }

        private Side SideForWall(StaticBody2D wall)
        {
            if (wall == _topWall) return Side.Top;
            if (wall == _bottomWall) return Side.Bottom;
            if (wall == _leftWall) return Side.Left;
            return Side.Right;
        }

        private void UpdateBlockedWarnings(float delta)
        {
            _contactedThisFrame.Clear();
            foreach (var actor in _warningActors)
            {
                if (!IsInstanceValid(actor) || !actor.IsInsideTree()) continue;
                ulong id = actor.GetInstanceId();
                _warnings.TryGetValue(id, out var fx);
                if (fx != null && (!IsInstanceValid(fx.Root) || fx.Root.IsQueuedForDeletion() || !fx.Root.IsInsideTree()))
                {
                    _warnings.Remove(id);
                    fx = null;
                }

                if (TryGetWallContact(actor, fx?.Wall, out var wall, out var point))
                {
                    _contactedThisFrame.Add(id);
                    if (fx == null)
                    {
                        fx = SpawnWarning();
                        if (fx == null) continue;
                        _warnings[id] = fx;
                    }
                    fx.Root.GlobalPosition = point + BlockedWarningOffset;
                    if (fx.Wall != wall)
                    {
                        fx.Wall = wall;
                        NotifySide(fx.Root, SideForWall(wall));
                    }
                    if (fx.FadeRemaining >= 0f) fx.Root.Modulate = fx.Tint;
                    fx.FadeRemaining = -1f;
                    continue;
                }

                // 停止推墙但身体仍贴在同一面墙上：保持显示，不淡出。
                if (fx?.Wall != null && DistanceToWall(actor, fx.Wall) <= BlockedWarningStayDistance)
                {
                    _contactedThisFrame.Add(id);
                    if (fx.FadeRemaining >= 0f) fx.Root.Modulate = fx.Tint;
                    fx.FadeRemaining = -1f;
                }
            }

            _fadeScratch.Clear();
            foreach (ulong id in _warnings.Keys) _fadeScratch.Add(id);
            foreach (ulong id in _fadeScratch)
            {
                if (_contactedThisFrame.Contains(id)) continue;
                if (!_warnings.TryGetValue(id, out var fx)) continue;
                if (!IsInstanceValid(fx.Root)) { _warnings.Remove(id); continue; }

                float fade = Mathf.Max(BlockedWarningFadeSeconds, 0.01f);
                if (fx.FadeRemaining < 0f) fx.FadeRemaining = fade;
                fx.FadeRemaining -= delta;
                if (fx.FadeRemaining <= 0f)
                {
                    fx.Root.QueueFree();
                    _warnings.Remove(id);
                    continue;
                }
                Color color = fx.Tint;
                color.A *= fx.FadeRemaining / fade;
                fx.Root.Modulate = color;
            }
        }

        private WarningFx? SpawnWarning()
        {
            if (BlockedWarningScene == null || !BlockedWarningScene.CanInstantiate()) return null;
            Node node = BlockedWarningScene.Instantiate();
            if (node is not Node2D root)
            {
                node.QueueFree();
                return null;
            }

            AddChild(root);
            return new WarningFx { Root = root, Tint = root.Modulate };
        }

        private static void NotifySide(Node node, Side side)
        {
            if (node is IWallContactEffect effect) effect.SetWallSide(side);
            foreach (Node child in node.GetChildren()) NotifySide(child, side);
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

        private bool TryGetBodyBounds(PhysicsBody2D body, out Rect2 bounds)
        {
            bounds = default;
            bool found = false;
            var pose = RectIsLocal ? GlobalTransform.AffineInverse() * body.GlobalTransform : body.GlobalTransform;
            foreach (uint owner in body.GetShapeOwners())
            {
                if (body.IsShapeOwnerDisabled(owner)) continue;
                var transform = pose * body.ShapeOwnerGetTransform(owner);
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
            _warnings.Clear();
            _warningActors.Clear();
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

            if (RectIsLocal) body.Position = wallCenter;
            else body.GlobalPosition = wallCenter;
            _walls.Add(body);

            return body;
        }
    }
}
