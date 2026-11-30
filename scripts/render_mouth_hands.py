"""保存済みアバターから、口の開閉と両手の巻きウンチの確認画像を撮影する。"""

import sys
from pathlib import Path

import bpy
from mathutils import Quaternion, Vector


ROOT = Path(__file__).resolve().parents[1]
BLEND_PATH = ROOT / "deliverables" / "Kusopanda.blend"
PREVIEW = ROOT / "previews"
sys.path.insert(0, str(ROOT / "scripts"))

from create_avatar import point_at, pose_arm
from verify_avatar import rotate_pose_bone


def reset_pose(body, rig):
    """撮影前に全ボーンと表情を基準状態へ戻す。

    引数: body (Object): アバターのメッシュ。rig (Object): アーマチュア。
    返り値: なし (None)。変更は読み込んだシーンのメモリー内だけに行う。
    """
    for bone in rig.pose.bones:
        bone.rotation_mode = "QUATERNION"
        bone.rotation_quaternion = Quaternion()
        bone.location = (0, 0, 0)
        bone.scale = (1, 1, 1)
    for shape in body.data.shape_keys.key_blocks:
        shape.value = 0.0


def render_detail(name, location, target, scale, width=800, height=700):
    """指定した部位を正面または斜めから撮影する。

    引数: name (str): 出力名。location/target (tuple[float]): カメラ位置と注視点。
        scale (float): 正投影の横幅。width/height (int): 出力解像度。
    返り値: なし (None)。PNG だけを保存し、編集用モデルは上書きしない。
    """
    scene = bpy.context.scene
    camera = scene.camera
    camera.location = location
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = scale
    point_at(camera, target)
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.filepath = str(PREVIEW / name)
    bpy.context.view_layer.update()
    bpy.ops.render.render(write_still=True)


def main():
    """口の閉口・半開・全開と、両手の保持状態と手首への追従を撮影する。

    引数: なし。--mouth-only (str) の指定時は口の 4 枚だけを撮影する。
    返り値: なし (None)。モデルや必要な骨格がない場合は例外を送出する。
    """
    if not BLEND_PATH.is_file():
        raise FileNotFoundError(f"編集用モデルが見つかりません: {BLEND_PATH}")
    bpy.ops.wm.open_mainfile(filepath=str(BLEND_PATH))
    scene = bpy.context.scene
    body = bpy.data.objects.get("PandaBody")
    rig = bpy.data.objects.get("PandaRig")
    if body is None or rig is None or scene.camera is None:
        raise RuntimeError("撮影に必要なメッシュ、骨格またはカメラがありません。")
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True
    scene.render.threads_mode = "FIXED"
    scene.render.threads = 2
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.use_stamp_filename = False
    PREVIEW.mkdir(parents=True, exist_ok=True)
    reset_pose(body, rig)

    # ----------------------------------------
    # 鼻の下の同じ輪郭が開閉することと、口内の舌を近接撮影で確認する。
    for value, name in ((0.0, "08_口_閉口.png"), (0.5, "09_口_半開.png"), (1.0, "10_口_全開.png")):
        body.data.shape_keys.key_blocks["JawOpen"].value = value
        render_detail(name, (0, -4, 1.207), (0, -0.30, 1.207), 0.36)
    render_detail("11_口_斜め全開.png", (2.2, -4, 1.55), (0, -0.30, 1.19), 0.43)
    if "--mouth-only" in sys.argv:
        return

    # ----------------------------------------
    # 肘を曲げて両手を差し出し、掌に固定した小型の渦を見える位置へ出す。
    reset_pose(body, rig)
    pose_arm(rig, "Left", 45)
    pose_arm(rig, "Right", -45)
    rotate_pose_bone(rig, "LeftLowerArm", (0, 0, 1), -65)
    rotate_pose_bone(rig, "RightLowerArm", (0, 0, 1), 65)
    render_detail("12_両手の巻きウンチ.png", (0, -5, 2.0), (0, -0.20, 0.84), 1.47, 1000, 700)

    # ----------------------------------------
    # 左右の手首にも異なる回転を与え、手と渦が一緒に動く状態を確認する。
    rotate_pose_bone(rig, "LeftHand", (1, 0, 0), 28)
    rotate_pose_bone(rig, "RightHand", (1, 0, 0), -28)
    bpy.context.view_layer.update()
    for side, name, camera_side in (("Left", "13_左手_手首追従.png", 1), ("Right", "14_右手_手首追従.png", -1)):
        hand = rig.pose.bones[side + "Hand"]
        local_center = Vector((camera_side * 0.79, -0.11, 1.115))
        target = rig.matrix_world @ hand.matrix @ hand.bone.matrix_local.inverted() @ local_center
        location = target + Vector((camera_side * 0.9, -3, 1.0))
        render_detail(name, tuple(location), tuple(target), 0.43, 800, 800)
    print("口と両手の確認画像を保存しました。編集用モデルと FBX は変更していません。")


if __name__ == "__main__":
    main()
