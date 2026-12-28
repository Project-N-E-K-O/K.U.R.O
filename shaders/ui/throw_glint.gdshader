shader_type canvas_item;
render_mode unshaded, blend_add;

#include "res://shaders/ui/core_glint.gdshaderinc"

uniform vec4 glint_color : source_color = vec4(0.84, 1.0, 0.91, 0.62);

void fragment() {
	vec2 mask = core_glint((UV - 0.5) * vec2(2.0, -2.0));
	COLOR *= vec4(glint_color.rgb, glint_color.a * (mask.x + 0.8 * mask.y));
}
