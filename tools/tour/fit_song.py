# -*- coding: utf-8 -*-
"""Fits a song to the film: finds where in the song to start and moves every cut of the film (a little: each clip may grow or shrink by a
tenth or so) onto a hit of the song, the biggest hits under the moments that matter (the goal, the lights, the end), then cuts the
song to the film's length with a fade in and out.

usage: python fit_song.py song.wav scan.npz out_durations.json out_audio.wav [start_min start_max]
(scan.npz comes from songscan.py. Nothing of the song is stored in the repo: only this code.)"""
import json, sys, wave
import numpy as np

sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
import plan4

SONG, SCAN, OUTJ, OUTW = sys.argv[1:5]
S_MIN, S_MAX = (float(sys.argv[5]), float(sys.argv[6])) if len(sys.argv) > 6 else (95.0, 108.0)
SR = 44100
z = np.load(SCAN)
hits, strength, dur_song = z["hits"], z["strength"], float(z["dur"])
st = np.clip(strength / np.percentile(strength, 90), 0, 1.6)
names = [c[0] for c in plan4.CLIPS]
D = np.array([c[5] for c in plan4.CLIPS], float)
WEIGHT = {"goal": 3.0, "rgb": 3.0, "end": 3.0, "replay": 2.0, "x-pen": 2.0, "x-fk": 2.0, "x-corner": 2.0, "prematch": 1.5, "more1": 1.5, "x-network": 1.5}
N = len(D)
LO, HI = 0.88, 1.22                                                    # a clip may be this much shorter / longer than planned


def fit(s0):
    """Dynamic programming over the cuts: pick one hit for each cut (cut k is the start of clip k; cut N the end of the film)."""
    cum = np.concatenate([[0.0], np.cumsum(D)])
    cands = []
    for k in range(N + 1):
        centre = s0 + cum[k] * 1.0
        # the further into the film, the more drift is allowed
        span = 0.5 + 0.05 * k
        sel = np.where(np.abs(hits - centre) <= span)[0]
        if len(sel) == 0:
            return None
        cands.append(sel)
    cost = [np.full(len(c), 1e9) for c in cands]
    back = [np.zeros(len(c), int) for c in cands]
    for i, h in enumerate(cands[0]):
        cost[0][i] = -0.4 * st[h] - abs(hits[h] - s0) * 0.5
    for k in range(1, N + 1):
        w = WEIGHT.get(names[k] if k < N else "end", 1.0) if k < N else 3.0
        for i, h in enumerate(cands[k]):
            best, bj = 1e9, 0
            for j, g in enumerate(cands[k - 1]):
                dt = hits[h] - hits[g]
                if not (LO * D[k - 1] <= dt <= HI * D[k - 1]):
                    continue
                c = cost[k - 1][j] + 6.0 * ((dt - D[k - 1]) / D[k - 1]) ** 2
                if c < best:
                    best, bj = c, j
            cost[k][i] = best - w * st[h]
            back[k][i] = bj
    i = int(np.argmin(cost[N]))
    if cost[N][i] > 1e8:
        return None
    total = cost[N][i]
    path = [i]
    for k in range(N, 0, -1):
        i = back[k][i]
        path.append(i)
    path = path[::-1]
    times = np.array([hits[cands[k][path[k]]] for k in range(N + 1)])
    return total, times


best = None
for s0 in np.arange(S_MIN, S_MAX, 0.05):
    r = fit(s0)
    if r and (best is None or r[0] < best[0]):
        best = (r[0], r[1], s0)
if best is None:
    sys.exit("no fit: widen the start range")
score, times, s0 = best
start = times[0]
durs = np.diff(times)
print(f"start at {start:.2f} s of the song, film {durs.sum():.2f} s (planned {D.sum():.1f}), ends at {times[-1]:.2f} s")
rel = durs / D
print("clip length against the plan: min %.2f, max %.2f, mean %.3f" % (rel.min(), rel.max(), rel.mean()))
big = sorted(((abs(r - 1), n, d) for n, r, d in zip(names, rel, durs)), reverse=True)[:6]
print("the biggest changes:", ", ".join(f"{n} {d:.2f}s" for _, n, d in big))
cs = [float(st[np.argmin(np.abs(hits - t))]) for t in times]
print("strength of the hit under each cut: mean %.2f, goal %.2f, rgb %.2f, end %.2f" % (np.mean(cs), cs[names.index("goal")], cs[names.index("rgb")], cs[-1]))
json.dump({"start": float(start), "durations": {n: round(float(d), 4) for n, d in zip(names, durs)}, "total": float(durs.sum())}, open(OUTJ, "w"), indent=1)

# the song, cut to the film: from the first cut to the last, with a fade in and a longer fade out, a little headroom
w = wave.open(SONG)
x = np.frombuffer(w.readframes(w.getnframes()), "<i2").reshape(-1, 2).astype(np.float32) / 32768
a, b = int(start * SR), int(times[-1] * SR)
seg = x[a:b].copy()
fi, fo = int(0.25 * SR), int(2.2 * SR)
seg[:fi] *= np.linspace(0, 1, fi)[:, None] ** 2
seg[-fo:] *= np.linspace(1, 0, fo)[:, None] ** 1.5
seg *= 0.86                                                              # the master is already at full scale: leave room for the encoder
with wave.open(OUTW, "wb") as o:
    o.setnchannels(2); o.setsampwidth(2); o.setframerate(SR)
    o.writeframes((np.clip(seg, -1, 1) * 32767).astype("<i2").tobytes())
print("audio", OUTW, round(len(seg) / SR, 2), "s")
