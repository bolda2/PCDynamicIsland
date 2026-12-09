# -*- coding: utf-8 -*-
"""Reads a song the way an editor does, to cut a film on it: how loud it is second by second, what tempo each stretch has, and where the
hits are (the kicks, snares and claps that a cut can land on).   python songscan.py song.wav out.npz
The song is never copied into the repo: this only measures it."""
import sys, wave
import numpy as np

SR = 44100
w = wave.open(sys.argv[1])
n = w.getnframes()
x = np.frombuffer(w.readframes(n), "<i2").reshape(-1, 2).astype(np.float32) / 32768
m = x.mean(axis=1)
dur = len(m) / SR
print(f"duration {dur:.1f} s, peak {np.abs(x).max():.3f}")

# onset strength: how much each band got louder since the previous frame
N, HOP = 2048, 512
win = np.hanning(N).astype(np.float32)
frames = (len(m) - N) // HOP
idx = np.arange(N)[None, :] + HOP * np.arange(frames)[:, None]
spec = np.abs(np.fft.rfft(m[idx] * win, axis=1)).astype(np.float32)
f = np.fft.rfftfreq(N, 1 / SR)
bands = {"low": (30, 220), "mid": (220, 3500), "high": (3500, 12000)}
flux = {}
for k, (lo, hi) in bands.items():
    s = np.log1p(30 * spec[:, (f >= lo) & (f < hi)].mean(axis=1))
    d = np.diff(s, prepend=s[0])
    flux[k] = np.maximum(d, 0)
onset = 1.0 * flux["low"] + 0.9 * flux["mid"] + 0.35 * flux["high"]
fps = SR / HOP
onset = np.convolve(onset, np.ones(2) / 2, mode="same")
# loudness per 5 s
for s0 in range(0, int(dur), 10):
    seg = m[int(s0 * SR):int(min(dur, s0 + 10) * SR)]
    print(f"{s0:4d}-{s0 + 10:4d} s  rms {20 * np.log10(np.sqrt((seg ** 2).mean()) + 1e-9):6.1f} dBFS", end="")
    # tempo of this stretch: autocorrelation of the onset strength, lags for 60..200 bpm
    a, b = int(s0 * fps), int(min(dur, s0 + 10) * fps)
    o = onset[a:b] - onset[a:b].mean()
    if len(o) > 200:
        ac = np.correlate(o, o, "full")[len(o) - 1:]
        lags = np.arange(int(fps * 60 / 200), int(fps * 60 / 60))
        score = ac[lags] * (1 - np.abs(np.log2(60 * fps / lags / 140)) * 0.15)          # a gentle taste for 100-190
        top = lags[np.argsort(score)[::-1][:3]]
        print("   bpm candidates: " + ", ".join(f"{60 * fps / l:5.1f}" for l in top))
    else:
        print()
# the hits: peaks of the onset strength
thr = np.median(onset) + 1.6 * np.median(np.abs(onset - np.median(onset)))
peaks = [i for i in range(2, len(onset) - 2) if onset[i] > thr and onset[i] >= onset[i - 1] and onset[i] > onset[i + 1] and onset[i] >= onset[i - 2] and onset[i] >= onset[i + 2]]
hits = np.array(peaks) / fps
strength = onset[peaks]
print(len(hits), "hits")
np.savez(sys.argv[2], onset=onset, fps=fps, hits=hits, strength=strength, dur=dur)
