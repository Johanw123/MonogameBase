#!/usr/bin/env python3
"""itch.io page assets from the 4K takes in takes/: looping GIFs and 1920x1080 JPEG screenshots.

    make_assets.py            write what is missing, then check everything
    make_assets.py --force    write everything again

gifs/          looping GIFs, each under 2.9 MB (itch.io turns away images over 3 MB)
screenshots/   1920x1080 JPEGs, each under 2.9 MB
gifs-overview.jpg, screenshots-overview.jpg, review.html, manifest.json

assets.json lists both sets in page order. A GIF names its take, `in` and `dur` (seconds),
and optionally `zoom` and `focus` ([x, y], 0..1) to crop in on part of the frame. A
screenshot names a lossless still the capture saved (`still`), or a take and a time (`at`).
`beyond_demo` says what an asset shows that the demo holds back; leave it out when nothing is.
The takes come from scenes/ (see ITCH_PAGE.md) and are not in Git.
"""
import html
import json
import math
import subprocess
import sys
import tempfile
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent
MAX_BYTES = 2_900_000
LOOP = 0.35  # seconds of crossfade from the end of a GIF back to its start
# width, frames per second, colours: the first that fits under MAX_BYTES is kept. The rates are
# the ones a GIF can time exactly (its frame delays are whole hundredths of a second).
GIF_LADDER = [(640, '20', 192), (640, '50/3', 192), (640, '25/2', 192), (640, '25/2', 128), (640, '10', 128),
              (640, '10', 96), (640, '10', 64), (640, '25/3', 64), (560, '10', 64), (480, '10', 64), (480, '25/3', 48)]
# The space background drifts a little every frame, so no pixel of it repeats and a GIF stores
# all of it again each frame. Levels below 4% go to black first: the faint nebula is lost, the
# stars stay, and a GIF comes out about a quarter smaller. Screenshots are not touched.
GIF_BLACK_FLOOR = "curves=all='0/0 0.04/0 0.2/0.195 1/1'"


def run(args):
    return subprocess.run(args, capture_output=True, check=True)


def crop_filter(zoom, focus, width=3840, height=2160):
    if zoom <= 1.0:
        return None
    cw, ch = int(width / zoom) // 2 * 2, int(height / zoom) // 2 * 2
    cx = max(0, min(width - cw, round(focus[0] * width - cw / 2)))
    cy = max(0, min(height - ch, round(focus[1] * height - ch / 2)))
    return f'crop={cw}:{ch}:{cx}:{cy}'


def capture_report(take):
    """The take's capture log, checked: a finished 4K/60 capture at normal speed."""
    report = json.loads(take.with_suffix('.capture.json').read_text())
    assert report['completed'], take
    assert (report['width'], report['height'], report['fps']) == (3840, 2160, 60), take
    assert report['scene']['time_scale'] == 1 and report['scene']['stats']['AutoRefuel'] is True, take
    return report


def make_gif(spec, force, workdir):
    take = ROOT / spec['take']
    capture_report(take)
    out = ROOT / 'gifs' / (spec['name'] + '.gif')
    if out.exists() and not force:
        return out
    dur = spec['dur']
    crop = crop_filter(spec.get('zoom', 1.0), spec.get('focus', [0.5, 0.5]))
    # The loop first, as a near-lossless 60 fps intermediate: the last LOOP seconds fade into the
    # first. Sixty frames a second keeps the frame spacing even at every rate in the ladder.
    loop = Path(workdir) / (spec['name'] + '.mkv')
    graph = (
        f"[0:v]{crop + ',' if crop else ''}fps=60,scale=1280:720:flags=lanczos,setsar=1,split=3[m][t][h];"
        f"[m]trim=start={LOOP}:end={dur},setpts=PTS-STARTPTS[main];"
        f"[t]trim=start={dur}:end={dur + LOOP},setpts=PTS-STARTPTS[tail];"
        f"[h]trim=end={LOOP},setpts=PTS-STARTPTS[head];"
        f"[tail][head]xfade=transition=fade:duration={LOOP}:offset=0[seam];"
        "[main][seam]concat=n=2:v=1:a=0[out]"
    )
    run(['ffmpeg', '-v', 'error', '-y', '-ss', str(spec['in']), '-t', str(dur + LOOP + 0.1), '-i', str(take),
         '-filter_complex', graph, '-map', '[out]', '-an', '-c:v', 'libx264', '-preset', 'veryfast', '-crf', '8',
         '-pix_fmt', 'yuv444p', str(loop)])
    for width, fps, colours in GIF_LADDER:
        palette = (
            f"{GIF_BLACK_FLOOR},fps={fps},scale={width}:-2:flags=lanczos,split[a][b];"
            f"[a]palettegen=max_colors={colours}:stats_mode=diff[p];"
            "[b][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle"
        )
        run(['ffmpeg', '-v', 'error', '-y', '-i', str(loop), '-filter_complex', palette, '-loop', '0', str(out)])
        if out.stat().st_size < MAX_BYTES:
            break
    else:
        raise SystemExit(f'{out.name} is over {MAX_BYTES} bytes at the smallest setting; shorten it in assets.json')
    return out


