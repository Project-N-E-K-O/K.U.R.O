shader_type canvas_item;
render_mode unshaded, blend_disabled;

// RGB 存索引、两落点间的比例和排序。物件淡出系数单独存放，不能与下层索引混色。
uniform vec2 index_order;
uniform vec4 span;
varying float along;

void vertex() {
    along = dot(VERTEX - span.xy, span.zw);
}

void fragment() {
    if (COLOR.a < 0.5) discard;
    COLOR = vec4(index_order.x, clamp(along, 0.0, 1.0), index_order.y, 1.0);
}
