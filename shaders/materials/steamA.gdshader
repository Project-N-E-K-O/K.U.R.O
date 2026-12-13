shader_type canvas_item;
render_mode blend_mix, unshaded;

group_uniforms Look;
// Steam colour; alpha scales the overall opacity.
uniform vec4 steam_color : source_color = vec4(0.96, 0.95, 0.93, 1.0);
// Warm tint near the stones (alpha = strength). Set alpha to 0 to disable.
uniform vec4 glow_color : source_color = vec4(1.0, 0.62, 0.35, 0.35);
// Overall amount of steam, 0 = none, 1 = thick.
uniform float density : hint_range(0.0, 1.0, 0.01) = 0.6;
// Edge softness of the swirls. Low = wispy, high = soft and milky.
uniform float softness : hint_range(0.05, 1.0, 0.01) = 0.3;

group_uniforms Motion;
// How fast the steam rises (noise scroll speed).
uniform float rise_speed : hint_range(0.0, 3.0, 0.01) = 0.55;
// Strength of the swirling (domain warp).
uniform float turbulence : hint_range(0.0, 2.0, 0.01) = 0.85;
// Side-to-side sway of the plume.
uniform float sway : hint_range(0.0, 0.5, 0.005) = 0.08;
// Constant sideways drift, e.g. a draught from the door (negative = left).
uniform float wind : hint_range(-1.0, 1.0, 0.01) = 0.0;
// Pulses per second of extra steam ("water on the stones"). 0 = steady.
uniform float puff_rate : hint_range(0.0, 2.0, 0.01) = 0.25;

group_uniforms Shape;
// Where the steam starts, in UV of this CanvasItem (0,0 top-left; 1,1 bottom-right).
uniform vec2 source_position = vec2(0.5, 0.88);
// Width of the plume at the stones (in UV units of the rect height).
uniform float source_width : hint_range(0.01, 1.0, 0.005) = 0.16;
// How much wider the plume gets on the way up.
uniform float spread : hint_range(0.0, 2.0, 0.01) = 0.4;
// Plume height as a fraction of the rect height.
uniform float plume_height : hint_range(0.1, 1.5, 0.01) = 0.85;
// How quickly the steam thins out with height. 0 = never.
uniform float dissipation : hint_range(0.0, 1.0, 0.01) = 0.6;
// Size of the swirls. Higher = smaller, busier detail.
uniform float noise_scale : hint_range(0.5, 12.0, 0.1) = 3.2;
// Width / height of the rect, so swirls stay round. Set it from a script, or
// leave 0 to work it out from the canvas pixel size (correct for full-screen rects).
uniform float aspect_ratio = 0.0;
// Change to get a different-looking plume with the same settings.
uniform float seed = 0.0;

// --- noise --------------------------------------------------------------
float hash12(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

// Smooth value noise in 0..1.
float value_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	float a = hash12(i);
	float b = hash12(i + vec2(1.0, 0.0));
	float c = hash12(i + vec2(0.0, 1.0));
	float d = hash12(i + vec2(1.0, 1.0));
	return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

// Fractal Brownian motion: 5 octaves, rotated between octaves to hide the grid.
float fbm(vec2 p) {
	const mat2 rot = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
	float sum = 0.0;
	float amp = 0.5;
	for (int i = 0; i < 5; i++) {
		sum += amp * value_noise(p);
		p = rot * p * 2.03 + vec2(17.1, 9.2);
		amp *= 0.5;
	}
	return sum / 0.96875; // normalise to about 0..1
}

void fragment() {
	float aspect = aspect_ratio > 0.0
		? aspect_ratio
		: SCREEN_PIXEL_SIZE.y / max(SCREEN_PIXEL_SIZE.x, 1e-6);
	float t = TIME;

	// 0 at the stones, 1 at the top of the plume.
	float h = (source_position.y - UV.y) / plume_height;
	float hc = clamp(h, 0.0, 1.0);

	// Horizontal offset from the plume axis, in units of rect height.
	float x = (UV.x - source_position.x) * aspect;
	// Sway grows with height; wind bends the plume like a draught.
	x -= sway * sin(hc * 3.4 - t * 0.6 + seed) * hc;
	x -= wind * hc * hc * 0.6;

	// Rising, swirling noise. y grows upward and scrolls with time.
	vec2 q = vec2(x, hc * plume_height) * noise_scale;
	q.y -= t * rise_speed * noise_scale * 0.35;
	q += seed * vec2(13.7, 7.3);
	vec2 warp = vec2(fbm(q + vec2(0.0, t * 0.15)), fbm(q + vec2(5.2, 1.3) - vec2(t * 0.1, 0.0)));
	float n = fbm(q + turbulence * (warp - 0.5) * 2.0);

	// Plume envelope: wider with height, soft fade-in at the stones and out at the top.
	float width = source_width + spread * hc;
	float across = exp(-pow(x / max(width, 1e-4), 2.0) * 1.3);
	float along = smoothstep(-0.02, 0.10, h) * (1.0 - smoothstep(0.55, 1.0, h));

	// Puffs: bands of extra steam that travel upward with the plume
	// (0 = normal, 1 = a fresh puff passing through this height).
	float puff = 0.0;
	if (puff_rate > 0.0) {
		float phase = fract(hc * 1.3 - t * puff_rate);
		puff = smoothstep(0.0, 0.2, phase) * (1.0 - smoothstep(0.2, 0.85, phase));
	}

	// The noise decides where the swirls are; the envelope decides how much
	// of them is visible. Near the stones and inside a puff the threshold is
	// lower (thicker steam); higher up it rises, so the steam breaks into thin
	// wisps before it disappears.
	float envelope = across * along;
	float lo = mix(0.62, 0.22, density)
			- 0.12 * (1.0 - hc)
			- 0.12 * puff
			+ dissipation * 0.3 * hc;
	float alpha = smoothstep(lo, lo + softness, n) * envelope;
	alpha *= mix(0.5, 0.95, density);
	// Finer swirls inside the steam so thick parts are not flat.
	alpha *= 0.55 + 0.45 * fbm(q * 2.3 + warp * 3.0 - vec2(0.0, t * rise_speed));

	// Warm glow from the stones, strongest at the base.
	vec3 col = steam_color.rgb;
	float glow = glow_color.a * (1.0 - smoothstep(0.0, 0.35, hc));
	col = mix(col, col * glow_color.rgb, glow);

	COLOR = vec4(col, clamp(alpha, 0.0, 1.0) * steam_color.a);
}
