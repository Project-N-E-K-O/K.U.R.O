shader_type canvas_item;
render_mode unshaded;

#include "foreground_silhouette.gdshaderinc"
#include "projection_ink.gdshaderinc"

uniform vec2 lit_actors = vec2(0.0);
uniform vec4 receiver_spot;
uniform vec4 receiver_axes;

void fragment() {
    COLOR = projection_ink(COLOR, UV, vec3(.42, .16, .35));
    vec2 blocked = foreground_alpha(FRAGCOORD.xy);
    vec4 overlay;
    vec4 item = visible_receiver(SCREEN_UV, blocked, overlay);
    vec2 role = receiver_role(item, receiver_spot.xy, receiver_spot.z, receiver_spot.w, receiver_axes)
              + receiver_role(overlay, receiver_spot.xy, receiver_spot.z, receiver_spot.w, receiver_axes);
    float occlusion = role.y + (UV.y > 1.5 ? 0.0 : role.x);
    // 入圈后保留锥面透光，地面填色与描边仍在角色身后，避免红环横穿身体。
    if (UV.y > 1.5) blocked *= vec2(1.0) - lit_actors;
    COLOR.a *= max(0.0, (1.0 - blocked.x) * (1.0 - blocked.y) - occlusion);
}
