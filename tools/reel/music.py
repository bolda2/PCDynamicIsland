"""An original 31.5 s soundtrack for the reel, made from scratch with numpy (no samples, nothing copyrighted).
120 BPM: a kick on every beat and hats on the off-beats, exactly the beat the island's wave was driven with while recording.
Scene hits: a riser into the goal at 8.2 s with an impact, a message ding at 14.6 s, alert blips at 18.3 s,
a success chime at 21.9 s, a whoosh for the control center at 24.4 s and a final hit at 28.7 s."""
import sys, wave
import numpy as np

SR = 44100
DUR = 39.5
N = int(SR * DUR)
t = np.arange(N) / SR
rng = np.random.default_rng(7)
L = np.zeros(N); R = np.zeros(N)


def add(sig, start, gain=1.0, pan=0.0):
    i = int(start * SR)
    if i >= N:
        return
    seg = sig[: N - i] * gain
    L[i:i + len(seg)] += seg * (1 - max(0, pan))
    R[i:i + len(seg)] += seg * (1 + min(0, pan))


def env(n, attack, decay):
    x = np.arange(n) / SR
    a = np.clip(x / max(attack, 1e-4), 0, 1)
    return a * np.exp(-x / decay)


def kick(length=0.45):
    n = int(length * SR); x = np.arange(n) / SR
    f = 48 + 110 * np.exp(-x * 28)
    ph = 2 * np.pi * np.cumsum(f) / SR
    return np.sin(ph) * np.exp(-x * 7.5) + 0.25 * np.sin(ph * 2) * np.exp(-x * 30)


def hat(length=0.06, open_=False):
    n = int((0.22 if open_ else length) * SR)
    w = np.diff(rng.standard_normal(n + 1))
    return w * env(n, 0.0005, 0.07 if open_ else 0.018) * 0.35


def clap():
    n = int(0.3 * SR); x = np.arange(n) / SR
    w = np.diff(rng.standard_normal(n + 1)) * 0.5 + rng.standard_normal(n) * 0.5
    e = np.exp(-x * 18) + 0.6 * np.exp(-np.maximum(0, x - 0.012) * 22) * (x > 0.012)
    return w * e * 0.32 + np.sin(2 * np.pi * 190 * x) * np.exp(-x * 30) * 0.15


def tone(freq, length, harmonics=6, attack=0.005, decay=0.25, bright=1.0):
    n = int(length * SR); x = np.arange(n) / SR
    s = sum(np.sin(2 * np.pi * freq * k * x) / k ** (1.6 / bright) for k in range(1, harmonics + 1))
    return s * env(n, attack, decay)


def pad(freqs, length):
    n = int(length * SR); x = np.arange(n) / SR
    s = np.zeros(n)
    for f in freqs:
        for d in (-0.35, 0.0, 0.35):
            s += np.sin(2 * np.pi * (f * 2 ** (d / 12)) * x + rng.uniform(0, 6))
    a = np.clip(x / 0.35, 0, 1) * np.clip((length - x) / 0.35, 0, 1)
    return s * a / (3 * len(freqs))


def bell(freqs, length=1.2, decay=0.45):
    n = int(length * SR); x = np.arange(n) / SR
    return sum(np.sin(2 * np.pi * f * x) * np.exp(-x / decay) for f in freqs) / len(freqs)


def noise_sweep(length, f0, f1, rise=True):
    n = int(length * SR); x = np.arange(n) / SR
    w = rng.standard_normal(n)
    # a moving band: noise ring-modulated by a sweeping sine reads as a filter sweep
    f = f0 + (f1 - f0) * (x / length) ** 2
    s = w * np.sin(2 * np.pi * np.cumsum(f) / SR)
    g = (x / length) ** 2 if rise else np.exp(-x * 6)
    return s * g


# chords per bar (2 s): Am F C G
CHORDS = [(110.0, [220.0, 261.63, 329.63]), (87.31, [174.61, 220.0, 261.63]),
          (130.81, [261.63, 329.63, 392.0]), (98.0, [196.0, 246.94, 293.66])]
END = 36.0
SUS0, SUS1 = 15.5, 17.5          # the penalty: drums drop out, heartbeats, the kick, the net

def quiet(tb):
    return SUS0 <= tb < SUS1

# ---- drums
beat = 0.5
for k in range(int(END / beat) + 1):
    tb = k * beat
    if tb < END - 0.01 and not quiet(tb):
        add(kick(), tb, 0.95)
    if tb + 0.25 < END and not quiet(tb + 0.25):
        add(hat(open_=(k % 4 == 3)), tb + 0.25, 0.9, pan=0.15)
    if tb >= 2.0 and k % 2 == 1 and tb < END and not quiet(tb):
        add(clap(), tb, 0.8, pan=-0.05)
# busier hats in the middle of the reel
for k in range(int(7.5 / 0.125), int(END / 0.125)):
    tb = k * 0.125
    if k % 2 == 1 and not quiet(tb):
        add(hat(0.03), tb, 0.35, pan=-0.25)

