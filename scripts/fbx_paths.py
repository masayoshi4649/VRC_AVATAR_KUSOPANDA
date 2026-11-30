"""Blender 4.5 の FBX 入出力を使い、モデル内のファイル参照を持ち運べる形にする。"""

from pathlib import Path
from tempfile import NamedTemporaryFile

from io_scene_fbx import encode_bin, parse_fbx


# Blender の FBX 要素に格納される型コードと、同じ型を書き出すメソッド。
PROPERTY_WRITERS = {
    "Z": "add_int8", "Y": "add_int16", "I": "add_int32", "L": "add_int64",
    "B": "add_bool", "C": "add_char", "F": "add_float32", "D": "add_float64",
    "S": "add_string", "R": "add_bytes", "i": "add_int32_array",
    "l": "add_int64_array", "f": "add_float32_array", "d": "add_float64_array",
    "b": "add_bool_array", "c": "add_byte_array",
}


def copy_element(source, texture_path=None):
    """FBX の要素と子孫を、テクスチャ・制作ファイルへの参照を相対化して複写する。

    引数: source (parse_fbx.FBXElem) は読取元。texture_path (bytes | None) は
        親の Video または Texture に記録された FBX からの相対パス。
    返り値: encode_bin.FBXElem 型の書き出し用要素。
    """
    if source.id in (b"Video", b"Texture"):
        texture_path = next((child.props[0] for child in source.elems if child.id == b"RelativeFilename"), None)

    properties = source.props.copy()
    if texture_path and source.id.lower() == b"filename":
        properties[0] = texture_path
    elif texture_path and source.id == b"P" and properties[0] == b"Path":
        properties[-1] = texture_path
    elif source.id == b"P" and properties[0].endswith(b"ApplicationNativeFile"):
        properties[-1] = properties[-1].replace(b"\\", b"/").rsplit(b"/", 1)[-1]

    # ----------------------------------------
    # 数値型・配列型、骨格や埋め込み画像を含む要素の並びを引き継ぐ。
    target = encode_bin.FBXElem(source.id)
    for kind, value in zip(source.props_type, properties):
        getattr(target, PROPERTY_WRITERS[chr(kind)])(value)
    target.elems.extend(copy_element(child, texture_path) for child in source.elems)
    return target


def normalize_paths(path):
    """FBX 内のファイル参照を相対化してから元の FBX と入れ替える。

    引数: path (pathlib.Path) は Blender で書き出した FBX。
    返り値: なし (None)。
    """
    source, version = parse_fbx.parse(str(path))
    target = copy_element(source)
    with NamedTemporaryFile(dir=path.parent, suffix="~", delete=False) as temporary:
        output = Path(temporary.name)
    try:
        encode_bin.write(str(output), target, version)
        output.replace(path)
    finally:
        output.unlink(missing_ok=True)
