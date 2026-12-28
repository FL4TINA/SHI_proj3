"""Real Materials vol.0 텍스처(4096)를 1024로 줄여 URP Lit용 세트(색 / _N / _MS)로 만든다.
_MS: R = 금속성, A = 매끄러움 (URP Lit, _SmoothnessTextureChannel 0)
usage: python blender/tools/metal_tex.py "Unity/SHI_Proj3/Assets/Real Materials/Textures" Unity/SHI_Proj3/Assets/_Project/Art/Textures
그 뒤 Unity 메뉴 Tools/Art/Apply Realistic Materials
"""
import sys
from PIL import Image, ImageFilter, ImageOps, ImageChops

src, dst = sys.argv[1], sys.argv[2]
S = 1024


def load(name, mode):
    return Image.open(f"{src}/{name}").convert(mode).resize((S, S), Image.LANCZOS)


def ms(metal, smooth_l):
    r = Image.new("L", (S, S), metal)
    z = Image.new("L", (S, S), 0)
    return Image.merge("RGBA", (r, z, z, smooth_l))


# 아연도금 강판 (프레임): 색 = zinc old, 노멀 = steel, 매끄러움 = 밝은 곳(새 도금) 더 반질, 얼룩은 덜
zinc = load("RM zinc old D.png", "RGB")
zinc.save(f"{dst}/T_Galvanized.png")
load("RM steel N.png", "RGB").save(f"{dst}/T_Galvanized_N.png")
lum = ImageOps.autocontrast(zinc.convert("L"), cutoff=1)
smooth = lum.point(lambda v: int(255 * (0.38 + 0.30 * v / 255)))
ms(115, smooth).save(f"{dst}/T_Galvanized_MS.png")  # 금속성 0.45: 반사(어두운 천장)만 비치지 않게 바탕색도 섞음

# 헤어라인 강판 (칸 판): 색 = brushed D, 알파 = 거칠기 → 매끄러움 = 1 − 거칠기
b = Image.open(f"{src}/RM pattern 10 brushed_D_alpha_R.png").convert("RGBA").resize((S, S), Image.LANCZOS)
b.convert("RGB").save(f"{dst}/T_BrushedSteel.png")
load("RM pattern 10 brushed_N.png", "RGB").save(f"{dst}/T_BrushedSteel_N.png")
rough = b.split()[3]
ms(140, ImageOps.invert(rough)).save(f"{dst}/T_BrushedSteel_MS.png")  # 금속성 0.55
print("ok")
