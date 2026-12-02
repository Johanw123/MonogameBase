#!/usr/bin/env python3
"""Beyond the Belt demo trailer: the edit plan, and the Resolve scripts that build it.

    trailer.py plan [--cut C]               write plan_C.json and print the shot table
    trailer.py captions [--cut C]           print the Resolve script that makes the Text+ captions
    trailer.py build [--cut C] [--name N]   print the Resolve script that builds a new timeline
    trailer.py patch --from OLD [--cut C] [--name N]
                                            print the Resolve script that copies timeline OLD and
                                            replaces only the shots the plan has changed
    trailer.py sheet RENDER.mp4 [--cut C]   contact sheet of a render at every shot's midpoint

Two cuts of the same footage, each timed to its music:
    spaceship   "SpaceShip", 90 BPM: one beat is 40 frames, one bar 160 frames. Tables in frames.
    defiance    Machinimasound "Defiance", 132 BPM: 27.27 frames a beat, so its tables are in the
                track's beat numbers and are rounded to frames here.

The printed scripts go to the davinci-resolve MCP tool `run_script` (timeout 60).
Timeline positions are frames at 60 fps; source positions are frames of the recording
(seconds x 60), or of the shot's own clip when it names one (CLIPS).

Edit a cut's tables, then build or patch under a new timeline name: neither touches an
existing timeline. A patch keeps whatever was done to the old timeline by hand in Resolve.

Picture fades are dissolves on a clip's edge. "Demo Trailer v1" and "Demo Trailer v2 - Defiance"
were built with fader handles, which Resolve does not save for video: those two timelines have
lost their fades (their renders have them). Patch from one of them to get the fades back.
"""
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RUN = "/home/johan/Videos/btb-runs/2026-11-22_1500_baseline-1"
FOOTAGE = RUN + "/_resolve/session-01.mov"      # exact 60 fps remux of session-01.mov
SFX = RUN + "/session-01.sfx.wav"               # game sounds without the radio music
MUSIC = "/home/johan/Dev/workspaces/MonogameBase/Games/UntitledGemGame/Content/Music/Synthwave/03_SpaceShip_90bpm/SpaceShip_FULL_90bpm.wav"
LOGO = HERE + "/graphics/logo_card.mov"
PROJECT = "BeyondTheBelt - Demo Trailer"
# Footage from outside the recording, for a shot's clip="name". Made by tools/prep_take.sh from a
# capture mode take; its source frames are the take's own.
CLIPS = {
    "tidal": dict(footage="/home/johan/Videos/btb-trailer/footage/tidal-pull.mov",
                  sfx="/home/johan/Videos/btb-trailer/footage/tidal-pull.sfx.wav"),
}
FPS, W, H, BEAT, BAR = 60, 3840, 2160, 40, 160

# name, at, dur, source frame, zoom, centre x, centre y, extras
# centre = the point of the source picture (0..1 from the top left) that sits mid-screen
SHOTS = [
    # HOOK: the biggest core fracture of run 1, burst on the bar line
    ("h1 implosion",        0, 160,  29292, 1.45, 0.58, 0.48, dict(sfx=-4, role="hook")),
    ("h2 gem flood",      160, 160,  29452, 1.00, 0.50, 0.50, dict(sfx=-3, dz="out", role="hook")),
    # RESET: the music drops out, one ship and a sealed planet
    ("r1 one ship",       320, 160,    675, 1.40, 0.52, 0.52, dict(sfx=-1, xfade=16, role="reset")),   # crops the fading menu title
    ("r2 first clicks",   480, 160,   1620, 1.90, 0.64, 0.48, dict(sfx=-1, xfade=16, role="reset")),
    ("r3 drifters",       640, 160,   4140, 1.45, 0.55, 0.50, dict(sfx=-1, xfade=16, role="reset")),
    ("r4 cracks",         800, 160,   5335, 2.10, 0.68, 0.50, dict(sfx=-1, role="reset")),
    # ACT I: the drop lands on the shell bursting
    ("a1 shell burst",    960,  80,   5495, 1.30, 0.60, 0.50, dict(sfx=0, role="act1")),
    ("a1b open planet",   1040,  80,   8760, 1.60, 0.62, 0.50, dict(sfx=-2, role="act1")),
    ("a2 weaponry mount", 1120, 160, 14316, 1.00, 0.50, 0.50, dict(sfx=-5, role="act1")),   # the new Weaponry tab
    ("a3 laser",          1280,  80, 14520, 1.50, 0.48, 0.49, dict(sfx=-5, role="act1")),
    ("a3b weapon pages",  1360,  80, 97698, 1.00, 0.50, 0.50, dict(sfx=-5, role="act1")),
    # the upgrade tree at 0:23, 5:44, 10:35 and 33:35, one beat each, pulling back as it grows
    ("a4a tree",          1440,  40,  1392, 2.20, 0.50, 0.50, dict(sfx=None, role="act1")),
    ("a4b tree",          1480,  40, 20658, 1.60, 0.48, 0.42, dict(sfx=None, role="act1")),
    ("a4c tree",          1520,  40, 38100, 1.25, 0.50, 0.50, dict(sfx=None, role="act1")),
    ("a4d tree",          1560,  40, 120900, 1.10, 0.50, 0.46, dict(sfx=None, role="act1")),
    ("a5 tractor belt",   1600, 160, 17760, 1.40, 0.50, 0.55, dict(sfx=-7, speed=200, role="act1")),
    ("a6 core collapse",  1760, 160, 11719, 1.50, 0.62, 0.50, dict(sfx=-3, role="act1")),
    ("a7 core burst",     1920, 160, 11879, 1.00, 0.50, 0.50, dict(sfx=0, dz="out", role="act1")),
    ("a8 extraction",     2080, 160, 121355, 1.00, 0.50, 0.50, dict(sfx=-3, role="act1")),
    # BREAK: drums out, the planet is gone
    ("k1 black hole",     2240, 160, 121515, 1.00, 0.50, 0.50, dict(sfx=-2, dz="inout", role="break")),
    # ACT II: second drop, ship systems and scale
    ("b1 genesis rings",  2400, 160,  68898, 1.15, 0.57, 0.48, dict(sfx=-7, role="act2")),
    ("b2 golden field",   2560, 160,  60540, 1.00, 0.50, 0.50, dict(sfx=-7, role="act2")),
    ("b3 drone swarm",    2720, 160,  80640, 1.25, 0.45, 0.50, dict(sfx=-7, role="act2")),
    ("b4a constellation", 2880,  80,  97170, 1.20, 0.56, 0.47, dict(sfx=-6, role="act2")),
    ("b4b tidal pull",    2960,  80, 104496, 1.00, 0.50, 0.50, dict(sfx=-6, role="act2")),
    ("b5 full arsenal",   3040, 160, 119100, 1.30, 0.45, 0.48, dict(sfx=-6, role="act2")),
    ("b6 wall of gems",   3200, 160, 101820, 1.00, 0.50, 0.50, dict(sfx=-6, role="act2")),
    ("b7a rings",         3360,  40,  69210, 1.60, 0.69, 0.47, dict(sfx=-6, role="act2")),
    ("b7b drones",        3400,  40,  81600, 1.30, 0.45, 0.50, dict(sfx=-6, role="act2")),
    ("b7c tidal pull",    3440,  40, 119880, 1.00, 0.50, 0.50, dict(sfx=-6, role="act2")),
    ("b7d flood",         3480,  40,  72600, 1.00, 0.50, 0.50, dict(sfx=-6, role="act2")),
    ("b8 implosion",      3520, 160,  59183, 1.50, 0.62, 0.50, dict(sfx=-3, sfx_tail=240, xfade=10, role="act2")),
    # END CARD: black hole in slow motion behind the logo
    ("e1 black hole",     3680, 320,  39225, 1.50, 0.533, 0.50, dict(sfx=None, speed=25, optical=True, fade_out=40, role="end")),
]

