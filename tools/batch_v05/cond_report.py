# 사용: python cond_report.py <조건> <실행 폴더...>  → 표 + 6개 모두 완료면 팀 채점기 점수
import sys, json, csv, glob, os, subprocess, tempfile, shutil
sys.stdout.reconfigure(encoding='utf-8')
out = sys.argv[1]; dirs = sys.argv[2:]
rows=[]; comb=[]; runs=[]
for d in dirs:
    for r in csv.DictReader(open(d+'/runs.csv',encoding='utf-8-sig')): runs.append(r)
    rd=[x for x in glob.glob(d+'/d*_*') if os.path.isdir(x)][0]
    pm=json.load(open(rd+'/player_metrics.json',encoding='utf-8')); ri=json.load(open(rd+'/run_info.json',encoding='utf-8')); rs=json.load(open(rd+'/result.json',encoding='utf-8'))
    c=list(csv.DictReader(open(d+'/combined.csv',encoding='utf-8-sig'))); comb+=c
    ids=[x.get('block_id') or x.get('id') for x in c]
    rows.append((os.path.basename(rd), {k:rs.get(k) for k in ('status','completed','blocks_done') if k in rs}, len(c), len(ids)-len(set(ids)), pm['overlap_count'], pm['static_hit_count'], pm['forced_pass_count'], pm['deadlock_count'], pm['jam_clears'], pm['jam_fresh_paths'], round(pm['wall_s']), ri['build_id'][-6:]))
for r in rows: print(*r, sep=' | ')
os.makedirs(out, exist_ok=True)
for n,l in (('combined.csv',comb),('runs.csv',runs)):
    with open(f'{out}/{n}','w',newline='',encoding='utf-8-sig') as f:
        w=csv.DictWriter(f,fieldnames=list(l[0])); w.writeheader(); w.writerows(l)
