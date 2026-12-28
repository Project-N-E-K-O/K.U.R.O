shader_type canvas_item;
render_mode unshaded;

// 同一个局部坐标系贯穿底板、房间、图标与墙段。每张地图持有独立材质。
varying vec2 panel_pos;
varying vec4 tint;
uniform vec2 panel_size = vec2(290.0);
uniform float cell_size = 16.0;
uniform bool show_map = true;
uniform float pixel_irregularity : hint_range(0.0, 0.5, 0.01) = 0.15;
uniform float pixel_gap : hint_range(0.0, 0.35, 0.01) = 0.08;
uniform vec4 active_area;

// 由 Minimap 的 Frame 组统一提供。切角随内侧墨线宽度变化。
group_uniforms Frame;
uniform float frame_width = 18.6;
uniform float corner_radius = 1.06;
uniform float bevel_size = 0.65;
uniform float outline_width = 0.16;
uniform vec4 shell_color : source_color = vec4(.4314, .4824, .5569, 1.0);
uniform vec4 shadow_color : source_color = vec4(.2510, .2706, .3373, 1.0);
uniform vec4 outline_color : source_color = vec4(.0627, .0588, .0784, 1.0);
uniform float frame_irregularity = 0.04;

group_uniforms Glass;
uniform float backlight : hint_range(0.0, 0.5) = 0.14;
uniform float vignette : hint_range(0.0, 0.7) = 0.18;

group_uniforms Focus;
uniform vec4 bracket_ink : source_color = vec4(1.0, 0.92, 0.34, 1.0);
uniform float bracket_length : hint_range(0.1, 0.4) = 0.23;
uniform float bracket_width : hint_range(0.01, 0.1) = 0.065;
uniform float pulse_seconds : hint_range(0.2, 6.0) = 1.8;
uniform float pulse_depth : hint_range(0.0, 1.0) = 0.32;

group_uniforms Reveal;
uniform float scan_y = -1.0;
uniform vec4 scan_ink : source_color = vec4(0.95, 1.0, 0.44, 1.0);
uniform float scan_width : hint_range(0.5, 5.0, 0.1) = 1.6;
uniform float scan_trail : hint_range(0.0, 48.0, 1.0) = 16.0;

void vertex() {
    panel_pos = VERTEX;
    tint = COLOR;
}

// 正值在轮廓内。圆角外壳和切角内槽共用四边距离，适配长宽不同的地图。
float rounded_edge(vec2 gap, float radius) {
    vec2 v = vec2(radius) - gap;
    return radius - length(max(v, vec2(0.0))) - min(max(v.x, v.y), 0.0);
}

float chamfer_edge(vec2 gap, float inset, float bevel) {
    vec2 d = gap - inset;
    return min(min(d.x, d.y), (d.x + d.y - bevel) * .707107);
}

// 轮廓和笔压只随位置变化。内屏保持矩形，四角的墙段也完整保留。
vec4 paint_frame(vec2 p, vec2 uv, float width, float aa) {
    vec2 along = uv.yx;
    vec2 bend = sin(along * vec2(15.0, 17.0) + uv * 3.0);
    vec2 drag = sin(along * vec2(61.0, 77.0) + 2.0 * bend) * sin(along * 19.0 + uv * 7.0);
    vec2 offset = frame_irregularity * (.52 * bend + .36 * drag);
    vec2 a = p / width + offset;
    vec2 b = (panel_size - p) / width - offset;
    vec2 gap = min(a, b);
    float inset = max(.025, frame_irregularity);
    float outer = rounded_edge(gap - inset, corner_radius);
    float cover = smoothstep(-aa, aa, outer);

    // 两条墨线的宽度分别变化。切角随内线宽度收窄，避免在屏幕四角截断。
    float pressure = frame_irregularity * (.44 * (drag.x + drag.y) + .38 * (bend.x - bend.y));
    // 模仿停笔时留下的少量墨迹，宽度跟随框宽，缩小时自然淡出。
    vec2 pause = abs(uv.yx - mix(vec2(.33, .76), vec2(.69, .23), uv)) * panel_size.yx / width;
    float dab = frame_irregularity * max(0.0, 1.0 - min(pause.x, pause.y) * 6.0);
    float stroke = max(.035, outline_width + pressure) + 4.5 * dab;
    float inner_width = max(.035, .88 * outline_width - .45 * pressure);
    float inner = chamfer_edge(gap, 1.0 - inner_width, bevel_size * inner_width);
    float fill = smoothstep(-aa, aa, min(outer - stroke, -inner));

    // 同一轮廓向左上偏移，右下露出整块阴影。平滑过渡只用于边缘抗锯齿。
    vec2 face_gap = min(a, b - vec2(.14, .24));
    float face = rounded_edge(face_gap - inset, corner_radius) - outline_width - .5 * pressure;
    vec3 shell = mix(shadow_color.rgb, shell_color.rgb, smoothstep(-aa, aa, face));
    vec3 ink = mix(outline_color.rgb, shell, fill);
    // 破解时顶点色来自液晶底色，不能用它给壳体染色。
    return vec4(ink * (show_map ? tint.rgb : vec3(1.0)), cover * tint.a);
}

