shader_type canvas_item;

#include "res://shaders/ui/core_glint.gdshaderinc"

uniform float heat : hint_range(0.0, 1.0) = 0.0;
uniform float wave_phase = 0.0;
uniform float flame_phase = 0.0;
uniform float seconds = 0.0;
uniform float ignition : hint_range(0.0, 1.0) = 0.0;
uniform float overclock : hint_range(0.0, 1.0) = 0.0;

// 所有轮廓共用圆心与抗锯齿宽度。
float edge(float distance_to_edge) {
    float aa = max(fwidth(distance_to_edge) * 0.58, 0.004);
    return smoothstep(-aa, aa, distance_to_edge);
}

float wave(float x, float phase) {
    float swell = sin(4.65 * x - phase + 0.25 * sin(2.15 * x + phase));
    float chop = sin(8.6 * x + phase * 2.0 + 0.65);
    return 0.74 * swell + 0.26 * chop - 0.09 * cos(12.0 * x - phase * 2.0);
}

// 主焰和两股侧焰从圆心向上展开，越过外壳。
float jet(vec2 p, float t) {
    float y = p.y;
    float lift = smoothstep(0.0, 2.6, y);
    float h = 3.22 + 0.29 * sin(t * 1.5) + 0.18 * sin(2.0 * t + 0.56);
    float x = p.x - (0.09 + 0.14 * lift) * sin(3.58 * y - t + 0.35 * sin(2.48 * y + t * 0.5))
               - 0.076 * sin(6.1 * y - 1.5 * t + 0.85 * p.x) - 0.25 * lift * cos(t * 0.5 + 0.24);
    float center = (1.0 - y / h) * (0.89 + 0.075 * sin(4.0 * y - t) + 0.058 * sin(7.1 * y - 2.0 * t)) - abs(x);
    float left_h = 1.94 + 0.27 * cos(1.5 * t + 0.41) + 0.18 * sin(t * 2.0);
    float right_h = 2.08 + 0.38 * sin(t + 0.62) + 0.12 * cos(t * 2.0);
    float left_x = p.x + 0.62 + 0.105 * sin(3.9 * y - t) + 0.07 * sin(6.1 * y - 2.0 * t);
    float right_x = p.x - 0.61 + 0.113 * sin(3.58 * y - t + 0.9) - 0.05 * cos(6.3 * y - 2.0 * t);
    float left = 0.26 * (left_h - y) - abs(left_x + 0.115 * y);
    float right = 0.245 * (right_h - y) - abs(right_x - 0.09 * y);
    return max(center, max(left, right));
}

float spark(vec2 p, float side, float f) {
    float l = fract(f);
    vec2 pos = vec2(side * (0.85 + 0.27 * l + 0.11 * sin(l * 7.5)), 1.25 + 1.63 * l);
    vec2 v = p - pos;
    v.x -= side * 0.23 * v.y;
    return 0.065 * sin(3.141593 * l) - length(v * vec2(1.0, 0.49));
}

