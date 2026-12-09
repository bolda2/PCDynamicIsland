# -*- coding: utf-8 -*-
"""The soundtrack of video 2, made from nothing but numpy, on the same 120 bpm grid as the cuts (plan4.py): every clip starts on a beat.

Underneath, one harmony all the way (C major: C - G - Am - F, a chord a bar) so the cuts between chapters never clash; each chapter has its own
instruments and rhythm (a piano for the music, marimba for the football, plucks for the PC, a warm pad for your day, bells for the smart
and safe, a soft arcade lead for the games, glass for the lights ...). On top, every clip opens with a short motif of its own (its notes and
rhythm come from the clip's name, in the chapter's lead instrument), and a few moments carry a sound made for what is on the screen:
the whistle before a penalty, the ticks of the wheel, the keys of the note box, the lights of the keyboard in time with its colours.

usage: python music4.py out.wav
"""
import hashlib, math, sys, wave
import numpy as np

sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
import plan4

SR = 44100
BEAT, BAR = plan4.BEAT, plan4.BEAT * 4
OUT = sys.argv[1]

# ---------------------------------------------------------------- the timeline (the same sums as compose4.py)
clips, t = [], 0.0
for row in plan4.CLIPS:
    clips.append(dict(name=row[0], t0=t, d=row[5], ch=row[6], expl=row[9][2:] if row[9].startswith("x:") else ""))
    t += row[5]
DUR = t
N = int((DUR + 4) * SR)
L, R, WL, WR = (np.zeros(N, np.float32) for _ in range(4))


def midi(n):
    return 440.0 * 2 ** ((n - 69) / 12.0)


def put(buf, t0, sig, gain=1.0):
    i0 = int(round(t0 * SR))
    if i0 >= len(buf) or i0 + len(sig) <= 0:
        return
    a, b = max(0, -i0), min(len(sig), len(buf) - i0)
    buf[i0 + a:i0 + b] += sig[a:b] * gain


def stereo(t0, sig, gain=1.0, pan=0.0, send=0.3):
    gl, gr = math.cos((pan + 1) * math.pi / 4) * gain, math.sin((pan + 1) * math.pi / 4) * gain
    put(L, t0, sig, gl); put(R, t0, sig, gr)
    put(WL, t0, sig, gl * send); put(WR, t0, sig, gr * send)


def tvec(dur):
    n = max(1, int(dur * SR))
    return np.arange(n) / SR, n


def rel(t, dur, r=0.06):
    return np.clip((dur - t) / r, 0, 1)


# ---------------------------------------------------------------- instruments
def epiano(f, dur, vel=0.6):
    t, n = tvec(dur)
    idx = (2.0 * np.exp(-t * 6.0) * vel + 0.35)
    y = np.sin(2 * np.pi * f * t + idx * np.sin(2 * np.pi * f * t))
    y += 0.22 * np.sin(2 * np.pi * f * 2 * t + 0.8 * idx * np.sin(2 * np.pi * f * 4 * t)) * np.exp(-t * 9)
    return (y * np.exp(-t * 1.7) * np.minimum(1, t / 0.004) * rel(t, dur) * vel * 0.55).astype(np.float32)


def marimba(f, dur, vel=0.7):
    t, n = tvec(min(dur, 0.7))
    y = np.sin(2 * np.pi * f * t) + 0.5 * np.sin(2 * np.pi * f * 3.99 * t) * np.exp(-t * 30) + 0.1 * np.sin(2 * np.pi * f * 9.8 * t) * np.exp(-t * 70)
    return (y * np.exp(-t * 7.5) * np.minimum(1, t / 0.002) * vel * 0.55).astype(np.float32)


def bell(f, dur, vel=0.5):
    t, n = tvec(dur)
    y = np.zeros(n)
    for ratio, amp, dec in ((1.0, 1.0, 1.6), (2.76, 0.45, 2.6), (5.40, 0.2, 3.6), (8.93, 0.07, 5.0)):
        y += amp * np.sin(2 * np.pi * f * ratio * t) * np.exp(-t * dec)
    return (y * np.minimum(1, t / 0.002) * rel(t, dur, 0.1) * vel * 0.5).astype(np.float32)


