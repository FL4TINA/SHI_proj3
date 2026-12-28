"""
블록 제원 문서(docs/block-spec.html) 만들기 (2026-12-14).
입력: Unity에서 뽑은 data.json(카탈로그 값 · 모델 메시 정보 · 표본 2만 개 · 야적장 칸)과 썸네일 <id>.jpg 폴더,
      RB 블록 정보 Art/ShipyardBlocks/ModelsRB/rb_blocks.json, 옛 블록 정보 Art/ShipyardBlocks/Models/blocks.json
  python -I docs/tools/make_block_spec.py <data 폴더> docs/block-spec.html
썸네일은 HTML 안에 base64로 넣어 파일 하나로 만든다.
"""
import base64, collections, html, json, os, sys

src, out = sys.argv[1], sys.argv[2]
root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
art = os.path.join(root, "Unity", "SHI_Proj3", "Assets", "_Project", "Art", "ShipyardBlocks")
D = json.load(open(os.path.join(src, "data.json"), encoding="utf-8"))
RB = {int(b["id"][2:]): b for b in json.load(open(os.path.join(art, "ModelsRB", "rb_blocks.json"), encoding="utf-8"))}
OLD = {100 + int(b["file"][4:6]): b for b in json.load(open(os.path.join(art, "Models", "blocks.json"), encoding="utf-8"))}

types = {t["code"]: t for t in D["types"]}
shapes = D["shapes"]
K = D["curvedK"]
DMIN, DMAX, HJ, HMIN, HMAX, WJ, CADD = 0.576, 0.633, 0.3, 2.0, 5.0, 0.05, 1.0
KIND_KO = {"open": "열린 바닥", "tank": "탱크", "deck": "갑판", "hatch": "해치", "trunk": "트렁크", "side": "선측", "shell": "외판", "corrug": "주름판",
           "hopper": "호퍼", "bow": "선수", "stern": "선미", "machine": "기관실", "house": "거주구", "join": "결합", "flat": "평블록", "curved": "곡블록", "solid": "입체"}

def e(s): return html.escape(str(s))
def f(v, d=1): return f"{v:,.{d}f}"
def label(sh): return f"RB{sh['id']:02d}" if sh["id"] < 100 else f"Blk{sh['id'] - 100:02d}"

# 정확한 출현 확률 (카탈로그 식): P(모양) = Σ 코드 비율 × 모양 가중치 / 그 코드에 허용된 가중치 합
def wt(sh): return sh["weight"] * (K if sh["curved"] else 1.0)
allowed = {c: [s for s in shapes if c in s["codes"]] for c in types}
p_shape = collections.Counter(); p_pair = {}
for c, t in types.items():
    tot = sum(wt(s) for s in allowed[c])
    for s in allowed[c]:
        p = t["share"] * wt(s) / tot
        p_shape[s["id"]] += p; p_pair[(s["id"], c)] = p

# 표본 2만 개
S = D["samples"]; N = len(S)
by_shape = collections.defaultdict(list); by_code = collections.defaultdict(list)
for sid, code, h, w in S:
    by_shape[sid].append((code, h, w)); by_code[code].append((sid, h, w))
ws = [x[3] for x in S]; hs = [x[2] for x in S]
n_old = sum(1 for x in S if x[0] > 100)
n_curved = sum(1 for x in S if next(s for s in shapes if s["id"] == x[0])["curved"])

def h_range(sh, code):
    if sh["id"] > 100:
        base = types[code]["H"] + (CADD if sh["curved"] else 0)
    else:
        base = sh["H0"]
    return max(HMIN, min(HMAX, base - HJ)), max(HMIN, min(HMAX, base + HJ))

def w_range(sh, code):
    t = types[code]; a = t["L"] * t["B"]
    if sh["id"] > 100: return a * DMIN, a * DMAX
    lo, hi = h_range(sh, code); v0 = sh["L0"] * sh["B0"] * sh["H0"]
    return sh["W0"] * a * lo / v0 * (1 - WJ), sh["W0"] * a * hi / v0 * (1 + WJ)

def img(sid):
    p = os.path.join(src, f"{sid}.jpg")
    return "data:image/jpeg;base64," + base64.b64encode(open(p, "rb").read()).decode() if os.path.exists(p) else ""

