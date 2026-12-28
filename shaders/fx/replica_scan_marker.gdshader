shader_type canvas_item;
render_mode unshaded;

// 每个标记仅更新这一组数据：剩余秒数、剩余比例、扫描进度（负值表示未锁定）、聚焦程度。
uniform vec4 scan_state = vec4(7.0, 0.875, -1.0, 0.0);
uniform float lifetime = 8.0;
uniform float finish = -1.0;
uniform vec2 cell;
uniform vec4 ring_tint : source_color = vec4(0.29, 1.0, 0.933, 1.0);
uniform float height_ratio = 0.7;
uniform float warn_at = 1.6;
uniform float power = 1.0;

const vec3 WHITE = vec3(0.955, 1.0, 1.0);
const vec3 INK = vec3(0.028, 0.066, 0.143);
const vec2 BASE = vec2(0.0, 0.563);

float edge(float d, float aa) {
    return 1.0 - smoothstep(-aa, aa, d);
}

float brackets(vec2 p, float width, float aa) {
    vec2 q = abs(p) - vec2(0.877, 0.795);
    vec2 closest = clamp(q, vec2(-0.216), vec2(0.0));
    float d = min(length(q - vec2(0.0, closest.y)), length(q - vec2(closest.x, 0.0)));
    return edge(d - width, aa);
}

// 图层使用预乘颜色，所有叠加只在最后还原一次。
vec4 over(vec4 dst, vec3 src, float alpha) {
    return mix(dst, vec4(src, 1.0), alpha);
}

float row_noise(float x) {
    float p = fract(x * 0.1031);
    p *= p + 33.33;
    return fract(2.0 * p * p);
}

