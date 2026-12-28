shader_type canvas_item;
render_mode unshaded;

uniform float charge : hint_range(0.0, 1.0) = 1.0;
uniform int segment_count : hint_range(1, 8) = 1;
uniform bool holding_furniture = false;
uniform vec3 full_color : source_color = vec3(0.26, 1.0, 0.36);
uniform vec3 empty_color : source_color = vec3(0.15, 0.25, 0.27);
uniform vec3 line_color : source_color = vec3(0.016, 0.071, 0.082);
uniform float plate_tint : hint_range(0.0, 1.0) = 0.34;

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	float aa = max(fwidth(r) * 0.5, 0.001);
	// 延续从正上方逆时针恢复。按距扇形两边的弧长抗锯齿，避免在十二点处留缝。
	float angle = r > 0.0001 ? atan(p.x, p.y) + PI : 0.0;
	float half_span = PI * charge;
	float d = abs(angle - half_span);
	float side = (half_span - min(d, TAU - d)) * r;
	float filled = charge <= 0.0 ? 0.0 : (charge >= 1.0 ? 1.0 : smoothstep(-aa, aa, side));

	float rim = smoothstep(0.12, 0.90, r);
	vec3 lit = mix(vec3(0.04, 0.57, 0.34), full_color, rim);
	vec3 base = mix(empty_color * (0.5 + 0.5 * rim), lit, filled);
	if (charge > 0.0 && charge < 1.0) {
		float front = abs(angle - charge * TAU) * r;
		base = mix(base, vec3(0.85, 1.0, 0.82), 0.90 * (1.0 - smoothstep(0.01, 0.065, front)));
	}

	// 只有多格时才画分隔线，每格的角宽对应一份可用充能。
	if (segment_count > 1) {
		float span = TAU / float(segment_count);
		float phase = mod(angle, span);
		float gap = min(phase, span - phase) * r;
		base = mix(line_color, base, smoothstep(0.048 - aa, 0.048 + aa, gap));
	}
	base = mix(base, line_color, smoothstep(0.945 - aa, 0.945 + aa, r));
	// 手持时内侧扇形只给不透明底盘着色，外沿始终保留清晰的充能对比。
	float inner_tint = plate_tint * (1.0 - 0.65 * smoothstep(0.0, 0.35, p.y));
	float tint = holding_furniture ? mix(inner_tint, 1.0, smoothstep(0.60, 0.745, r)) : 1.0;
	COLOR *= vec4(base, tint * (1.0 - smoothstep(0.99 - aa, 0.99 + aa, r)));
}
