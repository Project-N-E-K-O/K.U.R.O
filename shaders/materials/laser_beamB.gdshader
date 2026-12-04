shader_type canvas_item;
render_mode unshaded;

uniform int layer : hint_enum("Beam", "Coil Back", "Coil Front", "Spot") = 0;
uniform vec2 beam_size = vec2(1500.0, 104.0);
uniform float age = -1.0;
uniform float fade : hint_range(0.0, 1.0) = 1.0;
uniform vec4 core_color : source_color = vec4(0.08, 0.66, 0.26, 1.0);
uniform vec4 coil_color : source_color = vec4(0.76, 1.0, 0.22, 1.0);
uniform float core_width : hint_range(1.0, 500.0) = 24.0;
uniform float coil_width : hint_range(1.0, 100.0) = 6.0;
uniform float coil_radius : hint_range(0.0, 500.0) = 26.0;
uniform float coil_pitch : hint_range(20.0, 600.0) = 142.0;
uniform float coil_speed : hint_range(-12.0, 12.0) = 6.0;

float stroke(float distance_to_line, float radius) {
	float antialias = max(fwidth(distance_to_line) * 0.6, 0.6);
	return 1.0 - smoothstep(max(radius - antialias, 0.0), radius + antialias, distance_to_line);
}

vec4 draw_beam(float x, float y, float t) {
	float muzzle = smoothstep(0.0, 22.0, x);
	float tip = smoothstep(0.0, min(70.0, beam_size.x * 0.36), beam_size.x - x);
	float taper = mix(0.4, 1.0, muzzle) * mix(0.16, 1.0, tip);
	float cap = smoothstep(0.0, 4.0, x) * smoothstep(0.0, 5.0, beam_size.x - x);

	if (layer == 0) {
		float stream = 0.5 + 0.5 * sin(x * 0.037 - t * 90.0 + sin(x * 0.012 - t * 31.0));
		float width = core_width * taper * mix(0.34, 0.51, stream);
		float distance_to_axis = abs(y);
		float body = stroke(distance_to_axis, width);
		float hot_core = stroke(distance_to_axis, width * mix(0.22, 0.48, stream));
		float halo = exp(-pow(distance_to_axis / max(width * 2.4, 1.0), 2.0)) * mix(0.20, 0.42, stream);
		vec3 color = mix(core_color.rgb, vec3(1.0, 0.97, 0.86), hot_core * mix(0.69, 0.98, stream));
		return vec4(color, max(body, halo) * cap * fade * core_color.a);
	}

	// sin 是屏幕上的位置，cos 是同一圈螺旋的前后深度。
	float phase = TAU * (x / coil_pitch - t * coil_speed);
	float depth = cos(phase);
	float front = smoothstep(-0.18, 0.18, depth);
	float visibility = layer == 2 ? front : (1.0 - front) * 0.72;
	float radius = coil_radius * muzzle * tip;
	float coil_y = sin(phase) * radius;
	float slope = depth * radius * TAU / coil_pitch;
	float distance_to_strand = abs(y - coil_y) / sqrt(1.0 + slope * slope);
	float pulse = pow(0.5 + 0.5 * sin(x * 0.053 - t * 130.0), 4.0);
	float width = coil_width * taper * mix(0.35, 0.66, front);
	float strand = stroke(distance_to_strand, width);
	float halo = exp(-pow(distance_to_strand / max(width * 2.6, 1.0), 2.0)) * (0.18 + pulse * 0.22);
	vec3 back_color = mix(coil_color.rgb, core_color.rgb, 0.42) * 0.75;
	vec3 hot_color = mix(coil_color.rgb, vec3(1.0, 0.98, 0.79), 0.62 + pulse * 0.3);
	return vec4(mix(back_color, hot_color, front), max(strand, halo) * visibility * cap * fade * coil_color.a);
}

vec4 draw_spot(vec2 uv, float t) {
	vec2 p = (uv - 0.5) * 2.0;
	float pulse = 0.5 + 0.5 * sin(t * 94.0);
	float radius = length(p / vec2(1.0, mix(0.72, 0.92, pulse)));
	float edge = 1.0 - smoothstep(0.56, 0.98, radius);
	float halo = exp(-radius * radius * 6.5) * edge;
	float core = exp(-radius * radius * mix(51.0, 28.0, pulse));
	float flash = exp(-abs(p.y) * 39.0) * exp(-abs(p.x) * 6.0) * edge;
	vec3 color = mix(core_color.rgb, vec3(1.0, 0.96, 0.81), max(core, flash));
	return vec4(color, max(core, max(halo * 0.73, flash)) * fade);
}

void fragment() {
	vec4 tint = COLOR;
	float t = age < 0.0 ? TIME : age;
	COLOR = layer == 3
		? draw_spot(UV, t)
		: draw_beam(UV.x * beam_size.x, (UV.y - 0.5) * beam_size.y, t);
	COLOR *= tint;
}
