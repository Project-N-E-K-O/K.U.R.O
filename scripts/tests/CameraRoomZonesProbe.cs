using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Godot;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems.Stage;

public partial class CameraRoomZonesProbe : Node
{
    private int _checks;
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        GD.Print("[CameraRoomZones] PASS " + message); _checks++;
    }
    private static string Text(string path) => FileAccess.GetFileAsString(path);
    private static string Block(string text, string header)
        => Regex.Match(text, Regex.Escape(header) + @"\r?\n(.*?)(?=\r?\n\[|\z)", RegexOptions.Singleline).Groups[1].Value;
    private static Vector2 Vector(string body, string key, Vector2 fallback)
    {
        var m = Regex.Match(body, @"(?m)^" + key + @" = Vector2\(([^,]+), ([^)]+)\)");
        return m.Success ? new(float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
            float.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)) : fallback;
    }
    private static CameraZoneArea Area(string text, string name)
    {
        string body = Block(text, $"[node name=\"{name}\" type=\"Area2D\" parent=\".\"]");
        string shape = Block(text, $"[node name=\"CollisionShape2D\" type=\"CollisionShape2D\" parent=\"{name}\"]");
        string id = Regex.Match(shape, "shape = SubResource\\(\"([^\"]+)\"\\)").Groups[1].Value;
        string rect = Block(text, $"[sub_resource type=\"RectangleShape2D\" id=\"{id}\"]");
        if (body.Length == 0 || rect.Length == 0) throw new Exception("Missing authored camera geometry " + name);
        var area = new CameraZoneArea { Name = name, Position = Vector(body,"position",Vector2.Zero) };
        foreach (string prop in new[] { "CameraLimitTop", "CameraLimitBottom", "UseLocalVerticalLimits", "ZoomLevel" })
        {
            string value = Regex.Match(body, @"(?m)^" + prop + @" = ([^\r\n]+)").Groups[1].Value;
            if (value.Length == 0) continue;
            if (prop == "UseLocalVerticalLimits") area.UseLocalVerticalLimits = value == "true";
            else if (prop == "ZoomLevel") area.ZoomLevel = float.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            else if (prop == "CameraLimitTop") area.CameraLimitTop = int.Parse(value);
            else area.CameraLimitBottom = int.Parse(value);
        }
        area.AddChild(new CollisionShape2D { Name = "CollisionShape2D", Position = Vector(shape,"position",Vector2.Zero),
            Shape = new RectangleShape2D { Size = Vector(rect,"size",Vector2.Zero) } });
        return area;
    }
    private static void Own(Node root, Node node)
    {
        foreach (Node child in node.GetChildren()) { child.Owner = root; Own(root,child); }
    }
    private static Vector2 Center(CameraZoneArea zone) => zone.GetNode<CollisionShape2D>("CollisionShape2D").GlobalPosition;

    public override void _Ready()
    {
        try { Run(); GD.Print($"[CameraRoomZones] COMPLETE {_checks} checks"); GetTree().Quit(); }
        catch (Exception e) { GD.PushError("[CameraRoomZones] FAIL " + e); GetTree().Quit(1); }
    }
    private void Run()
    {
        var world = new Node2D { Name = "World" }; AddChild(world);
        var player = new CharacterBody2D(); world.AddChild(player);
        var camera = new Camera2D(); world.AddChild(camera);
        var manager = new CameraZoneManager { Player = player, TargetCamera = camera }; AddChild(manager);
        manager.SetProcess(false);
        string authored = Text("res://authored/B_begin_01.tscn");
        var fixture = new Node2D();
        fixture.AddChild(Area(authored,"CameraZone")); fixture.AddChild(Area(authored,"CameraZone2"));
        // 子场景包装后的区域仍由同一登记逻辑发现；读取真实电梯的区域参数。
        var elevator = new Node2D { Name = "LoadingElevator", Position = new Vector2(12000,340) };
        elevator.AddChild(Area(Text("res://authored/Loading_elevator.tscn"),"CameraZone")); fixture.AddChild(elevator);
        Own(fixture,fixture);
        var packed = new PackedScene(); Check(packed.Pack(fixture) == Error.Ok,"pack authored camera geometry without gameplay nodes"); fixture.Free();
        var grid = new GridFloorGenerator(new GridFloorConfig(), 123, new GridFloorGenerator.RoomSources(Array.Empty<GridFloorGenerator.RoomSource>()));
        var container = new Node2D(); world.AddChild(container);
        void Field(string name, object value) => typeof(GridFloorGenerator).GetField(name,Private)!.SetValue(grid,value);
        Field("_world",world); Field("_roomContainer",container); Field("_cameraZones",manager); Field("_cellSize",new Vector2(5750,3250));
        Vector2 anchor = Vector(Block(authored,"[node name=\"GridConnection\" type=\"Marker2D\" parent=\".\"]"),"position",Vector2.Zero);
        object geometry = Activator.CreateInstance(typeof(GridFloorGenerator).GetNestedType("FixedRoomGeometry",BindingFlags.NonPublic)!, anchor,Vector2.Zero,0f)!;
        var mount = typeof(GridFloorGenerator).GetMethod("MountFixedRoom",Private)!;
        var room = (Node2D)mount.Invoke(grid,new object[] { packed,new Vector2I(0,1),geometry,"CBegin",true })!;
        var first = room.GetNode<CameraZoneArea>("CameraZone"); var second = room.GetNode<CameraZoneArea>("CameraZone2");
        var lift = room.GetNode<CameraZoneArea>("LoadingElevator/CameraZone");
        var groups = (Dictionary<Vector2I,IReadOnlyList<CameraZoneArea>>)typeof(GridFloorGenerator).GetField("_roomCameraAreas",Private)!.GetValue(grid)!;
        var areas = groups[new Vector2I(0,1)];
        Check(areas.Count == 3,"fixed room registers both authored areas and a nested elevator");
        Check(areas.All(a=>a.UseLocalVerticalLimits && a.IsRoomManaged && !a.Monitoring),"all fixed-room cameras use local limits and one selector");
        Check(areas.Select(a=>a.ZoneName).Distinct().Count()==3,"all area names are unique within the instance");
        player.GlobalPosition = Center(second); manager.ActivateRoomCameraAreas(areas);
        Check(manager.CurrentZoneName==second.ZoneName,"entering begin from its right side selects CameraZone2 immediately");
        Check(camera.LimitTop==(int)(second.GlobalPosition.Y+second.CameraLimitTop) && camera.LimitBottom==(int)(second.GlobalPosition.Y+second.CameraLimitBottom),"second area adds actual room Y offset to both limits");
        Check(camera.LimitLeft==(int)second.ComputeWorldBounds().Position.X,"camera bounds use the selected area geometry");
        player.GlobalPosition=Center(first); manager._Process(0);
        Check(manager.CurrentZoneName==first.ZoneName,"walking inside one room switches to its left area");
        var adjacentCell = new Vector2I(1, 1);
        var seam = room.ToGlobal(anchor);
        var other = new CameraZoneArea { ZoneName="Adjacent", Position=seam + (Center(second)-Center(first)) / 2, UseLocalVerticalLimits=true };
        other.AddChild(new CollisionShape2D { Name="CollisionShape2D", Shape=new RectangleShape2D { Size=second.ComputeWorldBounds().Size } }); world.AddChild(other);
        groups.Add(adjacentCell, new[] { other });
        // 仅记录网格切换，不加载小地图字体和绘制资源。
        var map = new Kuros.UI.StageTestMinimap();
        Field("_minimap",map); Field("_player",player);
        var cells = (HashSet<Vector2I>)typeof(GridFloorGenerator).GetField("_rooms",Private)!.GetValue(grid)!;
        cells.Add(new Vector2I(0, 1)); cells.Add(adjacentCell);
        player.GlobalPosition=Center(other); manager.ActivateRoomCameraAreas(new[]{other});
        Check(manager.CurrentZoneName==other.ZoneName,"adjacent room activates its own default area");
        player.GlobalPosition=Center(second); manager.ActivateRoomCameraAreas(areas);
        Check(manager.CurrentZoneName==second.ZoneName,"return from adjacent room selects the right area again");
        // 按真实跨格顺序逐帧经过碰撞矩形与房间边界之间的空隙，不能只瞬移到矩形中心。
        void Step(Vector2 point)
        {
            player.GlobalPosition = point;
            grid.UpdatePlayerRoom();
            manager._Process(0);
        }
        var rightBounds = second.ComputeWorldBounds();
        float gap = seam.X - rightBounds.End.X;
        Check(gap > 0 && !second.ContainsWorldPoint(seam - Vector2.Right * gap / 2), "authored doorway has an uncovered strip");
        Step(Center(second));
        Step(seam - Vector2.Right * gap / 2);
        Check(manager.CurrentZoneName==second.ZoneName && camera.LimitLeft==(int)rightBounds.Position.X,
            "outbound uncovered strip keeps the right camera until crossing the grid edge");
        Step(seam);
        Check(manager.CurrentZoneName==other.ZoneName,"grid edge activates adjacent room even before its camera shape");
        Step(Center(other));
        Step(seam - Vector2.Right);
        Check(manager.CurrentZoneName==second.ZoneName && camera.LimitRight==(int)rightBounds.End.X,
            "inbound first frame in the gap immediately uses the right camera");
        Step(Center(second));
        Check(manager.CurrentZoneName==second.ZoneName,"entering covered area after doorway does not switch again");
        var secondShape = second.GetNode<CollisionShape2D>("CollisionShape2D"); Vector2 saved=secondShape.Position;
        var innerSeam = (first.ComputeWorldBounds().End.X + rightBounds.Position.X) / 2;
        player.GlobalPosition = new Vector2(innerSeam - 1, Center(first).Y); manager._Process(0);
        Check(manager.CurrentZoneName==first.ZoneName,"left side of internal gap selects the nearer edge");
        player.GlobalPosition += 2 * Vector2.Right; manager._Process(0);
        Check(manager.CurrentZoneName==second.ZoneName,"right side of internal gap selects the nearer edge");
        secondShape.Disabled = true; manager._Process(0);
        Check(manager.CurrentZoneName==first.ZoneName,"disabled camera rectangles do not win nearest selection");
        secondShape.Disabled = false; manager._Process(0);
        Check(manager.CurrentZoneName==second.ZoneName,"re-enabled zone is eligible again");
        secondShape.GlobalPosition=Center(first); player.GlobalPosition=Center(first); manager._Process(0);
        Check(manager.CurrentZoneName==second.ZoneName,"overlap retains the selected area without flicker");
        secondShape.Position=saved; player.GlobalPosition=room.GlobalPosition+new Vector2(0,10000); manager._Process(0);
        Check(manager.CurrentZoneName==first.ZoneName,"equidistant uncovered point resolves in authored order");
        player.GlobalPosition=Center(lift); manager._Process(0);
        Check(manager.CurrentZoneName==lift.ZoneName && camera.Zoom.IsEqualApprox(Vector2.One*lift.ZoomLevel),"nested elevator retains its own camera and zoom outside the grid");
        Check(camera.LimitTop==(int)(lift.GlobalPosition.Y+lift.CameraLimitTop),"elevator limits include its parent transforms");
        manager.CreateAndSwitchTemporaryCameraZone(new Rect2(10,20,100,200),"Battle",.6f);
        player.GlobalPosition=Center(second); manager._Process(0);
        Check(manager.CurrentZoneName=="Battle" && camera.LimitTop==20,"battle camera takes priority while room selection updates");
        manager.EnterZone("StandaloneContentCamera",new Rect2(-100,-100,100,100));
        Check(manager.CurrentZoneName=="Battle","standalone content area events cannot override a managed battle camera");
        manager.ExitZone("StandaloneContentCamera");
        manager.RemoveTemporaryCameraZone("Battle");
        Check(manager.CurrentZoneName==second.ZoneName,"battle completion restores currently occupied area");
        manager.LockZone(); camera.LimitTop=123;
        player.GlobalPosition=Center(first); manager._Process(0);
        Check(camera.LimitTop==123,"cutscene camera is not overwritten while locked");
        manager.UnlockZone();
        Check(manager.CurrentZoneName==first.ZoneName && camera.LimitTop==(int)first.ComputeWorldBounds().Position.Y,"cutscene unlock restores current room area");
        // 同一房间重复实例应得到不同的区域名称，不共享登记。
        var copy = (Node2D)mount.Invoke(grid,new object[]{packed,new Vector2I(2,1),geometry,"OtherBegin",true})!;
        Check(!groups[new Vector2I(2,1)].Select(a=>a.ZoneName).Intersect(areas.Select(a=>a.ZoneName)).Any(),"repeated room instances have independent names");
        Check(first.GetNode<CollisionShape2D>("CollisionShape2D").Position==Vector(Block(authored,"[node name=\"CollisionShape2D\" type=\"CollisionShape2D\" parent=\"CameraZone\"]"),"position",Vector2.Zero),"mount preserves authored camera shape position");
        second.Scale=new Vector2(2,1); var bounds=second.ComputeWorldBounds();
        Check(Mathf.IsEqualApprox(bounds.Size.X,((RectangleShape2D)secondShape.Shape).Size.X*2),"world bounds respect actual ancestor scale");
        Check(second.ContainsWorldPoint(secondShape.GlobalPosition) && !second.ContainsWorldPoint(secondShape.ToGlobal(new Vector2(10000,0))),"coverage tests actual transformed shape instead of camera limits");
        manager.ClearRoomCameraAreas();
        manager.EnterZone("Legacy",new Rect2(0,-50,100,200)); manager._Process(0);
        Check(manager.CurrentZoneName=="Legacy","clearing managed room restores ordinary area-entry behavior");
        manager.ExitZone("Legacy");
        Check(manager.CurrentZoneName=="Stage_Global","legacy area exit retains global fallback");
        map.Free(); room.Free(); copy.Free(); other.Free();
    }
}
