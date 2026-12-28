using Godot;
using Kuros.Systems;
using System.Linq;

namespace Kuros.UI;

public partial class BlackCardApp
{
    private Color Accent => Appearance switch
    {
        Look.Orbit => new("baaaff"),
        Look.Spectrum => new("8bd6ff"),
        _ => new("61efd0")
    };

    private static readonly Color WhiteInk = new("f2f7fc");
    private static readonly Color CoolGray = new("a5b3c4");
    private static readonly Color Ink = new("0a1017");
    private static readonly Color Rule = new("2a3440");
    private bool Listing => _loadout || Appearance == Look.Orbit;
    private const int ListTop = 175, RowHeight = 120, FooterHeight = 124;
    private Vector2 WindowSize => _cards.Count == 0 ? new(672, 494)
        : _loadout ? new(1060, ListTop + RowHeight * _cards.Count + FooterHeight)
        : Appearance switch
        {
            Look.Orbit => new(1136, 696),
            Look.Spectrum => new(1120, 656),
            _ => new(1168, 740)
        };

    private Rect2 ConfirmBounds
    {
        get
        {
            var size = WindowSize;
            float x = !_loadout && _cards.Count > 0 && Appearance == Look.Orbit ? 810 : size.X / 2;
            return new Rect2(x - 122, size.Y - 98, 244, 68);
        }
    }

    private Rect2 ChoiceBounds(int i)
    {
        if (_loadout) return new Rect2(58, ListTop + i * RowHeight, 944, RowHeight);
        return Appearance switch
        {
            Look.Orbit => new(538, 116 + 215 * i, 540, 215),
            Look.Spectrum => new(52 + 508 * i, 164, 508, 374),
            _ => new(54 + 700 * i, 124, 360, 487)
        };
    }

    private void Surface(Rect2 area, Color fill, int radius, bool tab = false)
    {
        using var box = new StyleBoxFlat { BgColor = fill };
        box.CornerRadiusTopLeft = box.CornerRadiusTopRight = radius;
        if (!tab) box.CornerRadiusBottomLeft = box.CornerRadiusBottomRight = radius;
        _window.DrawStyleBox(box, area);
    }

    private void TextAt(Vector2 center, string text, int size, Color color, bool bold = false, bool left = false)
    {
        Font font = bold ? _heading : _body;
        var offset = new Vector2(left ? 0 : -font.GetStringSize(text, fontSize: size).X / 2,
            (font.GetAscent(size) - font.GetDescent(size)) / 2);
        _window.DrawString(font, (center + offset).Round(), text, fontSize: size, modulate: color);
    }

    private void Description(int i, Vector2 start, float width, int size, bool left)
    {
        start.X -= left ? 0 : width / 2;
        start.Y += (_body.GetAscent(size) - _body.GetDescent(size)) / 2;
        _window.DrawMultilineString(_body, start.Round(), _cards[i].Description,
            left ? HorizontalAlignment.Left : HorizontalAlignment.Center, width, size, 3, new Color("c0cbd8"));
    }

    private void Line(Vector2 p, Vector2 q, Color color, float width = 1) =>
        _window.DrawLine(p, q, color, width, true);
    private void Dot(Vector2 p, float r, Color color) => _window.DrawCircle(p, r, color, antialiased: true);
    private void Ring(Vector2 p, float r, Color color, float width = 1) =>
        _window.DrawArc(p, r, 0, Mathf.Tau, 128, color, width, true);

    private void Junction(Vector2 p, float s)
    {
        foreach (int dir in new[] { -1, 1 })
        {
            var node = p + new Vector2(-13, dir * 11) * s;
            _window.DrawPolyline(new[] { node, node + Vector2.Right * 7 * s, p + Vector2.Right * 4 * s, p + Vector2.Right * 11 * s },
                Accent, 2.4f * s, true);
            Dot(node, 4 * s, Accent);
        }
        Ring(p + Vector2.Right * 13 * s, 5 * s, Accent, 2.3f * s);
    }

