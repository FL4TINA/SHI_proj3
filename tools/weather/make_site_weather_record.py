"""Write Unity/SHI_Proj3/Assets/_Project/Scripts/ShipyardSite/SiteWeatherRecord.cs from the JSON made by weather_daily_kma.py.

Usage (from the repo root):
  python -I tools/weather/weather_daily_kma.py "<KMA report html>" tools/weather/out/jangpyeong_daily.json
  python -I tools/weather/make_site_weather_record.py tools/weather/out/jangpyeong_daily.json \
      Unity/SHI_Proj3/Assets/_Project/Scripts/ShipyardSite/SiteWeatherRecord.cs
"""
import json
import sys
import textwrap

d = json.load(open(sys.argv[1]))
codes = d["codes"]
assert set(codes) <= set("CORS-"), set(codes)
y, m, dd = map(int, d["start"].split("-"))
body = "\n".join('        "%s" +' % l for l in textwrap.wrap(codes, 100)).rstrip(" +")
src = f'''/// <summary>
/// 거제(장평동) 실제 날씨 기록: 기상청 ASOS 거제(294) 하루 자료 {len(codes)}일 ({d["start"]} 부터)을 하루 한 글자로 나눈 것.
///  C 맑음 (일조 시간 / 낮 길이 ≥ 0.5), O 흐림, R 비 (강수 ≥ 1 mm), S 눈 (강수 ≥ 1 mm이고 최저기온 ≤ 0 °C, 2026-12-15 마스터 명세: 일강수 1 mm 이상이면 야외 정지), - 자료 없음.
/// 안개는 관측 항목이 없어 기록에 없다. 만든 스크립트: 저장소 tools/weather/ (weather_daily_kma.py → make_site_weather_record.py, 원본 HTML은 읽기만 함)
/// TODO(팀 확정): 날씨 자료를 다시 조사 중 → 바뀌면 이 파일만 다시 만든다
/// </summary>
public static class SiteWeatherRecord
{{
    public static readonly System.DateTime Start = new({y}, {m}, {dd});
    public const string Codes =
{body};
}}
'''
open(sys.argv[2], "w", encoding="utf-8").write(src)
print("written", len(codes), "days from", d["start"])
