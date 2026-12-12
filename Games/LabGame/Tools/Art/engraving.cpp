// Vector artwork at native resolution. No input images.
#include <cairo/cairo.h>
#include <cmath>
#include <algorithm>
#include <random>
#include <fstream>
#include <string>
#include <vector>
#include <array>
using namespace std;
using C = unsigned;
constexpr double pi = M_PI;
constexpr C cream = 0xfff0c4, amber = 0xfeb347, navy = 0x080f22, aqua = 0x74f4ed;
cairo_t *g;
mt19937 rng(7891);
double rnd(double a = 0, double b = 1) {
    return a + (b - a) * double(rng()) / rng.max();
}
C mix(C a, C b, double f) {
    C c = 0;
    for (int s : {0, 8, 16})
        c |= unsigned((a >> s & 255) * (1 - f) + (b >> s & 255) * f) << s;
    return c;
}
void begin(int w, int h) {
    auto surf = cairo_image_surface_create(CAIRO_FORMAT_ARGB32, w, h);
    g = cairo_create(surf);
    cairo_surface_destroy(surf);
    cairo_set_line_join(g, CAIRO_LINE_JOIN_ROUND);
}
void save(string name) {
    if (cairo_surface_write_to_png(cairo_get_target(g), ("Content/Art/" + name + ".png").c_str()))
        abort();
    cairo_destroy(g);
}
void color(C c, double a = 1) {
    cairo_set_source_rgba(g, (c >> 16) / 255., (c >> 8 & 255) / 255., (c & 255) / 255., a);
}
void line(double x, double y, double u, double v, double w, C c, double a = 1) {
    color(c, a);
    cairo_set_line_width(g, w);
    cairo_move_to(g, x, y);
    cairo_line_to(g, u, v);
    cairo_stroke(g);
}
void box(double x, double y, double w, double h, C c, double a = 1) {
    color(c, a);
    cairo_rectangle(g, x, y, w, h);
    cairo_fill(g);
}
void disk(double x, double y, double r, C c, double a = 1, double w = 0) {
    color(c, a);
    cairo_arc(g, x, y, r, 0, 2 * pi);
    if (w) {
        cairo_set_line_width(g, w);
        cairo_stroke(g);
    } else
        cairo_fill(g);
}
void path(initializer_list<double> points) {
    auto i = points.begin();
    cairo_move_to(g, *i, i[1]);
    for (i += 2; i < points.end(); i += 2)
        cairo_line_to(g, *i, i[1]);
}
void poly(C c, initializer_list<double> points, double a = 1) {
    path(points);
    color(c, a);
    cairo_fill(g);
}
void stroke(C c, double width, initializer_list<double> points, double a = 1) {
    path(points);
    color(c, a);
    cairo_set_line_width(g, width);
    cairo_stroke(g);
}
void stop(cairo_pattern_t *p, double t, C c, double a = 1) {
    cairo_pattern_add_color_stop_rgba(p, t, (c >> 16) / 255., (c >> 8 & 255) / 255., (c & 255) / 255., a);
}
void paint(cairo_pattern_t *p, double x, double y, double w, double h) {
    cairo_set_source(g, p);
    cairo_pattern_destroy(p);
    cairo_rectangle(g, x, y, w, h);
    cairo_fill(g);
}
void bloom(double x, double y, double r, C c, double a = 1) {
    auto p = cairo_pattern_create_radial(x, y, 0, x, y, r);
    stop(p, 0, c, a);
    stop(p, .36, c, a * .42);
    stop(p, 1, c, 0);
    paint(p, x - r, y - r, 2 * r, 2 * r);
}
void local(double x, double y, double angle = 0, double scale = 1) {
    cairo_save(g);
    cairo_translate(g, x, y);
    cairo_rotate(g, angle);
    cairo_scale(g, scale, scale);
}
void pop() {
    cairo_restore(g);
}
void star(double x, double y, double r, C c, double a = 1) {
    poly(c,
         {x, y - r, x + r * .16, y - r * .16, x + r * .68, y, x + r * .16, y + r * .16, x, y + r, x - r * .16,
          y + r * .16, x - r * .68, y, x - r * .16, y - r * .16},
         a);
}
void compass(double r, C c, double alpha) {
    for (double f : {.24, .3, .63, .66, .85, .96, 1.})
        disk(0, 0, r * f, c, alpha, r * (f == .85 ? .014 : .006));
    for (int i = 0; i < 64; i++) {
        local(0, 0, i * pi / 32);
        line(0, -r * .95, 0, -r * (i % 4 ? .91 : .86), r * .008, c, alpha);
        if (i % 8 == 0) {
            double h = (i % 16 ? .754 : 1.04) * r;
            poly(c, {0, -h, r * .106, -r * .27, 0, -r * .137, -r * .106, -r * .27}, alpha * .5);
            poly(c, {0, -h, r * .106, -r * .27, 0, -r * .137}, alpha);
            stroke(c, r * .006, {r * .104, -r * .27, r * .293, -r * .294, r * .28, -r * .1}, alpha);
        }
        if (i % 8 == 4)
            star(0, -r * .82, r * .053, c, alpha * 1.6);
        pop();
    }
    star(0, 0, r * .18, c, alpha * 2);
}
void grove(double x, double y, double s, C c) {
    local(x, y, 0, s);
    bloom(0, 0, 49, 0x080f1c, .72);
    for (int i = 0; i < 22; i++) {
        local(rnd(-20, 20), rnd(-10, 10), rnd(0, pi * 2), rnd(.4, 1.1));
        C tip = mix(c, 0x80cec2, rnd(.03, .31));
        poly(0x101a2b, {0, 0, 5, -12, 2, -28, -5, -11});
        poly(tip, {0, 0, 4, -12, 1, -29, -4, -11});
        poly(c, {0, 0, 1, -29, -4, -11});
        pop();
    }
    pop();
}
// The Mire's leaf rosette and the Bastion's golden sunburst.
void crest(int act) {
    if (act == 1) {
        compass(455, 0x73a7b3, .25);
        compass(158, 0xecc88d, .28);
    } else if (act == 2) {
        for (int i = 0; i < 12; i++) {
            local(0, 0, i * pi / 6);
            color(0x64dbc1, .24);
            cairo_set_line_width(g, 4);
            cairo_move_to(g, 0, 0);
            cairo_curve_to(g, -33, -158, -186, -239, 0, -432);
            cairo_curve_to(g, -27, -295, 173, -216, 0, 0);
            cairo_stroke(g);
            for (double d : {150, 178, 206, 234, 262}) {
                poly(0x84e7bf, {-13., -d, 16., -d - 20, 31., -d - 49, 1., -d - 30}, .22);
                poly(0x84e7bf, {-13., -d, -36., -d - 20, -51., -d - 49, -21., -d - 30}, .13);
            }
            disk(0, -433, 11, 0xd4e986, .35);
            pop();
        }
        disk(0, 0, 455, 0x90d4a9, .22, 6);
        disk(0, 0, 465, 0x90d4a9, .34, 2);
        compass(107, 0x93d9ce, .37);
    } else {
        for (int i = 0; i < 32; i++) {
            local(0, 0, i * pi / 16);
            double h = (i % 2) ? 329 : 415;
            poly(0xf8d17d, {0, -h, 24, -215, 0, -184, -24, -215}, .12);
            poly(0xf8d17d, {0, -h, 24, -215, 0, -184}, .21);
            if (i % 2)
                star(0, -391, 28, 0xffcf70, .4);
            for (double x : {-1., 1.})
                line(0, -454, x * 44, -420, 4, 0xe6bf7d, .42);
            pop();
        }
        for (int r : {166, 178, 433, 467})
            disk(0, 0, r, 0xe2b172, .46, r == 467 ? 7 : 3);
        poly(0xf4ca70, {-110, -54, -52, -18, 0, -89, 52, -18, 110, -54, 88, 36, -88, 36}, .35);
        box(-86, 45, 172, 17, 0xe6b389, .47);
        star(0, -16, 22, navy, .65);
    }
}
void court(int act) {
    begin(1800, 1200);
    box(0, 0, 1800, 1200, 0x192136);
    for (int j = 0; j < 20; j++) {
        for (double x = -rnd(0, 72); x < 1800;) {
            double y = j * 60, w = rnd(68, 139), d = rnd(3, 10), h = 59;
            C c = mix(0x222e43, 0x364961, rnd(.1, .82));
            local(x, y);
            poly(0x10162b, {0, d, d, 0, w - d, 0, w, d, w, h - d, w - d, h, d, h, 0, h - d});
            poly(c, {1, d, d, 1, w - d, 1, w - 1, d, w - 1, h - d, w - d, h - 2, d, h - 2, 1, h - d});
            stroke(0x85acc1, 1.6, {1, h * .61, 1, d, d, 1, w - d, 1}, .33);
            poly(0x6da4b2, {2, d, d + 1, 2, w * .56, 2, 12, 6}, .12);
            for (int i = 0; i < 6; i++) {
                double a = rnd(5, w - 13), b = rnd(6, h - 10);
                poly(i % 2 ? 0x081223 : 0x9baed9, {a, b, a + 8, b - 1, a + 4, b + 3}, rnd(.03, .17));
            }
            if (rnd() < .24) {
                double a = rnd(20, w - 20);
                stroke(0x0f1b30, 1.5, {a, 0, a + 7, 7, a - 2, 18, a, 22, a - 8, 34}, .72);
                line(a - 2, 18, a + 11, 15, 1, 0x101c27, .64);
            }
            pop();
            x += w;
        }
    }
    for (int i = 0; i < 235; i++)
        bloom(rnd(0, 1800), rnd(0, 1200), rnd(45, 241), i % 4 ? 0x081220 : 0x345f73, rnd(.03, .28));
    local(900, 600);
    disk(0, 0, 461, 0x101d32, .26);
    crest(act);
    pop();
    for (int i = 0; i < 4; i++) {
        local(i == 1 || i == 2 ? 1800 : 0, i >= 2 ? 1200 : 0, i * pi / 2);
        double length = i % 2 ? 1200 : 1800;
        for (int j : {33, 40, 67})
            line(0, j, length, j, j == 40 ? 4 : 2, 0x8c978c, .52);
        for (double x = 35; x < length; x += 64)
            star(x, 53, 9, 0xc0ad79, .46);
        auto p = cairo_pattern_create_linear(0, 0, 0, 187);
        stop(p, 0, 0x050c1f, .88);
        stop(p, 1, 0x070b1f, 0);
        paint(p, 0, 0, length, 187);
        for (int j = 0; j < 25; j++)
            grove(rnd(0, length), rnd(0, 32), rnd(.35, 1.18), 0x133439);
        pop();
    }
    for (int i = 0; i < 145; i++) {
        double x = rnd(0, 1800), y = rnd(0, 1200);
        if (i % 3 == 0)
            grove(x, y, rnd(.15, .43), 0x152939);
        for (int k = 0; k < 8; k++) {
            local(x + rnd(-30, 30), y + rnd(-25, 25), rnd(0, pi), rnd(.4, 1.5));
            poly(k % 2 ? 0xc19756 : 0x6faba8, {0, 0, 4, 0, 6, 6}, rnd(.12, .49));
            pop();
        }
    }
    for (int i = 0; i < 16; i++) {
        local(rnd(0, 2300), 0, .54);
        auto p = cairo_pattern_create_linear(0, 0, 180, 0);
        stop(p, 0, aqua, 0);
        stop(p, .38, 0x67abce, .073);
        stop(p, 1, aqua, 0);
        paint(p, 0, 0, 180, 1520);
        pop();
    }
    if (act == 2) {
        box(0, 0, 1800, 1200, 0x0b4536, .28);
        for (int i = 0; i < 60; i++) {
            local(rnd(0, 1800), i % 2 ? 0 : 1200, i % 2 ? pi : 0);
            double h = rnd(15, 210);
            for (double z = 0; z < h; z += 26)
                grove(sin(.04 * z) * 16, z, rnd(.5, 1.3), 0x255640);
            bloom(0, h, 41, 0x9aca6a, .21);
            for (int j = 0; j < 7; j++)
                disk(rnd(-22, 26), h + rnd(-14, 38), rnd(1.2, 3.8), 0xd2ed90, rnd(.2, .8));
            pop();
        }
    } else if (act == 3) {
        box(0, 0, 1800, 1200, 0x3e1931, .21);
        for (int i : {0, 1}) {
            local(i ? 1800 : 0, i ? 1200 : 0, i * pi);
            for (int k : {0, 1}) {
                local(k ? 1800 : 0, 0, k * pi / 2);
                double l = k ? 1200 : 1800;
                box(0, 46, l, 83, 0x611e37, .58);
                for (double y : {52, 63, 112, 123})
                    line(0, y, l, y, 3, 0xeab773, .56);
                for (double x = 40; x < l; x += 70)
                    star(x, 87, 20, 0xffca79, .42);
                pop();
            }
            pop();
        }
    }
    save(act == 2 ? "mire" : act == 3 ? "bastion" : "court");
}
void pine(double x, double y, double h, C c) {
    local(x, y, 0, h * .01);
    poly(c, {-2, 0, 0, -100, 2, 0});
    for (int i = 1; i < 23; i++) {
        double r = i * .98, t = i * 4 - 100;
        for (int s : {1, -1})
            poly(c,
                 {0, t, s * r * rnd(.54, 1.08), t + 12, s * r * .41, t + 10, s * r * .57, t + 14, 0, t + 9});
    }
    pop();
}
void tower(double x, double y, double h, double w, C c, bool flag) {
    double t = y - h, roof = t - w * 1.52;
    box(x - w / 2, t, w, h, c);
    C rim = mix(c, 0xa0e7e1, .26);
    box(x - w * .5, t, w * .076, h, rim, .8);
    box(x - w * .42, t, w * .38, h, rim, .22);
    poly(c, {x - w * .72, t + 1, x, roof, x + w * .72, t + 1});
    poly(rim, {x - w * .72, t + 1, x, roof, x - w * .32, t + 1}, .75);
    line(x, t, x, roof - 29, 3, c);
    if (flag) {
        poly(0xbe3c42, {x, roof - 28, x + 29, roof - 35, x + 52, roof - 33, x + 83, roof - 42, x + 57,
                        roof - 24, x + 29, roof - 22, x, roof - 14});
        disk(x, roof - 30, 3, cream);
    }
    for (int k = 0; k < 3; k++) {
        double band = t + 7 + k * h * .375;
        box(x - w * .58, band, w * 1.16, 7, c);
        box(x - w * .58, band, w * 1.16, 1.4, rim);
        for (int j = -1; j < 2; j++) {
            double xx = x + j * w * .274, yy = band + 18;
            if (yy + 10 > y)
                continue;
            double f = rnd();
            box(xx - w * .04, yy, w * .08, w * .263, f < .51 ? navy : cream, .87);
            if (f >= .51)
                bloom(xx, yy + 4, 19, amber, .56);
        }
    }
}
void skyline() {
    begin(1920, 1080);
    auto sky = cairo_pattern_create_linear(0, 0, 0, 1080);
    stop(sky, 0, 0x080d29);
    stop(sky, .33, 0x184463);
    stop(sky, .65, 0x80cec3);
    stop(sky, .86, 0x1f4965);
    stop(sky, 1, navy);
    paint(sky, 0, 0, 1920, 1080);
    for (int i = 0; i < 955; i++) {
        double x = rnd(0, 1920), y = rnd(0, 540);
        if (i % 31)
            disk(x, y, rnd(.3, 1.7), cream, rnd(.14, .8));
        else
            star(x, y, rnd(4, 11), cream, .78);
    }
    double mx = 1328, my = 352;
    bloom(mx, my, 667, 0x9feef3, .65);
    disk(mx, my, 253, 0x9ce8ff, .41, 1);
    disk(mx, my, 200, 0x9ce8ff, .52, 1);
    disk(mx, my, 183, 0xd1ffff, .23, 5);
    disk(mx, my, 172, 0xffffda);
    for (int i = 0; i < 180; i++) {
        double x = rnd(100, 1900), y = rnd(240, 670), w = rnd(60, 520);
        poly(i % 2 ? 0xa9dace : 0x437b94,
             {x - w, y, x - 21, y - rnd(4, 26), x + w * .37, y - 6, x + w, y, x, y + 5}, rnd(.04, .31));
    }
    for (int j = 0; j < 3; j++) {
        C c = j == 0 ? 0x437891 : j == 1 ? 0x285069 : 0x16314d;
        for (double x = -20; x < 2040; x += rnd(41, 143)) {
            double y = rnd(348, 625) + j * 135 - abs(x - 1350) * .26;
            if (abs(x - 1350) < 260)
                y += 250;
            poly(c, {x - 210, y + 310, x - 55, y + 97, x, y, x + 24, y + 34, x + 32, y + 26, x + 302, y + 350,
                     x + 302, 1080, x - 210, 1080});
            poly(0xbbf3e7,
                 {x, y, x + 24, y + 34, x + 32, y + 26, x + 107, y + 118, x + 45, y + 78, x + 57, y + 110},
                 .14);
        }
        bloom(1300, 716, 820, 0x8debe2, .48);
    }
    // Causeway over the mist, on piers with pointed arches.
    for (int i = 0; i < 12; i++) {
        double x = 450 + 121 * i;
        poly(0x162d46, {x - 60, 602, x + 62, 602, x + 62, 632, x + 28, 665, x + 16, 713,
                        x + 16, 989, x - 16, 989, x - 16, 713, x - 28, 665, x - 60, 633});
        box(x - 17, 652, 6, 360, 0x2d5161);
        box(x - 24, 700, 48, 9, 0x11283f);
    }
    box(388, 596, 1452, 10, 0x90bfb1);
    for (int i = 0; i < 69; i++)
        box(398 + i * 21, 586, 11, 11, 0x172b43);
    for (int i = 0; i < 7; i++)
        tower(1106 + 56 * i, 612, rnd(92, 185), rnd(26, 41), 0x2b5266, false);
    tower(1240, 597, 270, 69, 0x162943, true);
    tower(1320, 582, 205, 53, 0x13253f, false);
    tower(1170, 605, 168, 41, 0x1c3751, true);
    for (int i = 0; i < 6; i++)
        tower(1090 + i * 63, 660, rnd(92, 171), rnd(37, 54), 0x11223b, i % 3 == 0);
    for (int i = 0; i < 88; i++) {
        double x = rnd(940, 1570), y = 566 + abs(x - 1245) * .51 + rnd(-34, 55);
        poly(i % 2 ? 0x10213a : 0x132940,
             {x - 107, y + 220, x - 34, y, x, y - 19, x + 43, y + 13, x + 64, 1080, x - 52, 1080});
        pine(x, y + 21, rnd(25, 126), 0x12263a);
    }
    for (int i = 0; i < 24; i++) {
        double x = rnd(650, 1790), y = rnd(684, 970);
        local(x, y);
        cairo_scale(g, 1, .166);
        bloom(0, 0, rnd(215, 580), 0x63bfc3, .27);
        pop();
    }
    for (int i = 0; i < 14; i++) {
        double x = rnd(1400, 1640), y = rnd(305, 456);
        local(x, y, rnd(-.62, .36), rnd(.4, 1.13));
        poly(0x10273a, {-14, -6, -5, -5, 0, -1, 7, -4, 12, -2, 6, -2, 0, 3, -6, -3});
        pop();
    }
    for (int j = 0; j < 2; j++) {
        C c = j ? 0x080f20 : 0x112337;
        for (double x = 0; x < 2000; x += rnd(12, 48)) {
            double y = 965 - abs(x - 1220) * .31 + 120 * j + rnd(-30, 20);
            pine(x, y, rnd(40, 264), c);
            poly(c, {x - 93, 1080, x - 55, y + 21, x, y - 27, x + 81, y + 12, x + 153, 1080});
        }
    }
    for (int i = 0; i < 27; i++) {
        double x = 1266 + sin(i * .18) * 83, y = 814 + 10 * i;
        poly(0x11192c,
             {x - 62 - i * 10, y, x + 62 + i * 10, y, x + 106 + i * 12, y + 36, x - 106 - i * 12, y + 36});
        line(x - 62 - i * 10, y, x + 62 + i * 10, y, 3, 0x385265);
    }
    for (double x : {1025, 1538}) {
        double y = x == 1025 ? 907 : 972;
        box(x - 36, y - 161, 72, 270, navy);
        box(x - 51, y - 166, 102, 18, 0x273c50);
        poly(0xbc7347, {x - 36, y - 148, x + 36, y - 148, x + 36, y - 106, x - 36, y - 124}, .5);
        for (int i = 0; i < 80; i++) {
            double h = rnd(0, 76);
            double a = x + rnd(-26, 26) * (1 - h / 80) + h * .14;
            poly(i % 3 ? amber : cream, {a - 7, y - 166, a, y - 179 - h, a + 9, y - 166}, .42);
        }
        bloom(x, y - 179, 152, 0xff781e, .7);
        bloom(x, y - 189, 54, cream, .84);
    }
    for (int i = 0; i < 92; i++)
        disk(rnd(652, 1900), rnd(691, 1080), rnd(.56, 2.2), amber, rnd(.35, 1));
    auto shade = cairo_pattern_create_linear(0, 0, 1090, 0);
    stop(shade, 0, 0x070d1d, .98);
    stop(shade, .47, 0x081020, .91);
    stop(shade, 1, 0x080d1a, 0);
    paint(shade, 0, 0, 1920, 1080);
    save("citadel");
}

