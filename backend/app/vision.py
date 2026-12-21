"""비전 모델 래퍼 (TensorFlow · Keras).

모델 파일(MODEL_PATH, 기본 models/vision_model.keras)이 있으면 그 모델을 쓰고,
없으면 '바닥 색 규칙'으로 빈 땅을 대충 찾는 임시 모드(heuristic)로 동작한다.
→ 모델 학습 전에도 Unity ↔ FastAPI ↔ DB ↔ 대시보드 흐름 전체를 먼저 돌려 볼 수 있음.

■ 이 서버가 가정하는 모델 출력 (팀 모델이 다르면 _parse_outputs 만 고치면 됨)
  - 빈 공간 마스크: (1, H, W, 1) 시그모이드 — 픽셀마다 '빈 땅일 확률'
        또는 (1, H, W, C) 소프트맥스 — FREE_CLASS_INDEX 번 클래스가 빈 땅
  - (선택) 블록 크기: (1, 2) — [가로 m, 세로 m]
  출력이 여러 개면 이름이 'free_space' / 'block_size' 인 dict, 또는 [마스크, 크기] 순서의 list.
  입력은 모델의 input_shape 크기로 줄인 RGB 이미지, 0~1 로 정규화한 값.
  (학습 때 다른 전처리를 썼다면 _preprocess 도 같이 맞출 것)
"""
from __future__ import annotations

import logging
import os
import threading
from dataclasses import dataclass
from datetime import datetime

import numpy as np
from PIL import Image

from .config import settings

log = logging.getLogger("tetris.vision")


@dataclass
class VisionOutput:
    free_mask: np.ndarray  # (H, W) float32, 0~1, 1 = 빈 땅
    block_size_m: tuple[float, float] | None  # 모델이 예측한 (가로, 세로), 없으면 None


class VisionService:
    def __init__(self, model_path: str):
        self.model_path = model_path
        self.model = None
        self.version = "heuristic"
        self.error: str | None = None
        self.input_hw: tuple[int, int] | None = None
        self._lock = threading.Lock()

    # ---------- 로드 ----------
    def load(self) -> None:
        self.model, self.version, self.error, self.input_hw = None, "heuristic", None, None
        if not os.path.exists(self.model_path):
            log.info("모델 파일 없음 (%s) → heuristic 모드", self.model_path)
            return
        try:
            import keras  # TensorFlow 2.16+ 의 Keras 3

            self.model = keras.models.load_model(self.model_path, compile=False)
            shape = self.model.inputs[0].shape  # (None, H, W, C)
            if shape[1] and shape[2]:
                self.input_hw = (int(shape[1]), int(shape[2]))
            mtime = datetime.fromtimestamp(os.path.getmtime(self.model_path)).strftime("%Y%m%d-%H%M")
            self.version = f"{os.path.basename(self.model_path)}@{mtime}"
            log.info("모델 로드 완료: %s, 입력 %s", self.version, self.input_hw)
        except Exception as e:  # 모델이 깨졌어도 서버는 떠 있게 함
            self.model = None
            self.error = f"{e.__class__.__name__}: {e}"
            log.exception("모델 로드 실패 → heuristic 모드")

    @property
    def mode(self) -> str:
        return "model" if self.model is not None else "heuristic"

    def status(self) -> dict:
        return {
            "mode": self.mode,
            "model_path": self.model_path,
            "model_version": self.version,
            "input_hw": self.input_hw,
            "error": self.error,
        }

    # ---------- 추론 ----------
    def infer(self, img: Image.Image) -> VisionOutput:
        img = img.convert("RGB")
        if self.model is None:
            return VisionOutput(_heuristic_free_mask(img), None)
        x = self._preprocess(img)
        with self._lock:  # 동시 요청 시 한 번에 하나씩
            raw = self.model(x, training=False)
        return _parse_outputs(raw)

    def _preprocess(self, img: Image.Image) -> np.ndarray:
        if self.input_hw:
            h, w = self.input_hw
            img = img.resize((w, h), Image.BILINEAR)
        arr = np.asarray(img, dtype=np.float32) / 255.0
        return arr[None, ...]


def _to_numpy(t) -> np.ndarray:
    return t.numpy() if hasattr(t, "numpy") else np.asarray(t)


def _parse_outputs(raw) -> VisionOutput:
    mask_t, size_t = None, None
    if isinstance(raw, dict):
        mask_t = raw.get("free_space")
        size_t = raw.get("block_size")
        if mask_t is None:  # 이름이 다르면 4차원 출력을 마스크로 봄
            for v in raw.values():
                if len(_to_numpy(v).shape) == 4:
                    mask_t = v
                elif len(_to_numpy(v).shape) == 2:
                    size_t = v
    elif isinstance(raw, (list, tuple)):
        mask_t = raw[0]
        size_t = raw[1] if len(raw) > 1 else None
    else:
        mask_t = raw

    m = _to_numpy(mask_t)[0]  # (H, W, C) or (H, W)
    if m.ndim == 3:
        if m.shape[-1] == 1:
            m = m[..., 0]
        else:
            m = (np.argmax(m, axis=-1) == settings.free_class_index).astype(np.float32)
    m = np.clip(m.astype(np.float32), 0.0, 1.0)

    size = None
    if size_t is not None:
        s = _to_numpy(size_t).reshape(-1)
        if s.size >= 2 and s[0] > 0 and s[1] > 0:
            size = (float(s[0]), float(s[1]))
    return VisionOutput(m, size)


def _heuristic_free_mask(img: Image.Image) -> np.ndarray:
    """모델이 없을 때의 임시 규칙: 가장 많이 나오는 색(=바닥)과 비슷한 픽셀을 빈 땅으로 봄.
    밝기만 보면 바닥과 밝기가 같은 색 블록을 놓치므로 RGB 각 채널을 비교한다."""
    rgb = np.asarray(img.convert("RGB"), dtype=np.int16)
    q = (rgb >> 3).reshape(-1, 3)  # 채널당 32단계로 묶어 가장 흔한 색 찾기
    codes = (q[:, 0] << 10) | (q[:, 1] << 5) | q[:, 2]
    mode = int(np.argmax(np.bincount(codes, minlength=1 << 15)))
    ground = np.array([(mode >> 10) & 31, (mode >> 5) & 31, mode & 31], dtype=np.int16) * 8 + 4
    diff = np.abs(rgb - ground).max(axis=-1)
    return (diff <= settings.heuristic_tolerance).astype(np.float32)


vision_service = VisionService(settings.model_path)
