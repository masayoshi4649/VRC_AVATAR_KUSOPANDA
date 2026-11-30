"""くそぱんだのインポート用 Unity パッケージと編集用 ZIP を作る。"""

import gzip
import io
import re
import sys
import tarfile
import zipfile
from pathlib import Path
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
UNITY = ROOT / "VRChatProject"
ASSETS = UNITY / "Assets" / "Kusopanda"
OUTPUT = ROOT / "deliverables"
PACKAGE = "Kusopanda_PC.unitypackage"
BUNDLE = "Kusopanda_PC_制作一式.zip"
GUID = re.compile(rb"^guid:[ \t]*([0-9a-fA-F]{32})[ \t]*\r?$", re.MULTILINE)
AVATAR_ID = re.compile(rb"avtr_[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}", re.IGNORECASE)
BLUEPRINT_FIELD = re.compile(
    rb"^[ \t]*(?:blueprintId:[ \t]*|propertyPath:[ \t]*blueprintId[ \t]*\r?\n[ \t]*value:[ \t]*)([^\r\n]*)",
    re.MULTILINE | re.IGNORECASE,
)


def check_public_asset(path, data):
    """Unity アセットに公開先アバターの識別子が保存されていないか確認する。

    引数: path (Path) は素材名。data (bytes) はその内容。
    返り値: なし (None)。個人のアバターへの参照がある場合は ValueError。
    """
    if path.suffix in (".unity", ".prefab") and not data.startswith(b"%YAML"):
        raise ValueError(f"Blueprint ID の確認にはテキスト形式で保存してください。{path.name}")
    if AVATAR_ID.search(data) or any(value.strip() not in (b"", b"''", b'""') for value in BLUEPRINT_FIELD.findall(data)):
        raise ValueError(f"アバターの識別子が残っています。公開用コピーで Blueprint ID を外してください。{path.name}")


def read_assets():
    """公開プロジェクトから素材・フォルダーのメタ情報と内容を取得する。

    引数: なし。
    返り値: dict[str, tuple[bytes, bytes | None]] 型の Unity パス別メタ情報と本体。
        フォルダーの本体は None。欠落したメタ情報や重複した GUID はエラーにする。
    """
    assets = {}
    paths = [ASSETS, *sorted(ASSETS.rglob("*"))]
    for path in paths:
        if path.suffix == ".meta" or any(p.startswith(".") or p.endswith(("~", ".fbm")) for p in path.relative_to(UNITY).parts):
            continue
        metadata = path.with_name(path.name + ".meta").read_bytes()
        data = path.read_bytes() if path.is_file() else None
        if data is not None:
            check_public_asset(path, data)
        assets[path.relative_to(UNITY).as_posix()] = (metadata, data)

    # ----------------------------------------
    # パッケージ単体でもライセンス表示を参照できるようにする。
    license_path = "Assets/Kusopanda/LICENSE.txt"
    if license_path in assets:
        raise ValueError(f"ライセンス表示の格納先が重複しています。{license_path}")
    license_metadata = b"fileFormatVersion: 2\nguid: c2753218b8d356d4ab63d786c59508d0\nTextScriptImporter:\n  externalObjects: {}\n"
    assets[license_path] = (license_metadata, (ROOT / "LICENSE").read_bytes())
    return assets