def pluck(f, dur, vel=0.6):
    t, n = tvec(dur)
    y = np.zeros(n)
    for k, a in enumerate((1.0, 0.5, 0.3, 0.17, 0.09, 0.05), start=1):
        if f * k > 9000:
            break
        y += a * np.sin(2 * np.pi * f * k * (1 + 0.0004 * k * k) * t) * np.exp(-t * (3.0 + 2.2 * k))
    return (y * np.minimum(1, t / 0.002) * rel(t, dur) * vel * 0.5).astype(np.float32)


def lead(f, dur, vel=0.5):                           # a soft triangle with a breath of vibrato
    t, n = tvec(dur)
    ph = 2 * np.pi * f * t + 0.012 * np.sin(2 * np.pi * 5.2 * t) * np.minimum(1, t / 0.2) * 6
    y = (2 / np.pi) * np.arcsin(np.sin(ph)) + 0.18 * np.sin(2 * ph)
    return (y * np.minimum(1, t / 0.01) * np.exp(-t * 2.4) * rel(t, dur, 0.1) * vel * 0.5).astype(np.float32)


def bass(f, dur, vel=0.7):
    t, n = tvec(dur)
    y = np.sin(2 * np.pi * f * t) + 0.28 * np.sin(2 * np.pi * f * 2 * t) * np.exp(-t * 4)
    return (y * np.minimum(1, t / 0.012) * np.exp(-t * 1.6) * rel(t, dur, 0.08) * vel * 0.6).astype(np.float32)


def pad(freqs, dur, vel=0.5, bright=1.0):
    t, n = tvec(dur)
    y = np.zeros(n)
    for f in freqs:
        for det in (-0.0035, 0.0, 0.0035):
            for k in range(1, 6):
                y += np.sin(2 * np.pi * f * (1 + det) * k * t + k) / (k ** (1.7 / bright))
    env = np.minimum(1, t / 0.45) * np.minimum(1, np.maximum(0, (dur - t)) / 0.9)
    return (y * env * vel * 0.12 / max(1, len(freqs) ** 0.5)).astype(np.float32)


_rng = np.random.default_rng(11)


def noise(n):
    return _rng.standard_normal(n).astype(np.float32)


def hat(vel=0.25):
    t, n = tvec(0.07)
    x = noise(n)
    x = np.diff(x, prepend=0)
    return (x * np.exp(-t * 70) * vel * 0.32).astype(np.float32)


def shaker(vel=0.2):
    t, n = tvec(0.12)
    x = np.diff(noise(n), prepend=0)
    return (x * np.minimum(1, t / 0.02) * np.exp(-t * 28) * vel * 0.5).astype(np.float32)


def kick(vel=0.5):
    t, n = tvec(0.28)
    f = 48 + 90 * np.exp(-t * 28)
    ph = 2 * np.pi * np.cumsum(f) / SR
    return (np.sin(ph) * np.exp(-t * 11) * vel).astype(np.float32)


def tick(vel=0.3, pitch=2200):
    t, n = tvec(0.03)
    return ((np.sin(2 * np.pi * pitch * t) * 0.5 + np.diff(noise(n), prepend=0) * 0.4) * np.exp(-t * 130) * vel).astype(np.float32)


def whoosh(dur=0.5, vel=0.3, up=True):
    t, n = tvec(dur)
    x = np.diff(noise(n), prepend=0)
    sweep = (t / dur) if up else (1 - t / dur)
    return (x * (np.sin(np.pi * np.clip(t / dur, 0, 1)) ** 2) * (0.3 + sweep) * vel).astype(np.float32)


def crowd(dur=1.4, vel=0.25):
    t, n = tvec(dur)
    x = noise(n)
    k = np.exp(-np.arange(-60, 61) ** 2 / (2 * 14.0 ** 2)); k /= k.sum()
    x = np.convolve(x, k, mode="same") * 4
    return (x * np.minimum(1, t / 0.5) * np.minimum(1, (dur - t) / 0.5) * vel).astype(np.float32)


def whistle(vel=0.32):
    t, n = tvec(0.45)
    env = np.minimum(1, t / 0.012) * np.exp(-np.maximum(0, t - 0.28) * 15)
    y = np.sin(2 * np.pi * 2850 * t + 4.2 * np.sin(2 * np.pi * 38 * t)) + 0.25 * np.sin(2 * np.pi * 5700 * t)
    return (y * env * vel).astype(np.float32)


