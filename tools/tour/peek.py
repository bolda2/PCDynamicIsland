# -*- coding: utf-8 -*-
"""Look at moments of a tour recording: python peek.py FRAMES_DIR OUT.png T1 T2 ...   (T = scene-clock seconds; a contact sheet of the island at each)"""
import csv, os, sys, zlib
import cv2
import numpy as np

FR, OUT = sys.argv[1], sys.argv[2]
times = [float(x) for x in sys.argv[3:]]
rows = list(csv.reader(open(os.path.join(FR, "frames.csv"), newline="")))[1:]
cap_t = np.array([float(r[1]) for r in rows])
scn = {r[0]: float(r[1]) for r in csv.reader(open(os.path.join(FR, "scenes.csv"))) if len(r) >= 2}
off = scn["rest"] - 0.05
tiles = []
for T in times:
    i = int(np.argmin(np.abs(cap_t - (T - off))))
    raw = zlib.decompress(open(os.path.join(FR, f"f{i:05d}.bgra.z"), "rb").read())
    w, h = np.frombuffer(raw[:8], np.int32)
    im = np.frombuffer(raw[8:8 + int(w) * int(h) * 4], np.uint8).reshape(int(h), int(w), 4).astype(np.float32)
    bg = np.full((int(h), int(w), 3), 38, np.float32)
    out = bg * (1 - im[..., 3:4] / 255) + im[..., :3]
    out = np.clip(out, 0, 255).astype(np.uint8)
    pill = rows[i][2:6]
    if pill[0]:
        x, y, pw, ph = (float(v) * 2.2 for v in pill)
        x0 = max(0, int(x - 40)); x1 = min(out.shape[1], int(x + pw + 40)); y1 = min(out.shape[0], int(y + ph + 30))
        out = out[:y1, x0:x1]
    out = cv2.resize(out, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA)
    cv2.putText(out, "T=%.1f" % T, (6, out.shape[0] - 6), cv2.FONT_HERSHEY_SIMPLEX, 0.5, (0, 255, 255), 1, cv2.LINE_AA)
    tiles.append(out)
hh = max(t.shape[0] for t in tiles)
tiles = [cv2.copyMakeBorder(t, 0, hh - t.shape[0], 0, 6, cv2.BORDER_CONSTANT, value=(20, 20, 20)) for t in tiles]
cols = 4
rows_ = []
for k in range(0, len(tiles), cols):
    row = tiles[k:k + cols]
    wmax = max(t.shape[1] for t in tiles)
    row = [cv2.copyMakeBorder(t, 0, 0, 0, wmax - t.shape[1], cv2.BORDER_CONSTANT, value=(20, 20, 20)) for t in row]
    while len(row) < cols:
        row.append(np.zeros_like(row[0]))
    rows_.append(np.hstack(row))
cv2.imwrite(OUT, np.vstack(rows_))
print(OUT, np.vstack(rows_).shape)
