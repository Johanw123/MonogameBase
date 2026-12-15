#version 430 core
#include "common.glsl"

layout(location = 0) uniform vec4 view; // screen size, scale, tick
layout(location = 1) uniform vec4 pool;
out vec2 uv;
flat out vec4 info;
flat out float lod;

void main() {
    uint id = projected[uint(gl_InstanceID) + uint(pool.x) * uint(enemies.length())];
    vec2 corner = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2.0 - 1.0;
    uv = corner;
    lod = view.z;
    vec2 pos, offset;

    if (pool.x < 0.5) {
        Enemy e = enemies[id];
        pos = e.pos;
        uint kind = breed(id);
        float size = kind == 3u ? 1.85 : kind == 2u ? 1.45 : (kind == 1u ? 0.94 : 1.0);
        float pose = mod(floor((view.w + float(id % 19u)) / 10.0), 2.0);
        float variation = 0.83 + random01(id) * 0.33;
        info = vec4(float(min(2u, kind)), pose, e.cooldown, kind == 3u ? -1.0 : variation);
        if (e.health <= 0.0) {
            info.x = 3.0;
            info.y = random01(id) * tau;
            size = 1.55;
        }
        offset = corner * 24.0 * size;
        if (pos.x > 0.0) uv.x = -uv.x;
    } else {
        Shot s = shots[id];
        pos = s.pos;
        vec2 d = normalize(s.velocity);
        offset = mat2(d, -d.y, d.x) * (corner * vec2(20.0, 12.0) - vec2(4.0, 0.0));
        // Use smaller, two-tone sparks for the denser presets.
        offset *= pool.y > 10.0 ? 0.43 : (pool.y > 1.0 ? 0.64 : 1.0);
        info = vec4(4.0, random01(id), pool.y > 1.0 ? float(id % 2u) : 0.0, pool.y);
    }

    vec2 center = pos * view.z;
    vec2 pixel = floor(center + 0.5) + offset * view.z;
    // Represent distant entities by pixel-aligned markers so subpixel quads
    // don't disappear or flicker as they cross sample centers.
    if (lod < 0.26) {
        float r = info.x == 4.0 ? 0.5 : max(0.5, floor(13.0 * lod + 0.5));
        pixel = floor(center) + vec2(fract(r)) + corner * r;
    }
    gl_Position = vec4(pixel * vec2(2.0, -2.0) / view.xy, 0.0, 1.0);
}