# name, text, at, dur, x, y (0..1, y from the bottom), size, letter spacing, fade in, fade out, [track]
# captions that overlap in time need different tracks (default V2)
CAPTIONS = [
    ("CAP 01", "START WITH ONE SHIP",   340, 130, 0.5, 0.13, 0.062, 1.06, 8, 8),
    ("CAP 02", "CRACK THE PLANET",      660, 280, 0.5, 0.13, 0.062, 1.06, 8, 4),
    ("CAP 03", "ARM YOUR SHIP",        1130, 300, 0.5, 0.13, 0.062, 1.06, 8, 8),
    ("CAP 04", "UPGRADE EVERYTHING",   1445, 150, 0.5, 0.13, 0.062, 1.06, 6, 6),
    ("CAP 05", "AUTOMATE THE HARVEST", 1610, 140, 0.5, 0.13, 0.062, 1.06, 8, 8),
    ("CAP 06", "SHATTER THE CORE",     1770, 140, 0.5, 0.13, 0.062, 1.06, 8, 4),
    ("CAP 07", "COLLAPSE THE PLANET",  2090, 140, 0.5, 0.13, 0.062, 1.06, 8, 4),
    ("CAP 08", "RETURN STRONGER",      2250, 140, 0.5, 0.13, 0.062, 1.06, 10, 6),
    ("CAP 09", "UNLEASH SHIP SYSTEMS", 2410, 290, 0.5, 0.13, 0.062, 1.06, 6, 10),
    ("CAP 10", "PLAY THE DEMO",        3720, 280, 0.30, 0.365, 0.058, 1.06, 12, 40),
    ("CAP 11", "WISHLIST ON STEAM",    3740, 260, 0.30, 0.285, 0.030, 1.30, 12, 40, 4),
]

# music: source seconds -> timeline frame. Bars are 2.6667 s, so every cut is on a bar line.
MUSIC_CUTS = [
    dict(at=0,    src_in=61.333333, src_out=101.333333, gain=-3.5, fade_in=2, fade_out=1),   # bars 23-37
    dict(at=2400, src_in=122.666667, src_out=149.333333, gain=-3.5, fade_in=1, fade_out=0),  # bars 46-end
]
LOGO_OVERLAY = dict(at=3680, dur=320, x=0.30, y=0.40, fade_in=8, fade_out=40, dz="out")
SECTIONS = [(0, "Red", "HOOK", "core fracture; the burst is on bar 2"),
            (320, "Cyan", "RESET", "music drops out"),
            (960, "Green", "ACT I", "drop: the shell bursts"),
            (2240, "Purple", "BREAK", "drums out: extraction, black hole"),
            (2400, "Green", "ACT II", "second drop"),
            (3680, "Yellow", "END CARD", "final hit of the track")]


# ---------------------------------------------------------------------------------------------
# "Defiance" cut. The track is a steady 132 BPM: beat b sounds at D_T0 + b * 60 / D_BPM seconds.
# What the edit hangs on (track beats): 105 the first big hit, 137/145/153/161 four hits eight
# beats apart, 169 the music stops dead, 173 the drop, 181..237 a phrase every eight beats,
# 245 the last big hit. The timeline starts on beat 101, in the quiet before the first hit.
# Renders v2 and v3 came from the timeline "Demo Trailer v2 - Defiance"; v4 is the next of both.
DEFIANCE = "/home/johan/Dev/workspaces/MonogameBase/Games/UntitledGemGame/Content/Music/Machinimasound - The End of Mankind - Defiance.wav"
D_BPM, D_T0, D_FIRST, D_LAST = 132.01, 0.457, 101, 257


