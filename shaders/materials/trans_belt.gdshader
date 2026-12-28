shader_type canvas_item;

// 贴图中的带面范围。保留静止的前沿、两侧金属轨和原有高光。
uniform vec4 surface_rect;
uniform vec4 flow = vec4(0.0, 1.0, 0.0, 192.0);
uniform float seam_width = 3.5;
uniform vec4 seam_color : source_color = vec4(0.0, 0.0, 0.0, 0.53);
uniform float highlight_width = 2.25;
uniform vec4 highlight_color : source_color = vec4(1.0, 1.0, 1.0, 0.08);

void fragment() {
	vec2 p = UV / TEXTURE_PIXEL_SIZE - surface_rect.xy;
	vec2 edge = min(p, surface_rect.zw - p);
	float fade = smoothstep(0.0, 16.0, min(edge.x, edge.y));
	p -= surface_rect.zw * 0.5;
	float along = dot(p, flow.xy) - flow.z;
	// 每个滚动周期包含两条深色接缝，两侧的窄高光随接缝同步移动。
	float seam = abs(mod(along, flow.w * 0.5) - flow.w * 0.25);
	float half_width = max(seam_width * 0.5, 0.0);
	float soft = min(0.75, half_width);
	float line = 1.0 - smoothstep(half_width - soft, half_width + max(soft, 0.001), seam);
	float width = max(highlight_width, 0.001);
	float peak = half_width + width;
	float light = smoothstep(peak - width * 10.0 / 9.0, peak, seam)
		- smoothstep(peak, peak + width * 8.0 / 9.0, seam);
	COLOR.rgb = mix(COLOR.rgb, seam_color.rgb, seam_width > 0.0 ? fade * line * seam_color.a : 0.0);
	COLOR.rgb = mix(COLOR.rgb, highlight_color.rgb, highlight_width > 0.0 ? fade * light * highlight_color.a : 0.0);
}