def swatches(sh):
    out = []
    for m in sh.get("mats", []):
        name, col = m.split("#")
        role = name.split("_", 1)[1] if name.startswith("RB") else name
        out.append(f'<span class="sw" style="background:#{col}" title="{e(name)} #{col}"></span><span class="swl">{e(role)}</span>')
    return " ".join(out)

def bar(v, vmax, cls=""):
    return f'<span class="bar {cls}" style="width:{max(1.5, 100 * v / vmax):.1f}%"></span>'

# ───────── 문서 ─────────
H = []
A = H.append
A("""<!DOCTYPE html>
<html lang="ko">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>가상 조선소 블록 제원 · Unity에서 쓰는 모양 44종과 크기 코드 16종</title>
<style>
  body { font-family: "Pretendard", "Malgun Gothic", system-ui, sans-serif; color: #2B2521; background: #FAF8F5; margin: 0; line-height: 1.6; }
  main { max-width: 1080px; margin: 0 auto; padding: 32px 20px 70px; }
  h1 { font-size: 26px; margin: 0 0 4px; }
  .sub { color: #6B6560; margin: 0 0 24px; }
  h2 { font-size: 20px; margin: 40px 0 10px; padding-bottom: 6px; border-bottom: 2px solid #FF731A; }
  h3 { font-size: 16px; margin: 22px 0 8px; }
  table { border-collapse: collapse; width: 100%; margin: 8px 0 12px; font-size: 13.5px; background: #fff; }
  th, td { border: 1px solid #E2DDD6; padding: 6px 9px; text-align: left; vertical-align: top; }
  th { background: #F1ECE5; font-weight: 600; white-space: nowrap; }
  td.num, th.num { text-align: right; white-space: nowrap; font-variant-numeric: tabular-nums; }
  code { font-family: Consolas, monospace; font-size: 12.5px; background: #EFEAE3; padding: 1px 5px; border-radius: 3px; }
  .note { background: #FFF6E5; border-left: 4px solid #FFC400; padding: 10px 14px; font-size: 14px; margin: 12px 0; }
  .todo { background: #FDEDEC; border-left: 4px solid #D9231A; padding: 10px 14px; font-size: 14px; margin: 12px 0; }
  ul, ol { padding-left: 22px; } li { margin: 4px 0; }
  .kpis { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 10px; margin: 14px 0; }
  .kpi { background: #fff; border: 1px solid #E2DDD6; border-radius: 6px; padding: 10px 12px; }
  .kpi b { display: block; font-size: 22px; font-variant-numeric: tabular-nums; }
  .kpi span { color: #6B6560; font-size: 12.5px; }
  .tag { display: inline-block; font-size: 11.5px; padding: 0 6px; border-radius: 3px; background: #2B2521; color: #fff; margin-right: 3px; white-space: nowrap; }
  .tag.c { background: #9E5238; } .tag.o { background: #6B6E73; } .tag.n { background: #3366B2; }
  .bar { display: inline-block; height: 9px; background: #FF731A; border-radius: 2px; vertical-align: middle; }
  .bar.g { background: #6B94AD; }
  td.barcell { width: 26%; }
  .card { display: grid; grid-template-columns: 300px 1fr; gap: 16px; background: #fff; border: 1px solid #E2DDD6; border-radius: 8px; padding: 14px; margin: 14px 0; }
  .card img { width: 300px; height: auto; border-radius: 4px; border: 1px solid #EEE8E0; }
  .card h3 { margin: 0 0 6px; }
  .card table { font-size: 12.5px; margin: 6px 0; }
  .card .meta td:first-child { color: #6B6560; width: 120px; white-space: nowrap; }
  .sw { display: inline-block; width: 13px; height: 13px; border-radius: 2px; border: 1px solid #0003; vertical-align: -2px; }
  .swl { font-size: 12px; color: #6B6560; margin-right: 6px; }
  .toc a { color: #2B2521; } .toc { columns: 2; font-size: 14px; }
  .grid-idx { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 8px; }
  .grid-idx a { display: block; background: #fff; border: 1px solid #E2DDD6; border-radius: 6px; padding: 4px; text-decoration: none; color: #2B2521; font-size: 12px; }
  .grid-idx img { width: 100%; border-radius: 3px; }
  .formula { font-family: Consolas, monospace; background: #fff; border: 1px solid #E2DDD6; padding: 8px 12px; border-radius: 4px; font-size: 13px; }
  @media (max-width: 760px) { .card { grid-template-columns: 1fr; } .card img { width: 100%; } .toc { columns: 1; } }
</style>
</head>
<body>
<main>
""")
A(f"""<h1>가상 조선소 블록 제원 — Unity에서 쓰는 모양 44종 · 크기 코드 16종</h1>
<p class="sub">ShipyardSite 장면 (Unity 6 WebGL) · 2026-12-14 · 카탈로그 v{e(D['version'])} · 기준 코드 <code>Scripts/Core/BlockCatalog.cs</code> · 이 문서는 <code>docs/tools/make_block_spec.py</code>가 Unity 값에서 만든다</p>
<div class="note"><b>블록 하나 = 크기 코드(바닥을 얼마나 차지하나) + 모양(위에서 어떻게 생겼나).</b>
모양은 Blender 모델이고, 크기 코드의 길이 · 폭으로 늘이거나 줄여서 놓는다. 모양은 팀 RB 블록 30종(RB01 ~ RB30)과 예전에 만든 블록 14종(Blk01 ~ Blk14, 번호 101 ~ 114)을 같이 쓴다.
아래 숫자는 모두 우리 가상 값이며, 팀 확인이 필요한 값은 맨 끝 「팀 확인」에 모았다.</div>
""")
A(f"""<div class="kpis">
<div class="kpi"><b>44</b><span>모양 (RB 30 + 옛 14)</span></div>
<div class="kpi"><b>16</b><span>크기 코드 (B10x6 ~ B30x6)</span></div>
<div class="kpi"><b>{f(D['slotSize'][0],0)} × {f(D['slotSize'][1],0)} m</b><span>야적장 한 칸</span></div>
<div class="kpi"><b>{D['slotCount']}</b><span>야적장 칸 (3곳)</span></div>
<div class="kpi"><b>{f(sum(ws)/N,0)} t</b><span>평균 중량 (표본 {N:,}개)</span></div>
<div class="kpi"><b>{f(min(ws),0)} ~ {f(max(ws),0)} t</b><span>중량 범위 (표본)</span></div>
<div class="kpi"><b>{100*n_curved/N:.1f} %</b><span>곡블록 비율 (목표 15 %)</span></div>
<div class="kpi"><b>{100*n_old/N:.1f} %</b><span>옛 블록 비율</span></div>
</div>
<div class="toc"><ol>
<li><a href="#rule">블록을 만드는 순서와 식</a></li>
<li><a href="#codes">크기 코드 16종</a></li>
<li><a href="#index">모양 한눈에 보기 (44종)</a></li>
<li><a href="#rb">RB 블록 30종 상세</a></li>
<li><a href="#old">옛 블록 14종 상세</a></li>
<li><a href="#matrix">모양 × 크기 코드 허용표</a></li>
<li><a href="#yard">야적장 칸 규격</a></li>
<li><a href="#stats">표본 통계 (2만 개)</a></li>
<li><a href="#unity">Unity 파일 · 코드 위치</a></li>
<li><a href="#history">바뀐 이력</a></li>
<li><a href="#todo">팀 확인</a></li>
</ol></div>
""")

