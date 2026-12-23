# 여러 개 동시: exports/v05_batch에서 python run_pool.py <Yard.exe> <결과 폴더(미리 만들 것)> <동시 개수> <시작 번호> <끝 번호>
import os
import subprocess, sys, time
from concurrent.futures import ThreadPoolExecutor
exe, out, n = sys.argv[1], sys.argv[2], int(sys.argv[3])
idxs = list(range(int(sys.argv[4]), int(sys.argv[5]) + 1))
H = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'run_one.py')
def go(i):
    t = time.time()
    with open(f'{out}/run_{i:02d}.log', 'w') as f:
        subprocess.run([sys.executable, H, exe, str(i), f'{out}/run_{i:02d}'], stdout=f, stderr=subprocess.STDOUT)
    print(f'idx {i} done {time.time()-t:.0f}s', flush=True)
with ThreadPoolExecutor(n) as ex: list(ex.map(go, idxs))
print('all done', flush=True)
