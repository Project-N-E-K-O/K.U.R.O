shader_type canvas_item;

// 编辑器使用 TIME 预览运转。运行时由机身提供随暂停冻结的时间、马达开关、两个口的挤压量。
uniform vec4 drive = vec4(-1.0, 1.0, 0.0, 0.0);
// x、y 分别对应 A、B 口。0 出货，1 吞货。
uniform vec2 intake_ports = vec2(0.0);
uniform vec4 mouth_a = vec4(0.5, 1.0, 0.0, 1.0);
uniform vec4 mouth_b = vec4(1.0, 0.8, 1.0, 0.0);
uniform float vibration_px : hint_range(0.0, 16.0, 0.25) = 4.0;
uniform float vibration_hz : hint_range(0.0, 20.0, 0.25) = 8.0;
uniform float bulge_px : hint_range(0.0, 220.0, 1.0) = 180.0;
uniform float dispense_bulge_px : hint_range(0.0, 180.0, 1.0) = 115.0;
uniform float pinch : hint_range(0.0, 0.8, 0.01) = 0.48;
uniform float mouth_width : hint_range(0.2, 0.6, 0.01) = 0.38;

varying vec4 sprite_tint;
varying float padding;
varying vec2 pulse_px;

void vertex() {
    sprite_tint = COLOR;
    float t = (drive.x < 0.0 ? TIME : drive.x) * vibration_hz * TAU;
    vec2 shake = vec2(sin(t) + 0.32 * sin(t * 2.3), 0.65 * sin(t * 1.7));
    // 上盖振幅比底座大，底脚不离地。
    VERTEX += shake * vibration_px * drive.y * (1.0 - UV.y);
    pulse_px = drive.zw * mix(vec2(dispense_bulge_px), vec2(bulge_px), intake_ports);
    padding = max(abs(pulse_px.x), abs(pulse_px.y)) + 1.0;
    VERTEX += (UV * 2.0 - 1.0) * padding;
}

// 沿贴图接缝形成尖角，两侧用凹弧过渡。先还原纵向，再用原图行定位横向轮廓。
float corner(float y, float seam, float span) {
    float w = max(0.0, 1.0 - abs(y - seam) / span);
    return w * w;
}

// 正面机在指示灯上方张开，两侧门框向内弯。
vec2 front_mouth(vec2 uv, vec2 amount) {
    float x = uv.x - 0.5;
    float r = abs(x);
    float lift = amount.y * mix(0.23, 0.59, smoothstep(0.26, 0.59, r));
    float seam = 0.38 - lift;
    uv.y += lift * smoothstep(0.02, seam, uv.y) * (1.0 - smoothstep(seam, 0.61, uv.y));

    float spread = amount.x * corner(uv.y, 0.38, mouth_width * 0.88);
    float waist = smoothstep(0.48, 0.76, uv.y) * (1.0 - 0.45 * smoothstep(0.78, 0.96, uv.y));
    r -= spread * smoothstep(0.18, 0.44 + spread, r);
    float pull = clamp(amount.x * pinch * waist, -0.04, 0.13);
    float jamb = 0.34 - pull;
    r += pull * smoothstep(0.02, jamb, r) * (1.0 - smoothstep(jamb, 0.44, r));
    return vec2(0.5 + sign(x) * r, uv.y);
}

// 背面机从上盖顶边张嘴。两角高于中央，侧边到检测区中心时已收回，底缝以下不动。
vec2 rear_mouth(vec2 uv, vec2 opening, vec2 amount) {
    const float rim = 0.04;
    const float base = 0.38;
    float x = uv.x - opening.x;
    float flare = amount.x * 1.48;
    // 回弹时沿原来的顶边宽度平滑过渡，避免收窄的嘴角在细横缝上留下折痕。
    float across = clamp(abs(x) / (0.36 + max(flare, 0.0)), 0.0, 1.0);
    float bend = flare < 0.0 ? smoothstep(0.0, 1.0, across) : across * across;
    float lift = amount.y * (1.18 - 1.5 * pinch * (1.0 - bend));
    uv.y += lift * (1.0 - smoothstep(rim - lift, base, uv.y));

    // 按还原后的贴图行收窄，顶角外翻，向下快速过渡为凹弧。
    float row = max(uv.y, rim);
    float lip = corner(row, rim, mouth_width * 0.9);
    float taper = 1.0 - smoothstep(rim, base, row);
    float spread = flare * lip * lip * taper;
    uv.x -= sign(x) * spread * smoothstep(0.08, 0.36 + spread, abs(x));
    return uv;
}

