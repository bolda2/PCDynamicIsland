"""A calm soundtrack for the promo tour, made from nothing but numpy: 72 beats a minute (one bar = 3.33 s, the tour changes scene on the bar),
D major, soft pad, a piano-like arpeggio, a bell melody that comes in with the football, a low bass, a very quiet brush on the beat, and a
reverb that makes it all breathe. It follows the chapters of the tour (scenes.csv) so the music grows where the picture does.

usage: python calm.py out.wav seconds scenes.csv
"""
import sys, csv, math
import numpy as np

SR = 44100
BPM = 72
BEAT = 60.0 / BPM
BAR = BEAT * 4
OUT, DUR = sys.argv[1], float(sys.argv[2])
OFF = float(sys.argv[4]) if len(sys.argv) > 4 else 0.0
VIDEO_DUR = DUR
DUR = DUR + OFF
scenes = {}
if len(sys.argv) > 3:
    for row in csv.reader(open(sys.argv[3])):
        if len(row) >= 2:
            scenes[row[0]] = float(row[1])
N = int((DUR + 4) * SR)
rng = np.random.default_rng(7)
L = np.zeros(N, np.float32)
R = np.zeros(N, np.float32)
WL = np.zeros(N, np.float32)   # reverb send
WR = np.zeros(N, np.float32)


def midi(n):
    return 440.0 * 2 ** ((n - 69) / 12.0)


def put(buf, t0, sig, gain=1.0):
    i0 = int(t0 * SR)
    if i0 >= len(buf) or i0 + len(sig) <= 0:
        return
    a = max(0, -i0)
    b = min(len(sig), len(buf) - i0)
    buf[i0 + a:i0 + b] += sig[a:b] * gain


def stereo(t0, sig, gain=1.0, pan=0.0, send=0.35):
    gl = math.cos((pan + 1) * math.pi / 4) * gain
    gr = math.sin((pan + 1) * math.pi / 4) * gain
    put(L, t0, sig, gl); put(R, t0, sig, gr)
    put(WL, t0, sig, gl * send); put(WR, t0, sig, gr * send)


def pluck(freq, dur, vel=0.7):
    """A struck string: a few partials, the higher ones dying faster, a hint of hammer."""
    n = int(dur * SR)
    t = np.arange(n) / SR
    amps = [1.0, 0.52, 0.30, 0.18, 0.10, 0.06, 0.03]
    s = np.zeros(n, np.float64)
    for k, a in enumerate(amps, start=1):
        f = freq * k * (1 + 0.00035 * k * k)
        if f > 9000:
            break
        s += a * np.sin(2 * np.pi * f * t + 0.3 * k) * np.exp(-t * (1.1 + 1.5 * k) * (0.9 if freq > 400 else 0.55))
    atk = np.minimum(1, t / 0.004)
    s *= atk * vel
    s += (rng.standard_normal(n) * np.exp(-t * 90) * 0.008 * vel)
    return s.astype(np.float32)


def bell(freq, dur, vel=0.5):
    n = int(dur * SR)
    t = np.arange(n) / SR
    s = np.zeros(n, np.float64)
    for ratio, a, d in [(1, 1.0, 1.2), (2.0, 0.35, 1.8), (2.76, 0.22, 2.6), (4.07, 0.10, 3.5), (5.4, 0.05, 5.0)]:
        s += a * np.sin(2 * np.pi * freq * ratio * t) * np.exp(-t * d)
    s *= np.minimum(1, t / 0.003) * vel
    return s.astype(np.float32)


