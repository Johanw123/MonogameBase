// Orthographic model baker. Units face +Y, Z is up. Run from Games/LabGame.
// g++ -O3 -std=c++20 -fopenmp Tools/Art/miniatures.cpp -lembree4 -lpng -o /tmp/bake && /tmp/bake
#include <embree4/rtcore.h>
#include <png.h>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <vector>
#include <string>
#include <fstream>
#include <array>
using namespace std;
constexpr float tau = 6.283185307f;
struct V {
    float x, y, z;
    V operator+(V b) const { return {x + b.x, y + b.y, z + b.z}; }
    V operator-(V b) const { return {x - b.x, y - b.y, z - b.z}; }
    V operator*(float f) const { return {x * f, y * f, z * f}; }
    V operator*(V b) const { return {x * b.x, y * b.y, z * b.z}; }
    float dot(V b) const { return x * b.x + y * b.y + z * b.z; }
    V cross(V b) const { return {y * b.z - z * b.y, z * b.x - x * b.z, x * b.y - y * b.x}; }
    V unit() const { return *this * (1 / sqrtf(max(1.e-12f, dot(*this)))); }
    V rotate(float angle) const {
        return {x * cosf(angle) - y * sinf(angle), x * sinf(angle) + y * cosf(angle), z};
    }
};
constexpr V up{0, 0, 1}, east{1, 0, 0}, white{1, 1, 1};
using Tint = unsigned;
V rgb(Tint c) {
    return V{float(c >> 16 & 255), float(c >> 8 & 255), float(c & 255)} * (1 / 255.f);
}
constexpr Tint metal = 0x1000000, glow = 0x2000000, gold = metal + 0xfcb04b, brass = metal + 0xb4692b,
               silver = metal + 0xbadcf7, iron = metal + 0x475476, ink = 0x14142a, leather = 0x77352d,
               mint = glow + 0x5effee, sun = glow + 0xffdd68, fire = glow + 0xff531e, ivory = 0xfdeac1;