def make_screenshot(spec, force, workdir):
    out = ROOT / 'screenshots' / (spec['name'] + '.jpg')
    if 'still' in spec:
        source = ROOT / spec['still']
        take = source.with_name(source.name.rsplit('_', 1)[0] + '.mp4')
    else:
        take = ROOT / spec['take']
        source = Path(workdir) / (spec['name'] + '.png')
    capture_report(take)
    if out.exists() and not force:
        return out
    if 'still' not in spec:
        run(['ffmpeg', '-v', 'error', '-y', '-ss', str(spec['at']), '-i', str(take), '-frames:v', '1', str(source)])
    image = Image.open(source).convert('RGB')
    assert image.size == (3840, 2160), (source, image.size)
    image = image.resize((1920, 1080), Image.Resampling.LANCZOS)
    for quality in (95, 92, 88, 85):
        image.save(out, quality=quality, subsampling=0, optimize=True)
        if out.stat().st_size < MAX_BYTES:
            break
    else:
        raise SystemExit(f'{out.name} is over {MAX_BYTES} bytes at quality 85')
    return out


def overview(items, tile, target):
    cols, tw, th, pad, label = 4, 440, 248, 16, 34
    rows = math.ceil(len(items) / cols)
    canvas = Image.new('RGB', (cols * (tw + pad) + pad, rows * (th + label + pad) + pad), (15, 20, 26))
    draw = ImageDraw.Draw(canvas)
    try:
        font = ImageFont.truetype('/usr/share/fonts/TTF/DejaVuSans.ttf', 18)
    except OSError:
        font = ImageFont.load_default()
    for index, item in enumerate(items):
        row, col = divmod(index, cols)
        x, y = pad + col * (tw + pad), pad + row * (th + label + pad)
        canvas.paste(tile(item).convert('RGB').resize((tw, th), Image.Resampling.LANCZOS), (x, y))
        draw.text((x, y + th + 6), item['name'], fill=(224, 236, 245), font=font)
    canvas.save(target, quality=90, optimize=True)


