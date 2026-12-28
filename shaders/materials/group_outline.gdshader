shader_type canvas_item;
render_mode unshaded;

// CanvasGroup 合并子节点后再描边，保留壳内动态材质。留白和清屏边距应覆盖描边宽度。
uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;
uniform vec4 outline_color : source_color = vec4(1.0);
uniform float outline_size : hint_range(0.0, 64.0, 0.25) = 4.0;
// 默认仍是固定像素、12 点采样。角色组件按需传入局部坐标到屏幕的两个基向量。
uniform vec4 outline_basis = vec4(1.0, 0.0, 0.0, 1.0);
uniform int outline_samples : hint_range(4, 16, 4) = 12;
uniform float outline_alpha_threshold : hint_range(0.0, 0.99, 0.01) = 0.0;
uniform bool outline_only = false;

void fragment() {
    vec4 base = textureLod(screen_texture, SCREEN_UV, 0.0);
    vec2 radius = SCREEN_PIXEL_SIZE * outline_size;
    float coverage = 0.0;
    if (outline_size > 0.0 && base.a < 1.0 && outline_color.a > 0.0) {
        mat2 basis = mat2(outline_basis.xy, outline_basis.zw);
        for (int i = 0; i < outline_samples; i++) {
            float angle = TAU * float(i) / float(outline_samples);
            vec2 offset = basis * vec2(cos(angle), sin(angle)) * radius;
            coverage = max(coverage, textureLod(screen_texture, SCREEN_UV + offset, 0.0).a);
        }
        // 只过滤描边来源，保留画面本身的透明度。
        if (outline_alpha_threshold > 0.0) {
            coverage = smoothstep(outline_alpha_threshold, 1.0, coverage);
        }
    }
    // 组纹理存储预乘颜色。将描边放在其后，再还原为普通透明度混合。
    float rim = coverage * (1.0 - base.a) * outline_color.a;
    if (outline_only) {
        COLOR *= vec4(outline_color.rgb, rim);
    } else {
        float alpha = base.a + rim;
        COLOR *= vec4((base.rgb + outline_color.rgb * rim) / max(alpha, 0.0001), alpha);
    }
}
