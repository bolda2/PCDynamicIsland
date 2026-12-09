# -*- coding: utf-8 -*-
"""Checks a soundtrack without listening to it: levels, clipping, how much of the sound sits on the C major scale, how loud each chapter is and
how bright, and whether every clip opens with an onset on its beat.   python audit4.py soundtrack.wav"""
import sys, wave
import numpy as np

sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
import plan4

w = wave.open(sys.argv[1])
sr, n = w.getframerate(), w.getnframes()
x = np.frombuffer(w.readframes(n), "<i2").reshape(-1, 2).astype(np.float32) / 32768
m = x.mean(axis=1)
print(f"{n / sr:.1f} s, peak {np.abs(x).max():.3f}, rms {np.sqrt((x ** 2).mean()):.3f} ({20 * np.log10(np.sqrt((x ** 2).mean()) + 1e-9):.1f} dBFS), clipped samples {(np.abs(x) > 0.999).sum()}")
# chroma: how much of the sound is on the notes of C major
names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"]
win = 1 << 15
chroma = np.zeros(12)
for s in range(0, len(m) - win, win):
    spec = np.abs(np.fft.rfft(m[s:s + win] * np.hanning(win)))
    f = np.fft.rfftfreq(win, 1 / sr)
    sel = (f > 60) & (f < 2000)
    pc = (np.round(12 * np.log2(f[sel] / 440.0)).astype(int) + 9) % 12
    np.add.at(chroma, pc, spec[sel] ** 2)
chroma /= chroma.sum()
scale = [0, 2, 4, 5, 7, 9, 11]
print("on the C major scale: %.0f%%" % (100 * chroma[scale].sum()), " ".join(f"{names[i]}:{chroma[i] * 100:.0f}" for i in range(12)))
# per chapter: loudness and brightness
t, clips = 0.0, []
for row in plan4.CLIPS:
    clips.append((row[0], t, row[5], row[6]))
    t += row[5]
print("chapter            rms(dBFS)  centroid(Hz)")
for ci, ch in enumerate(plan4.CHAPTERS):
    cs = [c for c in clips if c[3] == ci]
    if not cs:
        continue
    a, b = int(cs[0][1] * sr), int((cs[-1][1] + cs[-1][2]) * sr)
    seg = m[a:b]
    spec = np.abs(np.fft.rfft(seg[: (len(seg) // win) * win].reshape(-1, win) * np.hanning(win), axis=1)).mean(axis=0)
    f = np.fft.rfftfreq(win, 1 / sr)
    print(f"{ch[3]:10s} {ci:2d}   {20 * np.log10(np.sqrt((seg ** 2).mean()) + 1e-9):7.1f}    {(f * spec).sum() / spec.sum():7.0f}")
# onsets on the cuts: the energy of the 150 ms after a cut against the 150 ms before it
hop = int(0.01 * sr)
env = np.sqrt(np.convolve(m ** 2, np.ones(hop) / hop, mode="same"))
rise, weak = [], []
for name, t0, d, ch in clips[1:]:
    i = int(t0 * sr)
    before, after = env[i - int(0.15 * sr):i].mean(), env[i:i + int(0.15 * sr)].mean()
    rise.append(after / (before + 1e-6))
    if after < before * 1.05:
        weak.append(name)
print("clips whose opening is louder than what came before: %d of %d (median rise x%.2f)" % (len(rise) - len(weak), len(rise), np.median(rise)))
print("weak openings:", ", ".join(weak[:25]))
# second by second loudness: the biggest jumps
sec = np.array([np.sqrt((m[int(s * sr):int((s + 1) * sr)] ** 2).mean()) for s in range(int(len(m) / sr))])
jumps = np.abs(np.diff(20 * np.log10(sec + 1e-6)))
print("loudest second %.1f dB over the quietest (after the first 2 s)" % (20 * np.log10(sec[2:-2].max() / (sec[2:-2].min() + 1e-6))), "; biggest jump between seconds %.1f dB at %ds" % (jumps[2:-2].max(), 2 + int(jumps[2:-2].argmax())))
