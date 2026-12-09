# -*- coding: utf-8 -*-
"""The trap-style soundtrack of video 2: an original instrumental in the genre's own language (dark and wide, a sub 808 that slides, a snare
on the third beat, hi-hat rolls, bells in a delay, a choir that is only a vowel), on the same 120 bpm grid as the cuts. It does not copy
any song: the notes, the groove and every motif are made here, from numpy, and each clip opens with a motif of its own.

The film starts in a haze (a pad swelling into the first cut), drops on the first beat of the first feature, and every chapter changes the
drums and the lead; the "your day" chapter is the breakdown (no kick) and the lights are the biggest drop, with the three events of the
RGB clip landing on its three colours.

usage: python music5.py out.wav
"""
import hashlib, math, sys, wave
import numpy as np

sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
import plan4

SR = 44100
BEAT, STEP, BAR = plan4.BEAT, plan4.BEAT / 4, plan4.BEAT * 4
OUT = sys.argv[1]

clips, t = [], 0.0
for row in plan4.CLIPS:
    clips.append(dict(name=row[0], t0=t, d=row[5], ch=row[6]))
    t += row[5]
DUR = t
N = int((DUR + 5) * SR)
DL, DR, ML, MR, WL, WR = (np.zeros(N, np.float32) for _ in range(6))      # drums+808 | melody and pads | reverb send
KICKS = []
rng = np.random.default_rng(5)
by = {c["name"]: c for c in clips}


def midi(n):
    return 440.0 * 2 ** ((n - 69) / 12.0)


def put(buf, t0, sig, gain=1.0):
    i0 = int(round(t0 * SR))
    if i0 >= len(buf) or i0 + len(sig) <= 0:
        return
    a, b = max(0, -i0), min(len(sig), len(buf) - i0)
    buf[i0 + a:i0 + b] += sig[a:b] * gain


def pans(pan):
    return math.cos((pan + 1) * math.pi / 4), math.sin((pan + 1) * math.pi / 4)


def dr(t0, sig, gain=1.0, pan=0.0, send=0.0):
    gl, gr = pans(pan)
    put(DL, t0, sig, gl * gain); put(DR, t0, sig, gr * gain)
    if send:
        put(WL, t0, sig, gl * gain * send); put(WR, t0, sig, gr * gain * send)


def me(t0, sig, gain=1.0, pan=0.0, send=0.4):
    gl, gr = pans(pan)
    put(ML, t0, sig, gl * gain); put(MR, t0, sig, gr * gain)
    if send:
        put(WL, t0, sig, gl * gain * send); put(WR, t0, sig, gr * gain * send)


def echo(t0, sig, gain=1.0, pan=0.0, send=0.4, taps=((0.375, 0.5), (0.75, 0.3), (1.125, 0.16)), solid=False):
    out = dr if solid else me
    out(t0, sig, gain, pan, send)
    for j, (dt, g) in enumerate(taps):
        out(t0 + dt, sig, gain * g, -pan if j % 2 == 0 else pan, send)


def tv(dur):
    n = max(1, int(dur * SR))
    return np.arange(n) / SR, n


def noise(n):
    return rng.standard_normal(n).astype(np.float32)


# ---------------------------------------------------------------- drums and bass
def s808(f, dur, vel=0.9, f2=None, glide=0.12):
    t, n = tv(dur)
    ft = f + ((f2 - f) * np.clip(t / glide, 0, 1) if f2 else 0.0)
    ft = ft * (1 + 0.8 * np.exp(-t * 80))                                   # the punch at the start
    ph = 2 * np.pi * np.cumsum(ft) / SR
    y = 0.7 * np.sin(ph) + 0.5 * np.sin(2 * ph + 0.4) + 0.26 * np.sin(3 * ph + 0.8)
    env = (1 - np.exp(-t / 0.004)) * np.exp(-t / (0.5 * dur + 0.12)) * np.clip((dur - t) / 0.06, 0, 1)
    return (np.tanh(y * env * 2.2) * 0.8 * vel).astype(np.float32)           # driven, so a phone speaker hears the harmonics too