void fragment() {
    // 以外壳中心为原点，80 个美术单位为 1，向上为正。
    vec2 p = vec2(UV.x * 4.0 - 2.0, 4.5 - UV.y * 5.5);
    float r = length(p);
    // 液面完全收回后，不再绘制外焰区域。
    if (ignition <= 0.0 && r > 1.0) {
        discard;
    }
    float k = smoothstep(0.0, 1.0, ignition);
    float strength = smoothstep(0.0, 0.78, ignition);
    float t = flame_phase;

    float power = pow(heat, 1.55);
    float amplitude = (0.019 + 0.265 * power) * smoothstep(0.0, 0.07, heat);
    float baseline = 0.9 - 1.69 * heat;
    float w = wave(p.x, wave_phase);
    float back = baseline + amplitude * (wave(p.x + 0.64, wave_phase + 1.4) - 0.42);
    float front = baseline + amplitude * w;
    float depth = (-p.y - front) / max(0.045, 1.69 * heat);
    float bend = (0.012 + 0.106 * power) * wave(p.x + 0.54, wave_phase + 1.77);
    depth += bend * smoothstep(0.0, 0.31, depth);

    // 保留完整的圆形亮芯，仅让上方火舌穿过边框。
    float scale = 0.18 + 0.82 * k + 0.125 * sin(k * 3.141593);
    vec2 q = vec2(p.x, p.y / scale);
    float plume = jet(q, t);
    float throat = 0.865 - r + 1.43 * max(0.0, p.y - 0.15);
    float escape = min(plume, throat) - 0.70 * (1.0 - smoothstep(0.08, 0.60, ignition));
    float rim = 0.878 - r;
    float shape = max(rim, escape);

    float ember = max(spark(p, -1.0, seconds * 1.43 + 0.61), spark(p, 1.0, seconds * 1.61 + 0.15));
    ember = max(ember, spark(p + vec2(0.38, -0.45), 1.0, seconds * 1.34 + 0.76) - 0.019);

    float core = 1.06 - length(vec2(p.x * 1.06, (p.y - 0.06) * 0.91)) + 0.044 * sin(8.0 * p.x + 4.0 * p.y - t);
    float fuel = max(core, min(plume * 1.16, 0.95 + 1.6 * (0.88 - r) + max(0.0, p.y) * 1.54));

    float pulse = sin(3.14159265 * strength);
    float v = mix(depth, fuel, strength) + pulse * (0.088 + 0.06 * sin(7.0 * p.x + 1.2 * t));
    float inner = v + strength * 0.056 * sin(7.0 * p.x - 4.6 * p.y - t * 1.5);

    vec3 dark = mix(vec3(0.147, 0.024, 0.075), vec3(0.55, 0.056, 0.083), smoothstep(-1.0, 1.0, -p.y) * 0.84);
    dark += vec3(0.19, 0.015, 0.003) * exp(-6.0 * abs(-p.y - front));
    vec3 c = mix(dark, vec3(0.93, 0.052, 0.047), strength);
    c = mix(c, vec3(0.72, 0.016, 0.056), edge(-p.y - back) * (1.0 - strength));
    c = mix(c, vec3(0.95, 0.062, 0.086), edge(v));
    c = mix(c, vec3(1.0, 0.405, 0.038), edge(v - mix(0.245, 0.073, strength)));
    c = mix(c, vec3(1.0, 0.81, 0.06), edge(inner - mix(0.49, 0.228, strength)));
    c = mix(c, vec3(1.0, 0.953, 0.31), edge(inner - mix(0.71, 0.41, strength)));
    c = mix(c, vec3(1.0, 1.0, 0.89), edge(inner - mix(0.85, 0.565, strength) + 0.032 * wave(1.16 * p.x, wave_phase)));
    c += vec3(0.02, 0.27, 0.012) * (1.0 - strength) * edge(v) * (1.0 - edge(v - 0.021));
    c += vec3(0.08, 0.13, 0.044) * pulse;

    // 超频只切换调色板，共用满热的几何轮廓和时间相位。
    vec3 black = mix(vec3(0.15, 0.0, 0.036), vec3(0.99, 0.012, 0.047), edge(fuel - 0.038));
    black = mix(black, vec3(1.0, 0.23, 0.055), edge(inner - 0.174));
    black = mix(black, vec3(0.08, 0.003, 0.018), edge(inner - 0.24));
    black = mix(black, vec3(0.012, 0.003, 0.015), edge(inner - 0.37));
    black = mix(black, vec3(0.97, 0.0, 0.033), edge(inner - 0.655));
    black = mix(black, vec3(0.18, 0.0, 0.021), edge(inner - 0.90));
    c = mix(c, black, overclock);
    c *= 1.0 - 0.36 * smoothstep(0.73, 1.0, r) * (1.0 - strength);

    vec2 glint = core_glint(p);
    c += (1.0 - strength) * (vec3(0.65, 0.5, 0.47) * glint.x + vec3(0.56, 0.38, 0.37) * glint.y);
    c = mix(c, mix(vec3(0.92, 0.055, 0.035), vec3(0.56, 0.0, 0.031), overclock), strength * (1.0 - edge(shape - 0.036)));
    float a = edge(shape);
    float spark_mask = edge(ember) * smoothstep(0.79, 1.0, ignition);
    c = mix(c, mix(vec3(1.0, 0.33, 0.02), vec3(0.99, 0.018, 0.051), overclock), spark_mask * (1.0 - a));
    COLOR *= vec4(c, max(a, spark_mask));
}
