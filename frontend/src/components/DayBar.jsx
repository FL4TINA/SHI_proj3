import { useEffect, useState } from "react";
import { LAST_DAY, dateOf } from "../lib/yard";

export default function DayBar({ day, setDay }) {
  const [playing, setPlaying] = useState(false);
  useEffect(() => {
    if (!playing) return;
    const timer = setInterval(() => setDay((d) => (d >= LAST_DAY ? 1 : d + 1)), 220);
    return () => clearInterval(timer);
  }, [playing, setDay]);

  return (
    <div className="day-bar">
      <button className="primary" onClick={() => setPlaying(!playing)}>{playing ? "멈춤" : "재생"}</button>
      <input type="range" min={1} max={LAST_DAY} value={day} aria-label="날짜" onChange={(e) => setDay(Number(e.target.value))} />
      <strong>{day}일차 · {dateOf(day)}</strong>
    </div>
  );
}
