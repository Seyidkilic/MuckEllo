"""Synthesises every sound of the arena.   python make_sounds.py <output folder>"""
import os
import sys
import wave

import numpy as np

OUT, RATE = sys.argv[1], 24000
rng = np.random.default_rng(11)


def line(seconds):
    return np.arange(int(seconds * RATE)) / RATE


def noise(n, low, high):
    """Noise limited to a frequency band with soft edges."""
    f = np.fft.rfftfreq(n, 1 / RATE)
    s = np.fft.rfft(rng.standard_normal(n))
    s *= 1 / (1 + (low / np.maximum(f, 1)) ** 4) / (1 + (f / high) ** 4)
    x = np.fft.irfft(s, n)
    return x / (np.abs(x).max() + 1e-9)


def sweep_noise(t, start, end, width=0.5, steps=24):
    """Noise whose band moves: whooshes and breath."""
    n, out = len(t), np.zeros(len(t))
    for k in range(steps):
        c = start * (end / start) ** (k / (steps - 1))
        out += noise(n, c * (1 - width / 2), c * (1 + width / 2)) * np.exp(-((t / t[-1] * (steps - 1) - k) / 1.1) ** 2)
    return out / np.abs(out).max()


def modes(t, base, ratios, decays, gains, bend=0.0):
    """Struck object: a sum of ringing partials."""
    return sum(g * np.sin(2 * np.pi * base * r * (t + bend * (np.exp(-t * 18) - 1) / -18)) * np.exp(-t / d) for r, d, g in zip(ratios, decays, gains))


def tone(t, freq, shape=0.0):
    """Tone along a frequency curve; shape adds overtones like a throat."""
    phase = 2 * np.pi * np.cumsum(np.broadcast_to(freq, t.shape)) / RATE
    return np.sin(phase + shape * np.sin(phase) + shape * 0.6 * np.sin(2 * phase + 0.7))


def env(t, attack, hold, release):
    return np.clip(t / attack, 0, 1) * np.where(t < attack + hold, 1, np.exp(-(t - attack - hold) / release))


def echo(x, delays, tail):
    out = np.concatenate([x, np.zeros(int(tail * RATE))])
    for d, g in delays:
        k = int(d * RATE)
        out[k:k + len(x)] += x * g
    return out


def thump(t, start, end, decay):
    return np.sin(2 * np.pi * np.cumsum(end + (start - end) * np.exp(-t * 28)) / RATE) * np.exp(-t / decay)


def growl(t, base, shape, rough, breath):
    wobble = 1 + 0.05 * np.sin(2 * np.pi * 5.3 * t) + 0.09 * noise(len(t), 1, 18)
    voice = tone(t, base * wobble, 2.6) * (0.65 + 0.35 * np.sin(2 * np.pi * rough * t + 1.4 * noise(len(t), 2, 20)))
    return (voice + breath * noise(len(t), np.mean(base) * 4, np.mean(base) * 22) * (0.6 + 0.4 * voice)) * shape


