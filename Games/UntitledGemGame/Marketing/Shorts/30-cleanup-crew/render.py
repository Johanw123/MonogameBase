"""One continuous take. Cut the music for one bar and follow the lone Drifter."""
import json
import subprocess as sp
import sys
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "Skills/beyond-the-belt-shorts/scripts"))
import sfx
from common import LOGO, contact_sheet
from render_short import Edit, render_audio, check

FONT = "/usr/share/fonts/TTF/FiraSans-ExtraBold.ttf"
INK = (4, 7, 16)
FF = ["ffmpeg", "-v", "error", "-nostdin"]


def caption(text, size, y):
    """Fixed placement, with a small shadow to separate white text from bright gems."""
    font = ImageFont.truetype(FONT, size)
    lines = text.splitlines()
    assert max(map(font.getlength, lines)) < 872, text
    tile = Image.new("RGBA", (1080, size * len(lines) + 60))
    draw = ImageDraw.Draw(tile)
    for i, line in enumerate(lines):
        for dy, color in [(6, INK), (0, "white")]:
            draw.text((519, 22 + size * (.5 + i) + dy), line, font=font, anchor="mm",
                      fill=color, stroke_fill=INK, stroke_width=7)
    return tile, (0, int(y - 22 - size * len(lines) / 2))