# 1 규칙
A(f"""<h2 id="rule">1. 블록을 만드는 순서와 식</h2>
<ol>
<li><b>크기 코드 뽑기</b>: 16종을 출현 비율(아래 표, 합 1)대로.</li>
<li><b>모양 뽑기</b>: 그 코드를 허용하는 모양들 중에서 기본 가중치대로. 곡면 모양은 가중치 × <b>{K:.3f}</b>
 (전체 곡블록이 15 %가 되도록 이분 탐색으로 구한 보정 계수, <code>CurvedWeightFactor</code>).</li>
<li><b>높이 · 중량</b>: 모양 종류에 따라 식이 다르다.</li>
<li><b>모델 맞추기</b>: Blender 모델을 길이 → 뽑힌 코드 L, 폭 → B, 높이 → 뽑힌 높이로 늘이고 줄인다 (축마다 따로, <code>SiteBlock.Create</code>). 바닥 가운데가 블록 원점.</li>
</ol>
<table>
<tr><th></th><th>RB 블록 (1 ~ 30)</th><th>옛 블록 (101 ~ 114)</th></tr>
<tr><td>허용 크기 코드</td><td>원래 크기와 가로세로 비율 ±20 %, 바닥 면적 0.7 ~ 1.45배인 코드 + 가장 가까운 코드</td><td>v1 카탈로그(7종) 그대로</td></tr>
<tr><td>높이</td><td><div class="formula">h = clamp(H0 ± 0.3, 2, 5)</div>H0 = 모델 원래 높이</td><td><div class="formula">h = clamp(H코드 ± 0.3 (+1 곡면), 2, 5)</div>H코드 = v1 코드 기준 높이</td></tr>
<tr><td>중량 (t)</td><td><div class="formula">W = W0 × (L·B·h) / (L0·B0·H0) × (1 ± 0.05)</div>원래 중량을 늘인 부피 비율만큼 보정 (팀 답 3)</td><td><div class="formula">W = L·B × 0.576 ~ 0.633 t/m²</div>v1 규칙 (바닥 면적 × 밀도)</td></tr>
<tr><td>자세</td><td>모델 그대로 (이미 눕힌 자세)</td><td>선수(111) · 선미(112)만 옆으로 눕힘 (모델 길이 축 기준 ∓90°)</td></tr>
</table>
<ul>
<li>배치 회전은 0° / 90°만. 길이(긴 변) = 트랜스포터 진행 방향(블록 로컬 z). 높이는 2D 배치 제약에 쓰지 않음 (영상 · 시각화용).</li>
<li>색: 이름에 <code>Paint</code>가 든 재질 슬롯은 조립 중 강재색(흑피 철판 #54595E)으로 시작해 도장이 끝나면 모델 원래 색이 된다. 용접(<code>Weld</code>) · 짙은 부재(<code>BK_Dark</code>)는 처음부터 원래 색.</li>
<li>난수는 시드 고정 (<code>System.Random</code>) → 같은 시드면 같은 블록 순서.</li>
</ul>
""")

