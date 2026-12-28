// 只读实际动画的透明度。矩形以当前渲染目标的像素为单位，空矩形表示没有前景遮挡。
uniform sampler2D foreground_a : repeat_disable, filter_linear;
uniform sampler2D foreground_b : repeat_disable, filter_linear;
uniform vec4 foreground_a_rect = vec4(0.0);
uniform vec4 foreground_b_rect = vec4(0.0);

float silhouette_alpha(sampler2D silhouette, vec4 rect, vec2 pixel) {
    vec2 p = pixel - rect.xy;
    if (p.x < 0.0 || p.y < 0.0 || p.x >= rect.z || p.y >= rect.w) return 0.0;
    return textureLod(silhouette, p / rect.zw, 0.0).a;
}

vec2 foreground_alpha(vec2 pixel) {
    return vec2(silhouette_alpha(foreground_a, foreground_a_rect, pixel),
                silhouette_alpha(foreground_b, foreground_b_rect, pixel));
}

// 纹理只存索引和插值，落点保留浮点精度。仅有半透明物件时才采样第二层。
uniform bool has_receivers = false;
uniform sampler2D receiver_map : repeat_disable, filter_nearest;
uniform bool has_fading_receivers = false;
uniform sampler2D fade_map : repeat_disable, filter_nearest;
uniform vec4 receiver_feet[64];
uniform vec2 receiver_params[64]; // x 为软边补偿，y 为精灵含父级的实际不透明度。

vec4 decode_receiver(vec4 id, vec2 silhouettes, inout vec2 actors, out float opacity) {
    float order = round(id.b * 3.0);
    vec2 in_front = vec2(mod(order, 2.0), step(2.0, order));
    vec2 nearer_actors = silhouettes * (vec2(1.0) - in_front);
    int index = min(63, int(round(id.r * 255.0)));
    vec2 params = receiver_params[index];
    opacity = params.y;
    float visible = opacity * (1.0 - nearer_actors.x) * (1.0 - nearer_actors.y);
    actors *= vec2(1.0) - opacity * in_front;
    vec4 feet = receiver_feet[index];
    return vec4(mix(feet.xy, feet.zw, id.g), visible, params.x);
}

vec4 visible_receiver(vec2 screen_uv, inout vec2 actors, out vec4 overlay) {
    overlay = vec4(0.0);
    if (!has_receivers) return vec4(0.0);
    vec2 silhouettes = actors;
    vec4 id = textureLod(receiver_map, screen_uv, 0.0);
    vec4 item = vec4(0.0);
    float opacity;
    if (id.a > 0.0) item = decode_receiver(id, silhouettes, actors, opacity);
    if (has_fading_receivers) {
        vec4 top = textureLod(fade_map, screen_uv, 0.0);
        // 两层使用同一份排序。被实物挡住的半透明层不参与合成。
        if (top.a > 0.0 && (id.a == 0.0 || top.r > id.r)) {
            overlay = decode_receiver(top, silhouettes, actors, opacity);
            item.z *= 1.0 - opacity;
        }
    }
    return item;
}

// x 是入圈的可见部分，y 是挡在灯前的可见部分。
vec2 receiver_role(vec4 item, vec2 center, float radius, float feather, vec4 axes) {
    if (item.z <= 0.0) return vec2(0.0);
    vec2 d = item.xy - center;
    vec2 local = vec2(dot(d, axes.xy), dot(d, axes.zw));
    // 家具按落点扫入软边的程度渐亮，避免整棵树跳亮，或连接带被齐切。
    float fade = max(feather, 0.0001);
    // 在原半亮位置两侧等量拓宽，避免移动分界或把整根柱子调暗。
    float mid = radius - 0.5 * fade;
    float half_width = min(mid, 0.5 * fade * max(1.0, item.w));
    float illuminated = 1.0 - smoothstep(mid - half_width, mid + half_width, length(local));
    float front = smoothstep(-fade, fade, local.y);
    return item.z * vec2(illuminated, front * (1.0 - illuminated));
}
