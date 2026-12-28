using Godot;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems.Inventory;
using System;
using System.Linq;

namespace Kuros.Tests;

/// <summary>单次试玩的房间、角色和镜头。切换配置时整组卸载，正式房间不依赖这些试玩设施。</summary>
public partial class ChallengeTrial : Node2D
{
    public GridRoomContent Room { get; private set; } = null!;
    public RewardChest Chest { get; private set; } = null!;
    public SamplePlayer Player { get; private set; } = null!;
    public P2CompanionController Companion { get; private set; } = null!;
    public Camera2D Camera { get; private set; } = null!;
    public RoomScope2D Scope { get; private set; } = null!;
    public Marker2D? Entrance { get; set; }
    private ChallengeRoomOption _option = null!;
    private Marker2D? _focus;

    public void Assemble(ChallengeRoomOption option, PackedScene playerScene, PackedScene companionScene)
    {
        _option = option;
        Name = "World";
        YSortEnabled = true;
        Room = option.RoomScene.Instantiate<GridRoomContent>();
        Room.Name = "Room";
        Chest = Room.GetNode<RewardChest>(option.ChestPath);
        if (!option.EntrancePath.IsEmpty) Entrance = Room.GetNode<Marker2D>(option.EntrancePath);
        // 宝箱策略在入树时绑定范围。外部范围必须先于房间入树，自带范围的房间直接复用。
        if (option.ScopePath.IsEmpty)
            AddTemplateBounds();
        else
            Scope = Room.GetNode<RoomScope2D>(option.ScopePath);
        AddChild(Room);
        if (option.ExitSize.X > 0 && option.ExitSize.Y > 0) AddSouthExit();

        Player = playerScene.Instantiate<SamplePlayer>();
        Player.Name = "MainCharacter";
        Player.Position = option.PlayerStart;
        AddChild(Player);
        Companion = companionScene.Instantiate<P2CompanionController>();
        Companion.Name = "P2";
        Companion.Position = option.CompanionStart;
        if (!option.CompanionOffset.IsZeroApprox()) Companion.FollowOffset = option.CompanionOffset;
        AddChild(Companion);
        Companion.PlayerPath = Companion.GetPathTo(Player);

        if (option.CombatCamera)
        {
            _focus = new Marker2D();
            AddChild(_focus);
            Camera = new CameraFollow { Target = _focus, FollowSpeed = option.Smoothing };
            Camera.TreeEntered += PositionCombatCamera;
        }
        else
        {
            Camera = new Camera2D { PositionSmoothingEnabled = option.Smoothing > 0 };
            if (option.Smoothing > 0) Camera.PositionSmoothingSpeed = option.Smoothing;
        }
        Camera.Name = "Camera2D";
        Camera.Zoom = Vector2.One * option.Zoom;
        Camera.Position = option.FixedCamera ? option.CameraCenter : Player.Position;
        AddChild(Camera);
    }

    private void PositionCombatCamera()
    {
        if (Camera is not CameraFollow follow) return;
        var area = Scope.Bounds;
        area.Size += Vector2.Down * _option.ExitSize.Y;
        var bounds = Scope.GlobalTransform * area;
        follow.SetMapBounds(bounds.Position, bounds.End);
        _focus!.GlobalPosition = Scope.ToGlobal(Scope.Bounds.GetCenter());
    }

    private StaticBody2D AddWalls()
    {
        var walls = new StaticBody2D { Name = "Walls", CollisionMask = 6 };
        walls.AddToGroup("throw_blocking_wall");
        AddChild(walls);
        return walls;
    }

    private static void Edge(StaticBody2D walls, Vector2 center, Vector2 size)
    {
        walls.AddChild(new CollisionShape2D { Position = center, Shape = new RectangleShape2D { Size = size } });
    }

    private void AddNorthWall(Vector2 position)
    {
        if (_option.NorthWall == null) return;
        var wall = _option.NorthWall.Instantiate<Node2D>();
        wall.Position = position;
        AddChild(wall);
    }

    private void AddTemplateBounds()
    {
        var template = _option.Template?.Instantiate<GridRoomTemplate>()
            ?? throw new InvalidOperationException($"试玩房间 {_option.Title} 需要配置 ScopePath 或 Template。");
        Rect2 bounds, floor;
        try
        {
            var shape = template.GetNode<CollisionShape2D>(_option.TemplateBoundsPath);
            bounds = shape.GlobalTransform * ((RectangleShape2D)shape.Shape).GetRect();
            floor = template.GetWalkableBounds(bounds);
        }
        finally { template.Free(); }
        Scope = new RoomScope2D { Name = "Scope", Bounds = bounds };
        AddChild(Scope);
        var walls = AddWalls();
        float top = floor.Position.Y - bounds.Position.Y;
        float bottom = bounds.End.Y - floor.End.Y;
        Edge(walls, new(bounds.GetCenter().X, bounds.Position.Y + top / 2), new(bounds.Size.X, top));
        Edge(walls, new(bounds.GetCenter().X, bounds.End.Y - bottom / 2), new(bounds.Size.X, bottom));
        int count = Mathf.Max(1, Room.Footprint.X);
        for (int i = 0; i < count; i++)
            AddNorthWall(new(bounds.Position.X + (i + .5f) * bounds.Size.X / count, bounds.Position.Y + top / 2));
        void Side(float outer, float inner, bool flip)
        {
            float x = (outer + inner) / 2, width = Mathf.Abs(outer - inner);
            Edge(walls, new(x, floor.GetCenter().Y), new(width, floor.Size.Y));
            if (_option.SideWall is not { } texture) return;
            AddChild(new Sprite2D {
                ZIndex = -2, Texture = texture, FlipH = flip,
                Position = new(x, (floor.Position.Y + bounds.End.Y) / 2),
                Scale = new Vector2(width, bounds.End.Y - floor.Position.Y) / texture.GetSize()
            });
        }
        Side(bounds.Position.X, floor.Position.X, true);
        Side(bounds.End.X, floor.End.X, false);
    }

