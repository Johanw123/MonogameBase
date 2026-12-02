#!/usr/bin/env python3
"""Demo store-page screenshots: frames of the recorded demo run, picked by video time.

    make_screenshots.py            write what is missing
    make_screenshots.py --force    write everything again

screenshots/         3840x2160 PNG masters (git-ignored)
screenshots-upload/  the same frames as JPEG, each under 4.9 MB, for Steam
screenshots-overview.jpg

Add or move a screenshot by editing SHOTS. Tidal Pull was bought at 1733 s and the recording
still has its old spiral, which shows for about 1.5 s from every time that is 6 more than a
multiple of 8 (1750, 1758, ...): keep later field frames away from those.
"""
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
RECORDING = "/home/johan/Videos/btb-runs/2026-11-22_1500_baseline-1/_resolve/session-01.mov"
MAX_BYTES = 4_900_000

# file name, video time in seconds, what it shows; in the suggested gallery order
SHOTS = [
    ("01_genesis_pulse",     1156.0, "Genesis Pulse rings of gems around the planet, mining laser and fleet at work"),
    ("02_gem_flood",          492.0, "The field flooded with gems after a core collapse"),
    ("03_full_arsenal",      2018.0, "Late run: weapons firing together, drones and tractor belts hauling"),
    ("04_golden_field",      1012.0, "A field of golden gems"),
    ("05_core_extraction",    651.5, "Extracting the planet's core"),
    ("06_upgrade_tree",      1754.0, "The upgrade tree"),
    ("07_weaponry",          1652.0, "Weaponry: the ship's mounts and a weapon's own upgrade tree"),
    ("08_tractor_belt",       398.0, "A Tractor Belt carrying gems to the ship"),
    ("09_core_collapse",      490.0, "The core collapsing"),
    ("10_ship_systems",      1334.0, "Ship systems: the Drone Swarm talents"),
    ("11_permanent_talents",  658.0, "Permanent talents chosen after an extraction"),
    ("12_black_hole",         653.0, "The planet becomes a black hole and the fleet moves on"),
    ("13_first_fracture",     196.5, "Early game: the first core fracture"),
]


def run(args):
    subprocess.run(args, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)


def main():
    force = "--force" in sys.argv
    masters, uploads = ROOT / "screenshots", ROOT / "screenshots-upload"
    masters.mkdir(exist_ok=True)
    uploads.mkdir(exist_ok=True)
    for name, t, _ in SHOTS:
        png, jpg = masters / (name + ".png"), uploads / (name + ".jpg")
        if force or not png.exists():
            # the recording is BT.709 limited range; convert once, with full chroma, to RGB
            run(["ffmpeg", "-v", "error", "-y", "-ss", str(t), "-i", RECORDING, "-frames:v", "1", "-vf",
                 "scale=in_color_matrix=bt709:in_range=tv:out_range=pc:flags=accurate_rnd+full_chroma_int+lanczos,"
                 "format=rgb24", str(png)])
        if force or not jpg.exists():
            for quality in (95, 93, 91, 89, 87, 85, 82, 79):
                run(["magick", str(png), "-quality", str(quality), "-sampling-factor", "4:2:0", str(jpg)])
                if jpg.stat().st_size <= MAX_BYTES:
                    break
            else:
                raise SystemExit("%s is over %d bytes even at quality 79" % (jpg.name, MAX_BYTES))
        print("%-24s %7.1f s  %5.2f MB jpg" % (name, t, jpg.stat().st_size / 1e6))
    with tempfile.TemporaryDirectory() as tmp:
        tiles = []
        for name, _, _ in SHOTS:
            tile = str(Path(tmp) / (name + ".png"))
            run(["magick", str(uploads / (name + ".jpg")), "-resize", "960x540", "-gravity", "NorthWest", "-fill", "white",
                 "-undercolor", "#000a", "-pointsize", "26", "-annotate", "+8+6", name, tile])
            tiles.append(tile)
        run(["magick", "montage"] + tiles + ["-tile", "4x", "-geometry", "+4+4", "-background", "black", "-quality", "88",
                                             str(ROOT / "screenshots-overview.jpg")])
    print("wrote screenshots-overview.jpg")


if __name__ == "__main__":
    main()
