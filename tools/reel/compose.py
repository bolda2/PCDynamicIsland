"""Builds the vertical promo reel (1080x1920, 30 fps) from the island's own recorded frames:
an animated background whose colours follow each scene, the island at the top, Arabic captions, an RGB keyboard at the bottom
that shows exactly the colours the island's light show produced for every frame (frames.csv), an end card, and the soundtrack."""
import csv, math, os, sys
import cv2
import numpy as np
import imageio_ffmpeg

FR, TXT, ICON, WAV, OUT = sys.argv[1:6]
W, H, FPS = 1080, 1920, 30
frames = sorted(f for f in os.listdir(FR) if f.startswith("f") and f.endswith(".png"))
NF = len(frames)

# ---------------------------------------------------------------- data
leds = {}
with open(os.path.join(FR, "frames.csv"), newline="") as f:
    for row in csv.reader(f):
        cols = [c for c in row[2].split(" ") if c.startswith("#")] if len(row) > 2 else []
        leds[int(row[0])] = np.array([[int(c[5:7], 16), int(c[3:5], 16), int(c[1:3], 16)] for c in cols], np.float32) if cols else None   # BGR


def load_rgba(path):
    im = cv2.imread(path, cv2.IMREAD_UNCHANGED).astype(np.float32)
    if im.shape[2] == 3:
        im = np.dstack([im, np.full(im.shape[:2], 255, np.float32)])
    return im


caps = {n: load_rgba(os.path.join(TXT, n + ".png")) for n in ["c1", "c2", "c3", "c3b", "c3c", "c3d", "c4", "c5", "c6", "end"]}
icon = load_rgba(ICON)
icon = cv2.resize(icon, (190, 190), interpolation=cv2.INTER_AREA)

# scenes: (start, end, caption, two background colours in BGR)
SCENES = [
    (0.0, 3.5, "c1", (120, 40, 210), (216, 43, 75)),
    (3.5, 7.5, "c2", (216, 43, 75), (120, 45, 255)),
    (7.5, 12.0, "c3", (40, 184, 255), (68, 0, 165)),
    (12.0, 15.5, "c3b", (10, 214, 255), (28, 28, 255)),
    (15.5, 19.5, "c3c", (230, 230, 230), (28, 184, 255)),
    (19.5, 22.5, "c3d", (28, 184, 255), (68, 0, 165)),
    (22.5, 26.0, "c4", (88, 209, 48), (60, 90, 30)),
    (26.0, 32.0, "c5", (48, 59, 255), (0, 120, 255)),
    (32.0, 36.0, "c6", (255, 132, 10), (250, 200, 90)),
    (36.0, 99, "end", (166, 207, 227), (120, 60, 150)),
]
CAP_TIMES = {"c1": (0.15, 3.3), "c2": (3.65, 7.3), "c3": (7.65, 11.8), "c3b": (12.05, 15.3), "c3c": (15.55, 19.3), "c3d": (19.55, 22.3),
             "c4": (22.65, 25.8), "c5": (26.05, 31.8), "c6": (32.05, 35.8)}
END_T = 36.1


def scene_colors(t):
    for i, s in enumerate(SCENES):
        if s[0] <= t < s[1]:
            a, b = np.array(s[3], np.float32), np.array(s[4], np.float32)
            if i > 0 and t - s[0] < 0.6:
                k = (t - s[0]) / 0.6
                p = SCENES[i - 1]
                a = np.array(p[3], np.float32) * (1 - k) + a * k
                b = np.array(p[4], np.float32) * (1 - k) + b * k
            return a, b
    return np.array(SCENES[-1][3], np.float32), np.array(SCENES[-1][4], np.float32)


def ease_out(x):
    x = min(max(x, 0.0), 1.0)
    return 1 - (1 - x) ** 3


# ---------------------------------------------------------------- background (computed small, scaled up)
bw, bh = 270, 480
yy, xx = np.mgrid[0:bh, 0:bw].astype(np.float32)
base = np.zeros((bh, bw, 3), np.float32)
base[:] = np.array([16, 10, 10], np.float32) + (yy / bh)[..., None] * np.array([14, 8, 6], np.float32)