def save(name, x, peak=0.8):
    x = np.tanh(1.3 * x / (np.abs(x).max() + 1e-9))
    fade = min(len(x) // 4, int(0.03 * RATE))
    x[-fade:] *= np.linspace(1, 0, fade)
    x[:24] *= np.linspace(0, 1, 24)
    x = x / np.abs(x).max() * peak
    with wave.open(os.path.join(OUT, "%s.wav" % name), "wb") as f:
        f.setnchannels(1), f.setsampwidth(2), f.setframerate(RATE)
        f.writeframes((x * 32767).astype("<i2").tobytes())



def bell(t, f, d=0.25, g=1.0):
    return g * modes(t, f, (1, 2.0, 3.01), (d, d * 0.5, d * 0.25), (1, 0.35, 0.15))


def notes(t, seq, d=0.25):
    return sum((t >= at) * bell(np.maximum(t - at, 0), f, d) for at, f in seq)


t = line(0.22)
save("beep", bell(t, 660, 0.06), 0.5)
t = line(0.7)
save("go", tone(t, 880, 0.9) * env(t, 0.005, 0.28, 0.1) + 0.6 * tone(t, 1320, 0.6) * env(t, 0.005, 0.28, 0.1), 0.6)
t = line(0.25)
save("hit", thump(t, 260, 90, 0.05) + 0.7 * noise(len(t), 500, 4200) * np.exp(-t / 0.02), 0.6)
t = line(0.6)
save("ko", thump(t, 200, 42, 0.16) * 1.2 + 0.5 * noise(len(t), 200, 3000) * np.exp(-t / 0.05) + 0.4 * tone(t, 520 - 380 * t / t[-1], 1.0) * np.exp(-t / 0.15), 0.75)
t = line(0.9)
save("win", notes(t, ((0, 523), (0.11, 659), (0.22, 784), (0.34, 1047)), 0.3), 0.6)
save("lose", notes(t, ((0, 440), (0.16, 370), (0.34, 294)), 0.3), 0.55)
t = line(1.5)
horn = sum(tone(t, f * (1 + 0.004 * np.sin(2 * np.pi * 5 * t)), 1.4) for f in (233, 294, 349)) * env(t, 0.03, 0.75, 0.2)
save("goal", horn, 0.6)
t = line(2.4)
crowd = sum(tone(t, f * (1 + 0.05 * noise(len(t), 1, 6)), 2.0) * (0.6 + 0.4 * noise(len(t), 2, 9)) for f in (310, 365, 430, 505, 610)) * 0.25 + 0.9 * noise(len(t), 500, 2800) * (0.7 + 0.3 * noise(len(t), 4, 20))
save("cheer", crowd * np.sin(np.pi * np.clip(t / 2.35, 0, 1)) ** 0.8, 0.45)
t = line(0.5)
trill = 2300 + 160 * np.sign(np.sin(2 * np.pi * 32 * t))
save("whistle", (tone(t, trill, 0.2) + 0.25 * noise(len(t), 2000, 5000)) * env(t, 0.01, 0.34, 0.04), 0.35)
t = line(0.3)
save("kick", thump(t, 190, 62, 0.07) + 0.4 * noise(len(t), 300, 2200) * np.exp(-t / 0.015), 0.7)
t = line(0.7)
save("pickup", notes(t, ((0, 784), (0.07, 1175), (0.14, 1568)), 0.18), 0.5)
t = line(0.6)
save("jump", tone(t, 180 + 720 * (t / t[-1]) ** 0.7, 0.8) * np.exp(-t / 0.16) + 0.5 * sweep_noise(t, 500, 3500) * np.exp(-t / 0.2), 0.55)
t = line(0.12)
save("tick", modes(t, 1500, (1, 1.7), (0.02, 0.01), (1, 0.5)), 0.45)
t = line(1.4)
save("explode", echo(thump(t, 190, 32, 0.32) * 1.4 + noise(len(t), 40, 2400) * np.exp(-t / 0.2) + 0.5 * noise(len(t), 1200, 8000) * np.exp(-t / 0.05), ((0.11, 0.25), (0.23, 0.14)), 0.25), 0.9)
t = line(0.8)
save("flag", notes(t, ((0, 587), (0.1, 880)), 0.22) + 0.3 * sweep_noise(t, 700, 2600) * np.exp(-t / 0.15), 0.55)
save("alarm", tone(t, 620 + 180 * (np.sin(2 * np.pi * 5 * t) > 0), 1.0) * env(t, 0.01, 0.55, 0.05), 0.45)
t = line(1.3)
save("erupt", (noise(len(t), 40, 900) * (0.7 + 0.3 * noise(len(t), 6, 30)) + 0.6 * thump(t, 90, 38, 0.5)) * env(t, 0.05, 0.5, 0.25) + 0.3 * noise(len(t), 1200, 6000) * env(t, 0.02, 0.35, 0.2), 0.75)
