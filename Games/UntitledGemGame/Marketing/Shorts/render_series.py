"""Render one or more of the five single-take follow-ups to Cleanup Crew."""
import json
from pathlib import Path
import subprocess as sp
import sys
import tempfile

import numpy as np
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / '30-cleanup-crew'))
from render import FF, Edit, check, contact_sheet, render_audio, sfx, titles


def effects(edit):
    """Align the attack of each game sample to a frame in the final picture."""
    rate = sfx.RATE
    mix = np.zeros((round(edit.total * rate), 2), np.float32)
    for cue in json.loads((edit.root / 'sound.json').read_text()):
        raw = sfx.load('SFX/' + cue['file'] + '.wav')
        raw = raw[round(cue.get('trim_ms', 0) * rate / 1000):]
        for i, frame in enumerate(cue['frames']):
            pitch = cue.get('pitch', 0) + i * cue.get('step', 0)
            clip = sfx.pitched(raw, pitch)
            start = round(rate * (frame / edit.fps - cue.get('lead_ms', 0) / 1000))
            stop = min(start + len(clip), len(mix))
            if 'length' in cue:
                stop = min(stop, round((frame + cue['length']) * rate / edit.fps))
            src = clip[max(0, -start):stop-start].copy()
            if not len(src) or stop <= 0 or start >= len(mix):
                raise ValueError(f'Cue outside of picture at frame {frame}')
            fade = min(len(src)//2, round(rate * cue.get('fade_ms', 25)/1000))
            attack = min(len(src)//2, round(rate * cue.get('attack_ms', 1)/1000))
            src[:attack] *= np.linspace(0, 1, attack)[:, None]
            src[-fade:] *= np.linspace(1, 0, fade)[:, None]
            src *= 10**(cue['db']/20) / max(.0001, np.max(np.abs(src)))
            pan = cue.get('pan', 0)
            mix[max(start, 0):stop] += src * np.sqrt([1-pan, 1+pan])
    return np.tanh(mix)


def score(edit, tmp):
    music = edit.spec['music']
    if 'break' in music:
        # Keep the music running in time under the gap.
        start, end = music['break']
        path = tmp / 'bed.wav'
        sp.run([*FF, '-ss', str(music['in']), '-t', str(edit.total), '-i', edit.file(music['file']),
                '-af', f'asplit[a][b];[a]afade=t=out:st={start}:d=0.07[c];'
                       f'[b]afade=t=in:st={end}:d=0.02[d];[c][d]amix=inputs=2:normalize=0',
                '-c:a', 'pcm_f32le', path], check=True)
        music.update(file=str(path), **{'in': 0})
    sfx.write(tmp / 'spotted.sfx.wav', effects(edit))
    part, = edit.shots[0]['parts']
    source = part['take']
    part['take'] = tmp / 'spotted.mp4'
    try:
        return render_audio(edit, tmp)
    finally:
        part['take'] = source


def overlays(edit):
    if 'shard' in edit.spec:
        # Keep the header readable even when the eruption fills the top edge.
        shade = Image.new('RGBA', (1080, 620), (4, 7, 16))
        falloff = np.linspace(0, np.pi, shade.height)
        alpha = Image.fromarray((88 * (1 + np.cos(falloff))).astype('uint8')[:, None])
        shade.putalpha(alpha.resize(shade.size))
        yield 0, edit.total, (shade, (0, 0))

        # The shard stops moving for a moment before the click.
        arrow = Image.new('RGBA', (660, 350))
        pen = ImageDraw.Draw(arrow)
        arc = [(24 + 580*t*t, 24 + 246*t*(2-t)) for t in np.linspace(0, 1, 48)]
        for width, color in [(55, (4, 7, 16)), (30, 'white')]:
            for path in [arc, [(511, 197), (604, 270), (501, 317)]]:
                pen.line(path, fill=color, width=width, joint='curve')
        yield *edit.spec['shard'], (arrow.resize((330, 175), Image.Resampling.LANCZOS), (464, 320))
    yield from titles(edit.spec)


def encode(edit, tmp, audio, output):
    # The animations and hit flashes stay on the original 60 Hz timeline.
    shot, = edit.shots
    count = round(edit.fps * edit.total)
    if shot['in'] or shot['speed'] != 1 or shot['parts'][0]['take_fps'] != edit.fps:
        raise ValueError('These cues require full-speed footage starting at frame zero')
    cmd = [*FF, '-i', shot['take'], '-i', audio]
    graph = ['[0:v]scale=in_color_matrix=bt601:out_color_matrix=bt709,setsar=1[v1]']
    for i, (start, end, (tile, (x, y))) in enumerate(overlays(edit), 2):
        layer = tmp / f'{i}.png'
        tile.save(layer)
        cmd += ['-i', layer]
        first, last = round(start * edit.fps), round(end * edit.fps)-1
        graph.append(f"[v{i-1}][{i}:v]overlay={x}:{y}:enable='between(n,{first},{last})'[v{i}]")
    sp.run([*cmd, '-filter_complex', ';'.join(graph), '-map', f'[v{i}]', '-map', '1:a',
            '-t', str(count / edit.fps), '-colorspace', 'bt709', '-color_primaries', 'bt709',
            '-color_trc', 'bt709', '-pix_fmt', 'yuv420p', '-c:v', 'libx264', '-preset', 'veryfast',
            '-crf', '16', '-g', '120', '-c:a', 'aac', '-b:a', '224k', '-ar', '48000',
            '-movflags', '+faststart', output], check=True)


def render(folder):
    edit = Edit(folder / 'edit.json')
    out = edit.output
    if out.exists():
        raise FileExistsError(f'Bump the edit version before replacing {out}')
    out.parent.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out.parent) as work:
        tmp = Path(work)
        encode(edit, tmp, score(edit, tmp), tmp / out.name)
        (tmp / out.name).rename(out)
    problems, notes = check(edit)
    contact_sheet(out, out.with_suffix('.sheet.jpg'), edit.spec['review'], tile_height=400, columns=4)
    sp.run([*FF, '-y', '-ss', str(edit.spec['cover']), '-i', out, '-frames:v', '1', '-q:v', '1',
            out.with_name('cover.jpg')], check=True)
    for note in notes:
        print(note)
    if problems:
        raise SystemExit('\n'.join(problems))
    print('Quality checks passed', out, flush=True)


if __name__ == '__main__':
    for number in sys.argv[1:] or range(31, 36):
        folder, = ROOT.glob(f'{int(number)}-*')
        render(folder)
