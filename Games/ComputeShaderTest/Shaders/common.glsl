// Player-relative coordinates keep precision constant in an endless world.
struct Enemy { vec2 pos; float health; float cooldown; };
struct Shot  { vec2 pos; vec2 velocity; };

layout(std430, binding = 0) buffer Horde { Enemy enemies[]; };
layout(std430, binding = 1) buffer Volley { Shot shots[]; };

const float tau = 6.28318530718;
const float dt = 1.0 / 60.0;

uint hash(uint x) {
    x ^= x >> 16;
    x *= 0x7feb352du;
    x ^= x >> 15;
    x *= 0x846ca68bu;
    return x ^ (x >> 16);
}

float random01(uint x) { return float(hash(x) >> 8) * (1.0 / 16777216.0); }
vec2 direction(float a) { return vec2(cos(a), sin(a)); }
uint breed(uint id) { return id < 8u ? 3u : id % 29u == 0u ? 2u : (id % 5u == 0u ? 1u : 0u); }

#if defined(SIMULATION) || defined(PROJECTION)
layout(local_size_x = 128) in;
// Flatten the second dimension for pools with more than 65,535 workgroups.
uint entityId() {
    return gl_GlobalInvocationID.x + gl_WorkGroupID.y * gl_NumWorkGroups.x * gl_WorkGroupSize.x;
}
#endif

#ifdef SIMULATION
layout(std430, binding = 2) buffer Heads { uint heads[]; };
layout(std430, binding = 3) buffer Links { uint links[]; };

layout(location = 0) uniform vec4 frame;  // player displacement, tick, wave
layout(location = 1) uniform vec4 fire;   // aim vector (zero = auto), power, arms
layout(location = 2) uniform vec4 world;  // swarm radius, copies, nova radius, spin speed

layout(location = 3) uniform vec4 limits; // grid side, volleys, sources, player height
#define side int(limits.x)
const float cellWidth = 32.0;
ivec2 cell(vec2 p) { return ivec2(floor(p / cellWidth)) + side / 2; }
bool inside(ivec2 c) { return all(greaterThanEqual(c, ivec2(0))) && all(lessThan(c, ivec2(side))); }
int indexOf(ivec2 c) { return c.x + side * c.y; }
#endif

// Two DrawArraysIndirect commands, followed by either two compact ID lists
// or two screen-sized planes of density counters.
layout(std430, binding = 7) buffer Projection {
    uvec4 draws[2];
    uint projected[];
};
