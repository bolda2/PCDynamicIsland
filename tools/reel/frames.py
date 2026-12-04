"""Reads the island recorder's frames: f00000.bgra.z = zlib(width int32, height int32, premultiplied BGRA)."""
import csv, os, zlib
import numpy as np

def load(dir_, i):
    raw = zlib.decompress(open(os.path.join(dir_, f"f{i:05d}.bgra.z"), "rb").read())
    w, h = np.frombuffer(raw[:8], np.int32)
    return np.frombuffer(raw[8:8 + w * h * 4], np.uint8).reshape(h, w, 4)

def table(dir_):
    rows = list(csv.reader(open(os.path.join(dir_, "frames.csv"), newline="")))[1:]
    out = []
    for r in rows:
        pill = tuple(float(v) for v in r[2:6]) if r[2] else None
        out.append((int(r[0]), float(r[1]), pill, r[6] if len(r) > 6 else ""))
    return out
