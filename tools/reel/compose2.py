"""The promo reel, 1080x1920 at 60 fps, from the island's own recorded frames.

- Every video frame is built for its exact moment: the island recorder stamps each capture with the time WPF drew it, and a frame that
  falls between two captures blends them by time, so motion stays smooth even where a capture came a little late.
- The island sits in the middle of the screen. The camera follows the pill's centre (smoothed) and zooms so every card fills the width
  (small ones a little bigger, the widest ones never cut off).
- Callouts point at the details on the island and on the keyboard, pinned to the pill as it moves.
- The keyboard at the bottom shows exactly the colours the island's light show produced at that moment (a 16 x 5 grid).
"""
import bisect, csv, math, os, sys, zlib
from collections import OrderedDict
import cv2
import numpy as np
import imageio_ffmpeg

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from labels import CALLOUTS

FR, TXT, LBL, ICON, WAV, OUT = sys.argv[1:7]
W, H, FPS, S = 1080, 1920, 60, 2.5
DUR = 39.5
NOUT = int(round(DUR * FPS))
CY = 940                      # where the pill's centre sits: the middle of the screen
END_T = 36.1
KX, KY, KW, KH = 110, 1470, 860, 250

# ---------------------------------------------------------------- the recording
rows = list(csv.reader(open(os.path.join(FR, "frames.csv"), newline="")))[1:]
cap_t = np.array([float(r[1]) for r in rows])
pills = []
last = (0.0, 4.0, 196.0, 34.0)
for r in rows:
    if r[2]:
        last = tuple(float(v) for v in r[2:6])
    pills.append(last)
cap_pill = np.array(pills)


def parse_leds(s):
    cols = [c for c in s.split(" ") if c.startswith("#")]
    if not cols:
        return None
    return np.array([[int(c[5:7], 16), int(c[3:5], 16), int(c[1:3], 16)] for c in cols], np.float32)   # BGR


cap_led = [parse_leds(r[6]) if len(r) > 6 else None for r in rows]

_cache = OrderedDict()


def frame(i):
    if i in _cache:
        _cache.move_to_end(i)
        return _cache[i]
    raw = zlib.decompress(open(os.path.join(FR, f"f{i:05d}.bgra.z"), "rb").read())
    w, h = np.frombuffer(raw[:8], np.int32)
    im = np.frombuffer(raw[8:8 + int(w) * int(h) * 4], np.uint8).reshape(int(h), int(w), 4)
    _cache[i] = im
    if len(_cache) > 4:
        _cache.popitem(last=False)
    return im


def bracket(T):
    j = bisect.bisect_right(cap_t, T) - 1
    j = max(0, min(j, len(cap_t) - 2))
    a, b = j, j + 1
    w = (T - cap_t[a]) / max(1e-6, cap_t[b] - cap_t[a])
    return a, b, float(np.clip(w, 0, 1))


_motion = {}