    // 图形只表达协议的来源，具体能力由名称和效果区分。所有宿主都沿用同一套符号。
    private void Symbol(string? kind, Vector2 p, float scale, Color ink)
    {
        Vector2 At(float x, float y) => p + new Vector2(x, y) * scale;
        float pen = 3.4f * scale;
        switch (kind)
        {
            case BuildClassConstants.Throw:
                Dot(p, 5 * scale, ink);
                foreach (float radius in new[] { 14f, 24f, 34f })
                foreach (float angle in new[] { 0f, Mathf.Pi })
                    _window.DrawArc(p, radius * scale, angle - .84f, angle + .84f, 40, ink, pen, true);
                break;
            case BuildClassConstants.Replica:
                foreach (int offset in new[] { -10, 10 })
                    _window.DrawPolyline(new[] { At(offset, -30), At(offset + 21, 0), At(offset, 30),
                        At(offset - 21, 0), At(offset, -30) }, ink, pen, true);
                break;
            case BuildClassConstants.Machine:
                Ring(p, 22 * scale, ink, pen);
                Ring(p, 9 * scale, ink, pen);
                for (int i = 0; i < 8; i++)
                {
                    var r = Vector2.Right.Rotated(i * Mathf.Tau / 8) * scale;
                    Line(p + r * 22, p + r * 31, ink, 8 * scale);
                }
                break;
            default:
                Junction(p, scale);
                break;
        }
    }

    private string Host => _session?.Core?.DisplayName.Replace("协议核心", "核心") ?? "";
    private string? Source(int i) => _builds.FindEffectById(_cards[i].BlackSourceCardId)?.BuildClass;
    private BuildCoreDefinition? SourceCore(int i)
    {
        string? donor = Source(i);
        return _builds.CorePool.FirstOrDefault(c => c != null && c.BuildClass == donor);
    }

    private string Protocol(int i) => SourceCore(i)?.DisplayName.Replace("协议核心", "协议") ?? "";

    // 依次放置每项协议的来源，末项放宿主。保留核心场景的外壳与动态内芯。
    private Node2D?[] _coreIcons = System.Array.Empty<Node2D?>();
    private static readonly Vector2 RoutingHost = new(584, 337);
    private Vector2 RoutingSource(int i) => new(ChoiceBounds(i).GetCenter().X, 249);
    private static readonly Vector2 ListHost = new(90, 122);
    private Vector2 ListSource(int i) => ChoiceBounds(i).Position + new Vector2(54, RowHeight / 2);

    private void RefreshCoreIcons()
    {
        foreach (var old in _coreIcons)
        {
            if (old == null) continue;
            old.Hide();
            old.QueueFree();
        }
        _coreIcons = System.Array.Empty<Node2D?>();
        if (_cards.Count == 0 || (!_loadout && Appearance != Look.Routing)) return;

        Node2D? AddOrb(BuildCoreDefinition? core, Vector2 center, float scale)
        {
            var art = core?.OrbScene?.Instantiate();
            if (art is not Node2D orb)
            {
                art?.Free();
                return null;
            }
            orb.Position = center;
            orb.Scale *= scale;
            _window.AddChild(orb);
            return orb;
        }

        _coreIcons = new Node2D?[_cards.Count + 1];
        for (int i = 0; i < _cards.Count; i++)
            _coreIcons[i] = AddOrb(SourceCore(i), _loadout ? ListSource(i) : RoutingSource(i), _loadout ? .26f : .5f);
        _coreIcons[^1] = AddOrb(_session?.Core, _loadout ? ListHost : RoutingHost, _loadout ? .22f : .36f);
    }

    private Color Tone(int i) => Chosen(i) ? Accent : _choices[i].HasFocus() || _choices[i].IsHovered() ? WhiteInk : CoolGray;
    internal Vector2 SelectionMark(int i)
    {
        var bounds = ChoiceBounds(i);
        return Listing ? new(bounds.End.X - (_loadout ? 34 : 43), bounds.GetCenter().Y)
            : new(bounds.GetCenter().X, bounds.End.Y - 24);
    }