def kick(vel=0.9):
    t, n = tv(0.26)
    f = 42 + 120 * np.exp(-t * 48)
    ph = 2 * np.pi * np.cumsum(f) / SR
    click = np.diff(noise(n), prepend=0) * np.exp(-t * 600) * 0.35
    return (np.tanh((np.sin(ph) * np.exp(-t * 13) + click) * 1.8) * 0.75 * vel).astype(np.float32)


def clap(vel=0.7):
    t, n = tv(0.34)
    y = np.zeros(n, np.float32)
    for off, g in ((0.0, 1.0), (0.011, 0.8), (0.022, 0.9)):
        k = int(off * SR)
        seg = np.diff(noise(n - k), prepend=0)
        y[k:] += seg * np.exp(-np.arange(n - k) / SR * 55) * g
    y += np.diff(noise(n), prepend=0) * np.exp(-t * 16) * 0.35
    body = np.sin(2 * np.pi * 190 * t) * np.exp(-t * 40) * 0.25
    return ((y * 0.8 + body) * vel).astype(np.float32)


def hat(vel=0.3, open_=False):
    t, n = tv(0.22 if open_ else 0.06)
    x = np.diff(np.diff(noise(n), prepend=0), prepend=0)
    return (x * np.exp(-t * (16 if open_ else 85)) * vel * 0.55).astype(np.float32)


def rim(vel=0.3):
    t, n = tv(0.06)
    return ((np.sin(2 * np.pi * 1700 * t) + np.diff(noise(n), prepend=0) * 0.4) * np.exp(-t * 90) * vel * 0.5).astype(np.float32)


def crash(dur=1.6, vel=0.4):
    t, n = tv(dur)
    x = np.diff(np.diff(noise(n), prepend=0), prepend=0)
    return (x * np.exp(-t * 3.0) * vel * 0.3).astype(np.float32)


def riser(dur=1.5, vel=0.4):
    t, n = tv(dur)
    x = np.diff(noise(n), prepend=0)
    k = np.clip(t / dur, 0, 1)
    tone = np.sin(2 * np.pi * np.cumsum(180 + 1500 * k ** 2) / SR)
    return ((x * 0.5 + tone * 0.35) * (k ** 2) * vel * np.minimum(1, (dur - t) / 0.02)).astype(np.float32)


# ---------------------------------------------------------------- melody and atmosphere
def bell(f, dur, vel=0.5):
    t, n = tv(dur)
    y = np.zeros(n)
    for ratio, amp, dec in ((1.0, 1.0, 1.5), (2.76, 0.45, 2.6), (5.40, 0.2, 3.6), (8.93, 0.07, 5.0)):
        y += amp * np.sin(2 * np.pi * f * ratio * t) * np.exp(-t * dec)
    return (y * np.minimum(1, t / 0.002) * np.clip((dur - t) / 0.1, 0, 1) * vel * 0.5).astype(np.float32)


def pluck(f, dur, vel=0.6):
    t, n = tv(dur)
    y = np.zeros(n)
    for k, a in enumerate((1.0, 0.5, 0.3, 0.17, 0.09, 0.05), start=1):
        if f * k > 9000:
            break
        y += a * np.sin(2 * np.pi * f * k * (1 + 0.0004 * k * k) * t) * np.exp(-t * (3.0 + 2.2 * k))
    return (y * np.minimum(1, t / 0.002) * np.clip((dur - t) / 0.06, 0, 1) * vel * 0.5).astype(np.float32)


def lead(f, dur, vel=0.5):
    t, n = tv(dur)
    ph = 2 * np.pi * f * t + 0.05 * np.sin(2 * np.pi * 5.2 * t) * np.minimum(1, t / 0.2)
    y = (2 / np.pi) * np.arcsin(np.sin(ph)) + 0.25 * np.sin(2 * ph) + 0.1 * np.sin(3 * ph)
    return (np.tanh(y * 1.4) * np.minimum(1, t / 0.008) * np.exp(-t * 2.0) * np.clip((dur - t) / 0.1, 0, 1) * vel * 0.4).astype(np.float32)


