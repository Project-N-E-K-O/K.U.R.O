shader_type canvas_item;
render_mode unshaded, blend_mul;

uniform bool original_line = false;
uniform float tip_length : hint_range(0.0, 1.0) = 0.4;
uniform int seed = 618175;
uniform float ground_tilt : hint_range(0.0, 75.0) = 30.0;
uniform float opacity : hint_range(0.0, 1.0) = 0.8;
uniform float core_radius : hint_range(0.0, 0.45) = 0.295;
uniform float ray_strength : hint_range(0.0, 1.0) = 0.9;
uniform float ray_width : hint_range(0.4, 2.0) = 1.0;
uniform float dry_tip : hint_range(0.0, 1.0) = 0.95;
uniform int stroke_count : hint_range(1, 10) = 10;
uniform vec2 length_range = vec2(0.59, 0.99);
uniform float angle_jitter : hint_range(0.0, 1.0) = 0.98;

const int MAX_STROKES = 10;
varying vec4 strokes[MAX_STROKES];
varying vec3 axis_and_fade;

vec4 pick(int k) {
    uvec4 v = uint(seed) * 747796405u + uint(k) * 2891336453u + uvec4(17u, 89u, 157u, 281u);
    v = (v ^ (v >> 16u)) * 2246822519u;
    v = (v ^ (v >> 13u)) * 3266489917u;
    return vec4(v ^ (v >> 16u)) * (1.0 / 4294967296.0);
}

void vertex() {
    VERTEX.y *= cos(radians(ground_tilt));
    float phase = pick(MAX_STROKES).x * TAU;
    axis_and_fade = vec3(cos(phase), sin(phase), COLOR.a);
    // 每个顶点算一次方向、长度倒数和带镜像符号的笔宽。
    for (int i = 0; i < MAX_STROKES; i++) {
        vec4 rnd = pick(i);
        float angle = phase + (float(i) + rnd.x * angle_jitter) * TAU / float(max(stroke_count, 1));
        float reach = clamp(mix(length_range.x, length_range.y, rnd.y), 0.01, 1.0);
        float spread = mix(0.034, 0.155, rnd.z) * (rnd.w > 0.5 ? -1.0 : 1.0);
        strokes[i] = vec4(cos(angle), sin(angle), 1.0 / reach, spread);
    }
}

// 在横跨放射线的方向取样，毛丝沿爆心向外延伸。
float fibers(float x) {
    vec2 v = fract((floor(x) + vec2(0.0, 1.0)) * 0.1031);
    v *= v + 33.33;
    v = fract(2.0 * v * v);
    return mix(v.x, v.y, smoothstep(0.1, 0.9, fract(x)));
}

float line_density(vec2 p, vec4 ray, float pixel) {
    float along = dot(p, ray.xy);
    float u = along * ray.z;
    if (u <= 0.0 || u >= 1.0) return 0.0;
    float across = dot(p, vec2(-ray.y, ray.x));
    float width = (0.013 + abs(ray.w) * along) * ray_width;
    float d = across / width;
    float pressure = fract(ray.z * 8.71);
    float edge = d - sign(ray.w) * (1.35 + 0.6 * pressure);
    float streak = (0.48 + 0.52 * pressure) * exp2(-2.0*d*d);
    streak += (0.16 + 0.40 * pressure) * exp2(-4.5*edge*edge);
    float falloff = 1.0 - smoothstep(0.31, 1.0, u);

    // 收笔区之前完全保留原黑线。只改变末端各束刷毛的衰减位置。
    if (!original_line && dry_tip > 0.0 && u > 1.0 - tip_length && streak > 0.001) {
        float t = (u - (1.0 - tip_length)) / max(tip_length, 0.0001);
        float scale = 48.0 / (along + 0.15);
        float x = across * scale + ray.z * 71.0;
        float fine = 1.0 - smoothstep(0.35, 1.0, pixel * scale * 3.0);
        float grain = fibers(x) * 0.55 + mix(0.5, fibers(x * 3.0), fine) * 0.45;
        float skip = fibers(floor(x * 1.5) * 17.3 + along * 23.0);
        float shift = (grain - 0.48 + (skip - 0.5) * 0.26 * fine) * 0.76 * tip_length;
        float end = 1.0 - smoothstep(0.31, 1.0, u - shift);
        falloff = mix(falloff, end, dry_tip * smoothstep(0.0, 0.34, t) * (1.0 - smoothstep(0.85, 1.0, t)));
    }
    return streak * smoothstep(0.0, 0.17, u) * falloff;
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float r2 = dot(p, p);
    float along = dot(p, axis_and_fade.xy);
    float core = core_radius > 0.0 ? exp2(-(r2 - 0.22 * along * along) / (core_radius * core_radius)) : 0.0;
    float ink = 0.0;
    float pixel = max(length(dFdx(p)), length(dFdy(p)));
    for (int i = 0; i < MAX_STROKES; i++) {
        if (i >= stroke_count) break;
        ink = max(ink, line_density(p, strokes[i], pixel));
    }
    // 同一爆点的笔根不重复叠黑。正片叠底以白色为透明，淡出也必须回到白色。
    float density = core + (1.0 - core) * ray_strength * ink;
    float fade = opacity * axis_and_fade.z * (1.0 - smoothstep(0.8, 1.0, r2));
    COLOR = vec4(vec3(1.0 - density * fade), 1.0);
}
