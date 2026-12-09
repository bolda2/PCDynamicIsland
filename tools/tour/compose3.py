# -*- coding: utf-8 -*-
"""The landscape promo (1920x1080, 30 fps) from the island's own recorded frames (see App.Tour.cs).

Every output frame is built for its exact moment: the recorder stamps each capture with the time WPF drew it, and a frame that falls
between two captures blends them by time when little changed (smooth) or takes the nearer one when something moves fast (sharp). The
island sits on the left, the camera follows the pill and fits each card to the space; the Arabic captions sit on the right.
Work is split over several processes, each writing a piece of the video; the pieces are joined with the soundtrack at the end.

  python compose3.py FRAMES SCENES.csv CAPTIONS_DIR LABELS_DIR ICON.png SOUND.wav OUT.mp4        (everything)
  STILLS=20,60,90 python compose3.py ... OUT.png                                                  (a contact sheet of those moments)
"""
import bisect, csv, math, os, subprocess, sys, zlib
from collections import OrderedDict
import cv2
import numpy as np
import imageio_ffmpeg

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import plan3

FR, SCN, CAPDIR, LBLDIR, ICON, WAV, OUT = sys.argv[1:8]
W, H, FPS, S = 1920, 1080, 30, 2.2
ISL_CX, ISL_CY = 540, 545                 # where the pill's centre sits
ISL_W, ISL_H = 900, 760                   # the room the island may fill
CAP_R, CAP_Y = 1850, 470                  # the caption block: right edge, vertical centre

scenes = {r[0]: float(r[1]) for r in csv.reader(open(SCN)) if len(r) >= 2}
OFF = scenes["rest"] - 0.05          # the scene clock started before the recorder's first frame (Start() clears the old frames first)
scenes = {k: v - OFF for k, v in scenes.items()}
DUR = scenes["end"] + 6.6
NOUT = int(round(DUR * FPS))

# ---------------------------------------------------------------- the recording
rows = list(csv.reader(open(os.path.join(FR, "frames.csv"), newline="")))[1:]
cap_t = np.array([float(r[1]) for r in rows])
pills, last = [], (0.0, 4.0, 196.0, 34.0)
for r in rows:
    if r[2]:
        last = tuple(float(v) for v in r[2:6])
    pills.append(last)
cap_pill = np.array(pills)
_cache = OrderedDict()


def frame(i):
    if i in _cache:
        _cache.move_to_end(i)
        return _cache[i]
    raw = zlib.decompress(open(os.path.join(FR, f"f{i:05d}.bgra.z"), "rb").read())
    w, h = np.frombuffer(raw[:8], np.int32)
    im = np.frombuffer(raw[8:8 + int(w) * int(h) * 4], np.uint8).reshape(int(h), int(w), 4)
    _cache[i] = im
    if len(_cache) > 6:
        _cache.popitem(last=False)
    return im


def bracket(T):
    j = bisect.bisect_right(cap_t, T) - 1
    j = max(0, min(j, len(cap_t) - 2))
    a, b = j, j + 1
    return a, b, float(np.clip((T - cap_t[a]) / max(1e-6, cap_t[b] - cap_t[a]), 0, 1))


_motion = {}


