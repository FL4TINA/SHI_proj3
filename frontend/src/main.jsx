import { createRoot } from "react-dom/client";
import App from "./App";
import "./styles.css";

// StrictMode는 개발 중 컴포넌트를 두 번 마운트해 Unity가 두 번 로드되므로 쓰지 않음
createRoot(document.getElementById("root")).render(<App />);
