"""編集用データと再取込した FBX を検証し、関節の確認画像を保存する。"""

import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Quaternion, Vector


ROOT = Path(__file__).resolve().parents[1]
BLEND_PATH = ROOT / "deliverables" / "Kusopanda.blend"
FBX_PATH = ROOT / "VRChatProject" / "Assets" / "Kusopanda" / "Models" / "Kusopanda.fbx"
PALETTE_PATH = FBX_PATH.parents[1] / "Textures" / "PandaPalette.png"
REPORT_PATH = ROOT / "deliverables" / "検証結果.json"
PREVIEW_PATH = ROOT / "previews" / "06_関節確認.png"
EXPECTED_SHAPES = {"Blink", "JawOpen", "Happy"}
EXPECTED_SHAPE_ORDER = ["Blink", "JawOpen", "Happy"]
WEIGHT_TOLERANCE = 1e-5
POSITION_TOLERANCE = 1e-4
SHAPE_EPSILON = 1e-7


def check(condition, message, errors):
    """満たされなかった検証条件を記録する。

    引数: condition (bool): 検証結果。message (str): 失敗時の説明。
        errors (list[str]): エラーの保存先。
    返り値: なし (None)。
    """
    if not condition:
        errors.append(message)


def finite_vector(vector):
    """ベクトルの全成分が有限の数値か確認する。

    引数: vector (Vector): 確認対象。
    返り値: bool: 全成分が有限なら真。
    """
    return all(math.isfinite(value) for value in vector)


def check_palette(material, errors):
    """材質が、Unity で使う配色 PNG と同じ画像をモデル内から読めるか調べる。

    引数: material (Material | None) は本体の材質。errors (list[str]) はエラーの保存先。
    返り値: なし (None)。
    """
    images = []
    if material and material.use_nodes:
        images = [node.image for node in material.node_tree.nodes if node.type == "TEX_IMAGE" and node.image]
    if len(images) != 1:
        errors.append("本体の材質に配色画像が 1 枚必要です。")
        return
    image = images[0]
    check(image.source == "FILE" and image.packed_file is not None, "配色画像をファイルとして内蔵してください。", errors)
    if image.packed_file:
        check(image.packed_file.data == PALETTE_PATH.read_bytes(), "モデルに内蔵の配色と Unity 用 PNG が一致しません。", errors)


def find_avatar_objects():
    """撮影用の床などを除外してアバターのメッシュと骨格を取得する。

    引数: なし。
    返り値: tuple[Object, Object]: PandaBody と PandaRig。
    """
    body = bpy.data.objects.get("PandaBody")
    rig = bpy.data.objects.get("PandaRig")
    if body is None or body.type != "MESH":
        raise RuntimeError("PandaBody のメッシュが見つかりません。")
    if rig is None or rig.type != "ARMATURE":
        raise RuntimeError("PandaRig のアーマチュアが見つかりません。")
    return body, rig


def inspect_weights(body, rig, errors):
    """全頂点の変形ウェイトを検査する。

    引数: body (Object): メッシュ。rig (Object): アーマチュア。
        errors (list[str]): エラーの保存先。
    返り値: dict: 正規化誤差、未割当頂点数、有効な最大影響数。
    """
    deform_bones = {bone.name for bone in rig.data.bones if bone.use_deform}
    groups = {group.index: group.name for group in body.vertex_groups}
    max_error = 0.0
    max_influences = 0
    unweighted = 0
    invalid = 0
    non_normalized = 0
    unknown_assignments = 0
    for vertex in body.data.vertices:
        weights = []
        for membership in vertex.groups:
            weight = membership.weight
            if not math.isfinite(weight) or weight < 0.0 or weight > 1.0 + WEIGHT_TOLERANCE:
                invalid += 1
                continue
            name = groups.get(membership.group)
            if name in deform_bones:
                weights.append(weight)
            elif weight > 0.0:
                unknown_assignments += 1
        total = sum(weights)
        error = abs(total - 1.0)
        max_error = max(max_error, error)
        max_influences = max(max_influences, sum(weight > 0.0 for weight in weights))
        if total <= 0.0:
            unweighted += 1
        if error > WEIGHT_TOLERANCE:
            non_normalized += 1
    check(invalid == 0, f"不正または非有限のウェイトが {invalid} 件あります。", errors)
    check(unweighted == 0, f"変形ボーンに割り当てられていない頂点が {unweighted} 個あります。", errors)
    check(non_normalized == 0, f"ウェイト合計の誤差が {WEIGHT_TOLERANCE} を超える頂点が {non_normalized} 個あります。", errors)
    return {
        "正規化誤差の最大値": max_error,
        "未割当頂点数": unweighted,
        "非正規化頂点数": non_normalized,
        "不正ウェイト数": invalid,
        "最大影響ボーン数": max_influences,
        "変形ボーン以外への割当数": unknown_assignments,
    }


