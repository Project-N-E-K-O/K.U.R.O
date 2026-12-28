shader_type canvas_item;
#include "res://shaders/ui/core_glint.gdshaderinc"

uniform sampler2D shell : source_color, filter_linear, repeat_disable;
uniform sampler2D portraits : source_color, filter_linear, repeat_disable;
uniform int portrait_index : hint_range(0, 15) = 0;
uniform float scan_progress = -1.0;
uniform bool focused = false;
uniform bool exhausted = false;
uniform float exhausted_tint_strength : hint_range(0.0, 1.0, 0.01) = 0.86;
uniform bool low_battery = false;
uniform vec4 alert_color : source_color = vec4(1.0, 0.74, 0.42, 1.0);
uniform bool deployed = false;
uniform float deployed_opacity : hint_range(0.0, 1.0, 0.01) = 0.6;
// C003 的实际减耗与当前上限，均以百分点计。
uniform vec2 optimization = vec2(0.0);
uniform int calibrations = 0;
uniform float overload = 0.0;

const vec3 AMBER = vec3(1.0, 0.71, 0.27);
const vec3 MINT = vec3(0.39, 1.0, 0.94);

void fragment() {
    vec2 p = (UV - 0.5) * 3.2;
    float r = length(p);
    float edge = 0.52 * fwidth(p.x);
    bool scanning = scan_progress >= 0.0;
    bool show_indicators = !exhausted || scanning;
    vec4 art = texture(shell, UV);
    bool bracket = art.g > 0.68 && art.b > 0.78 && art.r < 0.66
        && abs(p.x) > 0.48 && abs(p.y) > 0.48;
    if (exhausted) {
        float light = dot(art.rgb, vec3(0.24, 0.56, 0.20));
        art.rgb = mix(vec3(0.075, 0.025, 0.067), vec3(0.72, 0.105, 0.17), smoothstep(0.07, 0.72, light));
    }
    if (bracket) {
        if (exhausted || low_battery) art.rgb = alert_color.rgb;
        else if (focused) art.rgb = vec3(0.97, 1.0, 1.0);
    }

    // 底色只跟随断电状态。待机和扫描共用同一套头像与玻璃反光。
    float center = 1.0 - smoothstep(0.42, 0.94, r);
    vec3 glass = exhausted
        ? mix(vec3(0.20, 0.022, 0.055), vec3(0.44, 0.052, 0.10), center)
        : vec3(0.061, 0.12, 0.287) + vec3(0.035, 0.15, 0.20) * center;
    if (r < 1.0) {
        // 每格 64 像素；半像素内缩让双线性采样不越过格边。
        vec2 cell = vec2(float(portrait_index % 4), float(portrait_index / 4));
        vec2 uv = clamp(p * 0.5 + 0.5, vec2(0.5 / 64.0), vec2(1.0 - 0.5 / 64.0));
        vec4 face = texture(portraits, (cell + uv) * 0.25);
        // 断电时按头像明暗着色，保留轮廓和透明度。扫描线单独绘制。
        if (exhausted) {
            float light = dot(face.rgb, vec3(0.299, 0.587, 0.114));
            vec3 rose = mix(vec3(0.12, 0.025, 0.045), vec3(1.0, 0.76, 0.78), min(1.0, light * 1.10));
            face.rgb = mix(face.rgb, rose, exhausted_tint_strength);
        } else if (scanning) {
            face.rgb = mix(face.rgb, MINT, 0.19);
        }
        float y = mix(0.332, -0.92, scan_progress);
        if (scanning) {
            face.a *= p.y < y ? 0.14 : 1.0;
        } else if (deployed) {
            face.a *= deployed_opacity;
        }
        glass = mix(glass, face.rgb, face.a);
        if (scanning) {
            // 只扫过头像。计时弧仅由地面标记绘制。
            float d = abs(p.y - y);
            glass += vec3(0.02, 0.31, 0.42) * exp(-d * 21.0);
            glass = mix(glass, vec3(0.63, 1.0, 1.0), 1.0 - smoothstep(0.0, 2.0 * edge, d));
        }
    }
    vec2 glint = core_glint(p * vec2(1.0, -1.0));
    glass = mix(glass, vec3(1.0), 0.185 * glint.x + 0.56 * glint.y);
    float disk = 1.0 - smoothstep(0.985 - edge, 0.985 + edge, r);
    vec4 result = vec4(mix(glass, art.rgb, art.a), max(art.a, disk));

    // 左侧沿壳体自下向上填充，每段 10 个百分点。升级只延长刻度，已亮部分不缩短。
    if (show_indicators && optimization.y > 0.0 && p.x < -0.80) {
        float step_height = 0.36;
        float pos = 1.5 - p.y / step_height;
        float slot = floor(pos);
        float capacity = min(3.0, optimization.y / 10.0);
        if (slot >= 0.0 && slot < capacity) {
            float radial = abs(r - 1.17);
            float local = fract(pos);
            float rail = max(radial - 0.123, (abs(local - 0.5) - 0.5) * step_height);
            float segment = max(radial - 0.075, (abs(local - 0.5) - 0.39) * step_height);
            float filled = clamp(optimization.x / 10.0 - slot, 0.0, 1.0);
            float level = mix(0.11, 0.89, filled);
            float light = 1.0 - smoothstep(-edge, edge, (local - level) * step_height);
            vec3 charge = mix(vec3(0.10, 0.25, 0.39), MINT, light);
            result.rgb = mix(result.rgb, vec3(0.025, 0.07, 0.16), 1.0 - smoothstep(-edge, edge, rail));
            result.rgb = mix(result.rgb, charge, 1.0 - smoothstep(-edge, edge, segment));
        }
    }
    // 扫描时继续显示当前样本的校准层数，成功后由核心更新。
    if (show_indicators && calibrations > 0) {
        for (int i = 0; i < 3; i++) {
            if (i >= calibrations) break;
            vec2 loc = p - vec2(1.135, float(i - 1) * 0.225);
            result.rgb = mix(result.rgb, vec3(0.035, 0.105, 0.18), 1.0 - smoothstep(0.10, 0.125, length(loc)));
            result.rgb = mix(result.rgb, vec3(0.64, 1.0, 0.45), 1.0 - smoothstep(0.057, 0.086, length(loc)));
        }
    }
    if (overload > 0.0 && show_indicators) {
        float tick = max(abs(p.y - 1.14) - 0.058, abs(p.x) - 0.41 * overload);
        result.rgb = mix(result.rgb, AMBER, 1.0 - smoothstep(-edge, edge, tick));
    }
    COLOR *= result;
}
