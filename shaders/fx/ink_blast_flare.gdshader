shader_type canvas_item;
render_mode unshaded;

// RGB = three signed distances. Linear data, not an sRGB illustration.
uniform sampler2D contour : filter_linear, repeat_disable;
uniform float progress : hint_range(0.0,1.0) = 0.22;
uniform float variation = 0.0;
uniform float ink_width : hint_range(0.0,2.0) = 1.0;
uniform vec4 ink : source_color = vec4(0.105,0.057,0.047,1.);
uniform vec4 edge : source_color = vec4(1.0,0.244,0.061,1.);
uniform vec4 ember : source_color = vec4(1.0,0.567,0.06,1.);
uniform vec4 hot : source_color = vec4(1.,0.934,0.201,1.);
uniform vec4 flash : source_color = vec4(1.,0.995,0.939,1.);

float cover(float d){
 float a=max(fwidth(d)*0.58,0.00065);
 return smoothstep(-a,a,d);
}
void fragment(){
 float t=progress;
 vec2 p=UV-0.5;
 float pop=1.-pow(1.-clamp(t/0.19,0.,1.),3.);
 float release=smoothstep(0.225,0.54,t);
 float scale=mix(0.22,1.,pop)*(1.-0.46*release);
 vec2 q=p/scale;
 // Small deviations at the stroke edge; keep the tips planted on impact.
 vec2 skew=sin(q.yx*29.+vec2(variation,t*9.))+0.41*sin(q*65.-t*12.);
 q+=skew*(.0019+.009*release);
 vec3 f=(texture(contour, q+0.5).rgb-0.5)*.112;
 float ash=release*(0.026+0.006*sin(q.y*45.+q.x*32.));
 float outer=f.r-ash;
 float pen=ink_width*(.0095+.0027*skew.x+.0017*sin(q.y*114.+q.x*59.));
 float yellow=min(f.g-.002, f.b+.016+.005*skew.x-.039*smoothstep(.22,.45,t));
 vec3 c=mix(edge.rgb,ember.rgb,cover(f.g-ash-.002));
 c=mix(c,hot.rgb,cover(yellow)*(1.-smoothstep(.28,.44,t)));
 float core=cover(min(f.g-.006,f.b)-.04*smoothstep(.18,.33,t));
 c=mix(c,flash.rgb,core*(1.-smoothstep(.25,.36,t)));
 c=mix(c,flash.rgb,1.-smoothstep(.02,.115,t));
 float line=cover(outer-pen*.52);
 c=mix(ink.rgb,c,line);
 float a=cover(outer+pen*.48)*(1.-smoothstep(.385,.515,t));
 COLOR=vec4(c,a)*COLOR;
}