def inspect_shapes(body, errors):
    """必要な表情と各シェイプキーの実際の変位を確認する。

    引数: body (Object): メッシュ。errors (list[str]): エラーの保存先。
    返り値: dict: 表情ごとの変位頂点数とメートル単位の変位量。
    """
    shape_keys = body.data.shape_keys
    if shape_keys is None or len(shape_keys.key_blocks) == 0:
        errors.append("シェイプキーがありません。")
        return {}
    basis = shape_keys.key_blocks[0]
    shapes = list(shape_keys.key_blocks)[1:]
    names = {shape.name for shape in shapes}
    check(names == EXPECTED_SHAPES, f"表情名が一致しません。検出: {sorted(names)}", errors)
    check([shape.name for shape in shapes] == EXPECTED_SHAPE_ORDER, "表情の順序が Blink、JawOpen、Happy ではありません。", errors)
    check(len(shapes) == 3, f"表情は 3 個必要ですが、{len(shapes)} 個あります。", errors)
    transform = body.matrix_world.to_3x3()
    result = {}
    for shape in shapes:
        count = len(shape.data)
        check(count == len(basis.data), f"{shape.name} の頂点数が基準形状と異なります。", errors)
        changed = 0
        maximum = 0.0
        sum_squared = 0.0
        non_finite = 0
        for point, reference in zip(shape.data, basis.data):
            if not finite_vector(point.co) or not finite_vector(reference.co):
                non_finite += 1
                continue
            displacement = transform @ (point.co - reference.co)
            if not finite_vector(displacement):
                non_finite += 1
                continue
            distance = displacement.length
            maximum = max(maximum, distance)
            sum_squared += distance * distance
            if distance > SHAPE_EPSILON:
                changed += 1
        check(non_finite == 0, f"{shape.name} に非有限座標が {non_finite} 個あります。", errors)
        check(changed > 0, f"{shape.name} に実際の頂点変位がありません。", errors)
        result[shape.name] = {
            "頂点数": count,
            "変位頂点数": changed,
            "最大変位メートル": maximum,
            "二乗平均平方根メートル": math.sqrt(sum_squared / max(1, count)),
            "非有限座標数": non_finite,
        }
    return result


def palette_polygons(body, color):
    """配色画像の指定色を使用している面を取得する。

    引数: body (Object): メッシュ。color (int): 配色番号。
    返り値: list[MeshPolygon]: 指定色を割り当てた面。
    """
    uv = body.data.uv_layers.active
    if uv is None:
        return []
    return [polygon for polygon in body.data.polygons if all(
        abs(uv.data[index].uv.x - (color + 0.5) / 8) < 1e-5
        for index in polygon.loop_indices)]


def connected_components(body, polygons):
    """指定された面の集合を、辺で接続している部品に分ける。

    引数: body (Object): メッシュ。polygons (list[MeshPolygon]): 対象面。
    返り値: list[set[int]]: 接続部品ごとの頂点番号集合。
    """
    remaining = {index for polygon in polygons for index in polygon.vertices}
    neighbors = {index: set() for index in remaining}
    for edge in body.data.edges:
        first, second = edge.vertices
        if first in remaining and second in remaining:
            neighbors[first].add(second)
            neighbors[second].add(first)
    result = []
    while remaining:
        component = set()
        pending = [remaining.pop()]
        while pending:
            index = pending.pop()
            component.add(index)
            found = neighbors[index].intersection(remaining)
            remaining.difference_update(found)
            pending.extend(found)
        result.append(component)
    return result