def fb(beat):
    """Timeline frame of a track beat."""
    return int(round((beat - D_FIRST) * 60 * FPS / D_BPM))


# name, from beat, to beat, source frame, zoom, centre x, centre y, extras
# source None + end=N: the shot ends on source frame N (the impact is the next shot's first frame)
D_SHOTS = [
    # HOOK: implosion in the quiet, the burst on the first hit
    ("h1 implosion",      101, 105, None,   1.45, 0.58, 0.48, dict(end=29452, sfx=0.5, role="hook")),
    ("h2 gem flood",      105, 113, 29452,  1.00, 0.50, 0.50, dict(sfx=4.5, dz="out", role="hook")),
    # RESET: three quiet phrases
    ("r1 one ship",       113, 119, 675,    1.40, 0.52, 0.52, dict(sfx=-0.5, xfade=16, role="reset")),
    ("r2 first clicks",   119, 127, 1620,   1.90, 0.64, 0.48, dict(sfx=2, xfade=16, role="reset")),
    ("r3 drifters",       127, 133, 4140,   1.45, 0.55, 0.50, dict(sfx=2.5, xfade=16, role="reset")),
    ("r4 cracks",         133, 137, None,   2.10, 0.68, 0.50, dict(end=5495, sfx=-1, role="reset")),
    # ACT I: one hit per phrase: shell, laser, upgrade tree, extraction
    ("a1 shell burst",    137, 141, 5495,   1.30, 0.60, 0.50, dict(sfx=5.5, role="act1")),
    ("a2 weaponry mount", 141, 145, 14316,  1.00, 0.50, 0.50, dict(sfx=2.5, role="act1")),
    ("a3 laser",          145, 149, 14520,  1.50, 0.48, 0.49, dict(sfx=-2.5, role="act1")),
    ("a3b weapon pages",  149, 153, 97698,  1.00, 0.50, 0.50, dict(sfx=2.5, role="act1")),
    ("a4a tree",          153, 155, 1380,   2.20, 0.50, 0.50, dict(sfx=None, role="act1")),
    ("a4b tree",          155, 157, 20640,  1.60, 0.48, 0.42, dict(sfx=None, role="act1")),
    ("a4c tree",          157, 159, 38100,  1.25, 0.50, 0.50, dict(sfx=None, role="act1")),
    ("a4d tree",          159, 161, 120900, 1.10, 0.50, 0.46, dict(sfx=None, role="act1")),
    # the button is held until the terminal closes (121340); the next 36 frames are skipped,
    # they show the spiral Tidal Pull used to have
    ("a8a extract core",  161, 164, None,   2.20, 0.47, 0.23, dict(end=121340, sfx=0.5, role="act1")),
    ("a8 extraction",     164, 169, None,   1.00, 0.50, 0.50, dict(end=121515, sfx=4, role="act1")),
    # BREAK: the music stops, the planet is gone
    ("k1 black hole",     169, 173, 121515, 1.00, 0.50, 0.50, dict(sfx=4.5, dz="inout", role="break")),
    # ACT II: the drop and nine phrases
    ("b1 genesis rings",  173, 177, 68898,  1.15, 0.57, 0.48, dict(sfx=0.5, role="act2")),
    ("b1b rings close",   177, 181, 69210,  1.60, 0.69, 0.47, dict(sfx=4, role="act2")),
    ("b2 golden field",   181, 185, 60540,  1.00, 0.50, 0.50, dict(sfx=2.5, role="act2")),
    ("b3 drone swarm",    185, 189, 80640,  1.25, 0.45, 0.50, dict(sfx=-1, role="act2")),
    ("a5 tractor belt",   189, 193, 17760,  1.40, 0.50, 0.55, dict(sfx=8.5, speed=200, role="act2")),
    ("a6 core collapse",  193, 197, None,   1.50, 0.62, 0.50, dict(end=11879, sfx=-3, role="act2")),
    ("a7 core burst",     197, 201, 11879,  1.00, 0.50, 0.50, dict(sfx=2, dz="out", role="act2")),
    ("b4a constellation", 201, 203, 97170,  1.20, 0.56, 0.47, dict(sfx=6.5, role="act2")),
    # Tidal Pull's wave from a capture mode take (the recording has its old spiral): the ring
    # lands on the ship on the shot's second beat
    ("b4b tidal pull",    203, 205, 1371,   1.00, 0.50, 0.50, dict(clip="tidal", sfx=-5, role="act2")),
    ("b5 full arsenal",   205, 209, 119100, 1.30, 0.45, 0.48, dict(sfx=7.5, role="act2")),
    ("b5b gem storm",     209, 213, 72600,  1.00, 0.50, 0.50, dict(sfx=-2, role="act2")),
    ("b6 wall of gems",   213, 221, 101820, 1.00, 0.50, 0.50, dict(sfx=3.5, dz="out", role="act2")),
    ("b7a drones",        221, 223, 81600,  1.30, 0.45, 0.50, dict(sfx=-1, role="act2")),
    ("b7b tidal pull",    223, 225, 892,    1.00, 0.50, 0.50, dict(clip="tidal", sfx=-4, role="act2")),
    ("b7c arsenal",       225, 227, 119700, 1.30, 0.45, 0.48, dict(sfx=5.5, role="act2")),
    ("b7d core flash",    227, 229, 49737,  1.50, 0.62, 0.50, dict(sfx=0.5, role="act2")),
    ("b8 implosion",      229, 237, None,   1.50, 0.62, 0.50, dict(end=59343, sfx=-1, role="act2")),
    ("b9 last burst",     237, 244, 59343,  1.00, 0.50, 0.50, dict(sfx=2, sfx_tail=224, dz="out", fade_out=24, role="act2")),
    # one beat of black, then the last hit: black hole in slow motion behind the logo
    ("e1 black hole",     245, 257, 39225,  1.50, 0.533, 0.50, dict(sfx=None, speed=24, optical=True, fade_out=60, role="end")),
]

