#version 430 core
#include "common.glsl"
#include "camera.glsl"
layout(location = 2) uniform vec4 actor; // facing, running, stride, shield
layout(location = 3) uniform vec4 pass;  // model, nova radius, shot density
layout(location = 0) in vec3 position;
layout(location = 1) in vec4 paint;
layout(location = 2) in vec2 anchor;
out vec3 local;
out vec3 ink;
out vec2 uv;
out float distanceToEye;
flat out int surface;

vec2 wrapTile(vec2 origin, float size) {
    return mod(origin - scene.xy + size * 0.5, size) - size * 0.5;
}

void main() {
    int model = int(pass.x);
    vec3 p = position;
    ink = paint.rgb;
    int part = int(paint.w);
    surface = part == 8 ? 1 : (part == 9 ? 2 : 0);
    uv = vec2(0);
    float t = scene.z;
    if (model == 0) {
        // Snap the grid in world space so the rolling hills stay fixed.
        const vec2 corners[6] = vec2[6](vec2(0,0),vec2(0,1),vec2(1,1),vec2(1,1),vec2(1,0),vec2(0,0));
        int cell = gl_VertexID / 6;
        vec2 grid = vec2(cell % 160, cell / 160) + corners[gl_VertexID%6];
        p.xz = (grid - 80.0) * 24.0 - mod(scene.xy, 24.0);
        p.y = ground(scene.xy + p.xz);
        surface = 3;
        ink = vec3(1);
    } else if (model == 1) {
        vec2 base = wrapTile(anchor,3600.0);
        float extent = length(base);
        // Keep tall scenery out of the chase camera's path.
        float scale = smoothstep(160.0,305.0,extent) * (1.0-smoothstep(1360.0,1690.0,extent));
        vec2 sight = rotateBy(-camera.x)*base;
        if (sight.y > 0.0 && sight.y < camera.z + 140.0)
            scale *= smoothstep(52.0,142.0,abs(sight.x));
        p *= scale;
        p.xz += base;
        p.y += ground(scene.xy + (part==9 ? p.xz : base)) + (part==9 ? 1.0 : 0.0);
    } else if (model == 2) {
        if (part != 9) {
            float stride = sin(actor.z) * actor.y;
            if (abs(part)==1) {
                p.z += float(part) * stride * 5.2;
                p.y += max(0.0,float(part)*cos(actor.z))*4.0*actor.y;
                p.z += min(camera.w*0.16,6.0);
            }
            if (part == 2) p.z += max(0.0,26.0-p.y)*(0.12 + 0.4*actor.y + 0.07*sin(5.0*t));
            if (part == 3) {
                float f = max(0.0,p.z-7.0);
                p.x += 0.31*f*sin(t*5.2-f*0.18);
                p.y += 0.20*f*cos(t*4.0-f*0.18) - 0.22*f*(1.0-actor.y);
            }
            p.y += camera.w + abs(stride)*2.1 + 0.44*sin(t*4.0);
            p.xz = rotateBy(actor.x)*p.xz;
        }
        p.y += ground(scene.xy + (part==9 ? p.xz : vec2(0))) + (part==9 ? 0.8 : 0.0);
    } else if (model == 3) {
        uint id = projected[gl_InstanceID];
        Enemy e = enemies[id];
        uint kind = breed(id);
        float size = kind == 3u ? 2.0 : (kind == 2u ? 1.58 : 1.0);
        float beat = t * 9.0 + float(id % 193u);
        if (part == 6) p.y += (abs(p.x)-7.0)*sin(beat * 1.7) * 0.65;
        if (part == 4 || part == 5 || part == 6) {
            if (kind == 1u) ink = vec3(1.0,0.25,0.26);
            if (kind == 2u) ink = vec3(0.27,0.32,0.66);
            if (kind == 3u) ink = vec3(0.98,0.12,0.065);
            if (kind != 0u && part != 4) ink *= 0.55;
            ink *= 0.83 + random01(id)*0.3;
        }
        if (part != 9) {
            p.y += abs(sin(beat)) * 3.2;
            ink = mix(ink,vec3(1.0,0.80,0.33),smoothstep(0.21,0.30,e.cooldown)*0.7);
        }
        vec2 f = -e.pos / max(0.01, length(e.pos));
        p.xz = mat2(f.y,-f.x,f.x,f.y) * p.xz;
        if (e.health <= 0.0) {
            float age = 1.0-e.cooldown/0.30;
            float seed = float(gl_VertexID / 3);
            // Collapse into lit fragments, with one trajectory per triangle.
            vec2 fragment = direction(seed * 2.4 + float(id % 5u));
            p *= 0.55 * (1.0-age);
            p.xz += fragment * (age*25.0);
            p.y += 8.0 + age*(26.0 + 13.0*sin(seed) - age*19.0);
            ink = mix(vec3(1,0.41,0.035),vec3(1,0.96,0.58),fract(seed*0.37));
            surface = 1;
        }
        p *= size;
        p.xz += e.pos;
        p.y += ground(scene.xy + (part==9 ? p.xz : e.pos)) + (part==9 ? 0.7 : 0.0);
    } else if (model == 4) {
        uint id = projected[uint(enemies.length()) + uint(gl_InstanceID)];
        Shot shot = shots[id];
        vec2 d = normalize(shot.velocity);
        uv = vec2(gl_VertexID & 1, gl_VertexID >> 1)*2.0-1.0;
        float size = pass.z > 1.0 ? 0.37 : 0.93;
        p.xz = shot.pos + d * (uv.x*16.0-5.0)*size;
        p.y = ground(scene.xy + p.xz) + 15.0 + 1.6*sin(t*6.0 + float(id%16u));
        vec3 eye = toEye(p);
        vec2 axis = (rotateBy(-camera.x)*d);
        vec2 across = normalize(vec2(axis.y*sin(camera.y),axis.x));
        eye.xy += across * uv.y * 8.0 * size;
        ink = pass.z > 1.0 && id%2u == 1u ? vec3(0.12,0.95,1.0) : vec3(1.0,0.56,0.065);
        surface = 4;
        local = p;
        distanceToEye = -eye.z;
        gl_Position = perspective(eye);
        return;
    } else {
        // Wind-swept grass, buttercups and starflowers rooted to a finer tile.
        uint id = uint(gl_VertexID / 9);
        int corner = gl_VertexID % 3;
        float blade = float((gl_VertexID / 3)%3 - 1);
        vec2 base = wrapTile(vec2(random01(id), random01(id+98341u))*930.0, 930.0);
        float h = random01(id+4319u);
        vec2 right = rotateBy(camera.x)[0];
        float sway = sin(base.x*0.033+t*2.7);
        float root = ground(scene.xy+base)-0.25;
        p.xz = base + right*(blade*1.6 + (float(corner)-1.0)*1.12);
        p.y = root;
        if (corner == 1) {
            p.y += (5.0+5.0*h)*(1.0-abs(blade)*0.38);
            p.xz += right*(blade*2.6+sway);
        }
        ink = mix(vec3(0.10,0.39,0.29),vec3(0.59,0.79,0.23),h);
        if (h > 0.91) {
            float a = (float(corner)+blade/3.0)*tau/3.0;
            p.xz = base + right * (cos(a)*2.5+sway);
            p.y = root + 7.3 + sin(a)*2.5;
            ink = h > 0.965 ? vec3(1,0.77,0.05) : vec3(1,0.83,0.91);
        }
        surface = 1;
    }
    vec3 eye = toEye(p);
    distanceToEye = -eye.z;
    local = p;
    gl_Position = perspective(eye);
}
