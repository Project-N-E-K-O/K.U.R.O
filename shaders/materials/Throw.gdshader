shader_type canvas_item;
uniform float speed : hint_range(0.0, 5.0) = 1.0;
vec3 energy(vec2 p,float t) {
    vec2 grid = p*(1.0+0.24*dot(p,p))*vec2(2.45,1.9);
    vec2 cell = floor(grid);
    vec2 uv = fract(grid)-0.5;
    float bit = step(0.5,fract(sin(dot(cell+floor(t*3.0),vec2(13.7,32.8)))*529.6));
    float zero = abs(length(uv*vec2(1.6,1.0))-0.253)-0.066;
    float one = max(abs(uv.x)-0.055,abs(uv.y)-0.30);
    float stroke = 1.0-smoothstep(-0.02,0.028,mix(zero,one,bit));
    float line = smoothstep(0.453,0.487,max(abs(uv.x),abs(uv.y)));
    vec3 c = vec3(0.025,0.125,0.116)+line*vec3(0.01,0.33,0.13);
    return mix(c,vec3(0.38,1.0,0.42),stroke)+0.16*pow(max(0.0,cos(5.0*p.y-t*4.0)),6.0);
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float r = length(p);
    vec3 c = energy(p,TIME*speed);
    c *= 1.0 - 0.39*smoothstep(0.66,1.0,r);
    c += vec3(0.62)*smoothstep(0.19,0.13+0.07,0.34-length((p+vec2(0.38,0.48))*vec2(0.65,1.25)));
    COLOR = vec4(c,1.0-smoothstep(0.975,1.0,r))*COLOR;
}
