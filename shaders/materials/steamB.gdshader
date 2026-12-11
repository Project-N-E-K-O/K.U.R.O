shader_type canvas_item;
render_mode blend_mix, unshaded;

// Broad white heat waves with an open black brush stroke along the left edge.
// Procedural geometry: the sprite texture is only a canvas, not a steam image.
group_uniforms Look;
uniform vec4 steam_color : source_color = vec4(1.0, 0.995, 0.98, 1.0);
uniform vec4 ink_color : source_color = vec4(0.015, 0.012, 0.01, 1.0);
uniform float opacity : hint_range(0.0, 1.0, 0.01) = 0.95;
// Full brush width in source-texture pixels; the rounded ends use this too.
uniform float ink_width : hint_range(0.0, 24.0, 0.5) = 12.0;
uniform float line_roughness : hint_range(0.0, 1.0, 0.01) = 0.25;

group_uniforms Motion;
uniform float rise_speed : hint_range(0.0, 3.0, 0.01) = 0.55;
// Wave speed is cycles/second, independent of the group's upward movement.
uniform float wave_speed : hint_range(0.0, 1.5, 0.01) = 0.30;
uniform float wave_count : hint_range(0.5, 2.0, 0.05) = 1.05;
uniform float base_amplitude_ratio : hint_range(0.0, 1.0, 0.05) = 0.30;
uniform float secondary_wave_strength : hint_range(0.0, 0.3, 0.01) = 0.12;
uniform float sway : hint_range(0.0, 0.5, 0.005) = 0.08;
uniform float wind : hint_range(-1.0, 1.0, 0.01) = 0.0;
uniform float boil_fps : hint_range(0.0, 24.0, 1.0) = 10.0;
uniform float shape_jitter : hint_range(0.0, 0.015, 0.0005) = 0.0015;

group_uniforms Shape;
// One sprite is one group; all lines share birth, height and ascent.
uniform int wisp_count : hint_range(1, 20, 1) = 3;
uniform vec2 source_position = vec2(0.5, 0.88);
// Center-to-center spacing in canvas-height units; phase zero means parallel.
uniform float line_spacing : hint_range(0.03, 0.35, 0.005) = 0.14;
uniform float line_phase_offset : hint_range(-0.25, 0.25, 0.005) = 0.0;
uniform float spread : hint_range(0.0, 2.0, 0.01) = 0.4;
uniform float plume_height : hint_range(0.1, 1.0, 0.01) = 0.55;
// Full width of the white ribbon. Kept independent of its emission spacing.
uniform float ribbon_width : hint_range(0.02, 0.24, 0.005) = 0.12;
uniform float curl_amplitude : hint_range(0.0, 0.15, 0.005) = 0.055;
uniform float dissipation : hint_range(0.0, 1.0, 0.01) = 0.85;
// Zero uses local texture dimensions, rather than the viewport aspect.
uniform float aspect_ratio = 0.0;
uniform float seed = 0.0;

varying vec4 steam_modulate;

void vertex() {
    steam_modulate = COLOR;
}

float hash11(float p) {
    return fract(sin(p * 127.1 + 311.7) * 43758.5453);
}

// Returns the same centerline and its analytic tangent for BOTH paint and ink.
vec4 curve_frame(float u, float bottom, float height, float center_x,
        float amplitude, float phase, float drawing_time) {
    float wave_phase = TAU * (u * wave_count - TIME * wave_speed) + phase;
    float secondary_phase = wave_phase * 1.7 + phase * 0.6;
    float wave = sin(wave_phase) + secondary_wave_strength * sin(secondary_phase);
    float wave_derivative = TAU * wave_count * (cos(wave_phase)
        + secondary_wave_strength * 1.7 * cos(secondary_phase));
    float envelope = mix(base_amplitude_ratio, 1.0, u * u * (3.0 - 2.0 * u));
    float envelope_derivative = (1.0 - base_amplitude_ratio) * 6.0 * u * (1.0 - u);
    float irregular = sin(u * 31.0 + phase * 2.3 + drawing_time)
        + 0.35 * sin(u * 59.0 - phase + drawing_time * 0.7);
    float irregular_derivative = 31.0 * cos(u * 31.0 + phase * 2.3 + drawing_time)
        + 20.65 * cos(u * 59.0 - phase + drawing_time * 0.7);
    float bend = amplitude * envelope * wave + irregular * shape_jitter;
    float bend_derivative = amplitude * (envelope_derivative * wave + envelope * wave_derivative)
        + irregular_derivative * shape_jitter;
    return vec4(center_x + bend, bottom + u * height, bend_derivative, height);
}