// 随机值只由点阵坐标决定。四个角共用偏移量，边界两侧始终贴合。
vec3 grain_seed(vec2 pos) {
    vec3 h = fract(vec3(pos.xyx) * vec3(.1031, .11369, .13787));
    h += dot(h, h.yzx + 19.19);
    return fract((h.xxy + h.yxx) * h.zyx);
}

vec2 grain_shift(vec2 pos) {
    vec2 base = floor(pos);
    vec2 t = fract(pos);
    return mix(mix(grain_seed(base).xy, grain_seed(base + vec2(1, 0)).xy, t.x),
               mix(grain_seed(base + vec2(0, 1)).xy, grain_seed(base + vec2(1)).xy, t.x), t.y) - .5;
}

void fragment() {
    vec2 p = panel_pos;
    vec2 uv = p / panel_size;
    vec2 inset = min(p, panel_size - p);
    float rim = max(0.1, frame_width);
    vec2 resolution = show_map ? 1.0 / TEXTURE_PIXEL_SIZE : (panel_size - 2.0 * rim) / 2.0;
    vec2 pos = (p - rim) / (panel_size - 2.0 * rim) * resolution;
    vec2 footprint = fwidth(pos);
    float density = max(footprint.x, footprint.y);
    float detail = 1.0 - smoothstep(.33, .78, density);

    float frame_aa = min(.19, .55 * max(fwidth(p.x), fwidth(p.y)) / rim);
    if (min(inset.x, inset.y) < rim) {
        COLOR = paint_frame(p, uv, rim, frame_aa);
    } else {
        // 图标、房间、墙和焦点从同一个整数坐标取色。破解进度仍按原来的矢量布局绘制。
        float warp = pixel_irregularity * detail;
        vec2 point = pos + warp * grain_shift(pos + vec2(.26, .42));
        point = clamp(point, vec2(.001), resolution - .001);
        vec2 cell = floor(point);
        vec3 ink = COLOR.rgb;
        if (show_map) {
            vec4 sample_ink = texture(TEXTURE, (cell + .5) * TEXTURE_PIXEL_SIZE) * tint;
            ink = sample_ink.rgb;
            COLOR.a = sample_ink.a;
            vec2 corner = min(cell - active_area.xy, active_area.xy + active_area.zw - 1.0 - cell);
            if (min(corner.x, corner.y) >= 0.0 &&
                    min(corner.x, corner.y) < max(1.0, round(cell_size * bracket_width)) &&
                    max(corner.x, corner.y) < round(cell_size * bracket_length)) {
                float pulse = .5 + .5 * sin(TAU * TIME / pulse_seconds);
                ink = bracket_ink.rgb * tint.rgb * (1.0 - pulse_depth * pulse);
            }
        }

        vec3 seed = grain_seed(cell + vec2(87, 33)) - .5;
        vec2 local = fract(point) - .5;
        local += warp * seed.z * vec2(local.y, -local.x);
        float radius = warp * .65;
        vec2 d = abs(local) - (.5 - radius - .5 * pixel_gap);
        float dist = min(max(d.x, d.y), 0.) + length(max(d, vec2(0.))) - radius;
        float aa = clamp(density * .64, .012, .22);
        float gap = smoothstep(-aa, aa, dist) * smoothstep(0., .05, pixel_gap);
        vec2 center = 2.0 * uv - 1.0;
        float light = 1.0 + backlight * (1.0 - length(center + vec2(.23, .34)));
        light -= vignette * smoothstep(.55, 1.45, length(center));
        float grain = seed.y * warp * .82 - gap * .19 * detail;
        ink *= light * (.96 + grain * mix(1., .70, smoothstep(.4, .73, max(ink.r, ink.g))));
        // 在屏内最后叠加一次亮线和向上的余辉，切角与边框保持原样。
        if (scan_y >= 0.0) {
            float d = scan_y - p.y;
            float core = 1.0 - smoothstep(scan_width * 0.5, scan_width * 0.5 + 0.65, abs(d));
            float trail = 1.0 - smoothstep(0.0, max(0.01, scan_trail), abs(d));
            float glow = trail * mix(0.07, 0.32, step(0.0, d));
            ink = mix(ink, scan_ink.rgb, max(core, glow) * scan_ink.a);
        }
        COLOR.rgb = ink;
    }
}
