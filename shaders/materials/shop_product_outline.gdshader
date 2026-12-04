shader_type canvas_item;
render_mode blend_mix, unshaded;

uniform vec4 outline_color : source_color = vec4(0.22, 0.61, 1.0, 1.0);
uniform float outline_width : hint_range(0.0, 64.0, 0.5) = 6.0;
varying vec4 sprite_tint;

void vertex() {
	sprite_tint = COLOR;
	// 扩展绘制边界，完整贴边的图标也能向外描边，不修改素材本身。
	VERTEX += (UV * 2.0 - 1.0) * outline_width;
}

void fragment() {
	vec2 padding = TEXTURE_PIXEL_SIZE * outline_width;
	vec2 uv = UV * (vec2(1.0) + padding * 2.0) - padding;
	vec4 base = texture(TEXTURE, clamp(uv, vec2(0.0), vec2(1.0)));
	base.a *= step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
	float neighbors = 0.0;
	for (int i = 0; i < 8; i++) {
		float angle = float(i) * 0.7853981634;
		vec2 sample_uv = uv + vec2(cos(angle), sin(angle)) * padding;
		float inside = step(0.0, sample_uv.x) * step(sample_uv.x, 1.0) * step(0.0, sample_uv.y) * step(sample_uv.y, 1.0);
		neighbors = max(neighbors, texture(TEXTURE, clamp(sample_uv, vec2(0.0), vec2(1.0))).a * inside);
	}
	float border = smoothstep(0.05, 0.5, neighbors) * (1.0 - base.a) * outline_color.a;
	vec4 fill = base * sprite_tint;
	float alpha = fill.a + border * (1.0 - fill.a);
	vec3 rgb = (fill.rgb * fill.a + outline_color.rgb * border * (1.0 - fill.a)) / max(alpha, 0.00001);
	COLOR = vec4(rgb, alpha);
}
