// 与 SearchlightProjection 共用笔锋、压暗边缘和抗锯齿。四边形 UV 始终为 0..1，
// 不使用投影的动态光锥或微闪。局部坐标固定笔触，移动、暂停时不漂移。
#include "projection_ink.gdshaderinc"

instance uniform vec4 area;        // 形状、半径、半角正弦和余弦
instance uniform vec4 frame;       // 局部绘制框
instance uniform vec4 path_points; // 折点、终点
instance uniform vec3 brush;       // 笔宽、手绘强度、底色浓度
instance uniform vec2 depth_ratio; // 扫过的红弧、固定外框的纵深比
instance uniform float charge = 0.0;
instance uniform float front_irregularity = 0.0;
uniform sampler2D pigment_noise : filter_linear, repeat_enable;

vec2 closest_stroke(vec2 p, vec2 segment) {
    float u = clamp(dot(p, segment) / max(dot(segment, segment), .001), 0.0, 1.0);
    return vec2(length(p - u * segment), length(segment) * u);
}

// 轮廓固定。内层由起点向外扫过一次，弧面前缘实、向内渐隐，蓄力末尾整层收淡。
vec4 warning_paint(vec4 tint, vec2 p, float source_x) {
    bool rect = area.x == 1.0;
    bool guide = area.x == 3.0;
    float w = brush.x;
    vec2 metric = vec2(1.0, 1.0 / max(depth_ratio.x, .1));
    vec2 outline = p / vec2(1.0, max(depth_ratio.y, .1));
    float edge = area.y - length(outline);
    float travel = area.y;
    float distance_out = length(p * metric);
    float corner = 0.0;
    float lateral = 1.0;

    if (rect) {
        vec2 sides = min(p - frame.xy, frame.xy + frame.zw - p);
        edge = min(sides.x, sides.y);
        corner = max(sides.x, sides.y);
        travel = max(.01, frame.z - source_x);
        vec2 ray = vec2(p.x - source_x, p.y) * metric;
        distance_out = length(ray);
        // 只向前展开。起点后方仍保留真实危险区底色。
        lateral = smoothstep(0.0, .24, ray.x / max(distance_out, .01));
    } else if (area.x == 0.0) {
        float side = outline.x * area.z - abs(outline.y) * area.w;
        corner = max(side, edge);
        edge = min(edge, side);
    } else if (guide) {
        // 折线端点已经是地面坐标。只按纵深换算走过的路程，不能偏移落点。
        vec2 second = path_points.zw - path_points.xy;
        vec2 a = closest_stroke(p, path_points.xy);
        vec2 b = closest_stroke(p - path_points.xy, second);
        float first = length(path_points.xy * metric);
        float last = length(second * metric);
        travel = max(.01, first + last);
        distance_out = a.x < b.x ? a.y * first / max(.01, length(path_points.xy))
            : first + b.y * last / max(.01, length(second));
        // 横向越靠近笔画边缘，进度越滞后，收成弧形笔锋。
        float offset = min(a.x, b.x);
        distance_out += offset * offset / (2.0 * w);
        edge = 1.8 * w - offset;
    }

    float aa = max(.01, .55 * fwidth(edge));
    float inside = smoothstep(-aa, aa, edge);
    float coord = dot(p, vec2(.013, .017));
    float long_bend = sin(coord + .7 * sin(coord * .32));
    float pressure = sin(.47 * coord) + .55 * sin(2.23 * coord) + .25 * sin(6.1 * coord);
    float ink = brush.y;
    float width = w * (1.0 + .34 * ink * pressure);
    float inset = w * (.92 + .43 * ink * long_bend);
    float d = edge - inset;
    // 外框、底色和扩散层共用一个色相，只改变明暗和透明度。
    const vec3 rim = vec3(.42);
    vec4 nib = projection_ink(vec4(tint.rgb, 1.0), vec2(d, -1.0 - width * .52), rim);
    float haze = 1.0 - smoothstep(0.0, 14.0 * w, edge);
    float pigment = brush.z * (.76 + .56 * haze);
    // 大起伏随扩散推进，细纹固定在地面坐标，外轮廓不参与变形。
    if (front_irregularity > 0.0) {
        float row = (p.y - frame.y) / max(1.0, frame.w) - .5;
        vec2 grain = texture(pigment_noise, p / max(1.0, frame.w * 1.6)).rg - .5;
        float crest = .8 * sin(-19.0 * row + .3 * sin(11.0 * row)) + .2 * sin(39.0 * row);
        float span_limit = min(frame.w * .1, travel * min(.34 * charge, .6 * (1.0 - charge)));
        distance_out -= span_limit * front_irregularity * (crest + .48 * grain.x);
        pigment *= 1.0 + front_irregularity * grain.y * 1.75;
    }
    float key = 1.0 - smoothstep(1.2 * w, 1.8 * w, edge);
    float alpha = max(pigment, key * .84);
    vec3 rgb = mix(tint.rgb, tint.rgb * rim, key);
    rgb = mix(rgb, nib.rgb, nib.a);
    alpha = max(alpha, nib.a);
    // 转角和弧面收笔处留有短的回锋。
    float tail = smoothstep(-.55, .75, long_bend) * (1.0 - smoothstep(.0, w * 42.0, corner));
    float retrace = 1.0 - smoothstep(.08 * w, .37 * w + aa, abs(d - w * (1.36 + .64 * long_bend)));
    float echo = ink * tail * retrace;
    rgb = mix(rgb, tint.rgb, echo);
    alpha = max(alpha, .95 * echo);

    // 扩散只由技能进度驱动。不读 TIME，停帧时轮廓、底色和笔迹完全一致。
    float behind = charge * travel - distance_out;
    float soft = max(.7 * fwidth(behind), .001);
    // 径向扩散按半径控制渐隐宽度，细描边也能看清扇面。
    float span = (rect || guide) ? clamp(52.0 * w, travel * .16, travel * .34) : travel * .34;
    float body = 1.0 - smoothstep(0.0, span, behind);
    float lip = 1.0 - smoothstep(w * .65, w * 2.9 + soft, behind);
    float coverage = smoothstep(-soft, soft, behind);
    float fade = smoothstep(0.0, .1, charge) * (1.0 - smoothstep(.80, 1.0, charge));
    float weight = lateral * coverage * fade * (.78 * body * body + .22 * lip);
    weight *= guide ? smoothstep(.35 * w, 1.1 * w, edge) : smoothstep(w * 1.4, w * 2.4, edge);
    rgb = mix(rgb, tint.rgb, weight);
    alpha = mix(alpha, 1.0, weight);
    return vec4(rgb, tint.a * inside * alpha);
}
