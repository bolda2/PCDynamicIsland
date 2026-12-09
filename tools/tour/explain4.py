# -*- coding: utf-8 -*-
"""The explainers of video 2: animations drawn for the features that live outside the island (the RGB keyboard, the game wheel, the match
room, the quick note box ...). Each is a function (img, u, d): draw into the float32 BGR frame `img` at u seconds into a clip of d seconds.
Text comes from pre-shaped Arabic pills (plan4.TEXTS); digits and Latin labels use OpenCV's own font. Everything is made up: no real data."""
import math
import cv2
import numpy as np

W = H = 0
TX = {}
SX, SY, SW, SH = 100, 150, 880, 790            # the stage: where explainers draw
CX, CY = SX + SW // 2, SY + SH // 2

GOLD, YEL, RED, WHITE, BLUE, GREEN, PINK, CYAN, GREY = (107, 206, 242), (10, 214, 255), (107, 107, 255), (255, 255, 255), (255, 200, 90), (166, 242, 125), (200, 90, 255), (255, 220, 90), (150, 150, 160)


def init(texts, w, h):
    global TX, W, H
    TX, W, H = texts, w, h


def c01(x):
    return min(max(x, 0.0), 1.0)


def eo(x):
    x = c01(x)
    return 1 - (1 - x) ** 3


def eio(x):
    x = c01(x)
    return x * x * (3 - 2 * x)


def eb(x):
    x = c01(x)
    return 1 + 2.7 * (x - 1) ** 3 + 1.7 * (x - 1) ** 2


def mix(a, b, k):
    return tuple(a[i] + (b[i] - a[i]) * k for i in range(3))


# ---------------------------------------------------------------- primitives
_masks = {}


def rr_mask(w, h, r):
    key = (w, h, r)
    if key not in _masks:
        if len(_masks) > 300:
            _masks.clear()
        s = 4
        m = np.zeros((h * s, w * s), np.uint8)
        rs = max(0, int(r * s))
        cv2.rectangle(m, (rs, 0), (w * s - rs - 1, h * s - 1), 255, -1)
        cv2.rectangle(m, (0, rs), (w * s - 1, h * s - rs - 1), 255, -1)
        for cx, cy in ((rs, rs), (w * s - rs - 1, rs), (rs, h * s - rs - 1), (w * s - rs - 1, h * s - rs - 1)):
            cv2.circle(m, (cx, cy), rs, 255, -1)
        _masks[key] = cv2.resize(m, (w, h), interpolation=cv2.INTER_AREA).astype(np.float32) / 255
    return _masks[key]


def paint(img, mask, x, y, color, a):
    h, w = mask.shape[:2]
    X0, Y0, X1, Y1 = max(0, x), max(0, y), min(W, x + w), min(H, y + h)
    if X1 <= X0 or Y1 <= Y0 or a <= 0:
        return
    mm = mask[Y0 - y:Y1 - y, X0 - x:X1 - x, None] * a
    reg = img[Y0:Y1, X0:X1]
    reg[:] = reg * (1 - mm) + np.array(color, np.float32) * mm