void fragment() {
    vec2 p = (UV - 0.5) * vec2(3.18, 3.12);
    float aa = max(0.0001, 0.515 * fwidth(p.x));
    float size_px = 1.03 / aa;
    float remaining = max(0.0, scan_state.x);
    float age = lifetime - scan_state.x;
    float held = scan_state.z;
    float focus = scan_state.w;
    bool reading = held >= 0.0;
    bool success = finish >= 0.0;
    bool locked = reading || success;
    float amount = success ? 1.0 : (reading ? held : scan_state.y);
    float warning = locked ? 0.0 : 1.0 - smoothstep(0.10, warn_at, remaining);
    float drop = locked ? 0.0 : 1.0 - smoothstep(0.0, 0.53, remaining);
    float base_alpha = locked ? 1.0 : smoothstep(0.0, 0.32, remaining);

    // 底座按独立的长宽比显示，进度从近端开始，不随头像波动。
    float shrink = 1.0 - 0.29 * smoothstep(0.08, 0.96, finish);
    vec2 ground = (p - BASE) / (shrink * vec2(1.0, height_ratio));
    float dist = length(ground);
    float ring = edge(abs(dist - 0.868) - 0.073, aa);
    float angle = fract(atan(-ground.x, ground.y) / TAU + 1.0);
    float fill = 1.0 - smoothstep(amount - 0.35 * aa, amount + 0.35 * aa, angle);
    vec3 light = mix(ring_tint.rgb, WHITE, focus * 0.75);
    if (reading) light = vec3(0.42, 1.0, 0.94);
    if (success) light = WHITE;

    vec4 col = vec4(0.0);
    col = over(col, INK, edge(dist - 1.0, aa) * 0.94);
    col = over(col, vec3(0.045, 0.244, 0.319), edge(dist - 0.77, aa) * 0.66);
    col = over(col, vec3(0.12, 0.328, 0.43), ring);
    if (amount > 0.0) {
        col = over(col, light, ring * fill);
        vec2 tip = vec2(-sin(amount * TAU), cos(amount * TAU)) * 0.868;
        col = over(col, WHITE, edge(length((ground - tip) * vec2(1.0, height_ratio)) - 0.078, aa));
    }
    float glow = length(ground * vec2(1.0, 1.68));
    col = over(col, vec3(0.14, 0.90, 1.0), 0.53 * exp(-6.9 * glow * glow));
    col = over(col, ring_tint.rgb, (1.0 - smoothstep(0.10, 0.23, glow)) * 0.52);
    float beam = smoothstep(-0.82, 0.57, p.y) * (1.0 - smoothstep(0.52, 0.66, p.y));
    beam *= 1.0 - smoothstep(0.08, 0.23 + 0.48 * clamp(0.59 - p.y, 0.0, 1.35), abs(p.x));
    col = over(col, vec3(0.13, 0.907, 1.0), beam * (0.34 + focus * 0.16));
    col *= base_alpha;

    // 常态只有扫描线错位。临期波动只作用于头像，锁定后即使超时也保持稳定。
    float t = age + dot(cell, vec2(0.31, 0.97));
    float flick = row_noise(floor(p.y * 16.0) * 8.0 + floor(t * 17.0) * 3.7);
    float row = row_noise(floor(t * 13.0) + floor(p.y * 7.0) * 1.47);
    float band = fract((p.y + 0.74) * 0.492 + t * 0.695);
    float stripe = 1.0 - smoothstep(0.017, 0.056, abs(band - 0.46));
    float offset = (flick - 0.5) * (0.019 + 0.028 * stripe);
    offset += (0.013 + 0.052 * stripe) * step(0.86, row) * (row > 0.93 ? -1.0 : 1.0);
    float opacity = 1.0;
    if (warning > 0.0) {
        float wave = sin(8.3 * p.y + 13.3 * t) + 0.245 * sin(15.6 * p.y - 20.0 * t + 0.5)
                   + 0.085 * sin(27.0 * p.y + 18.0 * t);
        float tear = (flick - 0.5) * 0.14 + 0.18 * stripe * (row > 0.52 ? 1.0 : -1.0);
        offset += (wave * (0.245 + 0.14 * drop) + tear) * warning;
        opacity = smoothstep(0.005, 0.32, remaining - flick * 0.19);
        opacity *= 1.0 - 0.23 * warning * step(0.7, row);
    }

    float collapse = success ? smoothstep(0.0, 0.70, finish) : drop * 0.71;
    float y = (p.y - BASE.y) / max(0.018, 1.0 - collapse) + BASE.y + 0.455 + 0.019 * sin(t * 3.36);
    vec2 portrait_uv = vec2(p.x - offset * power * (locked ? 0.35 : 1.0), y) * vec2(0.401, 0.394) + vec2(0.5, 0.379);
    // 4×4 共用图集，限制到单元内半个纹素，抖动或收束时也不会读到相邻型号。
    vec2 inset = TEXTURE_PIXEL_SIZE * 2.0;
    vec4 image = texture(TEXTURE, (cell + clamp(portrait_uv, inset, 1.0 - inset)) * 0.25);
    float lines = mix(5.15, 12.0, smoothstep(48.0, 124.0, size_px));
    float shade = 0.5 + 0.5 * cos(TAU * (p.y * lines + t * 0.82));
    vec3 ink = mix(image.rgb, vec3(0.30, 0.982, 1.0), 0.128 + warning * 0.22);
    ink *= 1.0 - (0.113 + step(70.0, size_px) * 0.1 + 0.17 * warning) * shade;
    ink += vec3(0.014, 0.09, 0.096) * stripe;

    float line_y = mix(0.286, -1.205, held);
    if (success) {
        opacity *= 1.0 - smoothstep(0.0, 0.72, finish);
        ink = mix(ink, WHITE, 0.66);
    } else if (reading) {
        ink = mix(ink, vec3(0.25, 0.905, 1.0), smoothstep(line_y - 0.05, line_y + 0.05, p.y) * 0.38);
    }
    col = over(col, ink, image.a * opacity);

    if (focus > 0.0 && !success) {
        vec2 frame = p + vec2(0.0, 0.451);
        col = over(col, INK, brackets(frame, 0.074, aa) * focus);
        col = over(col, WHITE, brackets(frame, 0.036, aa) * focus);
    }
    if (reading && !success) {
        float delta_y = abs(p.y - line_y);
        col = over(col, vec3(0.19, 0.96, 1.0), 0.45 * exp(-delta_y * 18.0) * edge(abs(p.x) - 0.87, aa));
        col = over(col, WHITE, edge(length(vec2(max(0.0, abs(p.x) - 0.847), delta_y)) - max(0.021, 0.9 * aa), aa));
    }
    float visibility = smoothstep(0.0, 0.12, age) * (1.0 - smoothstep(0.16, 1.0, finish));
    if (!locked) visibility *= smoothstep(0.0, 0.12, remaining);
    COLOR = vec4(col.rgb / max(0.0001, col.a), col.a * visibility);
}