struct Face {
    V a, b, c;
    Tint col;
};
struct Model {
    vector<Face> faces;
    void tri(V a, V b, V c, Tint col) { faces.push_back({a, b, c, col}); }
    void quad(V a, V b, V c, V d, Tint col) {
        tri(a, b, c, col);
        tri(a, c, d, col);
    }
    // Join elliptical sections. Separate centres allow taper, bends and layered hems.
    void tube(V a, V b, V u, V v, float r, float s, Tint col, int n, float start = 0, bool cap = true) {
        auto rim = [&](float i) {
            float t = (i + .5f) * tau / n + start;
            return u * cosf(t) + v * sinf(t);
        };
        for (int i = 0; i < n; i++) {
            V j = rim(i), k = rim(i + 1);
            quad(a + j * r, a + k * r, b + k * s, b + j * s, col);
            if (cap) {
                if (r)
                    tri(a, a + k * r, a + j * r, col);
                if (s)
                    tri(b, b + j * s, b + k * s, col);
            }
        }
    }
    void skirt(V a, V b, float r, float s, Tint c, int n = 12, float ratio = .82f) {
        tube(a, b, east, {0, ratio, 0}, r, s, c, n);
    }
    void rod(V a, V b, float r, float s, Tint col, int n = 8) {
        V d = (b - a).unit(), u = d.cross(abs(d.z) > .94f ? east : up).unit();
        tube(a, b, u, d.cross(u), r, s, col, n);
    }
    void ball(V p, V size, Tint c, int n = 14) {
        int lat = n / 2 + 1;
        for (int i = 0; i < lat; i++) {
            float a = (i / float(lat) - .5f) * tau / 2, b = ((i + 1) / float(lat) - .5f) * tau / 2;
            tube(p + up * (sinf(a) * size.z), p + up * (sinf(b) * size.z), east * size.x, {0, size.y, 0},
                 cosf(a), cosf(b), c, n, 0, false);
        }
    }
    void orb(V p, float r, Tint c, int n = 12) { ball(p, white * r, c, n); }
    void crystal(V p, float r, float h, Tint c) {
        skirt(p - up * h, p, 0, r, c, 5, 1);
        skirt(p, p + up * h, r, 0, c, 5, 1);
    }
    void crescent(V p, float size, Tint c) {
        for (float s : {-1.f, 1.f}) {
            V a = p, b = p + V{.23f * s, 0, .15f} * size, d = p + V{.29f * s, 0, .49f} * size;
            rod(a, b, .12f * size, .08f * size, c);
            rod(b, d, .085f * size, 0, c);
        }
    }
    void hero(int type, int pose);
    void monster(int type, Tint shell, Tint light);
};
struct Page {
    int w, h;
    vector<unsigned char> data;
    Page(int w, int h) : w(w), h(h), data(w * h * 4) {}
    void save(string name) {
        png_image img{};
        img.version = PNG_IMAGE_VERSION;
        img.width = w;
        img.height = h;
        img.format = PNG_FORMAT_RGBA;
        if (!png_image_write_to_file(&img, ("Content/Art/" + name + ".png").c_str(), 0, data.data(), 0,
                                     nullptr))
            abort();
    }
};
RTCDevice device;
RTCRay ray(V p, V dir, float far) {
    RTCRay r{};
    r.org_x = p.x;
    r.org_y = p.y;
    r.org_z = p.z;
    r.dir_x = dir.x;
    r.dir_y = dir.y;
    r.dir_z = dir.z;
    r.tnear = .001f;
    r.tfar = far;
    r.mask = ~0u;
    return r;
}
// Supersample silhouettes and trace contact shadows with a fixed hemisphere sequence.
void bake(const Model &m, Page &out, int ox, int oy, int size, float yaw, float span, float elevation = .49f,
          float baseline = .79f, int samples = 3) {
    auto scene = rtcNewScene(device);
    auto geom = rtcNewGeometry(device, RTC_GEOMETRY_TYPE_TRIANGLE);
    int nf = m.faces.size();
    auto vertices =
        (V *)rtcSetNewGeometryBuffer(geom, RTC_BUFFER_TYPE_VERTEX, 0, RTC_FORMAT_FLOAT3, sizeof(V), 3 * nf);
    auto index =
        (unsigned *)rtcSetNewGeometryBuffer(geom, RTC_BUFFER_TYPE_INDEX, 0, RTC_FORMAT_UINT3, 12, nf);
    for (int i = 0; i < nf; i++) {
        auto f = m.faces[i];
        vertices[3 * i] = f.a.rotate(yaw);
        vertices[3 * i + 1] = f.b.rotate(yaw);
        vertices[3 * i + 2] = f.c.rotate(yaw);
        for (int j = 0; j < 3; j++)
            index[i * 3 + j] = i * 3 + j;
    }
    rtcCommitGeometry(geom);
    rtcAttachGeometry(scene, geom);
    rtcReleaseGeometry(geom);
    rtcCommitScene(scene);
    V eye{0, cosf(elevation), sinf(elevation)}, vertical = eye.cross(east) * -1;
    V light = V{-.62f, .48f, 1}.unit(), rim = V{.75f, -1, .64f}.unit();
    V directions[16];
    for (int i = 0; i < 16; i++) {
        float z = i * .125f - .9375f, a = 2.39996f * i;
        directions[i] = {cosf(a) * sqrtf(1 - z * z), sinf(a) * sqrtf(1 - z * z), z};
    }
#pragma omp parallel for schedule(dynamic, 4)
    for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++) {
            V sum{};
            int hits = 0;
            for (int j = 0; j < samples * samples; j++) {
                float u = (x + (j % samples + .5f) / samples) / size - .5f,
                      v = baseline - (y + (j / samples + .5f) / samples) / size;
                V start = (east * u + vertical * v) * span + eye * 10;
                RTCRayHit hit{};
                hit.ray = ray(start, eye * -1, 20);
                hit.hit.geomID = RTC_INVALID_GEOMETRY_ID;
                rtcIntersect1(scene, &hit);
                if (hit.hit.geomID == RTC_INVALID_GEOMETRY_ID)
                    continue;
                hits++;
                auto &nh = hit.hit;
                V n = V{nh.Ng_x, nh.Ng_y, nh.Ng_z}.unit();
                if (n.dot(eye) < 0)
                    n = n * -1;
                V p = start - eye * hit.ray.tfar + n * .002f;
                Tint col = m.faces[nh.primID].col;
                V base = rgb(col);
                if (col & glow) {
                    sum = sum + base * 1.25f + white * .09f;
                    continue;
                }
                auto visible = [&](V dir, float len) {
                    auto r = ray(p, dir, len);
                    rtcOccluded1(scene, &r);
                    return r.tfar > 0;
                };
                float occ = 0;
                for (int k = 0; k < 4; k++) {
                    V d = directions[(j * 5 + k * 3) % 16];
                    if (d.dot(n) < 0)
                        d = d * -1;
                    if (!visible(d, .5f))
                        occ += .16f;
                }
                V l = (light + directions[j % 16] * .22f).unit();
                float key = max(0.f, n.dot(l)) * (visible(l, 5) ? 1 : .12f);
                float edge = max(0.f, n.dot(rim)) * max(0.f, n.dot(rim));
                bool shiny = col & metal;
                float spec = powf(max(0.f, n.dot((eye + l).unit())), shiny ? 22.f : 10.f);
                V fill = V{.29f, .34f, .57f} + V{.14f, .15f, .12f} * n.z;
                V color = base * (fill + V{.94f, .84f, .67f} * key) + V{.24f, .62f, .92f} * edge +
                          V{1, .94f, .77f} * (spec * key * (shiny ? 1.18f : .16f));
                if (shiny)
                    color = color + V{.18f, .24f, .3f} * max(0.f, n.z);
                sum = sum + color * (1 - occ) + V{.027f, .028f, .055f};
            }
            if (!hits)
                continue;
            V v = sum * (255.f / hits);
            int k = ((y + oy) * out.w + x + ox) * 4;
            for (float c : {v.x, v.y, v.z})
                out.data[k++] = clamp(c, 0.f, 255.f);
            out.data[k] = 255 * hits / (samples * samples);
        }
    rtcReleaseScene(scene);
}

