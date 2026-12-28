shader_type canvas_item;

// window_frame 的蓝色标题、米色纸面与黑墨线分开换色，保留手绘边缘的透明度。
uniform vec3 title : source_color = vec3(0.067, 0.325, 0.392);
uniform vec3 paper : source_color = vec3(0.039, 0.063, 0.090);
uniform vec3 ink : source_color = vec3(0.008, 0.020, 0.035);

void fragment() {
    vec3 src = texture(TEXTURE, UV).rgb;
    float blue = smoothstep(0.01, 0.25, src.b - src.r);
    float highlight = smoothstep(0.79, 0.88, src.b);
    vec3 bar = mix(title, vec3(0.27, 0.78, 0.78), 0.48 * highlight);
    float coverage = clamp(src.b / mix(0.886, 0.78, blue), 0.0, 1.0);
    COLOR.rgb = mix(ink, mix(paper, bar, blue), coverage);
}