def middle_frame(spec):
    gif = Image.open(ROOT / 'gifs' / (spec['name'] + '.gif'))
    gif.seek(gif.n_frames // 2)
    return gif.copy()


def check(spec):
    """Every listed file exists in the promised format and size; returns the manifest rows."""
    rows = []
    for clip in spec['gifs']:
        path = ROOT / 'gifs' / (clip['name'] + '.gif')
        gif = Image.open(path)
        assert gif.format == 'GIF' and gif.n_frames > 1 and gif.info.get('loop') == 0, path
        assert path.stat().st_size < MAX_BYTES, path
        seconds = sum(frame_duration(gif, index) for index in range(gif.n_frames)) / 1000
        assert abs(seconds - clip['dur']) < 0.25, (path, seconds)
        rows.append({'file': f'gifs/{path.name}', 'bytes': path.stat().st_size, 'size': list(gif.size),
                     'frames': gif.n_frames, 'seconds': round(seconds, 2), 'shows': clip['shows'],
                     'beyond_demo': clip.get('beyond_demo')})
    for shot in spec['screenshots']:
        path = ROOT / 'screenshots' / (shot['name'] + '.jpg')
        image = Image.open(path)
        assert image.format == 'JPEG' and image.size == (1920, 1080), path
        assert path.stat().st_size < MAX_BYTES, path
        rows.append({'file': f'screenshots/{path.name}', 'bytes': path.stat().st_size, 'size': [1920, 1080],
                     'shows': shot['shows'], 'beyond_demo': shot.get('beyond_demo')})
    return rows


def frame_duration(gif, index):
    gif.seek(index)
    return gif.info.get('duration', 0)


def review_page(spec):
    def card(folder, item, tag):
        name = item['name']
        label = html.escape(name.replace('_', ' '))
        note = ' <span class="full">beyond the demo</span>' if item.get('beyond_demo') else ''
        beyond = f'<p class="beyond">Beyond the demo: {html.escape(item["beyond_demo"])}</p>' if item.get('beyond_demo') else ''
        return (f'<article><h3>{label}{note}</h3><a href="{folder}/{name}.{tag}"><img loading="lazy" '
                f'src="{folder}/{name}.{tag}" alt="{html.escape(item["shows"])}"></a>'
                f'<p>{html.escape(item["shows"])}</p>{beyond}</article>')
    gifs = ''.join(card('gifs', clip, 'gif') for clip in spec['gifs'])
    shots = ''.join(card('screenshots', shot, 'jpg') for shot in spec['screenshots'])
    (ROOT / 'review.html').write_text(
        '<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">'
        '<title>Beyond the Belt: itch.io assets, 12 December 2026</title>'
        '<style>body{font:16px system-ui;background:#10161d;color:#e8f1f7;max-width:1400px;margin:30px auto;padding:20px}'
        'a{color:#6fe3e5}.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(340px,1fr));gap:24px}'
        'article{background:#18232d;padding:16px;border-radius:12px}img{display:block;width:100%;height:auto}'
        'h3{font-size:18px;margin-top:0}p{color:#b7c6d2;font-size:14px}'
        '.full{font-size:12px;color:#10161d;background:#e7b95a;border-radius:4px;padding:1px 6px;margin-left:6px}'
        '.beyond{color:#e7b95a}</style>'
        '<h1>Beyond the Belt: itch.io assets, 12 December 2026</h1>'
        '<p>Real gameplay with staged progression, recorded from the 11 December build. Nothing is published. '
        'Assets marked <span class="full">beyond the demo</span> show something the demo holds back; the note under each says what. '
        '<a href="ITCH_PAGE.md">Formats and placement</a></p>'
        f'<h2>GIFs</h2><div class="grid">{gifs}</div><h2>Screenshots</h2><div class="grid">{shots}</div></html>\n')


def main():
    force = '--force' in sys.argv
    spec = json.loads((ROOT / 'assets.json').read_text())
    (ROOT / 'gifs').mkdir(exist_ok=True)
    (ROOT / 'screenshots').mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as workdir:
        for clip in spec['gifs']:
            path = make_gif(clip, force, workdir)
            gif = Image.open(path)
            print(f'GIF    {path.name:30} {gif.size[0]}x{gif.size[1]} {gif.n_frames:3} frames {path.stat().st_size / 1e6:5.2f} MB',
                  flush=True)
        for shot in spec['screenshots']:
            path = make_screenshot(shot, force, workdir)
            print(f'STILL  {path.name:30} {path.stat().st_size / 1e6:5.2f} MB', flush=True)
    rows = check(spec)
    overview(spec['gifs'], middle_frame, ROOT / 'gifs-overview.jpg')
    overview(spec['screenshots'], lambda shot: Image.open(ROOT / 'screenshots' / (shot['name'] + '.jpg')),
             ROOT / 'screenshots-overview.jpg')
    review_page(spec)
    (ROOT / 'manifest.json').write_text(json.dumps(rows, indent=2) + '\n')
    print(f'PASS: {len(spec["gifs"])} GIFs, {len(spec["screenshots"])} screenshots, every file under {MAX_BYTES / 1e6:.1f} MB')


if __name__ == '__main__':
    main()
