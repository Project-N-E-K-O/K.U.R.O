shader_type canvas_item;

#include "projection_ink.gdshaderinc"

void fragment() {
    COLOR = projection_ink(COLOR, UV, vec3(.16, .42, .35));
}
