"""v0.5 비교 시험 교착 위치 지도 (SVG). 표준 라이브러리만.

python -I tools/v05/deadlock_map.py <sitemap.txt> <result_42 폴더> <출력.svg>
sitemap.txt = Unity에서 뽑은 공정 · 도로 · 길 노드 (station|code|name|x0,z0,x1,z1 / road|.. / apron|.. / node|name|x,z|이웃|road)
"""
import json, os, sys, math, html

site, runs, out = sys.argv[1], sys.argv[2], sys.argv[3]
stations, roads, aprons, nodes = [], [], [], {}
for line in open(site, encoding='utf-8'):
    p = line.rstrip('\n').split('|')
    if p[0] == 'station': stations.append((p[1], p[2], [float(v) for v in p[3].split(',')]))
    elif p[0] == 'road': roads.append([float(v) for v in p[1].split(',')])
    elif p[0] == 'apron': aprons.append([float(v) for v in p[1].split(',')])
    elif p[0] == 'node':
        x, z = (float(v) for v in p[2].split(','))
        nodes[p[1]] = (x, z, p[3].split(), p[4] == 'road')

def state(folder):
    """교착 순간 차 위치 (events.csv deadlock_state) · 결과"""
    r = json.load(open(os.path.join(runs, folder, 'result.json'), encoding='utf-8-sig'))
    cars = {}
    for line in open(os.path.join(runs, folder, 'events.csv'), encoding='utf-8-sig'):
        c = line.split(',')
        if len(c) > 10 and c[2] == 'deadlock_state':
            cars[c[4]] = dict(load=c[3], x=float(c[8]), z=float(c[9]), yaw=float(c[10]))
    return r, cars

INK, INK2, SURF = '#191919', '#666666', '#ffffff'
ORANGE, BLUE = '#f47230', '#257de0'
FILL = {'PE': '#fde3d6', 'W': '#e6f0fb', 'E1': '#e6f0fb', 'E2': '#e6f0fb', 'T': '#eeeeee', 'DOCK': '#eef6f1', 'ASM-E': '#f3f3f3', 'PAINT': '#f3f3f3'}
FONT = "font-family='Malgun Gothic, Apple SD Gothic Neo, sans-serif'"
svg = []
W, H = 1600, 900
svg.append(f"<svg xmlns='http://www.w3.org/2000/svg' width='{W}' height='{H}' viewBox='0 0 {W} {H}' {FONT}>")
svg.append(f"<rect width='{W}' height='{H}' fill='{SURF}'/>")

def panel(ox, oy, pw, ph, x0, x1, z0, z1):
    s = min(pw / (x1 - x0), ph / (z1 - z0))
    def T(x, z): return ox + (x - x0) * s, oy + (z1 - z) * s   # 북(+z)이 위
    return T, s

def rect(T, r, **a):
    (ax, ay), (bx, by) = T(r[0], r[3]), T(r[2], r[1])
    attrs = ' '.join(f"{k.replace('_', '-')}='{v}'" for k, v in a.items())
    return f"<rect x='{ax:.1f}' y='{ay:.1f}' width='{bx - ax:.1f}' height='{by - ay:.1f}' {attrs}/>"

def text(x, y, s, size=14, color=INK, anchor='start', weight='normal'):
    return f"<text x='{x:.1f}' y='{y:.1f}' font-size='{size}' fill='{color}' text-anchor='{anchor}' font-weight='{weight}'>{html.escape(s)}</text>"

def car(T, s, c, loaded, color):
    """트랜스포터 22 × 6.5 m. yaw 0 = +z(북), 90 = +x(동)"""
    L, Wd = 22, 6.5
    a = math.radians(c['yaw'])
    fx, fz = math.sin(a), math.cos(a)          # 앞
    rx, rz = math.cos(a), -math.sin(a)         # 오른쪽
    pts = []
    for u, v in ((L / 2, Wd / 2), (L / 2, -Wd / 2), (-L / 2, -Wd / 2), (-L / 2, Wd / 2)):
        pts.append(T(c['x'] + fx * u + rx * v, c['z'] + fz * u + rz * v))
    d = ' '.join(f'{x:.1f},{y:.1f}' for x, y in pts)
    out = [f"<polygon points='{d}' fill='{color if loaded else SURF}' stroke='{color}' stroke-width='3'/>"]
    tip = T(c['x'] + fx * (L / 2 + 9), c['z'] + fz * (L / 2 + 9))
    base = T(c['x'] + fx * (L / 2 + 1), c['z'] + fz * (L / 2 + 1))
    out.append(f"<line x1='{base[0]:.1f}' y1='{base[1]:.1f}' x2='{tip[0]:.1f}' y2='{tip[1]:.1f}' stroke='{color}' stroke-width='3' marker-end='url(#arr{color[1:]})'/>")
    return out