def pad_tone(freq, dur, vel=0.5):
    n = int(dur * SR)
    t = np.arange(n) / SR
    s = np.zeros(n, np.float64)
    for cents, ph in ((-5, 0.0), (0, 1.3), (5, 2.4)):
        f = freq * 2 ** (cents / 1200)
        s += np.sin(2 * np.pi * f * t + ph) + 0.28 * np.sin(2 * np.pi * 2 * f * t + ph) + 0.10 * np.sin(2 * np.pi * 3 * f * t + ph)
    trem = 1 + 0.08 * np.sin(2 * np.pi * 0.13 * t + freq)
    att, rel = 1.3, 1.8
    env = np.minimum(1, t / att) * np.minimum(1, (dur - t) / rel)
    return (s / 3 * trem * env * vel).astype(np.float32)


def bass_tone(freq, dur, vel=0.5):
    n = int(dur * SR)
    t = np.arange(n) / SR
    s = np.sin(2 * np.pi * freq * t) + 0.25 * np.sin(2 * np.pi * 2 * freq * t)
    env = np.minimum(1, t / 0.05) * np.exp(-t * 0.55) * np.minimum(1, (dur - t) / 0.4)
    return (s * env * vel).astype(np.float32)


def brush(dur=0.18, vel=0.5):
    n = int(dur * SR)
    t = np.arange(n) / SR
    x = rng.standard_normal(n)
    # a soft high-passed noise puff
    x = x - np.convolve(x, np.ones(24) / 24, mode="same")
    return (x * np.exp(-t * 26) * np.minimum(1, t / 0.008) * vel).astype(np.float32)


def kick(vel=0.5):
    n = int(0.5 * SR)
    t = np.arange(n) / SR
    f = 52 + 70 * np.exp(-t * 28)
    ph = 2 * np.pi * np.cumsum(f) / SR
    return (np.sin(ph) * np.exp(-t * 7.5) * np.minimum(1, t / 0.004) * vel).astype(np.float32)


# ---------------------------------------------------------------- harmony: 8 bars, then again
CH = [  # (bass midi, pad midis, arp midis (low to high))
    (38, [50, 54, 57, 61, 64], [62, 66, 69, 73, 76]),        # Dmaj9
    (35, [47, 54, 57, 61, 66], [59, 62, 66, 69, 73]),        # Bm9
    (43, [50, 55, 59, 62, 66], [55, 59, 62, 66, 71]),        # Gmaj7(9)
    (45, [52, 57, 61, 64, 69], [57, 61, 64, 69, 73]),        # A add9
    (38, [50, 54, 57, 61, 64], [62, 66, 69, 74, 76]),        # Dmaj9
    (42, [49, 54, 57, 61, 64], [57, 61, 64, 66, 69]),        # F#m11-ish
    (43, [50, 55, 59, 62, 66], [55, 59, 62, 66, 74]),        # Gmaj7(9)
    (45, [52, 57, 61, 64, 69], [57, 61, 64, 69, 73]),        # A
]
ARP = [0, 2, 3, 4, 3, 2, 1, 2]          # eighth notes through the chord
ARP2 = [0, 1, 2, 4, 3, 2, 3, 1]
MEL = [   # (bar in the 8 bar cycle, beat, midi, beats long)
    (0, 0, 81, 3), (0, 3, 79, 1), (1, 0, 78, 2), (1, 2, 76, 2), (2, 0, 74, 3), (2, 3, 76, 1), (3, 0, 78, 4),
    (4, 0, 81, 2), (4, 2, 83, 2), (5, 0, 81, 3), (5, 3, 78, 1), (6, 0, 79, 2), (6, 2, 78, 2), (7, 0, 76, 4),
]