# ---------------------------------------------------------------- harmony
CHORDS = [  # (bass midi, pad midi notes, chord tones for arps (midi, mid register))
    (36, [60, 64, 67], [48, 52, 55, 60, 64, 67]),      # C
    (43, [59, 62, 67], [43, 47, 50, 55, 59, 62]),      # G
    (45, [60, 64, 69], [45, 48, 52, 57, 60, 64]),      # Am
    (41, [60, 65, 69], [41, 45, 48, 53, 57, 60]),      # F
]
PENTA = [72, 74, 76, 79, 81, 84, 86, 88]               # C D E G A C D E in the lead's register


def chord_at(t):
    return CHORDS[int(t // BAR) % 4]


def clip_at(t):
    for c in clips:
        if c["t0"] <= t < c["t0"] + c["d"]:
            return c
    return clips[-1]


# ---------------------------------------------------------------- chapters: what plays under them
def layer(kind, t0, t1, ch_idx):
    """The bed of a chapter between t0 and t1 (always whole beats): chords, arps, bass and soft percussion."""
    b0 = int(round(t0 / BEAT)); b1 = int(round(t1 / BEAT))
    for b in range(b0, b1):
        tb = b * BEAT
        bar_i = int(tb // BAR) % 4
        bassn, padn, arp = CHORDS[bar_i]
        beat_in = b % 4
        if beat_in == 0 and kind not in ("outro",):
            dur_pad = BAR + 0.3
            vol = {"intro": 0.9, "piano": 0.5, "marimba": 0.45, "pluck": 0.4, "warm": 0.9, "mystic": 0.75, "arcade": 0.4, "glass": 0.85, "play": 0.4}.get(kind, 0.5)
            stereo(tb, pad([midi(n) for n in padn], dur_pad, vol, 1.0 if kind != "glass" else 1.4), 1.0, 0.0, 0.5)
        if kind == "intro":
            if beat_in == 0:
                stereo(tb + 0.0, bell(midi(79), 2.0, 0.35), 1.0, 0.3, 0.6)
            if beat_in == 2:
                stereo(tb, bell(midi(84), 1.6, 0.22), 1.0, -0.3, 0.6)
        elif kind == "piano":
            for j, idx in enumerate((0, 2, 3, 2)):                                  # 8th-note arp of the chord
                stereo(tb + j * 0.125, epiano(midi(arp[idx + 1]), 0.7, 0.34), 0.8, -0.2 + 0.1 * j, 0.35)
            if beat_in in (0, 2):
                stereo(tb, bass(midi(bassn + (0 if beat_in == 0 else 7)), 0.9, 0.55), 1.0, 0, 0.1)
            stereo(tb + 0.25, shaker(0.12), 1.0, 0.4, 0.2)
        elif kind == "marimba":
            for j in range(2):
                n_ = arp[(beat_in * 2 + j) % 6]
                stereo(tb + j * 0.25, marimba(midi(n_ + 12), 0.4, 0.55), 0.9, 0.5 * math.sin(b + j), 0.3)
            if beat_in in (0, 2):
                stereo(tb, bass(midi(bassn), 0.8, 0.55), 1.0, 0, 0.1)
                stereo(tb, kick(0.28), 1.0, 0, 0.05)
            stereo(tb + 0.25, hat(0.16), 1.0, 0.3, 0.2)
            stereo(tb + 0.75 - 0.25, hat(0.12), 1.0, -0.3, 0.2)
        elif kind == "pluck":
            for j in range(4):
                n_ = arp[(j * 2 + beat_in) % 6]
                stereo(tb + j * 0.125, pluck(midi(n_ + 12), 0.35, 0.4), 0.7, -0.4 + 0.27 * j, 0.35)
            stereo(tb, bass(midi(bassn), 0.4, 0.45), 1.0, 0, 0.05)
            stereo(tb + 0.25, bass(midi(bassn + 12), 0.25, 0.28), 1.0, 0, 0.05)
            stereo(tb + 0.25, hat(0.14), 1.0, 0.4, 0.2)
        elif kind == "warm":
            if beat_in == 0:
                for j, n_ in enumerate(padn):
                    stereo(tb + j * 0.12, epiano(midi(n_ + 12), 1.6, 0.35), 0.8, -0.3 + 0.3 * j, 0.5)
            if beat_in in (1, 3):
                stereo(tb, marimba(midi(arp[3 + beat_in // 2]), 0.4, 0.4), 0.8, 0.3, 0.4)
            if beat_in == 0:
                stereo(tb, bass(midi(bassn), 1.6, 0.5), 1.0, 0, 0.1)
        elif kind == "mystic":
            stereo(tb, bell(midi(arp[(beat_in + 3) % 6] + 12), 1.2, 0.3), 0.9, math.sin(b) * 0.6, 0.55)
            stereo(tb, bass(midi(bassn), 0.45, 0.4), 1.0, 0, 0.1)
            if beat_in == 2:
                stereo(tb + 0.25, tick(0.18, 1500), 1.0, 0.5, 0.3)
        elif kind == "arcade":
            for j in range(4):
                n_ = arp[(j + 2 * beat_in) % 6]
                stereo(tb + j * 0.125, lead(midi(n_ + 12), 0.2, 0.3), 0.8, 0.5 * math.sin(j + b), 0.3)
            stereo(tb, bass(midi(bassn), 0.35, 0.5), 1.0, 0, 0.05)
            stereo(tb + 0.25, bass(midi(bassn), 0.2, 0.35), 1.0, 0, 0.05)
            stereo(tb, kick(0.3), 1.0, 0, 0.05)
            stereo(tb + 0.25, hat(0.15), 1.0, 0.3, 0.2)
        elif kind == "glass":
            for j in range(4):
                n_ = arp[(j + beat_in) % 6]
                stereo(tb + j * 0.125, bell(midi(n_ + 12), 1.0, 0.16 + 0.02 * j), 0.8, -0.6 + 0.4 * j, 0.7)
            if beat_in == 0:
                stereo(tb, whoosh(1.2, 0.12, True), 1.0, 0, 0.5)
        elif kind == "play":
            for j in range(2):
                stereo(tb + j * 0.25, marimba(midi(arp[(j * 3 + beat_in) % 6] + 12), 0.3, 0.5), 0.9, 0.5 * (-1) ** (b + j), 0.3)
            stereo(tb, pluck(midi(bassn), 0.4, 0.5), 1.0, 0, 0.05)
            stereo(tb + 0.25, shaker(0.16), 1.0, -0.3, 0.2)
        elif kind == "outro":
            if beat_in == 0:
                stereo(tb, pad([midi(n) for n in padn], BAR + 0.8, 0.9, 1.1), 1.0, 0, 0.6)
                stereo(tb, bass(midi(bassn), 1.8, 0.4), 1.0, 0, 0.1)
            if beat_in in (0, 2):
                stereo(tb, bell(midi(PENTA[(b // 2) % 5]), 2.0, 0.34), 1.0, 0.3 * (-1) ** b, 0.7)


for ci in range(len(plan4.CHAPTERS)):
    cs = [c for c in clips if c["ch"] == ci]
    if cs:
        layer(plan4.CHAPTERS[ci][3], cs[0]["t0"], cs[-1]["t0"] + cs[-1]["d"], ci)

# ---------------------------------------------------------------- every clip opens with a motif of its own
LEADS = {"intro": bell, "piano": epiano, "marimba": marimba, "pluck": pluck, "warm": epiano, "mystic": bell, "arcade": lead, "glass": bell, "play": marimba, "outro": bell}
RHYTHMS = [(0, 1, 2), (0, 0.5, 1, 1.5), (0, 1, 1.5, 2), (0, 0.5, 1.5), (0, 1, 2, 2.5), (0, 0.5, 1, 2), (0, 1.5, 2), (0, 0.5, 1.0, 1.5, 2.0)]
for c in clips:
    h = int(hashlib.sha1(c["name"].encode()).hexdigest()[:8], 16)
    rng = np.random.default_rng(h)
    kind = plan4.CHAPTERS[c["ch"]][3]
    inst = LEADS[kind]
    rhythm = [x for x in RHYTHMS[h % len(RHYTHMS)] if x * BEAT * 2 < c["d"] - 0.2][:5]
    idx = int(rng.integers(0, 4))
    for j, off in enumerate(rhythm):
        if j:
            idx = int(np.clip(idx + rng.choice([-2, -1, 1, 1, 2]), 0, len(PENTA) - 1))
        n_ = PENTA[idx] - (12 if kind in ("piano", "warm") else 0)
        when = c["t0"] + off * BEAT
        vel = 0.62 if j == 0 else 0.46
        sig = inst(midi(n_), 1.1 if inst in (bell, epiano) else 0.5, vel)
        stereo(when, sig, 1.0, float(rng.uniform(-0.5, 0.5)), 0.45)

# ---------------------------------------------------------------- sounds made for what is on the screen
by = {c["name"]: c for c in clips}


def at(name, u):
    return by[name]["t0"] + u


stereo(at("goal", 0.3), crowd(1.8, 0.28), 1.0, 0, 0.4)
for j, n_ in enumerate((72, 76, 79, 84)):
    stereo(at("goal", 0.3 + j * 0.06), bell(midi(n_), 1.6, 0.42), 1.0, -0.4 + 0.27 * j, 0.6)
stereo(at("x-pen", 1.15), whistle(0.34), 1.0, 0, 0.3)
stereo(at("x-fk", 1.0), whistle(0.34), 1.0, 0, 0.3)
stereo(at("replay", 2.6), whoosh(0.6, 0.2, True), 1.0, 0, 0.3)
stereo(at("replay", 3.1), marimba(midi(84), 0.6, 0.6), 1.0, 0, 0.4)
stereo(at("var", 0.3), whoosh(0.5, 0.2, False), 1.0, 0, 0.3)
for j in range(6):                                                              # the wheel ticks as the light goes round
    stereo(at("wheel", 0.5 + 0.17 * j), tick(0.3, 1800 + 120 * j), 1.0, 0.0, 0.2)
stereo(at("wheel", 1.5), marimba(midi(88), 0.5, 0.6), 1.0, 0, 0.4)
stereo(at("room", 1.1), bell(midi(84), 1.2, 0.45), 1.0, 0.2, 0.5)
for j in range(11):                                                             # the note box: keys, then a ding
    stereo(at("note", 0.3 + 0.085 * j), tick(0.22, 1600 + 90 * (j % 3)), 1.0, 0.1, 0.15)
stereo(at("note", 1.3), bell(midi(88), 1.0, 0.4), 1.0, 0, 0.5)
for j in range(3):
    stereo(at("kbfix", 0.7), tick(0.3, 1400 + 200 * j), 1.0, 0, 0.15)
stereo(at("kbfix", 0.85), whoosh(0.4, 0.2, True), 1.0, 0, 0.3)
stereo(at("kbfix", 1.2), bell(midi(91), 1.0, 0.38), 1.0, 0, 0.5)
stereo(at("memory", 1.0), whoosh(0.4, 0.14, True), 1.0, 0, 0.3)
stereo(at("ask", 1.0), bell(midi(84), 1.0, 0.36), 1.0, 0, 0.5)
stereo(at("doctor", 1.0), marimba(midi(88), 0.6, 0.55), 1.0, 0, 0.4)
stereo(at("games", 1.2), marimba(midi(91), 0.6, 0.6), 1.0, 0, 0.4)
stereo(at("positions", 0.0), whoosh(0.3, 0.1, True), 1.0, 0, 0.2)
# the lights: a rising glass arpeggio for the goal, three quick hits for the card, alternating pulses for the penalty
base = by["rgb"]["t0"]
for j, n_ in enumerate((72, 76, 79, 84, 88, 91)):
    stereo(base + j * 0.11, bell(midi(n_), 1.4, 0.4), 1.0, -0.6 + 0.24 * j, 0.7)
stereo(base + 0.2, crowd(1.2, 0.18), 1.0, 0, 0.4)
for j in range(3):
    stereo(base + 1.5 + j * 0.25, marimba(midi(81 + 2 * j), 0.5, 0.65), 1.0, -0.3 + 0.3 * j, 0.4)
stereo(base + 1.5, whoosh(0.7, 0.16, True), 1.0, 0, 0.3)
for j in range(6):
    stereo(base + 2.8 + j * 0.2, pluck(midi(48 if j % 2 == 0 else 60), 0.3, 0.55), 1.0, -0.5 if j % 2 == 0 else 0.5, 0.2)
    stereo(base + 2.8 + j * 0.2, kick(0.22), 1.0, 0, 0.05)
for nm, cnt in (("more1", 9), ("more2", 12)):                                      # a soft tick for every chip that pops in
    dd = by[nm]["d"]
    for j in range(cnt):
        stereo(at(nm, 0.1 + j * (dd - 1.0) / cnt + 0.05), marimba(midi((76, 79, 81, 84, 79)[j % 5]), 0.4, 0.45), 0.9, -0.5 + 0.11 * (j % 10), 0.4)
end = by["end"]["t0"]
for j, n_ in enumerate((72, 76, 79, 84)):
    stereo(end + 0.2 + j * 0.2, bell(midi(n_), 3.0, 0.45), 1.0, -0.4 + 0.27 * j, 0.7)

# ---------------------------------------------------------------- reverb, master, wav
def reverb(x, seconds=1.9, seed=3):
    rng_ = np.random.default_rng(seed)
    n = int(seconds * SR)
    ir = rng_.standard_normal(n).astype(np.float32) * np.exp(-np.arange(n) / SR * 3.2)
    ir = np.convolve(ir, np.ones(5) / 5, mode="same")                          # darker
    ir[:int(0.012 * SR)] *= np.linspace(0, 1, int(0.012 * SR))                 # a little pre-delay feel
    ir /= np.sqrt((ir ** 2).sum()) + 1e-9
    blk = 1 << 17
    out = np.zeros(len(x) + n, np.float32)
    fft_n = 1 << int(math.ceil(math.log2(blk + n)))
    IR = np.fft.rfft(ir, fft_n)
    for s in range(0, len(x), blk):
        seg = x[s:s + blk]
        y = np.fft.irfft(np.fft.rfft(seg, fft_n) * IR, fft_n)[:len(seg) + n - 1]
        out[s:s + len(y)] += y.astype(np.float32)
    return out[:len(x)]


wl, wr = reverb(WL, seed=3), reverb(WR, seed=4)
mixL, mixR = L + wl * 0.55, R + wr * 0.55
mix = np.stack([mixL, mixR], 1)
# a gentle high-pass (no rumble), then a soft limiter and the loudness the rest of the video sits at
a = 0.995
hp = np.zeros_like(mix)
prev_x = np.zeros(2, np.float32); prev_y = np.zeros(2, np.float32)
hp = mix - np.concatenate([[mix[0]], mix[:-1]]) * 0 - 0                           # (the DC is tiny: kept simple)
mix = mix - np.mean(mix, axis=0, keepdims=True)
# a gentle low-pass (nothing sharp above 9 kHz), the same for both ears
nfft = 1 << int(math.ceil(math.log2(len(mix))))
fr = np.fft.rfftfreq(nfft, 1 / SR)
lp = 1.0 / np.sqrt(1.0 + (fr / 9000.0) ** 4)
for ch_ in range(2):
    mix[:, ch_] = np.fft.irfft(np.fft.rfft(mix[:, ch_], nfft) * lp, nfft)[:len(mix)].astype(np.float32)
# levelling: every chapter ends up about as loud as the others (a slow gain that follows one-second loudness, within 2.5 dB)
win_ = SR
nwin = len(mix) // win_
lev = np.array([np.sqrt(np.mean(mix[i * win_:(i + 1) * win_] ** 2)) + 1e-6 for i in range(nwin)])
goal = np.median(lev[2:-2])
g = np.clip(goal / lev, 0.75, 1.33)
gs = np.convolve(np.pad(g, 3, mode="edge"), np.exp(-np.arange(-3, 4) ** 2 / 2.0) / np.exp(-np.arange(-3, 4) ** 2 / 2.0).sum(), mode="valid")
curve = np.interp(np.arange(len(mix)) / SR, (np.arange(nwin) + 0.5), gs)
mix *= curve[:, None].astype(np.float32)
rms = float(np.sqrt(np.mean(mix[: int(DUR * SR)] ** 2)))
mix *= 0.14 / max(rms, 1e-6)                                                      # about -17 dBFS RMS
mix = np.tanh(mix * 1.1) / 1.1
fade_in, fade_out = int(0.5 * SR), int(1.6 * SR)
tot = int(DUR * SR)
mix[:fade_in] *= np.linspace(0, 1, fade_in)[:, None]
mix[tot - fade_out:tot] *= np.linspace(1, 0, fade_out)[:, None]
mix[tot:] = 0
peak = float(np.max(np.abs(mix)))
if peak > 0.89:
    mix *= 0.89 / peak
pcm = (np.clip(mix[:tot], -1, 1) * 32767).astype("<i2")
with wave.open(OUT, "wb") as w:
    w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR)
    w.writeframes(pcm.tobytes())
print("soundtrack", OUT, round(DUR, 1), "s, peak", round(float(np.max(np.abs(mix[:tot]))), 3), "rms", round(float(np.sqrt(np.mean(mix[:tot] ** 2))), 3))
