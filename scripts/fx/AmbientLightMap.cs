using System;
using System.Collections.Generic;
using Godot;

namespace Kuros.Fx;

/// <summary>每间房缓存一张低分辨率光图。仅在灯位、遮缝显隐或墙面淡化等发生变化时重绘。</summary>
internal sealed class AmbientLightMap
{
    internal readonly record struct Spot(Transform2D Pose, float Radius, float Softness, float Brightness, Color Tint);

    private readonly List<Spot> _baked = new();
    private readonly List<Spot> _current = new();
    private ImageTexture? _texture;
    private Vector2I _size;
    private byte[] _pixels = Array.Empty<byte>();

    internal void Collect(AmbientLightEmitter2D lamp, Transform2D pose, float brightness)
    {
        pose.Y *= lamp.DepthRatio;
        if (brightness > 0 && pose.IsFinite() && !Mathf.IsZeroApprox(pose.Determinant()))
            _current.Add(new Spot(pose, lamp.Radius, Mathf.Clamp(lamp.Softness, 0, 1), brightness, lamp.Color));
    }

    internal void Update(DarkCoverMask mask, Vector2 extent, int texelSize)
    {
        var size = (Vector2I)(extent / Mathf.Clamp(texelSize, 4, 64)).Ceil().Clamp(Vector2.One, new Vector2(2048, 2048));
        if (size == _size && _baked.Count == _current.Count && System.Linq.Enumerable.SequenceEqual(_baked, _current))
        {
            _current.Clear();
            return;
        }

        _baked.Clear();
        _baked.AddRange(_current);
        _current.Clear();
        if (_baked.Count == 0)
        {
            mask.SetAmbientMap(null, extent);
            _texture = null;
            _size = size;
            return;
        }
        if (_size != size || _texture == null)
        {
            _pixels = new byte[size.X * size.Y * 4];
            _size = size;
            _texture = null;
        }
        else Array.Clear(_pixels);

        Vector2 unit = extent / (Vector2)size;
        foreach (var spot in _baked) Draw(spot, unit);
        using var image = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgba8, _pixels);
        if (_texture == null)
        {
            _texture = ImageTexture.CreateFromImage(image);
            mask.SetAmbientMap(_texture, extent);
        }
        else _texture.Update(image);
    }

    private void Draw(Spot spot, Vector2 unit)
    {
        // 在灯具本地空间计算椭圆，保留旋转、镜像和非等比缩放。只访问光斑包围盒。
        Vector2 r = Vector2.One * spot.Radius;
        Rect2 bounds = spot.Pose * new Rect2(-r, r * 2);
        var start = (Vector2I)(bounds.Position / unit).Floor().Max(Vector2.Zero);
        var end = (Vector2I)(bounds.End / unit).Ceil().Min((Vector2)_size);
        var inverse = spot.Pose.AffineInverse();
        var stride = inverse.X * (unit.X / spot.Radius);
        float inner = 1f - spot.Softness;
        float span = Mathf.Max(.0001f, 1f - inner * inner);
        for (int y = start.Y; y < end.Y; y++)
        {
            var p = (inverse * (new Vector2(start.X + .5f, y + .5f) * unit)) / spot.Radius;
            int i = (y * _size.X + start.X) * 4;
            for (int x = start.X; x < end.X; x++, i += 4, p += stride)
            {
                float falloff = 1f - p.LengthSquared();
                if (falloff <= 0) continue;
                float t = MathF.Min(1, falloff / span);
                float strength = MathF.Min(1, spot.Brightness * t * t);
                byte value = (byte)(strength * 255 + .5f);
                if (value <= _pixels[i + 3]) continue;
                float weight = Mathf.Clamp(spot.Tint.A, 0, 1) * value;
                _pixels[i] = (byte)(spot.Tint.R * weight);
                _pixels[i + 1] = (byte)(spot.Tint.G * weight);
                _pixels[i + 2] = (byte)(spot.Tint.B * weight);
                _pixels[i + 3] = value;
            }
        }
    }
}