def motion(a, b):
    """How much the island changed between two captures (0..255, on a small copy): fast moves aren't blended (no ghosts)."""
    key = (a, b)
    if key not in _motion:
        A, B = frame(a), frame(b)
        h = min(A.shape[0], B.shape[0]); w = min(A.shape[1], B.shape[1])
        sa = cv2.resize(A[:h, :w], (w // 8, h // 8), interpolation=cv2.INTER_AREA).astype(np.float32)
        sb = cv2.resize(B[:h, :w], (w // 8, h // 8), interpolation=cv2.INTER_AREA).astype(np.float32)
        _motion[key] = float(np.abs(sa - sb).max(axis=2).mean() * 8 + np.abs(sa - sb).max())   # mean change, plus any sharp jump
    return _motion[key]


def island_at(T):
    """Premultiplied float image of the island at time T and the pill rect (1x units). A moment between two captures blends them by
    time when the change between them is small (smooth), or takes the nearer one when something moves fast (sharp, no ghost)."""
    a, b, w = bracket(T)
    if w < 0.12 or w > 0.88 or motion(a, b) > 200:
        k = a if w < 0.5 else b
        return frame(k).astype(np.float32), cap_pill[k]
    A, B = frame(a), frame(b)
    h = max(A.shape[0], B.shape[0]); wd = max(A.shape[1], B.shape[1])
    out = np.zeros((h, wd, 4), np.float32)
    out[:A.shape[0], :A.shape[1]] += A.astype(np.float32) * (1 - w)
    out[:B.shape[0], :B.shape[1]] += B.astype(np.float32) * w
    return out, cap_pill[a] * (1 - w) + cap_pill[b] * w


def leds_at(T):
    a, b, w = bracket(T)
    A, B = cap_led[a], cap_led[b]
    if A is None or B is None or len(A) != len(B):
        return A if w < 0.5 else B
    return A * (1 - w) + B * w


# ---------------------------------------------------------------- the camera: smooth centre and zoom per video frame
Ts = np.arange(NOUT) / FPS
P = np.zeros((NOUT, 4))
for k, T in enumerate(Ts):
    a, b, w = bracket(T)
    P[k] = cap_pill[a] * (1 - w) + cap_pill[b] * w
pcx = (P[:, 0] + P[:, 2] / 2) * S
pcy = (P[:, 1] + P[:, 3] / 2) * S
zraw = np.minimum.reduce([np.full(NOUT, 1.2), 0.92 * W / (P[:, 2] * S), 560 / (P[:, 3] * S)])


def gsmooth(x, sigma):
    r = int(3 * sigma)
    k = np.exp(-0.5 * (np.arange(-r, r + 1) / sigma) ** 2); k /= k.sum()
    return np.convolve(np.pad(x, r, mode="edge"), k, mode="valid")


Z = gsmooth(zraw, 9)
PCX = gsmooth(pcx, 3)
PCY = gsmooth(pcy, 3)


def ease_out(x):
    x = min(max(x, 0.0), 1.0)
    return 1 - (1 - x) ** 3


def ease_in_out(x):
    x = min(max(x, 0.0), 1.0)
    return x * x * (3 - 2 * x)


def ease_back(x):
    x = min(max(x, 0.0), 1.0)
    c = 1.7
    return 1 + (c + 1) * (x - 1) ** 3 + c * (x - 1) ** 2


# ---------------------------------------------------------------- assets
def load_rgba(path):
    im = cv2.imread(path, cv2.IMREAD_UNCHANGED).astype(np.float32)
    if im.shape[2] == 3:
        im = np.dstack([im, np.full(im.shape[:2], 255, np.float32)])
    im[..., :3] *= im[..., 3:4] / 255        # premultiply (PNGs are straight alpha)
    return im


caps = {n: load_rgba(os.path.join(TXT, n + ".png")) for n in ["c1", "c2", "c3", "c3b", "c3c", "c3d", "c4", "c5", "c6", "end"]}
labels = {c[0]: load_rgba(os.path.join(LBL, c[0] + ".png")) for c in CALLOUTS}
icon = load_rgba(ICON)
icon = cv2.resize(icon, (200, 200), interpolation=cv2.INTER_AREA)

SCENES = [
    (0.0, 3.5, (120, 40, 210), (216, 43, 75)),
    (3.5, 7.5, (216, 43, 75), (120, 45, 255)),
    (7.5, 12.0, (40, 184, 255), (68, 0, 165)),
    (12.0, 15.5, (10, 214, 255), (28, 28, 255)),
    (15.5, 19.5, (230, 230, 230), (28, 184, 255)),
    (19.5, 22.5, (28, 184, 255), (68, 0, 165)),
    (22.5, 26.0, (88, 209, 48), (60, 90, 30)),
    (26.0, 32.0, (48, 59, 255), (0, 120, 255)),
    (32.0, 36.0, (255, 132, 10), (250, 200, 90)),
    (36.0, 99, (166, 207, 227), (120, 60, 150)),
]
CAP_TIMES = {"c1": (0.15, 3.3), "c2": (3.65, 7.3), "c3": (7.65, 11.8), "c3b": (12.05, 15.3), "c3c": (15.55, 19.3), "c3d": (19.55, 22.3),
             "c4": (22.65, 25.8), "c5": (26.05, 31.8), "c6": (32.05, 35.8)}


def scene_colors(t):
    for i, s in enumerate(SCENES):
        if s[0] <= t < s[1]:
            a, b = np.array(s[2], np.float32), np.array(s[3], np.float32)
            if i > 0 and t - s[0] < 1.0:
                k = ease_in_out((t - s[0]) / 1.0)
                p = SCENES[i - 1]
                a = np.array(p[2], np.float32) * (1 - k) + a * k
                b = np.array(p[3], np.float32) * (1 - k) + b * k
            return a, b
    return np.array(SCENES[-1][2], np.float32), np.array(SCENES[-1][3], np.float32)


bw, bh = 270, 480
yy, xx = np.mgrid[0:bh, 0:bw].astype(np.float32)
base = np.zeros((bh, bw, 3), np.float32)
base[:] = np.array([16, 10, 10], np.float32) + (yy / bh)[..., None] * np.array([14, 8, 6], np.float32)


def background(t):
    a, b = scene_colors(t)
    c1 = (bw * (0.28 + 0.1 * math.sin(t * 0.5)), bh * (0.30 + 0.05 * math.cos(t * 0.4)))
    c2 = (bw * (0.76 + 0.08 * math.cos(t * 0.45)), bh * (0.62 + 0.06 * math.sin(t * 0.35)))
    g1 = np.exp(-(((xx - c1[0]) / (bw * 0.55)) ** 2 + ((yy - c1[1]) / (bh * 0.3)) ** 2))
    g2 = np.exp(-(((xx - c2[0]) / (bw * 0.5)) ** 2 + ((yy - c2[1]) / (bh * 0.28)) ** 2))
    img = base + g1[..., None] * a * 0.26 + g2[..., None] * b * 0.2
    return cv2.resize(img, (W, H), interpolation=cv2.INTER_CUBIC)


vy, vx = np.mgrid[0:H, 0:W].astype(np.float32)
vig = np.clip(1 - 0.35 * (((vx - W / 2) / (W * 0.75)) ** 2 + ((vy - H / 2) / (H * 0.7)) ** 2), 0.55, 1)[..., None]


def blend_pm(img, src, x, y, opacity=1.0):
    """Premultiplied source at a sub-pixel position (x, y)."""
    h, w = src.shape[:2]
    x0, y0 = int(math.floor(x)), int(math.floor(y))
    fx, fy = x - x0, y - y0
    if abs(fx) > 1e-3 or abs(fy) > 1e-3:
        M = np.float32([[1, 0, fx], [0, 1, fy]])
        src = cv2.warpAffine(src, M, (w + 1, h + 1), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT, borderValue=0)
        h, w = src.shape[:2]
    X0, Y0, X1, Y1 = max(0, x0), max(0, y0), min(W, x0 + w), min(H, y0 + h)
    if X1 <= X0 or Y1 <= Y0:
        return
    s = src[Y0 - y0:Y1 - y0, X0 - x0:X1 - x0]
    a = s[..., 3:4] / 255 * opacity
    img[Y0:Y1, X0:X1] = img[Y0:Y1, X0:X1] * (1 - a) + s[..., :3] * opacity


def shadow(img, src, x, y, opacity, strength=0.65):
    a = cv2.GaussianBlur(src[..., 3], (0, 0), 10) / 255 * strength * opacity
    h, w = a.shape
    X0, Y0, X1, Y1 = max(0, int(x)), max(0, int(y) + 6), min(W, int(x) + w), min(H, int(y) + 6 + h)
    if X1 > X0 and Y1 > Y0:
        img[Y0:Y1, X0:X1] *= (1 - a[Y0 - int(y) - 6:Y1 - int(y) - 6, X0 - int(x):X1 - int(x)])[..., None]


# ---------------------------------------------------------------- keyboard
def rrect_mask(w, h, r):
    m = np.zeros((h, w), np.uint8)
    cv2.rectangle(m, (r, 0), (w - r, h), 255, -1); cv2.rectangle(m, (0, r), (w, h - r), 255, -1)
    for cx, cy in ((r, r), (w - r, r), (r, h - r), (w - r, h - r)):
        cv2.circle(m, (cx, cy), r, 255, -1, cv2.LINE_AA)
    return m.astype(np.float32) / 255


body = rrect_mask(KW, KH, 26)
keys = np.zeros((KH, KW), np.float32)
pad, gap = 22, 7
kh = (KH - 2 * pad - gap * 4) / 5
for r, n in enumerate([14, 14, 13, 12, 9]):
    y0 = pad + r * (kh + gap)
    if r == 4:
        widths = [1, 1, 1, 6, 1, 1, 1]
    else:
        widths = [1] * n
        if r == 2: widths[0] = 1.6; widths[-1] = 1.9
        if r == 3: widths[0] = 2.2; widths[-1] = 2.6
        if r == 1: widths[0] = 1.4; widths[-1] = 1.4
        if r == 0: widths[-1] = 1.8
    unit = (KW - 2 * pad - gap * (len(widths) - 1)) / sum(widths)
    x0 = pad
    for wk in widths:
        w = unit * wk
        m = rrect_mask(int(w), int(kh), 7)
        ys, xs = int(y0), int(x0)
        keys[ys:ys + m.shape[0], xs:xs + m.shape[1]] = np.maximum(keys[ys:ys + m.shape[0], xs:xs + m.shape[1]], m)
        x0 += w + gap
key_top = np.linspace(1.0, 0.82, KH, dtype=np.float32)[:, None]


def led_field(c):
    if c is None or len(c) == 0:
        return np.zeros((KH, KW, 3), np.float32)
    if len(c) == 80:
        return cv2.resize(c.reshape(5, 16, 3), (KW, KH), interpolation=cv2.INTER_LINEAR)
    xs = np.linspace(0, len(c) - 1, KW)
    row = np.stack([np.interp(xs, np.arange(len(c)), c[:, k]) for k in range(3)], axis=1).astype(np.float32)
    return np.repeat(row[None], KH, axis=0)


def draw_keyboard(img, c, alpha):
    field = led_field(c)
    M = 100
    glow = np.zeros((KH + 2 * M, KW + 2 * M, 3), np.float32)
    glow[M:M + KH, M:M + KW] = field * body[..., None]
    glow = cv2.resize(cv2.GaussianBlur(cv2.resize(glow, None, fx=0.25, fy=0.25), (0, 0), 10), (KW + 2 * M, KH + 2 * M))
    gy0, gx0 = KY - M + 30, KX - M
    reg = img[gy0:gy0 + KH + 2 * M, gx0:gx0 + KW + 2 * M]
    reg += glow[:reg.shape[0], :reg.shape[1]] * 0.95 * alpha
    sub = img[KY:KY + KH, KX:KX + KW]
    plate = np.array([22, 19, 18], np.float32) + field * 0.85
    capc = np.array([34, 30, 29], np.float32) * key_top[..., None] + field * 0.32
    kb = plate * (1 - keys[..., None]) + capc * keys[..., None]
    kb = kb + np.clip(1 - np.abs(np.arange(KH, dtype=np.float32) - 1.5) / 2, 0, 1)[:, None, None] * 40
    a = body[..., None] * alpha
    sub[:] = sub * (1 - a) + kb * a


# ---------------------------------------------------------------- callouts
def draw_callout(img, c, T, tf, isl_top, isl_bottom):
    cid, t0, t1, target, anchor, side, _ = c
    if not (t0 <= T <= t1):
        return
    u, v = T - t0, t1 - T
    fade = min(1.0, v / 0.25)
    if target == "pill":
        Zk, tx, ty, px, py = tf
        ax = tx + Zk * (px + anchor[0]) * S
        ay = ty + Zk * (py + anchor[1]) * S
    else:
        ax, ay = KX + anchor[0] * KW, KY + anchor[1] * KH
    lab = labels[cid]
    lh, lw = lab.shape[:2]
    if target == "kb":
        cy = KY - 74
    elif side == "up":
        cy = isl_top - 74
    else:
        cy = isl_bottom + 74
    cx = min(max(ax, lw / 2 + 36), W - lw / 2 - 36)
    edge_y = cy + lh / 2 if cy < ay else cy - lh / 2
    # the line grows out of the dot towards the label
    grow = ease_out((u - 0.06) / 0.3)
    ex, ey = ax + (cx - ax) * grow, ay + (edge_y - ay) * grow
    x0, x1 = int(min(ax, ex, cx - lw / 2)) - 30, int(max(ax, ex, cx + lw / 2)) + 30
    y0, y1 = int(min(ay, ey, cy - lh / 2)) - 30, int(max(ay, ey, cy + lh / 2)) + 30
    x0, y0, x1, y1 = max(0, x0), max(0, y0), min(W, x1), min(H, y1)
    ov = np.zeros((y1 - y0, x1 - x0), np.uint8)
    sh = 4
    if grow > 0.02:
        cv2.line(ov, (int((ax - x0) * 16), int((ay - y0) * 16)), (int((ex - x0) * 16), int((ey - y0) * 16)), 200, 2, cv2.LINE_AA, sh)
    pop = ease_back(u / 0.28)
    ring = 15 + 5 * math.sin(u * 2 * math.pi * 1.4)
    ring_a = np.zeros_like(ov)
    cv2.circle(ring_a, (int((ax - x0) * 16), int((ay - y0) * 16)), int(ring * pop * 16), 255, 2, cv2.LINE_AA, sh)
    cv2.circle(ov, (int((ax - x0) * 16), int((ay - y0) * 16)), int(7 * pop * 16), 255, -1, cv2.LINE_AA, sh)
    m = (ov.astype(np.float32) / 255 + ring_a.astype(np.float32) / 255 * 0.45)[..., None] * fade
    m = np.clip(m, 0, 1)
    glow = cv2.GaussianBlur(m[..., 0], (0, 0), 5)[..., None] * 0.6
    reg = img[y0:y1, x0:x1]
    reg[:] = reg * (1 - np.clip(m + glow * 0.3, 0, 1)) + 255 * m + np.array([255, 235, 210], np.float32) * glow * 0.35
    # the label
    la = ease_out((u - 0.14) / 0.3) * fade
    if la > 0.01:
        slide = (1 - ease_out((u - 0.14) / 0.3)) * (12 if cy < ay else -12)
        blend_pm(img, lab, cx - lw / 2, cy - lh / 2 + slide, la)


# ---------------------------------------------------------------- render
def render(k):
    T = k / FPS
    img = background(T)
    isl, pill = island_at(T)
    # the end: the island rises to make room for the name, and settles to its plain size
    e = ease_in_out((T - END_T) / 0.9)
    zk = Z[k] * (1 - e) + 1.05 * e
    cyk = CY * (1 - e) + 600 * e
    # the opening: the island arrives a touch bigger and settles
    zk *= 1 + 0.12 * (1 - ease_out(T / 1.1))
    tx = W / 2 - zk * PCX[k]
    ty = cyk - zk * PCY[k]
    ih, iw = isl.shape[:2]
    X0, Y0 = int(math.floor(tx)), int(math.floor(ty))
    X1, Y1 = int(math.ceil(tx + zk * iw)), int(math.ceil(ty + zk * ih))
    cx0, cy0, cx1, cy1 = max(0, X0), max(0, Y0), min(W, X1), min(H, Y1)
    if cx1 > cx0 and cy1 > cy0:
        Mx = np.float32([[zk, 0, tx - cx0], [0, zk, ty - cy0]])
        warped = cv2.warpAffine(isl, Mx, (cx1 - cx0, cy1 - cy0), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT, borderValue=0)
        op = 1 - 0.15 * e
        a = warped[..., 3:4] / 255 * op
        img[cy0:cy1, cx0:cx1] = img[cy0:cy1, cx0:cx1] * (1 - a) + warped[..., :3] * op
    isl_top = ty + zk * pill[1] * S
    isl_bottom = ty + zk * (pill[1] + pill[3]) * S
    # captions at the top
    for n, (c0, c1) in CAP_TIMES.items():
        if c0 <= T <= c1 + 0.35:
            kin = ease_out((T - c0) / 0.45)
            kout = 1 - ease_in_out((T - c1) / 0.35) if T > c1 else 1
            c = caps[n]
            dy = (1 - kin) * 28 - (1 - kout) * 18
            shadow(img, c, (W - c.shape[1]) / 2, 400 - c.shape[0] / 2 + dy, kin * kout)
            blend_pm(img, c, (W - c.shape[1]) / 2, 400 - c.shape[0] / 2 + dy, kin * kout)
    # the keyboard and its lights
    draw_keyboard(img, leds_at(T), 1 - 0.65 * e)
    # callouts on the details
    tf = (zk, tx, ty, pill[0], pill[1])
    for c in CALLOUTS:
        draw_callout(img, c, T, tf, isl_top, isl_bottom)
    # the end card
    if T >= END_T:
        q = ease_back((T - END_T - 0.15) / 0.55)
        if q > 0:
            sz = max(2, int(200 * (0.7 + 0.3 * q)))
            ic = cv2.resize(icon, (sz, sz), interpolation=cv2.INTER_AREA)
            ia = min(1.0, (T - END_T - 0.15) / 0.3)
            shadow(img, ic, (W - sz) / 2, 900 - sz / 2, ia, 0.5)
            blend_pm(img, ic, (W - sz) / 2, 900 - sz / 2, ia)
        et = ease_out((T - END_T - 0.35) / 0.6)
        if et > 0:
            ec = caps["end"]
            shadow(img, ec, (W - ec.shape[1]) / 2, 1030 + (1 - et) * 34, et)
            blend_pm(img, ec, (W - ec.shape[1]) / 2, 1030 + (1 - et) * 34, et)
    img *= vig
    img *= min(1.0, T / 0.3) * min(1.0, max(0.0, (DUR - T) / 0.6))
    return np.clip(img, 0, 255).astype(np.uint8)


if os.environ.get("STILLS"):
    times = [float(x) for x in os.environ["STILLS"].split(",")]
    tiles = [cv2.resize(render(int(round(t * FPS))), (360, 640), interpolation=cv2.INTER_AREA) for t in times]
    rows_ = [np.hstack(tiles[i:i + 5] + [np.zeros_like(tiles[0])] * (5 - len(tiles[i:i + 5]))) for i in range(0, len(tiles), 5)]
    cv2.imwrite(OUT, np.vstack(rows_))
    print("stills", OUT)
    sys.exit(0)

writer = imageio_ffmpeg.write_frames(OUT, (W, H), fps=FPS, codec="libx264", quality=None, macro_block_size=8, pix_fmt_in="rgb24",
                                     pix_fmt_out="yuv420p", audio_path=WAV, audio_codec="aac", ffmpeg_log_level="error",
                                     output_params=["-crf", "18", "-preset", "medium", "-movflags", "+faststart", "-b:a", "192k", "-shortest"])
writer.send(None)
for k in range(NOUT):
    writer.send(np.ascontiguousarray(render(k)[..., ::-1]))
    if k % 300 == 0:
        print("frame", k, "/", NOUT, flush=True)
writer.close()
print("done", OUT)
