shader_type canvas_item;
render_mode unshaded;

// One seed per decal. No time, camera or world coordinates enter the drawing.
uniform int seed = 2731;
uniform float ground_tilt : hint_range(0.0, 75.0) = 30.0;
uniform int stroke_count : hint_range(8, 18, 1) = 13;
uniform vec2 length_range = vec2(0.55, 0.95);
uniform vec2 width_range = vec2(0.068, 0.132);
uniform float angle_jitter : hint_range(0.0, 0.4) = 0.32;
uniform vec2 brown_start = vec2(0.16, 0.36);
uniform vec2 brown_end = vec2(0.65, 0.98);
uniform float dry_brush : hint_range(0.0, 1.0) = 0.72;
uniform vec4 coal : source_color = vec4(0.054, 0.033, 0.026, 1.0);
uniform vec4 umber : source_color = vec4(0.34, 0.157, 0.079, 1.0);
uniform vec4 sienna : source_color = vec4(0.68, 0.368, 0.187, 1.0);

varying vec4 tint;

void vertex() {
    // Apply perspective after arranging the strokes on the ground plane.
    VERTEX.y *= cos(radians(ground_tilt));
    tint = COLOR;
}

vec4 random4(int index) {
    uvec4 v = uint(seed) * 1013904223u + uint(index) * 1664525u + uvec4(17u, 61u, 137u, 251u);
    v = (v ^ (v >> 16u)) * 2246822519u;
    v = (v ^ (v >> 13u)) * 3266489917u;
    return vec4(v ^ (v >> 16u)) / 4294967296.0;
}

float pick(vec2 limits, float roll) {
    return mix(limits.x, limits.y, roll);
}

// Use a stroke-local frame: x runs along the bristles, y across them.
// The axes stay straight. Only the ends and edges of the brush break up.
vec3 stroke(vec2 p, float theta, int id, float aa) {
    vec4 rolls = random4(id);
    float a = theta + (rolls.x - 0.5) * 2.0 * angle_jitter * TAU / float(stroke_count);
    vec2 axis = vec2(cos(a), sin(a));
    float x = dot(p, axis);
    float y = dot(p, vec2(-axis.y, axis.x));
    float reach = clamp(pick(length_range, rolls.y), 0.28, 0.96);
    float width = max(0.02, pick(width_range, rolls.z));
    float s = x / reach;
    float q = y / width;
    float slant = rolls.w * 2.0 - 1.0;
    float hair = fract(sin(floor(q * 22.0) + 219.0 * rolls.y) * 215.57) - 0.5;
    float grain = abs(fract(q * 2.3 + rolls.z) - 0.5);
    float tip = 1.0 - abs(q - slant * 0.22) * 0.49;
    // Offset angular side cut, like a split felt nib.
    float notch = abs(q + sign(slant) * 0.63);
    tip = max(tip, 0.80 - notch * 0.68);
    tip += dry_brush * (0.11 * (grain - 0.25) + 0.045 * hair);
    tip = min(tip, 0.97 / reach);
    float d = min((tip - s) * width * 1.65, width * (1.0 - abs(q + slant * 0.12 * s)));
    float edge = smoothstep(-aa, aa, d);
    float fill = smoothstep(0.007 - aa, 0.017 + aa, d);

    // A few short, parallel, detached ink marks on one side.
    float stripe = y * sign(slant) - width * (1.02 + rolls.w * 0.3);
    float dx = x - reach * (0.69 + rolls.z * 0.12);
    float dash = (0.010 + 0.009 * rolls.x) - abs(stripe + 0.09 * dx) - abs(dx) * 0.16;
    float split = 0.008 - abs(stripe - 0.027 + 0.09 * dx) - abs(dx + 0.029) * 0.17;
    if (rolls.w > 0.43) dash = max(dash, split);
    float accent = smoothstep(-aa, aa, dash) * step(0.69, rolls.y);
    return vec3(max(edge, accent), fill, rolls.w);
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float r = length(p);
    float aa = max(0.001, 0.68 * length(fwidth(p)));
    vec4 roll = random4(64);
    float rotation = TAU * roll.x;
    float n = float(stroke_count);
    float step_angle = TAU / n;
    float sector = floor((atan(p.y, p.x + 0.000001) - rotation) / step_angle + 0.5);

    // Check only adjacent sectors, including the wrap at -PI.
    vec3 brush = vec3(0.0);
    for (int i = -1; i <= 1; i++) {
        float k = sector + float(i);
        int id = (int(k) + 2 * stroke_count) % stroke_count;
        vec3 b = stroke(p, rotation + k * step_angle, id, aa);
        if (b.x + b.y > brush.x + brush.y) {
            brush = b;
        }
    }

    // The original dry-brush painting supplies soot, radial grain and broken ends.
    vec2 axis = vec2(cos(rotation), sin(rotation));
    vec2 local = vec2(dot(p, axis), dot(p, vec2(-axis.y, axis.x)));
    vec4 soot = texture(TEXTURE, 0.5 + local * mix(0.69, 0.82, roll.y));
    vec4 pigment = texture(TEXTURE, 0.5 + local * 0.46);
    float start = pick(brown_start, roll.z);
    float end = max(start + 0.1, pick(brown_end, roll.w));
    // A long stroke can extend beyond the painting. Transparent texels contain no pigment.
    float grain = (pigment.r - smoothstep(0.12, 0.9, r) * 0.61) * pigment.a;
    float fade = smoothstep(start, end, r + dry_brush * grain * 0.42 + (brush.z - 0.5) * 0.105);
    vec3 brown = mix(coal.rgb, umber.rgb, smoothstep(0.0, 0.56, fade));
    brown = mix(brown, sienna.rgb, smoothstep(0.31, 1.0, fade));
    vec3 paint = brown * mix(0.37, 1.0, brush.y) * (1.0 + grain * dry_brush * 0.64);
    float ink = brush.x * (1.0 - 0.24 * fade);
    float base = soot.a * (1.0 - smoothstep(0.26, 0.71, r) * 0.55);
    vec3 stain = mix(brown, soot.rgb, 0.54);
    float alpha = max(base, ink);
    vec3 color = mix(stain, paint, smoothstep(0.19, 0.5, r) * ink / max(alpha, 0.001));
    COLOR = vec4(color, alpha) * tint;
}