# name, text, from beat, frames after it, to beat, frames before it, x, y, size, spacing, fade in, fade out, [track]
# (a Text+ caption clip is 300 frames long at most)
D_CAPTIONS = [
    ("CAP 01", "START WITH ONE SHIP",   113, 12, 119, 8,  0.5, 0.13, 0.062, 1.06, 8, 8),
    ("CAP 02", "CRACK THE PLANET",      127, 10, 137, 20, 0.5, 0.13, 0.062, 1.06, 8, 4),
    ("CAP 03", "ARM YOUR SHIP",         141, 8,  153, 19, 0.5, 0.13, 0.062, 1.06, 8, 8),
    ("CAP 04", "UPGRADE EVERYTHING",    153, 4,  161, 6,  0.5, 0.13, 0.062, 1.06, 6, 6),
    ("CAP 07", "COLLAPSE THE PLANET",   161, 6,  169, 6,  0.5, 0.13, 0.062, 1.06, 8, 4),
    ("CAP 08", "RETURN STRONGER",       169, 8,  173, 6,  0.5, 0.13, 0.062, 1.06, 10, 6),
    ("CAP 09", "UNLEASH SHIP SYSTEMS",  173, 8,  181, 8,  0.5, 0.13, 0.062, 1.06, 6, 10),
    ("CAP 05", "AUTOMATE THE HARVEST",  189, 6,  193, 6,  0.5, 0.13, 0.062, 1.06, 8, 8),
    ("CAP 06", "SHATTER THE CORE",      193, 6,  197, 4,  0.5, 0.13, 0.062, 1.06, 8, 4),
    ("CAP 10", "PLAY THE DEMO",         245, 40, 257, 0,  0.30, 0.365, 0.058, 1.06, 12, 60),
    ("CAP 11", "WISHLIST ON STEAM",     245, 60, 257, 0,  0.30, 0.285, 0.030, 1.30, 12, 60, 4),
]
D_SECTIONS = [(101, "Red", "HOOK", "implosion in the quiet before the first hit"),
              (105, "Red", "HIT", "first big hit: the burst"),
              (113, "Cyan", "RESET", "three quiet phrases"),
              (137, "Green", "ACT I", "four hits, eight beats apart"),
              (169, "Purple", "BREAK", "the music stops dead"),
              (173, "Green", "ACT II", "the drop"),
              (245, "Yellow", "END CARD", "last big hit")]


def defiance():
    shots = []
    for name, b0, b1, src, zoom, cx, cy, extra in D_SHOTS:
        extra = dict(extra)
        at, dur = fb(b0), fb(b1) - fb(b0)
        if src is None:
            src = extra.pop("end") - dur
        shots.append((name, at, dur, src, zoom, cx, cy, extra))
    caps = []
    for c in D_CAPTIONS:
        at = fb(c[2]) + c[3]
        dur = min(300, fb(c[4]) - c[5] - at)
        caps.append((c[0], c[1], at, dur) + tuple(c[6:]))
    sec = 60 / D_BPM
    music = [dict(at=0, src_in=D_T0 + D_FIRST * sec, src_out=D_T0 + D_LAST * sec, gain=-3, fade_in=4,
                  fade_out=fb(D_LAST) - fb(251))]
    markers = [dict(at=fb(b), color=c, name=n, note=note) for b, c, n, note in D_SECTIONS]
    taken = {m["at"] for m in markers}
    # phrases of eight beats; the silence at 169 shifts them by four
    for n, b in enumerate(list(range(105, 169, 8)) + list(range(173, D_LAST, 8)), start=1):
        if fb(b) not in taken:
            markers.append(dict(at=fb(b), color="Blue", name="phrase %d" % n, note="track beat %d" % b))
    logo = dict(at=fb(245), dur=fb(D_LAST) - fb(245), x=0.30, y=0.40, fade_in=8, fade_out=60, dz="out")
    return dict(music=DEFIANCE, shots=shots, captions=caps, music_cuts=music, logo=logo, markers=markers,
                timeline="Demo Trailer v4 - Defiance")


def spaceship():
    markers = [dict(at=a, color=c, name=n, note=note) for a, c, n, note in SECTIONS]
    taken = {m["at"] for m in markers}
    end = max(s[1] + s[2] for s in SHOTS)
    for bar, at in enumerate(range(0, end, BAR), start=1):
        if at not in taken:
            markers.append(dict(at=at, color="Blue", name="bar %d" % bar, note=""))
    return dict(music=MUSIC, shots=SHOTS, captions=CAPTIONS, music_cuts=MUSIC_CUTS, logo=LOGO_OVERLAY,
                markers=markers, timeline="Demo Trailer v1")


CUTS = {"spaceship": spaceship, "defiance": defiance}


