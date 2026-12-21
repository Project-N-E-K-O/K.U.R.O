shader_type canvas_item;
uniform float speed : hint_range(0.0, 5.0) = 1.0;
vec3 energy(vec2 p, float t) {
    float y = -p.y;
    float x = p.x + 0.13*sin(y*5.0-t*4.0)+0.06*sin(y*9.0-t*6.0);
    float flame = max(0.84 - abs(x+0.09)*2.1, max(0.43-abs(x-0.44)*2.9,0.20-abs(x+0.56)*2.6));
    float d = flame-y+0.10*sin(8.0*x+t*4.0);
    vec3 c = mix(vec3(0.32,0.034,0.095),vec3(0.91,0.106,0.06),smoothstep(-0.7,0.5,p.y));
    c = mix(c,vec3(1.0,0.39,0.07),smoothstep(-0.02,0.02,d));
    c = mix(c,vec3(1.0,0.87,0.25),smoothstep(0.52,0.56,d));
    return mix(c,vec3(1.0,1.0,0.82),smoothstep(1.0,1.06,d));
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float r = length(p);
    vec3 c = energy(p,TIME*speed);
    c *= 1.0 - 0.39*smoothstep(0.66,1.0,r);
    c += vec3(0.62)*smoothstep(0.19,0.13+0.07,0.34-length((p+vec2(0.38,0.48))*vec2(0.65,1.25)));
    COLOR = vec4(c,1.0-smoothstep(0.975,1.0,r))*COLOR;
}