    private void AddSouthExit()
    {
        var bounds = Scope.Bounds;
        var exit = _option.ExitSize;
        float thickness = _option.WallThickness;
        float center = bounds.GetCenter().X, end = bounds.End.Y;
        float wing = (bounds.Size.X - exit.X) / 2;
        var walls = AddWalls();
        AddNorthWall(new(center, _option.NorthWallY));
        var cap = new Vector2(bounds.Size.X + thickness, thickness);
        Edge(walls, new(center, bounds.Position.Y + _option.NorthInset - thickness / 2), cap);
        Edge(walls, new(center, end + exit.Y + thickness / 2), cap);
        foreach (int sign in new[] { -1, 1 })
        {
            Edge(walls, new(center + sign * cap.X / 2, bounds.GetCenter().Y), new(thickness, bounds.Size.Y + exit.Y + thickness));
            Edge(walls, new(center + sign * (exit.X + wing) / 2, end + thickness / 2), new(wing, thickness));
            Edge(walls, new(center + sign * (exit.X + thickness) / 2, end + exit.Y / 2), new(thickness, exit.Y));
        }
        if (_option.ExitTexture is { } texture)
            AddChild(new Sprite2D {
                Name = "SouthExit", ZIndex = -12, Material = _option.ExitMaterial, Texture = texture,
                Position = new(center, end + exit.Y / 2), RegionEnabled = true,
                RegionRect = new Rect2(new Vector2((texture.GetWidth() - exit.X) / 2, 0), exit)
            });
    }

    public void SetOverview(bool overview, float? manualZoom = null)
    {
        Rect2 bounds = Scope.Bounds;
        bool passage = _option.ExitSize.Y > 0;
        if (overview && passage) bounds.Size += Vector2.Down * _option.ExitSize.Y;
        Vector2 size = GetViewportRect().Size;
        var fit = size / bounds.Size;
        var zoom = Vector2.One * (overview ? Mathf.Min(fit.X * .97f, fit.Y * .77f) : manualZoom ?? _option.Zoom);
        bool switched = !Camera.Zoom.IsEqualApprox(zoom);
        if (switched) Camera.Zoom = zoom;
        var focus = bounds.GetCenter();
        if (!overview)
        {
            var player = Scope.ToLocal(Player.GlobalPosition);
            if (_option.FixedCamera) focus = _option.CameraCenter;
            else
            {
                // 南门房默认固定在房间中心，手动放大后允许跟随玩家。
                if (!passage || zoom.X > _option.Zoom)
                {
                    var padding = _option.Template == null ? Vector2.One : new Vector2(1, .8f);
                    var travel = ((bounds.Size - size / zoom * padding) / 2).Max(Vector2.Zero);
                    focus = player.Clamp(focus - travel, focus + travel);
                }
                if (passage) focus.Y += Mathf.Max(0, player.Y - bounds.End.Y + _option.ExitMargin);
            }
        }
        if (Camera is CameraFollow follow)
        {
            _focus!.GlobalPosition = Scope.ToGlobal(focus);
            if (switched) follow.SnapToTarget();
        }
        else
        {
            Camera.GlobalPosition = Scope.ToGlobal(focus);
            if (switched) Camera.ResetSmoothing();
        }
    }

    public int TrialWeaponSlot { get; private set; } = -1;

    public override void _Ready()
    {
        if (_option.TrialWeapon == null || Player.InventoryComponent is not { } inventory) return;
        var bar = new InventoryContainer { SlotCount = inventory.GetUnlockedWeaponSlots() };
        AddChild(bar);
        inventory.SetQuickBar(bar);
        Player.ConnectQuickBarSignals();
        // 默认空手，保留家具拾取和徒手近战。
        if (bar.SlotCount > 1 && bar.TryAddItemToSlot(_option.TrialWeapon, 1, 1) == 1) TrialWeaponSlot = 1;
        else GD.PushError("试玩投掷武器未能装入第二格。");
    }

    public bool EquipCracking() => EquipSupport<P2IntrusionSkillHandler>();

    internal bool EquipSupport<T>() where T : P2SupportSkillHandler
    {
        if (Companion.Tasks?.Skills is not { } skills) return false;
        var skill = skills.SupportSkills.FirstOrDefault(s => s.Handler is T);
        if (skill == null) return false;
        skills.AllowLoadoutChanges = true;
        return skills.EquipSlot(0, skill.SkillId);
    }
}
