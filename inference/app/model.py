"""사진 한 장으로 크기 등급, 부피, 박스 치수를 추정한다.

지금은 학습된 모델이 없어서 고정값을 돌려준다.
모델이 생기면 predict()의 내용만 tf.keras 추론으로 바꾸고 MODEL_NAME을 고친다.
"""

MODEL_NAME = "stub"


def predict(image_bytes: bytes) -> dict:
    width, depth, height = 30.0, 20.0, 20.0
    return {
        "model": MODEL_NAME,
        "size_class": 3,  # 1~6등급
        "volume_cm3": width * depth * height,
        "box_cm": {"width": width, "depth": depth, "height": height},
    }