def plan(cut="spaceship"):
    c = CUTS[cut]()
    shots = []
    for name, at, dur, src, zoom, cx, cy, extra in c["shots"]:
        pan = (0.5 - cx) * W * zoom
        tilt = (cy - 0.5) * H * zoom
        lim_x, lim_y = (zoom - 1) / 2 * W, (zoom - 1) / 2 * H
        clamped = abs(pan) > lim_x + 1 or abs(tilt) > lim_y + 1
        pan = max(-lim_x, min(lim_x, pan))
        tilt = max(-lim_y, min(lim_y, tilt))
        shot = dict(name=name, at=at, dur=dur, src=src, zoom=zoom, pan=round(pan, 1), tilt=round(tilt, 1),
                    clamped=clamped)
        shot.update(extra)
        if shot.get("clip"):
            shot["footage"], shot["sfx_file"] = CLIPS[shot["clip"]]["footage"], CLIPS[shot["clip"]]["sfx"]
        shots.append(shot)
    caps = [dict(name=k[0], text=k[1], at=k[2], dur=k[3], x=k[4], y=k[5], size=k[6], spacing=k[7], fade_in=k[8],
                 fade_out=k[9], track=k[10] if len(k) > 10 else 2) for k in c["captions"]]
    logo = dict(c["logo"])
    logo["pan"] = round((logo["x"] - 0.5) * W, 1)
    logo["tilt"] = round((0.5 - logo["y"]) * H, 1)
    return dict(project=PROJECT, cut=cut, timeline=c["timeline"], fps=FPS, width=W, height=H, footage=FOOTAGE,
                sfx=SFX, music=c["music"], logo=LOGO, shots=shots, captions=caps, music_cuts=c["music_cuts"],
                logo_overlay=logo, markers=c["markers"])


