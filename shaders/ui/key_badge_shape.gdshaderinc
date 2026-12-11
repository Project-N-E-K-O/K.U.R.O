// 底板与字形填充使用同一轮廓，防止粗字形的黑色填充越过底板边缘。
float key_badge_coverage(vec2 position, vec2 shape_size, float shape_roughness, float shape_seed) {
    vec2 p = position - shape_size * 0.5;
    float radius = shape_size.y * 0.5 - 2.5;
    vec2 q = abs(p) - vec2(max(0.0, shape_size.x * 0.5 - 2.5 - radius), 0.0);
    float distance_to_edge = length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - radius;
    float angle = atan(p.y, p.x);
    float wobble = sin(angle * 5.0 + shape_seed) * 0.50 + sin(angle * 9.0 - shape_seed * 0.7) * 0.24;
    wobble += sin(p.x * 0.63 + p.y * 0.41 + shape_seed) * 0.15;
    distance_to_edge += wobble * shape_roughness * shape_size.y * 0.025;
    float aa = max(fwidth(distance_to_edge), 0.45);
    return 1.0 - smoothstep(-aa, aa, distance_to_edge);
}