// A continuous, tangent-corrected ribbon field. The endpoint blend keeps the
// caps round; unlike iterative nearest-point searches it cannot jump branches
// and leave holes in a thin moving ink stroke. No neighborhood noise sampling.
float ribbon_distance(vec2 p, vec4 frame, float endpoint_weight) {
    vec2 delta = p - frame.xy;
    float slope = frame.z / max(frame.w, 0.001);
    float across = delta.x / sqrt(1.0 + slope * slope * endpoint_weight);
    return length(vec2(across, delta.y));
}

void fragment() {
    float aspect = aspect_ratio > 0.0 ? aspect_ratio
        : TEXTURE_PIXEL_SIZE.y / max(TEXTURE_PIXEL_SIZE.x, 0.000001);
    vec2 p = vec2((UV.x - source_position.x) * aspect, source_position.y - UV.y);
    float flow = TIME * rise_speed;
    float drawing_time = boil_fps > 0.0
        ? floor(TIME * boil_fps) / boil_fps * max(rise_speed, wave_speed) : 0.0;
    vec3 combined_rgb = vec3(0.0);
    float combined_alpha = 0.0;

    // Group values do not depend on the line index: three waves remain a group.
    float key = seed * 5.73;
    float random = hash11(key + 0.37);
    float age = fract(flow * 0.30 + seed * 0.23);
    float life = smoothstep(0.015, 0.16, age)
        * (1.0 - smoothstep(mix(0.91, 0.72, dissipation), 1.0, age));
    float height = plume_height * mix(0.55, 0.68, random);
    float bottom = mix(-height * 0.45, plume_height - height * 0.45, age);
    float amplitude = curl_amplitude * mix(0.85, 1.15, random);
    float group_phase = mix(-1.3, -0.8, random) + key;
    float radius = ribbon_width * 0.5 * mix(0.90, 1.04, random);
    float drift = sway * 0.30 * sin(flow * 0.7 + key) * age + wind * age * 0.3;

    for (int i = 0; i < 20; i++) {
        if (i >= wisp_count) { break; }
        float column = float(i) - (float(wisp_count) - 1.0) * 0.5;
        float center_x = column * line_spacing * (1.0 + spread * age * 0.35) + drift;
        float phase = group_phase + column * line_phase_offset * TAU;

        float u = clamp((p.y - bottom) / max(height, 0.001), 0.0, 1.0);
        vec4 paint_frame = curve_frame(u, bottom, height, center_x, amplitude, phase, drawing_time);
        float cap_blend = smoothstep(0.0, 0.12, u) * (1.0 - smoothstep(0.88, 1.0, u));
        float paint_distance = ribbon_distance(p, paint_frame, cap_blend) - radius;

        // An open stroke along ONE edge, inset from both round white ends.
        // The other edge remains white, matching the supplied cartoon reference.
        float ink_center_x = center_x - radius * 0.88;
        float ink_u = clamp((p.y - bottom) / max(height, 0.001), 0.06, 0.94);
        vec4 ink_frame = curve_frame(ink_u, bottom, height, ink_center_x, amplitude, phase, drawing_time);
        float ink_cap_blend = smoothstep(0.06, 0.18, ink_u) * (1.0 - smoothstep(0.82, 0.94, ink_u));
        float pressure = 1.0 + sin(ink_u * 23.0 + key + float(i)) * line_roughness * 0.15;
        float ink_distance = ribbon_distance(p, ink_frame, ink_cap_blend)
            - ink_width * TEXTURE_PIXEL_SIZE.y * 0.5 * pressure;

        float aa = max(fwidth(paint_distance) * 0.8, TEXTURE_PIXEL_SIZE.y * 0.35);
        float white_alpha = (1.0 - smoothstep(-aa, aa, paint_distance)) * steam_color.a;
        float black_alpha = (1.0 - smoothstep(-aa, aa, ink_distance)) * ink_color.a;
        float alpha = black_alpha + white_alpha * (1.0 - black_alpha);
        vec3 premul = ink_color.rgb * black_alpha
            + steam_color.rgb * white_alpha * (1.0 - black_alpha);
        float emergence = smoothstep(-0.015, 0.045, p.y);
        alpha *= life * emergence;
        premul *= life * emergence;
        combined_rgb = premul + combined_rgb * (1.0 - alpha);
        combined_alpha = alpha + combined_alpha * (1.0 - alpha);
    }

    float bounds = smoothstep(0.0, 0.02, UV.x) * (1.0 - smoothstep(0.98, 1.0, UV.x))
        * smoothstep(0.0, 0.02, UV.y) * (1.0 - smoothstep(0.98, 1.0, UV.y));
    vec3 color = combined_rgb / max(combined_alpha, 0.00001);
    COLOR = vec4(color * steam_modulate.rgb,
        combined_alpha * opacity * bounds * steam_modulate.a);
}