def logo():
    src = Image.open(LOGO).convert("RGBA")
    src = src.crop(src.getchannel("A").getbbox())
    src.thumbnail((606, 215), Image.Resampling.LANCZOS)
    card = Image.new("RGBA", (1080, 360))
    xy = ((1040 - src.width) // 2, 34)
    card.paste(INK, xy + (xy[0]+src.width, xy[1]+src.height), src.getchannel("A"))
    card = card.filter(ImageFilter.GaussianBlur(12))
    card.alpha_composite(src, xy)
    call, pos = caption("Wishlist on Steam", 56, 294)
    card.alpha_composite(call, pos)
    return card, (0, 156)


def effects_track(edit):
    """Spot effects on the picture. The replay has a different flight path and cooldowns."""
    cues = json.loads((HERE / "sound.json").read_text())
    mix = np.zeros((round(edit.total * sfx.RATE), 2), dtype=np.float32)

    def play(frame, file, db, pitch=0, pan=0, *, lead=0, trim=0, stop=None):
        # lead and trim are milliseconds. Place the audible attack on the marked frame.
        path = file if "/" in file or file == "gem" else "Shapeform/" + file
        raw = sfx.load("SFX/" + path + ".wav")[round(trim * sfx.RATE / 1000):]
        sound = sfx.pitched(raw, pitch).copy()
        start = round((frame / edit.fps - lead / 1000) * sfx.RATE)
        end = min(start + len(sound), len(mix))
        if stop is not None:
            end = min(end, round(stop * sfx.RATE / edit.fps))
        sound = sound[:end-start]
        fade = min(len(sound)//2, int(.025*sfx.RATE))
        sound[:48] *= np.linspace(0, 1, 48)[:, None]
        sound[-fade:] *= np.linspace(1, 0, fade)[:, None]
        sound *= 10**(db / 20) / np.max(np.abs(sound))
        mix[start:end] += sound * np.sqrt([1-pan, 1+pan])

    for i, (shot, hit) in enumerate(zip(cues["cannon"]["shots"], cues["cannon"]["hits"], strict=True)):
        play(shot, "cannon", -10, .05*i, -.32)
        play(hit, "heavy-impact", -14, -.05*i, .16, lead=6)
        play(hit, "debris", -23, .42 + .08*i, .2, stop=hit+14)

    rockets = cues["rockets"]
    for i, frame in enumerate(rockets["launch"]):
        play(frame, "rocket", -14-i, -.23+.08*i, -.3, lead=82)
    for i, frame in enumerate(rockets["split"]):
        play(frame, "cluster", -17-i, .26+.08*i, .05)
    for i, frame in enumerate(rockets["impact"]):
        play(frame, "heavy-impact", -12-i, -.12+.07*i, .22, lead=8)
        play(frame, "debris", -17-i, .08*i, .12)
        play(frame+1, "gem", -20-i*.6, -.15+.06*i, .28, lead=9)

    laser = cues["laser"]
    on, off = laser["on"], laser["off"]
    play(on, "surge", -11, -.25, lead=5)
    play(on, "energy-release", -14, -.28, trim=335, stop=off)
    play(on, "EventOverrides/RefuelLoop-84d4cec309587ff5", -20, -.85, stop=off)
    play(off, "electric", -19, -.38, .08, lead=35)

    # Short pickup and docking transients leave a gap between trips.
    for i, (pickup, dock) in enumerate(zip(cues["drifter"]["pickup"], cues["drifter"]["return"], strict=True)):
        play(pickup, "gem", -13, -.18+.06*i, -.18, lead=10, stop=dock)
        play(dock, "Menu/thuck_2", -13, -.18+.02*i, -.33)
        play(dock, "cargo", -31, -.32, -.33, trim=40, stop=dock+9)

    fleet = cues["fleet"]
    play(fleet["launch"], "wing-launch", -7, -.24, -.25, lead=12)
    play(fleet["second_wave"], "wing-launch", -12, .12, -.18, lead=10)
    play(fleet["boost"], "speedboost", -12, -.08, .04, lead=105)
    # Each group follows a visible patch clearing. Avoid a fixed metronome of pickups.
    for i, (frame, count, pan) in enumerate(fleet["collections"]):
        for j in range(count):
            play(frame + 2*j, "gem", -18 - .8*j, -.30 + .045*j + .05*(i%4), pan, lead=11)
    return np.tanh(mix)


def score(edit, tmp):
    # Old Starship at 100 BPM. Leave pickups exposed for four beats before the fleet arrives.
    music = edit.spec["music"]
    path = tmp / "break.wav"
    sp.run([*FF, "-ss", str(music["in"]), "-t", str(edit.total), "-i", edit.file(music["file"]),
            "-af", "asplit[a][b];[a]afade=t=out:st=7.74:d=0.07[c];"
                   "[b]afade=t=in:st=10.18:d=0.02[d];[c][d]amix=inputs=2:normalize=0",
            "-c:a", "pcm_f32le", path], check=True)
    music.update(file=str(path), **{"in": 0})
    sfx.write(tmp / "shift.sfx.wav", effects_track(edit))
    # The shared mixer looks for a sibling .sfx.wav beside the take.
    edit.shots[0]["parts"][0]["take"] = tmp / "shift.mp4"
    return render_audio(edit, tmp)


def callout(base, full, track, subject):
    """Use the same frame for the wide view and the tracked detail, including engine trails."""
    cx, cy = center = track["center"]
    x, y = subject
    # Draw a curved leader on a small supersampled transparent layer.
    a = np.array(center)
    v = np.array(subject) - a
    length = np.linalg.norm(v)
    u = v / length
    n = np.array([u[1], -u[0]])
    if length > 232:
        bend = min(95, (length - 220) * .28)
        start = a + u * 136
        end = a + v - u * 44
        ctrl = (start + end) / 2 + n * bend
        tangent = (end - ctrl) / np.linalg.norm(end - ctrl)
        side = np.array([tangent[1], -tangent[0]])
        curve = [(1-t)**2*start + 2*t*(1-t)*ctrl + t*t*end for t in np.linspace(0, 1, 38)]
        tip = [end-34*tangent+19*side, end, end-34*tangent-19*side]
        lo = np.floor(np.min(curve + tip, axis=0)).astype(int) - 12
        size = np.ceil(np.max(curve + tip, axis=0) - lo).astype(int) + 12
        layer = Image.new("RGBA", tuple(size * 2))
        draw = ImageDraw.Draw(layer)
        for width, color in [(26, INK), (14, "white")]:
            for path in [curve, tip]:
                draw.line([tuple(2*(p-lo)) for p in path], fill=color, width=width, joint="curve")
        layer = layer.resize(tuple(size), Image.Resampling.LANCZOS)
        base.paste(layer, tuple(lo), layer)

    # Coordinates are in the 1080p output. The detail comes from the 4K source.
    half = track.get("width", 80)
    if "anchor" in track:
        # Keep some of the back-and-forth motion in the close-up on the short trips.
        x, y = 0.6 * np.array(track["anchor"]) + 0.4 * np.array(subject)
    box = (2*x-half, 2*y-half, 2*x+half, 2*y+half)
    view = full.transform((300, 300), Image.Transform.EXTENT, box,
                          resample=Image.Resampling.BICUBIC, fillcolor=(8, 11, 20))
    rim = Image.new("RGBA", (900, 900))
    d = ImageDraw.Draw(rim)
    for margin, color in [(0, INK), (12, "white"), (31, INK)]:
        d.ellipse((margin, margin, 899-margin, 899-margin), fill=color)
    mask = Image.new("L", (900, 900))
    ImageDraw.Draw(mask).ellipse((36,36,863,863), fill=255)
    rim = rim.resize((300, 300), Image.Resampling.LANCZOS)
    rim.paste(view, mask=mask.resize(view.size, Image.Resampling.LANCZOS))
    base.paste(rim, (cx-150, cy-150), rim)


def compose(frame, t, tracks, layers):
    base = frame.resize((1080, 1920), Image.Resampling.BOX)
    for track in tracks:
        keys, x, y = np.array(track["points"]).T
        if keys[0] <= t <= keys[-1]:
            pos = np.interp(t, keys, x), np.interp(t, keys, y)
            callout(base, frame, track, pos)
    for start, end, (tile, xy) in layers:
        if start <= t < end:
            base.paste(tile, xy, tile)
    return base


def titles(spec):
    layers = [(c["at"], c["at"] + c["dur"], caption(c["text"], c["size"], c["y"]))
              for c in spec["texts"]]
    layers.append((spec["logo_at"], 100, logo()))
    return layers


def encode(edit, tracks, audio, output):
    # Decode at source resolution only when the close-up needs the extra detail.
    layers = titles(edit.spec)
    shot, = edit.shots
    count = round(edit.fps * edit.total)
    borders = {0, count}
    for track in tracks:
        points = track["points"]
        borders.update([round(points[0][0]*edit.fps), round(points[-1][0]*edit.fps)+1])
    borders = sorted(borders)
    cmd = [*FF, "-f", "rawvideo", "-s", "1080x1920", "-r", str(edit.fps),
           "-pix_fmt", "rgb24", "-i", "-", "-i", audio, "-vf",
           "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p",
           "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
           "-c:v", "libx264", "-preset", "fast", "-crf", "16", "-g", "120",
           "-c:a", "aac", "-b:a", "224k", "-ar", "48000", "-movflags", "+faststart", output]
    with sp.Popen(cmd, stdin=sp.PIPE) as encoder:
        for start, end in zip(borders, borders[1:]):
            detail = any(round(t["points"][0][0]*edit.fps) == start for t in tracks)
            size = (2160, 3840) if detail else (1080, 1920)
            print(f"Frames {start} through {end-1}", flush=True)
            decoder = [*FF, "-ss", str(shot["in"]+start/edit.fps), "-i", shot["take"],
                       "-frames:v", str(end-start), "-vf", f"scale={size[0]}:{size[1]}:flags=lanczos",
                       "-pix_fmt", "rgb24", "-f", "rawvideo", "-"]
            with sp.Popen(decoder, stdout=sp.PIPE) as source:
                for i in range(start, end):
                    frame = Image.frombytes("RGB", size, source.stdout.read(size[0]*size[1]*3))
                    result = compose(frame, i/edit.fps, tracks, layers)
                    encoder.stdin.write(result.tobytes())
            if source.returncode:
                raise RuntimeError("Decoding failed")
        encoder.stdin.close()
    if encoder.returncode:
        raise RuntimeError("Encoding failed")


def main():
    edit = Edit(HERE / "edit.json")
    out = edit.output
    if out.exists():
        raise FileExistsError(f"Bump the version in edit.json before replacing {out}")
    out.parent.mkdir(exist_ok=True)
    tracks = json.loads((HERE / "track.json").read_text())
    with tempfile.TemporaryDirectory(dir=out.parent) as folder:
        tmp = Path(folder)
        video = tmp / out.name
        encode(edit, tracks, score(edit, tmp), video)
        video.rename(out)
    problems, notes = check(edit)
    contact_sheet(out, out.with_suffix(".sheet.jpg"), [0, 1.5, 2.8, 3.7, 5.2, 6.7, 7.6, 9.5,
                  10.6, 11.6, 12.9, 14.8], tile_height=480, columns=4)
    sp.run([*FF, "-y", "-ss", "8.4", "-i", out, "-frames:v", "1", "-q:v", "1",
            out.with_name("cover.jpg")], check=True)
    for note in notes:
        print(note)
    if problems:
        raise SystemExit("\n".join(problems))
    print("Quality checks passed", out)


if __name__ == "__main__":
    main()
