using Godot;

namespace Kuros.Fx;

/// <summary>一个暗幕实例持有自己的材质与灯位缓冲。调用方提供亮区，不由暗幕决定灯的时序或触发条件。</summary>
internal sealed class DarkCoverMask
{
    public const int Capacity = 16; // 与 dark_mask.gdshader 的数组长度保持一致。
    private const string DefaultShader = "res://shaders/materials/dark_mask.gdshader";
    private readonly Vector2[] _positions = new Vector2[Capacity];
    private readonly float[] _radii = new float[Capacity];
    private readonly float[] _softness = new float[Capacity];
    private readonly Vector4[] _bases = new Vector4[Capacity];
    private readonly Color[] _tints = new Color[Capacity];
    private readonly Vector2[] _blockers = new Vector2[Capacity];
    private readonly Vector4[] _cones = new Vector4[Capacity];
    private float[]? _intensities;
    private bool _intensitiesChanged;
    // 短暂闪光单独计数，不占用常驻灯位。
    private readonly Vector4[] _flashes = new Vector4[Capacity];
    private readonly Vector4[] _flashBases = new Vector4[Capacity];
    private readonly Vector2[] _flashBlockers = new Vector2[Capacity];
    private readonly ShaderMaterial _material;
    private int _count;
    private int _flashCount;

    private DarkCoverMask(Shader shader) => _material = new ShaderMaterial { Shader = shader };

    public static DarkCoverMask? Attach(CanvasItem layer, Shader? shader = null)
    {
        shader ??= GD.Load<Shader>(DefaultShader);
        if (shader == null) return null;
        var mask = new DarkCoverMask(shader);
        layer.Material = mask._material;
        return mask;
    }

    /// <summary>静态光图从暗幕局部原点铺满 size。A 为亮度，RGB 为灯色乘以着色权重和亮度。传空解除绑定。</summary>
    public void SetAmbientMap(Texture2D? field, Vector2 size)
    {
        bool enabled = GodotObject.IsInstanceValid(field) && size.IsFinite() && size.X > 0 && size.Y > 0;
        _material.SetShaderParameter("ambient_map", enabled ? Variant.From(field!) : default);
        _material.SetShaderParameter("ambient_size", enabled ? size : Vector2.Zero);
    }

    internal static bool TryBasis(Transform2D basis, float depthRatio, out Vector4 axes)
    {
        axes = default;
        basis.Origin = Vector2.Zero;
        basis.Y *= Mathf.Clamp(depthRatio, .1f, 1f);
        if (Mathf.IsZeroApprox(basis.Determinant())) return false;
        // 将片元相对灯心的位移还原到单位圆方向。父级旋转、镜像和非等比缩放一起参与。
        var inverse = basis.AffineInverse();
        axes = new Vector4(inverse.X.X, inverse.Y.X, inverse.X.Y, inverse.Y.Y);
        return true;
    }

    /// <summary>中心在暗幕局部空间，半径及软边在灯的局部空间。没有指定变换时，沿用暗幕自身的单位。</summary>
    public void Add(Vector2 center, float radius, float depthRatio, float softness,
        Color tint = default, Transform2D? lightToMask = null, Vector2 blockers = default, Vector4 cone = default,
        float intensity = 1f)
    {
        if (_count >= Capacity || radius <= 0 || !center.IsFinite()
            || !TryBasis(lightToMask ?? Transform2D.Identity, depthRatio, out _bases[_count])) return;
        _positions[_count] = center;
        _radii[_count] = radius;
        _softness[_count] = Mathf.Max(0, softness);
        _tints[_count] = tint;
        _blockers[_count] = blockers;
        _cones[_count] = cone;
        // 只有使用过非默认强度的暗幕才需要这组参数。灯位复用时也要写回默认值。
        intensity = float.IsFinite(intensity) ? Mathf.Clamp(intensity, 0f, 1.5f) : 1f;
        if (_intensities == null && intensity != 1f)
        {
            _intensities = new float[Capacity];
            System.Array.Fill(_intensities, 1f);
            _material.SetShaderParameter("use_light_intensities", true);
        }
        if (_intensities != null && _intensities[_count] != intensity)
        {
            _intensities[_count] = intensity;
            _intensitiesChanged = true;
        }
        _count++;
    }

    public void AddFlash(Transform2D pose, float radius, float depthRatio, float strength, Vector2 blockers)
    {
        if (_flashCount >= Capacity || radius <= 0 || strength <= 0 || !pose.Origin.IsFinite()
            || !TryBasis(pose, depthRatio, out _flashBases[_flashCount])) return;
        _flashes[_flashCount] = new Vector4(pose.Origin.X, pose.Origin.Y, radius, Mathf.Clamp(strength, 0, 1));
        _flashBlockers[_flashCount++] = blockers;
    }

    public void Submit(Color darkColor, float opacity = 1, Color flashTint = default)
    {
        _material.SetShaderParameter("flash_count", _flashCount);
        if (_flashCount > 0)
        {
            _material.SetShaderParameter("flashes", _flashes);
            _material.SetShaderParameter("flash_bases", _flashBases);
            _material.SetShaderParameter("flash_blockers", _flashBlockers);
            _material.SetShaderParameter("flash_tint", flashTint);
            _flashCount = 0;
        }
        _material.SetShaderParameter("light_count", _count);
        _material.SetShaderParameter("light_positions", _positions);
        _material.SetShaderParameter("light_radii", _radii);
        _material.SetShaderParameter("light_softness", _softness);
        _material.SetShaderParameter("light_bases", _bases);
        _material.SetShaderParameter("light_tints", _tints);
        _material.SetShaderParameter("light_blockers", _blockers);
        _material.SetShaderParameter("light_cones", _cones);
        if (_intensitiesChanged)
        {
            _material.SetShaderParameter("light_intensities", _intensities!);
            _intensitiesChanged = false;
        }
        _material.SetShaderParameter("dark_color", darkColor);
        _material.SetShaderParameter("cover_opacity", Mathf.Clamp(opacity, 0, 1));
        _count = 0;
    }
}
