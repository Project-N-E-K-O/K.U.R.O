using Godot;
using Kuros.Builds.BuildCore;

namespace Kuros.UI
{
    /// <summary>机械核心的显示动画。热量和容量始终从当前装配的效果读取。</summary>
    [GlobalClass]
    public partial class MachineHeatGauge : Control
    {
        [Export] public Node2D ShakeRoot { get; set; } = null!;
        [Export] public Node2D Art { get; set; } = null!;
        [Export] public ColorRect Surface { get; set; } = null!;
        [Export] public Label ValueLabel { get; set; } = null!;

        [Export(PropertyHint.Range, "0,2,0.01,suffix:s")] public float IgnitionSeconds { get; set; } = 0.48f;
        [Export(PropertyHint.Range, "0,1,0.01,suffix:s")] public float PaletteSeconds { get; set; } = 0.12f;
        [Export] public Vector2 WaveFrequencyHz { get; set; } = new(0.28f, 1.64f);
        [Export(PropertyHint.Range, "0,5,0.01,suffix:Hz")] public float FlameFrequencyHz { get; set; } = 1.55f;
        [Export(PropertyHint.Range, "0,1,0.01")] public float LowHeatOpacity { get; set; } = 0.72f;
        [Export(PropertyHint.Range, "0,3,0.1,suffix:px")] public float ShakePixels { get; set; } = 1.6f;
        [Export(PropertyHint.Range, "1,16,0.5,suffix:Hz")] public float ShakeFrequencyHz { get; set; } = 9f;

        private float _wavePhase;
        private float _flamePhase;
        private float _seconds;
        private float _ignition;
        private float _overclock;
        private bool? _lightDigits;
        private int _percent = -1;

        internal void UpdateHeat(MachineCoreEffect core, float delta, bool snap = false)
        {
            float heat = core.Heat;
            float capacity = core.MaxHeat;
            float level = Mathf.Clamp(core.HeatRatio, 0f, 1f);
            bool full = capacity > 0 && heat >= capacity;
            bool over = full && heat > capacity;

            // 重绑时直接显示当前状态。连续升降温则从上一帧的进度反向过渡。
            float Approach(float current, bool active, float duration)
            {
                float target = active ? 1f : 0f;
                return snap || duration <= 0 ? target : Mathf.MoveToward(current, target, delta / duration);
            }
            _ignition = Approach(_ignition, full, IgnitionSeconds);
            _overclock = Approach(_overclock, over, PaletteSeconds);

            // 积分相位，变速时波峰不跳位。超频与满热共用同一套火焰运动。
            float hz = Mathf.Lerp(WaveFrequencyHz.X, WaveFrequencyHz.Y, Mathf.Pow(level, 1.65f));
            _wavePhase = (_wavePhase + Mathf.Tau * delta * hz) % Mathf.Tau;
            // 火舌含 0.5 倍速，点火的亮度波含 1.2 倍速，两者在 10 圈后同时回到起点。
            _flamePhase = (_flamePhase + Mathf.Tau * delta * FlameFrequencyHz) % (10 * Mathf.Tau);
            _seconds = (_seconds + delta) % 100f; // 火星的三个频率均在 100 秒处循环。
            var material = (ShaderMaterial)Surface.Material;
            material.SetShaderParameter("heat", level);
            material.SetShaderParameter("wave_phase", _wavePhase);
            material.SetShaderParameter("flame_phase", _flamePhase);
            material.SetShaderParameter("seconds", _seconds);
            material.SetShaderParameter("ignition", _ignition);
            material.SetShaderParameter("overclock", _overclock);

            // 只淡化外壳和热量，数字保持独立的字号与对比度。
            float opacity = CoreHUD.GaugeOpacity(level, LowHeatOpacity);
            Art.Modulate = new Color(1, 1, 1, opacity);

            // 只移动整个仪表的视觉层，跟随锚点保持稳定。用整像素偏移，防止数字发虚。
            if (over && ShakePixels > 0)
            {
                float t = Mathf.Tau * ShakeFrequencyHz * _seconds;
                var shake = new Vector2(Mathf.Sin(t + 0.7f * Mathf.Sin(1.5f * t)),
                    0.75f * Mathf.Sin(1.4f * t - 0.6f * Mathf.Cos(t)));
                ShakeRoot.Position = (shake * (ShakePixels * _overclock)).Round();
            }
            else ShakeRoot.Position = Vector2.Zero;

            // 使用未钳制的热量。只要超过上限就至少显示 101%，避免与满热混淆。
            int percent = capacity > 0 ? Mathf.FloorToInt(heat * 100f / capacity) : 0;
            if (over) percent = Mathf.Max(101, percent);
            else percent = full ? 100 : Mathf.Min(99, percent);
            if (_percent != percent)
            {
                _percent = percent;
                ValueLabel.Text = $"{percent}%";
            }
            bool light = level < 0.66f || over;
            if (_lightDigits != light)
            {
                _lightDigits = light;
                ValueLabel.AddThemeColorOverride("font_color", new Color(light ? "fff9ec" : "220f17"));
                ValueLabel.AddThemeColorOverride("font_outline_color", new Color(light ? "0c0211" : "fff6d9"));
            }
            float alpha = full && !over ? 1f - Mathf.SmoothStep(0f, 0.48f, _ignition) : 1f;
            ValueLabel.SelfModulate = new Color(1, 1, 1, alpha);
        }
    }
}
