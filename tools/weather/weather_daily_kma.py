"""KMA ASOS 294 (Geoje) report: classify each day for the simulator calendar.
Codes: C clear, O overcast, R rain, S snow, '-' unknown.
 rain: precip >= 1 mm ; snow: precip >= 1 mm and min temp <= 0 C (checked first)
 2026-12-15 master spec: outdoor work stops on days with precip (rain + snow) >= 1 mm -> snow threshold 0.1 -> 1 mm
 otherwise clear if sunshine hours / day length >= 0.5, else overcast
Prints the sequence and monthly shares. Reads the HTML only as text."""
import json
import math
import re
import sys
from datetime import date, timedelta

src = open(sys.argv[1], encoding="utf-8").read()


def arr(name):
    m = re.search(r'const %s="([^"]*)"' % name, src)
    return [float(x) if x not in ("", "null") else None for x in m.group(1).split(",")]


start = date.fromisoformat(re.search(r'const START="([^"]+)"', src).group(1))
TA, TN, PR, SS = (arr(k) for k in ("TA", "TN", "PR", "SS"))
N = len(PR)
LAT = math.radians(34.89)


def daylen(d):
    g = 2 * math.pi / 365 * (d.timetuple().tm_yday - 1)
    decl = 0.006918 - 0.399912 * math.cos(g) + 0.070257 * math.sin(g) - 0.006758 * math.cos(2 * g) \
        + 0.000907 * math.sin(2 * g) - 0.002697 * math.cos(3 * g) + 0.00148 * math.sin(3 * g)
    return 24 / math.pi * math.acos(max(-1, min(1, -math.tan(LAT) * math.tan(decl))))


codes = []
for i in range(N):
    d = start + timedelta(i)
    p, tn, ss = PR[i], TN[i], SS[i]
    if p is not None and p >= 1 and tn is not None and tn <= 0:
        c = "S"
    elif p is not None and p >= 1:
        c = "R"
    elif ss is None:
        c = "-"
    else:
        c = "C" if ss / daylen(d) >= 0.5 else "O"
    codes.append(c)
seq = "".join(codes)
print("start", start, "days", N, "end", start + timedelta(N - 1))
print("counts", {k: seq.count(k) for k in "CORS-"})
for m in range(1, 13):
    cs = [codes[i] for i in range(N) if (start + timedelta(i)).month == m]
    n = len(cs)
    print("%2d" % m, " ".join("%s %4.1f%%" % (k, 100 * cs.count(k) / n) for k in "CORS-"), "days", n)
json.dump({"start": str(start), "codes": seq}, open(sys.argv[2], "w"))
