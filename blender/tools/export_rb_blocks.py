"""
RB01 ~ RB30 블록(팀 「조선소 블록 30종」 blend)을 Unity용 FBX로 내보낸다 (2026-12-14).
  blender -b blender/ship_blocks_rb30.blend -P blender/tools/export_rb_blocks.py -- <출력 폴더>
- 블록마다 복사본: 변환 적용, 원점 = 바닥 가운데 (x, y 가운데, z 최소)
- 재질을 역할 4개로 합침 (색은 합친 재질들의 평균을 sRGB로 보고 선형으로 바꿈): Paint_Skin(외판 skin_*), Paint_Deck(deck_panel_*),
  Paint_Frame(늑골·종통재·거더·코밍 등), Weld(weld_joint). 이름에 Paint가 든 슬롯만 도장 때 색이 바뀐다 (SiteBlock)
- FBX 설정은 CLAUDE.md 「에셋 규칙」 그대로. 길이 = Blender x (→ Unity −x), 폭 = y, 높이 = z
- 블록 정보(길이·폭·높이·중량·형상 유형)는 rb_blocks.json으로 같이 저장
"""
import bpy, sys, os, json
from mathutils import Vector

out_dir = sys.argv[sys.argv.index("--") + 1]
os.makedirs(out_dir, exist_ok=True)

# 색 (2026-12-14): 팀 blend의 Base Color 값을 화면 색(sRGB)으로 보고 선형으로 바꿔 넣는다.
# 그대로 두면 Unity에서 한 단계 밝게(옅게) 보임. DARKEN은 그 위에 더 어둡게 하는 배율
DARKEN = 1.0

def srgb_to_linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4

def role(name):
    n = name.split(".")[0]
    if n.startswith("skin_"): return "Paint_Skin"
    if n.startswith("deck_panel_"): return "Paint_Deck"
    if n.startswith("weld"): return "Weld"
    return "Paint_Frame"

def base_color(m):
    b = next((n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None) if m.use_nodes else None
    return list(b.inputs["Base Color"].default_value[:3]) if b else list(m.diffuse_color[:3])

info = []
blocks = sorted([o for o in bpy.data.objects if o.type == "MESH" and "블록 ID" in o.keys()], key=lambda o: o["블록 ID"])
for src in blocks:
    bid = src["블록 ID"]
    kind = src["형상 유형"]
    me = src.data.copy()
    me.transform(src.matrix_world)
    # 원점: 바닥 가운데
    xs = [v.co.x for v in me.vertices]; ys = [v.co.y for v in me.vertices]; zs = [v.co.z for v in me.vertices]
    c = Vector(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, min(zs)))
    for v in me.vertices: v.co -= c
    # 재질 합치기
    roles = ["Paint_Skin", "Paint_Deck", "Paint_Frame", "Weld"]
    cols = {r: [] for r in roles}
    old = list(me.materials)
    for m in old: cols[role(m.name)].append(base_color(m))
    used = [r for r in roles if cols[r]]
    new_mats = []
    for r in used:
        avg = [sum(c3[i] for c3 in cols[r]) / len(cols[r]) for i in range(3)]
        avg = [srgb_to_linear(v) * DARKEN for v in avg]
        nm = bpy.data.materials.new(f"{bid}_{r}")
        nm.use_nodes = True
        b = next(n for n in nm.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
        b.inputs["Base Color"].default_value = (*avg, 1.0)
        b.inputs["Metallic"].default_value = 0.15
        b.inputs["Roughness"].default_value = 0.68
        nm.diffuse_color = (*avg, 1.0)
        new_mats.append(nm)
    remap = [used.index(role(m.name)) for m in old]
    idx = [remap[p.material_index] for p in me.polygons]
    me.materials.clear()   # 주의: clear()는 면의 재질 번호를 모두 0으로 되돌린다 → 다음 줄에서 다시 넣음
    for nm in new_mats: me.materials.append(nm)
    me.polygons.foreach_set("material_index", idx)
    me.update()
    ob = bpy.data.objects.new(f"{bid}_{kind}", me)
    bpy.context.scene.collection.objects.link(ob)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    path = os.path.join(out_dir, f"{bid}_{kind}.fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                             bake_space_transform=True, object_types={"MESH"}, add_leaf_bones=False, use_mesh_modifiers=True, bake_anim=False)
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    info.append({"id": bid, "name_ko": src.name.split(" · ", 1)[1], "kind": kind, "length_m": src["길이 m"], "width_m": src["폭 m"],
                 "height_m": src["높이 m"], "weight_t": src["가상 중량 t"], "tris": tris, "materials": used,
                 "fbx": os.path.basename(path)})
    bpy.data.objects.remove(ob)
with open(os.path.join(out_dir, "rb_blocks.json"), "w", encoding="utf-8") as f:
    json.dump(info, f, ensure_ascii=False, indent=1)
print("EXPORTED", len(info))