def level_at(t):
    """How much of the band is playing: pad, arp, melody, bass, brush."""
    # chapters follow the tour's scenes; before the tour is known, a gentle default
    marks = [(scenes.get("rest", 0.0), (0.7, 0.0, 0.0, 0.0, 0.0)),
             (scenes.get("track", 5.0), (0.8, 0.55, 0.0, 0.5, 0.0)),
             (scenes.get("volume", 22.0), (0.85, 0.8, 0.25, 0.7, 0.0)),
             (scenes.get("prematch", 33.0), (0.8, 0.9, 0.7, 0.8, 0.5)),
             (scenes.get("goal", 50.0), (1.0, 1.0, 1.0, 0.9, 0.5)),
             (scenes.get("football-end", 128.0), (0.85, 0.85, 0.35, 0.7, 0.2)),
             (scenes.get("battery", 130.0), (0.8, 0.85, 0.5, 0.7, 0.3)),
             (scenes.get("message", 190.0), (0.8, 0.8, 0.3, 0.6, 0.2)),
             (scenes.get("link", 251.0), (0.9, 0.9, 0.8, 0.8, 0.3)),
             (scenes.get("compact", 291.0), (0.85, 0.85, 0.6, 0.7, 0.2)),
             (scenes.get("end", DUR - 7.0) - 3.0, (0.9, 0.55, 0.45, 0.4, 0.0))]
    marks.sort(key=lambda m: m[0])
    cur = marks[0][1]
    for at, lv in marks:
        if t >= at:
            cur = lv
    return cur


def smooth_level(t):
    # a few seconds of crossfade between the chapter levels, so nothing steps
    a = np.array(level_at(t - 1.6)); b = np.array(level_at(t + 1.6))
    return tuple((a + b) / 2)