def pad(freqs, dur, vel=0.5):
    t, n = tv(dur)
    y = np.zeros(n)
    for f in freqs:
        for det in (-0.004, 0.0, 0.004):
            for k in range(1, 7):
                y += np.sin(2 * np.pi * f * (1 + det) * k * t + k) / (k ** 1.6)
    sweep = 0.55 + 0.45 * np.sin(np.pi * np.clip(t / dur, 0, 1))
    env = np.minimum(1, t / 0.7) * np.minimum(1, np.maximum(0, (dur - t)) / 1.2)
    return (y * env * sweep * vel * 0.09 / max(1, len(freqs) ** 0.5)).astype(np.float32)


def vox(f0, dur, vowel="a", vel=0.5):
    """A choir that is only a vowel: harmonics shaped by two formants, a slow vibrato, a scoop up into the note."""
    t, n = tv(dur)
    F = {"a": ((800, 120), (1200, 150)), "o": ((450, 90), (800, 110)), "u": ((300, 70), (870, 100))}[vowel]
    bend = 1 - 0.06 * np.exp(-t * 14)
    ph = 2 * np.pi * np.cumsum(f0 * bend * (1 + 0.006 * np.sin(2 * np.pi * 5.5 * t))) / SR
    y = np.zeros(n)
    for k in range(1, 18):
        fk = f0 * k
        if fk > 5000:
            break
        amp = sum(math.exp(-((fk - fc) / bw) ** 2) for fc, bw in F) + 0.04
        y += amp * np.sin(k * ph) / math.sqrt(k)
    env = np.minimum(1, t / 0.06) * np.exp(-t * (1.2 if dur < 1 else 0.3)) * np.clip((dur - t) / min(0.25, dur / 2), 0, 1)
    return (y * env * vel * 0.16).astype(np.float32)


def whistle(vel=0.32):
    t, n = tv(0.45)
    env = np.minimum(1, t / 0.012) * np.exp(-np.maximum(0, t - 0.28) * 15)
    y = np.sin(2 * np.pi * 2850 * t + 4.2 * np.sin(2 * np.pi * 38 * t)) + 0.25 * np.sin(2 * np.pi * 5700 * t)
    return (y * env * vel).astype(np.float32)


def crowd(dur=1.4, vel=0.25):
    t, n = tv(dur)
    k = np.exp(-np.arange(-60, 61) ** 2 / (2 * 14.0 ** 2)); k /= k.sum()
    x = np.convolve(noise(n), k, mode="same") * 4
    return (x * np.minimum(1, t / 0.5) * np.minimum(1, (dur - t) / 0.5) * vel).astype(np.float32)


# ---------------------------------------------------------------- harmony: Am | F | G | Em (all notes of A minor, so nothing clashes)
CH = [(33, [57, 60, 64], [57, 60, 64, 67]), (29, [53, 57, 60], [53, 57, 60, 65]), (31, [55, 59, 62], [55, 59, 62, 67]), (28, [52, 55, 59], [52, 55, 59, 64])]
LEAD = [69, 72, 74, 76, 79, 81, 84]                       # A C D E G A C
KINDS = [c[3] for c in plan4.CHAPTERS]

