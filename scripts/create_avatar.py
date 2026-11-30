"""丸いパンダのアバター、編集用データ、確認画像を生成する。"""

import bpy
import json
import math
import sys
from pathlib import Path
from mathutils import Vector, Quaternion

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "scripts"))
from fbx_paths import normalize_paths

OUT = ROOT / "deliverables"
PREVIEW = ROOT / "previews"
ASSETS = ROOT / "VRChatProject" / "Assets" / "Kusopanda"
PARTS = []
MOUTH_JAW_ATTRIBUTE = "口_開口差分"
MOUTH_HAPPY_ATTRIBUTE = "口_笑顔差分"
COLORS = [
    (0.94, 0.91, 0.84, 1.0),
    (0.055, 0.061, 0.074, 1.0),
    (0.43, 0.205, 0.105, 1.0),
    (0.92, 0.40, 0.48, 1.0),
    (1.0, 0.99, 0.96, 1.0),
    (0.19, 0.095, 0.10, 1.0),
    (0.72, 0.41, 0.32, 1.0),
    (0.20, 0.23, 0.27, 1.0),
]


def srgb_linear(value):
    """表示色を線形色へ変換する。

    引数: value (float): 0～1 の表示色。
    返り値: float: 対応する線形色。
    """
    return value / 12.92 if value <= 0.04045 else ((value + 0.055) / 1.055) ** 2.4


