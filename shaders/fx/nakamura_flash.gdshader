shader_type canvas_item;
render_mode unshaded, blend_mix;

// A centered ColorRect. Set aspect = width / height, progress = elapsed / duration.
// No TIME or scene reads. Set plate to 0 for the local ink strokes alone.
uniform float progress : hint_range(0.0, 1.0) = 0.32;
uniform float aspect : hint_range(0.1, 4.0) = 1.0;
uniform float angle_deg : hint_range(-180.0, 180.0) = -31.0;
uniform float seed : hint_range(0.0, 100.0) = 7.0;
uniform float roughness : hint_range(0.0, 1.5) = 1.0;
uniform float plate : hint_range(0.0, 1.0) = 0.86;
uniform vec4 paper : source_color = vec4(1.0,0.994,0.97,1.0);
uniform vec4 ink : source_color = vec4(0.018,0.024,0.045,1.0);
uniform vec4 rim : source_color = vec4(0.47,0.72,1.0,1.0);

float hash(float x) {
    float h = fract((x + seed) * 0.1031);
    h *= h + 33.33;
    return fract(h * (h + h));
}
float noise1(float x) {
    float i = floor(x);
    float f = fract(x);
    return mix(hash(i),hash(i + 1.0),f*f*(3.0-2.0*f));
}
float inside(float d) {
    float aa = max(0.0005, fwidth(d) * 0.52);
    return 1.0 - smoothstep(-aa,aa,d);
}
// Signed distance approximation. The spine drifts but stays pinned at the origin.
float blade(vec2 v, float extent, float width, float key) {
    float x = abs(v.x) / extent;
    float taper = max(0.0, 1.0 - x);
    float rough = (noise1(v.x*17.0 + key) - 0.5) * 0.33
                + (noise1(v.x*72.0 + key) - 0.5) * 0.18;
    float spine = sin(v.x * 11.0 + key) * v.x * 0.012;
    return max(abs(v.y + roughness * spine) - width * taper
               * (0.18 + 0.82*taper*taper + rough * roughness), x - 1.0);
}
void fragment() {
    float t = progress;
    // Hard cuts at 1, 3 and 5 / 8 of a beat. Freeze the brush grain per drawing.
    float pose = step(0.125,t) + step(0.375,t) + step(0.625,t);
    float key = 13.0 * pose + seed;
    vec2 p = (UV - 0.5)*2.0;
    p.x *= aspect;
    float r = length(p);
    float a = radians(angle_deg);
    vec2 axis = vec2(cos(a),sin(a));
    vec2 q = vec2(dot(p,axis),dot(p,vec2(-axis.y,axis.x)));
    // Periodic polar brush grain, no seam at +/- pi.
    float turn = atan(q.y, q.x + 0.000001) / TAU + 0.5;
    float s = turn * 440.0;
    float i = floor(s);
    float bristle = mix(hash(mod(i,440.0)+key),hash(mod(i+1.0,440.0)+key),fract(s));
    float lobes = sin(turn*TAU*5.0+key)*0.052 + sin(turn*TAU*13.0)*0.026;
    float grain = (bristle-0.5) * 0.17 + (hash(floor(s*0.25)+key)-0.5)*0.14 + lobes;
    float radius = 0.29 + 0.55*t;
    float brush_r = r - grain * roughness * smoothstep(0.02,0.42,r);
    float band = abs(brush_r-radius);
    float ring = 1.0-smoothstep(0.058,0.22,band);
    float tips = 1.0-smoothstep(0.063,0.12,band+0.045*(bristle-0.5));
    float dry = mix(ring,tips,0.42);
    float stroke = blade(q,1.7,0.122,key);
    float cross_d = blade(q.yx,0.89,0.047,key+3.0);
    float scratch = blade(vec2(q.x,q.y+0.054*q.x),1.35,0.021,key+7.0);
    float fade = 1.0-smoothstep(0.66,1.0,t);
    float streak = min(stroke, min(cross_d,scratch));
    float sparks = step(0.925,hash(floor(s*0.6)+key))
                  * smoothstep(0.22,0.56,r)*(1.0-smoothstep(0.6,1.02,brush_r));
    float ragged = smoothstep(0.15,0.65,hash(floor(s*0.13)+key));
    float bg = (1.0-smoothstep(0.4,1.0,r))*plate;
    float mask = 0.0;
    vec3 base = ink.rgb;
    vec3 paint = paper.rgb;
    if (pose < 0.5) {
        // A hairline indicating the attack axis.
        mask = inside(blade(q,1.06,0.025,key)-0.002);
        bg *= 0.70;
    } else if (pose < 1.5) {
        // Dark brush ring in a burst of white, cut by two clean slits.
        base = paper.rgb;
        paint = ink.rgb;
        mask = max(dry,sparks*ragged)*(1.0-inside(streak-0.005));
        bg = max(bg,plate*inside(brush_r-radius+0.1));
    } else if (pose < 2.5) {
        // Cut to black. A single long blade and a cold fringe take priority.
        float swell = 0.012*(1.0-smoothstep(0.375,0.61,t));
        float d = min(stroke-swell*(1.0-smoothstep(0.45,1.7,abs(q.x))),cross_d+0.006);
        float halo = exp(-max(d,0.0)*35.0);
        paint = mix(rim.rgb,paper.rgb,inside(d));
        mask = max(inside(d),max(0.62*halo,sparks*0.60*ragged));
        bg = max(bg,plate*(1.0-smoothstep(0.48,0.94,brush_r)));
    } else {
        // Break the shaft into outgoing lines and give the center back to the hit.
        float hole = smoothstep(0.625,1.0,t);
        mask = max(inside(streak+0.003),max(sparks,dry*0.48)*ragged)
               *smoothstep(hole*0.78,hole*0.78+0.14,r);
        paint = mix(rim.rgb,paper.rgb,0.55);
        bg *= 0.12;
    }
    float alpha = mask + bg*(1.0-mask);
    vec3 color = mix(base,paint,mask/max(alpha,0.0001));
    float border = 1.0-smoothstep(0.84,1.0, max(abs(UV.x-0.5),abs(UV.y-0.5))*2.0);
    COLOR *= vec4(color,alpha*fade*border);
}