# per chapter: kicks and claps on the 16 steps of a bar, hats (steps, "8" or "16", rolls?), the 808 hits, the pad, the arp
PAT = {
    "intro":   dict(),
    "piano":   dict(kick=(0, 10), clap=(8,), hat="8", roll=False, b808=(0, 10), pad=0.8, arp=None, melody="bell"),
    "marimba": dict(kick=(0, 3, 7, 10, 14), clap=(8,), hat="16", roll=True, b808=(0, 3, 7, 10, 14), pad=0.6, arp="pluck", melody="bell"),
    "pluck":   dict(kick=(0, 6, 10), clap=(8,), hat="16", roll=False, b808=(0, 6, 10), pad=0.7, arp="pluck", melody="bell"),
    "warm":    dict(kick=(), clap=(), hat="8", roll=False, b808=(0,), pad=1.0, arp=None, melody="vox"),
    "mystic":  dict(kick=(0,), clap=(8,), hat="8", roll=False, b808=(0, 11), pad=1.0, arp=None, melody="bell"),
    "arcade":  dict(kick=(0, 3, 6, 10, 13), clap=(8,), hat="16", roll=True, b808=(0, 3, 6, 10, 13), pad=0.5, arp="lead", melody="lead"),
    "glass":   dict(kick=(0, 3, 7, 10), clap=(8,), hat="16", roll=True, b808=(0, 3, 7, 10), pad=0.9, arp="lead", melody="bell"),
    "play":    dict(kick=(0, 6, 10, 14), clap=(8,), hat="16", roll=True, b808=(0, 6, 10), pad=0.5, arp="pluck", melody="bell"),
    "outro":   dict(),
}


def chapter_at(tm):
    for c in clips:
        if c["t0"] <= tm < c["t0"] + c["d"]:
            return c["ch"]
    return clips[-1]["ch"]


