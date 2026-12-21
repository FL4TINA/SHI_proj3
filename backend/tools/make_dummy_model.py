"""서버가 기대하는 입출력 형태의 '빈 껍데기' Keras 모델을 만든다 (학습 안 됨).

용도: 팀 모델을 넣기 전에 모델 모드(mode=model)로 전체 흐름이 도는지 확인.
실행:  python tools/make_dummy_model.py  → models/vision_model.keras

출력 2개:
  free_space  (1, 256, 256, 1) 시그모이드 — 빈 땅 확률
  block_size  (1, 2)                       — 블록 가로·세로(m)
"""
import os
import sys

import keras
from keras import layers

H = W = 256

inp = keras.Input((H, W, 3), name="drone_image")
x = layers.Conv2D(8, 3, padding="same", activation="relu")(inp)
x = layers.Conv2D(8, 3, padding="same", activation="relu")(x)
free = layers.Conv2D(1, 1, activation="sigmoid", name="free_space")(x)
g = layers.GlobalAveragePooling2D()(x)
size = layers.Dense(2, activation="softplus", name="block_size")(g)
model = keras.Model(inp, {"free_space": free, "block_size": size})

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", "models", "vision_model.keras")
model.save(out)
print("saved", os.path.abspath(out))
