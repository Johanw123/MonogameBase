#version 430 core
layout(binding = 1) uniform sampler2D sprites;
in vec2 uv;
flat in vec4 info;
flat in float lod;
out vec4 color;

void main() {
    if (lod < 0.26) {
        if (info.x == 4.0) color = vec4(1.0, 0.85, 0.24, 1.0);
        else if (info.x == 3.0) color = vec4(1.0, 0.5, 0.13, 1.0) * (info.z / 0.30);
        else if (info.x == 0.0) color = vec4(0.62, 0.40, 0.93, 1.0);
        else color = vec4(1.0, 0.32, 0.48, 1.0);
        return;
    }
    if (info.x == 4.0) {
        // Premultiplied cores with additive amber halos.
        vec2 p = (uv - vec2(0.20, 0.0)) * vec2(1.0, 1.5);
        float glow = max(0.0, 1.0 - length(p));
        float drop = length(p * vec2(p.x > 0.0 ? 2.0 : 0.78, 1.3));
        float core = 1.0 - smoothstep(0.19, 0.30, drop);
        vec3 gold = mix(vec3(1.0, 0.38, 0.045), vec3(1.0, 0.9, 0.22), info.y);
        if (info.z > 0.0) gold = mix(vec3(0.04, 0.64, 0.97), vec3(0.26, 1.0, 0.88), info.y);
        vec3 c = mix(gold, vec3(1.0, 1.0, 0.87), 1.0 - smoothstep(0.07, 0.20, drop));
        float intensity = info.w > 1.0 ? 0.36 : 0.8;
        color = vec4(c * core + gold * glow * glow * intensity, core);
    } else if (info.x == 3.0) {
        float age = 1.0 - info.z / 0.30;
        float angle = atan(uv.y, uv.x) + info.y;
        float r = length(uv);
        float spread = 0.50 + 0.24 * sin(3.0 * angle);
        float shard = step(0.80 + 0.18 * age, cos(7.0 * angle))
                    * step(abs(r - spread * age - 0.13), 0.11 * (1.0 - age));
        float flare = max(0.0, 1.0 - 1.6 * r) * (1.0 - age);
        color = vec4(vec3(1.0, 0.73, 0.20) * shard + vec3(0.92, 0.19, 0.07) * flare * flare, shard);
    } else {
        ivec2 texel = ivec2(floor((uv + 1.0) * 12.0));
        vec4 c = texelFetch(sprites, texel + ivec2(info.y, info.x) * 24, 0);
        float shadow = (1.0 - smoothstep(0.77, 1.0, length((uv - vec2(0.0, 0.56)) * vec2(1.60, 4.3)))) * 0.5;
        float hit = smoothstep(0.195, 0.30, info.z);
        vec3 tint = info.w < 0.0 ? vec3(1.95, 0.80, 0.45) : vec3(info.w);
        vec3 sprite = mix(c.rgb * tint, vec3(1.0, 0.87, 0.65), hit * 0.71);
        color = vec4(sprite * c.a, max(shadow, c.a));
    }
}