// Hand drawn marks in a 100-unit square, origin at the centre.
enum Mark {
    Sweep,
    Rush,
    Stomp,
    Spear,
    Horn,
    Rift,
    Quick,
    Lance,
    Rain,
    Roll,
    Snare,
    Volley,
    Bolt,
    Tide,
    Arc,
    Flicker,
    Frost,
    Skyfall,
    Spirit,
    Grove,
    Totem,
    Hex,
    Ward,
    Pack,
    Oak,
    Glass,
    Fist,
    Prism,
    Wing,
    Coin,
    Cup,
    Plate,
    Lens,
    Heart,
    Storm,
    Wind,
    Skull,
    Lamp,
    Locket,
    Coil,
    Boot,
    Shell,
    Water,
    Crown,
    Split,
    Pierce,
    Chain,
    Fork,
    Seek,
    Expand,
    Condense,
    Time,
    Haste,
    Repeat,
    Power,
    Flame,
    Ice,
    Static,
    Blade,
    Drop,
    Impact,
    Blast,
    Swarm,
    Spring,
    Pulse,
    Conduit,
    Quake,
    Star,
    Feather,
    Life,
    Heal,
    Socket
};
struct Icon {
    const char *key;
    C tint;
};
constexpr Icon icons[] = {{"vanguard.sweep", 0x51b2ff},
                          {"vanguard.rush", 0x3379ff},
                          {"vanguard.stomp", 0xff9b34},
                          {"vanguard.spear", 0x62dbff},
                          {"vanguard.bellow", 0xff7c14},
                          {"vanguard.rift", 0xff3527},
                          {"marksman.quickdraw", 0x28d7a1},
                          {"marksman.lance", 0x4ab136},
                          {"marksman.hailfall", 0x73dee4},
                          {"marksman.roll", 0xe8c456},
                          {"marksman.snare", 0xf68421},
                          {"marksman.volley", 0x4ae855},
                          {"mage.cinderbolt", 0xff6722},
                          {"mage.tide", 0xff4212},
                          {"mage.arclash", 0x4569ff},
                          {"mage.flicker", 0xab5cff},
                          {"mage.rimenova", 0x45ddff},
                          {"mage.skyfall", 0xff3610},
                          {"support.spiritbolt", 0x3dedca},
                          {"support.verdant", 0x50c645},
                          {"support.totem", 0xffac29},
                          {"support.hex", 0xc042bf},
                          {"support.ward", 0x1dc4a5},
                          {"support.pack", 0x7780ff},
                          {"relic.ironbark", 0x87bf47},
                          {"relic.hourglass", 0x579eff},
                          {"relic.gauntlet", 0xff7a37},
                          {"relic.prism", 0xae75ff},
                          {"relic.anklet", 0x3ed1bf},
                          {"relic.coin", 0xffb52f},
                          {"relic.chalice", 0xed2345},
                          {"relic.stoneplate", 0x527699},
                          {"relic.lens", 0x20aaff},
                          {"relic.emberheart", 0xf66c20},
                          {"relic.storm", 0xf6c02f},
                          {"relic.secondwind", 0x40b79a},
                          {"relic.carrion", 0xab32bc},
                          {"relic.pyrelantern", 0xff642a},
                          {"relic.rimelocket", 0x68bffe},
                          {"relic.stormcoil", 0xe1b336},
                          {"relic.wayfarer", 0xff5733},
                          {"relic.packhorn", 0xbf8028},
                          {"relic.overflow", 0x4ddf8a},
                          {"relic.covenant", 0xbfc4fb},
                          {"gem.splitshot", 0x36d886},
                          {"gem.piercing", 0x36d886},
                          {"gem.arcing", 0x36d886},
                          {"gem.forking", 0x36d886},
                          {"gem.seeking", 0x36d886},
                          {"gem.widening", 0x509cff},
                          {"gem.condensing", 0x509cff},
                          {"gem.lingering", 0x509cff},
                          {"gem.quickening", 0xffb92f},
                          {"gem.echoing", 0xffb92f},
                          {"gem.overcharge", 0xff4847},
                          {"gem.kindling", 0xff4847},
                          {"gem.frostbite", 0xff4847},
                          {"gem.static", 0xff4847},
                          {"gem.keen", 0xff4847},
                          {"gem.siphon", 0xffb92f},
                          {"gem.impact", 0xffb92f},
                          {"gem.detonating", 0xff4847},
                          {"gem.swarmcall", 0x7ede54},
                          {"gem.wellspring", 0x7ede54},
                          {"gem.quickpulse", 0xffb92f},
                          {"gem.conduit", 0x36d886},
                          {"gem.aftershock", 0xffb92f},
                          {"gem.catalyst", 0xff4847},
                          {"gem.tailwind", 0xffb92f},
                          {"life", 0xee3855},
                          {"heal", 0x37edab},
                          {"socket", 0xb5c7e4}};
