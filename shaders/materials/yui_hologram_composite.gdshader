shader_type canvas_item;
render_mode unshaded;

// 在 CanvasGroup 合成后处理完整人形，避免 Spine 各插槽的图集 UV 互相串色。
uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;
uniform vec4 outline_color : source_color = vec4(0.015, 0.045, 0.105, 1.0);
uniform float outline_size : hint_range(0.0, 16.0) = 4.0;
uniform vec4 scan_color : source_color = vec4(0.05, 0.91, 1.0, 1.0);
uniform vec4 red_echo : source_color = vec4(1.0, 0.025, 0.09, 1.0);
uniform vec4 blue_echo : source_color = vec4(0.05, 0.32, 1.0, 1.0);
uniform vec4 warning_color : source_color = vec4(0.55, 0.98, 1.0, 1.0);
uniform float warning_pulse : hint_range(0.0, 1.0) = 0.0;
uniform float reveal : hint_range(0.0, 1.0) = 1.0;
uniform float disruption : hint_range(0.0, 1.0) = 1.0;
uniform vec2 scan_limits = vec2(55.0, -1350.0);
uniform float beam_half_width = 470.0;
uniform float separation_px = 15.0;

varying vec2 local_pos;

void vertex() {
    local_pos = VERTEX;
}

// 组纹理已预乘透明度。描边与主体在红蓝分离前统一合成。
vec4 outlined(vec2 uv, vec2 texel, float pulse) {
    vec4 src = textureLod(screen_texture, uv, 0.0);
    float coverage = 0.0;
    if (src.a < 1.0 && outline_size > 0.0) {
        for (int i = 0; i < 12; i++) {
            float angle = TAU * float(i) / 12.0;
            vec2 offset = vec2(cos(angle), sin(angle)) * texel * outline_size;
            coverage = max(coverage, textureLod(screen_texture, uv + offset, 0.0).a);
        }
    }
    float rim = coverage * (1.0 - src.a) * outline_color.a;
    // 保留扫描纹理及明暗层次，描边随主体亮起但保持较深的色阶。
    vec3 lit = warning_color.rgb * (0.43 * src.a + 0.72 * src.g);
    src.rgb = mix(src.rgb, lit, pulse * 0.93);
    vec3 edge = mix(outline_color.rgb, warning_color.rgb * 0.31, pulse);
    return src + vec4(edge, 1.0) * rim;
}

void fragment() {
    vec2 uv = SCREEN_UV;
    float t = disruption;
    float kick = 1.0 - smoothstep(0.28, 1.0, t);
    vec2 shift = vec2(0.0);
    if (t < 1.0) {
        float split = kick * (0.8 + 0.2 * cos(t * TAU * 3.0));
        float row = floor(local_pos.y / 60.0);
        float jitter = fract(sin(row * 17.23 + floor(t * 7.0) * 7.51) * 251.19) - 0.5;
        shift.x = separation_px * SCREEN_PIXEL_SIZE.x * split;
        uv += shift * jitter * 0.65;
    }
    // 受击重影最强时降低预警着色，红蓝分离仍可辨认。
    float pulse = warning_pulse * warning_color.a * (1.0 - 0.85 * kick);
    vec4 body = outlined(uv, SCREEN_PIXEL_SIZE, pulse);
    float opacity = mix(COLOR.a, 0.92, pulse);

    if (t < 1.0) {
        // 短暂断像后恢复主体，两个带明暗细节的彩色残像从左右收拢。
        float signal = mix(0.06, 1.0, smoothstep(0.09, 0.37, t));
        signal *= 1.0 - 0.82 * (smoothstep(0.34, 0.41, t) - smoothstep(0.41, 0.52, t));
        vec4 left = textureLod(screen_texture, uv + shift, 0.0);
        vec4 right = textureLod(screen_texture, uv - shift, 0.0);
        vec3 echoes = red_echo.rgb * (0.48 * left.a + 0.65 * left.g)
                    + blue_echo.rgb * (0.48 * right.a + 0.65 * right.g);
        float echo_alpha = max(left.a, right.a) * kick;
        // 两个色像重叠时保留原有扫描纹理，避免中心过曝。
        float overlap = min(left.a, right.a);
        body.rgb = body.rgb * signal + echoes * kick * (1.0 - 0.44 * overlap);
        body.a = max(body.a * signal, echo_alpha);
        opacity = mix(opacity, 0.88, kick * smoothstep(0.08, 0.2, t));
        opacity *= 0.17 + 0.83 * smoothstep(0.04, 0.14, t);
    }

    if (reveal < 1.0) {
        float front = mix(scan_limits.x, scan_limits.y, reveal);
        float d = local_pos.y - front;
        float x = abs(local_pos.x) / max(beam_half_width, 1.0);
        float beam = (1.0 - smoothstep(0.72, 1.0, x))
            * smoothstep(0.0, 0.09, reveal) * (1.0 - smoothstep(0.9, 1.0, reveal));
        float core = 1.0 - smoothstep(2.0, 8.0, abs(d));
        float glow = exp(-abs(d) / 32.0);
        float wake = exp(-max(0.0, d) / 104.0);
        body *= smoothstep(-8.0, 0.0, d);
        body.rgb = mix(body.rgb, scan_color.rgb * body.a, wake * 0.78);
        float light = beam * (core + 0.55 * glow);
        body.rgb += mix(scan_color.rgb, vec3(1.0), core * 0.85) * light;
        body.a = max(body.a, min(1.0, light));
        opacity = mix(opacity, 1.0, min(1.0, light));
    }
    COLOR = vec4(COLOR.rgb * body.rgb / max(body.a, 0.0001), body.a * opacity);
}