# ---- bass (eighths on the chord root) and pad (whole bars), with a little ducking under the kick
for bar in range(int(np.ceil(DUR / 2))):
    root, tones = CHORDS[bar % 4]
    t0 = bar * 2.0
    if t0 >= 2.0 and t0 < END:
        for e8 in range(8):
            te = t0 + e8 * 0.25
            if te < END and not quiet(te):
                add(tone(root, 0.24, harmonics=7, attack=0.004, decay=0.16, bright=1.3), te, 0.34)
    if t0 < END:
        add(pad(tones, 2.05), t0, 0.22)
# pluck arpeggio from the goal on
for k in range(int(7.5 / 0.125), int(END / 0.125)):
    tb = k * 0.125
    if quiet(tb):
        continue
    root, tones = CHORDS[int(tb // 2) % 4]
    f = tones[[0, 1, 2, 1][k % 4]] * 2
    add(tone(f, 0.2, harmonics=4, attack=0.002, decay=0.09, bright=0.8), tb, 0.09, pan=0.3 if k % 2 else -0.3)

# ---- scene hits
def whistle(length):
    n = int(length * SR); x = np.arange(n) / SR
    f = 2900 + 260 * np.sin(2 * np.pi * 32 * x)          # the pea rattling
    sig = np.sin(2 * np.pi * np.cumsum(f) / SR) * 0.8 + rng.standard_normal(n) * 0.08
    e = np.clip(x / 0.015, 0, 1) * np.clip((length - x) / 0.04, 0, 1)
    return sig * e


def thump(f=58, length=0.35, decay=9):
    n = int(length * SR); x = np.arange(n) / SR
    return np.sin(2 * np.pi * f * x) * np.exp(-x * decay)


nb = int(1.6 * SR); xb = np.arange(nb) / SR
boom = np.sin(2 * np.pi * 52 * xb) * np.exp(-xb * 2.2) * 0.9 + noise_sweep(1.6, 4000, 1500, rise=False) * 0.5
add(tone(220, 0.8, harmonics=5, decay=0.5) + pad([220, 261.63, 329.63], 0.8) * 2, 0.0, 0.35)       # the opening stab
add(noise_sweep(2.0, 300, 3000), 5.5, 0.22)                                                            # riser into the goal
add(np.sin(2 * np.pi * np.cumsum(200 + 900 * (np.arange(int(2 * SR)) / (2 * SR)) ** 2) / SR) * (np.arange(int(2 * SR)) / (2 * SR)) ** 2, 5.5, 0.12)
add(boom, 7.5, 0.75)                                                                                   # the goal
add(whistle(0.35), 12.0, 0.16, pan=0.1)                                                                # yellow card
add(whistle(0.6), 13.5, 0.18, pan=0.1); add(thump(45, 0.6, 5), 13.5, 0.5)                              # red card
for b0 in (SUS0, SUS0 + 0.8):                                                                          # the spot beats like a heart
    add(thump(62, 0.3, 11), b0 + 0.05, 0.9); add(thump(55, 0.3, 11), b0 + 0.27, 0.6)
for k in range(16):                                                                                    # a snare roll building to the shot
    tb = 16.3 + k * 0.05
    add(hat(0.05) * 1.6, tb, 0.15 + 0.4 * k / 15); add(clap()[: int(0.06 * SR)], tb, 0.06 + 0.15 * k / 15)
add(thump(90, 0.2, 25), 17.1, 0.8); add(hat(0.03), 17.1, 1.6)                                                     # the kick
add(boom, 17.5, 0.85); add(noise_sweep(2.2, 1200, 400, rise=False), 17.5, 0.35)                         # the net (and a roar)
for tb, ln in ((19.5, 0.22), (19.78, 0.22), (20.06, 0.75)):                                             # full time
    add(whistle(ln), tb, 0.17, pan=0.1)
add(bell([1568.0, 2093.0, 3136.0], 1.2, 0.35), 22.6, 0.22, pan=0.1)                                    # message ding
for tb in (26.0, 26.25):
    add(tone(880, 0.12, harmonics=3, attack=0.002, decay=0.05), tb, 0.25)                               # alert blips
add(bell([783.99, 1567.98], 0.8, 0.3), 29.5, 0.2); add(bell([1174.66, 2349.3], 1.0, 0.35), 29.65, 0.2)  # success chime
add(noise_sweep(0.45, 2500, 600, rise=False), 32.0, 0.25)                                               # control-center whoosh
for i in range(1, 11):                                                                                 # the volume going up, tick by tick
    add(tone(660 * 2 ** (i / 12), 0.08, harmonics=2, attack=0.001, decay=0.03), 32.7 + i * 0.17, 0.12)
add(kick(0.8), END, 1.0); add(pad([220.0, 261.63, 329.63, 440.0], DUR - END), END, 0.6)                 # the final hit and its tail
add(np.sin(2 * np.pi * 52 * xb) * np.exp(-xb * 1.6), END, 0.7)

# ---- master: soft clip, normalise, fades
mix = np.stack([L, R], axis=1)
mix = np.tanh(mix * 1.3)
mix /= np.max(np.abs(mix)) / 0.89
fade_in = np.clip(t / 0.015, 0, 1)
fade_out = np.clip((DUR - t) / 1.4, 0, 1)
mix *= (fade_in * fade_out)[:, None]
pcm = (mix * 32767).astype(np.int16)
with wave.open(sys.argv[1], "wb") as w:
    w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR)
    w.writeframes(pcm.tobytes())
print("wrote", sys.argv[1], f"{DUR}s")
