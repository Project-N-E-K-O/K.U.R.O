using System;
using System.Collections.Generic;
using Godot;

namespace Kuros.UI;

/// <summary>把地图绘制到整数点阵。每一条共享墙只占一行或一列墙宽。</summary>
internal sealed class MinimapPixelGrid : IDisposable
{
    private readonly Dictionary<Texture2D, Image> _icons = new();
    private int _pitch;
    private int _wall;
    private int _iconSpace;
    private ImageTexture? _texture;
    private Image _image = null!;

    internal Image? Pixels => _image;

    internal void Begin(Vector2I size, int pitch, int wall, int padding, Color background)
    {
        int space = Mathf.Max(1, pitch - wall - 2 * padding);
        if (space != _iconSpace) ClearIcons();
        _pitch = pitch;
        _wall = wall;
        _iconSpace = space;
        if (_image == null || _image.GetSize() != size)
        {
            _image?.Dispose();
            _image = Image.CreateEmpty(size.X, size.Y, false, Image.Format.Rgba8);
            _texture?.Dispose();
            _texture = null;
        }
        _image.Fill(background);
    }

    internal ImageTexture Upload()
    {
        if (_texture == null) _texture = ImageTexture.CreateFromImage(_image);
        else _texture.Update(_image);
        return _texture;
    }

    internal void Room(Rect2I bounds, Color floor, Color fill, Texture2D? icon, Color ink, float opacity)
    {
        var outer = new Rect2I(bounds.Position * _pitch, bounds.Size * _pitch + Vector2I.One * _wall);
        // 墙最后画。门洞保留下方底色，与两侧房间衔接。
        _image.FillRect(outer, floor);
        var inside = outer.Grow(-_wall);
        _image.FillRect(inside, fill);
        if (icon == null) return;
        if (!_icons.TryGetValue(icon, out var mask))
        {
            // AtlasTexture.GetImage 返回裁切后的区域。仅在更换素材或点距时读取和缩放。
            mask = icon.GetImage();
            if (mask == null) return;
            if (mask.IsEmpty() || (mask.IsCompressed() && mask.Decompress() != Error.Ok))
            {
                mask.Dispose();
                return;
            }
            var extent = Mathf.Max(mask.GetWidth(), mask.GetHeight());
            if (extent > _iconSpace)
            {
                var scaled = ((Vector2)mask.GetSize() * ((float)_iconSpace / extent)).Round();
                mask.Resize(Mathf.Max(1, (int)scaled.X), Mathf.Max(1, (int)scaled.Y), Image.Interpolation.Nearest);
            }
            _icons.Add(icon, mask);
        }

        var size = mask.GetSize();
        var topLeft = inside.Position + (inside.Size - size) / 2;
        for (int y = 0; y < size.Y; ++y)
        for (int x = 0; x < size.X; ++x)
        {
            var pixel = mask.GetPixel(x, y) * ink;
            if (pixel.A <= 0) continue;
            _image.SetPixel(topLeft.X + x, topLeft.Y + y, fill.Lerp(pixel with { A = 1 }, pixel.A * opacity));
        }
    }

    internal void Wall(Vector2 start, Vector2 end, Color color, float opacity)
    {
        if (opacity <= 0 || start.IsEqualApprox(end)) return;
        bool vertical = Mathf.IsEqualApprox(start.X, end.X);
        float axis = vertical ? start.X : start.Y;
        float a = vertical ? start.Y : start.X;
        float b = vertical ? end.Y : end.X;
        if (b < a) (a, b) = (b, a);

        // 整格端点包含交叉处的整块墙。门洞两端向外取整，即使缺口小于一个点也不合拢。
        int first = Mathf.FloorToInt(a + Mathf.Epsilon);
        int last = Mathf.CeilToInt(b - Mathf.Epsilon);
        int from = Mathf.IsEqualApprox(a, first) ? first * _pitch :
            Mathf.Clamp(Mathf.CeilToInt(a * _pitch + _wall * .5f), first * _pitch + _wall + 1, (first + 1) * _pitch);
        int to = Mathf.IsEqualApprox(b, last) ? last * _pitch + _wall :
            Mathf.Clamp(Mathf.FloorToInt(b * _pitch + _wall * .5f), (last - 1) * _pitch + _wall, last * _pitch - 1);
        if (to <= from) return;
        int cross = Mathf.RoundToInt(axis * _pitch);
        var rect = vertical ? new Rect2I(cross, from, _wall, to - from) : new Rect2I(from, cross, to - from, _wall);
        if (opacity >= 1)
        {
            _image.FillRect(rect, color);
            return;
        }
        for (int y = rect.Position.Y; y < rect.End.Y; ++y)
        for (int x = rect.Position.X; x < rect.End.X; ++x)
            _image.SetPixel(x, y, _image.GetPixel(x, y).Lerp(color, opacity));
    }

    internal void ClearIcons()
    {
        foreach (var mask in _icons.Values) mask.Dispose();
        _icons.Clear();
    }

    public void Dispose()
    {
        ClearIcons();
        _texture?.Dispose();
        _texture = null;
        _image?.Dispose();
        _image = null!;
    }
}