def background(t):
    a, b = scene_colors(t)
    c1 = (bw * (0.28 + 0.1 * math.sin(t * 0.5)), bh * (0.22 + 0.04 * math.cos(t * 0.4)))
    c2 = (bw * (0.78 + 0.08 * math.cos(t * 0.45)), bh * (0.52 + 0.06 * math.sin(t * 0.35)))
    g1 = np.exp(-(((xx - c1[0]) / (bw * 0.55)) ** 2 + ((yy - c1[1]) / (bh * 0.3)) ** 2))
    g2 = np.exp(-(((xx - c2[0]) / (bw * 0.5)) ** 2 + ((yy - c2[1]) / (bh * 0.28)) ** 2))
    img = base + g1[..., None] * a * 0.26 + g2[..., None] * b * 0.2
    return cv2.resize(img, (W, H), interpolation=cv2.INTER_CUBIC)


# vignette
vy, vx = np.mgrid[0:H, 0:W].astype(np.float32)
vig = 1 - 0.35 * (((vx - W / 2) / (W * 0.75)) ** 2 + ((vy - H / 2) / (H * 0.7)) ** 2)
vig = np.clip(vig, 0.55, 1)[..., None]

# ---------------------------------------------------------------- keyboard
KX, KY, KW, KH = 110, 1405, 860, 250


def rrect_mask(w, h, r):
    m = np.zeros((h, w), np.uint8)
    cv2.rectangle(m, (r, 0), (w - r, h), 255, -1); cv2.rectangle(m, (0, r), (w, h - r), 255, -1)
    for cx, cy in ((r, r), (w - r, r), (r, h - r), (w - r, h - r)):
        cv2.circle(m, (cx, cy), r, 255, -1, cv2.LINE_AA)
    return m.astype(np.float32) / 255


body = rrect_mask(KW, KH, 26)
keys = np.zeros((KH, KW), np.float32)
rows = [14, 14, 13, 12, 9]
pad, gap = 22, 7
kh = (KH - 2 * pad - gap * 4) / 5
for r, n in enumerate(rows):
    y0 = pad + r * (kh + gap)
    if r == 4:   # bottom row with a space bar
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
        keys[int(y0):int(y0) + m.shape[0], int(x0):int(x0) + m.shape[1]] = np.maximum(keys[int(y0):int(y0) + m.shape[0], int(x0):int(x0) + m.shape[1]], m)
        x0 += w + gap
key_top = np.linspace(1.0, 0.82, KH, dtype=np.float32)[:, None]     # keycaps lit a bit from above


def led_field(frame_idx, bright=1.0):
    c = leds.get(frame_idx)
    if c is None or len(c) == 0:
        return np.zeros((KH, KW, 3), np.float32)
    if len(c) == 80:
        # the light show's 16 x 5 grid, spread over the keys (row by row, top first)
        grid = c.reshape(5, 16, 3)
        return cv2.resize(grid, (KW, KH), interpolation=cv2.INTER_LINEAR) * bright
    xs = np.linspace(0, len(c) - 1, KW)
    row = np.stack([np.interp(xs, np.arange(len(c)), c[:, k]) for k in range(3)], axis=1).astype(np.float32)
    return np.repeat(row[None, :, :], KH, axis=0) * bright


def draw_keyboard(img, fi, alpha):
    field = led_field(fi)
    # light on the desk under and around the keyboard
    M = 100
    glow = np.zeros((KH + 2 * M, KW + 2 * M, 3), np.float32)
    glow[M:M + KH, M:M + KW] = field * body[..., None]
    glow = cv2.GaussianBlur(cv2.resize(glow, None, fx=0.25, fy=0.25), (0, 0), 10)
    glow = cv2.resize(glow, (KW + 2 * M, KH + 2 * M))
    gy0, gx0 = KY - M + 30, KX - M
    region = img[gy0:gy0 + KH + 2 * M, gx0:gx0 + KW + 2 * M]
    region += glow[: region.shape[0], : region.shape[1]] * 0.95 * alpha
    # the keyboard: dark body, light between the keys, keycaps tinted by the light under them
    sub = img[KY:KY + KH, KX:KX + KW]
    plate = np.array([22, 19, 18], np.float32) + field * 0.85
    caps_col = np.array([34, 30, 29], np.float32) * key_top[..., None] + field * 0.32
    kb = plate * (1 - keys[..., None]) + caps_col * keys[..., None]
    edge = np.clip(1 - np.abs(np.arange(KH, dtype=np.float32) - 1.5) / 2, 0, 1)[:, None, None] * 40
    kb = kb + edge
    a = body[..., None] * alpha
    sub[:] = sub * (1 - a) + kb * a


