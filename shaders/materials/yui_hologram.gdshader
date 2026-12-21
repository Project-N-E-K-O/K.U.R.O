shader_type canvas_item;
render_mode unshaded;

uniform vec4 shadow_tint : source_color = vec4(0.025, 0.17, 0.39, 1.0);
uniform vec4 light_tint : source_color = vec4(0.42, 0.96, 1.0, 1.0);
uniform float line_spacing : hint_range(2.0, 12.0) = 4.0;
uniform float sweep_speed : hint_range(0.0, 2.0) = 0.32;

void fragment() {
    vec4 src = COLOR;
    float luma = dot(src.rgb, vec3(0.299, 0.587, 0.114));
    // Spine 使用图集 UV，按屏幕行绘制让不同插槽的扫描线连续。
    float y = FRAGCOORD.y;
    float line = 0.5 + 0.5 * cos(6.2831853 * (y / line_spacing + TIME * 0.45));
    float band = 1.0 - smoothstep(0.0, 0.055, abs(fract(y / 480.0 + TIME * sweep_speed) - 0.5));
    vec3 tint = mix(shadow_tint.rgb, light_tint.rgb, luma);
    COLOR = vec4(tint * (0.64 + 0.36 * line) + band * vec3(0.16, 0.35, 0.4), src.a);
}
