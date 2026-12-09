import sys, csv, zlib, os, numpy as np, cv2
FR, SCN, OUT, COLS, TW = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]), int(sys.argv[5])
S = 2.2
scenes = {r[0]: float(r[1]) for r in csv.reader(open(SCN)) if len(r) >= 2}
_off = scenes["rest"] - 0.05
scenes = {k: v - _off for k, v in scenes.items()}
rows = list(csv.reader(open(os.path.join(FR, "frames.csv"))))[1:]
ts = np.array([float(r[1]) for r in rows])
tiles = []
for spec in sys.argv[6:]:
    sc, dt = spec.split(":")
    T = scenes[sc] + float(dt)
    i = int(np.argmin(np.abs(ts - T)))
    pill = [float(v) for v in rows[i][2:6]]
    raw = zlib.decompress(open(os.path.join(FR, f"f{i:05d}.bgra.z"), "rb").read())
    w, h = np.frombuffer(raw[:8], np.int32)
    im = np.frombuffer(raw[8:8 + int(w) * int(h) * 4], np.uint8).reshape(int(h), int(w), 4).astype(np.float32)
    x0 = max(0, int((pill[0] - 30) * S)); x1 = min(int(w), int((pill[0] + pill[2] + 30) * S)); y1 = min(int(h), int((pill[1] + pill[3] + 30) * S))
    bg = np.zeros((y1, x1 - x0, 3), np.float32); bg[:] = (70, 50, 40)
    a = im[:y1, x0:x1, 3:4] / 255
    can = (bg * (1 - a) + im[:y1, x0:x1, :3]).astype(np.uint8)
    k = TW / can.shape[1]
    can = np.ascontiguousarray(cv2.resize(can, None, fx=k, fy=k, interpolation=cv2.INTER_AREA))
    cv2.putText(can, f"{sc}+{dt}", (4, 14), cv2.FONT_HERSHEY_SIMPLEX, 0.45, (255, 255, 255), 1)
    tiles.append(can)
H = max(t.shape[0] for t in tiles)
tiles = [cv2.copyMakeBorder(t, 0, H - t.shape[0], 0, 0, cv2.BORDER_CONSTANT, value=(25, 25, 25)) for t in tiles]
rows_ = [np.hstack(tiles[i:i + COLS] + [np.zeros_like(tiles[0])] * (COLS - len(tiles[i:i + COLS]))) for i in range(0, len(tiles), COLS)]
cv2.imwrite(OUT, np.vstack(rows_)); print(OUT, np.vstack(rows_).shape)
