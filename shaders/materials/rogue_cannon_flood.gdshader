shader_type canvas_item;
render_mode unshaded;

#include "ground_warning.gdshaderinc"

// 时间、落点到安全线的距离、扩散进度（负数为蓄力或飞行）、退潮透明度。
instance uniform vec4 wave_phase = vec4(0.0, 0.0, -1.0, 1.0);
instance uniform float crest_amplitude = 0.0;
uniform vec4 deep : source_color = vec4(0.015, 0.31, 0.13, 1.0);
uniform vec4 shallow : source_color = vec4(0.26, 0.90, 0.09, 1.0);
uniform vec4 foam : source_color = vec4(0.92, 1.0, 0.79, 1.0);

float stroke(float d, float width) {
    return 1.0 - smoothstep(width - 2.5, width + 2.5, abs(d));
}

// 与 RogueCannonFlood.Covers 同步。按离落点的横距错开左右波峰，保持中线的推进速度。
float flood_crest(vec2 p) {
    float y = p.y / max(1.0, frame.w);
    float skew = .77 * p.x / (abs(p.x) + .5 * frame.w) * (1.0 - cos(12.0 * y));
    return .8 * sin(20.0 * y + skew - .55 * sin(9.0 * y)) + .2 * sin(35.0 * y);
}

vec4 liquid(vec2 p, float depth, float t) {
    // 颜色与 EnergyOrb 一致。扰动留在已淹没一侧，波峰外缘对齐实际判定。
    vec2 flow = vec2(p.x - t * 810.0, p.y);
    vec2 swell = texture(pigment_noise, flow / vec2(6100.0, 4700.0)).rg - .47;
    vec2 eddy = texture(pigment_noise, (flow + swell * 1250.0 + vec2(210.0, 85.0) * t) / 3100.0).gb - .47;
    float curl = swell.x * 5.0;
    float ripple = eddy.y * 5.0;
    float current = smoothstep(.1, .94, .58 + 2.1 * swell.y + 1.35 * eddy.x + .32 * ripple);
    vec3 tint = mix(deep.rgb, shallow.rgb, current);
    // 两股错速的流纹在交汇处变亮，泡沫宽度随细流变化。
    float swirls = 1.0 - smoothstep(.02, .19, abs(curl + ripple * .68));
    tint = mix(tint, vec3(.55, 1.0, .22), swirls * current * .36);
    float d = depth - 65.0 * curl - 40.0 * ripple;
    float ridge = 1.0 - smoothstep(25.0, 215.0, d);
    float crest = max(stroke(depth - 9.0, 10.0), stroke(d - 65.0, 19.0));
    crest = max(crest, 0.53 * stroke(d - 142.0, 9.0) * smoothstep(-0.7, 0.3, ripple));
    tint = mix(tint, shallow.rgb, ridge);
    tint = mix(tint, foam.rgb, crest);
    return vec4(tint, 0.55 + 0.18 * current + 0.23 * ridge);
}

void fragment() {
    vec2 point = frame.xy + UV * frame.zw;
    // 将矩形起点换算到炮弹落点。预警只画在未淹没的地面，避免与水面叠色。
    float source_x = wave_phase.y > 0.0 ? frame.z - wave_phase.y : 0.0;
    vec2 p = point - vec2(source_x, 0.0);
    float radius = wave_phase.y * wave_phase.z + crest_amplitude * flood_crest(p);
    float depth = radius - length(vec2(p.x, p.y * sqrt(1.0 - wave_phase.z)));
    if (wave_phase.z < 0.0 || depth < 0.0) {
        COLOR = warning_paint(COLOR, point, source_x);
    } else {
        vec4 paint = liquid(p, depth, wave_phase.x);
        COLOR = vec4(paint.rgb, COLOR.a * paint.a * wave_phase.w);
    }
}