# 2 코드
A("""<h2 id="codes">2. 크기 코드 16종</h2>
<p>길이 · 폭은 m (2 m 격자). 「기준 높이」는 옛 블록에만 쓰는 v1 값. 「허용 모양」은 그 코드로 나올 수 있는 모양 수(RB / 옛). 표본은 2만 개 중 비율과 평균 중량.</p>
<table><tr><th>코드</th><th class="num">길이 × 폭</th><th class="num">면적 m²</th><th class="num">출현 비율</th><th class="barcell"></th><th class="num">기준 높이</th><th class="num">허용 모양 RB / 옛</th><th class="num">표본 비율</th><th class="num">표본 평균 중량</th><th>구분</th></tr>""")
V1 = {"B12x10", "B14x12", "B16x12", "B18x12", "B16x16", "B18x16", "B20x16"}
smax = max(t["share"] for t in types.values())
for c, t in types.items():
    rbn = sum(1 for s in allowed[c] if s["id"] < 100); oln = len(allowed[c]) - rbn
    bc = by_code[c]
    kind = '<span class="tag o">v1</span>' if c in V1 else '<span class="tag n">v2 새 코드</span>'
    if c == "B16x16": kind = '<span class="tag o">v1</span> 옛 블록 때문에 다시 넣음'
    A(f"<tr><td><code>{c}</code></td><td class='num'>{f(t['L'],0)} × {f(t['B'],0)}</td><td class='num'>{f(t['L']*t['B'],0)}</td><td class='num'>{100*t['share']:.1f} %</td><td class='barcell'>{bar(t['share'], smax)}</td>"
      f"<td class='num'>{(f(t['H'],1)+' m') if t['H'] else '–'}</td><td class='num'>{rbn} / {oln}</td><td class='num'>{100*len(bc)/N:.1f} %</td><td class='num'>{f(sum(x[2] for x in bc)/len(bc),0)} t</td><td>{kind}</td></tr>")
A("</table>")

