#version 430 core
#include "common.glsl"

layout(location = 0) uniform vec4 map; // width, height, enemy and shot exposure
out vec4 color;

void main() {
    uint index = uint(gl_FragCoord.x) + uint(gl_FragCoord.y) * uint(map.x);
    float foes = float(projected[index]);
    float shotsHere = float(projected[index + uint(map.x * map.y)]);
    float a = 1.0 - exp(-foes * map.z);
    float b = 1.0 - exp(-shotsHere * map.w);
    vec3 violet = mix(vec3(0.30, 0.15, 0.72), vec3(1.0, 0.24, 0.53), a);
    vec3 amber = mix(vec3(1.0, 0.42, 0.04), vec3(1.0, 0.98, 0.52), b);
    color = vec4(mix(violet * a, amber, b), a + b * (1.0 - a));
}
