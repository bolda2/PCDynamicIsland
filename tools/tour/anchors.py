# shows the island at scene+offset with a grid in the pill's own units (to pick callout anchors):  python anchors.py FRAMES scenes.csv out.png scene:dt [scene:dt ...]
import sys, csv, zlib, os, numpy as np, cv2
FR, SCN, OUT = sys.argv[1:4]
S = 2.2
scenes = {r[0]: float(r[1]) for r in csv.reader(open(SCN)) if len(r) >= 2}
_off = scenes["rest"] - 0.05
scenes = {k: v - _off for k, v in scenes.items()}
rows = list(csv.reader(open(os.path.join(FR, "frames.csv"))))[1:]
ts = np.array([float(r[1]) for r in rows])
tiles = []
for spec in sys.argv[4:]:
    sc, dt = spec.split(":")
    T = scenes[sc] + float(dt)
    i = int(np.argmin(np.abs(ts - T)))
    pill = [float(v) for v in rows[i][2:6]]
    raw = zlib.decompress(open(os.path.join(FR, f"f{i:05d}.bgra.z"), "rb").read())
    w, h = np.frombuffer(raw[:8], np.int32)
    im = np.frombuffer(raw[8:8 + int(w) * int(h) * 4], np.uint8).reshape(int(h), int(w), 4).astype(np.float32)
    x0, y0 = int((pill[0] - 20) * S), 0
    x1 = int((pill[0] + pill[2] + 20) * S); y1 = min(int(h), int((pill[1] + pill[3] + 20) * S))
    bg = np.zeros((y1 - y0, x1 - x0, 3), np.float32); bg[:] = (60, 44, 36)
    a = im[y0:y1, x0:x1, 3:4] / 255
    can = bg * (1 - a) + im[y0:y1, x0:x1, :3]
    can = np.ascontiguousarray(can.astype(np.uint8))
    # grid every 20 units from the pill's origin
    for gx in range(0, int(pill[2]) + 1, 20):
        X = int((pill[0] + gx) * S) - x0
        cv2.line(can, (X, 0), (X, can.shape[0] - 1), (0, 200, 255) if gx % 100 == 0 else (90, 90, 90), 1)
        cv2.putText(can, str(gx), (X + 2, 12), cv2.FONT_HERSHEY_SIMPLEX, 0.35, (0, 255, 255), 1)
    for gy in range(0, int(pill[3]) + 1, 20):
        Y = int((pill[1] + gy) * S) - y0
        cv2.line(can, (0, Y), (can.shape[1] - 1, Y), (0, 200, 255) if gy % 100 == 0 else (90, 90, 90), 1)
        cv2.putText(can, str(gy), (2, Y - 2), cv2.FONT_HERSHEY_SIMPLEX, 0.35, (0, 255, 255), 1)
    cv2.putText(can, f"{sc}+{dt}  pill {pill[2]:.0f}x{pill[3]:.0f}", (4, can.shape[0] - 6), cv2.FONT_HERSHEY_SIMPLEX, 0.5, (255, 255, 255), 1)
    tiles.append(can)
H = max(t.shape[0] for t in tiles)
tiles = [cv2.copyMakeBorder(t, 0, H - t.shape[0], 0, 6, cv2.BORDER_CONSTANT, value=(20, 20, 20)) for t in tiles]
cols = 3
rows_ = [np.hstack(tiles[i:i + cols] + [np.zeros_like(tiles[0])] * (cols - len(tiles[i:i + cols]))) for i in range(0, len(tiles), cols)]
widths = [r.shape[1] for r in rows_]; Wm = max(widths)
rows_ = [cv2.copyMakeBorder(r, 0, 0, 0, Wm - r.shape[1], cv2.BORDER_CONSTANT, value=(20, 20, 20)) for r in rows_]
sheet = np.vstack(rows_)
if sheet.shape[1] > 2200:
    sheet = cv2.resize(sheet, None, fx=2200 / sheet.shape[1], fy=2200 / sheet.shape[1], interpolation=cv2.INTER_AREA)
cv2.imwrite(OUT, sheet); print(OUT, sheet.shape)