def inside_projected_triangle(point, triangle):
    """正面から見た三角面の内部に点があるかを判定する。

    引数: point (Vector): 確認する頂点。triangle (list[Vector]): 三角面の頂点。
    返り値: bool: XZ 平面への射影で面の内側または辺上なら真。
    """
    first, second, third = triangle
    determinant = (second.z - third.z) * (first.x - third.x) + (third.x - second.x) * (first.z - third.z)
    if abs(determinant) < 1e-12:
        return False
    a = ((second.z - third.z) * (point.x - third.x) + (third.x - second.x) * (point.z - third.z)) / determinant
    b = ((third.z - first.z) * (point.x - third.x) + (first.x - third.x) * (point.z - third.z)) / determinant
    return min(a, b, 1 - a - b) >= -0.001


def inspect_mouth_and_poop(body, errors):
    """一体の口の開閉、舌の収納、頭と両手のウンチの固定を確認する。

    引数: body (Object): メッシュ。errors (list[str]): エラーの保存先。
    返り値: dict: 口の開口率別の測定値と巻きウンチの固定先。
    """
    groups = {group.index: group.name for group in body.vertex_groups}
    brown_components = connected_components(body, palette_polygons(body, 2))
    check(len(brown_components) == 3, f"巻きウンチが頭と両手の計 3 個ではありません: {len(brown_components)}", errors)
    attachments = []
    for component in brown_components:
        owners = set()
        for index in component:
            weights = [(groups[membership.group], membership.weight) for membership in body.data.vertices[index].groups if membership.weight > WEIGHT_TOLERANCE]
            if len(weights) == 1 and abs(weights[0][1] - 1) <= WEIGHT_TOLERANCE:
                owners.add(weights[0][0])
            else:
                owners.add("固定ウェイト不正")
        owner = next(iter(owners)) if len(owners) == 1 else "複数ボーン混在"
        attachments.append({"固定先": owner, "頂点数": len(component)})
    check(sorted(item["固定先"] for item in attachments) == ["Head", "LeftHand", "RightHand"], "巻きウンチが Head、LeftHand、RightHand に各 100% 固定されていません。", errors)

    # ----------------------------------------
    # 口内の連結性と、実際のシェイプキー補間後の輪郭を確認する。
    mouth_polygons = palette_polygons(body, 5)
    mouth_components = connected_components(body, mouth_polygons)
    check(len(mouth_components) == 1, "口内が一体ではありません。独立した口が残っている可能性があります。", errors)
    mouth_indices = {index for polygon in mouth_polygons for index in polygon.vertices}
    tongue_indices = {index for polygon in palette_polygons(body, 3) for index in polygon.vertices
                      if abs((body.matrix_world @ body.data.vertices[index].co).x) < 0.1}
    check(bool(mouth_indices) and bool(tongue_indices), "口内または舌が見つかりません。", errors)
    keys = body.data.shape_keys
    if keys is None or keys.key_blocks.get("JawOpen") is None or not mouth_indices or not tongue_indices:
        return {"巻きウンチ": attachments, "口": []}
    basis = keys.key_blocks[0]
    jaw = keys.key_blocks["JawOpen"]
    for component in brown_components:
        for shape in list(keys.key_blocks)[1:]:
            moved = sum((shape.data[index].co - basis.data[index].co).length > SHAPE_EPSILON for index in component)
            check(moved == 0, f"巻きウンチの {moved} 頂点が表情 {shape.name} の影響を受けます。", errors)
    polygon_indices = {polygon.index for polygon in mouth_polygons}
    mouth_triangles = [tuple(triangle.vertices) for triangle in body.data.loop_triangles if triangle.polygon_index in polygon_indices]
    measurements = []
    for value in (0.0, 0.5, 1.0):
        coordinates = {index: body.matrix_world @ (basis.data[index].co.lerp(jaw.data[index].co, value))
                       for index in mouth_indices.union(tongue_indices)}
        triangles = [[coordinates[index] for index in triangle] for triangle in mouth_triangles]
        outside = sum(not any(inside_projected_triangle(coordinates[index], triangle) for triangle in triangles)
                      for index in tongue_indices)
        area = sum(abs((triangle[1].x - triangle[0].x) * (triangle[2].z - triangle[0].z)
                       - (triangle[1].z - triangle[0].z) * (triangle[2].x - triangle[0].x)) / 2
                   for triangle in triangles)
        check(outside == 0, f"開口率 {value:.0%} で舌の {outside} 頂点が口の輪郭からはみ出します。", errors)
        if value == 0:
            hidden = min(coordinates[index].y for index in tongue_indices) > max(coordinates[index].y for index in mouth_indices)
            check(hidden, "閉口時に舌が口内の面の裏へ収納されていません。", errors)
        measurements.append({"開口率": value, "口内の正面面積平方メートル": area, "輪郭外の舌頂点数": outside})
    check(measurements[0]["口内の正面面積平方メートル"] < measurements[2]["口内の正面面積平方メートル"] * 0.1,
          "閉口時の口内面積が全開の 10% 未満になっていません。", errors)
    return {"巻きウンチ": sorted(attachments, key=lambda item: item["固定先"]), "口": measurements}


