shader_type canvas_item;
render_mode unshaded;

uniform vec2 badge_size = vec2(48.0);
uniform float roughness : hint_range(0.0, 3.0) = 1.0;
uniform float seed = 0.0;

#include "res://shaders/ui/key_badge_shape.gdshaderinc"

void fragment() {
    // 固定的手绘起伏；不用 TIME，静止按键不会不停抖动或影响阅读。
    COLOR = vec4(vec3(1.0), key_badge_coverage(UV * badge_size, badge_size, roughness, seed));
}