# 3 한눈에
A('<h2 id="index">3. 모양 한눈에 보기 (44종)</h2><p>그림을 누르면 상세로. 그림은 Unity에서 모델을 원래 크기 그대로 찍은 것 (색은 도장 끝난 색).</p><div class="grid-idx">')
for s in shapes:
    A(f'<a href="#s{s["id"]}"><img src="{img(s["id"])}" alt="{e(s["name"])}"><b>{label(s)}</b> {e(s["name"])}<br>출현 {100*p_shape[s["id"]]:.2f} %</a>')
A("</div>")

# 4/5 카드
def card(s):
    sid = s["id"]; old = sid > 100
    info = OLD.get(sid) if old else RB.get(sid)
    tags = ('<span class="tag c">곡면</span>' if s["curved"] else '<span class="tag">평 · 입체</span>') + (' <span class="tag o">옛 블록</span>' if old else ' <span class="tag n">RB</span>')
    if old:
        dims = f"{f(info['length_m'])} × {f(info['width_m'])} × {f(info['height_m'])} m (모델)"
        kind = KIND_KO.get(info.get("block_type", ""), info.get("block_type", ""))
        w0 = "– (바닥 면적 × 밀도로 계산)"
    else:
        dims = f"{f(s['L0'])} × {f(s['B0'])} × {f(s['H0'])} m"
        kind = KIND_KO.get(info["kind"], info["kind"])
        w0 = f"{f(s['W0'],0)} t (팀 blend 「가상 중량」) · {s['W0']/(s['L0']*s['B0']):.3f} t/m²"
    sm = by_shape.get(sid, [])
    rows = []
    for c in s["codes"]:
        t = types[c]
        sl, sb_ = (t["L"] / s["L0"], t["B"] / s["B0"]) if not old else (t["L"] / info["length_m"], t["B"] / info["width_m"])
        hl, hh = h_range(s, c); wl, wh = w_range(s, c)
        n = sum(1 for x in sm if x[0] == c)
        rows.append(f"<tr><td><code>{c}</code></td><td class='num'>{f(t['L'],0)} × {f(t['B'],0)}</td><td class='num'>× {sl:.2f} / × {sb_:.2f}</td><td class='num'>{f(hl)} ~ {f(hh)} m</td>"
                    f"<td class='num'>{f(wl,0)} ~ {f(wh,0)} t</td><td class='num'>{100*p_pair[(sid,c)]:.2f} %</td><td class='num'>{n}</td></tr>")
    sw = [x[2] for x in sm]
    A(f"""<div class="card" id="s{sid}"><div><img src="{img(sid)}" alt="{e(s['name'])}"></div><div>
<h3>{label(s)} · {e(s['name'])} {tags}</h3>
<table class="meta">
<tr><td>형상 유형</td><td>{e(kind)}</td></tr>
<tr><td>모델 원래 크기</td><td>{dims} <span class="swl">(길이 × 폭 × 높이, Unity 측정 {' × '.join(f(v) for v in s['size'])} m: x · y · z)</span></td></tr>
<tr><td>원래 중량</td><td>{w0}</td></tr>
<tr><td>기본 가중치</td><td>{f(s['weight'],1)}{' × 곡면 보정 %.3f = %.2f' % (K, s['weight']*K) if s['curved'] else ''} · 출현 확률 <b>{100*p_shape[sid]:.2f} %</b> (표본 {len(sm)}개 = {100*len(sm)/N:.2f} %)</td></tr>
<tr><td>표본 중량</td><td>{(f(min(sw),0)+' ~ '+f(max(sw),0)+' t, 평균 '+f(sum(sw)/len(sw),0)+' t') if sw else '–'}</td></tr>
<tr><td>모델 파일</td><td><code>{e(s.get('file',''))}</code> · 삼각형 {s.get('tris',0):,}</td></tr>
<tr><td>재질</td><td>{swatches(s)}</td></tr>
</table>
<table><tr><th>허용 코드</th><th class="num">L × B</th><th class="num">늘이는 배율 길이 / 폭</th><th class="num">높이</th><th class="num">중량 범위</th><th class="num">출현 확률</th><th class="num">표본</th></tr>
{''.join(rows)}</table>
</div></div>""")

