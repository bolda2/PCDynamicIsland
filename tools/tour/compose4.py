# -*- coding: utf-8 -*-
"""Video 2 (1920x1080, 30 fps, under three minutes): plan4's clips, cut on the beat.

An island clip plays a stretch of one of the two recordings (see App.Tour.cs: A = the first tour, B = the second one) at the speed that fits
its length; the camera follows the pill and fits each card to the room. An explainer clip draws an animation (explain4.py) for a feature that
lives outside the island. Arabic captions sit on the right, chapter tags on top, a progress bar along the bottom, and callouts point at the
details. Work is split over several processes; the pieces are joined with the soundtrack at the end.

  python compose4.py FRAMES_A FRAMES_B CAPTIONS_DIR LABELS_DIR ICON.png SOUND.wav OUT.mp4        (everything)
  STILLS=3,20,60 python compose4.py ... OUT.png                                                   (a contact sheet of those moments)
"""
import bisect, csv, math, os, subprocess, sys, zlib
from collections import OrderedDict
import cv2
import numpy as np
import imageio_ffmpeg

if os.environ.get('CV_THREADS'):
    cv2.setNumThreads(int(os.environ['CV_THREADS']))

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import plan4
import explain4

FRA, FRB, CAPDIR, LBLDIR, ICON, WAV, OUT = sys.argv[1:8]
W, H, FPS, S = 1920, 1080, 30, 2.2
ISL_CX, ISL_CY = 540, 545
ISL_W, ISL_H = 900, 760
CAP_R, CAP_Y = 1850, 470


