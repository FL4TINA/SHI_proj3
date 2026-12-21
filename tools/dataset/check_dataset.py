"""Check an image dataset against the completion criteria (instruction doc ch. 8). Standard library only (no PIL / numpy).

Usage: python -I tools/dataset/check_dataset.py exports/dataset

- Counts and file names of images, masks and labels match per split
- Masks have no values other than 0, 1, 2 (decodes 8-bit grayscale PNGs directly)
- Number of red (2) connected pieces >= number of blocks in the JSON (if lower, suspect two blocks merged into one)
- Block size_m in the JSON is within the master spec range (L 8.3-24, B 5.2-20, H 2-5)
- Image counts per split x yard x fill bin, actual fill distribution, size-class ratio
"""
import json
import struct
import sys
import zlib
from collections import Counter, defaultdict
from pathlib import Path


def read_gray_png(path):
    data = path.read_bytes()
    assert data[:8] == b"\x89PNG\r\n\x1a\n", path
    pos, idat, w = 8, b"", 0
    while pos < len(data):
        n, typ = struct.unpack(">I4s", data[pos:pos + 8])
        body = data[pos + 8:pos + 8 + n]
        if typ == b"IHDR":
            w, h, depth, color = struct.unpack(">IIBB", body[:10])
            assert depth == 8 and color == 0, f"{path}: not 8-bit grayscale (depth {depth}, color {color})"
        elif typ == b"IDAT":
            idat += body
        pos += 12 + n
    raw = zlib.decompress(idat)
    rows, prev, i = [], bytearray(w), 0
    for _ in range(h):
        f = raw[i]; line = bytearray(raw[i + 1:i + 1 + w]); i += 1 + w
        for x in range(w):
            a = line[x - 1] if x else 0
            b = prev[x]
            c = prev[x - 1] if x else 0
            if f == 1: line[x] = (line[x] + a) & 255
            elif f == 2: line[x] = (line[x] + b) & 255
            elif f == 3: line[x] = (line[x] + ((a + b) >> 1)) & 255
            elif f == 4:
                p = a + b - c; pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                line[x] = (line[x] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 255
        rows.append(line); prev = line
    return w, h, rows


def red_pieces(w, h, rows):
    seen = [bytearray(w) for _ in range(h)]
    n = 0
    for y in range(h):
        for x in range(w):
            if rows[y][x] != 2 or seen[y][x]:
                continue
            n += 1
            stack = [(x, y)]; seen[y][x] = 1
            while stack:
                cx, cy = stack.pop()
                for nx, ny in ((cx - 1, cy), (cx + 1, cy), (cx, cy - 1), (cx, cy + 1)):
                    if 0 <= nx < w and 0 <= ny < h and not seen[ny][nx] and rows[ny][nx] == 2:
                        seen[ny][nx] = 1; stack.append((nx, ny))
    return n


def main(root):
    root = Path(root)
    splits = sorted(p.name for p in (root / "images").iterdir())
    out = {"splits": {}}
    bad_vals = merged = 0
    merged_list = []
    size_bad = 0
    table = Counter(); fills = defaultdict(list); cls = defaultdict(Counter)
    for sp in splits:
        names = {k: sorted(p.stem for p in (root / k / sp).glob("*.*")) for k in ("images", "masks", "labels")}
        same = names["images"] == names["masks"] == names["labels"]
        out["splits"][sp] = {"count": len(names["images"]), "names_match": same}
        for stem in names["labels"]:
            j = json.loads((root / "labels" / sp / f"{stem}.json").read_text(encoding="utf-8"))
            w, h, rows = read_gray_png(root / "masks" / sp / f"{stem}.png")
            vals = set()
            for r in rows: vals.update(r)
            if vals - {0, 1, 2}: bad_vals += 1
            pieces = red_pieces(w, h, rows)
            nb = len(j["blocks"])
            if pieces < nb:
                merged += 1; merged_list.append(f"{sp}/{stem} pieces {pieces} < blocks {nb}")
            for b in j["blocks"]:
                L, B, H = b["size_m"]
                if not (8.3 - 1e-6 <= L <= 24 + 1e-6 and 5.2 - 1e-6 <= B <= 20 + 1e-6 and 2 - 1e-6 <= H <= 5 + 1e-6 and B <= L):
                    size_bad += 1
                a = L * B
                cls[sp]["S" if a < 180 else "M" if a < 300 else "L"] += 1
            yard = j["yard_code"]; fb = j.get("fill_bin", "sim")
            table[(sp, yard, fb)] += 1
            fills[(sp, fb)].append(j["fill_ratio"])
    out["mask_files_with_values_outside_0_1_2"] = bad_vals
    out["images_with_fewer_red_pieces_than_blocks"] = merged
    out["merged_examples"] = merged_list[:10]
    out["blocks_outside_spec_size"] = size_bad
    out["count_split_yard_fillbin"] = {f"{s}/{y}/{b}": n for (s, y, b), n in sorted(table.items())}
    out["image_fill_ratio_by_bin"] = {f"{s}/{b}": {"n": len(v), "min": round(min(v), 3), "mean": round(sum(v) / len(v), 3), "max": round(max(v), 3)}
                                      for (s, b), v in sorted(fills.items())}
    out["size_class_ratio"] = {s: {k: round(c[k] / sum(c.values()), 3) for k in "SML"} for s, c in cls.items()}
    print(json.dumps(out, ensure_ascii=False, indent=1))


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "exports/dataset")