A('<h2 id="rb">4. RB 블록 30종 상세</h2><p>팀 「조선소 블록 30종」 blend (<code>blender/ship_blocks_rb30.blend</code>)의 사용자 속성(블록 ID · 길이 · 폭 · 높이 · 가상 중량 · 형상 유형)을 그대로 씀. '
  '배율이 1보다 크면 늘린 것, 작으면 줄인 것.</p>')
for s in shapes:
    if s["id"] < 100: card(s)
A('<h2 id="old">5. 옛 블록 14종 상세</h2><p>2026-12-13에 Blender로 만든 블록 (<code>Art/ShipyardBlocks/Models/Blk_*</code>). 원래 중량이 없어 v1 규칙(바닥 면적 × 밀도)으로 중량을 정한다. '
  '배율은 모델 크기 기준.</p>')
for s in shapes:
    if s["id"] > 100: card(s)

# 6 행렬
A('<h2 id="matrix">6. 모양 × 크기 코드 허용표</h2><p>칸 숫자 = 그 조합의 출현 확률 %. 빈칸은 허용 안 됨.</p><div style="overflow-x:auto"><table><tr><th>모양</th>')
for c in types: A(f"<th class='num' style='font-size:11px'>{c[1:]}</th>")
A("<th class='num'>합</th></tr>")
for s in shapes:
    A(f"<tr><td style='white-space:nowrap'><a href='#s{s['id']}'>{label(s)}</a> {e(s['name'][:14])}</td>")
    for c in types:
        p = p_pair.get((s["id"], c))
        A(f"<td class='num' style='background:rgba(255,115,26,{min(0.85, p*60):.2f})'>{100*p:.2f}</td>" if p else "<td></td>")
    A(f"<td class='num'><b>{100*p_shape[s['id']]:.2f}</b></td></tr>")
A("</table></div>")

# 7 야적장
sl, sw_ = D["slotSize"]
A(f"""<h2 id="yard">7. 야적장 칸 규격</h2>
<table class="meta">
<tr><td>한 칸</td><td><b>{f(sl,0)} × {f(sw_,0)} m</b> = 가장 긴 코드 {f(D['maxL'],0)} m · 가장 넓은 코드 {f(D['maxB'],0)} m + 사방 여유 {f(D['margin'],0)} m (팀 답 2 「칸 키우기」. 전에는 22 × 18 m)</td></tr>
<tr><td>통로 폭</td><td>{f(D['lane'],0)} m (트랜스포터 차폭 5 ~ 6 m + 양옆 1 m, 팀 가정)</td></tr>
<tr><td>칸 놓는 법</td><td>칸 긴 변이 통로와 직각. 통로 하나에 양쪽 줄 (줄 순서 R · L · R …), 칸 사이 간격 = 칸 폭. 칸이 정해진 뒤 블록은 길이 방향을 칸 긴 변에 맞춰 놓는다 (<code>SiteRoutes.Yard</code>)</td></tr>
</table>
<table><tr><th>야적장</th><th class="num">크기</th><th class="num">칸</th></tr>""")
for y in D["yards"]:
    A(f"<tr><td>{e(y['name'])}</td><td class='num'>{f(y['w'],0)} × {f(y['d'],0)} m</td><td class='num'>{y['slots']}</td></tr>")
A(f"<tr><td><b>합</b></td><td></td><td class='num'><b>{D['slotCount']}</b></td></tr></table>")
A("<p>가장 큰 블록(B28x18)이 들어가도 사방 1 m가 남는다. 작은 블록(B10x6)은 칸의 약 9 %만 차지한다 → 칸 수가 54 → 31로 줄어 적치장이 빨리 찬다.</p>")

