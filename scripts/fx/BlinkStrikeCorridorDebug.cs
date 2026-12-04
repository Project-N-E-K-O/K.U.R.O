using Godot;

namespace Kuros.Fx
{
    /// <summary>
    /// 闪现突进攻击的调试绘制：按世界坐标画出起点→落点的判定走廊（实际 CorridorHalfWidth 半宽）。
    /// 挂在世界层并 TopLevel，绘制坐标即世界坐标；由攻击脚本按需创建/销毁。
    /// </summary>
    public partial class BlinkStrikeCorridorDebug : Node2D
    {
        public Vector2 StartPoint { get; set; }
        public Vector2 EndPoint { get; set; }
        public float HalfWidth { get; set; } = 250f;
        public Vector2 SnapshotPoint { get; set; }
        public bool HasSnapshot { get; set; }
        public Color LineColor { get; set; } = new(1f, 0.55f, 0.1f, 0.95f);

        public override void _Ready()
        {
            TopLevel = true;
            ZAsRelative = false;
            ZIndex = 100;
            GlobalPosition = Vector2.Zero;
            QueueRedraw();
        }

        public override void _Draw()
        {
            Vector2 dir = EndPoint - StartPoint;
            if (dir.LengthSquared() < 0.0001f) dir = Vector2.Right;
            dir = dir.Normalized();
            var normal = new Vector2(-dir.Y, dir.X) * HalfWidth;

            Vector2 a = StartPoint + normal;
            Vector2 b = EndPoint + normal;
            Vector2 c = EndPoint - normal;
            Vector2 d = StartPoint - normal;

            Color fill = new(LineColor.R, LineColor.G, LineColor.B, 0.15f);
            DrawColoredPolygon(new[] { a, b, c, d }, fill);
            DrawPolyline(new[] { a, b, c, d, a }, LineColor, 3f, true);
            DrawLine(StartPoint, EndPoint, new Color(LineColor.R, LineColor.G, LineColor.B, 0.85f), 2f, true);
            DrawCircle(StartPoint, 10f, LineColor, false, 2f, true);
            DrawCircle(EndPoint, 10f, LineColor, false, 2f, true);

            if (HasSnapshot)
            {
                Color snapColor = new(0.2f, 0.9f, 1f, 0.95f);
                DrawCircle(SnapshotPoint, 16f, snapColor, false, 2f, true);
                DrawLine(SnapshotPoint + new Vector2(-24, 0), SnapshotPoint + new Vector2(24, 0), snapColor, 2f, true);
                DrawLine(SnapshotPoint + new Vector2(0, -24), SnapshotPoint + new Vector2(0, 24), snapColor, 2f, true);
            }
        }
    }
}
