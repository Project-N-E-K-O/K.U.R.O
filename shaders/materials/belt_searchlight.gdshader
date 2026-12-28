shader_type canvas_item;
render_mode unshaded;

instance uniform vec2 beam_size = vec2(370.0, 1150.0);
// xy 控制分帧笔触，zw 控制连续微闪。每盏灯独立更新。
instance uniform vec4 beam_motion = vec4(0.0);
uniform float opacity : hint_range(0.0, 1.0) = 0.38;
uniform float top_fade : hint_range(0.01, 0.8) = 0.31;
uniform float bottom_fade : hint_range(0.01, 0.8) = 0.22;
uniform float rim_spread : hint_range(0.01, 0.5) = 0.16;
uniform float rim_width : hint_range(0.0, 10.0) = 2.8;

varying vec2 local_pos;

void vertex() {
    local_pos = VERTEX;
}

void fragment() {
    vec2 size = max(beam_size, vec2(1.0));
    float t = clamp(local_pos.y / size.y, 0.0, 1.0);
    float half_span = size.x * t;
    float side = half_span - abs(local_pos.x);
    float fade = smoothstep(0.0, top_fade, t) * smoothstep(0.0, bottom_fade, 1.0 - t);
    float glow = 1.0 - smoothstep(0.0, max(1.0, half_span * rim_spread), side);
    float h = 1.0 - t;
    float phase = 8.0 * h + 0.38 * sin(21.0 * h);
    float pulse = dot(beam_motion.zw, vec2(sin(phase), cos(phase))) * smoothstep(0.0, 0.6, h);
    float density = opacity * (1.2 - 0.78 * t + 0.86 * glow) * (1.0 + pulse);
    vec3 tint = COLOR.rgb;
    vec3 wash = mix(tint, vec3(1.0), 0.54 * (1.0 - t) * (1.0 - glow));

    // 只在原光锥两侧向内移动笔锋，裁剪产生的切口不描边。
    float bend = local_pos.y * 0.026 + sign(local_pos.x);
    float grain = local_pos.y * 0.105;
    vec2 ink_pose = beam_motion.xy * smoothstep(0.0, 0.1, t);
    vec2 sweep = vec2(sin(bend), cos(bend));
    vec2 nib = vec2(sin(grain), cos(grain));
    float inset = 0.65 * length(ink_pose) + dot(ink_pose, 0.5 * sweep + 0.15 * nib);
    float pressure = 1.0 + 0.15 * sweep.x + 0.06 * nib.x + 0.09 * dot(ink_pose, nib.yx);
    float d = side - inset - rim_width * pressure;
    float aa = max(0.01, 0.55 * fwidth(d));
    float coverage = smoothstep(0.0, aa * 1.6, side - inset);
    float ink = 1.0 - smoothstep(-aa, aa, d);
    float shade = smoothstep(-aa, aa, d + 1.1);
    vec3 line = mix(tint, tint * vec3(0.42, 0.16, 0.35), shade);
    COLOR = vec4(mix(wash, line, ink), COLOR.a * fade * coverage * mix(min(density, 1.0), 1.0, ink));
}
