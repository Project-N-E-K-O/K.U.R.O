shader_type canvas_item;
uniform float speed : hint_range(0.0, 5.0) = 1.0;
vec3 energy(vec2 p,float t) {
    float wave = p.y + 0.12*sin(4.5*p.x+t*2.6) + 0.05*cos(p.x*7.0-t*3.3);
    vec3 c = mix(vec3(0.46,0.19,0.11),vec3(1.0,0.62,0.09),smoothstep(-0.13,-0.09,wave));
    if (abs(wave+0.08)<0.07) c = vec3(1.0,0.91,0.55);
    for (int i=0;i<5;i++) {
        float k = float(i);
        vec2 b = vec2(0.55*sin(k*9.4+1.0)+0.06*cos(t*3.0+k),0.95-1.85*fract(t*0.30+0.37*k));
        if (length(p-b)<0.057+0.038*sin(k*4.0)) c=vec3(1.0,0.96,0.63);
    }
    return c;
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float r = length(p);
    vec3 c = energy(p,TIME*speed);
    c *= 1.0 - 0.39*smoothstep(0.66,1.0,r);
    c += vec3(0.62)*smoothstep(0.19,0.13+0.07,0.34-length((p+vec2(0.38,0.48))*vec2(0.65,1.25)));
    COLOR = vec4(c,1.0-smoothstep(0.975,1.0,r))*COLOR;
}
