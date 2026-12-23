# 42회 묶기: runs/ · runs.csv · combined.csv · metrics.csv · scores/ → exports/v08_full/reply (README는 따로)
import os,sys,csv,json,glob,shutil,subprocess,collections
sys.stdout.reconfigure(encoding='utf-8')
B='D:/git/SHI_proj3/exports/v05_batch'; R='D:/git/SHI_proj3/exports/v08_full/reply'
src=[f'{B}/v08c/run_{i:02d}' for i in range(6)]+[f'{B}/v08c_36/run_{i:02d}' for i in range(6,42)]
os.makedirs(R+'/runs',exist_ok=True); os.makedirs(R+'/code',exist_ok=True)
runs=[];comb=[];met=[]
old={r['run']:r for r in []}
for d in src:
    rd=[x for x in glob.glob(d+'/d*_*') if os.path.isdir(x)]; assert len(rd)==1,d
    rd=rd[0]; n=os.path.basename(rd)
    runs+=csv.DictReader(open(d+'/runs.csv',encoding='utf-8-sig')); c=list(csv.DictReader(open(d+'/combined.csv',encoding='utf-8-sig'))); comb+=c
    pm=json.load(open(rd+'/player_metrics.json',encoding='utf-8')); ri=json.load(open(rd+'/run_info.json',encoding='utf-8')); rs=json.load(open(rd+'/result.json',encoding='utf-8'))
    ids=[x['block_id'] for x in c]; cond='_'.join(n.split('_')[:2]); 
    met.append(dict(condition=cond,method=n[len(cond)+1:],status=rs['status'],blocks=len(c),duplicate_blocks=len(ids)-len(set(ids)),build_id=ri['build_id'],**{k:pm.get(k) for k in ('overlap_count','static_hit_count','forced_pass_count','deadlock_count','jam_clears','jam_fresh_paths','jam_no_escape','jam_hold_s','peak_regular','mean_loaded_m','relocated','temp_sent','wall_s')}))
    if not os.path.isdir(f'{R}/runs/{n}'): shutil.copytree(rd,f'{R}/runs/{n}')
def w(p,l):
    with open(p,'w',newline='',encoding='utf-8-sig') as f: x=csv.DictWriter(f,fieldnames=list(l[0])); x.writeheader(); x.writerows(l)
w(R+'/runs.csv',runs); w(R+'/combined.csv',comb); w(R+'/metrics.csv',met)
assert len(met)==42
print('runs',len(met),collections.Counter(m['status'] for m in met),'builds',set(m['build_id'] for m in met))
for k in ('duplicate_blocks','overlap_count','static_hit_count','forced_pass_count','deadlock_count','jam_clears','jam_fresh_paths','jam_no_escape'): print(k,sum(m[k] or 0 for m in met),[(m['condition'],m['method'],m[k]) for m in met if m[k]] if k in('static_hit_count','overlap_count','forced_pass_count','deadlock_count','duplicate_blocks') else '')
print('blocks',collections.Counter(m['blocks'] for m in met),'wall',min(m['wall_s'] for m in met),max(m['wall_s'] for m in met))
bad={m['condition'] for m in met if m['status']!='COMPLETE'}; ok=[x for x in comb if x['condition'] not in bad]
w(R+'/combined_complete_conditions.csv',ok)
shutil.rmtree(R+'/scores',ignore_errors=True)
r=subprocess.run([sys.executable,B+'/03_scoring/reward_v05.py',glob.glob(B+'/01_input/*.xlsx')[0],R+'/combined_complete_conditions.csv',R+'/scores'],capture_output=True,text=True); print(r.returncode,r.stderr[-500:])
for x in csv.DictReader(open(R+'/scores/ranking.csv',encoding='utf-8-sig')): print(x['condition'],x['rank'],x['method'],f"{float(x['reward']):.3f}",f"{float(x['late_s'])/3600:.0f}h",x['late_n'])
