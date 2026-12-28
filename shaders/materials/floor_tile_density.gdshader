shader_type canvas_item;

// Source pixels (x, y, width, height). Zero size selects the whole texture.
uniform vec4 pattern_rect = vec4(0.0);
// Y offsets within the pattern. Pick two grout lines or symmetry axes.
uniform vec2 repeat_band_px = vec2(0.0);
uniform int extra_cycles : hint_range(0, 6) = 1;
uniform vec4 base_color : source_color = vec4(1.0);
uniform float contrast : hint_range(0.0, 1.0) = 1.0;
uniform bool smooth_grid = false;

varying vec4 tint;

void vertex() {
	tint = COLOR;
}

void fragment() {
	vec2 footprint = fwidth(UV);
	vec4 rect = pattern_rect;
	if (rect.zw == vec2(0.0)) {
		rect = vec4(0.0, 0.0, 1.0 / TEXTURE_PIXEL_SIZE);
	}
	vec2 p = UV / TEXTURE_PIXEL_SIZE - rect.xy;
	if (all(greaterThanEqual(p, vec2(0.0))) && all(lessThan(p, rect.zw))) {
		vec2 band = clamp(repeat_band_px, vec2(0.0), vec2(rect.w));
		float period = 2.0 * (band.y - band.x);
		vec2 uv = UV;
		if (period > 0.0 && extra_cycles > 0) {
			// Each forward/back pass returns to the same texel. Both edges stay fixed.
			float added = period * float(extra_cycles);
			float density = 1.0 + added / rect.w;
			footprint.y *= density;
			float y = p.y * density;
			float d = y - band.x;
			if (d >= added) {
				y -= added;
			} else if (d > 0.0) {
				y = band.x + period * (0.5 - abs(fract(d / period) - 0.5));
			}
			uv.y = (rect.y + y) * TEXTURE_PIXEL_SIZE.y;
		}
		vec4 tile;
		if (smooth_grid && any(greaterThan(footprint, TEXTURE_PIXEL_SIZE))) {
			// Four staggered samples keep fine grout visible on non-mipmapped floors.
			vec2 radius = max(footprint - TEXTURE_PIXEL_SIZE, vec2(0.0)) / 6.0;
			vec2 a = radius * vec2(3.0, 1.0);
			vec2 b = radius * vec2(-1.0, 3.0);
			tile = (texture(TEXTURE, uv + a) + texture(TEXTURE, uv - a)
				+ texture(TEXTURE, uv + b) + texture(TEXTURE, uv - b)) * 0.25;
		} else {
			tile = texture(TEXTURE, uv);
		}
		tile.rgb = mix(base_color.rgb, tile.rgb, contrast);
		COLOR = tile * tint;
	}
}
