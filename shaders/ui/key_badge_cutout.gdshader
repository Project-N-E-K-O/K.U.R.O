shader_type canvas_item;
render_mode unshaded;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;
uniform vec4 plate_color : source_color = vec4(1.0);
uniform vec4 glyph_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
uniform float glyph_fill_alpha : hint_range(0.0, 1.0) = 0.39215686;
uniform vec2 badge_size = vec2(48.0);
uniform float roughness : hint_range(0.0, 3.0) = 1.0;
uniform float seed = 0.0;
varying vec2 ink_position;

#include "res://shaders/ui/key_badge_shape.gdshaderinc"

void vertex() { ink_position = VERTEX; }

void fragment() {
    // CanvasGroup 的白底/黑字分别对应底板和字形遮罩；字形可透底或使用独立填充颜色。
    // 保留底板和字形已有的抗锯齿覆盖率；屏幕像素扰动会在相机缩小时形成锯齿。
    vec4 mask = textureLod(screen_texture, SCREEN_UV, 0.0);
    if (mask.a > 0.0001) { mask.rgb /= mask.a; }
    float coverage = clamp(dot(mask.rgb, vec3(0.2126, 0.7152, 0.0722)), 0.0, 1.0);
    float plate_alpha = mask.a * coverage;
    float glyph_alpha = mask.a * (1.0 - coverage) * glyph_fill_alpha * glyph_color.a
        * key_badge_coverage(ink_position, badge_size, roughness, seed);
    float alpha = plate_alpha + glyph_alpha;
    // 两部分以预乘颜色相加，再还原为 straight alpha，保持抗锯齿交界处的颜色正确。
    vec3 color = (plate_color.rgb * plate_alpha + glyph_color.rgb * glyph_alpha) / max(alpha, 0.0001);
    COLOR *= vec4(color, alpha * plate_color.a);
}
