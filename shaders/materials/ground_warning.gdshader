shader_type canvas_item;
render_mode unshaded;

#include "ground_warning.gdshaderinc"

void fragment() {
    COLOR = warning_paint(COLOR, frame.xy + UV * frame.zw, 0.0);
}
