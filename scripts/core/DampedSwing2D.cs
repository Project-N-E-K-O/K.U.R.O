using Godot;

namespace Kuros.Core;

/// <summary>水平速度变化给悬挂物施加角冲量，匀速时向巡航角收敛。角度使用弧度。</summary>
internal sealed class DampedSwing2D
{
    private float _angle, _angularSpeed, _previousSpeed;

    public float Step(float dt, float normalizedSpeed, float limit, float cruise, float strength, float frequency, float damping)
    {
        if (dt <= 0) return _angle;
        float omega = Mathf.Tau * frequency;
        _angularSpeed += (normalizedSpeed - _previousSpeed) * omega * limit * strength;
        _previousSpeed = normalizedSpeed;
        float target = normalizedSpeed * cruise;
        // 细分长帧以保持弹簧积分稳定。
        int steps = Mathf.Max(1, Mathf.CeilToInt(dt * omega * 8));
        float h = dt / steps;
        for (int i = 0; i < steps; i++)
        {
            _angularSpeed += h * omega * (omega * (target - _angle) - 2 * damping * _angularSpeed);
            _angle += h * _angularSpeed;
            if (Mathf.Abs(_angle) > limit)
            {
                _angle = Mathf.Clamp(_angle, -limit, limit);
                _angularSpeed = 0;
            }
        }
        return _angle;
    }
}
