// 以玻璃圆心为原点，半径为 1，向上为正。分别返回左上方椭圆和小光点的遮罩。
vec2 core_glint(vec2 p) {
    float oval = length((p + vec2(0.38, -0.48)) * vec2(0.65, 1.25));
    float spot = length(p + vec2(0.63, -0.28));
    return vec2(1.0 - smoothstep(0.135, 0.16, oval), 1.0 - smoothstep(0.037, 0.06, spot));
}