    private void Mark(int i)
    {
        var p = SelectionMark(i);
        Color tone = Tone(i);
        if (!Chosen(i)) { Ring(p, 11, tone, 2); return; }
        Dot(p, 13, tone);
        _window.DrawPolyline(new[] { p + new Vector2(-6, 0), p + new Vector2(-2, 4), p + new Vector2(7, -5) },
            Ink, 2.7f, true);
    }

    private static Color ButtonTint(Button button, Color color)
    {
        if (button.Disabled) return color;
        if (button.IsPressed()) return color.Darkened(.22f);
        return button.IsHovered() || button.HasFocus() ? color.Lightened(.28f) : color;
    }

    private void PaintTab(Button tab, Texture2D icon, bool active)
    {
        if (!tab.Visible) return;
        var area = tab.GetRect();
        // 设置页签只有墨线。当前页的底色向下接到纸面，盖住标题栏下沿。
        var fill = new Rect2(area.Position + new Vector2(4, 2), area.Size - new Vector2(6, active ? 0 : 5));
        Surface(fill, active ? Ink : ButtonTint(tab, new Color("213d50")), 10, tab: true);
        _window.DrawTextureRect(TabOutline, area, false);
        var center = area.GetCenter();
        var tone = ButtonTint(tab, active ? Accent : new Color("b4c6d3"));
        _window.DrawTextureRect(icon, new Rect2(center.X - 45, center.Y - 16, 32, 32), false, tone);
        TextAt(center + new Vector2(20, 0), tab.AccessibilityName, 22, tone, true);
    }

    private void Paint()
    {
        var size = WindowSize;
        float half = size.X / 2;
        _window.DrawTextureRect(AppIcon, new Rect2(20, 12, 51, 45), false);
        TextAt(new(81, 34), "协议移植", 25, WhiteInk, true, true);
        PaintTab(_claimPage, ClaimIcon, !_loadout);
        PaintTab(_loadoutPage, LoadoutIcon, _loadout);
        foreach (var button in new[] { _minimize, _close })
            if (button.IsHovered() || button.HasFocus()) Surface(button.GetRect().Grow(2), WhiteInk, 15);
        _window.DrawTextureRect(MinimizeIcon, _minimize.GetRect(), false, ButtonTint(_minimize, new Color("adfaff")));
        _window.DrawTextureRect(CloseIcon, _close.GetRect(), false, ButtonTint(_close, Colors.White));

        if (_cards.Count == 0)
        {
            bool cash = _session is { IsCompensation: true, Claimed: false };
            var center = new Vector2(half, size.Y / 2);
            _window.DrawTextureRect(AppIcon, new Rect2(center - new Vector2(60, 98), new Vector2(120, 106)), false);
            string notice = cash ? $"{_session!.CompensationAmount} 金币" : _loadout ? "暂无协议"
                : _session is { IsCompensation: true } ? "已领取" : "本层已提取";
            TextAt(center + new Vector2(0, 49), _issue.Length > 0 ? _issue : notice, 26, cash ? Accent : CoolGray, true);
        }
        else if (Listing) PaintList();
        else if (Appearance == Look.Spectrum) PaintSpectrum();
        else PaintRouting();

        if (_cards.Count > 0 && _issue.Length > 0)
            TextAt(_loadout ? new(half, ListHost.Y) : new(ConfirmBounds.GetCenter().X, size.Y - 151),
                _issue, 18, new Color("ffbe8e"));
        if (!_confirm.Visible) return;
        var key = _confirm.Disabled ? new Color("2b3a4b") : ButtonTint(_confirm, Accent);
        _window.DrawTextureRect(ConfirmTexture, ConfirmBounds, false, key * new Color(1.016f, 1.05f, 1.128f));
        TextAt(ConfirmBounds.GetCenter(), ConfirmLabel, 24, _confirm.Disabled ? CoolGray : Ink, true);
    }

