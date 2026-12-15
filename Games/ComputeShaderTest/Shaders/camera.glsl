// Local space is centered at the player. The simulation's XY plane is world XZ.
layout(location = 0) uniform vec4 camera; // yaw, pitch, boom length, air height
layout(location = 1) uniform vec4 scene;  // absolute XZ, elapsed seconds, viewport Y sign
const float focal = 1.65;
const float aspect = 16.0 / 9.0;
const vec3 haze = vec3(0.82, 0.80, 0.88);

mat2 rotateBy(float a) {
    vec2 d = vec2(cos(a), sin(a));
    return mat2(d, -d.y, d.x);
}

float ground(vec2 p) {
    return 17.0 * sin(p.x * 0.005 + p.y * 0.002)
         + 23.0 * sin(p.y * 0.0055 - 0.6)
         + 8.0 * sin(dot(p, vec2(-0.009, 0.007))) + 4.0 * cos(p.x * 0.018);
}

vec3 toEye(vec3 p) {
    p.y -= ground(scene.xy) + 56.0 + camera.w * 0.55;
    p.xz = rotateBy(-camera.x) * p.xz;
    p.yz = rotateBy(camera.y) * p.yz;
    p.z -= camera.z;
    return p;
}

vec4 perspective(vec3 eye) {
    // OpenGL clip space, near 2 and far 2400.
    return vec4(eye.x * focal / aspect, scene.w * eye.y * focal, -1.001668 * eye.z - 4.003336, -eye.z);
}