total_steps = int(DUR / STEP)
for s in range(total_steps):
    tm = s * STEP
    kind = KINDS[chapter_at(tm)]
    p = PAT.get(kind, {})
    if not p:
        continue
    st = s % 16
    bar_i = int(tm // BAR) % 4
    root, padn, arp = CH[bar_i]
    # the beat
    if st in p["kick"]:
        dr(tm, kick(0.85 if st == 0 else 0.7), 1.0, 0.0, 0.0); KICKS.append(tm)
    if st in p["b808"]:
        longer = 0.9 if st == 0 else 0.4
        nxt = CH[(int(tm // BAR) + (1 if st >= 12 else 0)) % 4][0]
        dr(tm, s808(midi(root), longer, 0.85 if st == 0 else 0.6, midi(nxt) if st >= 10 and rng.random() < 0.4 else None), 1.0, 0.0, 0.0)
    if st in p["clap"]:
        dr(tm, clap(0.75), 1.0, 0.0, 0.35)
    if p["hat"] == "16" or (p["hat"] == "8" and st % 2 == 0):
        v = 0.5 if st % 4 == 0 else 0.3 if st % 2 == 0 else 0.2
        v *= 0.85 + 0.3 * rng.random()
        dr(tm, hat(v), 1.0, 0.25 * math.sin(s), 0.05)
        if p["roll"] and st in (13, 15) and rng.random() < 0.7:                  # a quick roll into the next beat
            for j in (1, 2):
                dr(tm + j * STEP / 3, hat(0.18 + 0.08 * j), 1.0, 0.25 * math.sin(s + j), 0.05)
    if st == 14 and p["hat"] != "none":
        dr(tm, hat(0.3, True), 1.0, 0.3, 0.1)
    # the bed: a pad a bar, an arp
    if st == 0 and p["pad"]:
        me(tm, pad([midi(n) for n in padn], BAR + 0.6, p["pad"]), 1.0, 0.0, 0.55)
    if p["arp"] and st % 2 == 0:
        n_ = arp[(st // 2) % 4]
        inst = pluck if p["arp"] == "pluck" else lead
        me(tm, inst(midi(n_ + 12), 0.22, 0.34), 1.0, 0.55 * math.sin(s * 0.7), 0.3)
    # the melody: a bell (or a vowel) now and then, in a delay
    if st in (0, 6, 10) and rng.random() < 0.8:
        pick = int(rng.integers(0, 5))
        n_ = LEAD[pick]
        when = tm
        if p["melody"] == "bell":
            echo(when, bell(midi(n_), 1.0, 0.34), 1.0, float(rng.uniform(-0.5, 0.5)), 0.5)
        elif p["melody"] == "lead":
            echo(when, lead(midi(n_), 0.3, 0.4), 1.0, float(rng.uniform(-0.5, 0.5)), 0.4)
        else:
            me(when, vox(midi(n_ - 12), 1.4, ("a", "o", "u")[pick % 3], 0.5), 1.0, float(rng.uniform(-0.4, 0.4)), 0.7)

# the haze at the start and the end
first = by["track"]["t0"]
me(0.0, pad([midi(n) for n in (57, 60, 64, 67)], first + 0.5, 1.0), 1.0, 0.0, 0.7)
me(0.3, vox(midi(57), first - 0.3, "o", 0.6), 1.0, -0.2, 0.8)
me(1.0, vox(midi(64), first - 1.0, "u", 0.5), 1.0, 0.25, 0.8)
dr(first - 1.5, riser(1.5, 0.45), 1.0, 0.0, 0.3)
dr(first, crash(2.2, 0.55), 1.0, 0.0, 0.4)
dr(first, s808(midi(33), 1.4, 0.95), 1.0, 0.0, 0.0)
dr(first, kick(0.95), 1.0, 0.0, 0.0); KICKS.append(first)

# ---------------------------------------------------------------- every clip opens with a motif of its own
RHY = [(0, 3, 6), (0, 2, 5, 8), (0, 3, 4, 8), (0, 2, 6), (0, 4, 6, 10), (0, 3, 7), (0, 2, 4, 7), (0, 5, 8)]
for c in clips:
    h = int(hashlib.sha1(c["name"].encode()).hexdigest()[:8], 16)
    r2 = np.random.default_rng(h)
    kind = KINDS[c["ch"]]
    if kind in ("intro", "outro"):
        continue
    steps = [x for x in RHY[h % len(RHY)] if x * STEP < c["d"] - 0.25][:4]
    idx = int(r2.integers(2, 5))
    for j, st in enumerate(steps):
        if j:
            idx = int(np.clip(idx + r2.choice([-2, -1, 1, 2]), 0, len(LEAD) - 1))
        n_ = LEAD[idx]
        when = c["t0"] + st * STEP
        v = 0.85 if j == 0 else 0.55
        if kind in ("piano", "mystic", "glass", "marimba", "play"):
            echo(when, bell(midi(n_ + (12 if kind == "glass" else 0)), 0.9, v), 1.0, float(r2.uniform(-0.6, 0.6)), 0.5, solid=True)
        elif kind == "warm":
            dr(when, vox(midi(n_ - 12), 0.7, ("a", "o", "u")[idx % 3], 0.8), 1.0, float(r2.uniform(-0.5, 0.5)), 0.7)
        else:
            echo(when, lead(midi(n_), 0.3, v), 1.0, float(r2.uniform(-0.6, 0.6)), 0.4, solid=True)
    if h % 5 == 0 and c["d"] >= 2.0:                                           # now and then a vowel stab on the cut
        me(c["t0"], vox(midi(57 + int(r2.integers(0, 3)) * 3), 0.5, "a", 0.5), 1.0, float(r2.uniform(-0.3, 0.3)), 0.6)
    dr(c["t0"], rim(0.5), 1.0, float(r2.uniform(-0.4, 0.4)), 0.2)              # a mark on every cut
    dr(c["t0"], hat(0.7, True), 1.0, float(r2.uniform(-0.3, 0.3)), 0.15)
    if kind != "warm":
        dr(c["t0"], s808(midi(CH[int(c["t0"] // BAR) % 4][0] + 12), 0.3, 0.6), 1.0, 0.0, 0.0)

# ---------------------------------------------------------------- the moments that have something to say
def at(name, u):
    return by[name]["t0"] + u


# goal: a fill into the cut, then crowd, bells and a boom
g0 = by["goal"]["t0"]
dr(g0 - 1.0, riser(1.0, 0.4), 1.0, 0.0, 0.3)
for j in range(6):
    dr(g0 - 0.5 + j * 0.0833, clap(0.3 + 0.1 * j), 1.0, 0.0, 0.2)
dr(g0, s808(midi(33), 1.0, 0.95), 1.0, 0.0, 0.0); dr(g0, kick(0.9), 1.0, 0.0, 0.0); dr(g0, crash(1.8, 0.5), 1.0, 0.0, 0.4); KICKS.append(g0)
me(g0 + 0.3, crowd(1.8, 0.25), 1.0, 0.0, 0.4)
for j, n_ in enumerate((69, 72, 76, 81)):
    echo(g0 + 0.3 + j * 0.0625, bell(midi(n_), 1.6, 0.42), 1.0, -0.4 + 0.27 * j, 0.6)
dr(at("x-pen", 1.15), whistle(0.3), 1.0, 0.0, 0.3)
dr(at("x-fk", 1.0), whistle(0.3), 1.0, 0.0, 0.3)
dr(at("replay", 2.6), riser(0.6, 0.3), 1.0, 0.0, 0.3)
dr(at("replay", 3.2), s808(midi(33), 0.8, 0.8), 1.0, 0.0, 0.0)
for j in range(6):                                                              # the wheel's ticks
    dr(at("wheel", 0.5 + 0.17 * j), rim(0.4), 1.0, 0.0, 0.2)
for j in range(11):                                                             # the note box: keys
    dr(at("note", 0.3 + 0.085 * j), rim(0.22), 1.0, 0.1, 0.15)
echo(at("note", 1.3), bell(midi(88), 1.0, 0.4), 1.0, 0.0, 0.5)
echo(at("room", 1.1), bell(midi(84), 1.2, 0.45), 1.0, 0.2, 0.5)
echo(at("kbfix", 1.2), bell(midi(91), 1.0, 0.38), 1.0, 0.0, 0.5)
# the lights: the biggest drop, its three colours on the beat
r0 = by["rgb"]["t0"]
dr(r0 - 1.0, riser(1.0, 0.5), 1.0, 0.0, 0.3)
dr(r0, s808(midi(33), 1.2, 1.0), 1.0, 0.0, 0.0); dr(r0, kick(1.0), 1.0, 0.0, 0.0); dr(r0, crash(2.0, 0.6), 1.0, 0.0, 0.4); KICKS.append(r0)
for j, n_ in enumerate((69, 72, 76, 81, 84, 88)):
    echo(r0 + j * 0.11, bell(midi(n_), 1.4, 0.4), 1.0, -0.6 + 0.24 * j, 0.7)
for j in range(3):                                                              # yellow card: three claps
    dr(r0 + 1.5 + j * 0.25, clap(0.8), 1.0, -0.3 + 0.3 * j, 0.4)
dr(r0 + 1.5, s808(midi(31), 0.9, 0.9), 1.0, 0.0, 0.0); KICKS.append(r0 + 1.5)
for j in range(6):                                                              # penalty: low and high, swapping sides
    dr(r0 + 2.8 + j * 0.2, s808(midi(33 if j % 2 == 0 else 45), 0.22, 0.85), 1.0, -0.5 if j % 2 == 0 else 0.5, 0.0)
    dr(r0 + 2.8 + j * 0.2, kick(0.6), 1.0, 0.0, 0.0); KICKS.append(r0 + 2.8 + j * 0.2)
for nm, cnt in (("more1", 9), ("more2", 12)):                                   # the chips pop in
    dd = by[nm]["d"]
    for j in range(cnt):
        echo(at(nm, 0.1 + j * (dd - 1.0) / cnt + 0.05), bell(midi(LEAD[(j * 2) % 6]), 0.6, 0.36), 1.0, -0.5 + 0.11 * (j % 10), 0.4)
# a riser into every chapter change
for ci in range(1, len(plan4.CHAPTERS)):
    cs = [c for c in clips if c["ch"] == ci]
    if cs and ci not in (1,):
        dr(cs[0]["t0"] - 0.75, riser(0.75, 0.22), 1.0, 0.0, 0.2)
        dr(cs[0]["t0"], crash(1.0, 0.26), 1.0, 0.0, 0.3)
# the end: the 808 resolves on A, the bells ring out
e0 = by["end"]["t0"]
dr(e0, s808(midi(33), 3.0, 0.95), 1.0, 0.0, 0.0); dr(e0, kick(0.9), 1.0, 0.0, 0.0); dr(e0, crash(3.0, 0.5), 1.0, 0.0, 0.5); KICKS.append(e0)
me(e0, pad([midi(n) for n in (57, 60, 64, 69)], 4.5, 1.0), 1.0, 0.0, 0.7)
for j, n_ in enumerate((69, 72, 76, 81)):
    echo(e0 + 0.2 + j * 0.2, bell(midi(n_), 3.0, 0.45), 1.0, -0.4 + 0.27 * j, 0.7, taps=((0.5, 0.45), (1.0, 0.3), (1.5, 0.2)))


# ---------------------------------------------------------------- mix: the melody ducks under the kick, a reverb, loudness
def reverb(x, seconds=2.2, seed=3):
    r_ = np.random.default_rng(seed)
    n = int(seconds * SR)
    ir = r_.standard_normal(n).astype(np.float32) * np.exp(-np.arange(n) / SR * 2.6)
    ir = np.convolve(ir, np.ones(7) / 7, mode="same")
    ir[:int(0.02 * SR)] *= np.linspace(0, 1, int(0.02 * SR))
    ir /= np.sqrt((ir ** 2).sum()) + 1e-9
    blk = 1 << 17
    out = np.zeros(len(x) + n, np.float32)
    fn = 1 << int(math.ceil(math.log2(blk + n)))
    IR = np.fft.rfft(ir, fn)
    for s0 in range(0, len(x), blk):
        seg = x[s0:s0 + blk]
        y = np.fft.irfft(np.fft.rfft(seg, fn) * IR, fn)[:len(seg) + n - 1]
        out[s0:s0 + len(y)] += y.astype(np.float32)
    return out[:len(x)]


duck = np.ones(N, np.float32)
for tk in KICKS:
    i0 = int(tk * SR)
    m = min(int(0.25 * SR), N - i0)
    if m > 0:
        duck[i0:i0 + m] = np.minimum(duck[i0:i0 + m], 1 - 0.62 * np.exp(-np.arange(m) / SR / 0.08))
wl, wr = reverb(WL, seed=3) * duck, reverb(WR, seed=4) * duck
mix = np.stack([DL + ML * duck + wl * 0.6, DR + MR * duck + wr * 0.6], 1)
mix -= mix.mean(axis=0, keepdims=True)
nfft = 1 << int(math.ceil(math.log2(len(mix))))
fr = np.fft.rfftfreq(nfft, 1 / SR)
lp = 1.0 / np.sqrt(1.0 + (fr / 11000.0) ** 4)
hpf = 1.0 / np.sqrt(1.0 + (28.0 / np.maximum(fr, 1e-3)) ** 4)
for k in range(2):
    mix[:, k] = np.fft.irfft(np.fft.rfft(mix[:, k], nfft) * lp * hpf, nfft)[:len(mix)].astype(np.float32)
tot = int(DUR * SR)
hp70 = 1.0 / np.sqrt(1.0 + (70.0 / np.maximum(fr, 1e-3)) ** 4)
weighted = np.stack([np.fft.irfft(np.fft.rfft(mix[:, k], nfft) * hp70, nfft)[:len(mix)] for k in range(2)], 1)
rms = float(np.sqrt(np.mean(weighted[:tot] ** 2)))
mix *= 0.17 / max(rms, 1e-6)                                                      # loud, measured without the sub
mix = np.tanh(mix * 1.15) / 1.15
fi, fo = int(0.4 * SR), int(1.8 * SR)
mix[:fi] *= np.linspace(0, 1, fi)[:, None]
mix[tot - fo:tot] *= np.linspace(1, 0, fo)[:, None]
mix[tot:] = 0
pk = float(np.max(np.abs(mix)))
if pk > 0.93:
    mix *= 0.93 / pk
pcm = (np.clip(mix[:tot], -1, 1) * 32767).astype("<i2")
with wave.open(OUT, "wb") as w:
    w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR)
    w.writeframes(pcm.tobytes())
print("soundtrack", OUT, round(DUR, 1), "s, peak", round(float(np.max(np.abs(mix[:tot]))), 3), "rms", round(float(np.sqrt(np.mean(mix[:tot] ** 2))), 3))
