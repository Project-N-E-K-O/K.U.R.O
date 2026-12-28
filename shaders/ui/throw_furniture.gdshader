shader_type canvas_item;
render_mode unshaded;

uniform vec4 outline_color : source_color = vec4(0.94, 1.0, 0.96, 0.94);
uniform vec4 ink_color : source_color = vec4(0.025, 0.067, 0.078, 0.65);
uniform float outline_width : hint_range(0.0, 3.0, 0.1) = 1.0;
varying vec4 tint;

void vertex() {
	tint = COLOR;
}

// 原图可能贴边，给轮廓预留的矩形超出贴图时按透明处理。
vec4 sample_icon(sampler2D icon, vec2 uv) {
	vec2 inside = step(vec2(0.0), uv) * step(uv, vec2(1.0));
	vec4 c = texture(icon, uv);
	c.a *= inside.x * inside.y;
	return vec4(c.rgb * c.a, c.a);
}

void fragment() {
	// 家具原图无 mipmap，一个 HUD 像素有时覆盖上百个原图像素。
	vec2 pixel = fwidth(UV);
	vec4 fill = vec4(0.0);
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			fill += sample_icon(TEXTURE, UV + vec2(float(x), float(y)) * pixel / 3.0);
		}
	}
	fill /= 9.0;

	// 深色内缘勾出浅色家具，浅色外缘让深色家具在暗地面上仍能辨认。
	float outside = 0.0;
	float inside = 1.0;
	for (int i = 0; i < 8; i++) {
		float angle = float(i) * PI / 4.0;
		float a = sample_icon(TEXTURE, UV + vec2(cos(angle), sin(angle)) * pixel * outline_width).a;
		outside = max(outside, a);
		inside = min(inside, a);
	}
	float strength = min(1.0, outline_width);
	float rim = outside * outline_color.a * (1.0 - fill.a) * strength;
	vec3 color = mix(fill.rgb, ink_color.rgb * fill.a, (1.0 - inside) * ink_color.a * strength);
	float alpha = fill.a + rim;
	COLOR = vec4((color + outline_color.rgb * rim) / max(alpha, 0.00001), alpha) * tint;
}
