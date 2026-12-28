shader_type canvas_item;
render_mode unshaded;

// A and B use this same warp, with one original painting per Sprite2D.
// Zero is the unwarped reference in the comparison scene.
uniform int seed = 0;
uniform float ground_tilt : hint_range(0.0, 75.0) = 30.0;
uniform float length_jitter : hint_range(0.0, 0.07) = 0.055;
uniform float width_jitter : hint_range(0.0, 0.16) = 0.12;
uniform float angle_jitter : hint_range(0.0, 3.0) = 2.4;
uniform float transition_jitter : hint_range(0.0, 0.10) = 0.075;

varying vec4 tint;

void vertex() {
    VERTEX.y *= cos(radians(ground_tilt));
    tint = COLOR;
}

// Each angular control point supplies length, width, direction and colour-band shift.
vec4 offsets(int index) {
    uvec4 v = uint(seed) * 1013904223u + uint(index) * 1664525u + uvec4(17u, 61u, 137u, 251u);
    v = (v ^ (v >> 16u)) * 2246822519u;
    v = (v ^ (v >> 13u)) * 3266489917u;
    return vec4(v ^ (v >> 16u)) * (2.0 / 4294967296.0) - 1.0;
}

vec2 brush_uv(vec2 uv) {
    vec2 p = uv * 2.0 - 1.0;
    float r = length(p);
    if (seed == 0 || r < 0.00001) return uv;

    // Periodic Hermite interpolation joins adjacent sectors without cuts.
    // Angular displacement is independent of radius, so straight rays stay straight.
    const int count = 12;
    float sector = fract(atan(p.y, p.x) / TAU) * float(count);
    int i = int(floor(sector)) % count;
    float t = fract(sector);
    vec4 a = offsets(i);
    vec4 b = offsets((i + 1) % count);
    vec4 roll = mix(a, b, smoothstep(0.0, 1.0, t));
    float slope = t * (1.0 - t) * mix(a.y, -b.y, t);
    float angle = radians(angle_jitter) * roll.z + width_jitter * slope * TAU / float(count);
    vec2 dir = vec2(cos(angle), sin(angle));
    vec2 rotated = vec2(dot(p, dir), dot(p, vec2(-dir.y, dir.x)));

    // Move the original black-to-brown transition without recolouring edges
    // or stamping a second brush. Both the centre and the tips stay clean.
    float band = smoothstep(0.08, 0.36, r) * (1.0 - smoothstep(0.48, 0.76, r));
    float scale = 1.0 + roll.x * length_jitter + band * roll.w * transition_jitter;
    return 0.5 + 0.5 * rotated * scale;
}

void fragment() {
    COLOR = tint * texture(TEXTURE, brush_uv(UV));
}