void Model::hero(int type, int pose) {
    Tint cape[] = {0x2661d3, 0x028662, 0xee3721, 0x039f9b}, trim[] = {mint, sun, fire, mint};
    Tint cloth = cape[type], jewel = trim[type], armor = type == 0 ? silver : type == 3 ? ivory : leather;
    bool attack = pose == 5;
    float stride = pose > 0 && pose < 5 ? sinf((pose - 1) * tau / 4) : 0;
    float rise = pose > 0 && pose < 5 ? (.12f * abs(stride)) : (attack ? .04f : 0);
    V hip{0, 0, .65f + rise}, chest = hip + V{0, .05f, .52f}, head = chest + V{0, 0, .74f};
    // Short, flared traveling cloak, lined with gold.
    V hem = hip + V{0, -.52f - .26f * abs(stride), -.37f + rise};
    skirt(hem, chest, .7f, .44f, cloth, 12, .46f);
    skirt(hem, hem + up * .06f, .705f, .69f, gold, 12, .46f);
    for (float s : {-1.f, 1.f}) {
        V foot{.25f * s, .12f + stride * s * .34f, .15f + (s * stride > 0 ? .1f : 0)};
        rod(hip + east * .22f * s, foot, .17f, .17f, ink);
        ball(foot, {.205f, .274f, .164f}, leather);
        skirt(foot + up * .1f, foot + up * .22f, .208f, .24f, brass);
        V shoulder = chest + east * (s * .45f);
        V hand = shoulder + V{.21f * s, .37f - .19f * stride * s, attack ? .2f : -.28f};
        rod(shoulder, hand, .18f, .144f, cloth);
        orb(shoulder, .264f, type == 0 ? gold : cloth);
        ball(shoulder + up * .07f, {.282f, .276f, .219f}, armor);
        orb(hand, .185f, leather);
        rod(hand, hand + (shoulder - hand) * .32f, .187f, .194f, gold);
    }
    skirt(hip - up * .14f, chest, .489f, .443f, armor);
    skirt(hip, chest - up * .33f, .49f, .455f, ink);
    crystal(hip + V{0, .39f, .08f}, .12f, .135f, gold);
    ball(chest + up * .095f, {.58f, .52f, .25f}, cloth);
    crystal(chest + V{0, .54f, .05f}, .136f, .19f, gold);
    crystal(chest + V{0, .61f, .05f}, .094f, .12f, jewel);
    ball(head, {.62f, .574f, .623f}, type == 0 ? silver : type == 3 ? ivory : cloth, 20);
    ball(head + V{0, .237f, -.08f}, {.525f, .437f, .463f}, ink, 20);
    for (float s : {-1.f, 1.f}) {
        ball(head + V{s * .204f, .645f, -.025f}, {.055f, .054f, .117f}, jewel);
        ball(head + V{s * .204f, .68f, -.004f}, {.032f, .037f, .077f}, glow + 0xffffce);
    }
    V hand = chest + V{.66f, .37f - .19f * stride, attack ? .2f : -.28f};
    if (type == 0) {
        skirt(head + up * .08f, head + up * .155f, .665f, .65f, gold, 16, 1);
        rod(head + V{0, .68f, -.325f}, head + V{0, .66f, .19f}, .056f, .11f, gold);
        // Swept indigo crest and winged helm.
        ball(head + V{0, -.16f, .6f}, {.14f, .575f, .3f}, cloth);
        rod(head + V{0, -.37f, .64f}, head + V{0, -1, .27f}, .18f, .01f, cloth);
        for (float s : {-1.f, 1.f}) {
            V ear = head + V{.54f * s, .086f, .056f};
            orb(ear, .162f, gold);
            for (int i = 0; i < 3; i++)
                rod(ear, ear + V{s * (.29f + .064f * i), -.22f, .62f - .17f * i}, .113f, 0, ivory, 5);
        }
        V guard = hand + V{.1f, .12f, .24f};
        rod(hand - up * .27f, guard, .066f, .066f, brass);
        rod(guard - east * .29f, guard + east * .29f, .07f, .07f, gold);
        V blade = attack ? V{.3f, 1.3f, .23f} : V{.34f, .25f, 1.17f};
        rod(guard, guard + blade * .78f, .164f, .12f, silver, 4);
        rod(guard + blade * .78f, guard + blade, .12f, 0, ivory, 4);
        V shield = chest + V{-.684f, .49f, -.145f};
        for (int i = 0; i < 3; i++)
            ball(shield + V{-.035f * i, .063f * i, 0}, {.486f - .055f * i, .18f, .594f - .065f * i},
                 i == 0   ? iron
                 : i == 1 ? gold
                          : cloth,
                 10);
        crystal(shield + V{-.095f, .303f, 0}, .133f, .32f, gold);
    } else if (type == 1) {
        // Folded hood and two long pinions.
        rod(head + up * .22f, head + V{-.29f, -.7f, .76f}, .54f, .02f, cloth);
        for (float s : {-1.f, 1.f}) {
            V ear = head + V{.51f * s, .31f, -.06f};
            rod(ear, ear + V{s * .34f, -.38f, .44f}, .127f, 0, gold);
            rod(head + V{0, .62f, .35f}, ear, .068f, .055f, ivory);
        }
        crystal(head + V{0, .624f, .31f}, .102f, .185f, gold);
        for (int i = 0; i < 2; i++) {
            V a = head + V{-.44f, 0, .352f};
            rod(a, a + V{-.51f - i * .18f, -.2f, .58f - i * .32f}, .136f, 0, i ? gold : ivory, 5);
        }
        V grip = hand + up * .08f;
        for (float s : {-1.f, 1.f}) {
            V elbow = grip + V{.19f, .17f, s * .5f}, tip = grip + V{.13f, -.13f, s * .884f};
            rod(grip, elbow, .083f, .06f, gold);
            rod(elbow, tip, .06f, .016f, ivory);
            rod(tip, grip + V{-.2f, -.45f, 0}, .014f, .014f, sun);
        }
    } else if (type == 2) {
        V brim = head + up * .192f;
        skirt(brim - up * .047f, brim, 1.01f, 1.065f, gold, 16, 1);
        skirt(brim, brim + up * .133f, 1.07f, .643f, 0xa92633, 16, 1);
        V tilt = brim + V{-.13f, -.06f, .65f};
        skirt(brim + up * .11f, tilt, .705f, .289f, cloth);
        skirt(tilt, tilt + V{-.56f, -.18f, .3f}, .29f, 0, cloth);
        skirt(brim + up * .12f, brim + up * .24f, .72f, .635f, ink);
        crystal(brim + V{0, .62f, .21f}, .14f, .203f, gold);
    } else {
        // Gilt antler crown.
        for (float s : {-1.f, 1.f}) {
            V a = head + east * (s * .415f) + up * .28f, b = a + V{s * .4f, 0, .24f};
            rod(a, b, .12f, .083f, gold);
            rod(b, b + V{s * .16f, -.1f, .46f}, .084f, 0, gold);
            rod(b, b + V{-s * .144f, .02f, .327f}, .077f, 0, ivory);
            rod(head + V{.455f * s, .29f, -.14f}, head + V{.695f * s, .186f, -.73f}, .164f, .05f, ivory);
            rod(head + V{0, .62f, .14f}, a, .061f, .063f, gold);
        }
        crystal(head + V{0, .62f, .21f}, .1f, .248f, mint);
        crystal(head + up * .82f, .127f, .23f, mint);
    }
    if (type >= 2) {
        V t = hand + V{.39f, attack ? .84f : .15f, attack ? .71f : 1.07f};
        rod(hand - (t - hand) * .77f, t, .05f, .057f, brass);
        crescent(t, 1.03f, gold);
        crystal(t + up * .344f, .168f, .246f, jewel);
        orb(t + up * .34f + V{0, .13f, 0}, .078f, type == 2 ? sun : glow + 0xffffff);
    }
}

