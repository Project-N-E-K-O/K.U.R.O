shader_type canvas_item;

uniform sampler2D projection : source_color, filter_linear, repeat_disable;
uniform vec4 background : source_color = vec4(0.062745, 0.121569, 0.294118, 1.0);
uniform float speed : hint_range(0.0, 5.0) = 1.0;
// Energy covers 160 of the 256 units occupied by the full shell artwork.
uniform float shell_uv_scale : hint_range(0.0, 1.0) = 0.625;

void fragment() {
    vec2 centered = UV - vec2(0.5);
    vec4 image = texture(projection, centered * shell_uv_scale + vec2(0.5));
    float phase = TIME * speed / 2.8;
    // Only the blue echo pulses. The bright cyan figure stays steady.
    float echo = 1.0 - smoothstep(0.65, 0.85, image.g);
    float pulse = 1.0 - echo * (0.065 + 0.065 * cos(TAU * phase));
    float sweep_y = mix(1.05, -0.05, fract(phase));
    float sweep = 1.0 - smoothstep(0.004, 0.03, abs(UV.y - sweep_y));
    vec3 ink = mix(image.rgb * pulse, vec3(1.0), 0.25 * sweep);
    float circle = 1.0 - smoothstep(0.975, 1.0, 2.0 * length(centered));
    COLOR *= vec4(mix(background.rgb, ink, image.a), circle);
}