# ---------------------------------------------------------------- the recordings
class Rec:
    def __init__(self, fr):
        self.fr = fr
        rows = list(csv.reader(open(os.path.join(fr, "frames.csv"), newline="")))[1:]
        self.t = np.array([float(r[1]) for r in rows])
        pills, last = [], (0.0, 4.0, 196.0, 34.0)
        for r in rows:
            if r[2]:
                last = tuple(float(v) for v in r[2:6])
            pills.append(last)
        self.pill = np.array(pills)
        scn = {r[0]: float(r[1]) for r in csv.reader(open(os.path.join(fr, "scenes.csv"))) if len(r) >= 2}
        off = scn["rest"] - 0.05          # the scene clock started before the recorder's first frame (Start() clears the old frames first)
        self.scn = {k: v - off for k, v in scn.items()}
        self.cache, self.mot = OrderedDict(), {}

    def frame(self, i):
        if i in self.cache:
            self.cache.move_to_end(i)
            return self.cache[i]
        raw = zlib.decompress(open(os.path.join(self.fr, f"f{i:05d}.bgra.z"), "rb").read())
        w, h = np.frombuffer(raw[:8], np.int32)
        im = np.frombuffer(raw[8:8 + int(w) * int(h) * 4], np.uint8).reshape(int(h), int(w), 4)
        self.cache[i] = im
        if len(self.cache) > 8:
            self.cache.popitem(last=False)
        return im

    def bracket(self, T):
        j = max(0, min(bisect.bisect_right(self.t, T) - 1, len(self.t) - 2))
        a, b = j, j + 1
        return a, b, float(np.clip((T - self.t[a]) / max(1e-6, self.t[b] - self.t[a]), 0, 1))

    def motion(self, a, b):
        key = (a, b)
        if key not in self.mot:
            A, B = self.frame(a), self.frame(b)
            h, w = min(A.shape[0], B.shape[0]), min(A.shape[1], B.shape[1])
            sa = cv2.resize(A[:h, :w], (w // 8, h // 8), interpolation=cv2.INTER_AREA).astype(np.float32)
            sb = cv2.resize(B[:h, :w], (w // 8, h // 8), interpolation=cv2.INTER_AREA).astype(np.float32)
            self.mot[key] = float(np.abs(sa - sb).max(axis=2).mean() * 8 + np.abs(sa - sb).max())
            if len(self.mot) > 400:
                self.mot.pop(next(iter(self.mot)))
        return self.mot[key]

    def island_at(self, T):
        """Premultiplied float image of the island at source time T, the pill rect (1x units) and the image's own x offset (px)."""
        a, b, w = self.bracket(T)
        pill = self.pill[a] * (1 - w) + self.pill[b] * w
        x0 = max(0, int((pill[0] - 95) * S)); x1 = int((pill[0] + pill[2] + 300) * S)
        if w < 0.12 or w > 0.88 or self.motion(a, b) > 160:
            k = a if w < 0.5 else b
            A = self.frame(k)
            return A[:, x0:min(A.shape[1], x1)].astype(np.float32), self.pill[k], x0
        A, B = self.frame(a), self.frame(b)
        h, wd = max(A.shape[0], B.shape[0]), min(max(A.shape[1], B.shape[1]), x1) - x0
        out = np.zeros((h, wd, 4), np.float32)
        ca, cb = A[:, x0:x1], B[:, x0:x1]
        out[:ca.shape[0], :ca.shape[1]] += ca.astype(np.float32) * (1 - w)
        out[:cb.shape[0], :cb.shape[1]] += cb.astype(np.float32) * w
        return out, pill, x0


RECS = {"A": Rec(FRA), "B": Rec(FRB)}

# ---------------------------------------------------------------- the timeline
# DURS_JSON: clip lengths fitted to a song (fit_song.py) instead of the planned ones
import json
DURS = json.load(open(os.environ['DURS_JSON']))['durations'] if os.environ.get('DURS_JSON') else {}
tl, t = [], 0.0
for (name, rec, scene, s0, sd, d, ch, title, sub, flags) in plan4.CLIPS:
    d = DURS.get(name, d)
    c = dict(name=name, t0=t, d=d, ch=ch, flags=flags, expl=flags[2:] if flags.startswith("x:") else "", R=None, src0=0.0, speed=1.0)
    if not c["expl"]:
        R = RECS[rec]
        c.update(R=R, src0=R.scn[scene] + s0, speed=sd / d)
    tl.append(c)
    t += d
DUR = t
NOUT = int(round(DUR * FPS))
STARTS = [c["t0"] for c in tl]

# ---------------------------------------------------------------- the song's hits (SONG_SCAN + DURS_JSON): the animations are bent onto them
if os.environ.get("SONG_SCAN") and os.environ.get("DURS_JSON"):
    _z = np.load(os.environ["SONG_SCAN"])
    _start = json.load(open(os.environ["DURS_JSON"]))["start"]
    HT, HS = _z["hits"] - _start, _z["strength"].astype(float)
    _keep = (HT > -0.5) & (HT < DUR + 0.5)
    HT, HS = HT[_keep], HS[_keep]
else:
    HT, HS = np.array([]), np.array([])
S90 = float(np.percentile(HS, 90)) if len(HS) else 1.0
STRONG = HS >= (np.percentile(HS, 70) if len(HS) else 0)
PULSE = np.zeros(NOUT)                                  # 1 on a strong hit, fading in about a third of a second
for _h, _s in zip(HT[STRONG], HS[STRONG]):
    for _k in range(max(0, int(_h * FPS)), min(NOUT, int(_h * FPS) + int(0.7 * FPS))):
        PULSE[_k] += min(1.5, _s / S90) * math.exp(-(_k / FPS - _h) / 0.11)
PULSE = np.minimum(PULSE, 1.6)


def local_hits(c, margin=0.0):
    sel = (HT >= c["t0"] - margin) & (HT < c["t0"] + c["d"] - 0.05)
    return HT[sel] - c["t0"], HS[sel]


def warp_for(c):
    """Anchors (real clip time -> nominal time) that put each moment of an explainer on the nearest hit of the song."""
    ev = explain4.EVENTS.get(c["expl"])
    if ev is None or not len(HT):
        return None
    H, S = local_hits(c)
    real, nom, last = [], [], 0.0
    for e_ in sorted(ev(c["d"])):
        best = None
        for h_, s_ in zip(H, S):
            if abs(h_ - e_) <= 0.30 and h_ > last + 0.07 and h_ < c["d"] - 0.1:
                score = abs(h_ - e_) - 0.06 * min(1.5, s_ / S90)
                if best is None or score < best[0]:
                    best = (score, h_)
        if best:
            real.append(best[1]); nom.append(e_); last = best[1]
    if not real:
        return None
    return [0.0] + real + [c["d"]], [0.0] + nom + [c["d"]]


for _c in tl:
    _c["warp"] = warp_for(_c) if _c["expl"] else None
BYNAME = {c["name"]: c for c in tl}
END_T = BYNAME["end"]["t0"]


def clip_at(T):
    return tl[max(0, min(bisect.bisect_right(STARTS, T) - 1, len(tl) - 1))]


def src_time(c, T):
    return c["src0"] + (T - c["t0"]) * c["speed"]


# ---------------------------------------------------------------- the camera
Ts = np.arange(NOUT) / FPS
P = np.zeros((NOUT, 4))
wide, wide2 = np.zeros(NOUT), np.zeros(NOUT)
last = np.array([4.0, 4.0, 196.0, 34.0])
for k, T in enumerate(Ts):
    c = clip_at(T)
    if not c["expl"]:
        R = c["R"]
        a, b, w = R.bracket(src_time(c, T))
        last = R.pill[a] * (1 - w) + R.pill[b] * w
        wide[k] = 1.0 if c["flags"] == "wide" else 0.0
        wide2[k] = 1.0 if c["flags"] == "wide2" else 0.0
    P[k] = last
pcx, pcy = (P[:, 0] + P[:, 2] / 2) * S, (P[:, 1] + P[:, 3] / 2) * S
zraw = np.minimum.reduce([np.full(NOUT, 1.45), ISL_W / (P[:, 2] * S), ISL_H / (P[:, 3] * S)])
zraw = np.where(wide > 0, np.minimum(zraw, 1.0), zraw)
zraw = np.where(wide2 > 0, np.minimum(zraw, 0.9), zraw)


def gsmooth(x, sigma):
    r = int(3 * sigma)
    k = np.exp(-0.5 * (np.arange(-r, r + 1) / sigma) ** 2); k /= k.sum()
    return np.convolve(np.pad(x, r, mode="edge"), k, mode="valid")


Z, PCX, PCY, WIDE, WIDE2 = gsmooth(zraw, 5), gsmooth(pcx, 1.5), gsmooth(pcy, 1.5), gsmooth(wide, 5), gsmooth(wide2, 5)


def ease_out(x):
    x = min(max(x, 0.0), 1.0)
    return 1 - (1 - x) ** 3


def ease_in_out(x):
    x = min(max(x, 0.0), 1.0)
    return x * x * (3 - 2 * x)


def ease_back(x):
    x = min(max(x, 0.0), 1.0)
    return 1 + 2.7 * (x - 1) ** 3 + 1.7 * (x - 1) ** 2


# ---------------------------------------------------------------- assets
def load_rgba(path):
    im = cv2.imread(path, cv2.IMREAD_UNCHANGED).astype(np.float32)
    if im.shape[2] == 3:
        im = np.dstack([im, np.full(im.shape[:2], 255, np.float32)])
    im[..., :3] *= im[..., 3:4] / 255
    return im


caps = {c["name"]: load_rgba(os.path.join(CAPDIR, c["name"] + ".png")) for c in tl if os.path.exists(os.path.join(CAPDIR, c["name"] + ".png"))}
tags = {i: load_rgba(os.path.join(LBLDIR, f"tag{i}.png")) for i in range(len(plan4.CHAPTERS)) if os.path.exists(os.path.join(LBLDIR, f"tag{i}.png"))}
labels = {c[0]: load_rgba(os.path.join(LBLDIR, c[0] + ".png")) for c in plan4.CALLOUTS if os.path.exists(os.path.join(LBLDIR, c[0] + ".png"))}
texts = {k: load_rgba(os.path.join(LBLDIR, k + ".png")) for k in plan4.TEXTS if os.path.exists(os.path.join(LBLDIR, k + ".png"))}
urlpill = load_rgba(os.path.join(LBLDIR, "urlpill.png")) if os.path.exists(os.path.join(LBLDIR, "urlpill.png")) else None
icon = cv2.resize(load_rgba(ICON), (220, 220), interpolation=cv2.INTER_AREA)
explain4.init(texts, W, H)

# chapters: where each starts and ends on the output clock
chap_spans = []
for i, (tag, ca, cb, fam) in enumerate([(c[0], np.array(c[1], np.float32), np.array(c[2], np.float32), c[3]) for c in plan4.CHAPTERS]):
    cs = [c for c in tl if c["ch"] == i]
    chap_spans.append((i, cs[0]["t0"] if cs else 0, (cs[-1]["t0"] + cs[-1]["d"]) if cs else 0, ca, cb))


def chapter_colors(T):
    for j, (i, t0, t1, a, b) in enumerate(chap_spans):
        if t0 <= T < t1 or j == len(chap_spans) - 1:
            if j > 0 and T - t0 < 0.8:
                k = ease_in_out((T - t0) / 0.8)
                pa, pb = chap_spans[j - 1][3], chap_spans[j - 1][4]
                return pa * (1 - k) + a * k, pb * (1 - k) + b * k, i
            return a, b, i
    return chap_spans[-1][3], chap_spans[-1][4], len(chap_spans) - 1


bw, bh = 320, 180
yy, xx = np.mgrid[0:bh, 0:bw].astype(np.float32)
base = np.zeros((bh, bw, 3), np.float32)
base[:] = np.array([16, 11, 10], np.float32) + (yy / bh)[..., None] * np.array([12, 8, 6], np.float32)


def background(T):
    a, b, _ = chapter_colors(T)
    c1 = (bw * (0.22 + 0.06 * math.sin(T * 0.3)), bh * (0.45 + 0.08 * math.cos(T * 0.25)))
    c2 = (bw * (0.80 + 0.05 * math.cos(T * 0.27)), bh * (0.60 + 0.07 * math.sin(T * 0.22)))
    g1 = np.exp(-(((xx - c1[0]) / (bw * 0.42)) ** 2 + ((yy - c1[1]) / (bh * 0.55)) ** 2))
    g2 = np.exp(-(((xx - c2[0]) / (bw * 0.34)) ** 2 + ((yy - c2[1]) / (bh * 0.5)) ** 2))
    img = base + g1[..., None] * a * 0.30 + g2[..., None] * b * 0.20
    return cv2.resize(img, (W, H), interpolation=cv2.INTER_CUBIC)


vy, vx = np.mgrid[0:H, 0:W].astype(np.float32)
vig = np.clip(1 - 0.32 * (((vx - W / 2) / (W * 0.72)) ** 2 + ((vy - H / 2) / (H * 0.72)) ** 2), 0.58, 1)[..., None]


def blend_pm(img, src, x, y, opacity=1.0):
    h, w = src.shape[:2]
    x0, y0 = int(math.floor(x)), int(math.floor(y))
    fx, fy = x - x0, y - y0
    if abs(fx) > 1e-3 or abs(fy) > 1e-3:
        src = cv2.warpAffine(src, np.float32([[1, 0, fx], [0, 1, fy]]), (w + 1, h + 1), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT, borderValue=0)
        h, w = src.shape[:2]
    X0, Y0, X1, Y1 = max(0, x0), max(0, y0), min(W, x0 + w), min(H, y0 + h)
    if X1 <= X0 or Y1 <= Y0:
        return
    s = src[Y0 - y0:Y1 - y0, X0 - x0:X1 - x0]
    a = s[..., 3:4] / 255 * opacity
    img[Y0:Y1, X0:X1] = img[Y0:Y1, X0:X1] * (1 - a) + s[..., :3] * opacity


def shadow(img, src, x, y, opacity, strength=0.6):
    a = cv2.GaussianBlur(src[..., 3], (0, 0), 12) / 255 * strength * opacity
    h, w = a.shape
    X0, Y0, X1, Y1 = max(0, int(x)), max(0, int(y) + 8), min(W, int(x) + w), min(H, int(y) + 8 + h)
    if X1 > X0 and Y1 > Y0:
        img[Y0:Y1, X0:X1] *= (1 - a[Y0 - int(y) - 8:Y1 - int(y) - 8, X0 - int(x):X1 - int(x)])[..., None]


# ---------------------------------------------------------------- callouts: a dot on a detail, a line, a label
def draw_callout(img, cid, clip, d0, d1, anchor, side, T, tf, isl_box):
    if cid not in labels:
        return
    t0, t1 = clip["t0"] + d0, clip["t0"] + d1
    if not (t0 <= T <= t1):
        return
    u, v = T - t0, t1 - T
    fade = min(1.0, v / 0.2)
    Zk, tx_, ty_, px, py, offx = tf
    ax = tx_ + Zk * ((px + anchor[0]) * S - offx)
    ay = ty_ + Zk * (py + anchor[1]) * S
    lab = labels[cid]
    lh, lw = lab.shape[:2]
    isl_l, isl_t, isl_r, isl_b = isl_box
    cy = isl_t - 58 if side == "up" else isl_b + 58 if side == "down" else ay
    cx = isl_l - lw / 2 - 40 if side == "left" else isl_r + lw / 2 + 40 if side == "right" else ax
    cx = min(max(cx, lw / 2 + 24), W - lw / 2 - 24)
    cy = min(max(cy, lh / 2 + 24), H - lh / 2 - 24)
    ex_src = cx + (lw / 2 if ax > cx + lw / 2 else -lw / 2 if ax < cx - lw / 2 else 0)
    ey_src = cy + (lh / 2 if (ay > cy + lh / 2 and abs(ax - cx) <= lw / 2) else -lh / 2 if (ay < cy - lh / 2 and abs(ax - cx) <= lw / 2) else 0)
    grow = ease_out((u - 0.03) / 0.22)
    ex, ey = ax + (ex_src - ax) * grow, ay + (ey_src - ay) * grow
    x0, x1 = int(min(ax, ex, cx - lw / 2)) - 30, int(max(ax, ex, cx + lw / 2)) + 30
    y0, y1 = int(min(ay, ey, cy - lh / 2)) - 30, int(max(ay, ey, cy + lh / 2)) + 30
    x0, y0, x1, y1 = max(0, x0), max(0, y0), min(W, x1), min(H, y1)
    if x1 <= x0 or y1 <= y0:
        return
    ov = np.zeros((y1 - y0, x1 - x0), np.uint8)
    sh = 4
    if grow > 0.02:
        cv2.line(ov, (int((ax - x0) * 16), int((ay - y0) * 16)), (int((ex - x0) * 16), int((ey - y0) * 16)), 210, 2, cv2.LINE_AA, sh)
    pop = ease_back(u / 0.22)
    ring = 14 + 4 * math.sin(u * 2 * math.pi * 1.6)
    ring_a = np.zeros_like(ov)
    cv2.circle(ring_a, (int((ax - x0) * 16), int((ay - y0) * 16)), int(ring * pop * 16), 255, 2, cv2.LINE_AA, sh)
    cv2.circle(ov, (int((ax - x0) * 16), int((ay - y0) * 16)), int(6.5 * pop * 16), 255, -1, cv2.LINE_AA, sh)
    m = np.clip((ov.astype(np.float32) / 255 + ring_a.astype(np.float32) / 255 * 0.45)[..., None] * fade, 0, 1)
    glow = cv2.GaussianBlur(m[..., 0], (0, 0), 5)[..., None] * 0.6
    reg = img[y0:y1, x0:x1]
    reg[:] = reg * (1 - np.clip(m + glow * 0.3, 0, 1)) + 255 * m + np.array([255, 235, 210], np.float32) * glow * 0.35
    la = ease_out((u - 0.1) / 0.22) * fade
    if la > 0.01:
        blend_pm(img, lab, cx - lw / 2, cy - lh / 2 + (1 - ease_out((u - 0.1) / 0.22)) * (10 if cy < ay else -10), la)


CALLOUTS = []
for _c in plan4.CALLOUTS:
    if _c[1] not in BYNAME:
        continue
    _clip, _d0, _d1 = BYNAME[_c[1]], _c[2], _c[3]
    if len(HT):
        _H, _S = local_hits(_clip)
        _near = [(abs(h_ - _d0) - 0.05 * min(1.5, s_ / S90), h_) for h_, s_ in zip(_H, _S) if abs(h_ - _d0) <= 0.3 and h_ > 0.1]
        if _near:
            _shift = min(_near)[1] - _d0
            _d0, _d1 = _d0 + _shift, _d1 + _shift
    CALLOUTS.append((_c[0], _clip, _d0, _d1, _c[4], _c[5]))

# the progress bar: one segment per chapter, as long as the chapter
BAR_X0, BAR_X1, BAR_Y = 110, 1810, 1050
SEGS = []
for (i, t0, t1, ca, cb) in chap_spans[:-1]:
    SEGS.append((t0, t1, ca))


# ---------------------------------------------------------------- the edit: what the song's hits do to the picture
CUTS = np.array([c["t0"] for c in tl[1:]])
HEAVY = HS >= (np.percentile(HS, 90) if len(HS) else 0)
HEAVY_T, HEAVY_S = HT[HEAVY], HS[HEAVY]
FLASH_AT = [BYNAME[n]["t0"] for n in ("goal", "rgb", "end", "replay", "x-pen") if n in BYNAME]


def zoom_blur(img, f, n=9):
    acc = np.zeros_like(img)
    for i in range(n):
        s = 1 + (f - 1) * (i / (n - 1))
        acc += cv2.warpAffine(img, np.float32([[s, 0, W / 2 * (1 - s)], [0, s, H / 2 * (1 - s)]]), (W, H), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
    return acc / n


def edit_fx(img, T, k):
    """The strong hits push the picture in (and heavy ones shake it and split its colours for a moment), every cut is a zoom through,
    and the big moments flash. All of it is driven by the song's own hits, so the picture moves with the beat."""
    pz = float(PULSE[k])
    dx = dy = 0.0
    split = 0.0
    j = bisect.bisect_right(HEAVY_T, T) - 1
    if j >= 0 and T - HEAVY_T[j] < 0.2:
        dt = T - HEAVY_T[j]
        amp = min(1.5, HEAVY_S[j] / S90)
        shake = 5.0 * amp * math.exp(-dt / 0.06)
        dx, dy = shake * math.cos(j * 2.399), shake * math.sin(j * 2.399)
        split = 3.5 * amp * math.exp(-dt / 0.05)
    sc = 1 + 0.014 * pz
    if pz > 0.03 or dx or dy:
        img = cv2.warpAffine(img, np.float32([[sc, 0, W / 2 * (1 - sc) + dx], [0, sc, H / 2 * (1 - sc) + dy]]), (W, H), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
        img *= 1 + 0.04 * pz
    if split > 0.7:                                                                  # the red and the blue come apart for a moment
        r = cv2.warpAffine(np.ascontiguousarray(img[..., 2]), np.float32([[1, 0, split], [0, 1, 0]]), (W, H), borderMode=cv2.BORDER_REPLICATE)
        b = cv2.warpAffine(np.ascontiguousarray(img[..., 0]), np.float32([[1, 0, -split], [0, 1, 0]]), (W, H), borderMode=cv2.BORDER_REPLICATE)
        img[..., 2], img[..., 0] = r, b
    if len(CUTS):                                                                   # a cut is a zoom through: in before it, out after it
        i = int(np.argmin(np.abs(CUTS - T)))
        d = T - CUTS[i]
        span = 0.06 if d < 0 else 0.10
        if abs(d) < span:
            s = (1 - abs(d) / span) ** 2
            img = zoom_blur(img, 1 + 0.13 * s)
    for t0 in FLASH_AT:                                                              # the biggest moments: a white flash
        if 0 <= T - t0 < 0.3:
            img = img + 255 * 0.22 * math.exp(-(T - t0) / 0.07)
    return img


# ---------------------------------------------------------------- one frame
def render(k):
    T = k / FPS
    c = clip_at(T)
    u = T - c["t0"]
    img = background(T)
    pill = None
    e = ease_in_out((T - END_T) / 1.0)
    if c["expl"]:
        if c.get("warp"):
            u = float(np.interp(u, c["warp"][0], c["warp"][1]))
        explain4.EXPLAINERS[c["expl"]](img, u, c["d"])
    else:
        isl, pill, offx = c["R"].island_at(src_time(c, T))
        zk = Z[k] * (1 + 0.1 * (1 - ease_out(T / 1.0))) * (1 - 0.15 * e)
        cxk = (ISL_CX - 130 * WIDE[k] - 300 * WIDE2[k]) * (1 - e) + (W / 2) * e
        cyk = ISL_CY * (1 - e) + 250 * e
        tx_ = cxk - zk * (PCX[k] - offx)
        ty_ = cyk - zk * PCY[k]
        ih, iw = isl.shape[:2]
        X0, Y0, X1, Y1 = int(math.floor(tx_)), int(math.floor(ty_)), int(math.ceil(tx_ + zk * iw)), int(math.ceil(ty_ + zk * ih))
        cx0, cy0, cx1, cy1 = max(0, X0), max(0, Y0), min(W, X1), min(H, Y1)
        if cx1 > cx0 and cy1 > cy0:
            warped = cv2.warpAffine(isl, np.float32([[zk, 0, tx_ - cx0], [0, zk, ty_ - cy0]]), (cx1 - cx0, cy1 - cy0), flags=cv2.INTER_LINEAR,
                                    borderMode=cv2.BORDER_CONSTANT, borderValue=0)
            a = warped[..., 3:4] / 255
            if WIDE[k] + WIDE2[k] > 0.5:                      # the recording window ends here: let the right edge fade instead of being cut
                edge = tx_ + zk * iw
                xs = np.arange(cx0, cx1, dtype=np.float32)
                fade_ = np.clip((edge - xs) / 90.0, 0, 1)[None, :, None]
                a, warped = a * fade_, warped * fade_
            img[cy0:cy1, cx0:cx1] = img[cy0:cy1, cx0:cx1] * (1 - a) + warped[..., :3]
        pl, pt = tx_ + zk * (pill[0] * S - offx), ty_ + zk * pill[1] * S
        isl_box = (pl, pt, pl + zk * pill[2] * S, pt + zk * pill[3] * S)
        tf = (zk, tx_, ty_, pill[0], pill[1], offx)
        for cid, clip_, d0, d1, anchor, side in CALLOUTS:
            if clip_ is c:
                draw_callout(img, cid, clip_, d0, d1, anchor, side, T, tf, isl_box)
    # chapter tag and the caption on the right
    _, _, ci = chapter_colors(T)
    if ci in tags and e < 1 and ci < len(plan4.CHAPTERS) - 1:
        tg = tags[ci]
        tin = ease_out((T - chap_spans[ci][1]) / 0.6)
        blend_pm(img, tg, CAP_R - tg.shape[1], 120 + (1 - tin) * 14, tin * (1 - e))
    if c["name"] != "end" and c["name"] in caps:
        kin = ease_out((u - 0.0) / 0.22)
        kout = 1 - ease_in_out((u - (c["d"] - 0.2)) / 0.2) if u > c["d"] - 0.2 else 1
        cp = caps[c["name"]]
        ox = (1 - kin) * 40 + (1 - kout) * -20
        x = CAP_R - cp.shape[1] + ox
        y = CAP_Y - cp.shape[0] / 2
        shadow(img, cp, x, y, kin * kout, 0.5)
        blend_pm(img, cp, x, y, kin * kout)
    # the end card
    if T >= END_T and "end" in caps:
        q = ease_back((T - END_T - 0.15) / 0.6)
        if q > 0:
            sz = max(2, int(icon.shape[0] * (0.7 + 0.3 * q)))
            ic = cv2.resize(icon, (sz, sz), interpolation=cv2.INTER_AREA)
            ia = min(1.0, (T - END_T - 0.15) / 0.3)
            shadow(img, ic, (W - sz) / 2, 470 - sz / 2, ia, 0.5)
            blend_pm(img, ic, (W - sz) / 2, 470 - sz / 2, ia)
        et = ease_out((T - END_T - 0.4) / 0.6)
        if et > 0:
            ec = caps["end"]
            shadow(img, ec, (W - ec.shape[1]) / 2, 620 + (1 - et) * 30, et)
            blend_pm(img, ec, (W - ec.shape[1]) / 2, 620 + (1 - et) * 30, et)
        ut = ease_out((T - END_T - 0.9) / 0.6)
        if ut > 0 and urlpill is not None:
            blend_pm(img, urlpill, (W - urlpill.shape[1]) / 2, 790 + (1 - ut) * 24, ut)
    # the progress bar: a segment per chapter, filled as the film goes
    if e < 1:
        total = SEGS[-1][1] - SEGS[0][0]
        for (t0, t1, col) in SEGS:
            xa = BAR_X0 + (BAR_X1 - BAR_X0) * (t0 - SEGS[0][0]) / total + 3
            xb = BAR_X0 + (BAR_X1 - BAR_X0) * (t1 - SEGS[0][0]) / total - 3
            fill = c01((T - t0) / max(1e-6, t1 - t0))
            reg = img[BAR_Y:BAR_Y + 5, int(xa):int(xb)]
            reg[:] = reg * (1 - 0.18 * (1 - e)) + 255 * 0.18 * (1 - e)
            xf = int(xa + (xb - xa) * fill)
            if xf > int(xa):
                reg2 = img[BAR_Y:BAR_Y + 5, int(xa):xf]
                reg2[:] = reg2 * (1 - 0.9 * (1 - e)) + np.minimum(255, col * 1.25) * 0.9 * (1 - e)
    # a small lift at every cut, on the beat
    if u < 0.3:
        img *= 1 + 0.05 * math.exp(-u * 12)
    img = edit_fx(img, T, k)
    img *= vig
    img *= min(1.0, T / 0.5) * min(1.0, max(0.0, (DUR - T) / 0.9))
    return np.clip(img, 0, 255).astype(np.uint8)


def c01(x):
    return min(max(x, 0.0), 1.0)


def write_range(a, b, path):
    writer = imageio_ffmpeg.write_frames(path, (W, H), fps=FPS, codec="libx264", quality=None, macro_block_size=8, pix_fmt_in="rgb24", pix_fmt_out="yuv420p",
                                         ffmpeg_log_level="error", output_params=["-crf", "21", "-preset", "fast", "-g", "60", "-threads", "2"])
    writer.send(None)
    for k in range(a, b):
        writer.send(np.ascontiguousarray(render(k)[..., ::-1]))
        if (k - a) % 150 == 0:
            print(f"  {path}: {k - a}/{b - a}", flush=True)
    writer.close()


if __name__ == "__main__":
    if os.environ.get("STILLS") or os.environ.get("STILL_CLIPS"):
        times = [float(x) for x in os.environ.get("STILLS", "").split(",") if x]
        for spec in [s for s in os.environ.get("STILL_CLIPS", "").split(",") if s]:        # name or name@fraction: that moment of the clip
            nm, _, fr = spec.partition("@")
            times.append(BYNAME[nm]["t0"] + BYNAME[nm]["d"] * (float(fr) if fr else 0.6))
        tiles = [cv2.resize(render(min(NOUT - 1, int(round(t * FPS)))), (640, 360), interpolation=cv2.INTER_AREA) for t in times]
        cols = int(os.environ.get("COLS", "3"))
        blank = np.zeros_like(tiles[0])
        rows_ = [np.hstack(tiles[i:i + cols] + [blank] * (cols - len(tiles[i:i + cols]))) for i in range(0, len(tiles), cols)]
        cv2.imwrite(OUT, np.vstack(rows_))
        print("stills", OUT, "duration", round(DUR, 2))
        sys.exit(0)
    if os.environ.get("RANGE"):
        a, b = (int(x) for x in os.environ["RANGE"].split(","))
        write_range(a, b, os.environ["PIECE"])
        sys.exit(0)
    if os.environ.get("TIMELINE"):
        for c in tl:
            print(f"{c['t0']:7.2f} {c['d']:4.1f} {c['name']:12s} {'x:' + c['expl'] if c['expl'] else 'speed %.2f' % c['speed']}")
        print("duration", round(DUR, 2))
        sys.exit(0)
    parts = int(os.environ.get("PARTS", "6"))
    work = os.path.join(os.path.dirname(OUT) or ".", "pieces4"); os.makedirs(work, exist_ok=True)
    bounds = [int(round(NOUT * i / parts)) for i in range(parts + 1)]
    procs = []
    for i in range(parts):
        env = dict(os.environ, RANGE=f"{bounds[i]},{bounds[i + 1]}", PIECE=os.path.join(work, f"p{i}.mp4"), CV_THREADS="1")
        procs.append(subprocess.Popen([sys.executable, __file__] + sys.argv[1:8], env=env, cwd=HERE))
    for p in procs:
        p.wait()
        if p.returncode:
            sys.exit("a piece failed")
    lst = os.path.join(work, "list.txt")
    open(lst, "w").write("".join(f"file '{os.path.join(work, f'p{i}.mp4').replace(chr(92), '/')}'\n" for i in range(parts)))
    ff = imageio_ffmpeg.get_ffmpeg_exe()
    subprocess.check_call([ff, "-y", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", lst, "-i", WAV, "-map", "0:v", "-map", "1:a", "-c:v", "copy",
                           "-c:a", "aac", "-b:a", "192k", "-t", f"{DUR:.3f}", "-movflags", "+faststart", OUT])
    print("done", OUT)
