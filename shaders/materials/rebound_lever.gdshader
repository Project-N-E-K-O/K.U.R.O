shader_type canvas_item;

uniform bool active_window = false;
uniform vec4 outline_color : source_color = vec4(1.0);
uniform vec2 outline_size = vec2(0.0);

void fragment() {
    vec4 paint = COLOR;
    if (active_window) {
        // 激活时点亮底座的金色灯条。
        float gold = smoothstep(0.22, 0.45, paint.g - paint.b);
        paint.rgb = mix(paint.rgb, vec3(0.38, 1.0, 0.87) * paint.r, gold);
    }
    if (outline_color.a > 0.0 && outline_size.x > 0.0 && paint.a < 1.0) {
        float coverage = 0.0;
        for (int i = 0; i < 12; i++) {
            float angle = TAU * float(i) / 12.0;
            vec2 offset = vec2(cos(angle), sin(angle)) * outline_size * TEXTURE_PIXEL_SIZE;
            coverage = max(coverage, texture(TEXTURE, UV + offset).a);
        }
        float rim = coverage * outline_color.a * (1.0 - paint.a);
        paint.rgb = (paint.rgb * paint.a + outline_color.rgb * rim) / max(paint.a + rim, 0.0001);
        paint.a += rim;
    }
    COLOR = paint;
}