// 侧翼上盖、肩缝与底边各有一个翻起的角。到中柱处衰减为零，左右口互不牵动。
vec2 side_mouth(vec2 uv, vec2 amount, float direction) {
    float depth = 0.5 - direction * (uv.x - 0.5);
    float wing = 1.0 - smoothstep(0.0, 0.255, depth);
    // 横缝在嘴角处转弯。左端微垂、右端上挑，折线跟随各自的张嘴幅度。
    float tip = 1.0 - smoothstep(-0.1, 0.1, depth);
    float curl = direction < 0.0 ? mix(0.07, -0.33, tip) : mix(0.49, 0.17, tip);
    float seam = 0.437 - amount.y * wing * curl;
    float lift = mix(0.5, curl, smoothstep(0.10, seam, uv.y));
    lift = mix(lift, -0.2, smoothstep(seam, 0.93, uv.y));
    uv.y += amount.y * wing * lift;

    float upper = corner(uv.y, 0.18, 0.15);
    float lip = corner(uv.y, 0.437, mouth_width * 0.6);
    float lower = corner(uv.y, 0.905, 0.17);
    float waist = 1.0 - smoothstep(0.0, 0.24, abs(uv.y - 0.68));
    float spread = amount.x * (0.62 * upper + lip + 0.41 * lower - pinch * 0.32 * waist);
    uv.x -= direction * spread * (1.0 - smoothstep(0.035 - spread, 0.255, depth));
    return uv;
}

// 出货时以生成点投影为中心向外鼓起，沿出口两边逐渐收紧。
vec2 dispense_offset(vec2 uv, vec4 mouth, vec2 amount) {
    vec2 n = mouth.zw;
    vec2 tangent = vec2(-n.y, n.x);
    vec2 relative = uv - mouth.xy;
    float across = dot(relative, tangent);
    float x = abs(across) / mouth_width;
    // 正、侧面按外沿算纵深。背面只鼓起高位出口上方的盖板。
    float depth = 0.5 - dot(uv - vec2(0.5), n);
    float reach = n.y < 0.0 ? 1.0 - smoothstep(-0.20, 0.16, relative.y)
                            : 1.0 - smoothstep(0.0, 0.58, depth);
    float center = 1.0 - smoothstep(0.0, 0.93, x);
    float shoulder = smoothstep(0.42, 1.0, x) * (1.0 - smoothstep(1.0, 1.6, x));
    float waist = n.y < 0.0 ? 1.0 - smoothstep(0.0, 0.16, abs(relative.y))
                            : 1.0 - smoothstep(0.0, 0.38, abs(depth - 0.27));
    vec2 push = n * (center - pinch * shoulder) * reach
        - tangent * (across * pinch * 1.8 * waist);
    return -push * amount;
}

vec2 port_offset(vec2 uv, vec4 mouth, float intake, vec2 amount) {
    if (intake == 0.0) return dispense_offset(uv, mouth, amount);
    if (mouth.z != 0.0) return side_mouth(uv, amount, mouth.z) - uv;
    if (mouth.w < 0.0) return rear_mouth(uv, mouth.xy, amount) - uv;
    return front_mouth(uv, amount) - uv;
}

void fragment() {
    vec2 uv = UV + (UV * 2.0 - 1.0) * padding * TEXTURE_PIXEL_SIZE;
    // 两口基于同一原始坐标计算，避免先处理的一侧改变另一侧的采样位置。
    vec2 source = uv;
    if (pulse_px.x != 0.0) source += port_offset(uv, mouth_a, intake_ports.x, pulse_px.x * TEXTURE_PIXEL_SIZE);
    if (pulse_px.y != 0.0) source += port_offset(uv, mouth_b, intake_ports.y, pulse_px.y * TEXTURE_PIXEL_SIZE);
    vec4 texel = texture(TEXTURE, clamp(source, vec2(0.0), vec2(1.0)));
    if (any(lessThan(source, vec2(0.0))) || any(greaterThan(source, vec2(1.0)))) texel.a = 0.0;
    COLOR = texel * sprite_tint;
}
