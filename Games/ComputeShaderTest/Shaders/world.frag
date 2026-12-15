#version 430 core
#include "camera.glsl"
layout(location = 2) uniform vec4 actor;
layout(location = 3) uniform vec4 pass;
in vec3 local;
in vec3 ink;
in vec2 uv;
in float distanceToEye;
flat in int surface;
out vec4 color;

float grain(vec2 p) {
    vec3 q = fract(vec3(p.xyx)*vec3(0.1031,0.1030,0.0973));
    q += dot(q,q.yzx+33.33);
    return fract((q.x+q.y)*q.z);
}

void main() {
    float mist = smoothstep(210.0,1700.0,distanceToEye);
    if (surface == 4) {
        vec2 st = uv - vec2(0.25,0);
        float halo = max(0.0,1.0-length(st));
        float r = length(st*vec2(st.x>0.0 ? 1.65 : 0.62, 1.25));
        float core = 1.0-smoothstep(0.16,0.34,r);
        float a = (1.0-mist)*smoothstep(42.0,120.0,distanceToEye);
        vec3 spark = mix(ink,vec3(1.0,1.0,0.83),1.0-smoothstep(0.0,0.22,r));
        color = vec4(spark*core + ink*halo*halo*0.68,core)*a;
        return;
    }
    vec3 normal = normalize(cross(dFdx(local),dFdy(local))) * scene.w;
    vec3 c = ink;
    if (surface == 3) {
        vec2 p = local.xz + scene.xy;
        float grass = 0.5 + 0.19*sin(p.x*0.025 + p.y*0.008) + 0.17*cos(p.y*0.037)
                     + 0.15*sin(p.x*0.013 + sin(p.y*0.01)*4.0);
        grass += (grain(floor(p/6.0))-0.5)*0.13;
        c = mix(vec3(0.065,0.32,0.33),vec3(0.54,0.79,0.32),grass);
        float ring = abs(length(p)-207.0);
        float angle = atan(p.y,p.x);
        if (ring < 14.0 && fract(angle*6.3662) > 0.04) {
            c = mix(vec3(0.44,0.52,0.52),vec3(0.68,0.71,0.61),grain(vec2(floor(angle*6.3662),4)));
            if (ring > 9.0 && ring < 11.0) c = vec3(0.86,0.76,0.44);
        }
        // A ground marker stays below the mage even at jump height.
        float dist = length(local.xz);
        c *= 0.48 + 0.52 * smoothstep(8.0,20.0,dist);
        if ((actor.w > 0.0 || camera.w > 0.0) && abs(dist-24.0)<1.2) c = vec3(0.28,1.3,1.4);
        if (pass.y > 0.0) {
            float wave = abs(dist-pass.y);
            c += vec3(0.28,1.1,1.4) * max(0.0,1.0-wave/17.0);
        }
    }
    if (surface == 0 || surface == 3) {
        float key = max(0.0,dot(normal,normalize(vec3(0.52,0.85,-0.47))));
        float up = normal.y*0.5+0.5;
        c *= vec3(0.50,0.47,0.65) + up*0.25 + vec3(0.64,0.54,0.36)*key;
        if (surface == 0) c += vec3(0.075,0.045,0.065)*pow(1.0-abs(normal.y),4.0);
    }
    if (pass.x == 2.0) c *= 1.14;
    if (surface == 2) c = vec3(0.055,0.21,0.22);
    color = vec4(mix(c,haze,mist),1.0);
}
