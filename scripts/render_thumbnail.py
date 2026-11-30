"""既存の編集用モデルから、VRChat向けの横長サムネイルを撮影する。"""

import sys
from pathlib import Path

import bpy


ROOT = Path(__file__).resolve().parents[1]
BLEND_PATH = ROOT / "deliverables" / "Kusopanda.blend"
OUTPUT_PATH = ROOT / "previews" / "07_VRChatサムネイル.png"
sys.path.insert(0, str(ROOT / "scripts"))

from create_avatar import point_at, pose_arm


# ----------------------------------------

def main():
    """編集用モデルを読み込み、全身が入る800×600の画像を保存する。

    引数: なし。
    返り値: なし (None)。モデルやカメラが存在しない場合は例外。
    読み込んだシーンの変更はメモリー内に限定し、元のblendやFBXは保存しない。
    """
    if not BLEND_PATH.is_file():
        raise FileNotFoundError(f"編集用モデルが見つかりません: {BLEND_PATH}")
    bpy.ops.wm.open_mainfile(filepath=str(BLEND_PATH))
    scene = bpy.context.scene
    rig = bpy.data.objects.get("PandaRig")
    body = bpy.data.objects.get("PandaBody")
    camera = scene.camera
    if rig is None or rig.type != "ARMATURE":
        raise RuntimeError("撮影用のパンダの骨格が見つかりません。")
    if body is None or body.type != "MESH":
        raise RuntimeError("撮影用のパンダのメッシュが見つかりません。")
    if camera is None or camera.type != "CAMERA":
        raise RuntimeError("既存の撮影用カメラが見つかりません。")

    # ----------------------------------------

    pose_arm(rig, "Left", 63)
    pose_arm(rig, "Right", -63)
    if body.data.shape_keys is not None:
        for shape in body.data.shape_keys.key_blocks:
            if shape.name != "Basis":
                shape.value = 0.0
    camera.location = (2.7, -6.5, 2.7)
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = 3.2267
    point_at(camera, (0.0, 0.0, 0.98))

    # ----------------------------------------

    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 32
    scene.cycles.use_denoising = True
    scene.render.threads_mode = "FIXED"
    scene.render.threads = 2
    scene.render.resolution_x = 800
    scene.render.resolution_y = 600
    scene.render.resolution_percentage = 100
    scene.render.pixel_aspect_x = 1.0
    scene.render.pixel_aspect_y = 1.0
    scene.render.image_settings.file_format = "PNG"
    scene.render.use_stamp_filename = False
    scene.render.image_settings.color_mode = "RGB"
    scene.render.film_transparent = False
    OUTPUT_PATH.parent.mkdir(parents=True, exist_ok=True)
    scene.render.filepath = str(OUTPUT_PATH)
    bpy.context.view_layer.update()
    bpy.ops.render.render(write_still=True)
    print(f"VRChat用サムネイルを保存しました: {OUTPUT_PATH}")


# ----------------------------------------

if __name__ == "__main__":
    main()
