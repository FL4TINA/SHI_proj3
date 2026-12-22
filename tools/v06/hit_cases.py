"""팀 검증 요청(2026-12-22) 02절 사례: 정적 충돌 감지 기록을 위에서 본 그림으로 (Unity 밖에서 그림).

python tools/v06/hit_cases.py <static_hits_area_corner.csv> <events_area_corner.csv> <static_hits_slot_near.csv> <static_hits_area_proposed.csv> <blocks_v05.csv> <out.svg>
좌표: Unity x(동) · z(북), 1 = 1 m. 차체 22 × 6.5 m, 실린 블록은 차 가운데에 차 방향으로 (기록에 오프셋이 없어 가정).
"""
import csv, math, sys
from html import escape

CAR_L, CAR_W = 22.0, 6.5
BLUE, ORANGE, AQUA, YELLOW, RED = '#257de0', '#f47230', '#00b894', '#f2a600', '#ec4647'
INK, MUTED, GRID = '#191919', '#666666', '#e6e6e6'


def rows(p):
    return list(csv.DictReader(open(p, encoding='utf-8-sig')))


def f(x):
    return float(x) if x not in ('', None) else float('nan')


def rect(cx, cz, l, w, yaw):
    """yaw (도, Unity: 0 = +z, 90 = +x) 방향 길이 l, 폭 w 사각형 모서리"""
    r = math.radians(yaw)
    fx, fz = math.sin(r), math.cos(r)
    rx, rz = fz, -fx
    hl, hw = l / 2, w / 2
    return [(cx + fx * a * hl + rx * b * hw, cz + fz * a * hl + rz * b * hw) for a, b in ((1, 1), (1, -1), (-1, -1), (-1, 1))]


class Panel:
    def __init__(self, x0, y0, w, h, cx, cz, span, title, sub):
        self.x0, self.y0, self.w, self.h = x0, y0, w, h
        self.cx, self.cz = cx, cz
        self.s = min(w, h - 40) / span
        self.title, self.sub = title, sub
        self.out = []

    def p(self, x, z):
        return self.x0 + self.w / 2 + (x - self.cx) * self.s, self.y0 + 40 + (self.h - 40) / 2 - (z - self.cz) * self.s

    def poly(self, pts, stroke, fill='none', dash=None, sw=2, op=1):
        d = ' '.join(f'{a:.1f},{b:.1f}' for a, b in (self.p(*q) for q in pts))
        da = f' stroke-dasharray="{dash}"' if dash else ''
        self.out.append(f'<polygon points="{d}" stroke="{stroke}" stroke-width="{sw}" fill="{fill}" fill-opacity="{op}"{da}/>')

    def text(self, x, z, t, color=INK, size=11, anchor='middle', dy=0):
        a, b = self.p(x, z)
        self.out.append(f'<text x="{a:.1f}" y="{b + dy:.1f}" font-size="{size}" fill="{color}" text-anchor="{anchor}">{escape(t)}</text>')

    def note(self, t, line=0, color=MUTED):
        self.out.append(f'<text x="{self.x0 + 12}" y="{self.y0 + self.h - 30 - line * 15}" font-size="11" fill="{color}">{escape(t)}</text>')

    def dot(self, x, z, color, r=4):
        a, b = self.p(x, z)
        self.out.append(f'<circle cx="{a:.1f}" cy="{b:.1f}" r="{r}" fill="{color}" stroke="#fff" stroke-width="2"/>')

    def svg(self):
        g = [f'<g><rect x="{self.x0}" y="{self.y0}" width="{self.w}" height="{self.h}" fill="#fff" stroke="{GRID}"/>',
             f'<clipPath id="c{self.x0}_{self.y0}"><rect x="{self.x0}" y="{self.y0 + 40}" width="{self.w}" height="{self.h - 40}"/></clipPath>',
             f'<text x="{self.x0 + 12}" y="{self.y0 + 20}" font-size="14" font-weight="600" fill="{INK}">{escape(self.title)}</text>',
             f'<text x="{self.x0 + 12}" y="{self.y0 + 35}" font-size="11" fill="{MUTED}">{escape(self.sub)}</text>']
        # 10 m 눈금
        step = 10
        gx0 = math.floor((self.cx - self.w / 2 / self.s) / step) * step
        gz0 = math.floor((self.cz - (self.h - 40) / 2 / self.s) / step) * step
        lines = []
        for k in range(0, 60):
            x = gx0 + k * step
            a, _ = self.p(x, 0)
            if self.x0 <= a <= self.x0 + self.w: lines.append(f'<line x1="{a:.1f}" y1="{self.y0 + 40}" x2="{a:.1f}" y2="{self.y0 + self.h}" stroke="{GRID}"/>')
            z = gz0 + k * step
            _, b = self.p(0, z)
            if self.y0 + 40 <= b <= self.y0 + self.h: lines.append(f'<line x1="{self.x0}" y1="{b:.1f}" x2="{self.x0 + self.w}" y2="{b:.1f}" stroke="{GRID}"/>')
        g.append(f'<g clip-path="url(#c{self.x0}_{self.y0})">' + ''.join(lines) + ''.join(self.out) + '</g>')
        # 축척 막대 10 m
        a = self.x0 + self.w - 20 - 10 * self.s
        b = self.y0 + self.h - 14
        g.append(f'<line x1="{a:.1f}" y1="{b}" x2="{a + 10 * self.s:.1f}" y2="{b}" stroke="{INK}" stroke-width="2"/><text x="{a + 5 * self.s:.1f}" y="{b - 5}" font-size="10" fill="{INK}" text-anchor="middle">10 m</text>')
        g.append('</g>')
        return '\n'.join(g)