def write_package(output, assets):
    """既存の Unity GUID、インポート設定、各素材を .unitypackage に保存する。

    引数: output (Path) は出力先。assets (dict) は Unity パス別のメタ情報と素材。
    返り値: なし (None)。書き込み後に各エントリーの内容を照合する。
    """
    entries = {}
    for path, (metadata, data) in assets.items():
        if "Editor" in Path(path).parts:
            continue
        match = GUID.search(metadata)
        if not match:
            raise ValueError(f"メタ情報の GUID を読めません。{path}")
        guid = match.group(1).decode("ascii").lower()
        if guid in entries:
            raise ValueError(f"GUID が重複しています。{path}")
        entries[guid] = None
        entries[guid + "/pathname"] = path.encode("utf-8")
        entries[guid + "/asset.meta"] = metadata
        if data is not None:
            entries[guid + "/asset"] = data

    # ----------------------------------------
    # Unity が読み込む tar.gz を作成し、すべてのデータを読み戻す。
    with output.open("wb") as stream, gzip.GzipFile("archtemp.tar", "wb", fileobj=stream, mtime=0) as compressed:
        with tarfile.open(fileobj=compressed, mode="w", format=tarfile.USTAR_FORMAT) as archive:
            for name, data in sorted(entries.items()):
                info = tarfile.TarInfo(name)
                if data is None:
                    # Unity のパッケージと同様、GUID のディレクトリを子要素より先に格納する。
                    info.type = tarfile.DIRTYPE
                    info.mode = 0o755
                    archive.addfile(info)
                else:
                    info.size = len(data)
                    archive.addfile(info, io.BytesIO(data))
    with tarfile.open(output, "r:gz") as archive:
        for name, data in entries.items():
            if data is None:
                if not archive.getmember(name).isdir():
                    raise ValueError(f"素材の GUID ディレクトリがありません。{name}")
            elif archive.extractfile(name).read() != data:
                raise ValueError(f"梱包した素材が一致しません。{name}")


def write_bundle(output, package, assets):
    """モデル、制作スクリプト、画像、VCC 用プロジェクトを ZIP にまとめる。

    引数: output (Path) は出力先。package (Path) は生成済み Unity パッケージ。
        assets (dict) は検査済みの Unity パス別メタ情報と素材。
    返り値: なし (None)。ZIP の整合性検査で不一致があれば ValueError。
    """
    files = [ROOT / "README.md", ROOT / "LICENSE", ROOT / ".gitignore", OUTPUT / "Kusopanda.blend"]
    optional = [ROOT / ".gitattributes", OUTPUT / "モデル情報.json", OUTPUT / "検証結果.json"]
    files.extend(path for path in optional if path.is_file())
    files.extend(sorted((ROOT / "scripts").glob("*.py")))
    files.extend(sorted((ROOT / "previews").glob("*.png")))
    files.extend(UNITY / "Packages" / name for name in (".gitignore", "manifest.json", "packages-lock.json", "vpm-manifest.json"))
    files.extend(sorted(path for path in (UNITY / "ProjectSettings").rglob("*") if path.is_file() and path.suffix in (".asset", ".json", ".txt")))

    # ----------------------------------------
    # 公開モデルで使用する素材だけを、プロジェクト内の相対パスで配置する。
    with zipfile.ZipFile(output, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=7) as archive:
        for path in files:
            archive.write(path, path.relative_to(ROOT).as_posix())
        archive.write(package, "deliverables/" + PACKAGE)
        for path, (metadata, data) in assets.items():
            if path == "Assets/Kusopanda/LICENSE.txt":
                continue
            archive.writestr("VRChatProject/" + path + ".meta", metadata)
            if data is not None:
                archive.writestr("VRChatProject/" + path, data)
    with zipfile.ZipFile(output) as archive:
        if archive.testzip() is not None:
            raise ValueError("制作一式 ZIP の整合性検査に失敗しました。")


def main():
    """両方のアーカイブを一時フォルダーで完成させてから配布先へ配置する。

    引数: なし。
    返り値: なし (None)。
    """
    assets = read_assets()
    OUTPUT.mkdir(exist_ok=True)
    with TemporaryDirectory(dir=OUTPUT) as directory:
        package = Path(directory) / PACKAGE
        bundle = Path(directory) / BUNDLE
        write_package(package, assets)
        write_bundle(bundle, package, assets)
        package.replace(OUTPUT / PACKAGE)
        bundle.replace(OUTPUT / BUNDLE)
    print(f"deliverables/{PACKAGE} と deliverables/{BUNDLE} を作成し、内容を検査しました。")


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()
