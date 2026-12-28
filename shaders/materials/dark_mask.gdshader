shader_type canvas_item;
render_mode unshaded;

#include "foreground_silhouette.gdshaderinc"

// 光心在暗幕局部坐标中。每盏灯的逆变换把椭圆还原为圆，软边与轮廓使用同一个纵深比例。

uniform vec4 dark_color : source_color = vec4(0.0, 0.0, 0.0, 0.85);
// 线性数据图。尺寸为零时跳过采样，沿用纯动态灯光。
uniform sampler2D ambient_map : repeat_disable, filter_linear;
uniform vec2 ambient_size = vec2(0.0);
uniform int light_count = 0;
uniform vec2 light_positions[16];
uniform float light_radii[16];
// 每盏灯独立的边缘柔化宽度（两段式开灯：预热段用预热软度，全亮段过渡到全亮软度）
uniform float light_softness[16];
uniform vec4 light_bases[16];
uniform vec4 light_tints[16];
// 直接使用材质的场景可省略整组参数，默认所有灯的强度为 1。
uniform bool use_light_intensities = false;
uniform float light_intensities[16];
uniform vec2 light_blockers[16];
// xy 为展开纵深后的右侧切线外法线，zw 为这盏灯对两名角色的受光强度。
uniform vec4 light_cones[16];
// 瞬时光源独立于常驻灯，xy 为光心，z 为半径，w 为本帧亮度。
uniform int flash_count = 0;
uniform vec4 flashes[16];
uniform vec4 flash_bases[16];
uniform vec2 flash_blockers[16];
uniform vec4 flash_tint : source_color = vec4(0.);
uniform float cover_opacity : hint_range(0., 1.) = 1.;

varying vec2 local_pos;

void vertex() {
    // vertex 阶段的 VERTEX 是可靠的局部坐标（相对节点原点）；fragment 不能直接用 VERTEX，经 varying 传递。
    local_pos = VERTEX;
}

void fragment() {
    float lit = 0.0;
    vec4 tint = vec4(0.0);
    vec2 foreground = foreground_alpha(FRAGCOORD.xy);
    vec4 overlay;
    vec4 item = visible_receiver(SCREEN_UV, foreground, overlay);
    for (int i = 0; i < light_count; i++) {
        float reach = light_radii[i];
        if (reach <= 0.0) continue;
        vec2 delta = local_pos - light_positions[i];
        vec4 inv = light_bases[i];
        // 未配置投影的旧材质仍按正圆显示。
        if (inv == vec4(0.0)) inv = vec4(1., 0., 0., 1.);
        vec2 p = vec2(dot(delta, inv.xy), dot(delta, inv.zw));
        float dist = length(p);
        float fade = max(light_softness[i], 0.0001);
        float ground = 1.0 - smoothstep(reach - fade, reach, dist);
        // 只在入圈角色的不透明处延伸亮区。切点以上沿锥边计算，前弧仍取椭圆，软边连续。
        vec4 cone = light_cones[i];
        vec2 receivers = foreground * cone.zw;
        vec2 blocked = foreground * light_blockers[i];
        float clear = (1.0 - blocked.x) * (1.0 - blocked.y);
        float coverage = max(receivers.x, receivers.y) * clear;
        if ((item.z > 0.0 || overlay.z > 0.0) && cone.x > 0.0) {
            vec2 role = receiver_role(item, light_positions[i], reach, fade, inv)
                      + receiver_role(overlay, light_positions[i], reach, fade, inv);
            coverage += role.x;
            clear -= role.y;
        }
        // 各层按可见面积合成。地面和锥面共用一份遮挡，切点处不会重复压暗。
        float strength = ground * max(clear, 0.0);
        if (coverage > 0.0 && p.y < cone.y * dist) {
            float side = dot(vec2(abs(p.x), p.y), cone.xy);
            float body = 1.0 - smoothstep(reach - fade, reach, side);
            strength += (body - ground) * min(coverage, 1.0);
        }
        if (use_light_intensities) {
            strength = clamp(strength * light_intensities[i], 0.0, 1.0);
        }
        // 只取最亮一盏，避免重叠处越叠越暗。
        if (strength > lit) {
            lit = strength;
            tint = light_tints[i];
        }
    }
    float light = tint.a * lit;
    if (ambient_size.x > 0.0) {
        vec4 field = textureLod(ambient_map, local_pos / ambient_size, 0.0);
        // 同亮度时保留动态光。静态灯色的最大通道为 1，预乘后的峰值即着色权重。
        if (field.a > lit) {
            lit = field.a;
            light = max(field.r, max(field.g, field.b));
            tint.rgb = field.rgb / max(light, 0.0001);
        }
    }
    float pulse = 0.0;
    for (int i = 0; i < flash_count; i++) {
        vec4 source = flashes[i];
        vec2 delta = local_pos - source.xy;
        vec4 inv = flash_bases[i];
        float dist = length(vec2(dot(delta, inv.xy), dot(delta, inv.zw))) / source.z;
        vec2 blocked = foreground * flash_blockers[i];
        float strength = source.w * (1.0 - smoothstep(0.14, 1.0, dist));
        pulse = max(pulse, strength * (1.0 - blocked.x) * (1.0 - blocked.y));
    }
    // 先透出原场景，再叠加暖光。重叠爆炸取最强值，落在已点亮处也能看见闪光。
    float shade = dark_color.a * (1.0 - max(lit, pulse));
    float alpha = shade * (1.0 - light) + light;
    vec3 rgb = mix(dark_color.rgb, tint.rgb, light / max(alpha, 0.0001));
    float warm = flash_tint.a * pulse;
    alpha = alpha * (1.0 - warm) + warm;
    COLOR = vec4(mix(rgb, flash_tint.rgb, warm / max(alpha, 0.0001)), alpha * cover_opacity);
}
