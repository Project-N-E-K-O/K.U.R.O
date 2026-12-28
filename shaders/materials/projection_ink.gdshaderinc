// xy 是分帧笔触，zw 是连续的投影微闪。由实例推进时间，暂停时保留当前帧。
uniform vec4 projection_motion = vec4(0.0);

void vertex() {
    if (UV.y < -0.5) {
        // 在笔带已有的抗锯齿余量内移动笔芯。沿局部空间取样，线条随投影平移。
        vec2 p = VERTEX * 0.027;
        vec2 long_stroke = sin(vec2(p.x + 0.73 * p.y, p.y - 0.62 * p.x));
        vec2 grain = sin(vec2(2.73 * p.x - p.y, 3.17 * p.y + p.x));
        vec2 ink = projection_motion.xy;
        UV.x -= dot(ink, 0.52 * long_stroke + 0.18 * grain);
        // 保留零宽断笔。线宽变化最多占一小部分边缘余量。
        float half_width = max(0.0, -1.0 - UV.y);
        UV.y -= min(half_width, 2.0) * dot(ink, grain.yx) * 0.085;
    }
}

vec4 projection_ink(vec4 color, vec2 uv, vec3 rim) {
    if (uv.y < -0.5) {
        float radius = max(0., -1. - uv.y);
        float aa = max(.01, .55 * length(vec2(dFdx(uv.x), dFdy(uv.x))));
        float edge = abs(uv.x) - radius;
        float shadow = smoothstep(-aa, aa, edge + min(1.65, radius * .38));
        color.rgb = mix(color.rgb, color.rgb * rim, shadow);
        color.a *= (1. - smoothstep(-aa, aa, edge)) * min(1., radius / aa);
    } else if (uv.y > 1.5 && uv.x > 0.0) {
        // 沿光锥滚动的柔和明暗带，在椭圆上缘前完全衰减。
        float h = uv.x;
        float phase = h * 8.0 + 0.38 * sin(h * 21.0);
        float pulse = dot(projection_motion.zw, vec2(sin(phase), cos(phase)));
        color.a *= 1.0 + smoothstep(0.0, 0.54, h) * pulse;
    }
    return color;
}