nbars = int(math.ceil(DUR / BAR)) + 1
for bar in range(nbars):
    t_bar = bar * BAR
    cyc = bar % 8
    bass_m, pad_m, arp_m = CH[cyc]
    pad_lv, arp_lv, mel_lv, bass_lv, brush_lv = smooth_level(t_bar + BAR / 2)
    final = t_bar >= DUR - 2 * BAR
    # pad: the chord, held the whole bar and a little over
    if pad_lv > 0.01:
        for k, m in enumerate(pad_m):
            sig = pad_tone(midi(m), BAR + 1.8, 0.075 * pad_lv)
            stereo(t_bar - 0.25, sig, 1.0, pan=(k - 2) * 0.28, send=0.5)
    # bass: root on the bar, again on the third beat, softly
    if bass_lv > 0.01:
        stereo(t_bar, bass_tone(midi(bass_m), BEAT * 2.4, 0.30 * bass_lv), 1.0, 0.0, 0.1)
        if cyc % 2 == 1:
            stereo(t_bar + BEAT * 2, bass_tone(midi(bass_m + 7), BEAT * 1.6, 0.18 * bass_lv), 1.0, 0.0, 0.1)
    # arpeggio: eighth notes, the second half a little softer, never exactly on the grid
    if arp_lv > 0.01 and not final:
        pat = ARP if (bar // 2) % 2 == 0 else ARP2
        for i in range(8):
            if arp_lv < 0.7 and i % 2 == 1 and bar % 2 == 0:
                continue                                                   # sparser while the chapter is still gentle
            m = arp_m[pat[i] % len(arp_m)]
            vel = (0.62 if i % 4 == 0 else 0.42) * arp_lv * (0.85 + 0.3 * rng.random())
            jitter = (rng.random() - 0.5) * 0.012
            stereo(t_bar + i * BEAT / 2 + jitter, pluck(midi(m), 2.6, vel * 0.55), 1.0, pan=-0.25 + 0.5 * (i / 7), send=0.45)
    if final and bar == int(DUR / BAR) - 1:
        for k, m in enumerate([62, 66, 69, 74]):
            stereo(t_bar + k * 0.2, pluck(midi(m), 5.5, 0.16), 1.0, pan=-0.3 + 0.2 * k, send=0.6)
    # melody: bells, from the cycle table
    if mel_lv > 0.05 and not final:
        for (b, beat, m, ln) in MEL:
            if b == cyc:
                stereo(t_bar + beat * BEAT + (rng.random() - 0.5) * 0.01, bell(midi(m), 3.6, 0.28 * mel_lv), 1.0, pan=0.22, send=0.65)
    # a brush on every beat and the off-beats, very quiet
    if brush_lv > 0.05 and not final:
        for i in range(8):
            stereo(t_bar + i * BEAT / 2, brush(0.16, (0.05 if i % 2 == 0 else 0.028) * brush_lv), 1.0, pan=0.3 * (1 if i % 4 < 2 else -1), send=0.2)
        if brush_lv >= 0.45:
            stereo(t_bar, kick(0.10 * brush_lv), 1.0, 0.0, 0.05)

# the goal: a bell that rings in the reverb when the replay starts
if "replay" in scenes:
    t = scenes["replay"] + 6.95
    for k, m in enumerate([86, 90, 93]):
        stereo(t + k * 0.24, bell(midi(m), 4.5, 0.30), 1.0, pan=-0.3 + 0.3 * k, send=0.8)

# ---------------------------------------------------------------- reverb: a made-up hall, 2.6 s, a little dark
def impulse(sec=2.8, seed=1):
    r = np.random.default_rng(seed)
    n = int(sec * SR)
    t = np.arange(n) / SR
    x = r.standard_normal(n) * np.exp(-t * 2.3)
    # roll the highs off as it decays
    for fc, decay in ((9000, 0.0), (5000, 1.0), (2800, 2.2)):
        pass
    k = np.exp(-np.arange(64) / 14.0); k /= k.sum()
    x = np.convolve(x, k, mode="same") * 0.6 + x * 0.4 * np.exp(-t * 3.0)
    x[: int(0.012 * SR)] *= np.linspace(0, 1, int(0.012 * SR))
    return (x / np.sqrt(np.sum(x * x))).astype(np.float32)


def fftconv(x, h):
    n = 1
    while n < len(x) + len(h):
        n *= 2
    X = np.fft.rfft(x, n); H = np.fft.rfft(h, n)
    return np.fft.irfft(X * H, n)[: len(x)].astype(np.float32)


RL = fftconv(WL, impulse(2.8, 1)) + 0.4 * fftconv(WR, impulse(2.4, 2))
RR = fftconv(WR, impulse(2.8, 3)) + 0.4 * fftconv(WL, impulse(2.4, 4))
outL = L + RL * 1.1
outR = R + RR * 1.1

# ---------------------------------------------------------------- master
skip = int(OFF * SR)
outL = L + RL * 1.1
outR = R + RR * 1.1
outL = outL[skip:]; outR = outR[skip:]
N = len(outL)
t = np.arange(N) / SR
fade_in = np.minimum(1, t / 2.5)
fade_out = np.minimum(1, np.maximum(0, (VIDEO_DUR + 3.0 - t)) / 4.5)
outL *= fade_in * fade_out
outR *= fade_in * fade_out

def soften(x, fc=5600.0):
    X = np.fft.rfft(x); f = np.fft.rfftfreq(len(x), 1 / SR)
    return np.fft.irfft(X / (1 + (f / fc) ** 3), len(x)).astype(np.float32)


outL = soften(outL); outR = soften(outR)
peak = max(np.abs(outL).max(), np.abs(outR).max(), 1e-6)
g = 0.78 / peak
outL = np.tanh(outL * g * 1.15) / 1.0
outR = np.tanh(outR * g * 1.15) / 1.0
stereo_pcm = (np.stack([outL, outR], axis=1) * 32000).astype(np.int16)
import wave
with wave.open(OUT, "wb") as w:
    w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR)
    w.writeframes(stereo_pcm[: int((VIDEO_DUR + 2.5) * SR)].tobytes())
rms = float(np.sqrt(np.mean(stereo_pcm.astype(np.float64) ** 2)) / 32768)
print("wrote", OUT, f"{VIDEO_DUR + 2.5:.1f} s, rms {20 * math.log10(max(rms, 1e-9)):.1f} dBFS, peak {np.abs(stereo_pcm).max() / 32768:.2f}")