def rrect(img, x, y, w, h, r, color, a=1.0, edge=None, ew=2, ea=1.0):
    x, y, w, h = int(round(x)), int(round(y)), int(round(w)), int(round(h))
    if w < 3 or h < 3:
        return
    r = min(r, w // 2, h // 2)
    m = rr_mask(w, h, r)
    if color is not None:
        paint(img, m, x, y, color, a)
    if edge is not None and w > 2 * ew + 2 and h > 2 * ew + 2:
        inner = np.zeros_like(m)
        inner[ew:h - ew, ew:w - ew] = rr_mask(w - 2 * ew, h - 2 * ew, max(0, r - ew))
        paint(img, np.clip(m - inner, 0, 1), x, y, edge, ea)


def _roi(img, x0, y0, x1, y1):
    x0, y0, x1, y1 = max(0, int(x0)), max(0, int(y0)), min(W, int(x1)), min(H, int(y1))
    return (x0, y0, x1, y1) if x1 > x0 and y1 > y0 else None


def circle(img, cx, cy, r, color, a=1.0, thick=-1):
    box = _roi(img, cx - r - 4, cy - r - 4, cx + r + 5, cy + r + 5)
    if not box or r <= 0:
        return
    x0, y0, x1, y1 = box
    ov = np.zeros((y1 - y0, x1 - x0), np.uint8)
    cv2.circle(ov, (int((cx - x0) * 16), int((cy - y0) * 16)), int(r * 16), 255, thick if thick < 0 else max(1, int(thick)), cv2.LINE_AA, 4)
    paint(img, ov.astype(np.float32) / 255, x0, y0, color, a)


def line(img, p0, p1, color, th=2, a=1.0):
    box = _roi(img, min(p0[0], p1[0]) - th - 3, min(p0[1], p1[1]) - th - 3, max(p0[0], p1[0]) + th + 4, max(p0[1], p1[1]) + th + 4)
    if not box:
        return
    x0, y0, x1, y1 = box
    ov = np.zeros((y1 - y0, x1 - x0), np.uint8)
    cv2.line(ov, (int((p0[0] - x0) * 16), int((p0[1] - y0) * 16)), (int((p1[0] - x0) * 16), int((p1[1] - y0) * 16)), 255, max(1, int(th)), cv2.LINE_AA, 4)
    paint(img, ov.astype(np.float32) / 255, x0, y0, color, a)


def poly(img, pts, color, a=1.0, thick=-1):
    xs, ys = [p[0] for p in pts], [p[1] for p in pts]
    box = _roi(img, min(xs) - 4, min(ys) - 4, max(xs) + 5, max(ys) + 5)
    if not box:
        return
    x0, y0, x1, y1 = box
    ov = np.zeros((y1 - y0, x1 - x0), np.uint8)
    arr = np.array([[int((p[0] - x0) * 16), int((p[1] - y0) * 16)] for p in pts], np.int32)
    if thick < 0:
        cv2.fillPoly(ov, [arr], 255, cv2.LINE_AA, 4)
    else:
        cv2.polylines(ov, [arr], False, 255, max(1, int(thick)), cv2.LINE_AA, 4)
    paint(img, ov.astype(np.float32) / 255, x0, y0, color, a)


def arc(img, cx, cy, r, a0, a1, color, th=10, a=1.0):
    box = _roi(img, cx - r - th, cy - r - th, cx + r + th + 1, cy + r + th + 1)
    if not box:
        return
    x0, y0, x1, y1 = box
    ov = np.zeros((y1 - y0, x1 - x0), np.uint8)
    cv2.ellipse(ov, (int((cx - x0) * 16), int((cy - y0) * 16)), (int(r * 16), int(r * 16)), 0, a0, a1, 255, int(th), cv2.LINE_AA, 4)
    paint(img, ov.astype(np.float32) / 255, x0, y0, color, a)


_sprites = {}


def glow(img, cx, cy, r, color, a=1.0):
    r = int(r)
    if r < 2 or a <= 0:
        return
    if r not in _sprites:
        g = np.arange(-r, r + 1, dtype=np.float32)
        _sprites[r] = np.exp(-((g[None, :] ** 2 + g[:, None] ** 2) / (0.42 * r) ** 2))
    sp = _sprites[r]
    x, y = int(cx) - r, int(cy) - r
    X0, Y0, X1, Y1 = max(0, x), max(0, y), min(W, x + sp.shape[1]), min(H, y + sp.shape[0])
    if X1 <= X0 or Y1 <= Y0:
        return
    reg = img[Y0:Y1, X0:X1]
    reg += sp[Y0 - y:Y1 - y, X0 - x:X1 - x, None] * np.array(color, np.float32) * a


def tx(img, key, cx, cy, a=1.0, s=1.0, shadow=True):
    if key not in TX or a <= 0:
        return
    t = TX[key]
    if abs(s - 1.0) > 0.01:
        t = cv2.resize(t, None, fx=s, fy=s, interpolation=cv2.INTER_AREA if s < 1 else cv2.INTER_LINEAR)
    h, w = t.shape[:2]
    x, y = int(round(cx - w / 2)), int(round(cy - h / 2))
    X0, Y0, X1, Y1 = max(0, x), max(0, y), min(W, x + w), min(H, y + h)
    if X1 <= X0 or Y1 <= Y0:
        return
    sub = t[Y0 - y:Y1 - y, X0 - x:X1 - x]
    al = sub[..., 3:4] / 255 * a
    img[Y0:Y1, X0:X1] = img[Y0:Y1, X0:X1] * (1 - al) + sub[..., :3] * a


def num(img, s, cx, cy, scale=1.6, color=WHITE, th=2, a=1.0):
    (tw, th_), _ = cv2.getTextSize(s, cv2.FONT_HERSHEY_DUPLEX, scale, th)
    box = _roi(img, cx - tw / 2 - 8, cy - th_ / 2 - 12, cx + tw / 2 + 8, cy + th_ / 2 + 16)
    if not box or a <= 0:
        return
    x0, y0, x1, y1 = box
    ov = np.zeros((y1 - y0, x1 - x0), np.uint8)
    cv2.putText(ov, s, (int(cx - tw / 2 - x0), int(cy + th_ / 2 - y0)), cv2.FONT_HERSHEY_DUPLEX, scale, 255, th, cv2.LINE_AA)
    paint(img, ov.astype(np.float32) / 255, x0, y0, color, a)


def stage(img, a=1.0, title=None):
    rrect(img, SX, SY, SW, SH, 36, (14, 12, 12), 0.55 * a, edge=(255, 255, 255), ew=2, ea=0.10 * a)


def pop(u, t0, dur=0.3):
    return eb((u - t0) / dur)


# ---------------------------------------------------------------- the RGB keyboard
def _keys():
    unit, gap, kh, vg = 56, 5, 52, 6
    rows = [[1] * 14, [1] * 14, [1] * 14, [1.5] + [1] * 11 + [1.5], [1.5, 1.5, 1.5, 6.5, 1, 1, 1]]
    keys = []
    x_start = CX - (14 * unit + 13 * gap) / 2
    for r, row in enumerate(rows):
        x = x_start
        y = 500 + r * (kh + vg)
        for w in row:
            wpx = w * unit + (w - 1) * gap
            keys.append((x, y, wpx, kh, r))
            x += wpx + gap
    return keys


KEYS = _keys()
KX = np.array([k[0] + k[2] / 2 for k in KEYS], np.float32)
KY = np.array([k[1] + k[3] / 2 for k in KEYS], np.float32)
KR = np.array([k[4] for k in KEYS], np.int32)


def _event(u):
    """The lighting at a moment: per key intensity and colour, and which event it is (0 goal, 1 card, 2 penalty)."""
    n = len(KEYS)
    inten = np.zeros(n, np.float32)
    col = np.zeros((n, 3), np.float32)
    if u < 1.5:                                                       # a goal: gold spreads from the middle, then the whole board flashes
        dist = np.hypot(KX - CX, (KY - 612) * 1.4)
        rr = 1000 * eo(u / 1.05)
        ring = np.exp(-(((dist - rr) / 110) ** 2))
        flash = max(0.0, 1 - abs(u - 1.0) / 0.3)
        inten = np.clip(ring * (1 - eio((u - 0.9) / 0.5)) + flash * 0.9, 0, 1)
        col[:] = np.array(mix(GOLD, WHITE, flash * 0.6), np.float32)
        return inten, col, 0
    if u < 2.8:                                                       # a yellow card rises like the referee's hand, then flashes twice
        v = (u - 1.5) / 0.8
        lit = (4 - KR) <= v * 5
        blink = 1.0 if u < 2.25 else (1.0 if int((u - 2.25) / 0.17) % 2 == 0 else 0.0)
        env = c01((2.8 - u) / 0.25)
        inten = lit.astype(np.float32) * blink * env
        col[:] = np.array(YEL, np.float32)
        return inten, col, 1
    # a penalty: red and white swap sides, quickly
    phase = int((u - 2.8) / 0.2) % 2
    left = KX < CX
    inten = np.where(left == (phase == 0), 1.0, 0.18).astype(np.float32) * c01((u - 2.8) / 0.12)
    col[:] = np.where((left == (phase == 0))[:, None], np.array(RED, np.float32), np.array(WHITE, np.float32))
    return inten, col, 2


def ex_rgb(img, u, d):
    stage(img)
    inten, col, ev = _event(u)
    base = np.array((52, 46, 44), np.float32)
    em = np.zeros((H // 4, W // 4, 3), np.float32)
    for i, (x, y, w, h, r) in enumerate(KEYS):
        k = float(inten[i])
        c = tuple(base * (1 - k) + col[i] * k) if k > 0.01 else tuple(base)
        rrect(img, x, y, w, h, 9, c, 1.0, edge=(255, 255, 255), ew=1, ea=0.12 + 0.3 * k)
        if k > 0.02:
            cv2.circle(em, (int((x + w / 2) / 4), int((y + h / 2) / 4)), max(2, int(w / 9)), tuple(float(v) * k for v in col[i]), -1, cv2.LINE_AA)
    em = cv2.GaussianBlur(em, (0, 0), 6)
    big = cv2.resize(em, (W, H), interpolation=cv2.INTER_LINEAR)
    img[:] = np.minimum(255, img + big * 1.15)
    # the mouse and the PC follow a moment later: the same light, on everything
    ec = np.array(col[0], np.float32) * float(np.max(inten) if len(inten) else 0)
    lag_u = max(0.0, u - 0.18)
    inten2, col2, _ = _event(lag_u)
    k2 = float(np.max(inten2)) * 0.9
    c2 = tuple(col2[0])
    mx, my = 300, 300
    rrect(img, mx - 52, my - 80, 104, 160, 50, (40, 36, 34), 1.0, edge=mix((120, 120, 120), c2, k2), ew=3)
    line(img, (mx, my - 78), (mx, my - 20), mix((120, 120, 120), c2, k2), 3)
    rrect(img, mx - 7, my - 60, 14, 30, 7, mix((90, 90, 90), c2, k2), 1.0)
    glow(img, mx, my, 120, c2, 0.55 * k2)
    px, py = 780, 300
    rrect(img, px - 56, py - 100, 112, 200, 14, (40, 36, 34), 1.0, edge=mix((120, 120, 120), c2, k2), ew=3)
    for j in range(5):
        rrect(img, px - 36, py - 74 + j * 30, 72, 10, 5, mix((70, 66, 64), c2, k2 * (0.55 + 0.45 * math.sin(u * 9 - j))), 1.0)
    circle(img, px + 30, py + 80, 6, mix((90, 90, 90), c2, k2), 1.0)
    glow(img, px, py, 130, c2, 0.5 * k2)
    for a_, (ax, ay) in enumerate(((mx, my + 90), (px, py + 110))):
        pulse = c01(((u * 1.6) % 1.0))
        line(img, (ax, ay), (CX + (ax - CX) * 0.25, 495), mix((90, 90, 90), c2, k2), 2, 0.5)
        circle(img, ax + (CX + (ax - CX) * 0.25 - ax) * pulse, ay + (495 - ay) * pulse, 6, c2, 0.9 * (0.3 + 0.7 * k2))
    tx(img, "t_mouse", mx, my + 130, 0.8, 0.85)
    tx(img, "t_pc", px, py + 150, 0.8, 0.85)
    tx(img, "t_kb", CX, 850, 0.8, 0.9)
    key = ("t_goal", "t_card", "t_pen")[ev]
    t0 = (0.0, 1.5, 2.8)[ev]
    p = pop(u, t0 + 0.05, 0.35)
    if u < 0.3:
        p = pop(u, 0.0, 0.45)
    tx(img, key, CX, 205, 1.0, 0.9 + 0.5 * p)


# ---------------------------------------------------------------- the game wheel
def ex_wheel(img, u, d):
    stage(img)
    n, R = 8, 245
    cols = [(255, 160, 70), (120, 200, 90), (80, 120, 255), (230, 110, 200), (70, 210, 240), (255, 200, 90), (120, 90, 255), (160, 230, 150)]
    appear = eo(u / 0.5)
    sel = 3 + int(c01((u - 0.5) / 1.0) * 4)                             # the light travels round the wheel
    sel = min(sel, 6)
    spin = (1 - appear) * 0.9
    for i in range(n):
        a = -math.pi / 2 + i * 2 * math.pi / n + spin
        x, y = CX + R * appear * math.cos(a), CY + R * appear * math.sin(a)
        on = (i == sel % n) and u > 0.5
        sz = 112 + (22 if on else 0) * (0.5 + 0.5 * math.sin(u * 14)) if on else 112
        rrect(img, x - sz / 2, y - sz / 2, sz, sz, 26, tuple(v * (1.0 if on else 0.55) for v in cols[i]), 0.95 * appear, edge=WHITE, ew=3 if on else 1, ea=0.9 if on else 0.2)
        circle(img, x, y, 20, WHITE, 0.85 * appear * (1 if on else 0.4))
        if on:
            glow(img, x, y, 120, cols[i], 0.6)
    circle(img, CX, CY, 92 * appear, (20, 18, 18), 0.9)
    circle(img, CX, CY, 92 * appear, WHITE, 0.35, 3)
    poly(img, [(CX - 20, CY - 32), (CX - 20, CY + 32), (CX + 36, CY)], WHITE, 0.95 * appear)
    if u > 1.5:                                                           # a click
        k = eo((u - 1.5) / 0.5)
        x, y = CX + R * math.cos(-math.pi / 2 + (sel % n) * 2 * math.pi / n), CY + R * math.sin(-math.pi / 2 + (sel % n) * 2 * math.pi / n)
        circle(img, x, y, 30 + 90 * k, WHITE, 0.8 * (1 - k), 4)


# ---------------------------------------------------------------- the match room
def ex_room(img, u, d):
    stage(img)
    tw, th, gx, gy = 262, 190, 24, 26
    x0, y0 = CX - (3 * tw + 2 * gx) / 2, 330
    scores = [(2, 1), (0, 0), (1, 1), (3, 2), (0, 1), (2, 2)]
    for i in range(6):
        c, r = i % 3, i // 3
        x, y = x0 + c * (tw + gx), y0 + r * (th + gy)
        k = pop(u, 0.12 * i, 0.4)
        sc = scores[i]
        goal = i == 3 and u > 1.0
        flash = max(0.0, 1 - abs(u - 1.12) / 0.5) if i == 3 else 0.0
        a, b = (sc[0], sc[1] - (1 if goal else 0)) if i == 3 else sc
        if goal:
            a = sc[0]
            b = sc[1]
        elif i == 3:
            a, b = sc[0] - 1, sc[1]
        rrect(img, x + tw * (1 - k) / 2, y + th * (1 - k) / 2, tw * k, th * k, 22, mix((46, 42, 40), GOLD, 0.5 * flash), 0.95, edge=mix(WHITE, GOLD, flash), ew=2, ea=0.18 + 0.8 * flash)
        if k > 0.9:
            circle(img, x + 46, y + 70, 24, (255, 190, 120) if i % 2 == 0 else (120, 120, 255), 0.9)
            circle(img, x + tw - 46, y + 70, 24, (200, 230, 240) if i % 2 == 0 else (255, 160, 110), 0.9)
            num(img, f"{a} - {b}", x + tw / 2, y + 78, 1.5, WHITE, 3)
            num(img, f"{20 + i * 13}'", x + tw / 2, y + 140, 0.8, (200, 200, 210), 1)
            if flash > 0:
                glow(img, x + tw / 2, y + 78, 150, GOLD, 0.7 * flash)
    # the second screen frame
    rrect(img, x0 - 18, y0 - 18, 3 * tw + 2 * gx + 36, 2 * th + gy + 36, 30, None, 1.0, edge=(255, 255, 255), ew=3, ea=0.35)


# ---------------------------------------------------------------- the prediction picker
def ex_predict(img, u, d):
    stage(img)
    p = pop(u, 0.0, 0.45)
    w, h = 640, 400
    rrect(img, CX - w / 2 * p, CY - 20 - h / 2 * p, w * p, h * p, 40, (30, 27, 26), 1.0, edge=(255, 255, 255), ew=2, ea=0.2)
    if p < 0.8:
        return
    for j, (cx, lab) in enumerate(((CX - 150, "1"), (CX, "X"), (CX + 150, "2"))):
        on = j == 1 and u > 0.8
        rrect(img, cx - 62, CY - 130, 124, 76, 38, mix((60, 56, 54), GREEN, 0.9) if on else (60, 56, 54), 0.95, edge=WHITE, ew=2, ea=0.5 if on else 0.15)
        num(img, lab, cx, CY - 90, 1.6, WHITE, 3)
    for j, cx in enumerate((CX - 120, CX + 120)):
        val = 2 if j == 0 else 1
        if j == 1 and u > 1.1:
            val = 2
        num(img, str(val), cx, CY + 40, 3.2, WHITE, 6)
        for sgn in (-1, 1):
            poly(img, [(cx - 22, CY + 40 + sgn * 70 + 8 * -sgn), (cx + 22, CY + 40 + sgn * 70 + 8 * -sgn), (cx, CY + 40 + sgn * 70 + 8 * sgn * 1.2)], (210, 210, 220), 0.5)
    num(img, "-", CX, CY + 40, 2.4, (200, 200, 210), 4)
    if u > 1.3:
        k = eb((u - 1.3) / 0.4)
        circle(img, CX, CY + 220, 46 * k, GREEN, 1.0)
        poly(img, [(CX - 20, CY + 222), (CX - 5, CY + 238), (CX + 24, CY + 204)], (20, 40, 20), 1.0, 7)


# ---------------------------------------------------------------- gauges: the doctor, the dashboard, the download
def _ring(img, cx, cy, r, frac, color, label, value):
    arc(img, cx, cy, r, 0, 360, (70, 66, 64), 22, 0.9)
    arc(img, cx, cy, r, -90, -90 + 360 * frac, color, 22, 1.0)
    num(img, value, cx, cy + 4, 1.4, WHITE, 3)
    tx(img, label, cx, cy + r + 62, 0.9, 0.9)


def ex_doctor(img, u, d):
    stage(img)
    k = eo(u / 1.2)
    _ring(img, CX - 270, CY - 40, 100, 0.68 * k, BLUE, "t_ram", f"{int(68 * k)}%")
    _ring(img, CX, CY - 40, 100, 0.82 * k, GOLD, "t_disk", f"{int(82 * k)}%")
    _ring(img, CX + 270, CY - 40, 100, 0.71 * k, (110, 110, 255), "t_temp", f"{int(71 * k)}")
    if u > 1.0:
        p = eb((u - 1.0) / 0.4)
        rrect(img, CX - 230 * p, CY + 250, 460 * p, 74, 37, GREEN, 0.95)
        poly(img, [(CX - 120, CY + 287), (CX - 100, CY + 305), (CX - 66, CY + 266)], (20, 50, 20), 1.0, 7)
        glow(img, CX, CY + 287, 160, GREEN, 0.25 * p)


def ex_dash(img, u, d):
    stage(img)
    k = eo(u / 1.0)
    cx, cy, r = CX, CY + 20, 250
    arc(img, cx, cy, r, 150, 390, (70, 66, 64), 30, 0.9)
    fps = 40 + 104 * k + 6 * math.sin(u * 7)
    frac = (fps - 0) / 165
    arc(img, cx, cy, r, 150, 150 + 240 * c01(frac), GOLD, 30, 1.0)
    ang = math.radians(150 + 240 * c01(frac))
    line(img, (cx, cy), (cx + (r - 50) * math.cos(ang), cy + (r - 50) * math.sin(ang)), WHITE, 6)
    circle(img, cx, cy, 16, WHITE, 1.0)
    num(img, f"{int(fps)}", cx, cy + 110, 3.4, WHITE, 6)
    num(img, "FPS", cx, cy + 170, 1.0, (200, 200, 210), 2)
    for j, (xx, lab, v) in enumerate(((CX - 330, "CPU", 0.46), (CX + 330, "GPU", 0.78))):
        rrect(img, xx - 18, CY - 190, 36, 380, 18, (70, 66, 64), 0.9)
        hh = 380 * v * k
        rrect(img, xx - 18, CY + 190 - hh, 36, hh, 18, BLUE if j == 0 else (110, 110, 255), 1.0)
        num(img, lab, xx, CY + 240, 0.9, WHITE, 2)


def ex_downloads(img, u, d):
    stage(img)
    p = pop(u, 0.0, 0.4)
    w = 620
    rrect(img, CX - w / 2 * p, CY - 120, w * p, 240, 36, (30, 27, 26), 1.0, edge=WHITE, ew=2, ea=0.2)
    if p < 0.8:
        return
    rrect(img, CX - 250, CY - 80, 100, 124, 14, (255, 190, 120), 1.0)
    poly(img, [(CX - 190, CY - 80), (CX - 150, CY - 40), (CX - 190, CY - 40)], (220, 150, 90), 1.0)
    fr = eo(u / 0.9)
    rrect(img, CX - 110, CY - 10, 330, 22, 11, (70, 66, 64), 0.9)
    rrect(img, CX - 110, CY - 10, 330 * fr, 22, 11, GREEN, 1.0)
    num(img, f"{int(100 * fr)}%", CX + 60, CY - 40, 1.2, WHITE, 2)
    if u > 1.0:
        k = eb((u - 1.0) / 0.35)
        circle(img, CX + 190, CY + 60, 30 * k, GREEN, 1.0)
        poly(img, [(CX + 176, CY + 60), (CX + 187, CY + 72), (CX + 208, CY + 46)], (20, 50, 20), 1.0, 5)
        tx(img, "t_ok", CX + 60, CY + 62, k, 0.9)
    if u > 1.1:                                                         # drag the file out
        k = eo((u - 1.1) / 0.4)
        rrect(img, CX - 250 + 20 * k, CY - 80 + 250 * k, 100, 124, 14, (255, 190, 120), 1.0 - 0.3 * k)


# ---------------------------------------------------------------- typing: the note box, the AI, the keyboard fix, the memory
def _reveal(img, key, cx, cy, frac, a=1.0, s=1.0):
    if key not in TX or frac <= 0:
        return
    t = TX[key]
    if abs(s - 1) > 0.01:
        t = cv2.resize(t, None, fx=s, fy=s, interpolation=cv2.INTER_AREA)
    h, w = t.shape[:2]
    cut = max(1, int(w * c01(frac)))
    sub = t[:, :cut]
    x, y = int(round(cx - w / 2)), int(round(cy - h / 2))
    X0, Y0, X1, Y1 = max(0, x), max(0, y), min(W, x + cut), min(H, y + h)
    if X1 <= X0 or Y1 <= Y0:
        return
    sub = sub[Y0 - y:Y1 - y, X0 - x:X1 - x]
    al = sub[..., 3:4] / 255 * a
    img[Y0:Y1, X0:X1] = img[Y0:Y1, X0:X1] * (1 - al) + sub[..., :3] * a


def _keycap(img, x, y, w, label, down=0.0):
    rrect(img, x, y + 6 * down, w, 70, 14, (70, 66, 64), 1.0, edge=WHITE, ew=2, ea=0.35)
    num(img, label, x + w / 2, y + 38 + 6 * down, 0.9, WHITE, 2)


def ex_note(img, u, d):
    stage(img)
    p = pop(u, 0.0, 0.4)
    w = 700
    rrect(img, CX - w / 2 * p, CY - 150, w * p, 110, 55, (30, 27, 26), 1.0, edge=CYAN, ew=2, ea=0.5)
    if p < 0.8:
        return
    circle(img, CX - 300, CY - 95, 14, CYAN, 0.9)
    _reveal(img, "t_note_in", CX - 80, CY - 95, (u - 0.3) / 0.9)
    if u > 1.3:
        k = eo((u - 1.3) / 0.4)
        rrect(img, CX - 330, CY + 40 + (1 - k) * 30, 660, 100, 50, (50, 44, 40), 0.95 * k, edge=GREEN, ew=2, ea=0.6 * k)
        tx(img, "t_note_out", CX, CY + 90 + (1 - k) * 30, k, 1.0)
        circle(img, CX - 290, CY + 90 + (1 - k) * 30, 22, GREEN, 0.9 * k, 3)
        line(img, (CX - 290, CY + 90 + (1 - k) * 30), (CX - 290, CY + 76 + (1 - k) * 30), GREEN, 3, k)
        line(img, (CX - 290, CY + 90 + (1 - k) * 30), (CX - 280, CY + 94 + (1 - k) * 30), GREEN, 3, k)
    _keycap(img, CX - 220, CY + 250, 120, "Ctrl")
    _keycap(img, CX - 80, CY + 250, 120, "Alt")
    _keycap(img, CX + 60, CY + 250, 100, "N", down=1.0 if (0.1 < u < 0.4) else 0.0)


def ex_ask(img, u, d):
    stage(img)
    p = pop(u, 0.0, 0.4)
    rrect(img, CX - 120 - 250 * p, CY - 230, 500 * p, 100, 50, (60, 52, 46), 1.0, edge=BLUE, ew=2, ea=0.5)
    if p > 0.8:
        tx(img, "t_ask_q", CX - 120 - 0, CY - 180, 1.0, 0.9)
    if 0.5 < u < 1.0:
        for j in range(3):
            circle(img, CX + 190 + j * 36, CY - 40, 10 + 5 * math.sin(u * 14 - j), (200, 200, 210), 0.9)
    if u > 1.0:
        k = eo((u - 1.0) / 0.4)
        rrect(img, CX - 330, CY - 70 + (1 - k) * 24, 640, 110, 55, (40, 56, 40), 0.95 * k, edge=GREEN, ew=2, ea=0.6 * k)
        _reveal(img, "t_ask_a", CX - 10, CY - 15 + (1 - k) * 24, (u - 1.0) / 0.7, k, 0.95)
    # on your own PC: a shield
    sx, sy = CX, CY + 190
    k = eb((u - 0.3) / 0.5)
    poly(img, [(sx - 70 * k, sy - 70 * k), (sx + 70 * k, sy - 70 * k), (sx + 70 * k, sy + 10 * k), (sx, sy + 90 * k), (sx - 70 * k, sy + 10 * k)], GREEN, 0.9 * min(1, k))
    if k > 0.9:
        poly(img, [(sx - 26, sy), (sx - 6, sy + 22), (sx + 32, sy - 26)], (20, 50, 20), 1.0, 8)


def ex_kbfix(img, u, d):
    stage(img)
    _keycap(img, CX - 230, CY + 220, 120, "Ctrl", down=1.0 if 0.7 < u < 1.0 else 0.0)
    _keycap(img, CX - 90, CY + 220, 120, "Alt", down=1.0 if 0.7 < u < 1.0 else 0.0)
    _keycap(img, CX + 50, CY + 220, 100, "K", down=1.0 if 0.7 < u < 1.0 else 0.0)
    w = 640
    rrect(img, CX - w / 2, CY - 120, w, 120, 60, (30, 27, 26), 1.0, edge=WHITE, ew=2, ea=0.2)
    sw = eio((u - 0.85) / 0.35)
    tx(img, "t_hgs", CX, CY - 60, 1.0 - sw, 1.0)
    tx(img, "t_sal", CX, CY - 60, sw, 0.95)
    if 0.85 < u < 1.3:
        k = (u - 0.85) / 0.45
        circle(img, CX, CY - 60, 70 + 140 * k, GREEN, 0.5 * (1 - k), 4)
    num(img, "hgsghl", CX, CY + 80, 0.001, WHITE, 1, 0.0)


def ex_memory(img, u, d):
    stage(img)
    p = pop(u, 0.0, 0.4)
    w = 700
    rrect(img, CX - w / 2 * p, CY - 260, w * p, 100, 50, (30, 27, 26), 1.0, edge=PINK, ew=2, ea=0.5)
    if p < 0.8:
        return
    circle(img, CX - 300, CY - 212, 18, PINK, 0.9, 4)
    line(img, (CX - 287, CY - 199), (CX - 274, CY - 186), PINK, 4)
    _reveal(img, "t_mem_q", CX - 60, CY - 210, (u - 0.2) / 0.7)
    for j, key in enumerate(("t_mem_1", "t_mem_2")):
        k = eo((u - 1.0 - 0.2 * j) / 0.4)
        y = CY - 100 + j * 120 + (1 - k) * 36
        rrect(img, CX - 330, y, 660, 96, 24, (44, 40, 38), 0.95 * k, edge=WHITE, ew=2, ea=0.18 * k)
        rrect(img, CX - 300, y + 22, 44, 54, 8, (255, 190, 120) if j == 0 else (120, 200, 255), k)
        tx(img, key, CX + 40, y + 48, k, 1.0)


# ---------------------------------------------------------------- games, the mouse, the free game
def ex_games(img, u, d):
    stage(img)
    p = pop(u, 0.0, 0.4)
    rrect(img, CX - 150 * p, SY + 60, 300 * p, 56, 28, (8, 8, 8), 1.0, edge=WHITE, ew=2, ea=0.25)
    cols = [(255, 160, 70), (120, 200, 90), (80, 120, 255), (230, 110, 200), (70, 210, 240)]
    for i in range(5):
        k = eo((u - 0.3 - 0.12 * i) / 0.4)
        x = CX - 2 * 150 + i * 150
        y = SY + 140 + k * 220
        on = i == 2 and u > 1.2
        s = 118 * (0.4 + 0.6 * k) + (14 if on else 0)
        rrect(img, x - s / 2, y - s / 2, s, s, 28, tuple(v * (1.0 if on else 0.7) for v in cols[i]), 0.95 * k, edge=WHITE, ew=3 if on else 1, ea=0.9 if on else 0.2)
        if on:
            glow(img, x, y, 130, cols[i], 0.5)
    if u > 1.2:
        k = eo((u - 1.2) / 0.5)
        circle(img, CX, SY + 360, 30 + 110 * k, WHITE, 0.8 * (1 - k), 4)
        poly(img, [(CX - 16, SY + 346), (CX - 16, SY + 374), (CX + 22, SY + 360)], WHITE, 1.0)


def ex_mouse(img, u, d):
    stage(img)
    mw, mh = 330, 220
    lx, rx, y = CX - mw - 30, CX + 30, CY - 110
    rrect(img, lx, y, mw, mh, 18, (28, 24, 22), 1.0, edge=GOLD, ew=4, ea=0.9)
    rrect(img, rx, y, mw, mh, 18, (46, 42, 40), 1.0, edge=WHITE, ew=3, ea=0.4)
    line(img, (lx + mw / 2 - 26, y + mh / 2), (lx + mw / 2 + 26, y + mh / 2), GOLD, 3)
    line(img, (lx + mw / 2, y + mh / 2 - 26), (lx + mw / 2, y + mh / 2 + 26), GOLD, 3)
    circle(img, lx + mw / 2, y + mh / 2, 20, GOLD, 0.8, 3)
    for j in range(3):
        rrect(img, rx + 30, y + 36 + j * 54, 120 + 30 * j, 22, 11, (110, 110, 120), 0.6)
    # the cursor runs at the edge of the game's screen and cannot cross
    ph = (u % 1.2) / 1.2
    xx = lx + 60 + (mw - 90) * (0.5 - 0.5 * math.cos(ph * math.pi * 2)) * 1.0
    xx = min(xx, lx + mw - 20)
    yy = y + 170
    poly(img, [(xx, yy), (xx, yy + 34), (xx + 10, yy + 26), (xx + 18, yy + 42), (xx + 24, yy + 39), (xx + 16, yy + 24), (xx + 28, yy + 24)], WHITE, 1.0)
    if xx > lx + mw - 26:
        k = 1 - ((u * 5) % 1.0)
        circle(img, lx + mw, yy + 10, 12 + 30 * (1 - k), GOLD, 0.8 * k, 3)
    # a lock on the edge
    k = eb((u - 0.4) / 0.5)
    cx, cy = lx + mw + 15, CY + 190
    rrect(img, cx - 34 * k, cy - 6, 68 * k, 56 * k, 12, GOLD, 1.0)
    arc(img, cx, cy - 4, 20 * k, 180, 360, GOLD, 8, 1.0)
    tx(img, "t_lock", CX - mw / 2 - 30, CY + 260, 0.9 * c01(k), 0.95)


def ex_epic(img, u, d):
    stage(img)
    p = eb(u / 0.5)
    x, y = CX, CY + 20
    rrect(img, x - 150 * p, y - 20, 300 * p, 200 * p, 18, (60, 150, 255), 1.0)
    rrect(img, x - 150 * p, y - 70 * p, 300 * p, 70 * p, 14, (80, 180, 255), 1.0)
    rrect(img, x - 24 * p, y - 70 * p, 48 * p, 250 * p, 6, GOLD, 1.0)
    for sgn in (-1, 1):
        circle(img, x + sgn * 36, y - 90 * p, 34 * p, GOLD, 1.0, 10)
    glow(img, x, y, 300, (120, 200, 255), 0.25 * p)
    tx(img, "t_free", x, y + 260, c01((u - 0.3) / 0.3), 1.2)
    for j in range(8):
        a = j * math.pi / 4 + u * 1.5
        k = c01((u - 0.5) / 0.9)
        circle(img, x + 330 * math.cos(a) * eo(k), y + 40 + 230 * math.sin(a) * eo(k), 7, WHITE, 0.8 * (1 - k))


# ---------------------------------------------------------------- positions and settings
def ex_positions(img, u, d):
    stage(img)
    sw, sh = 720, 405
    sx, sy = CX - sw / 2, CY - sh / 2 - 20
    rrect(img, sx, sy, sw, sh, 18, (22, 20, 20), 1.0, edge=WHITE, ew=4, ea=0.55)
    rrect(img, sx, sy + sh - 28, sw, 28, 6, (60, 56, 54), 0.9)
    spots = [(0.12, 0.07), (0.5, 0.07), (0.88, 0.07), (0.12, 0.84), (0.5, 0.84), (0.88, 0.84)]
    order = [5, 4, 3, 0, 1, 2]
    i = min(5, int(u / (d / 6.2)))
    fx, fy = spots[order[i]]
    local = (u - i * (d / 6.2)) / (d / 6.2)
    px, py = sx + fx * sw, sy + fy * sh
    pw, ph = 110, 34
    grow = eio(local * 1.6)
    ex_w, ex_h = 250, 170
    top = fy < 0.5
    ox = fx * sw
    bx0 = px - (ex_w if fx > 0.8 else (0 if fx < 0.2 else ex_w / 2))
    rx = px - pw / 2 if fx == 0.5 else (px - pw if fx > 0.8 else px)
    rrect(img, rx - 4, (py - ph / 2) if top else (py - ph / 2 - grow * ex_h + ph), pw + 8, ph + grow * ex_h, 20, (8, 8, 8), 1.0, edge=GOLD, ew=2, ea=0.8)
    arrow_dir = 1 if top else -1
    ax = rx + (pw + 8) / 2
    ay = py + arrow_dir * (60 + 50 * grow)
    poly(img, [(ax - 22, ay - arrow_dir * 22), (ax + 22, ay - arrow_dir * 22), (ax, ay + arrow_dir * 14)], GOLD, 0.9 * grow)
    tx(img, f"t_pos{order[i] + 1}", CX, sy + sh + 90, 1.0, 1.0)


def ex_settings(img, u, d):
    stage(img)
    p = pop(u, 0.0, 0.4)
    w, h = 640, 360
    rrect(img, CX - w / 2 * p, CY - 220, w * p, h * p, 34, (30, 27, 26), 1.0, edge=WHITE, ew=2, ea=0.2)
    if p < 0.8:
        return
    for j, key in enumerate(("t_set1", "t_set2", "t_set3", "t_set4")):
        y = CY - 190 + j * 84
        tx(img, key, CX - 150, y + 34, 1.0, 0.9)
        on = u > 0.5 + 0.28 * j
        k = eio((u - (0.5 + 0.28 * j)) / 0.2)
        rrect(img, CX + 150, y + 8, 110, 52, 26, mix((70, 66, 64), GREEN, k), 1.0)
        circle(img, CX + 176 + 58 * k, y + 34, 20, WHITE, 1.0)
    for j, key in enumerate(("t_prof", "t_prof2")):
        sel = (u > 1.7) == (j == 1)
        x = CX - 170 + j * 340
        rrect(img, x - 150, CY + 200, 300, 76, 38, mix((50, 46, 44), BLUE, 0.9 if sel else 0.0), 1.0, edge=WHITE, ew=2, ea=0.5 if sel else 0.15)
        tx(img, key, x, CY + 238, 1.0, 0.9)


def ex_upnext(img, u, d):
    stage(img)
    p = pop(u, 0.0, 0.4)
    w, h = 700, 230
    x, y = CX - w / 2, CY - 190
    rrect(img, CX - w / 2 * p, y + h / 2 - h / 2 * p, w * p, h * p, 46, (22, 20, 20), 1.0, edge=GREEN, ew=2, ea=0.5)
    if p < 0.8:
        return
    # the source, then the card: art, title, the line under the artist, a progress bar
    circle(img, x + 44, y - 36, 10, GREEN, 1.0)
    tx(img, "t_spot", x + 112, y - 36, 1.0, 0.9)
    rrect(img, x + 30, y + 40, 150, 150, 26, (30, 120, 235), 1.0)
    rrect(img, x + 30, y + 40, 150, 75, 26, (80, 150, 255), 1.0)
    circle(img, x + 105, y + 122, 38, (80, 200, 255), 0.95)
    swap = eio((u - 1.45) / 0.35)
    tx(img, "t_up_now", x + 420, y + 64, 1.0 - swap, 1.0)
    tx(img, "t_up_new", x + 420, y + 64, swap, 1.0)
    hover = c01((u - 0.6) / 0.25) * (1 - c01((u - 1.45) / 0.15))
    tx(img, "t_up_artist", x + 420, y + 134, 1.0 - hover, 0.95)
    tx(img, "t_up_next", x + 420, y + 134, hover, 0.95)
    rrect(img, x + 210, y + 176, 440, 8, 4, (80, 76, 74), 0.9)
    rrect(img, x + 210, y + 176, 440 * (0.25 + 0.05 * u + 0.4 * swap), 8, 4, GREEN, 1.0)
    # a click on the line: a ring, then the next song
    if 1.2 < u < 1.8:
        k = (u - 1.2) / 0.6
        circle(img, x + 420, y + 134, 14 + 90 * k, WHITE, 0.7 * (1 - k), 3)
    cx2, cy2 = x + 470 + 30 * (1 - eo((u - 0.7) / 0.5)), y + 190 + 30 * (1 - eo((u - 0.7) / 0.5))
    if u > 0.6:
        poly(img, [(cx2, cy2), (cx2, cy2 + 34), (cx2 + 10, cy2 + 26), (cx2 + 18, cy2 + 42), (cx2 + 24, cy2 + 39), (cx2 + 16, cy2 + 24), (cx2 + 28, cy2 + 24)], WHITE, 1.0)


_chip_pos = {}


def ex_chips(keys, img, u, d):
    """Pills that pop in one after another, wrapped into centred lines: the features the film has no time to show one by one."""
    stage(img)
    keys = [k for k in keys if k in TX]
    if not keys:
        return
    tag = tuple(keys)
    if tag not in _chip_pos:
        widths = [TX[k].shape[1] for k in keys]
        lines, cur, curw = [], [], 0
        for i, w_ in enumerate(widths):
            if curw + w_ + 16 > SW - 60 and cur:
                lines.append(cur); cur, curw = [], 0
            cur.append(i); curw += w_ + 16
        lines.append(cur)
        pos, lh = {}, 100
        y0 = CY - len(lines) * lh / 2 + lh / 2
        for li, line_ in enumerate(lines):
            wsum = sum(widths[i] + 16 for i in line_) - 16
            x = CX - wsum / 2
            for i in line_:
                pos[i] = (x + widths[i] / 2, y0 + li * lh)
                x += widths[i] + 16
        _chip_pos[tag] = pos
    pos = _chip_pos[tag]
    for i, k in enumerate(keys):
        t0 = 0.1 + i * (d - 1.0) / len(keys)
        p = eb((u - t0) / 0.32)
        if p > 0:
            tx(img, k, pos[i][0], pos[i][1] + (1 - c01(p)) * 14, c01(p * 1.4), 0.82 + 0.18 * min(1.0, p))


MORE1 = [f'm_f{i}' for i in range(1, 10)]
MORE2 = [f'm_s{i}' for i in range(1, 13)]

EXPLAINERS = {
    "rgb": ex_rgb, "upnext": ex_upnext, "more1": lambda i, u, d: ex_chips(MORE1, i, u, d), "more2": lambda i, u, d: ex_chips(MORE2, i, u, d), "wheel": ex_wheel, "room": ex_room, "predict": ex_predict, "doctor": ex_doctor, "dash": ex_dash, "downloads": ex_downloads,
    "note": ex_note, "ask": ex_ask, "kbfix": ex_kbfix, "memory": ex_memory, "games": ex_games, "mouse": ex_mouse, "epic": ex_epic,
    "positions": ex_positions, "settings": ex_settings,
}


# The moments of each explainer that should land on a beat of the song: seconds into the clip (a function of the clip's length when the
# moments are spread over it). compose4.py bends the clip's time a little so each one falls on the nearest hit.
EVENTS = {
    "rgb": lambda d: [1.0, 1.5, 2.8, 3.0, 3.2, 3.4, 3.6, 3.8],
    "wheel": lambda d: [0.5, 0.67, 0.84, 1.01, 1.18, 1.5],
    "room": lambda d: [0.12, 0.24, 0.36, 0.48, 0.6, 1.12],
    "predict": lambda d: [0.8, 1.3],
    "doctor": lambda d: [1.0], "dash": lambda d: [1.0], "downloads": lambda d: [0.9, 1.0, 1.1],
    "note": lambda d: [0.3, 1.3], "ask": lambda d: [0.5, 1.0], "kbfix": lambda d: [0.7, 0.85],
    "memory": lambda d: [1.0, 1.2], "games": lambda d: [0.3, 0.42, 0.54, 0.66, 0.78, 1.2],
    "mouse": lambda d: [0.4], "epic": lambda d: [0.3],
    "positions": lambda d: [i * (d / 6.2) for i in range(1, 6)],
    "settings": lambda d: [0.5, 0.78, 1.06, 1.34, 1.7],
    "upnext": lambda d: [0.6, 1.2, 1.45],
    "more1": lambda d: [0.1 + i * (d - 1.0) / 9 for i in range(9)],
    "more2": lambda d: [0.1 + i * (d - 1.0) / 12 for i in range(12)],
}