# ---------------------------------------------------------------- compositing helpers
def over(img, rgba, x, y, opacity=1.0, shadow=0.0):
    h, w = rgba.shape[:2]
    x0, y0 = max(0, x), max(0, y)
    x1, y1 = min(W, x + w), min(H, y + h)
    if x1 <= x0 or y1 <= y0:
        return
    src = rgba[y0 - y:y1 - y, x0 - x:x1 - x]
    a = src[..., 3:4] / 255 * opacity
    if shadow > 0:
        sh = cv2.GaussianBlur(src[..., 3], (0, 0), 10)[..., None] / 255 * shadow * opacity
        ys = min(y1 + 6, H) - (y0 + 6)
        if ys > 0:
            img[y0 + 6:y0 + 6 + ys, x0:x1] *= (1 - sh[:ys])
    img[y0:y1, x0:x1] = img[y0:y1, x0:x1] * (1 - a) + src[..., :3] * a


def over_pm(img, rgba_pm, x, y, opacity=1.0):
    """Blends a premultiplied RGBA image (resized cleanly, no dark fringes)."""
    h, w = rgba_pm.shape[:2]
    x0, y0 = max(0, x), max(0, y)
    x1, y1 = min(W, x + w), min(H, y + h)
    if x1 <= x0 or y1 <= y0:
        return
    src = rgba_pm[y0 - y:y1 - y, x0 - x:x1 - x]
    a = src[..., 3:4] / 255 * opacity
    img[y0:y1, x0:x1] = img[y0:y1, x0:x1] * (1 - a) + src[..., :3] * opacity


def caption(img, name, t):
    t0, t1 = CAP_TIMES[name]
    if not (t0 <= t <= t1 + 0.3):
        return
    k_in = ease_out((t - t0) / 0.4)
    k_out = 1 - min(1, max(0, (t - t1) / 0.3))
    op = k_in * k_out
    dy = int((1 - k_in) * 40)
    c = caps[name]
    over(img, c, (W - c.shape[1]) // 2, 1010 - c.shape[0] // 2 + dy, op, shadow=0.7)


# ---------------------------------------------------------------- render
writer = imageio_ffmpeg.write_frames(OUT, (W, H), fps=FPS, codec="libx264", quality=None, macro_block_size=8, pix_fmt_in="rgb24", pix_fmt_out="yuv420p",
                                     audio_path=WAV, audio_codec="aac", ffmpeg_log_level="error",
                                     output_params=["-crf", "18", "-preset", "medium", "-movflags", "+faststart", "-b:a", "192k", "-shortest"])
writer.send(None)
for i in range(NF):
    t = i / FPS
    img = background(t)
    isl = load_rgba(os.path.join(FR, frames[i]))
    isl[..., :3] *= isl[..., 3:4] / 255                  # premultiply before resizing
    # recorded at 2.9x: shown at 2.5x so the widest card fits; the opening comes in a little bigger and settles
    s = (2.5 / 2.9) * (1 + 0.22 * (1 - ease_out(t / 1.0)))
    isl = cv2.resize(isl, None, fx=s, fy=s, interpolation=cv2.INTER_AREA if s < 1 else cv2.INTER_CUBIC)
    iy = 150
    # the end card lifts the island a little and dims it
    end_k = ease_out((t - END_T) / 0.7)
    over_pm(img, isl, (W - isl.shape[1]) // 2, iy - int(40 * end_k), 1 - 0.25 * end_k)
    for n in CAP_TIMES:
        caption(img, n, t)
    kb_alpha = 1 - 0.65 * end_k
    draw_keyboard(img, i, kb_alpha)
    if t >= END_T:
        k = ease_out((t - END_T) / 0.6)
        ic = icon.copy()
        sz = int(190 * (0.85 + 0.15 * k))
        ic = cv2.resize(ic, (sz, sz), interpolation=cv2.INTER_AREA)
        over(img, ic, (W - sz) // 2, 640 - sz // 2 + int((1 - k) * 30), k, shadow=0.5)
        e = caps["end"]
        over(img, e, (W - e.shape[1]) // 2, 780 + int((1 - ease_out((t - END_T - 0.15) / 0.6)) * 40), ease_out((t - END_T - 0.15) / 0.6), shadow=0.6)
    img *= vig
    # fade from and to black
    img *= min(1.0, t / 0.25) * min(1.0, max(0.0, (NF / FPS - t) / 0.5))
    out = np.clip(img, 0, 255).astype(np.uint8)
    writer.send(np.ascontiguousarray(out[..., ::-1]))
    if i % 90 == 0:
        print("frame", i, "/", NF, flush=True)
writer.close()
print("done", OUT)