    private void PaintRouting()
    {
        var host = RoutingHost;
        // 两个方向互斥。选中后只有该来源与当前核心之间的路径通电。
        for (int x = 104; x <= 1064; x += 24)
        for (int y = 118; y <= 382; y += 24)
            Dot(new(x, y), 1, new Color(CoolGray, .14f));

        for (int i = 0; i < 2; i++)
        {
            int sign = i == 0 ? 1 : -1;
            var node = RoutingSource(i);
            Color tone = Tone(i);
            bool active = Chosen(i);
            Color route = active ? tone : new("465467");
            var step = Vector2.Right * sign;
            var path = new[] { node + step * 95, node + step * 159, host - step * 103, host - step * 73 };
            if (active) _window.DrawPolyline(path, new Color(tone, .13f), 10, true);
            _window.DrawPolyline(path, route, active ? 3 : 2, true);
            var arrow = path[2] + step * 18;
            _window.DrawPolyline(new[] { arrow - step * 7 + Vector2.Up * 6, arrow, arrow - step * 7 + Vector2.Down * 6 },
                route, 2.5f, true);
            foreach (var join in new[] { path[0], path[1], path[2] }) Dot(join, 3.5f, route);
            Dot(node, 92, Ink);
            if (active)
            {
                Ring(node, 90, new Color(tone, .09f), 16);
                Dot(node, 85, new Color(tone, .08f));
            }
            Ring(node, 88, new Color(tone, active ? 1 : .55f), active ? 3 : 1.5f);
            for (int j = 0; j < 60; j++)
            {
                var d = Vector2.Right.Rotated(j * Mathf.Tau / 60);
                Line(node + d * 96, node + d * (j % 5 == 0 ? 104 : 99), new Color(tone, .48f));
            }
            if (_coreIcons[i] == null) Symbol(Source(i), node, 1.38f, tone);
            TextAt(node + new Vector2(0, 141), Protocol(i), 21, tone, true);
            TextAt(node + new Vector2(0, 194), _cards[i].DisplayName, 35, active ? WhiteInk : new("d3dce8"), true);
            Description(i, node + new Vector2(0, 253), 352, 22, false);
            Mark(i);
        }
        Dot(host, 72, Ink);
        Ring(host, 71, new Color(Accent, .37f));
        Ring(host, 59, new Color(Accent, .66f), 2);
        if (_coreIcons[^1] == null) Symbol(_session?.Core?.BuildClass, host, 1, WhiteInk);
        TextAt(host + new Vector2(0, 103), Host, 23, WhiteInk, true);
    }

    private void PaintList()
    {
        // 配置页固定显示全部已提取的协议，不随提取页的视觉样式改变操作方式。
        if (_loadout)
        {
            if (_coreIcons[^1] == null) Symbol(_session?.Core?.BuildClass, ListHost, .55f, Accent);
            TextAt(ListHost + new Vector2(45, 0), Host, 25, WhiteInk, true, true);
            for (int slot = 0; slot < Managers.BuildSelectionManager.BlackSlotCount; slot++)
                Surface(new Rect2(922 + slot * 42, 119, 33, 6), slot < _draft.Count ? Accent : Rule, 3);
        }
        else PaintOrbit();

        for (int i = 0; i < _cards.Count; i++)
        {
            var bounds = ChoiceBounds(i);
            var p = bounds.Position;
            Color tone = Tone(i);
            Line(p, new(bounds.End.X, p.Y), Rule);
            if (!_loadout && i == _cards.Count - 1) Line(new(p.X, bounds.End.Y), bounds.End, Rule);
            if (Chosen(i)) Line(p + new Vector2(0, 18), new(p.X, bounds.End.Y - 18), tone, 3);
            if (_loadout)
            {
                if (_coreIcons[i] == null) Symbol(Source(i), ListSource(i), .6f, tone);
                TextAt(p + new Vector2(110, 36), Protocol(i), 18, tone, left: true);
                TextAt(p + new Vector2(110, 78), _cards[i].DisplayName, 27, WhiteInk, true, true);
                Description(i, p + new Vector2(358, 45), 485, 21, true);
            }
            else
            {
                Symbol(Source(i), p + new Vector2(54, 45), .45f, tone);
                TextAt(p + new Vector2(88, 45), Protocol(i), 20, tone, true, true);
                TextAt(p + new Vector2(36, 95), _cards[i].DisplayName, 35, WhiteInk, true, true);
                Description(i, p + new Vector2(36, 149), 406, 22, true);
            }
            Mark(i);
        }
    }