def inspect_rig(rig, errors):
    """人型に必要なボーン階層と骨格座標を確認する。

    引数: rig (Object): アーマチュア。errors (list[str]): エラーの保存先。
    返り値: dict[str, str|None]: ボーン名と親ボーン名の対応。
    """
    expected = {"Hips": None, "Spine": "Hips", "Chest": "Spine", "Neck": "Chest", "Head": "Neck"}
    for side in ("Left", "Right"):
        expected.update({
            side + "Shoulder": "Chest",
            side + "UpperArm": side + "Shoulder",
            side + "LowerArm": side + "UpperArm",
            side + "Hand": side + "LowerArm",
            side + "UpperLeg": "Hips",
            side + "LowerLeg": side + "UpperLeg",
            side + "Foot": side + "LowerLeg",
            side + "Toes": side + "Foot",
        })
    actual = {bone.name: bone.parent.name if bone.parent else None for bone in rig.data.bones}
    check(actual == expected, "21 ボーンの名前または人型階層が想定と異なります。", errors)
    finite = all(finite_vector(bone.head_local) and finite_vector(bone.tail_local) for bone in rig.data.bones)
    check(finite, "骨格に非有限座標があります。", errors)
    return actual


def inspect_model(label, errors):
    """対象モデルの構造、サイズ、表情、ウェイトをまとめて検査する。

    引数: label (str): 検査対象の名称。errors (list[str]): エラーの保存先。
    返り値: dict: 検査対象の統計と検査結果。
    """
    body, rig = find_avatar_objects()
    bpy.context.view_layer.update()
    mesh = body.data
    mesh.calc_loop_triangles()
    vertices = [body.matrix_world @ vertex.co for vertex in mesh.vertices]
    finite = all(finite_vector(vertex.co) for vertex in mesh.vertices) and all(finite_vector(point) for point in vertices)
    check(len(vertices) > 0, "メッシュに頂点がありません。", errors)
    check(finite, "メッシュに非有限座標があります。", errors)
    if vertices and finite:
        minimum = [min(point[axis] for point in vertices) for axis in range(3)]
        maximum = [max(point[axis] for point in vertices) for axis in range(3)]
        dimensions = [maximum[axis] - minimum[axis] for axis in range(3)]
    else:
        minimum, maximum, dimensions = None, None, None
    height = dimensions[2] if dimensions else None
    check(height is not None and 1.8 <= height <= 2.1, f"全高が想定範囲の 1.8～2.1 m ではありません: {height}", errors)
    triangle_count = len(mesh.loop_triangles)
    check(0 < triangle_count < 32000, f"三角面数は 32,000 未満が必要です: {triangle_count}", errors)
    check(len(rig.data.bones) == 21, f"21 ボーンではありません: {len(rig.data.bones)}", errors)
    check(len(mesh.materials) == 1 and mesh.materials[0] is not None, "有効な材質が 1 個ではありません。", errors)
    check_palette(mesh.materials[0] if mesh.materials else None, errors)
    check(all(polygon.material_index == 0 for polygon in mesh.polygons), "存在しない材質スロットを参照している面があります。", errors)
    modifiers = [modifier for modifier in body.modifiers if modifier.type == "ARMATURE"]
    check(len(modifiers) == 1 and modifiers[0].object == rig, "PandaRig による単一のアーマチュア変形が設定されていません。", errors)
    return {
        "対象": label,
        "メッシュ名": body.name,
        "骨格名": rig.name,
        "検査対象メッシュ数": 1,
        "撮影用などの除外メッシュ数": sum(obj.type == "MESH" and obj != body for obj in bpy.context.scene.objects),
        "頂点数": len(mesh.vertices),
        "三角面数": triangle_count,
        "ボーン数": len(rig.data.bones),
        "マテリアル数": len(mesh.materials),
        "全高メートル": height,
        "寸法メートル": dimensions,
        "最小座標メートル": minimum,
        "最大座標メートル": maximum,
        "全座標が有限": finite,
        "ウェイト": inspect_weights(body, rig, errors),
        "表情": inspect_shapes(body, errors),
        "口と巻きウンチ": inspect_mouth_and_poop(body, errors),
        "ボーン階層": inspect_rig(rig, errors),
    }


