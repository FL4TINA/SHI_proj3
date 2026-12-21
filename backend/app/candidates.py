"""빈 공간 마스크 + 블록 크기 → 후보 자리.

1) 마스크를 cell_m(기본 1 m) 격자로 줄이고, 칸 평균이 free_threshold 이상이면 빈 칸
2) 블록(+여유 margin_m)이 들어가는 모든 위치를 적분 영상으로 한 번에 계산 (0°/90° 둘 다)
3) 점수 = 블록 둘레 한 칸 바깥 중 '다른 블록 또는 경계'의 비율
   → 빈틈 없이 붙여 놓는 자리일수록 높음 (목표 ①: 공간 절약)
4) 많이 겹치는 후보는 빼고 상위 top_k 개를 돌려줌

좌표: 직교 카메라가 아래를 보고(회전 90,0,0) 이미지 위쪽이 월드 +Z 라고 가정.
최종 자리 선택(납기·반출 순서 고려)은 Unity 안의 배치 알고리즘이 맡는다.
"""
from __future__ import annotations

import math

import numpy as np
from PIL import Image


def _integral(a: np.ndarray) -> np.ndarray:
    out = np.zeros((a.shape[0] + 1, a.shape[1] + 1), dtype=np.int64)
    out[1:, 1:] = np.cumsum(np.cumsum(a.astype(np.int64), axis=0), axis=1)
    return out


def _window_sums(I: np.ndarray, nh: int, nw: int) -> np.ndarray:
    """I: 적분 영상. 결과[r, c] = 원본[r:r+nh, c:c+nw] 합."""
    return I[nh:, nw:] - I[:-nh, nw:] - I[nh:, :-nw] + I[:-nh, :-nw]


def to_grid(free_mask: np.ndarray, view_w: float, view_h: float, cell_m: float, free_threshold: float = 0.5):
    gw = max(1, int(round(view_w / cell_m)))
    gh = max(1, int(round(view_h / cell_m)))
    small = Image.fromarray(free_mask.astype(np.float32), mode="F").resize((gw, gh), Image.BOX)
    grid_free = np.asarray(small) >= free_threshold
    return grid_free, view_w / gw, view_h / gh


def find_candidates(
    free_mask: np.ndarray,
    *,
    view_w: float,
    view_h: float,
    center_x: float,
    center_z: float,
    block_w: float,
    block_l: float,
    cell_m: float = 1.0,
    margin_m: float = 0.0,
    top_k: int = 5,
    max_overlap: float = 0.3,
) -> tuple[list[dict], float, float]:
    grid_free, cw, ch = to_grid(free_mask, view_w, view_h, cell_m)
    gh, gw = grid_free.shape
    occ = ~grid_free
    free_area = float(grid_free.sum()) * cw * ch
    free_ratio = float(grid_free.mean())

    I_occ = _integral(occ)
    I_ring = _integral(np.pad(occ, 1, constant_values=True))  # 경계도 '붙을 곳'으로 침

    parts = []  # 방향별 (score, r, c) 배열
    orientations = [(False, block_w, block_l)]
    if not math.isclose(block_w, block_l):
        orientations.append((True, block_l, block_w))
    for rotated, bw, bl in orientations:
        nw = math.ceil((bw + 2 * margin_m) / cw - 1e-9)
        nh = math.ceil((bl + 2 * margin_m) / ch - 1e-9)
        if nw > gw or nh > gh or nw < 1 or nh < 1:
            continue
        inside = _window_sums(I_occ, nh, nw)
        ring = _window_sums(I_ring, nh + 2, nw + 2) - inside
        perim = 2 * (nw + nh) + 4
        rr, cc = np.nonzero(inside == 0)
        if rr.size == 0:
            continue
        parts.append((ring[rr, cc] / perim, rr, cc, (nw, nh, rotated, bw, bl)))

    # 점수 높은 순, 같으면 위·왼쪽 먼저 (numpy로 정렬, 상위 일부만 파이썬으로)
    pool: list[tuple] = []
    if parts:
        s_all = np.concatenate([p[0] for p in parts])
        r_all = np.concatenate([p[1] for p in parts])
        c_all = np.concatenate([p[2] for p in parts])
        o_all = np.concatenate([np.full(p[0].shape, i) for i, p in enumerate(parts)])
        order = np.lexsort((c_all, r_all, -s_all))[:20000]
        for i in order:
            nw, nh, rotated, bw, bl = parts[o_all[i]][3]
            pool.append((float(s_all[i]), int(r_all[i]), int(c_all[i]), nw, nh, rotated, bw, bl))

    picked: list[tuple] = []
    for cand in pool:
        if len(picked) >= top_k:
            break
        _, r, c, nw, nh, *_ = cand
        ok = True
        for _, r2, c2, nw2, nh2, *_ in picked:
            ix = max(0, min(c + nw, c2 + nw2) - max(c, c2))
            iy = max(0, min(r + nh, r2 + nh2) - max(r, r2))
            if ix * iy > max_overlap * min(nw * nh, nw2 * nh2):
                ok = False
                break
        if ok:
            picked.append(cand)

    out = []
    for i, (s, r, c, nw, nh, rotated, bw, bl) in enumerate(picked):
        cx_img = (c + nw / 2) * cw  # 이미지 왼쪽에서 m
        cz_img = (r + nh / 2) * ch  # 이미지 위쪽에서 m
        out.append(
            {
                "rank": i,
                "x": round(center_x - view_w / 2 + cx_img, 3),
                "z": round(center_z + view_h / 2 - cz_img, 3),
                "width": round(bw, 3),
                "length": round(bl, 3),
                "rotated": rotated,
                "score": round(s, 4),
            }
        )
    return out, round(free_area, 2), round(free_ratio, 4)