static_assert(size(icons) == Socket + 1);
void arrow(double x, double y, double angle, double size, C f, C t) {
    local(x, y, angle, size);
    poly(f, {0, -42, 15, -9, 4, -15, 3, 27, 9, 20, 9, 32, 0, 40, -9, 32, -9, 20, -3, 27, -4, -15, -15, -9});
    poly(t, {0, -39, 13, -12, 0, -18});
    pop();
}
void mark(Mark m, C f, C t, C b) {
    switch (m) {
    case Sweep:
    case Blade:
        if (m == Sweep) {
            poly(f, {-42, -23, -29, -6, -5, 4, 36, 9, 13, 16, -11, 15, -33, 6, -42, -8});
            poly(t, {-39, 13, -1, 22, 22, 20, -8, 26, -32, 23});
        }
        local(0, 0, .72);
        poly(f, {0, -45, 10, -23, 6, 16, -6, 16, -10, -23});
        poly(t, {0, -41, 8, -23, 5, 14, 0, 14});
        box(-3, 15, 6, 25, f);
        poly(f, {-20, 11, 0, 16, 20, 11, 16, 19, 0, 23, -16, 19});
        disk(0, 36, 5, f);
        pop();
        break;
    case Rush:
    case Ward:
    case Plate:
    case Locket:
        if (m == Rush) {
            for (int i = -1; i <= 1; i++)
                poly(f, {-46, i * 15. + 1, -8, i * 15. - 6, -4, i * 15. + 6});
        }
        local(m == Rush ? 10 : 0, 0, 0, m == Rush ? .87 : 1);
        poly(f, {-33, -23, 0, -38, 33, -23, 25, 15, 0, 39, -25, 15});
        poly(b, {-25, -19, 0, -30, 25, -19, 19, 11, 0, 28, -19, 11});
        poly(t, {0, -29, 24, -19, 18, 11, 0, 28}, .7);
        if (m == Ward || m == Locket)
            star(0, 0, 21, f);
        if (m == Plate)
            stroke(f, 6, {-20, -11, 0, 0, 20, -11});
        if (m == Rush)
            poly(f, {-9, -17, 13, 0, -9, 17, -2, 0});
        pop();
        break;
    case Stomp:
    case Boot:
        poly(f, {-19, -34, 14, -34, 10, -3, 35, 10, 35, 19, -22, 19, -15, 0});
        poly(t, {-21, -34, 16, -34, 16, -22, -21, -22});
        stroke(b, 4, {-18, -15, 12, -9});
        if (m == Stomp) {
            stroke(f, 5, {-41, 19, -28, 26, -9, 26, -17, 39});
            stroke(f, 5, {38, 24, 7, 26, 18, 39});
            star(29, -10, 11, t);
        }
        break;
    case Spear:
    case Lance:
    case Pierce:
        arrow(0, 0, .78, 1.18, f, t);
        stroke(f, 4, {-33, 6, 4, -32});
        stroke(t, 3, {-7, 35, 29, -1});
        break;
    case Horn:
    case Shell:
        poly(f, {-37, 19, -12, 10, 6, -6, 12, -31, 39, 7, 17, 14, 0, 23, -26, 29, -37, 26});
        stroke(t, 7, {9, -32, 39, 10});
        stroke(b, 4, {-8, 4, 4, 23});
        if (m == Horn) {
            star(33, -26, 12, t);
            star(-14, -17, 10, f);
        }
        break;
    case Rift:
    case Quake:
        poly(f, {-29, -37, 3, -13, -6, -8, 19, 9, 5, 9, 28, 40, -15, 9, -3, 4, -23, -11, -13, -14});
        poly(t, {-37, -9, -26, 12, -10, 22, -34, 21});
        poly(t, {9, -25, 38, -24, 24, 2});
        break;
    case Quick:
    case Feather:
    case Wing:
        for (int i = 0; i < 3; i++) {
            local(-i * 5, i * 11 - 10, 0, 1 - i * .15);
            poly(i == 0 ? f : t, {-34, 8, -21, -12, 42, -25, 14, -6, -14, 0, -25, 19});
            pop();
        }
        if (m == Quick)
            arrow(8, 6, .86, 1, f, t);
        break;
    case Rain:
    case Volley:
    case Split:
        for (int i = -1; i <= 1; i++)
            arrow(i * 19., i == 0 ? -5 : 7, (m == Rain ? pi + .41 : .4 * i), i == 0 ? .97 : .76, i ? t : f,
                  f);
        break;
    case Roll:
    case Repeat:
    case Coil:
    case Wind:
        for (int i = 0; i < 2; i++) {
            local(0, 0, i * pi);
            stroke(f, 7, {-34, 0, -29, -20, -12, -32, 12, -32, 24, -25});
            poly(f, {17, -15, 27, -33, 35, -8});
            pop();
        }
        if (m == Roll || m == Coil)
            star(0, 0, 23, t);
        break;
    case Snare:
    case Hex:
    case Oak:
    case Grove:
        for (int i : {-1, 1}) {
            local(0, 0);
            cairo_scale(g, i, 1);
            poly(f, {0, 32, 13, 17, 12, 2, 20, 11, 30, -5, 27, -28, 40, -8, 32, 16, 22, 14, 28, 25, 0, 39});
            poly(t, {0, 14, 5, -12, 19, -22, 15, -2});
            pop();
        }
        if (m == Grove || m == Oak) {
            line(0, 34, 0, -8, 6, f);
            poly(f, {0, -7, -9, -24, 0, -41, 9, -24});
        } else
            star(0, -16, 21, f);
        break;
    case Bolt:
    case Spirit:
    case Skyfall:
    case Flame:
        local(0, 0, m == Skyfall ? .65 : m == Flame ? 0 : -2.34);
        poly(t, {-23, 15, -21, -17, -13, -7, 0, -45, 11, -14, 21, -24, 23, 15, 0, 32});
        disk(0, 15, 22, t);
        disk(0, 15, 15, f);
        poly(f, {-12, 11, 1, -17, 12, 12});
        if (m == Skyfall)
            disk(1, 16, 10, b);
        pop();
        if (m == Spirit || m == Skyfall) {
            star(-24, -20, 13, f);
            star(28, 19, 10, f);
        }
        break;
    case Tide:
        for (int i = 0; i < 3; i++) {
            local(-26 + i * 24, 9 - 8 * i, .2, .77 + i * .09);
            poly(i == 1 ? f : t, {-18, 32, -19, 1, -3, -11, 1, -39, 16, -15, 20, 14, 4, 31});
            pop();
        }
        break;
    case Arc:
    case Static:
    case Storm:
        poly(f, {15, -43, -31, 9, -5, 7, -18, 42, 32, -13, 7, -10});
        if (m == Arc) {
            stroke(t, 4, {-33, -25, -14, -19, -34, 1});
            stroke(t, 4, {31, 25, 12, 20, 33, -2});
        }
        break;
    case Flicker:
    case Star:
        star(4, 0, 45, f);
        star(-25, -20, 14, t);
        star(29, 22, 12, t);
        if (m == Flicker)
            stroke(f, 4, {-37, 25, -20, 14, -14, 29});
        break;
    case Frost:
    case Ice:
        for (int i = 0; i < 6; i++) {
            local(0, 0, i * pi / 3);
            poly(f, {0, -42, 5, -23, 2, 0, -2, 0, -5, -23});
            stroke(f, 4, {-11, -30, 0, -18, 11, -30});
            pop();
        }
        disk(0, 0, 9, f);
        disk(0, 0, 5, t);
        break;
    case Totem:
    case Lamp:
        poly(f, {-28, -24, 0, -40, 28, -24, 17, 22, 26, 29, 25, 34, -25, 34, -26, 29, -17, 22});
        poly(b, {-19, -19, 19, -19, 10, 20, -10, 20});
        star(0, 0, 18, t);
        line(-33, -23, 33, -23, 5, f);
        break;
    case Pack:
    case Skull:
        poly(f, {-34, -31, -12, -16, 12, -16, 34, -31, 31, 9, 11, 32, -11, 32, -31, 9});
        for (int i : {-1, 1})
            poly(b, {i * 24., -5, i * 6., 1, i * 5., 12, i * 19., 9});
        poly(b, {-6, 18, 6, 18, 0, 24});
        if (m == Pack)
            star(0, -25, 15, t);
        break;
    case Glass:
    case Time:
        box(-28, -37, 56, 7, f);
        box(-28, 30, 56, 7, f);
        poly(f, {-23, -29, 23, -29, 18, -14, 4, 0, 18, 14, 23, 29, -23, 29, -18, 14, -4, 0, -18, -14});
        poly(b, {-15, -24, 15, -24, 0, -5});
        poly(t, {-15, 24, 15, 24, 0, 9});
        break;
    case Fist:
        for (int i = 0; i < 4; i++)
            box(-26 + i * 14, -27 - 5 * (i % 2), 11, 32, f);
        poly(f, {-26, 2, 27, 2, 17, 30, -15, 30, -35, 7, -36, -13, -30, -12});
        line(-18, 20, 20, 20, 6, b);
        break;
    case Prism:
    case Socket:
        poly(f, {0, -40, 33, -6, 0, 38, -33, -6});
        poly(t, {0, -37, 12, -6, 0, 34, -12, -6});
        line(-30, -6, 30, -6, 4, b);
        break;
    case Coin:
    case Lens:
    case Seek:
        disk(0, 0, 31, f, 1, 7);
        disk(0, 0, 23, t, 1, 2);
        star(0, 0, 20, f);
        if (m == Lens)
            line(16, 16, 35, 35, 9, f);
        break;
    case Cup:
    case Water:
        poly(f, {-30, -28, 30,  -28, 22,  0,  5,  13, 5,  25, 22,  31,
                 22,  36,  -22, 36,  -22, 31, -5, 25, -5, 13, -22, 0});
        box(-18, -19, 36, 7, b);
        if (m == Water)
            star(0, -30, 15, t);
        break;
    case Heart:
    case Life:
        disk(-15, -11, 20, f);
        disk(15, -11, 20, f);
        poly(f, {-32, -1, 32, -1, 0, 36});
        poly(t, {-31, -2, 0, 6, 0, 34}, .72);
        star(-15, -14, 9, cream);
        break;
    case Crown:
        poly(f, {-38, -25, -17, -6, 0, -36, 17, -6, 38, -25, 27, 21, -27, 21});
        box(-27, 25, 54, 7, t);
        star(0, 2, 12, b);
        break;
    case Conduit:
        for (int i = 0; i < 3; i++) {
            local(0, 0, i * 2 * pi / 3);
            stroke(f, 6, {0, 0, 0, -22});
            disk(0, -29, 10, f, 1, 6);
            pop();
        }
        disk(0, 0, 10, t);
        break;
    case Chain:
        for (int i : {-1, 1})
            disk(i * 15., -i * 15., 19, f, 1, 8);
        break;
    case Fork:
        stroke(f, 8, {0, 37, 0, 3, -25, -22, -25, -37});
        stroke(f, 8, {0, 3, 25, -22, 25, -37});
        break;
    case Expand:
    case Condense:
        for (int i = 0; i < 4; i++) {
            local(0, 0, i * pi / 2);
            arrow(0, -22, m == Expand ? 0 : pi, .51, f, t);
            pop();
        }
        break;
    case Power:
    case Impact:
    case Blast:
        for (int i = 0; i < (m == Power ? 2 : 4); i++) {
            local(0, 0, i * pi / 4);
            star(0, 0, i % 2 ? 34 : 42, i % 2 ? t : f);
            pop();
        }
        if (m == Blast)
            disk(0, 0, 12, b);
        break;
    case Spring:
        for (int i : {-1, 1}) {
            local(0, 0);
            cairo_scale(g, i, 1);
            stroke(f, 7, {0, 21, 6, -6, 19, -18, 32, -14, 38, -3});
            disk(36, 8, 6, t);
            pop();
        }
        poly(f, {0, -42, 8, -24, 0, -7, -8, -24});
        line(-33, 30, 33, 30, 8, t);
        break;
    case Drop:
        disk(0, 13, 22, f);
        poly(f, {-21, 7, 0, -39, 21, 7});
        star(0, 13, 14, b);
        break;
    case Swarm:
        for (int i = 0; i < 3; i++) {
            local(0, 0, i * 2 * pi / 3);
            disk(0, -21, 14, f);
            pop();
        }
        break;
    case Haste:
        for (int off : {-15, 12})
            poly(f, {-36, off + 24., 0, off - 5., 36, off + 24., 36, off + 6., 0, off - 23., -36, off + 6.});
        break;
    case Pulse:
        stroke(f, 8, {-40, 0, -19, 0, -9, -28, 6, 31, 19, 0, 40, 0});
        break;
    case Heal:
        box(-11, -37, 22, 74, f);
        box(-37, -11, 74, 22, f);
        break;
    }
}
void symbols() {
    constexpr int n = 128;
    begin(9 * n, 8 * n);
    ofstream map("Content/Art/symbols.txt");
    for (int i = 0; i < int(size(icons)); i++) {
        auto [key, c] = icons[i];
        map << key << '\n';
        local((i % 9 + .5) * n, (i / 9 + .5) * n, 0, n / 100.);
        cairo_rectangle(g, -50, -50, 100, 100);
        cairo_clip(g);
        C dark = mix(navy, c, .17), lit = mix(cream, c, .14);
        if (i < Oak) {
            box(-50, -50, 100, 100, navy);
            bloom(4, 7, 78, c, .87);
            for (int j = 0; j < 20; j++) {
                local(0, 0, rnd(0, 2 * pi));
                poly(c, {-2, -71, rnd(3, 10), -76, 0, -13}, rnd(.1, .45));
                pop();
            }
            disk(0, 0, 43, c, .38, 1.3);
            for (int j = 0; j < 16; j++)
                star(rnd(-47, 47), rnd(-47, 47), rnd(1.3, 5), lit, .64);
        } else if (i == Life || i == Heal) {
            local(0, 0, 0, 1.32);
            mark(Mark(i), c, mix(c, navy, .46), dark);
            pop();
            pop();
            continue;
        } else if (i < Split) {
            disk(0, 0, 49, navy);
            disk(0, 0, 46, 0xca863a);
            disk(0, 0, 43, cream);
            disk(0, 0, 41, dark);
            disk(0, 0, 36, c, .65, 2);
            bloom(0, 16, 30, c, .87);
            cairo_scale(g, .82, .82);
        } else {
            for (int j = 0; j < 6; j++) {
                local(0, 0, j * pi / 3);
                poly(mix(c, j < 3 ? navy : cream, .11 + .19 * (j % 3)), {0, 0, 0, -49, 42.45, -24.5});
                poly(dark, {0, 0, 0, -34, 29.45, -17});
                pop();
            }
            cairo_scale(g, .737, .737);
        }
        local(1.5, 3);
        mark(Mark(i), navy, navy, navy);
        pop();
        mark(Mark(i), lit, mix(c, cream, .32), dark);
        if (i < Split)
            star(-26, -29, 6, cream);
        pop();
    }
    save("symbols");
}
int main() {
    court(1);
    skyline();
    symbols();
    court(2);
    court(3);
}