def compare_models(source, imported, errors):
    """FBX の再取込で構造、サイズ、表情の変位が保持されたか比較する。

    引数: source/imported (dict): 編集用と再取込モデルの検査結果。
        errors (list[str]): エラーの保存先。
    返り値: dict: 比較対象と許容誤差。
    """
    count_keys = ("頂点数", "三角面数", "ボーン数", "マテリアル数", "検査対象メッシュ数")
    for key in count_keys:
        check(source[key] == imported[key], f"FBX 再取込で {key} が変化しました: {source[key]} → {imported[key]}", errors)
    for key in ("寸法メートル", "最小座標メートル", "最大座標メートル"):
        if source[key] is None or imported[key] is None:
            errors.append(f"{key} を比較できません。")
            continue
        difference = max(abs(first - second) for first, second in zip(source[key], imported[key]))
        check(difference <= POSITION_TOLERANCE, f"FBX 再取込で {key} が許容誤差を超えて変化しました: {difference} m", errors)
    for name in EXPECTED_SHAPES:
        if name not in source["表情"] or name not in imported["表情"]:
            errors.append(f"FBX の表情 {name} を比較できません。")
            continue
        original = source["表情"][name]
        restored = imported["表情"][name]
        check(original["変位頂点数"] == restored["変位頂点数"], f"{name} の変位頂点数が FBX 再取込で変化しました。", errors)
        for key in ("最大変位メートル", "二乗平均平方根メートル"):
            difference = abs(original[key] - restored[key])
            check(difference <= POSITION_TOLERANCE, f"{name} の {key} が FBX 再取込で変化しました: {difference} m", errors)
    check(imported["撮影用などの除外メッシュ数"] == 0, "FBX に余分なメッシュが含まれています。", errors)
    return {"数量の比較": list(count_keys), "座標と表情変位の許容誤差メートル": POSITION_TOLERANCE}


def rotate_pose_bone(rig, name, world_axis, degrees):
    """骨格の基準軸へ変換したワールド軸で確認用の関節を曲げる。

    引数: rig (Object): アーマチュア。name (str): ボーン名。
        world_axis (tuple): ワールド回転軸。degrees (float): 回転角度。
    返り値: なし (None)。
    """
    bone = rig.pose.bones[name]
    axis = (rig.matrix_world @ bone.bone.matrix_local).to_3x3().inverted() @ Vector(world_axis)
    bone.rotation_mode = "QUATERNION"
    bone.rotation_quaternion = Quaternion(axis.normalized(), math.radians(degrees))


