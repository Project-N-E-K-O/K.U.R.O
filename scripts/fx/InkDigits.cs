using Godot;

namespace Kuros.Fx;

/// <summary>舞台号牌和密码拨盘共用的圆头笔画。数字以原点为中心，含笔锋约高 116。</summary>
internal static class InkDigits
{
    // 按笔尖位置取样，同一坐标的接笔处保持闭合。种子由绘制者指定，重绘时笔画不跳动。
    internal static void Stroke(CanvasItem canvas, Vector2 from, Vector2 a, Vector2 b, Vector2 to,
        Color paint, float width, float ink, float seed)
    {
        var points = new Vector2[25];
        for (int i = 0; i < points.Length; i++)
        {
            var p = from.BezierInterpolate(a, b, to, i / 24f);
            if (ink > 0)
                p += ink * 96 * new Vector2(InkProjection.Drift(p.Y * .016f, seed),
                    InkProjection.Drift(p.X * .016f, seed + 2));
            points[i] = p;
        }
        canvas.DrawPolyline(points, paint, width, true);
        canvas.DrawCircle(points[0], width / 2, paint, true, -1, true);
        canvas.DrawCircle(points[^1], width / 2, paint, true, -1, true);
    }

    internal static void Draw(CanvasItem canvas, int number, Color paint, float ink = 0, float seed = 0)
    {
        void Curve(Vector2 start, Vector2 a, Vector2 b, Vector2 end) =>
            Stroke(canvas, start, a, b, end, paint, 22, ink, seed);
        void Line(Vector2 start, Vector2 end) =>
            Curve(start, start.Lerp(end, 1f / 3), start.Lerp(end, 2f / 3), end);

        switch (number)
        {
            case 0:
                Curve(new(3, -47), new(-43, -50), new(-48, 44), new(-3, 47));
                Curve(new(-3, 47), new(42, 50), new(46, -44), new(3, -47));
                break;
            case 1:
                Line(new(-24, -25), new(7, -47));
                Line(new(7, -47), new(4, 46));
                Line(new(-24, 47), new(29, 45));
                break;
            case 2:
                Curve(new(-32, -26), new(-10, -76), new(69, -36), new(10, 7));
                Line(new(10, 7), new(-33, 45));
                Line(new(-33, 45), new(34, 43));
                break;
            case 3:
                Curve(new(-30, -36), new(6, -65), new(69, -27), new(-4, -2));
                Curve(new(-4, -2), new(65, 7), new(24, 71), new(-33, 36));
                break;
            case 4:
                Line(new(-8, -47), new(-40, 14));
                Line(new(-40, 14), new(39, 10));
                Line(new(19, -37), new(16, 48));
                break;
            case 5:
                Line(new(30, -46), new(-25, -44));
                Line(new(-25, -44), new(-29, -4));
                Curve(new(-29, -4), new(45, -42), new(55, 71), new(-31, 41));
                break;
            case 6:
                Curve(new(20, -47), new(-25, -44), new(-52, 33), new(-9, 46));
                Curve(new(-9, 46), new(42, 62), new(50, -43), new(-30, 5));
                break;
            case 7:
                Line(new(-33, -45), new(34, -47));
                Curve(new(34, -47), new(14, -19), new(-3, 4), new(-14, 47));
                break;
            case 8:
                Curve(new(0, -2), new(-36, -4), new(-33, -48), new(1, -47));
                Curve(new(1, -47), new(38, -46), new(34, -6), new(0, -2));
                Curve(new(0, -2), new(-42, 2), new(-41, 48), new(-1, 47));
                Curve(new(-1, 47), new(41, 46), new(42, 3), new(0, -2));
                break;
            case 9:
                Curve(new(-20, 47), new(25, 44), new(52, -33), new(9, -46));
                Curve(new(9, -46), new(-42, -62), new(-50, 43), new(30, -5));
                break;
        }
    }
}