for col in (ORANGE, BLUE, INK):
    svg.append(f"<defs><marker id='arr{col[1:]}' markerWidth='8' markerHeight='8' refX='4' refY='4' orient='auto'><path d='M0,0 L8,4 L0,8 z' fill='{col}'/></marker></defs>")

svg.append(text(40, 46, '블록 야적장 v0.5 비교 시험 · 교착 위치 (42회 모두 같은 곳)', 26, weight='bold'))
svg.append(text(40, 76, '선행탑재 반입대 진입로의 폭 넓은 블록 구간에서, 실린 차와 빈 차가 서로를 기다림. 교착 확정 = 1,800초 넘게 풀리지 않음 (검증 모드, 강제 통과 없음)', 15, INK2))

# ── 왼쪽: 전체 배치도 ──
T, s = panel(40, 110, 700, 740, -310, 380, -10, 400)
for r in aprons: svg.append(rect(T, r, fill='#e4e4e4'))
for r in roads: svg.append(rect(T, r, fill='#d0d0d0'))
for code, name, r in stations:
    svg.append(rect(T, r, fill=FILL.get(code, '#f3f3f3'), stroke='#bdbdbd', stroke_width=1))
    cx, cy = T((r[0] + r[2]) / 2, (r[1] + r[3]) / 2)
    svg.append(text(cx, cy + 5, name, 13 if code != 'PE' else 13, INK if code == 'PE' else INK2, 'middle', 'bold' if code == 'PE' else 'normal'))
zoom = (-185, 138, -25, 200)
svg.append(rect(T, zoom, fill='none', stroke=ORANGE, stroke_width=3))
zx, zy = T(zoom[2], zoom[1])
svg.append(text(zx + 6, zy + 18, '오른쪽 확대', 14, ORANGE, weight='bold'))
bx, by = T(-310, -10)
svg.append(text(40, by + 26, '북쪽이 위 · 좌표 m (Unity x, z)', 12, INK2))

# ── 오른쪽: 확대 ──
ox = 780
svg.append(text(ox, 130, '선행탑재 반입대 진입로 확대 · 교착 순간 (차 2대가 서로 기다림)', 18, weight='bold'))
ZX0, ZX1, ZZ0, ZZ1 = -182, -104, 136, 197
def zoom_panel(px, py, pw, ph, folder, color, segs, title, notes):
    T2, s2 = panel(px, py, pw, ph, ZX0, ZX1, ZZ0, ZZ1)
    (cx0, cy0), (cx1, cy1) = T2(ZX0, ZZ1), T2(ZX1, ZZ0)
    cid = 'c' + folder
    svg.append(f"<defs><clipPath id='{cid}'><rect x='{cx0:.1f}' y='{cy0:.1f}' width='{cx1 - cx0:.1f}' height='{cy1 - cy0:.1f}'/></clipPath></defs>")
    svg.append(f"<rect x='{cx0:.1f}' y='{cy0:.1f}' width='{cx1 - cx0:.1f}' height='{cy1 - cy0:.1f}' fill='#f7f7f7' stroke='#bdbdbd'/>")
    svg.append(f"<g clip-path='url(#{cid})'>")
    for r in aprons + roads: svg.append(rect(T2, r, fill='#d9d9d9'))
    for code, name, r in stations:
        if r[2] > ZX0 and r[0] < ZX1 and r[3] > ZZ0 and r[1] < ZZ1:
            svg.append(rect(T2, r, fill=FILL.get(code, '#f3f3f3'), stroke='#bdbdbd', stroke_width=1))
    svg.append(text(*T2(-180.5, 192), '선행탑재 공정장', 13, INK, weight='bold'))
    svg.append(text(*T2(-180.5, 188.5), '(반입대)', 12, INK2))
    svg.append(text(*T2(-138, 192), '도크 앞마당', 12, INK2))
    for a, b in segs:
        (ax, ay), (bx, by) = T2(*nodes[a][:2]), T2(*nodes[b][:2])
        svg.append(f"<line x1='{ax:.1f}' y1='{ay:.1f}' x2='{bx:.1f}' y2='{by:.1f}' stroke='{color}' stroke-width='22' stroke-opacity='0.28' stroke-linecap='round'/>")
    _, cars = state(folder)
    for c in cars.values():
        if ZX0 < c['x'] < ZX1 and ZZ0 < c['z'] < ZZ1: svg.extend(car(T2, s2, c, bool(c['load']), color))
    for n in ('X1_6', 'R_Q_PE', 'Q_PE'):
        x, y = T2(*nodes[n][:2])
        svg.append(f"<circle cx='{x:.1f}' cy='{y:.1f}' r='5' fill='{SURF}' stroke='{INK}' stroke-width='2'/>")
        svg.append(f"<rect x='{x + 7:.1f}' y='{y - 25:.1f}' width='{len(n) * 8 + 6}' height='17' fill='{SURF}' fill-opacity='0.85'/>")
        svg.append(text(x + 10, y - 12, n, 12, INK))
    ex, ey = T2(ZX1, 155)
    svg.append(text(ex - 6, ey - 16, 'X1_4 (x −40) 쪽 →', 12, INK2, 'end'))
    svg.append('</g>')
    svg.append(text(px, py - 8, title, 15, INK, weight='bold'))
    for k, nline in enumerate(notes): svg.append(text(px, py + ph + 20 + k * 19, nline, 13, INK2 if k else INK))