void portraits() {
    Page portraits(1536, 384);
    for (int i = 0; i < 4; i++) {
        Model m;
        m.hero(i, 0);
        bake(m, portraits, i * 384, 0, 384, -.46f, 3.69f, .25f, .903f);
    }
    portraits.save("party");
}
void heroes() {
    Page sheet(16 * 144, 12 * 144);
    for (int i = 0; i < 4; i++)
        for (int pose = 0; pose < 6; pose++) {
            Model m;
            m.hero(i, pose);
            for (int dir = 0; dir < 8; dir++)
                bake(m, sheet, (dir + 8 * (pose % 2)) * 144, (3 * i + pose / 2) * 144, 144,
                     (dir - 2) * tau / 8, 4.14f, .485f, .809f, 2);
        }
    sheet.save("heroes");
}

enum Beast {
    Husk,
    Bug,
    Golem,
    Wisp,
    Caster,
    Knight,
    Sniper,
    Banner,
    Slime,
    Shroom,
    Wolf,
    Stone,
    Vine,
    Regent,
    Wyrm,
    King
};
struct Creature {
    const char *key;
    Beast type;
    Tint shell, light;
};
constexpr Creature beasts[] = {{"ash.thrall", Husk, 0xc39c8b, fire},
                               {"ash.mite", Bug, 0xff722c, sun},
                               {"ash.hulk", Golem, 0x95605a, fire},
                               {"ash.wisp", Wisp, 0xffb03a, sun},
                               {"ash.brand", Caster, 0xe3382b, sun},
                               {"mire.shambler", Husk, 0x819e42, 0xbaff42},
                               {"mire.leech", Bug, 0xb2d42c, 0xf6ff6a},
                               {"mire.hulk", Golem, 0x497848, 0xbaff42},
                               {"mire.fly", Wisp, 0xa9d246, 0xd4ff79},
                               {"mire.bloater", Shroom, 0xb348bd, 0xec99ff},
                               {"gild.conscript", Knight, 0xc4cce1, fire},
                               {"gild.skirmisher", Bug, gold, sun},
                               {"gild.ironclad", Golem, iron, sun},
                               {"gild.penitent", Wisp, ivory, sun},
                               {"gild.lancer", Sniper, 0xc82750, sun},
                               {"fodder.shambler", Husk, 0xcca27d, fire},
                               {"fodder.scurrier", Bug, 0xe09339, sun},
                               {"fodder.lumberer", Golem, 0x955dac, fire},
                               {"ironhorn", Golem, 0xc94636, fire},
                               {"emberseer", Caster, 0xff8a15, sun},
                               {"broodmatron", Bug, 0xa83864, 0xff5578},
                               {"mirefather", Slime, 0x578238, 0xbeff3c},
                               {"sporemother", Shroom, 0x9931bf, 0xff96cd},
                               {"warden", Knight, gold, fire},
                               {"duelist", Sniper, 0xb15bce, 0xed82ff},
                               {"gnawer", Wolf, 0xbd7852, fire},
                               {"skitterling", Bug, 0xedbd45, fire},
                               {"lobber", Shroom, 0x89ca2b, 0xd3ff4a},
                               {"cindertick", Bug, 0xff5219, sun},
                               {"brute", Golem, 0x8497b2, fire},
                               {"mender", Wisp, 0x29b596, mint},
                               {"sentinel", Caster, 0x9e58e1, 0xf3afff},
                               {"droplet", Slime, 0xadce4c, sun},
                               {"ooze", Slime, 0x729e2a, 0xb3ff30},
                               {"tunneler", Bug, 0x915530, sun},
                               {"mortar", Shroom, 0xcd6533, fire},
                               {"lashvine", Vine, 0x365a2d, 0xc1ff62},
                               {"pouncer", Wolf, 0xdf9533, fire},
                               {"hoarder", Husk, gold, sun},
                               {"wardstone", Stone, 0x3791af, mint},
                               {"revenant", Knight, 0xa0becf, fire},
                               {"carrier", Husk, 0xd95829, sun},
                               {"bulwark", Knight, gold, sun},
                               {"longshot", Sniper, ivory, sun},
                               {"standard", Banner, 0xd91547, sun},
                               {"veilblade", Sniper, 0x6a40ce, 0xe76aff},
                               {"root", Vine, 0x9d5732, 0xa1ff7f},
                               {"reflection", Caster, ivory, sun},
                               {"support.totem", Stone, gold, mint},
                               {"support.duskhound", Wolf, 0x447ee9, mint},
                               {"regent", Regent, 0xc32822, fire},
                               {"rootmaw", Wyrm, 0x668538, 0xb6ff48},
                               {"sovereign", King, gold, sun}};

