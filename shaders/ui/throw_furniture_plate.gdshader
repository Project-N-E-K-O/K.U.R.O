shader_type canvas_item;
render_mode unshaded;

// 用预览的 28 × 28 设计坐标，亮区对准家具，下沿托住 LV 文字。
uniform vec3 face_color : source_color = vec3(0.674, 0.811, 0.768);
uniform vec3 edge_color : source_color = vec3(0.346, 0.559, 0.514);
uniform vec3 tier_color : source_color = vec3(0.071, 0.212, 0.203);

void fragment() {
	vec2 xy = (UV - 0.5) * 28.0;
	float r = length(xy);
	float face = smoothstep(0.25, 1.0, length((xy + vec2(0.0, 4.0)) / vec2(15.0, 13.0)));
	vec3 base = mix(face_color, edge_color, face);
	base = mix(base, tier_color, smoothstep(-2.0, 5.5, xy.y));
	base *= 1.0 - 0.40 * smoothstep(10.5, 13.0, r);
	COLOR *= vec4(base, 1.0 - smoothstep(12.4, 13.4, r));
}