def make_palette():
    """単一マテリアル用の配色画像と材質を作成する。

    引数: なし。
    返り値: bpy.types.Material: 生成した共通材質。
    """
    palette = bpy.data.images.new("パンダの配色", width=256, height=32, alpha=False)
    pixels = []
    for row in range(32):
        for column in range(256):
            pixels.extend(COLORS[column // 32])
    palette.pixels = pixels
    texture_path = ASSETS / "Textures" / "PandaPalette.png"
    palette.file_format = "PNG"
    palette.save(filepath=str(texture_path), save_copy=True)
    palette.filepath_raw = "//../VRChatProject/Assets/Kusopanda/Textures/PandaPalette.png"
    palette.source = "FILE"
    pixels_png = texture_path.read_bytes()
    palette.pack(data=pixels_png, data_len=len(pixels_png))
    material = bpy.data.materials.new("PandaPalette")
    material.use_nodes = True
    nodes = material.node_tree.nodes
    shader = nodes.get("Principled BSDF")
    shader.inputs["Roughness"].default_value = 0.77
    shader.inputs["Specular IOR Level"].default_value = 0.26
    texture = nodes.new("ShaderNodeTexImage")
    texture.image = palette
    texture.interpolation = "Closest"
    material.node_tree.links.new(texture.outputs["Color"], shader.inputs["Base Color"])
    return material


def finish_part(obj, name, color, bone, feature=None):
    """形状に配色、頂点ウェイト、識別情報を付ける。

    引数: obj (Object): 形状。name (str): 名前。color (int): 配色番号。
        bone (str|dict): ボーン名またはウェイト。feature (str|None): 表情部位。
    返り値: Object: 設定済み形状。
    """
    obj.name = name
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.data.materials.clear()
    obj.data.materials.append(MATERIAL)
    uv = obj.data.uv_layers.active or obj.data.uv_layers.new(name="UVMap")
    for loop in uv.data:
        loop.uv = ((color + 0.5) / len(COLORS), 0.5)
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    weights = {bone: 1.0} if isinstance(bone, str) else bone
    for bone_name, weight in weights.items():
        group = obj.vertex_groups.new(name=bone_name)
        group.add(list(range(len(obj.data.vertices))), weight, "REPLACE")
    if feature:
        group = obj.vertex_groups.new(name="表情_" + feature)
        group.add(list(range(len(obj.data.vertices))), 1.0, "REPLACE")
    PARTS.append(obj)
    return obj


def ellipsoid(name, center, scale, color, bone, segments=20, rings=12, feature=None):
    """丸みのある楕円体を作成する。

    引数: name (str): 名前。center/scale (tuple): 中心と各軸半径。
        color (int): 配色番号。bone (str|dict): ウェイト。
        segments/rings (int): 分割数。feature (str|None): 表情部位。
    返り値: Object: 楕円体のメッシュ。
    """
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segments, ring_count=rings, location=center)
    obj = bpy.context.object
    obj.scale = scale
    return finish_part(obj, name, color, bone, feature)


def tube(name, points, radii, color, bone, sides=10):
    """曲線に沿う閉じた管状メッシュを作成する。

    引数: name (str): 名前。points (list): 中心座標列。radii (list): 半径列。
        color (int): 配色番号。bone (str): ボーン名。sides (int): 断面分割数。
    返り値: Object: 管状メッシュ。
    """
    vertices, faces = [], []
    for index, point in enumerate(points):
        tangent = Vector(points[min(index + 1, len(points) - 1)]) - Vector(points[max(0, index - 1)])
        tangent.normalize()
        helper = Vector((0, 1, 0)) if abs(tangent.y) < 0.9 else Vector((1, 0, 0))
        axis_u = tangent.cross(helper).normalized()
        axis_v = tangent.cross(axis_u).normalized()
        for side in range(sides):
            theta = side * 2 * math.pi / sides
            offset = (axis_u * math.cos(theta) + axis_v * math.sin(theta)) * radii[index]
            vertices.append(Vector(point) + offset)
    for index in range(len(points) - 1):
        for side in range(sides):
            a = index * sides + side
            b = index * sides + (side + 1) % sides
            faces.append((a, b, b + sides, a + sides))
    faces.append(tuple(range(sides - 1, -1, -1)))
    faces.append(tuple((len(points) - 1) * sides + i for i in range(sides)))
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return finish_part(obj, name, color, bone)


def rounded_limb(name, profiles, axis, side):
    """楕円断面を連ねて継ぎ目のない手足を作成する。

    引数: name (str): 名前。profiles (list): 軸位置と断面半径。
        axis (str): X または Z。side (str): ボーンの左右。
    返り値: Object: 連続した手足のメッシュ。
    """
    sign = 1 if side == "Left" else -1
    vertices, faces = [], []
    sides = 24
    smoothed_profiles = []
    for index in range(len(profiles) - 1):
        before = Vector(profiles[max(0, index - 1)])
        start = Vector(profiles[index])
        end = Vector(profiles[index + 1])
        after = Vector(profiles[min(len(profiles) - 1, index + 2)])
        for t in (0, 0.5):
            point = 0.5 * ((2 * start) + (-before + end) * t + (2 * before - 5 * start + 4 * end - after) * t ** 2 + (-before + 3 * start - 3 * end + after) * t ** 3)
            smoothed_profiles.append(tuple(point))
    smoothed_profiles.append(profiles[-1])
    for position, radius_y, radius_other in smoothed_profiles:
        for index in range(sides):
            theta = 2 * math.pi * index / sides
            if axis == "X":
                point = (sign * position, radius_y * math.sin(theta), 0.993 + radius_other * math.cos(theta))
            else:
                bend_y = -0.022 * max(0, 1 - abs(position - 0.276) / 0.21)
                point = (sign * 0.16 + radius_other * math.cos(theta), bend_y + radius_y * math.sin(theta), position)
            vertices.append(point)
    for row in range(len(smoothed_profiles) - 1):
        for index in range(sides):
            a = row * sides + index
            b = row * sides + (index + 1) % sides
            faces.append((a, b, b + sides, a + sides))
    faces.append(tuple(range(sides - 1, -1, -1)))
    faces.append(tuple((len(smoothed_profiles) - 1) * sides + i for i in range(sides)))
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    return finish_part(obj, name, 1, side + ("UpperArm" if axis == "X" else "UpperLeg"))


def mouth_seam(position):
    """鼻の下にある閉じた W 字の口の高さを求める。

    引数: position (float): 口の横幅を -1～1 に正規化した位置。
    返り値: float: 閉口線の高さ、単位はメートル。
    """
    return 1.184 - 0.016 * math.sin(math.pi * abs(position))


def expression_surface(name, coordinates, faces, colors, opened, smiling):
    """口の面と、結合後に適用する表情の頂点差分を作成する。

    引数: name (str): 名前。coordinates/opened/smiling (list[tuple]):
        閉口、開口、笑顔の頂点座標。faces (list[tuple]): 面の頂点番号。
        colors (list[int]): 各面の配色番号。
    返り値: Object: 頭ボーンに固定した、表情対応の口の面。
    """
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(coordinates, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    finish_part(obj, name, 1, "Head", "Mouth")
    for polygon, color in zip(mesh.polygons, colors):
        polygon.use_smooth = False
        for loop_index in polygon.loop_indices:
            mesh.uv_layers.active.data[loop_index].uv = ((color + 0.5) / len(COLORS), 0.5)
    for name, targets in ((MOUTH_JAW_ATTRIBUTE, opened), (MOUTH_HAPPY_ATTRIBUTE, smiling)):
        attribute = mesh.attributes.new(name=name, type="FLOAT_VECTOR", domain="POINT")
        for index, (origin, target) in enumerate(zip(coordinates, targets)):
            attribute.data[index].vector = Vector(target) - Vector(origin)
    return obj


def build_mouth():
    """閉じた W 字から連続的に開く一体の口と、その内側の舌を作成する。

    引数: なし。
    返り値: なし (None)。
    """
    coordinates, opened, smiling, faces, colors = [], [], [], [], []
    columns = 32
    for column in range(columns + 1):
        position = -1 + 2 * column / columns
        seam = mouth_seam(position)
        lower_open = 1.184 - 0.067 * (1 - position ** 2)
        for row, offset in enumerate((0.0035, 0.0008, -0.0008, -0.0035)):
            outer = row in (0, 3)
            x = position * (0.073 if outer else 0.069)
            y = -0.351 if outer else -0.349
            z = seam + offset
            coordinates.append((x, y, z))
            opened.append((x, y, (lower_open if row >= 2 else seam) + offset))
            smiling.append((x * 1.06, y, z + 0.003 * position ** 2))
    for column in range(columns):
        for row, color in enumerate((1, 5, 1)):
            index = column * 4 + row
            faces.append((index, index + 1, index + 5, index + 4))
            colors.append(color)
    faces.extend(((0, 3, 2, 1), (columns * 4, columns * 4 + 1, columns * 4 + 2, columns * 4 + 3)))
    colors.extend((1, 1))
    expression_surface("鼻の下で開閉する一体の口", coordinates, faces, colors, opened, smiling)

    # ----------------------------------------
    # 舌も閉口線へ収納し、開口率に応じて同じ口の内部に現れる。
    coordinates, opened, smiling, faces = [], [], [], []
    columns = 16
    for column in range(columns + 1):
        position = -1 + 2 * column / columns
        x = position * 0.026
        mouth_position = x / 0.069
        seam = mouth_seam(mouth_position)
        radius = math.sqrt(max(0, 1 - position ** 2))
        lower_open = 1.184 - 0.067 * (1 - mouth_position ** 2)
        for direction in (1, -1):
            z = seam + direction * (0.0001 + 0.0002 * radius)
            coordinates.append((x, -0.3486, z))
            opened.append((x, -0.3505, lower_open + 0.010 + direction * (0.0001 + 0.007 * radius)))
            smiling.append((x * 1.06, -0.3486, z + 0.003 * mouth_position ** 2))
    for column in range(columns):
        index = column * 2
        faces.append((index, index + 1, index + 3, index + 2))
    expression_surface("口の輪郭内に収まる舌", coordinates, faces, [3] * len(faces), opened, smiling)


def spiral_poop(name, base, scale, bone, steps=160, sides=14):
    """先端と根元の丸い巻きウンチを、指定ボーンに固定して作成する。

    引数: name (str): 名前。base (tuple[float]): 渦の根元の中心座標。
        scale (float): 頭用を 1 とする倍率。bone (str): 固定先ボーン名。
        steps/sides (int): 渦の経路と管の断面の分割数。
    返り値: Object: 単一ボーンのウェイトが 100% の巻きウンチ。
    """
    points, radii = [], []
    for index in range(steps + 1):
        t = index / steps
        theta = 2 * math.pi * (2.65 * t + 0.24)
        radius = 0.157 * (1 - t) ** 0.83
        tip = max(0, (t - 0.88) / 0.12)
        offset = Vector((radius * math.cos(theta) + 0.043 * tip ** 2, radius * math.sin(theta), 0.30 * t + 0.038 * tip))
        points.append(tuple(Vector(base) + offset * scale))
        radii.append(scale * max(0.0012, 0.073 * (1 - t) ** 0.60))
    start = Vector(points[0])
    tangent = (Vector(points[1]) - start).normalized()
    cap_points, cap_radii = [], []
    for index in range(6):
        theta = (index + 0.03) / 6 * math.pi / 2
        cap_points.append(tuple(start - tangent * radii[0] * math.cos(theta)))
        cap_radii.append(radii[0] * math.sin(theta))
    return tube(name, cap_points + points, cap_radii + radii, 2, bone, sides)


def build_body():
    """頭、胴体、手足、顔、巻きウンチを作成する。

    引数: なし。
    返り値: なし (None)。
    """
    ellipsoid("ふっくらした胴体", (0, 0.025, 0.72), (0.30, 0.224, 0.37), 0, {"Hips": 0.25, "Spine": 0.75}, 32, 20)
    ellipsoid("黒い肩まわり", (0, 0.012, 0.97), (0.296, 0.198, 0.15), 1, "Chest", 32, 16)
    ellipsoid("まるいしっぽ", (0, 0.235, 0.59), (0.10, 0.092, 0.10), 0, "Hips", 20, 12)
    ellipsoid("大きなまんまる頭", (0, -0.005, 1.278), (0.398, 0.294, 0.332), 0, "Head", 40, 28)

    # ----------------------------------------
    # 左右の部品を対称に作成する。
    for sign, side in ((1, "Left"), (-1, "Right")):
        ellipsoid(side + "の耳", (sign * 0.307, 0.008, 1.521), (0.132, 0.092, 0.143), 1, "Head", 24, 16)
        ellipsoid(side + "の耳の内側", (sign * 0.313, -0.073, 1.532), (0.076, 0.014, 0.081), 7, "Head", 20, 12)
        rounded_limb(side + "の脚", [(0.08, 0.04, 0.04), (0.12, 0.092, 0.091), (0.19, 0.107, 0.104), (0.26, 0.107, 0.104), (0.32, 0.112, 0.110), (0.40, 0.125, 0.118), (0.49, 0.106, 0.105), (0.56, 0.04, 0.05)], "Z", side)
        ellipsoid(side + "の足", (sign * 0.16, -0.066, 0.105), (0.132, 0.185, 0.102), 1, side + "Foot", 28, 16)
        rounded_limb(side + "の腕と手", [(0.17, 0.035, 0.04), (0.22, 0.091, 0.098), (0.29, 0.105, 0.115), (0.37, 0.105, 0.114), (0.44, 0.099, 0.104), (0.49, 0.094, 0.099), (0.55, 0.093, 0.099), (0.61, 0.090, 0.096), (0.69, 0.079, 0.083), (0.74, 0.085, 0.096), (0.79, 0.090, 0.105), (0.84, 0.077, 0.090), (0.88, 0.048, 0.060), (0.902, 0.004, 0.005)], "X", side)
        ellipsoid(side + "の親指", (sign * 0.734, -0.023, 0.904), (0.057, 0.063, 0.065), 1, side + "Hand", 20, 12)
        ellipsoid(side + "の肉球", (sign * 0.785, -0.087, 0.986), (0.057, 0.008, 0.048), 6, side + "Hand", 20, 12)
        for toe in range(3):
            ellipsoid(side + "の小さな肉球" + str(toe), (sign * (0.758 + toe * 0.032), -0.073, 1.049), (0.014, 0.010, 0.018), 6, side + "Hand", 12, 8)
        spiral_poop(side + "の掌に載せた巻きウンチ", (sign * 0.79, -0.11, 1.075), 0.42, side + "Hand", 64, 8)
        patch = ellipsoid(side + "の目の模様", (sign * 0.158, -0.251, 1.307), (0.109, 0.048, 0.132), 1, "Head", 28, 20)
        patch.rotation_euler.y = sign * math.radians(17)
        ellipsoid(side + "の白目", (sign * 0.156, -0.294, 1.321), (0.047, 0.023, 0.058), 4, "Head", 24, 16, side + "Eye")
        ellipsoid(side + "の黒目", (sign * 0.151, -0.314, 1.318), (0.031, 0.014, 0.041), 1, "Head", 24, 16, side + "Eye")
        ellipsoid(side + "の目の光", (sign * 0.151 - 0.009, -0.326, 1.335), (0.010, 0.005, 0.013), 4, "Head", 16, 10, side + "Eye")
        ellipsoid(side + "の目の小さな光", (sign * 0.151 + 0.009, -0.327, 1.306), (0.005, 0.003, 0.006), 4, "Head", 12, 8, side + "Eye")
        cheek = ellipsoid(side + "のほっぺ", (sign * 0.260, -0.218, 1.187), (0.052, 0.010, 0.027), 3, "Head", 24, 12)
        cheek.rotation_euler.z = sign * math.radians(38)

    # ----------------------------------------
    # 小さな鼻と、口パク対応の口を作成する。
    ellipsoid("白い口まわり", (0, -0.277, 1.172), (0.156, 0.066, 0.103), 0, "Head", 28, 18)
    ellipsoid("ちいさな鼻", (0, -0.344, 1.218), (0.038, 0.024, 0.025), 1, "Head", 24, 14)
    ellipsoid("鼻の光", (-0.010, -0.366, 1.225), (0.010, 0.003, 0.004), 7, "Head", 12, 8)
    build_mouth()
    tube("鼻と口のつなぎ", [(0, -0.350, 1.201), (0, -0.350, 1.186)], [0.004, 0.004], 1, "Head", 8)

    # ----------------------------------------
    # 一本のなめらかな渦巻きで、お菓子のようなウンチを作成する。
    spiral_poop("頭に乗った巻きウンチ", (0, 0.018, 1.609), 1, "Head")


def build_rig():
    """T ポーズの人型リグを作成する。

    引数: なし。
    返り値: Object: 21 ボーンのアーマチュア。
    """
    bpy.ops.object.select_all(action="DESELECT")
    armature = bpy.data.armatures.new("パンダの骨格")
    rig = bpy.data.objects.new("PandaRig", armature)
    bpy.context.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    rig.select_set(True)
    rig.show_in_front = True
    bpy.ops.object.mode_set(mode="EDIT")
    specifications = [
        ("Hips", (0, 0, 0.49), (0, 0, 0.66), None),
        ("Spine", (0, 0, 0.66), (0, 0, 0.84), "Hips"),
        ("Chest", (0, 0, 0.84), (0, 0, 1.01), "Spine"),
        ("Neck", (0, 0, 1.01), (0, 0, 1.105), "Chest"),
        ("Head", (0, 0, 1.105), (0, 0, 1.49), "Neck"),
    ]
    for sign, side in ((1, "Left"), (-1, "Right")):
        specifications.extend([
            (side + "Shoulder", (sign * 0.04, 0, 0.993), (sign * 0.25, 0, 0.993), "Chest"),
            (side + "UpperArm", (sign * 0.25, 0, 0.993), (sign * 0.49, 0, 0.993), side + "Shoulder"),
            (side + "LowerArm", (sign * 0.49, 0, 0.993), (sign * 0.703, 0, 0.993), side + "UpperArm"),
            (side + "Hand", (sign * 0.703, 0, 0.993), (sign * 0.865, 0, 0.993), side + "LowerArm"),
            (side + "UpperLeg", (sign * 0.16, 0, 0.49), (sign * 0.16, -0.022, 0.276), "Hips"),
            (side + "LowerLeg", (sign * 0.16, -0.022, 0.276), (sign * 0.16, 0, 0.105), side + "UpperLeg"),
            (side + "Foot", (sign * 0.16, 0, 0.105), (sign * 0.16, -0.16, 0.063), side + "LowerLeg"),
            (side + "Toes", (sign * 0.16, -0.16, 0.063), (sign * 0.16, -0.225, 0.063), side + "Foot"),
        ])
    for name, head, tail, parent in specifications:
        bone = armature.edit_bones.new(name)
        bone.head, bone.tail = head, tail
        if parent:
            bone.parent = armature.edit_bones[parent]
    bpy.ops.object.mode_set(mode="OBJECT")
    return rig


def combine_and_bind(rig):
    """全部品を結合し、表情とスムーズな関節ウェイトを設定する。

    引数: rig (Object): アーマチュア。
    返り値: Object: 表情を備えた単一メッシュ。
    """
    bpy.ops.object.select_all(action="DESELECT")
    for obj in PARTS:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = PARTS[0]
    bpy.ops.object.join()
    body = bpy.context.object
    body.name = "PandaBody"
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    bpy.ops.object.material_slot_remove_unused()
    body.parent = rig
    modifier = body.modifiers.new("骨格による変形", "ARMATURE")
    modifier.object = rig
    modifier.use_deform_preserve_volume = False
    body.shape_key_add(name="Basis")
    blink = body.shape_key_add(name="Blink")
    jaw = body.shape_key_add(name="JawOpen")
    happy = body.shape_key_add(name="Happy")
    groups = {group.index: group.name for group in body.vertex_groups}
    for vertex in body.data.vertices:
        memberships = {groups[group.group] for group in vertex.groups}
        if "表情_LeftEye" in memberships or "表情_RightEye" in memberships:
            blink.data[vertex.index].co.z = 1.316 + (vertex.co.z - 1.316) * 0.045
            happy.data[vertex.index].co.z = 1.316 + (vertex.co.z - 1.316) * 0.09 + 0.010 * (1 - min(1, abs(abs(vertex.co.x) - 0.156) / 0.047) ** 2)
        if "表情_Mouth" in memberships:
            jaw.data[vertex.index].co += body.data.attributes[MOUTH_JAW_ATTRIBUTE].data[vertex.index].vector
            happy.data[vertex.index].co += body.data.attributes[MOUTH_HAPPY_ATTRIBUTE].data[vertex.index].vector
    for name in (MOUTH_JAW_ATTRIBUTE, MOUTH_HAPPY_ATTRIBUTE):
        body.data.attributes.remove(body.data.attributes[name])

    # ----------------------------------------
    # 肘、膝、胴体の接続部分にウェイトをなじませる。
    for vertex in body.data.vertices:
        memberships = {groups[group.group] for group in vertex.groups}
        for side in ("Left", "Right"):
            upper_arm, lower_arm = side + "UpperArm", side + "LowerArm"
            if memberships.intersection({upper_arm, lower_arm}):
                ratio = max(0.0, min(1.0, (abs(vertex.co.x) - 0.435) / 0.11))
                hand_ratio = max(0.0, min(1.0, (abs(vertex.co.x) - 0.66) / 0.075))
                body.vertex_groups[upper_arm].add([vertex.index], 1 - ratio, "REPLACE")
                lower_group = body.vertex_groups.get(lower_arm) or body.vertex_groups.new(name=lower_arm)
                lower_group.add([vertex.index], ratio * (1 - hand_ratio), "REPLACE")
                body.vertex_groups[side + "Hand"].add([vertex.index], hand_ratio, "REPLACE")
            upper_leg, lower_leg = side + "UpperLeg", side + "LowerLeg"
            if memberships.intersection({upper_leg, lower_leg}):
                ratio = max(0.0, min(1.0, (0.325 - vertex.co.z) / 0.10))
                body.vertex_groups[upper_leg].add([vertex.index], 1 - ratio, "REPLACE")
                lower_group = body.vertex_groups.get(lower_leg) or body.vertex_groups.new(name=lower_leg)
                lower_group.add([vertex.index], ratio, "REPLACE")
            foot = side + "Foot"
            if foot in memberships:
                toe_ratio = 0.7 * max(0.0, min(1.0, (-vertex.co.y - 0.12) / 0.10))
                body.vertex_groups[foot].add([vertex.index], 1 - toe_ratio, "REPLACE")
                toe_group = body.vertex_groups.get(side + "Toes") or body.vertex_groups.new(name=side + "Toes")
                toe_group.add([vertex.index], toe_ratio, "REPLACE")
        if "Spine" in memberships:
            ratio = max(0.0, min(1.0, (vertex.co.z - 0.53) / 0.35))
            body.vertex_groups["Hips"].add([vertex.index], 1 - ratio, "REPLACE")
            body.vertex_groups["Spine"].add([vertex.index], ratio, "REPLACE")
    for group in list(body.vertex_groups):
        if group.name.startswith("表情_"):
            body.vertex_groups.remove(group)
    return body


def point_at(obj, point):
    """カメラまたは照明を指定座標へ向ける。

    引数: obj (Object): 対象。point (tuple): 注視座標。
    返り値: なし (None)。
    """
    obj.rotation_euler = (Vector(point) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup_studio():
    """柔らかな照明と撮影用背景を設定する。

    引数: なし。
    返り値: Object: 撮影用カメラ。
    """
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 32
    scene.cycles.use_denoising = True
    scene.render.resolution_x = 1200
    scene.render.resolution_y = 1200
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.use_stamp_filename = False
    scene.world.color = (0.28, 0.28, 0.28)
    scene.view_settings.view_transform = "AgX"
    bpy.ops.mesh.primitive_plane_add(size=200, location=(0, 0, -0.002))
    floor = bpy.context.object
    floor.name = "撮影用の床（書き出し対象外）"
    material = bpy.data.materials.new("あたたかい背景")
    material.diffuse_color = (0.69, 0.54, 0.45, 1)
    material.use_nodes = True
    material.node_tree.nodes.get("Principled BSDF").inputs["Base Color"].default_value = (0.69, 0.54, 0.45, 1)
    material.node_tree.nodes.get("Principled BSDF").inputs["Roughness"].default_value = 0.9
    floor.data.materials.append(material)
    for name, location, power, size in [
        ("大きな正面光", (-3.5, -4.5, 6), 500, 4.0),
        ("やさしい補助光", (3, -2, 3), 200, 3.5),
        ("輪郭の光", (0.5, 3, 5), 450, 3.0),
    ]:
        bpy.ops.object.light_add(type="AREA", location=location)
        light = bpy.context.object
        light.name = name
        light.data.energy = power
        light.data.shape = "DISK"
        light.data.size = size
        point_at(light, (0, 0, 0.9))
    bpy.ops.object.camera_add(location=(2.7, -6.5, 2.7))
    camera = bpy.context.object
    camera.name = "確認用カメラ"
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = 2.42
    point_at(camera, (0, 0, 0.98))
    scene.camera = camera
    return camera


def pose_arm(rig, side, degrees):
    """上腕を下ろすための撮影用ポーズを設定する。

    引数: rig (Object): リグ。side (str): 左右。degrees (float): 回転角。
    返り値: なし (None)。
    """
    bone = rig.pose.bones[side + "UpperArm"]
    axis = bone.bone.matrix_local.to_3x3().inverted() @ Vector((0, 1, 0))
    bone.rotation_mode = "QUATERNION"
    bone.rotation_quaternion = Quaternion(axis, math.radians(degrees))


def render_image(camera, name, location, target=(0, 0, 0.98)):
    """指定した視点から確認画像を保存する。

    引数: camera (Object): カメラ。name (str): ファイル名。
        location/target (tuple): カメラ位置と注視点。
    返り値: なし (None)。
    """
    camera.location = location
    point_at(camera, target)
    bpy.context.scene.render.filepath = str(PREVIEW / name)
    bpy.ops.render.render(write_still=True)


def export_avatar(rig, body):
    """リグ付き FBX と検証用統計を保存する。

    引数: rig/body (Object): アーマチュアとメッシュ。
    返り値: dict: モデルの測定結果。
    """
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    body.select_set(True)
    bpy.context.view_layer.objects.active = rig
    fbx_path = ASSETS / "Models" / "Kusopanda.fbx"
    bpy.ops.export_scene.fbx(
        filepath=str(fbx_path),
        use_selection=True, object_types={"ARMATURE", "MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
        axis_forward="-Z", axis_up="Y", add_leaf_bones=False,
        use_armature_deform_only=True, bake_anim=False,
        use_mesh_modifiers=False, mesh_smooth_type="FACE", path_mode="COPY",
        embed_textures=True, primary_bone_axis="Y", secondary_bone_axis="X",
    )
    normalize_paths(fbx_path)
    body.data.calc_loop_triangles()
    values = {
        "三角面数": len(body.data.loop_triangles),
        "頂点数": len(body.data.vertices),
        "ボーン数": len(rig.data.bones),
        "メッシュ数": 1,
        "マテリアル数": len(body.data.materials),
        "表情": [key.name for key in body.data.shape_keys.key_blocks if key.name != "Basis"],
        "全高メートル": round(max(v.co.z for v in body.data.vertices) - min(v.co.z for v in body.data.vertices), 4),
        "視点_Unity": [0, 1.32, 0.32],
        "用途": "PC版のVRChat向けアバター。数値はBlenderでの書き出し時に計測。",
    }
    (OUT / "モデル情報.json").write_text(json.dumps(values, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(values, ensure_ascii=False))
    return values


def main():
    """アバター生成と成果物保存、撮影を順に実行する。

    引数: なし。--no-render で撮影を省略し、--export-only で編集済みの
        Blender ファイルから FBX と計測結果だけを更新する。
    返り値: なし (None)。
    """
    global MATERIAL
    for directory in (OUT, PREVIEW, ASSETS / "Models", ASSETS / "Textures"):
        directory.mkdir(parents=True, exist_ok=True)
    if "--export-only" in sys.argv:
        bpy.ops.wm.open_mainfile(filepath=str(OUT / "Kusopanda.blend"))
        palette = bpy.data.images["パンダの配色"]
        texture_path = ASSETS / "Textures" / "PandaPalette.png"
        if palette.packed_file:
            texture_path.write_bytes(palette.packed_file.data)
        else:
            palette.save(filepath=str(texture_path), save_copy=True)
            pixels_png = texture_path.read_bytes()
            palette.pack(data=pixels_png, data_len=len(pixels_png))
        export_avatar(bpy.data.objects["PandaRig"], bpy.data.objects["PandaBody"])
        return

    # ----------------------------------------
    # 形状と撮影環境を初期状態から作る。
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    bpy.context.scene.unit_settings.system = "METRIC"
    bpy.context.scene.unit_settings.scale_length = 1.0
    MATERIAL = make_palette()
    build_body()
    rig = build_rig()
    body = combine_and_bind(rig)
    export_avatar(rig, body)
    camera = setup_studio()
    bpy.context.scene["説明"] = "PC版VRChat向けのくそぱんだ。Tポーズの骨格、まばたき、口パク、笑顔を用意。撮影用の床と照明はFBXに含まれません。"
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.data.orphans_purge(do_recursive=True)
    for screen in bpy.data.screens:
        for area in screen.areas:
            for space in area.spaces:
                if space.type == "FILE_BROWSER" and space.params:
                    space.params.directory = b"/" * 1023
                    space.params.directory = b"//"
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT / "Kusopanda.blend"), relative_remap=False)
    if "--no-render" not in sys.argv:
        pose_arm(rig, "Left", 63)
        pose_arm(rig, "Right", -63)
        render_image(camera, "01_完成イメージ.png", (2.7, -6.5, 2.7))
        render_image(camera, "02_正面.png", (0, -7, 1.45))
        render_image(camera, "03_背面.png", (2.7, 6.5, 2.4))
        body.data.shape_keys.key_blocks["Happy"].value = 1
        render_image(camera, "04_にっこり.png", (0.7, -7, 2.1))
        body.data.shape_keys.key_blocks["Happy"].value = 0
        pose_arm(rig, "Left", 0)
        pose_arm(rig, "Right", 0)
        render_image(camera, "05_Tポーズ.png", (0, -7, 1.35))


if __name__ == "__main__":
    main()
