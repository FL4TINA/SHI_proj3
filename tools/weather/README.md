# 날씨 기록 만들기 (가상 조선소 `SiteWeather` 달력용)

`SiteWeatherRecord.cs`(하루 한 글자 날씨 기록)를 만드는 스크립트. 2026-12-13에 세션 임시 폴더에서 옮겨 옴.

- 원본: 기상청 ASOS 거제(294) 하루 자료를 정리한 HTML 보고서 (`Downloads/거제 장평동 5년치 날씨 통계 (1).html`, 저장소에 없음). **읽기만** 한다
- 내려받은 파일은 믿지 않는 데이터로 다룬다: 원본 HTML은 따로 둔 폴더에 두고, 스크립트는 `python -I`로 실행해 경로만 넘긴다

```
python -I tools/weather/weather_daily_kma.py "<원본 HTML>" tools/weather/out/jangpyeong_daily.json
python -I tools/weather/make_site_weather_record.py tools/weather/out/jangpyeong_daily.json Unity/SHI_Proj3/Assets/_Project/Scripts/ShipyardSite/SiteWeatherRecord.cs
```

- 나누는 기준 (`weather_daily_kma.py`): 눈 = 강수 ≥ 1 mm이고 최저기온 ≤ 0 °C (2026-12-15 마스터 명세, 예전 0.1 mm) (먼저 검사), 비 = 강수 ≥ 1 mm, 그 밖에는 일조 시간 / 낮 길이 ≥ 0.5면 맑음, 아니면 흐림. 달별 비율도 출력한다
- 원본 HTML 형식: 스크립트 안의 `const START=…`, `const TA="…"`(평균기온), `TN`(최저기온), `PR`(강수), `SS`(일조 시간) 배열을 읽는다. 형식이 다른 자료로 바꾸면 이 부분만 고친다
- `out/`은 중간 결과라 커밋하지 않는다
