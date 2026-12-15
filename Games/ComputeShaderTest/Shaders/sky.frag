#version 430 core
#include "camera.glsl"
out vec4 color;

float ridge(float a, float seed) {
    float x = a * 16.0 + seed;
    return 0.06 * abs(sin(x)) + 0.05 * abs(sin(0.375*x + seed))
         + 0.042 * abs(sin(2.375*x + 7.0)) + 0.012 * abs(cos(5.5*x));
}

void main() {
    vec2 ndc = gl_FragCoord.xy / vec2(640.0,360.0) - 1.0;
    vec3 dir = normalize(vec3(ndc.x * aspect, scene.w * ndc.y, -focal));
    dir.yz = rotateBy(-camera.y) * dir.yz;
    dir.xz = rotateBy(camera.x) * dir.xz;
    float a = atan(dir.x,-dir.z);
    float h = dir.y;
    vec3 sky = mix(vec3(1.0,0.87,0.69), vec3(0.14,0.54,0.94), smoothstep(0.03,0.33,h));
    float sun = length(dir - normalize(vec3(0.58,0.224,-1.0)));
    sky += vec3(1.0,0.64,0.20) * (0.44 * exp(-sun*6.0) + 0.3 * exp(-sun*17.0));
    if (sun < 0.059) sky = vec3(1.0,1.0,0.85);
    float drift = a + scene.z*0.002;
    float cloud = 0.6*sin(14.0*drift) + 0.25*sin(39.0*drift) + 0.15*sin(87.0*drift);
    if (h > 0.192 && h < 0.188 + 0.046*cloud)
        sky = mix(sky, vec3(1.0,0.95,0.90), 0.74);
    if (h < 0.018 + ridge(a,1.0)) sky = mix(vec3(0.68,0.65,0.83),vec3(0.97,0.86,0.82),smoothstep(0.128,0.18,h));
    if (h < -0.025 + ridge(a,4.0)) sky = vec3(0.48,0.55,0.75) + 0.08*sin(floor(a*47.0));
    if (h < -0.079 + ridge(a,9.0)) sky = vec3(0.29,0.47,0.64);
    color = vec4(mix(haze, sky, smoothstep(-0.11,0.055,h)), 1.0);
}