def car(pn, x, z, yaw, load_l, load_w, color, label=None, dash=None, op=0.12):
    pn.poly(rect(x, z, CAR_L, CAR_W, yaw), color, color, dash, 2, op)
    if load_l == load_l and load_l > 0:
        pn.poly(rect(x, z, load_l, load_w, yaw), color, 'none', '5 3' if dash is None else dash, 1.5)
    if label: pn.text(x, z, label, color=INK, size=10, dy=4)


def block(pn, x, z, l, w, yaw, label, hit=False):
    pn.poly(rect(x, z, l, w, yaw), RED if hit else MUTED, RED if hit else '#bdbdbd', None, 2 if hit else 1, 0.18 if hit else 0.25)
    pn.text(x, z, label, color=INK, size=10, dy=4)


def main(hits_ac, ev_ac, hits_sn, hits_ap, blocks_csv, out, yaw_sn=None, yaw_ap=None):
    H = rows(hits_ac)
    E = rows(ev_ac)
    dims = {r['block_id']: (float(r['length_m']), float(r['breadth_m'])) for r in rows(blocks_csv)}
    W, PH = 560, 430
    panels = []

    # ── E1 · 차량 1 · B0494 ↔ 통로에 빼 둔 B0444 ──
    r = next(x for x in H if x['time_s'] == '22115390')
    pn = Panel(0, 0, W, PH, 36, 304, 60, 'E1 · 차량 1 · B0494 실음 ↔ 통로에 빼 둔 B0444',
               '22,115,020 B0444를 통로로 뺌 → 22,115,390 실은 채 동쪽으로 나가다 닿음 (깊이 2.3 m · 높이 겹침)')
    block(pn, f(r['parked_x']), f(r['parked_z']), f(r['parked_l']), f(r['parked_w']), f(r['parked_yaw']), 'B0444 (빼 둔 자리)', True)
    car(pn, f(r['prev_x']), f(r['prev_z']), f(r['prev_yaw']), f(r['load_l']), f(r['load_w']), MUTED, None, '3 3', 0.05)
    car(pn, f(r['car_x']), f(r['car_z']), f(r['car_yaw']), f(r['load_l']), f(r['load_w']), BLUE, '차량 1 · B0494')
    pn.text(f(r['car_x']) + 11, f(r['car_z']) - 9, '→ 출차 방향', BLUE, 11)
    pn.note('빼 둔 자리가 기다리던 차의 통로 줄(출차 경로) 위 → 차가 실은 뒤 나가다 닿음')
    panels.append(pn)

    # ── E2 · 차량 5 · B1374 ──
    sel = [x for x in H if 59783200 <= float(x['time_s']) <= 59783500]
    bo = next(e for e in E if e['event'] == 'deadlock_backoff' and e['time_s'] == '59783140')
    pn = Panel(W, 0, W, PH, 278, 284, 70, 'E2 · 차량 5 · B1374 (폭 13.7 m) · 물러나기 뒤 8행',
               f'59,783,140 차량 4에게 비켜 줌: x {float(bo["x"]):.0f} → 동쪽 160 m 물러남 · E2 통로 줄 옆 블록과 화물이 겹침')
    seen = set()
    for x in sel:
        if x['parked_id'] in seen: continue
        seen.add(x['parked_id'])
        block(pn, f(x['parked_x']), f(x['parked_z']), f(x['parked_l']), f(x['parked_w']), f(x['parked_yaw']), x['parked_id'], True)
    for k, x in enumerate(sel):
        last = k == len(sel) - 1
        car(pn, f(x['car_x']), f(x['car_z']), f(x['car_yaw']), f(x['load_l']), f(x['load_w']), ORANGE if not last else BLUE, None, None if last else '4 3', 0.04 if not last else 0.12)
        pn.dot(f(x['car_x']), f(x['car_z']), ORANGE if float(x['time_s']) < 59783350 else BLUE, 3)
    pn.note('차 방향 180°(남쪽)인 채 옆걸음으로 동쪽 E2 통로 줄까지 물러남 → 13.7 m 화물이 줄 옆 블록에 걸침', 1)
    pn.note('주황 = 물러나는 중 · 파랑 = 다시 서쪽으로 돌아오는 중 (차 방향 270°)')
    panels.append(pn)

    # ── E2 · 차량 2 · B1716 ──
    sel = [x for x in H if 73790100 <= float(x['time_s']) <= 73790400]
    pn = Panel(0, PH, W, PH, 282, 288, 70, 'E2 · 차량 2 · B1716 · 물러나기 뒤 6행',
               '73,790,080 차량 4에게 비켜 줌: 차 방향 151°인 채 비스듬히(옆걸음) 물러나 E2_Y2 진입로 블록 3개를 지나감')
    seen = set()
    for x in sel:
        if x['parked_id'] in seen: continue
        seen.add(x['parked_id'])
        block(pn, f(x['parked_x']), f(x['parked_z']), f(x['parked_l']), f(x['parked_w']), f(x['parked_yaw']), x['parked_id'], True)
    for k, x in enumerate(sel):
        back = float(x['time_s']) < 73790300
        car(pn, f(x['car_x']), f(x['car_z']), f(x['car_yaw']), f(x['load_l']), f(x['load_w']), ORANGE if back else BLUE, None, '4 3', 0.05)
        pn.dot(f(x['car_x']), f(x['car_z']), ORANGE if back else BLUE, 3)
    pn.note('주황 = 물러나는 중 (차 방향 151°, 움직임은 동쪽) · 파랑 = 돌아오는 중 (차 방향 260°)')
    panels.append(pn)

    # ── W · 빈 차량 3건 ──
    ws = [x for x in rows(hits_sn) if x['time_s'] in ('5637960', '69702030')] + [x for x in rows(hits_ap) if x['time_s'] == '39233080']
    sub = ' · '.join(f'{x["time_s"]} 깊이 {float(x["depth_m"]):.2f} m' for x in ws)
    pn = Panel(W, PH, W, PH, 0, 4, 1, 'W · 빈 차량 3건 (짐칸 0 m, 블록 밑면 1.0 m)', sub)
    # 세 사례를 나란히: 각 사례 블록 가운데를 원점으로 옮겨 그림
    pn.s = (W / 3) / 52
    yaws = {}
    for src, tag in ((yaw_sn, 'slot_near'), (yaw_ap, 'area_proposed')):
        if src:
            for b in rows(src): yaws[(tag, b['id'])] = float(b['yaw'] or 0)
    names = ['slot_near 5,637,960', 'slot_near 69,702,030', 'area_proposed 39,233,080']
    for k, x in enumerate(ws):
        ox = (k - 1) * (W / 3) / pn.s
        bx, bz = f(x['parked_x']), f(x['parked_z'])
        l, w = dims[x['parked_id']]
        tag = 'slot_near' if k < 2 else 'area_proposed'
        by = yaws.get((tag, x['parked_id']), 0.0)   # 블록 길이 방향 = 그 실행 blocks.csv yaw
        block(pn, ox, 0, l, w, by, x['parked_id'], True)
        # 받침 줄: 블록 가장자리에서 0.7 m 안 (지지대 규칙 grid 3.0 · edge 0.7)
        pn.poly(rect(ox, 0, l - 1.4, w - 1.4, by), AQUA, 'none', '2 2', 1.5)
        car(pn, ox + f(x['car_x']) - bx, f(x['car_z']) - bz, f(x['car_yaw']), 0, 0, BLUE, None)
        pn.text(ox, -18, names[k], INK, 11)
        pn.text(ox, -22, f'깊이 {float(x["depth_m"]):.2f} m < 받침 줄 0.7 m', MUTED, 10)
    pn.note('청록 점선 = 받침 줄(가장자리 0.7 m 안) · 빈 차가 블록 밑(1.0 m)으로 들어간 깊이는 모두 그 바깥')
    panels.append(pn)

    total_h = 2 * PH + 30
    legend = (f'<g font-size="11" fill="{INK}"><rect x="12" y="{2 * PH + 9}" width="14" height="10" fill="{RED}" fill-opacity="0.18" stroke="{RED}" stroke-width="2"/>'
              f'<text x="32" y="{2 * PH + 18}">닿은 놓인 블록</text>'
              f'<rect x="130" y="{2 * PH + 9}" width="14" height="10" fill="{BLUE}" fill-opacity="0.12" stroke="{BLUE}" stroke-width="2"/>'
              f'<text x="150" y="{2 * PH + 18}">차체 22 × 6.5 m (점선 = 실린 블록)</text>'
              f'<text x="420" y="{2 * PH + 18}" fill="{MUTED}">출처: v06 기준 실행(area_corner, 5차와 같은 결과) · slot_near(4차) · area_proposed(5차) static_hits.csv</text></g>')
    svg = (f'<svg xmlns="http://www.w3.org/2000/svg" width="{2 * W}" height="{total_h}" viewBox="0 0 {2 * W} {total_h}" '
           f'font-family="Malgun Gothic, Segoe UI, sans-serif"><rect width="100%" height="100%" fill="#fff"/>'
           + '\n'.join(p.svg() for p in panels) + legend + '</svg>')
    open(out, 'w', encoding='utf-8').write(svg)
    print('wrote', out)


if __name__ == '__main__':
    main(*sys.argv[1:9])
