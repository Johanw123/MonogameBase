"""Bake the courtyard's short mono effects. Requires Python 3 and NumPy."""
import wave
from pathlib import Path
import numpy as np

RATE = 32000
out = Path(__file__).resolve().parents[2] / "Content" / "Audio"
out.mkdir(exist_ok=True)
rng = np.random.default_rng(8149)


class Sound:
    def __init__(self, duration):
        self.samples = np.zeros(round(RATE * duration))

    def layer(self, at, length, gain, attack, decay, low, high, noise=False):
        start = round(at * RATE)
        target = self.samples[start:start + round(length * RATE)]
        t = np.arange(len(target)) / RATE
        env = np.minimum(1, t / attack) * np.exp(-decay * t / length)
        env *= np.clip((length - t) / .025, 0, 1)
        if noise:
            # Band-limit the turbulence with broad skirts to avoid ringing.
            f = np.fft.rfftfreq(len(t), 1 / RATE)
            band = np.exp(-(f / high)**2) - np.exp(-(f / low)**2)
            signal = np.fft.irfft(np.fft.rfft(rng.normal(size=len(t))) * band, n=len(t))
            signal /= 2.8 * np.std(signal)
        else:
            # Exponential pitch fall (or rise) at the transient.
            phase = high * t + (low - high) * length / 6 * (1 - np.exp(-6 * t / length))
            signal = np.sin(2 * np.pi * phase)
        target += signal * gain * env

    def bell(self, at, freq, gain, duration):
        for ratio, level, damping in [(1, 1, 4), (2.01, .38, 6), (2.72, .15, 8), (4.11, .13, 12)]:
            f = freq * ratio
            self.layer(at, duration, level * gain, .003, damping, f * 1.006, f)

    def save(self, name):
        # Sparse early reflections from the stone walls.
        dry = self.samples.copy()
        for ms, level in [(27, .13), (51, -.11), (84, .075), (115, .052), (169, -.038)]:
            delay = round(RATE * ms / 1000)
            self.samples[delay:] += dry[:-delay] * level
        y = self.samples
        y -= np.mean(y)
        y[-800:] *= np.linspace(1, 0, 800)
        pcm = np.round(y * (25000 / np.max(np.abs(y)))).astype('<i2')
        with wave.open(str(out / (name + ".wav")), "wb") as file:
            file.setparams((1, 2, RATE, 0, "NONE", ""))
            file.writeframes(pcm.tobytes())


# A common family of struck brass notes for the interface and run events.
for name, notes, spacing, tail in [
    ('click', [880, 1320], .023, .16), ('gold', [1320, 1760, 2217], .054, .36),
    ('clear', [330, 494, 659, 988], .115, 1.14),
    ('down', [330, 311, 220, 165], .143, .75),
    ('revive', [440, 554, 659, 880, 1109], .075, 1.0),
    ('heal', [659, 988, 1318], .062, .79),
    ('ice', [1568, 2349, 1976, 1175, 3136], .032, .65),
    ('critical', [1046, 1568], .021, .24),
]:
    s = Sound(len(notes) * spacing + tail + .09)
    for i, freq in enumerate(notes):
        s.bell(i * spacing, freq, .8, tail)
    if name in ('ice', 'critical'):
        s.layer(0, .28, 1.5, .012, 5, 940, 9800, True)
        s.layer(.01, .25, .9, .004, 6, 360, 82)
    elif name in ('heal', 'revive'):
        s.layer(0, .68, .47, .12, 3, 1400, 6300, True)
    elif name == 'click':
        s.layer(0, .081, 2, .002, 7, 330, 177)
    s.save(name)

# Body, attack and air layers, followed by cue-specific textures.
for name, length, start, end, band, attack in [
    ('draw', .27, 820, 236, 5400, .013),
    ('sweep', .34, 366, 90, 3480, .088),
    ('impact', .19, 305, 66, 1100, .003),
    ('hurt', .36, 164, 46, 520, .012),
    ('break', .38, 242, 47, 1270, .008),
    ('fire', .49, 300, 65, 860, .046),
    ('inferno', 1.12, 180, 39, 640, .13),
    ('thunder', .81, 194, 48, 3640, .006),
    ('rift', .96, 142, 41, 630, .017),
    ('phase', .43, 320, 960, 5600, .066),
    ('spirit', .41, 620, 294, 4500, .024),
    ('hex', .71, 666, 155, 1220, .063),
    ('horn', 1.42, 91, 110, 482, .14),
]:
    s = Sound(length + .18)
    s.layer(0, length, .66, attack, 5, start, end)
    s.layer(0, length, 1.8, attack, 4, band * .15, band, True)
    if name in ('spirit', 'phase', 'hex'):
        for ratio in [1.01, 1.5, 2.0]:
            s.layer(.02, length, .28, attack, 5, start * ratio, end * ratio)
    if name in ('fire', 'inferno', 'thunder', 'rift', 'break'):
        s.layer(.04, length, 1.4, .035, 4, 44, 226, True)
        for t in rng.uniform(.002, length * .82, 29):
            s.layer(t, .066, rng.uniform(.1, .95) * (1 - t / length),
                    .001, 6, 1100, 9400 if name == 'thunder' else 5400, True)
    if name == 'thunder':
        for t in (0, .04, .127):
            s.layer(t, .14, 1, .003, 5, 2000, 8500, True)
    if name == 'horn':
        for r in (1.5, 2, 2.02, 3, 4):
            s.layer(0, length, 1.3 / r, .16, 3, start * r, end * r)
    if name in ('draw', 'sweep'):
        s.bell(attack, 1180 if name == 'sweep' else 590, .34, .2)
    s.save(name)

# Short stone footfall and a heavier second beat when a delayed spell lands.
s = Sound(.145)
s.layer(0, .11, .83, .003, 5, 202, 82)
s.layer(.004, .09, 1.27, .002, 5, 560, 3500, True)
s.layer(.027, .08, .68, .01, 4, 230, 840, True)
s.save('step')

s = Sound(.81)
s.layer(0, .45, .92, .002, 4, 235, 47)
s.layer(.021, .67, .72, .021, 4, 94, 36)
s.layer(0, .15, 2.2, .002, 6, 780, 7100, True)
s.layer(.009, .66, 2.1, .013, 5, 80, 1480, True)
for t in (.034, .066, .112, .158, .185, .241, .332):
    s.layer(t, .087, .58 - t, .002, 6, 1500, 6200, True)
s.save('slam')