def tc(frames):
    return "%d:%05.2f" % (frames // 3600, frames % 3600 / 60)


def show(p):
    print("%-20s %-13s %-17s %5s  %s" % ("shot", "timeline", "source", "zoom", "notes"))
    for s in p["shots"]:
        src_len = s["dur"] * s.get("speed", 100) / 100
        notes = []
        if s.get("speed"):
            notes.append("%d%% speed" % s["speed"])
        if s.get("dz"):
            notes.append("pull-out")
        if s.get("xfade"):
            notes.append("dissolve out")
        if s["clamped"]:
            notes.append("framing clamped")
        if s.get("clip"):
            notes.append("clip " + s["clip"])
        print("%-20s %6.2f-%-6.2f %s-%s %5.2f  %s" % (s["name"], s["at"] / 60, (s["at"] + s["dur"]) / 60,
                                                    tc(s["src"]), tc(int(s["src"] + src_len)), s["zoom"],
                                                    ", ".join(notes)))
    for c in p["captions"]:
        print("%-20s %6.2f-%-6.2f %s" % (c["name"], c["at"] / 60, (c["at"] + c["dur"]) / 60, c["text"]))


PRELUDE = r'''
import json, time
PLAN = json.loads(PLAN_JSON)
pm = resolve.GetProjectManager()
proj = pm.GetCurrentProject()
if proj is None or proj.GetName() != PLAN["project"]:
    raise RuntimeError("open project %r first (current: %r)" % (PLAN["project"], proj.GetName() if proj else None))
mp = proj.GetMediaPool()
root = mp.GetRootFolder()
T0 = time.time()

def sub(parent, name):
    for f in parent.GetSubFolderList() or []:
        if f.GetName() == name:
            return f
    return mp.AddSubFolder(parent, name)

def walk(folder):
    yield folder
    for s in folder.GetSubFolderList() or []:
        yield from walk(s)

def timeline_named(name):
    for i in range(1, int(proj.GetTimelineCount()) + 1):
        t = proj.GetTimelineByIndex(i)
        if t.GetName() == name:
            return t
    return None

def tcode(tl, frame):
    f = tl.GetStartFrame() + frame
    return "%02d:%02d:%02d:%02d" % (f // 216000, (f // 3600) % 60, (f // 60) % 60, f % 60)
'''

CAPTIONS_SCRIPT = r'''
capbin = sub(root, "Captions")
mp.SetCurrentFolder(capbin)
have = {c.GetName() for c in capbin.GetClipList() or []}
sheet = timeline_named("zz caption sheet") or mp.CreateEmptyTimeline("zz caption sheet")
proj.SetCurrentTimeline(sheet)
made, skipped, problems = [], [], []
for cap in PLAN["captions"]:
    name = "%s %s" % (cap["name"], cap["text"])
    if name in have:
        skipped.append(name)
        continue
    mp.SetCurrentFolder(capbin)
    # a Text+ is an insert edit at the playhead on V1: always insert past the last clip
    sheet.SetCurrentTimecode(tcode(sheet, sheet.GetEndFrame() - sheet.GetStartFrame() + 60))
    item = sheet.InsertFusionTitleIntoTimeline("Text+")
    if not item:
        problems.append("no Text+ for " + name)
        continue
    comp = item.GetFusionCompByIndex(1)
    text = [t for t in comp.GetToolList(False).values() if t.ID == "TextPlus"][0]
    text.SetInput("StyledText", cap["text"])
    text.SetInput("Font", "Roboto")
    text.SetInput("Style", "Black")
    text.SetInput("Size", cap["size"])
    text.SetInput("CharacterSpacing", cap["spacing"])
    text.SetInput("Center", {1: cap["x"], 2: cap["y"]})
    text.SetInput("Enabled2", 1)            # element 2: outline (red by default)
    text.SetInput("Enabled3", 1)            # element 3: soft shadow
    # these inputs only exist once their element is on, and a value set straight away can be lost:
    # set, read back, repeat
    want = {"Red2": 0.0, "Green2": 0.0, "Blue2": 0.0, "Thickness2": 0.07, "OutsideOnly2": 1.0,
            "SoftnessX3": 9.0, "SoftnessY3": 9.0, "Opacity3": 0.9}
    for attempt in range(40):
        for key, value in want.items():
            text.SetInput(key, value)
        text.SetInput("Offset3", {1: 0.0, 2: -0.012})
        bad = [k for k, v in want.items() if text.GetInput(k) is None or abs(float(text.GetInput(k)) - v) > 1e-4]
        if not bad:
            break
        time.sleep(0.1)
    if bad:
        problems.append("%s: style not applied: %s" % (name, bad))
    clip = sheet.CreateCompoundClip([item], {"name": name, "startTimecode": "00:00:00:00"})
    if not clip or not clip.GetMediaPoolItem():
        problems.append("no compound clip for " + name)
        continue
    made.append(name)
saved = pm.SaveProject()
result = {"made": made, "skipped": skipped, "problems": problems, "saved": saved, "seconds": round(time.time() - T0, 1)}
'''

# Shared by build and patch: the media pool items, and placing a shot's picture and its sound.
PLACE = r'''
by_path, by_name = {}, {}
for f in walk(root):
    for c in f.GetClipList() or []:
        p = c.GetClipProperty("File Path")
        if p:
            by_path[p] = c
        by_name[c.GetName()] = c
shot_media = sorted({(s[k], folder) for s in PLAN["shots"]
                     for k, folder in (("footage", "Footage"), ("sfx_file", "Audio")) if s.get(k)})
need = [PLAN["footage"], PLAN["sfx"], PLAN["music"], PLAN["logo"]] + [p for p, _ in shot_media]
miss = [p for p in need if p not in by_path]
for path, folder in [(PLAN["music"], "Audio"), (PLAN["logo"], "Graphics")] + shot_media:
    if path in miss:
        mp.SetCurrentFolder(sub(root, folder))
        got = mp.ImportMedia([path])
        if got:
            by_path[path] = got[0]
            miss.remove(path)
capmiss = ["%s %s" % (c["name"], c["text"]) for c in PLAN["captions"] if "%s %s" % (c["name"], c["text"]) not in by_name]
if miss or capmiss:
    raise RuntimeError("not in the media pool: %s; captions to make first: %s" % (miss, capmiss))
foot, sfx, music, logo = (by_path[p] for p in need[:4])

placed, problems = [], []
def put(label, item, src_in, src_out, at, track, media_type, want_len):
    got = mp.AppendToTimeline([{"mediaPoolItem": item, "startFrame": src_in, "endFrame": src_out,
                                "recordFrame": S0 + at, "trackIndex": track, "mediaType": media_type}]) or []
    if not got:
        problems.append("%s: AppendToTimeline failed" % label)
        return None
    it = got[0]
    if it.GetStart() is None:      # happens when the range on that track is already taken
        problems.append("%s: nothing placed at %d on track %d (occupied?)" % (label, at, track))
        return None
    if it.GetStart() - S0 != at or it.GetEnd() - S0 != at + want_len:
        problems.append("%s landed at %d-%d, wanted %d-%d" % (label, it.GetStart() - S0, it.GetEnd() - S0, at, at + want_len))
    return it

EASE = {"out": resolve.DYNAMIC_ZOOM_EASE_OUT, "in": resolve.DYNAMIC_ZOOM_EASE_IN,
        "inout": resolve.DYNAMIC_ZOOM_EASE_IN_AND_OUT, "linear": resolve.DYNAMIC_ZOOM_EASE_LINEAR}
items = {}

def shot_clip(s):
    return by_path[s.get("footage") or PLAN["footage"]]

def sfx_clip(s):
    return by_path[s.get("sfx_file") or PLAN["sfx"]]

def sfx_span(s):
    # an audio clip's source positions count in its own "FPS"
    rate = float(sfx_clip(s).GetClipProperty("FPS") or PLAN["fps"]) / PLAN["fps"]
    length = int(s.get("sfx_tail") or s["dur"])
    return int(round(s["src"] * rate)), int(round((s["src"] + length) * rate)), length

def place_shot(s):
    it = put(s["name"], shot_clip(s), s["src"], s["src"] + s["dur"], s["at"], 1, 1, s["dur"])
    if not it:
        return
    items[s["name"]] = it
    it.SetName(s["name"])
    it.SetProperty("ZoomX", float(s["zoom"])); it.SetProperty("ZoomY", float(s["zoom"]))
    it.SetProperty("Pan", float(s["pan"])); it.SetProperty("Tilt", float(s["tilt"]))
    if s.get("speed"):
        if not it.SetSpeed({"Percentage": float(s["speed"])}):
            problems.append("%s: SetSpeed failed" % s["name"])
        if s.get("optical"):
            it.SetProperty("RetimeProcess", resolve.RETIME_OPTICAL_FLOW)
        if it.GetStart() - S0 != s["at"] or it.GetEnd() - S0 != s["at"] + s["dur"]:
            problems.append("%s moved after the speed change: %d-%d" % (s["name"], it.GetStart() - S0, it.GetEnd() - S0))
    if s.get("dz"):
        it.SetProperty("DynamicZoomEnabled", True)
        it.SetProperty("DynamicZoomEase", EASE[s["dz"]])
    placed.append([s["name"], it.GetStart() - S0, it.GetEnd() - S0, it.GetSourceStartFrame(), it.GetSourceEndFrame()])

def fade(it, track, fade_in, fade_out):
    # A picture fade is a dissolve on the clip's own edge. The fader handles (SetFades) fade a video
    # clip only until the project is closed: Resolve 21.1 does not save them (it does for audio).
    have = set((t.GetStart(), t.GetEnd()) for t in tl.GetItemListInTrack("video", track) or []
               if t.GetType() == "transition")
    for pos, align, n in (("start", "right", int(fade_in or 0)), ("end", "left", int(fade_out or 0))):
        span = (it.GetStart(), it.GetStart() + n) if pos == "start" else (it.GetEnd() - n, it.GetEnd())
        if not n or span in have:
            continue
        t = it.AddTransition({"type": "Cross Dissolve", "category": "simple", "position": pos,
                              "alignment": align, "duration": n})
        if not t or (t.GetStart(), t.GetEnd()) != span:
            problems.append("%s: fade at its %s failed" % (it.GetName(), pos))

def place_dissolve(s):
    if s.get("fade_out") and s["name"] in items:
        fade(items[s["name"]], 1, 0, s["fade_out"])
    if s.get("xfade") and s["name"] in items:
        ok = items[s["name"]].AddTransition({"type": "Cross Dissolve", "category": "simple", "position": "end",
                                              "alignment": "center", "duration": int(s["xfade"])})
        if not ok:
            problems.append("%s: transition failed" % s["name"])

def place_sfx(s):
    if s.get("sfx") is None:
        return None
    a, b, length = sfx_span(s)
    it = put("sfx " + s["name"], sfx_clip(s), a, b, s["at"], 2, 2, length)
    if it:
        it.SetProperty("AudioVolume", float(s["sfx"]))
        it.SetFades({"FadeIn": 2, "FadeOut": 60 if s.get("sfx_tail") else 2})
    return it
'''

BUILD_SCRIPT = r'''
name = PLAN["timeline"]
if timeline_named(name):
    raise RuntimeError("timeline %r exists; build under a new name" % name)
mp.SetCurrentFolder(sub(root, "Timelines"))
tl = mp.CreateEmptyTimeline(name)
proj.SetCurrentTimeline(tl)
S0 = tl.GetStartFrame()
while int(tl.GetTrackCount("video")) < 4:
    tl.AddTrack("video")
while int(tl.GetTrackCount("audio")) < 2:
    tl.AddTrack("audio", "stereo")
for kind, idx, label in (("video", 1, "Gameplay"), ("video", 2, "Captions"), ("video", 3, "Logo"),
                         ("video", 4, "Captions 2"), ("audio", 1, "Music"), ("audio", 2, "Game SFX")):
    tl.SetTrackName(kind, idx, label)

for s in PLAN["shots"]:
    place_shot(s)
for s in PLAN["shots"]:      # transitions once every neighbour is in place
    place_dissolve(s)

mfps = float(music.GetClipProperty("FPS") or PLAN["fps"])
for i, m in enumerate(PLAN["music_cuts"]):
    a, b = int(round(m["src_in"] * mfps)), int(round(m["src_out"] * mfps))
    want = int(round((m["src_out"] - m["src_in"]) * PLAN["fps"]))
    it = put("music %d" % (i + 1), music, a, b, m["at"], 1, 2, want)
    if it:
        it.SetProperty("AudioVolume", float(m["gain"]))
        it.SetFades({"FadeIn": int(m["fade_in"]), "FadeOut": int(m["fade_out"])})
        placed.append(["music %d" % (i + 1), it.GetStart() - S0, it.GetEnd() - S0, it.GetSourceStartTime(), it.GetSourceEndTime()])

nsfx = sum(1 for s in PLAN["shots"] if place_sfx(s))

for c in PLAN["captions"]:
    cname = "%s %s" % (c["name"], c["text"])
    it = put(cname, by_name[cname], 0, c["dur"], c["at"], int(c.get("track", 2)), 1, c["dur"])
    if it:
        fade(it, int(c.get("track", 2)), c["fade_in"], c["fade_out"])
        placed.append([cname, it.GetStart() - S0, it.GetEnd() - S0])
lo = PLAN["logo_overlay"]
it = put("logo", logo, 0, lo["dur"], lo["at"], 3, 1, lo["dur"])
if it:
    it.SetProperty("Pan", float(lo["pan"])); it.SetProperty("Tilt", float(lo["tilt"]))
    fade(it, 3, lo["fade_in"], lo["fade_out"])
    if lo.get("dz"):         # the logo lands large and settles
        it.SetProperty("DynamicZoomEnabled", True)
        it.SetProperty("DynamicZoomEase", EASE[lo["dz"]])
    placed.append(["logo", it.GetStart() - S0, it.GetEnd() - S0])

for m in PLAN["markers"]:    # AddMarker wants an offset from the timeline start
    tl.AddMarker(int(m["at"]), m["color"], m["name"], m.get("note", ""), 1, "plan")
saved = pm.SaveProject()
result = {"timeline": name, "saved": saved, "seconds": round(time.time() - T0, 1),
          "duration_frames": tl.GetEndFrame() - S0, "sfx_clips": nsfx, "placed": placed, "problems": problems}
'''

# A copy of PLAN["patch_from"] in which the gameplay shots and their sounds are made to match the
# plan: what the plan no longer has is removed, what it has and the copy doesn't is placed.
# Music, captions, logo and markers stay as they are in the copy, except that a picture fade the
# plan asks for is added where the copy has none (timelines built with fader handles lost theirs).
PATCH_SCRIPT = r'''
old = timeline_named(PLAN["patch_from"])
if not old:
    raise RuntimeError("no timeline %r to copy" % PLAN["patch_from"])
name = PLAN["timeline"]
if timeline_named(name):
    raise RuntimeError("timeline %r exists; patch under a new name" % name)
mp.SetCurrentFolder(sub(root, "Timelines"))
tl = old.DuplicateTimeline(name)
if not tl:
    raise RuntimeError("could not copy %r" % PLAN["patch_from"])
proj.SetCurrentTimeline(tl)
S0 = tl.GetStartFrame()

def wanted():
    video = {(s["at"], s["at"] + s["dur"], s.get("footage") or PLAN["footage"], s["src"]): s for s in PLAN["shots"]}
    audio = {}
    for s in PLAN["shots"]:
        if s.get("sfx") is not None:
            a, b, length = sfx_span(s)
            audio[(s["at"], s["at"] + length, s.get("sfx_file") or PLAN["sfx"], a)] = s
    return video, audio

def unplanned(kind, track, want):
    # the track's clips the plan doesn't have; `want` is left with what the track lacks
    extra = []
    for it in tl.GetItemListInTrack(kind, track) or []:
        pool = it.GetMediaPoolItem()
        if pool is None:         # a transition
            continue
        key = (it.GetStart() - S0, it.GetEnd() - S0, pool.GetClipProperty("File Path"), it.GetSourceStartFrame())
        if key in want:
            del want[key]
        else:
            extra.append(it)
    return extra

video, audio = wanted()
drop = unplanned("video", 1, video) + unplanned("audio", 2, audio)
removed = [[it.GetName(), it.GetStart() - S0, it.GetEnd() - S0, it.GetSourceStartFrame()] for it in drop]
if drop and not tl.DeleteClips(drop, False):
    raise RuntimeError("could not remove %s" % removed)
order = [s["name"] for s in PLAN["shots"]]
for s in video.values():
    place_shot(s)
for s in video.values():
    place_dissolve(s)
    before = PLAN["shots"][order.index(s["name"]) - 1] if order.index(s["name"]) else None
    if before and before.get("xfade") and before["name"] not in items:
        problems.append("%s: check the dissolve into %s, its second clip was replaced" % (before["name"], s["name"]))
nsfx = sum(1 for s in audio.values() if place_sfx(s))
for track, a, b, fade_in, fade_out in PLAN["fades"]:
    for it in tl.GetItemListInTrack("video", track) or []:
        if it.GetType() != "transition" and (it.GetStart() - S0, it.GetEnd() - S0) == (a, b):
            fade(it, track, fade_in, fade_out)
            break
    else:
        problems.append("no clip on V%d at %d-%d to fade" % (track, a, b))

video, audio = wanted()
left = unplanned("video", 1, video) + unplanned("audio", 2, audio)
for it in left:
    problems.append("still on the timeline, not in the plan: %s at %d" % (it.GetName(), it.GetStart() - S0))
for s in list(video.values()) + list(audio.values()):
    problems.append("in the plan, not on the timeline: %s" % s["name"])
saved = pm.SaveProject()
result = {"timeline": name, "copied_from": PLAN["patch_from"], "saved": saved, "seconds": round(time.time() - T0, 1),
          "duration_frames": tl.GetEndFrame() - S0, "removed": removed, "sfx_clips": nsfx, "placed": placed,
          "problems": problems}
'''


def emit(p, body):
    p = dict(p, shots=[{k: v for k, v in s.items() if k not in ("clamped", "role")} for s in p["shots"]])
    text = json.dumps(p, separators=(",", ":"))
    print("PLAN_JSON = %r" % text)
    # the script reaches Resolve by being pasted into a tool call: a slip in the plan on the way
    # must stop it before it touches a timeline
    print("if sum(ord(c) * (i %% 251 + 1) for i, c in enumerate(PLAN_JSON)) %% 1000000007 != %d:"
          % (sum(ord(c) * (i % 251 + 1) for i, c in enumerate(text)) % 1000000007))
    print("    raise RuntimeError('the plan is not the one trailer.py printed')")
    print(PRELUDE)
    print(body)


def sheet(render, cut):
    p = plan(cut)
    out = os.path.join(HERE, "check", "sheet_" + os.path.splitext(os.path.basename(render))[0] + ".jpg")
    tmp = os.path.join(HERE, "check", "fr")
    os.makedirs(tmp, exist_ok=True)
    for f in os.listdir(tmp):
        os.remove(os.path.join(tmp, f))
    for i, s in enumerate(p["shots"]):
        mid = (s["at"] + s["dur"] / 2) / 60
        label = "%s  %.2fs" % (s["name"], mid)
        subprocess.run(["ffmpeg", "-v", "error", "-nostdin", "-y", "-ss", "%.4f" % mid, "-i", render, "-frames:v", "1",
                        "-vf", "scale=480:-2,drawtext=text='%s':x=5:y=5:fontsize=18:fontcolor=yellow:box=1:boxcolor=black@0.6" % label,
                        os.path.join(tmp, "%02d.png" % (i + 1))], check=True)
    cols = 6
    rows = -(-len(p["shots"]) // cols)
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-framerate", "1", "-i", os.path.join(tmp, "%02d.png"),
                    "-vf", "tile=%dx%d:padding=3" % (cols, rows), "-frames:v", "1", "-q:v", "3", out], check=True)
    print(out)


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else "plan"
    cut = sys.argv[sys.argv.index("--cut") + 1] if "--cut" in sys.argv else "spaceship"
    p = plan(cut)
    if cmd == "plan":
        with open(os.path.join(HERE, "plan_%s.json" % cut), "w") as f:
            json.dump(p, f, indent=1)
        show(p)
    elif cmd == "captions":
        emit(p, CAPTIONS_SCRIPT)
    elif cmd in ("build", "patch"):
        if "--name" in sys.argv:
            p["timeline"] = sys.argv[sys.argv.index("--name") + 1]
        if cmd == "patch":
            if "--from" not in sys.argv:
                sys.exit("patch needs --from OLD_TIMELINE")
            p["patch_from"] = sys.argv[sys.argv.index("--from") + 1]
            lo = p["logo_overlay"]
            p["fades"] = ([[1, s["at"], s["at"] + s["dur"], 0, s["fade_out"]] for s in p["shots"] if s.get("fade_out")]
                          + [[c.get("track", 2), c["at"], c["at"] + c["dur"], c["fade_in"], c["fade_out"]]
                             for c in p["captions"]]
                          + [[3, lo["at"], lo["at"] + lo["dur"], lo["fade_in"], lo["fade_out"]]])
            for untouched in ("markers", "music_cuts", "logo_overlay"):
                del p[untouched]
            p["captions"] = [dict(name=c["name"], text=c["text"]) for c in p["captions"]]
        emit(p, PLACE + (BUILD_SCRIPT if cmd == "build" else PATCH_SCRIPT))
    elif cmd == "sheet":
        sheet(sys.argv[2], cut)
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    main()