# 8 통계
A(f'<h2 id="stats">8. 표본 통계 ({N:,}개, 시드 2026)</h2><h3>중량 분포</h3><table><tr><th class="num">중량 (t)</th><th class="num">개수</th><th class="barcell"></th><th class="num">비율</th></tr>')
bins = list(range(0, 420, 25)); hist = collections.Counter(min(int(w // 25), len(bins) - 1) for w in ws)
hmax_ = max(hist.values())
for i, lo in enumerate(bins):
    if hist[i] == 0 and lo > max(ws): continue
    A(f"<tr><td class='num'>{lo} ~ {lo+25}</td><td class='num'>{hist[i]:,}</td><td class='barcell'>{bar(hist[i], hmax_)}</td><td class='num'>{100*hist[i]/N:.1f} %</td></tr>")
A("</table><h3>높이 분포</h3><table><tr><th class='num'>높이 (m)</th><th class='num'>개수</th><th class='barcell'></th><th class='num'>비율</th></tr>")
hb = collections.Counter(min(int((h - 2) // 0.5), 5) for h in hs); hbm = max(hb.values())
for i in range(6):
    A(f"<tr><td class='num'>{2+0.5*i:.1f} ~ {2.5+0.5*i:.1f}</td><td class='num'>{hb[i]:,}</td><td class='barcell'>{bar(hb[i], hbm, 'g')}</td><td class='num'>{100*hb[i]/N:.1f} %</td></tr>")
A("</table>")
rbw = [x[3] for x in S if x[0] < 100]; olw = [x[3] for x in S if x[0] > 100]
A(f"""<table><tr><th></th><th class="num">개수</th><th class="num">비율</th><th class="num">평균 중량</th><th class="num">범위</th></tr>
<tr><td>RB 블록</td><td class="num">{len(rbw):,}</td><td class="num">{100*len(rbw)/N:.1f} %</td><td class="num">{f(sum(rbw)/len(rbw),0)} t</td><td class="num">{f(min(rbw),0)} ~ {f(max(rbw),0)} t</td></tr>
<tr><td>옛 블록</td><td class="num">{len(olw):,}</td><td class="num">{100*len(olw)/N:.1f} %</td><td class="num">{f(sum(olw)/len(olw),0)} t</td><td class="num">{f(min(olw),0)} ~ {f(max(olw),0)} t</td></tr>
<tr><td>곡블록</td><td class="num">{n_curved:,}</td><td class="num">{100*n_curved/N:.1f} %</td><td></td><td></td></tr></table>""")

# 9 Unity
A("""<h2 id="unity">9. Unity 파일 · 코드 위치</h2><table>
<tr><th>무엇</th><th>어디</th></tr>
<tr><td>크기 코드 · 모양 표, 뽑기 식</td><td><code>Assets/_Project/Scripts/Core/BlockCatalog.cs</code> (v2.0)</td></tr>
<tr><td>모델 늘이기 · 눕히기 · 도장 색</td><td><code>Scripts/ShipyardSite/SiteMovers.cs</code> (<code>SiteBlock.Create</code>, <code>Lie</code>, <code>SetPaint</code>)</td></tr>
<tr><td>모양 번호 → 모델</td><td><code>ShipyardSim.ModelOf</code>: 1 ~ 30 → <code>RB01_…</code>, 101 ~ 114 → <code>Blk_01_…</code></td></tr>
<tr><td>야적장 칸 계산</td><td><code>Scripts/ShipyardSite/SiteRoutes.cs</code> (<code>Yard</code>)</td></tr>
<tr><td>RB 모델</td><td><code>Art/ShipyardBlocks/ModelsRB/RB01_open.fbx</code> … <code>RB30_deck.fbx</code>, 치수표 <code>rb_blocks.json</code></td></tr>
<tr><td>옛 모델</td><td><code>Art/ShipyardBlocks/Models/Blk_01_…fbx</code> … <code>Blk_14_…fbx</code>, 치수표 <code>blocks.json</code></td></tr>
<tr><td>RB 내보내기 스크립트</td><td><code>blender/tools/export_rb_blocks.py</code> (Blender CLI: 원점 바닥 가운데, 재질 역할 4개로 합침, 색 sRGB → 선형)</td></tr>
<tr><td>블록 모델 등록 · 처음 적치장</td><td>메뉴 <code>SHI/Shipyard Blocks/Put Blocks In Stockyard</code>, <code>Refill Stockyard</code></td></tr>
<tr><td>전시 (RB 30종 원래 크기)</td><td>메뉴 <code>SHI/Shipyard Blocks/Place Showcase In Shipyard Site</code> → 장면 루트 <code>BlockShowcase</code> (큰길 남쪽 x −56 ~ 62, z 17 ~ 124)</td></tr>
<tr><td>장면에 놓인 블록 값</td><td>블록마다 <code>SiteBlockInfo</code>: Id · SizeCode · ShapeId · ShapeName · Curved · LengthM · WidthM · HeightM · WeightT · Slot</td></tr>
<tr><td>이 문서 다시 만들기</td><td>Unity에서 data.json · 썸네일 뽑기 → <code>python -I docs/tools/make_block_spec.py &lt;폴더&gt; docs/block-spec.html</code></td></tr>
</table>""")

# 10 이력
A("""<h2 id="history">10. 바뀐 이력</h2><table>
<tr><th>날짜</th><th>버전</th><th>내용</th></tr>
<tr><td>2026-12-13</td><td>v1.0</td><td>팀 문서 「테트리스 블록 7종」: 크기 코드 7종(B12x10 ~ B20x16), 모양 14종(Blender 옛 블록), 높이 = 코드 기준 ± 0.3 m, 중량 = 면적 × 0.576 ~ 0.633 t/m², 선수 · 선미 눕힘, 칸 22 × 18 m · 54칸</td></tr>
<tr><td>2026-12-14</td><td>v2.0</td><td>팀 답: ① 코드 표를 새 블록에 맞춰 넓힘 (15종, B10x6 ~ B28x18 + B30x6) ② 칸 키움 (32 × 20 m · 31칸) ③ 크기 보정 중량 ④ 코드에 맞춰 늘이고 줄임 ⑤ 새 블록은 RB (SB <code>Ship_block30</code>은 안 씀). 블록 색을 진하게 (blend 색을 sRGB로 봄)</td></tr>
<tr><td>2026-12-14</td><td>v2.0 + 옛 블록</td><td>옛 블록 14종을 RB와 같이 씀 (사용자 결정 옵션 1: 옛 가중치 그대로 → 약 1/3). 옛 블록 때문에 B16x16 다시 넣음 (6 %, B18x12 14 → 12 %, B20x16 16 → 12 %에서 뺌) → 코드 16종</td></tr>
</table>""")

# 11 TODO
A("""<h2 id="todo">11. 팀 확인</h2><div class="todo"><ul>
<li>옛 블록 14종을 RB와 섞어 쓰는 것 자체 (지금 약 1/3)</li>
<li>새 코드(v2) 9종의 출현 비율과 B16x16 6 % — 우리 가정</li>
<li>RB15 ~ RB30의 기본 가중치와 곡면 여부 — 우리 가정 (RB01 ~ RB14는 옛 14종 값을 비슷한 모양에 옮김)</li>
<li>RB 허용 코드 규칙 (비율 ±20 %, 면적 0.7 ~ 1.45배)과 늘이는 배율 한계 — 지금 가장 큰 배율은 아래 표 참고</li>
<li>중량 보정 식 (부피 비율 × ± 5 %): 판 두께가 같다고 보면 면적 비율이 더 맞을 수 있음</li>
<li>칸 크기를 가장 큰 코드 기준 한 가지로 할지, 큰 칸 · 작은 칸 두 가지로 나눌지</li>
</ul></div>""")
ext = []
for s in shapes:
    for c in s["codes"]:
        t = types[c]
        L0 = s["L0"] if s["id"] < 100 else OLD[s["id"]]["length_m"]; B0 = s["B0"] if s["id"] < 100 else OLD[s["id"]]["width_m"]
        ext.append((max(t["L"] / L0, L0 / t["L"], t["B"] / B0, B0 / t["B"]), s, c, t["L"] / L0, t["B"] / B0))
ext.sort(key=lambda x: -x[0])
A("<h3>늘이는 배율이 가장 큰 조합 10개</h3><table><tr><th>모양</th><th>코드</th><th class='num'>길이 배율</th><th class='num'>폭 배율</th><th class='num'>출현 확률</th></tr>")
for m, s, c, a, b in ext[:10]:
    A(f"<tr><td><a href='#s{s['id']}'>{label(s)}</a> {e(s['name'])}</td><td><code>{c}</code></td><td class='num'>× {a:.2f}</td><td class='num'>× {b:.2f}</td><td class='num'>{100*p_pair[(s['id'],c)]:.2f} %</td></tr>")
A("</table></main></body></html>")

open(out, "w", encoding="utf-8").write("\n".join(H))
print("wrote", out, os.path.getsize(out))
