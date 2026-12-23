# 실행 하나: python run_one.py <Yard.exe> <번호 0~41> <결과 폴더> [추가 인자 …]
# 팀 배치 실행기(exports/v05_batch/03_scoring/batch.py)를 씀. 번호 = test_matrix.csv 줄 (0 ~ 5 정상, 6부터 조건마다 6개)
import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'exports/v05_batch/03_scoring'))
import batch as B, reward_v05 as r
exe = sys.argv[1]; idx = int(sys.argv[2]); out = Path(sys.argv[3]); extra = sys.argv[4:]
matrix = r.read(B.root/'test_matrix.csv')
try:
    print('missing', B.batch([exe, *extra], out, [matrix[idx]], 300))
except Exception as e:
    print('after-run error (scoring with one run):', e)
