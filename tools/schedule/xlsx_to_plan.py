"""생산 일정 엑셀(.xlsx) → 시뮬레이터 계획 JSON (StreamingAssets/shipyard/*.json).

표준 라이브러리만 씀 (openpyxl 없이 xlsx 안 XML을 직접 읽음). 실행:
    python -I tools/schedule/xlsx_to_plan.py <생산_일정.xlsx> <출력.json> [plan_id]
첫 시트 「생산 일정」의 열 이름(첫 줄)을 그대로 읽는다. v0.5부터 length_m · breadth_m (크기 코드 · 모양 열 없음), v0.3 파일도 그대로 읽힘. 시각은 「2023-01-01 08:00부터 센 초」(asm_ready_s · ship_out_s)를 분으로 바꿈.
"""
import html
import json
import re
import sys
import zipfile


def read_sheet(path, index=0):
    z = zipfile.ZipFile(path)
    names = z.namelist()
    shared = []
    if 'xl/sharedStrings.xml' in names:
        x = z.read('xl/sharedStrings.xml').decode('utf-8')
        for si in re.findall(r'<si>(.*?)</si>', x, re.S):
            shared.append(html.unescape(''.join(re.findall(r'<t[^>]*>(.*?)</t>', si, re.S))))
    wb = z.read('xl/workbook.xml').decode('utf-8')
    sheets = re.findall(r'<sheet [^>]*?r:id="([^"]+)"', wb)
    rels = z.read('xl/_rels/workbook.xml.rels').decode('utf-8')
    target = {}
    for rel in re.findall(r'<Relationship [^>]*>', rels):
        rid = re.search(r'Id="([^"]+)"', rel).group(1)
        target[rid] = re.search(r'Target="([^"]+)"', rel).group(1)
    t = target[sheets[index]].lstrip('/')
    t = t if t.startswith('xl/') else 'xl/' + t
    x = z.read(t).decode('utf-8')
    rows = []
    for r in re.findall(r'<row [^>]*>(.*?)</row>', x, re.S):
        row = {}
        for c in re.finditer(r'<c r="([A-Z]+)\d+"([^>]*?)(?:/>|>(.*?)</c>)', r, re.S):
            col, attrs, body = c.groups()
            body = body or ''
            v = re.search(r'<v>(.*?)</v>', body, re.S)
            if 't="s"' in attrs and v:
                val = shared[int(v.group(1))]
            elif 't="inlineStr"' in attrs:
                val = html.unescape(''.join(re.findall(r'<t[^>]*>(.*?)</t>', body, re.S)))
            else:
                val = html.unescape(v.group(1)) if v else ''
            row[col] = val
        rows.append(row)
    head = rows[0]
    return [{head[k]: v for k, v in r.items() if k in head} for r in rows[1:] if r]


def shape_number(s):
    """RB28 → 28, Blk02 → 102 (BlockCatalog.Shape.Id)"""
    m = re.match(r'(RB|Blk)(\d+)$', s)
    if not m:
        raise ValueError('모양 번호를 모름: ' + s)
    n = int(m.group(2))
    return n if m.group(1) == 'RB' else 100 + n


def main():
    src, out = sys.argv[1], sys.argv[2]
    plan_id = sys.argv[3] if len(sys.argv) > 3 else 'SCHEDULE-v0.5'
    rows = read_sheet(src)
    num = lambda r, k: float(r[k]) if r.get(k, '') != '' else 0.0
    blocks = []
    for r in rows:
        blocks.append({
            'block_id': r['block_id'],
            'in_yard_at_start': False,
            'release_min': round(num(r, 'asm_ready_s') / 60.0, 3),
            'ship_out_min': round(num(r, 'ship_out_s') / 60.0, 3),
            'yard_slot': '',
            # v0.5 (마스터 명세서 2026-12-21판): 크기 코드 · 모양 · 곡블록 없음, 길이 · 폭을 블록마다
            'length_m': num(r, 'length_m'),
            'breadth_m': num(r, 'breadth_m'),
            'size_code': r.get('size_code', ''),
            'size_class': r['size_class'],
            'shape': shape_number(r['shape_id']) if r.get('shape_id') else 0,
            'curved': r.get('is_curved') == '1',
            'upright': r.get('is_upright') == '1',
            'allowed_yards': r.get('allowed_yards', ''),
            'initial_wip': r.get('initial_wip') == '1',
            'asm_hours': num(r, 'asm_hours'),
            'paint_hours': num(r, 'paint_hours'),
            'height_m': num(r, 'height_m'),
            'weight_t': num(r, 'weight_t'),
            'load_phase': r.get('load_phase', ''),
        })
    plan = {'plan_id': plan_id, 'start_date': '2023-01-01', 'start_hour': 8, 'source': src.replace('\\', '/').split('/')[-1], 'blocks': blocks}
    with open(out, 'w', encoding='utf-8') as f:
        json.dump(plan, f, ensure_ascii=False, separators=(',', ':'))
    print(len(blocks), 'blocks →', out)


if __name__ == '__main__':
    main()