void Model::monster(int t, Tint shell, Tint light) {
    light |= glow;
    bool boss = t >= Regent;
    V p{0, 0, 1.08f};
    if (t == Stone) {
        for (int i = 0; i < 4; i++)
            skirt(up * (.16f * i), up * (.16f * (i + 1)), .86f - i * .11f, .88f - i * .11f,
                  i % 2 ? shell : gold, 8, 1);
        crystal(up * 1.35f, .48f, .78f, light);
        for (int i = 0; i < 4; i++) {
            V d = V{.59f, 0, 0}.rotate(i * tau / 4 + .48f);
            rod(d + up * .35f, d * 1.3f + up * 1.42f, .18f, 0, brass);
        }
        return;
    }
    if (t == Wolf || t == Bug) {
        ball({0, -.34f, .81f}, {.664f, .67f, .55f}, shell, 10);
        ball({0, .429f, .88f}, {.59f, .51f, .486f}, t == Wolf ? shell : ink, 10);
        if (t == Wolf) {
            ball({0, .807f, .786f}, {.32f, .38f, .255f}, ink, 10);
            rod({0, -.7f, .73f}, {0, -1.34f, 1.42f}, .23f, 0, shell);
        }
        for (float s : {-1.f, 1.f}) {
            for (int i = 0; i < 3; i++) {
                V a{s * .426f, .43f - .443f * i, .71f}, b{s * .881f, a.y, .83f},
                    c{s * 1.065f, a.y + .15f, .065f};
                if (t == Bug) {
                    rod(a, b, .129f, .115f, iron);
                    rod(b, c, .132f, .03f, shell);
                } else if (i != 1)
                    rod(a, {a.x, a.y + .07f, .062f}, .17f, .11f, ink);
            }
            rod({s * .35f, .41f, 1}, {s * .657f, .18f, 1.664f}, .212f, 0, shell, 5);
            ball({s * .256f, .86f, .953f}, {.122f, .095f, .126f}, light);
            rod({s * .222f, .795f, .72f}, {s * .287f, 1.06f, .472f}, .09f, 0, ivory, 5);
        }
        crystal({0, -.367f, 1.33f}, .154f, .192f, light);
        return;
    }
    if (t == Vine || t == Wyrm) {
        for (int i = 0; i < 6; i++) {
            V v = V{1, 0, 0}.rotate(tau * i / 6);
            rod(v * .3f + up * .53f, v * 1.05f + up * .06f, .286f, .02f, 0x794133);
            rod(v * .61f + up * .416f, v * .975f + up * 1.28f, .22f, 0, shell);
        }
        skirt({0, 0, .1f}, {0, -.19f, 1.43f}, .54f, .34f, 0x6b3930);
        p.z = 1.56f;
    }
    if (t == Wisp) {
        crystal(p, .57f, 1.035f, shell);
        for (float s : {-1.f, 1.f})
            rod(p + east * s * .3f, p + V{1.05f * s, -.41f, .447f}, .221f, 0, light);
    } else if (t == Slime || t == Shroom) {
        ball(up * .642f, {.948f, .89f, .7f}, shell, 12);
        for (int i = 0; i < 5; i++)
            orb(V{.63f, 0, .23f}.rotate(tau * i / 5), .33f, shell);
    } else if (t != Vine && t != Wyrm) {
        bool heavy = t == Golem || t == Knight || boss;
        skirt(up * .12f, p + up * .137f, .553f, heavy ? .76f : .43f, t == Caster || boss ? shell : iron);
        for (float s : {-1.f, 1.f}) {
            ball({s * .312f, .17f, .18f}, {.258f, .365f, .21f}, ink, 8);
            V a{(heavy ? .698f : .51f) * s, 0, 1.155f}, b = a + V{.065f * s, .48f, -.41f};
            rod(a, b, .171f, .141f, ink);
            orb(b, heavy ? .329f : .192f, heavy ? shell : iron, 8);
            if (heavy) {
                orb(a, .415f, shell, 8);
                rod(a + up * .21f, a + V{s * .25f, 0, .684f}, .145f, 0, boss ? gold : ivory, 5);
            }
            if (t == Caster || t == Sniper || boss)
                crystal(a + up * .23f, .215f, .476f, light);
            if (t == Knight && s < 0)
                ball(b + V{0, .23f, .08f}, {.407f, .167f, .65f}, gold, 8);
            if (t == Banner || t == Sniper) {
                if (s > 0)
                    rod(b - up * .55f, b + V{.24f, .2f, 1.414f}, .064f, .044f, gold);
                if (t == Banner && s > 0)
                    skirt(b + up * .84f, b + up * 1.42f, .32f, .34f, shell, 4, .27f);
            }
        }
        p.z = 1.418f;
    }
    if (t == Shroom) {
        skirt(up * 1.29f, up * 1.48f, 1.04f, 1.06f, ivory);
        skirt(up * 1.48f, up * 1.94f, 1.08f, .48f, shell);
        for (int i = 0; i < 7; i++)
            orb(V{.726f, 0, 1.743f}.rotate(tau * i / 7), .106f, light, 6);
    }
    if (t == Slime || t == Shroom)
        p = {0, .256f, .834f};
    if (t != Wisp)
        ball(p, {.695f, .614f, .586f}, shell, 12);
    ball(p + V{0, .32f, -.079f}, {.591f, .42f, .37f}, ink, 12);
    for (float s : {-1.f, 1.f}) {
        V eye = p + V{s * .215f, .706f, -.041f};
        rod(eye - east * (.126f * s) - up * .06f, eye + east * (s * .136f) + up * .072f, .071f, .10f, light);
        if (t != Wisp && t != Shroom) {
            V a = p + V{s * .48f, .15f, .18f};
            rod(a, a + V{s * .38f, -.24f, .48f}, .199f, 0, t == Golem || boss ? ivory : shell, 5);
        }
        if (t == Wyrm || t == Vine || t == Husk || t == Slime) {
            V jaw = p + V{.323f * s, .653f, -.27f};
            rod(jaw, jaw + up * (boss ? .425f : .206f), .091f, 0, ivory, 5);
        }
    }
    if (t == Knight || t == Banner || t == Caster || t == Sniper || boss) {
        skirt(p + up * .11f, p + up * .205f, .74f, .708f, gold, 12, 1);
        crystal(p + V{0, .718f, .2f}, .105f, .191f, light);
    }
    if (boss) {
        for (int i = -2; i <= 2; i++) {
            V d{cosf(i * .564f + tau / 4), sinf(i * .564f + tau / 4), 0};
            rod(p + d * .573f + up * .11f, p + d * .788f + up * (1.053f - .174f * abs(i)), .167f, 0,
                t == Wyrm ? shell : gold, 5);
        }
        for (float s : {-1.f, 1.f})
            for (int i = 0; i < 4; i++) {
                V a{s * .432f, -.322f, 1.12f}, b{s * (1.03f + .09f * i), -.642f, 2.31f - i * .416f};
                rod(a, b, .259f, .032f, t == King ? ivory : t == Wyrm ? 0x854038 : 0x45223e, 5);
                crystal(b, .086f, .164f, light);
            }
    }
}
void enemies() {
    Page sheet(16 * 112, ((size(beasts) + 1) / 2) * 112);
    ofstream map("Content/Art/cast.txt");
    for (int i = 0; i < int(size(beasts)); i++) {
        auto b = beasts[i];
        map << b.key << '\n';
        Model m;
        m.monster(b.type, b.shell, b.light);
        for (int dir = 0; dir < 8; dir++)
            bake(m, sheet, (dir + 8 * (i % 2)) * 112, (i / 2) * 112, 112, (dir - 2) * tau / 8,
                 b.type >= Regent ? 3.7f : 3.06f, .48f, .772f, 2);
    }
    sheet.save("beasts");
}
void pillars() {
    Page sheet(256 * 4, 256);
    for (int i = 0; i < 4; i++) {
        Model m;
        Tint base = 0x465373, cap = 0x8996b0;
        auto ring = [&](float a, float b, float r, float s, Tint c) {
            m.skirt(up * a, up * b, r, s, c, 10, 1);
        };
        ring(0, .15f, 1, .98f, base);
        ring(.15f, .25f, .98f, .84f, cap);
        ring(.25f, .33f, .83f, .83f, brass);
        ring(.33f, 1.14f, .788f, .663f, base);
        for (int k = 0; k < 10; k++) {
            V v = V{.706f, 0, 0}.rotate(k * tau / 10);
            m.rod(v + up * .35f, v * .86f + up * 1.12f, .079f, .067f, 0x293755, 6);
        }
        ring(1.09f, 1.18f, .76f, .79f, gold);
        ring(1.18f, 1.37f, .8f, .94f, base);
        ring(1.37f, 1.46f, .94f, .875f, cap);
        ring(1.46f, 1.47f, .756f, .756f, brass);
        ring(1.47f, 1.49f, .65f, .65f, ink);
        for (int k = 0; k < 5; k++) {
            V v = V{.416f, 0, 0}.rotate(k * tau / 5);
            m.crystal(up * 1.56f + v, .178f, .206f, i == 0 ? base : brass);
        }
        Tint core[] = {0x7286a0, fire, mint, sun};
        m.crystal(up * (i ? 1.855f : 1.55f), .34f, i ? .58f : .21f, core[i]);
        bake(m, sheet, 256 * i, 0, 256, .185f, 2.93f, .705f, .748f, 3);
    }
    sheet.save("columns");
}
int main() {
    device = rtcNewDevice("threads=4");
    portraits();
    heroes();
    enemies();
    pillars();
    rtcReleaseDevice(device);
}