    private void PaintOrbit()
    {
        var center = new Vector2(269, 330);
        Ring(center, 199, new Color(Accent, .22f));
        Ring(center, 85, new Color(Accent, .24f));
        for (int tick = 0; tick < 96; tick++)
        {
            var dir = Vector2.Right.Rotated(tick * Mathf.Tau / 96);
            Line(center + dir * 205, center + dir * (tick % 8 == 0 ? 215 : 208), new Color(Accent, .52f));
        }
        int lobes = _selected < 0 ? 0 : Source(_selected) == BuildClassConstants.Replica ? 2 : 3;
        var points = new Vector2[241];
        for (int trace = 0; trace < 15; trace++)
        {
            for (int i = 0; i < points.Length; i++)
            {
                float angle = i * Mathf.Tau / (points.Length - 1);
                float radius = 135 + 1.3f * trace + 36 * Mathf.Sin(angle * lobes + trace * .138f);
                points[i] = center + Vector2.Right.Rotated(angle) * radius;
            }
            _window.DrawPolyline(points, new Color(Accent, .18f + .038f * trace), 1.25f, true);
        }
        Symbol(_session?.Core?.BuildClass, center, 1.39f, WhiteInk);
        TextAt(new(269, 590), Host, 26, WhiteInk, true);
    }

    private void PaintSpectrum()
    {
        var core = new Vector2(560, 129);
        Symbol(_session?.Core?.BuildClass, core - new Vector2(77, 0), .5f, Accent);
        TextAt(core + new Vector2(15, 0), Host, 23, WhiteInk, true);
        Line(new(560, 199), new(560, 492), Rule);
        for (int i = 0; i < 2; i++)
        {
            var c = new Vector2(ChoiceBounds(i).GetCenter().X, 279);
            Color tone = Tone(i);
            TextAt(c - new Vector2(0, 86), Protocol(i), 20, tone, true);
            for (int j = -4; j <= 4; j++)
            {
                var q = c + new Vector2(48 * j, 0);
                Line(q + Vector2.Up * 54, q + Vector2.Down * 54, new Color(tone, .09f));
            }
            for (int j = -2; j <= 2; j++)
            {
                var q = c + new Vector2(0, 24 * j);
                Line(q - Vector2.Right * 195, q + Vector2.Right * 195, new Color(tone, .09f));
            }
            bool echo = Source(i) == BuildClassConstants.Replica;
            for (int j = -48; j <= 48; j++)
            {
                var q = c + new Vector2(4 * j, 0);
                float t = j / 48f;
                float x = echo ? Mathf.Abs(t) - .31f : t;
                float r = 1.4f + 51 * Mathf.Exp(-x * x * (echo ? 17 : 7)) * Mathf.Abs(Mathf.Cos(x * (echo ? 10 : 16)));
                Line(q - Vector2.Down * r, q + Vector2.Down * r, tone, 1.7f);
            }
            TextAt(c + new Vector2(0, 105), _cards[i].DisplayName, 34, WhiteInk, true);
            Description(i, c + new Vector2(0, 164), 425, 22, false);
            Mark(i);
        }
    }
}