def motion(a, b):
    key = (a, b)
    if key not in _motion:
        A, B = frame(a), frame(b)
        h, w = min(A.shape[0], B.shape[0]), min(A.shape[1], B.shape[1])
        sa = cv2.resize(A[:h, :w], (w // 8, h // 8), interpolation=cv2.INTER_AREA).astype(np.float32)
        sb = cv2.resize(B[:h, :w], (w // 8, h // 8), interpolation=cv2.INTER_AREA).astype(np.float32)
        _motion[key] = float(np.abs(sa - sb).max(axis=2).mean() * 8 + np.abs(sa - sb).max())
        if len(_motion) > 400:
            _motion.pop(next(iter(_motion)))
    return _motion[key]


def island_at(T):
    """Premultiplied float image of the island at time T, the pill rect (1x units) and the image's own x offset (px)."""
    a, b, w = bracket(T)
    pill = cap_pill[a] * (1 - w) + cap_pill[b] * w
    x0 = max(0, int((pill[0] - 95) * S)); x1 = int((pill[0] + pill[2] + 300) * S)
    if w < 0.12 or w > 0.88 or motion(a, b) > 160:
        k = a if w < 0.5 else b
        A = frame(k)
        return A[:, x0:min(A.shape[1], x1)].astype(np.float32), cap_pill[k], x0
    A, B = frame(a), frame(b)
    h, wd = max(A.shape[0], B.shape[0]), min(max(A.shape[1], B.shape[1]), x1) - x0
    out = np.zeros((h, wd, 4), np.float32)
    ca, cb = A[:, x0:x1], B[:, x0:x1]
    out[:ca.shape[0], :ca.shape[1]] += ca.astype(np.float32) * (1 - w)
    out[:cb.shape[0], :cb.shape[1]] += cb.astype(np.float32) * w
    return out, pill, x0


# ---------------------------------------------------------------- the camera
Ts = np.arange(NOUT) / FPS
P = np.zeros((NOUT, 4))
for k, T in enumerate(Ts):
    a, b, w = bracket(T)
    P[k] = cap_pill[a] * (1 - w) + cap_pill[b] * w
pcx, pcy = (P[:, 0] + P[:, 2] / 2) * S, (P[:, 1] + P[:, 3] / 2) * S
wide = np.zeros(NOUT)                      # 1 while a second island sits beside the pill (the split) ...
wide2 = np.zeros(NOUT)                     # ... or two (the live ticker): stand further back and further left
for a_, b_, arr in (("split", "split-end", wide), ("compact", "compact-end", wide2)):
    if a_ in scenes and b_ in scenes:
        arr[(Ts >= scenes[a_] - 0.2) & (Ts <= scenes[b_] + 0.2)] = 1
zraw = np.minimum.reduce([np.full(NOUT, 1.45), ISL_W / (P[:, 2] * S), ISL_H / (P[:, 3] * S)])
zraw = np.where(wide > 0, np.minimum(zraw, 1.0), zraw)
zraw = np.where(wide2 > 0, np.minimum(zraw, 0.9), zraw)


def gsmooth(x, sigma):
    r = int(3 * sigma)
    k = np.exp(-0.5 * (np.arange(-r, r + 1) / sigma) ** 2); k /= k.sum()
    return np.convolve(np.pad(x, r, mode="edge"), k, mode="valid")


Z, PCX, PCY, WIDE, WIDE2 = gsmooth(zraw, 6), gsmooth(pcx, 1.5), gsmooth(pcy, 1.5), gsmooth(wide, 6), gsmooth(wide2, 6)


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


caps = {n: load_rgba(os.path.join(CAPDIR, n + ".png")) for n in plan3.CAPTIONS if os.path.exists(os.path.join(CAPDIR, n + ".png"))}
tags = {i: load_rgba(os.path.join(CAPDIR, f"tag{i}.png")) for i in range(len(plan3.CHAPTERS)) if os.path.exists(os.path.join(CAPDIR, f"tag{i}.png"))}
labels = {c[0]: load_rgba(os.path.join(LBLDIR, c[0] + ".png")) for c in plan3.CALLOUTS if os.path.exists(os.path.join(LBLDIR, c[0] + ".png"))}
urlpill = load_rgba(os.path.join(LBLDIR, "urlpill.png")) if os.path.exists(os.path.join(LBLDIR, "urlpill.png")) else None
icon = cv2.resize(load_rgba(ICON), (220, 220), interpolation=cv2.INTER_AREA)

# which caption shows when: each captioned scene from its start to the next captioned scene's start
cap_spans = []
captioned = [n for n in plan3.ORDER if n in plan3.CAPTIONS and n in scenes]
for i, n in enumerate(captioned):
    t0 = scenes[n]
    t1 = scenes[captioned[i + 1]] if i + 1 < len(captioned) else DUR
    cap_spans.append((n, t0, t1))
chap_spans = []
for i, (first, tag, ca, cb) in enumerate(plan3.CHAPTERS):
    t0 = 0.0 if i == 0 else scenes.get(first, 0.0)
    t1 = scenes.get(plan3.CHAPTERS[i + 1][0], DUR) if i + 1 < len(plan3.CHAPTERS) else DUR + 99
    chap_spans.append((i, t0, t1, np.array(ca, np.float32), np.array(cb, np.float32)))


def chapter_colors(t):
    for j, (i, t0, t1, a, b) in enumerate(chap_spans):
        if t0 <= t < t1:
            if j > 0 and t - t0 < 1.4:
                k = ease_in_out((t - t0) / 1.4)
                pa, pb = chap_spans[j - 1][3], chap_spans[j - 1][4]
                return pa * (1 - k) + a * k, pb * (1 - k) + b * k, i
            return a, b, i
    return chap_spans[-1][3], chap_spans[-1][4], len(chap_spans) - 1


bw, bh = 320, 180
yy, xx = np.mgrid[0:bh, 0:bw].astype(np.float32)
base = np.zeros((bh, bw, 3), np.float32)
base[:] = np.array([16, 11, 10], np.float32) + (yy / bh)[..., None] * np.array([12, 8, 6], np.float32)


def background(t):
    a, b, _ = chapter_colors(t)
    c1 = (bw * (0.22 + 0.06 * math.sin(t * 0.3)), bh * (0.45 + 0.08 * math.cos(t * 0.25)))
    c2 = (bw * (0.80 + 0.05 * math.cos(t * 0.27)), bh * (0.60 + 0.07 * math.sin(t * 0.22)))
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
def draw_callout(img, c, T, tf, isl_box):
    cid, scene, d0, d1, anchor, side, _ = c
    if scene not in scenes or cid not in labels:
        return
    t0, t1 = scenes[scene] + d0, scenes[scene] + d1
    if not (t0 <= T <= t1):
        return
    u, v = T - t0, t1 - T
    fade = min(1.0, v / 0.25)
    Zk, tx, ty, px, py, offx = tf
    ax = tx + Zk * ((px + anchor[0]) * S - offx)
    ay = ty + Zk * (py + anchor[1]) * S
    lab = labels[cid]
    lh, lw = lab.shape[:2]
    isl_l, isl_t, isl_r, isl_b = isl_box
    if side == "up":
        cy = isl_t - 58
    elif side == "down":
        cy = isl_b + 58
    else:
        cy = ay
    if side == "left":
        cx = isl_l - lw / 2 - 40
    elif side == "right":
        cx = isl_r + lw / 2 + 40
    else:
        cx = ax
    cx = min(max(cx, lw / 2 + 24), W - lw / 2 - 24)
    cy = min(max(cy, lh / 2 + 24), H - lh / 2 - 24)
    ex_src = cx + (lw / 2 if ax > cx + lw / 2 else -lw / 2 if ax < cx - lw / 2 else 0)
    ey_src = cy + (lh / 2 if (ay > cy + lh / 2 and abs(ax - cx) <= lw / 2) else -lh / 2 if (ay < cy - lh / 2 and abs(ax - cx) <= lw / 2) else 0)
    grow = ease_out((u - 0.05) / 0.3)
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
    pop = ease_back(u / 0.28)
    ring = 14 + 4 * math.sin(u * 2 * math.pi * 1.4)
    ring_a = np.zeros_like(ov)
    cv2.circle(ring_a, (int((ax - x0) * 16), int((ay - y0) * 16)), int(ring * pop * 16), 255, 2, cv2.LINE_AA, sh)
    cv2.circle(ov, (int((ax - x0) * 16), int((ay - y0) * 16)), int(6.5 * pop * 16), 255, -1, cv2.LINE_AA, sh)
    m = np.clip((ov.astype(np.float32) / 255 + ring_a.astype(np.float32) / 255 * 0.45)[..., None] * fade, 0, 1)
    glow = cv2.GaussianBlur(m[..., 0], (0, 0), 5)[..., None] * 0.6
    reg = img[y0:y1, x0:x1]
    reg[:] = reg * (1 - np.clip(m + glow * 0.3, 0, 1)) + 255 * m + np.array([255, 235, 210], np.float32) * glow * 0.35
    la = ease_out((u - 0.14) / 0.3) * fade
    if la > 0.01:
        blend_pm(img, lab, cx - lw / 2, cy - lh / 2 + (1 - ease_out((u - 0.14) / 0.3)) * (10 if cy < ay else -10), la)


# ---------------------------------------------------------------- one frame
def render(k):
    T = k / FPS
    img = background(T)
    isl, pill, offx = island_at(T)
    # the opening: the island arrives a touch bigger and settles; the end: it rises and lets the end card in
    e = ease_in_out((T - scenes["end"]) / 1.0)
    zk = Z[k] * (1 + 0.1 * (1 - ease_out(T / 1.2))) * (1 - 0.15 * e)
    cxk = (ISL_CX - 130 * WIDE[k] - 300 * WIDE2[k]) * (1 - e) + (W / 2) * e
    cyk = ISL_CY * (1 - e) + 250 * e
    tx = cxk - zk * (PCX[k] - offx)
    ty = cyk - zk * PCY[k]
    ih, iw = isl.shape[:2]
    X0, Y0, X1, Y1 = int(math.floor(tx)), int(math.floor(ty)), int(math.ceil(tx + zk * iw)), int(math.ceil(ty + zk * ih))
    cx0, cy0, cx1, cy1 = max(0, X0), max(0, Y0), min(W, X1), min(H, Y1)
    if cx1 > cx0 and cy1 > cy0:
        warped = cv2.warpAffine(isl, np.float32([[zk, 0, tx - cx0], [0, zk, ty - cy0]]), (cx1 - cx0, cy1 - cy0), flags=cv2.INTER_LINEAR,
                                borderMode=cv2.BORDER_CONSTANT, borderValue=0)
        a = warped[..., 3:4] / 255
        if WIDE[k] + WIDE2[k] > 0.5:                      # the recording window ends here: let the right edge fade instead of being cut
            edge = tx + zk * iw                # right edge of the island image on the canvas
            xs = np.arange(cx0, cx1, dtype=np.float32)
            a = a * np.clip((edge - xs) / 90.0, 0, 1)[None, :, None]
            warped = warped * np.clip((edge - xs) / 90.0, 0, 1)[None, :, None]
        img[cy0:cy1, cx0:cx1] = img[cy0:cy1, cx0:cx1] * (1 - a) + warped[..., :3]
    pl, pt = tx + zk * (pill[0] * S - offx), ty + zk * pill[1] * S
    isl_box = (pl, pt, pl + zk * pill[2] * S, pt + zk * pill[3] * S)
    # chapter tag and caption on the right
    _, _, ci = chapter_colors(T)
    if ci in tags and e < 1:
        tg = tags[ci]
        tin = ease_out((T - chap_spans[ci][1]) / 0.8)
        blend_pm(img, tg, CAP_R - tg.shape[1], 120 + (1 - tin) * 14, tin * (1 - e))
    for n, c0, c1 in cap_spans:
        if n == "end" or n not in caps:
            continue
        if c0 - 0.01 <= T <= c1 + 0.45:
            kin = ease_out((T - c0 - 0.1) / 0.55)
            kout = 1 - ease_in_out((T - (c1 - 0.05)) / 0.4) if T > c1 - 0.05 else 1
            c = caps[n]
            ox = (1 - kin) * 36 + (1 - kout) * -18
            x = CAP_R - c.shape[1] + ox
            y = CAP_Y - c.shape[0] / 2
            shadow(img, c, x, y, kin * kout, 0.5)
            blend_pm(img, c, x, y, kin * kout)
    # callouts
    tf = (zk, tx, ty, pill[0], pill[1], offx)
    for c in plan3.CALLOUTS:
        draw_callout(img, c, T, tf, isl_box)
    # the end card
    if T >= scenes["end"] and "end" in caps:
        q = ease_back((T - scenes["end"] - 0.15) / 0.6)
        if q > 0:
            sz = max(2, int(icon.shape[0] * (0.7 + 0.3 * q)))
            ic = cv2.resize(icon, (sz, sz), interpolation=cv2.INTER_AREA)
            ia = min(1.0, (T - scenes["end"] - 0.15) / 0.3)
            shadow(img, ic, (W - sz) / 2, 470 - sz / 2, ia, 0.5)
            blend_pm(img, ic, (W - sz) / 2, 470 - sz / 2, ia)
        et = ease_out((T - scenes["end"] - 0.4) / 0.6)
        if et > 0:
            ec = caps["end"]
            shadow(img, ec, (W - ec.shape[1]) / 2, 620 + (1 - et) * 30, et)
            blend_pm(img, ec, (W - ec.shape[1]) / 2, 620 + (1 - et) * 30, et)
        ut = ease_out((T - scenes["end"] - 0.9) / 0.6)
        if ut > 0 and urlpill is not None:
            blend_pm(img, urlpill, (W - urlpill.shape[1]) / 2, 790 + (1 - ut) * 24, ut)
    img *= vig
    img *= min(1.0, T / 0.6) * min(1.0, max(0.0, (DUR - T) / 0.9))
    return np.clip(img, 0, 255).astype(np.uint8)


def write_range(a, b, path):
    writer = imageio_ffmpeg.write_frames(path, (W, H), fps=FPS, codec="libx264", quality=None, macro_block_size=8, pix_fmt_in="rgb24", pix_fmt_out="yuv420p",
                                         ffmpeg_log_level="error", output_params=["-crf", "21", "-preset", "medium", "-g", "60"])
    writer.send(None)
    for k in range(a, b):
        writer.send(np.ascontiguousarray(render(k)[..., ::-1]))
        if (k - a) % 150 == 0:
            print(f"  {path}: {k - a}/{b - a}", flush=True)
    writer.close()


if __name__ == "__main__":
    if os.environ.get("STILLS"):
        times = [float(x) for x in os.environ["STILLS"].split(",")]
        tiles = [cv2.resize(render(int(round(t * FPS))), (640, 360), interpolation=cv2.INTER_AREA) for t in times]
        cols = 3
        rows_ = [np.hstack(tiles[i:i + cols] + [np.zeros_like(tiles[0])] * (cols - len(tiles[i:i + cols]))) for i in range(0, len(tiles), cols)]
        cv2.imwrite(OUT, np.vstack(rows_))
        print("stills", OUT)
        sys.exit(0)
    if os.environ.get("RANGE"):
        a, b = (int(x) for x in os.environ["RANGE"].split(","))
        write_range(a, b, os.environ["PIECE"])
        sys.exit(0)
    # the whole video: split over processes, join with the soundtrack
    parts = int(os.environ.get("PARTS", "6"))
    work = os.path.join(os.path.dirname(OUT) or ".", "pieces"); os.makedirs(work, exist_ok=True)
    bounds = [int(round(NOUT * i / parts)) for i in range(parts + 1)]
    procs = []
    for i in range(parts):
        env = dict(os.environ, RANGE=f"{bounds[i]},{bounds[i + 1]}", PIECE=os.path.join(work, f"p{i}.mp4"))
        procs.append(subprocess.Popen([sys.executable, __file__] + sys.argv[1:8], env=env))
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