def render_joint_preview():
    """肘と膝を曲げた状態を撮影し、関節の目視確認画像を保存する。

    引数: なし。読み込み中の編集用シーンを使用する。
    返り値: dict: 保存先と撮影用関節角度。編集用ファイルは上書きしない。
    """
    body, rig = find_avatar_objects()
    for bone in rig.pose.bones:
        bone.rotation_mode = "QUATERNION"
        bone.rotation_quaternion = Quaternion()
        bone.location = (0, 0, 0)
        bone.scale = (1, 1, 1)
    for shape in body.data.shape_keys.key_blocks:
        shape.value = 0.0
    rotate_pose_bone(rig, "LeftLowerArm", (0, 0, 1), -80)
    rotate_pose_bone(rig, "RightLowerArm", (0, 0, 1), 80)
    rotate_pose_bone(rig, "LeftLowerLeg", (1, 0, 0), 80)
    rotate_pose_bone(rig, "RightLowerLeg", (1, 0, 0), 80)
    scene = bpy.context.scene
    camera = scene.camera
    if camera is None:
        raise RuntimeError("関節確認に使用するカメラがありません。")
    camera.location = (4.6, -6.3, 2.65)
    camera.rotation_euler = (Vector((0, 0.03, 1.0)) - camera.location).to_track_quat("-Z", "Y").to_euler()
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = 2.28
    scene.render.resolution_x = 1000
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    if scene.render.engine == "CYCLES":
        scene.cycles.samples = 24
    scene.render.image_settings.file_format = "PNG"
    scene.render.use_stamp_filename = False
    PREVIEW_PATH.parent.mkdir(parents=True, exist_ok=True)
    scene.render.filepath = str(PREVIEW_PATH)
    bpy.context.view_layer.update()
    bpy.ops.render.render(write_still=True)
    return {
        "画像": str(PREVIEW_PATH.relative_to(ROOT)),
        "肘の曲げ角度": 80,
        "膝の曲げ角度": 80,
        "用途": "関節の潰れや隙間を人が確認するための画像。描画だけでは合否を判定しない。",
    }


def main():
    """編集用データ、関節画像、FBX 再取込を検証して日本語ログを保存する。

    引数: なし。コマンド行の --no-render (str) で関節画像の再描画を省略できる。
    返り値: なし (None)。重大な検証失敗時は RuntimeError を送出する。
    """
    errors = []
    report = {
        "結果": "検証中",
        "ウェイト正規化の許容誤差": WEIGHT_TOLERANCE,
        "検証範囲": "Blender のデータ構造と FBX 再取込。Unity の Humanoid 判定と VRChat 上の動作は未検証。",
        "編集用データ": None,
        "FBX再取込": None,
        "比較": None,
        "関節確認": None,
        "エラー": errors,
        "注意": [],
    }
    try:
        if not BLEND_PATH.is_file():
            raise RuntimeError(f"編集用データがありません: {BLEND_PATH}")
        bpy.ops.wm.open_mainfile(filepath=str(BLEND_PATH))
        report["編集用データ"] = inspect_model("編集用 Blender データ", errors)
        if "--no-render" not in sys.argv:
            try:
                report["関節確認"] = render_joint_preview()
            except Exception as exception:
                report["注意"].append(f"関節確認画像を作成できませんでした: {exception}")
        else:
            report["関節確認"] = {"状態": "コマンド行の指定により描画を省略"}
    except Exception as exception:
        errors.append(f"編集用データの検証に失敗しました: {exception}")

    # ----------------------------------------
    # 空のシーンに FBX を再取込して、編集用データと独立して検証する。
    try:
        if not FBX_PATH.is_file():
            raise RuntimeError(f"FBX がありません: {FBX_PATH}")
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=str(FBX_PATH), use_anim=False)
        report["FBX再取込"] = inspect_model("FBX 再取込データ", errors)
        if report["編集用データ"] is not None:
            report["比較"] = compare_models(report["編集用データ"], report["FBX再取込"], errors)
    except Exception as exception:
        errors.append(f"FBX 再取込の検証に失敗しました: {exception}")

    # ----------------------------------------
    # 失敗時も先に検査結果を保存し、呼び出し元へ異常を伝える。
    report["結果"] = "不合格" if errors else "合格"
    REPORT_PATH.parent.mkdir(parents=True, exist_ok=True)
    REPORT_PATH.write_text(json.dumps(report, ensure_ascii=False, indent=2, allow_nan=False), encoding="utf-8")
    print(json.dumps({"結果": report["結果"], "ログ": str(REPORT_PATH), "エラー": errors}, ensure_ascii=False))
    if errors:
        raise RuntimeError("アバターの検証に失敗しました。検証結果.json を確認してください。")


if __name__ == "__main__":
    main()