zoom_panel(ox, 165, 380, 300, 'd0_h0_slot_near', ORANGE, [('X1_6', 'X1_4')],
    '① 구간 X1_4 ~ X1_6 (28회)', ['slot_near · slot_round · area_corner · area_proposed',
     '칠한 차: 폭 넓은 블록을 싣고 반입대로, 구간이 비기를 기다림', '빈 차: X1_6(구간 끝)에 서서 블록 차가 지나가기를 기다림'])
zoom_panel(ox + 410, 165, 380, 300, 'd0_h0_slot_due', BLUE, [('R_Q_PE', 'X1_6')],
    '② 구간 R_Q_PE ~ X1_6 (14회)', ['slot_due · slot_proposed',
     '칠한 차: X1_6에서 반입대로 올라가려고 구간이 비기를 기다림', '빈 차: R_Q_PE(구간 끝)에 서서 블록 차가 지나가기를 기다림'])
# 범례 · 설명
ly = 562
svg.append(f"<rect x='{ox}' y='{ly - 10}' width='36' height='13' fill='{INK2}' stroke='{INK2}' stroke-width='3'/>")
svg.append(text(ox + 46, ly + 2, '칠한 차 = 폭 14 m 초과 블록을 실은 차 (폭 넓은 블록은 구간에 혼자 들어가야 함)', 13))
svg.append(f"<rect x='{ox + 0}' y='{ly + 14}' width='36' height='13' fill='{SURF}' stroke='{INK2}' stroke-width='3'/>")
svg.append(text(ox + 46, ly + 26, '빈 차 = 반입대에 블록을 내리고 나오는 차. 화살표 = 차 앞쪽, 크기 22 × 6.5 m 실제 비율', 13))
svg.append(text(ox + 46, ly + 48, '빈 차가 비켜야 할 쪽으로 판정되지만, 「폭 넓은 블록 기다림」 상태에서는 뒤로 물러나기가 돌지 않아 고리가 풀리지 않음', 13, INK2))
ly += 86
rows = [('방식', '교착 일차', '인계 완료', '구간')]
for m in ('slot_near', 'slot_round', 'slot_due', 'slot_proposed', 'area_corner', 'area_proposed'):
    r, _ = state('d0_h0_' + m)
    rows.append((m, f"{r['sim_s'] / 86400:.1f}", str(r['completed_count']), r['resource'].replace('wide_segment ', '')))
xs = (ox, ox + 190, ox + 300, ox + 410)
for i, row in enumerate(rows):
    for x, v in zip(xs, row):
        svg.append(text(x, ly + i * 24, v, 14, INK if i else INK2, weight='bold' if i == 0 else 'normal'))
svg.append(f"<line x1='{ox}' y1='{ly + 7}' x2='{ox + 600}' y2='{ly + 7}' stroke='#d0d0d0'/>")
svg.append(text(ox, ly + len(rows) * 24 + 6, '같은 방식은 7개 조건에서 같은 시각 · 같은 차로 끝남 (교착이 중단 구간 200일보다 앞, 고정 시드 · 고정 걸음)', 13, INK2))
svg.append('</svg>')
open(out, 'w', encoding='utf-8').write('\n'.join(svg))
print('ok', out)
