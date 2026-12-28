shader_type canvas_item;
render_mode unshaded;

// One quad per smoke cluster. Positive y points away from the flash.
uniform float progress : hint_range(0.,1.) = .22;
uniform bool has_curl=true;
uniform float variation = 0.0;
uniform float ink_width : hint_range(0.,2.) = 1.;
uniform vec4 ink : source_color = vec4(.105,.057,.047,1.);
uniform vec4 smoke : source_color = vec4(.465,.411,.405,1.);
uniform vec4 shadow : source_color = vec4(.331,.286,.296,1.);
uniform vec4 light : source_color = vec4(1.,.745,.34,1.);

float cover(float d){
 float a=max(fwidth(d)*.59,.002);
 return smoothstep(-a,a,d);
}
float puff(vec2 p,vec2 origin,float r){return r-length(p-origin);}
float hatch(vec2 p,float k){
 vec2 v=vec2(p.x*.68+p.y*.733,p.x*.733-p.y*.68);
 v.x+=v.y*v.y*.24;
 return min(k-abs(v.y),.016*(1.-pow(clamp(abs(v.y)/k,0.,1.),2.8))-abs(v.x));
}
float curl(vec2 p){
 float r=length(p);
 float a=atan(p.y,p.x+.000001)+2.8;
 float turn=mod(a/6.283185+1.,1.);
 float d=abs(r-.048-.151*turn);
 d=min(d,abs(r-.199-.151*turn)+max(turn-.45,0.)*.38);
 return .021-d-.011*smoothstep(.19,.27,r);
}
void fragment(){
 float t=progress;
 float v=variation;
 vec2 p=(UV-0.5)*2.;
 p.x*=1.08;
 vec2 drift=sin(p.yx*12.+vec2(t*7.+v,2.*v-t*5.));
 p+=drift*.017+.005*sin(p*47.+drift*2.);
 float swell=sin(v*2.+t*10.)*.043;
 float body=puff(p,vec2(-.04,-.04),.61);
 body=max(body,puff(p,vec2(-.48,.03+swell),.366));
 body=max(body,puff(p,vec2(-.36,.292),.385+swell));
 body=max(body,puff(p,vec2(.034,.38+.026*cos(v)),.37-swell));
 body=max(body,puff(p,vec2(.436,.255),.316));
 body=max(body,puff(p,vec2(.567,-.032),.30+swell));
 body=max(body,puff(p,vec2(.31,-.24+swell),.348));
 body=max(body,puff(p,vec2(-.317,-.322),.284));
 float rim=body-.049-.033*drift.x;
 float w=ink_width*(.058+.013*drift.x+.008*sin(v+31.*p.y+18.*p.x));
 float reflected=1.-smoothstep(.26,.53,t);
 float edge=1.-smoothstep(-.28,-.21,p.y+.061*drift.y);
 float dark=cover(.121+drift.x*.018-body)*smoothstep(-.13,.20,p.y);
 vec3 fill=mix(smoke.rgb,shadow.rgb,dark);
 fill=mix(fill,light.rgb,cover(.132-rim)*edge*reflected);
 // Short groups of dry-brush marks plus an occasional coiling ink stroke.
 vec2 q=p*vec2(1.,-1.);
 float a0=sin(v*1.4)*.74;
 q=mat2(vec2(cos(a0),-sin(a0)),vec2(sin(a0),cos(a0)))*q;
 vec2 h=q-vec2(.38,-.23);
 float marks=max(hatch(h,.147),hatch(h-vec2(.06,.01),.114));
 marks=max(marks,hatch(h+vec2(.064,0.),.132));
 marks=max(marks,hatch(h-vec2(.12,.02),.079));
 float spiral=curl((q-vec2(-.167,-.145))*vec2(1.,1.13));
 float details=max(marks,(has_curl ? spiral : -1.0));
 fill=mix(fill,ink.rgb,cover(details)*smoothstep(.03,.09,body)*smoothstep(.01,.3,ink_width));
 vec3 col=mix(ink.rgb,fill,cover(body-.74*w));
 float a=cover(body+.26*w)*(1.-smoothstep(.72,1.,t));
 COLOR=vec4(col,a)*COLOR;
}
