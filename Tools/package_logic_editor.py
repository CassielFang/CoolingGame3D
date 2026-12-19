"""Build the distributable logic-editor release artifacts.

Two outputs are written into Dist/:
  * logic-editor-unity-*.unitypackage : Unity import package (menu entry, runtime
    support scripts and a copy of the Python editor under Assets/LogicTool).
  * logic-editor-*.zip : the Python editor itself, ready to unzip at a project
    root (Tools/logic-editor/...).

Only files that belong to the helper tool are packaged.  .venv, caches, test
outputs and unrelated in-progress game changes are intentionally excluded.
"""

from __future__ import annotations

import hashlib
import io
import tarfile
import time
import uuid
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOOL = ROOT / "Tools" / "logic-editor"
DIST = ROOT / "Dist"
STAMP = time.strftime("%Y%m%d")

# Unity-side scripts added or updated for the helper tool.  We keep their
# existing .meta files so GUID references inside prefabs/scenes remain valid.
UNITY_FILES = [
    "Assets/Editor/Focus/LogicToolLauncher.cs",
    "Assets/Scripts/Core/Model/ContentModel.cs",
    "Assets/Scripts/Core/Model/DialogueModel.cs",
    "Assets/Scripts/Runtime/Art/ArtCatalog.cs",
    "Assets/Scripts/Runtime/UI/DialogueOverlay.cs",
    "Assets/Scripts/Runtime/UI/PortraitLayer.cs",
    "Assets/Scripts/Runtime/UI/VisualNovelImageProfiles.cs",
]

# Files / directories that should not be shipped to end users.
EXCLUDE_PARTS = {
    ".venv",
    "__pycache__",
    ".pytest_cache",
    ".pytest_cache",
    "tests",
}


def tool_files() -> list[Path]:
    files: list[Path] = []
    for path in sorted(TOOL.rglob("*")):
        if not path.is_file():
            continue
        if any(part in EXCLUDE_PARTS for part in path.relative_to(TOOL).parts):
            continue
        if path.name.endswith((".pyc", ".pyo", ".png")) and "tests" in path.parts:
            continue
        files.append(path)
    return files


def build_zip() -> Path:
    DIST.mkdir(exist_ok=True)
    out = DIST / f"logic-editor-{STAMP}.zip"
    with zipfile.ZipFile(out, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for path in tool_files():
            arc = Path("Tools") / "logic-editor" / path.relative_to(TOOL)
            zf.write(path, arc.as_posix())
    return out


def _guid(rel: str) -> str:
    return hashlib.md5(f"logic-editor-package:{rel}".encode("utf-8")).hexdigest()


def _folder_meta(guid: str) -> str:
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "folderAsset: yes\n"
        "DefaultImporter:\n"
        "  externalObjects: {}\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )


def _default_meta(guid: str) -> str:
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "DefaultImporter:\n"
        "  externalObjects: {}\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )


def _texture_meta(guid: str) -> str:
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "TextureImporter:\n"
        "  internalIDToNameTable: []\n"
        "  externalObjects: {}\n"
        "  serializedVersion: 13\n"
        "  mipmaps:\n"
        "    enableMipMap: 0\n"
        "  isReadable: 0\n"
        "  textureType: 8\n"
        "  textureShape: 1\n"
        "  spriteMode: 0\n"
        "  userData:\n"
        "  assetBundleName:\n"
        "  assetBundleVariant:\n"
    )


def _meta_for(rel: str) -> str:
    if rel.endswith(".png"):
        return _texture_meta(_guid(rel))
    return _default_meta(_guid(rel))


def _add_entry(tar: tarfile.TarFile, guid: str, pathname: str, asset: bytes | None,
               meta: str) -> None:
    def add_file(name: str, data: bytes) -> None:
        info = tarfile.TarInfo(name=f"{guid}/{name}")
        info.size = len(data)
        info.mtime = int(time.time())
        info.mode = 0o644
        tar.addfile(info, io.BytesIO(data))

    if asset is not None:
        add_file("asset", asset)
    add_file("asset.meta", meta.encode("utf-8"))
    add_file("pathname", pathname.encode("utf-8"))


def build_unitypackage() -> Path:
    DIST.mkdir(exist_ok=True)
    out = DIST / f"logic-editor-unity-{STAMP}.unitypackage"

    entries: list[tuple[str, str, bytes | None, str]] = []

    def add_asset(path: Path, project_rel: str, meta: str | None = None) -> None:
        if meta is None:
            meta_path = path.with_name(path.name + ".meta")
            if not meta_path.exists():
                raise FileNotFoundError(f"missing meta for {project_rel}")
            meta = meta_path.read_text(encoding="utf-8")
        entries.append((_guid(project_rel), project_rel, path.read_bytes(), meta))

    for project_rel in UNITY_FILES:
        add_asset(ROOT / project_rel, project_rel)

    # The Python editor lives under Assets/LogicTool in the package so the
    # Unity menu entry can always find it (Tools/logic-editor takes priority
    # in a normal working copy).
    tool_destination = "Assets/LogicTool"
    folders: set[str] = {tool_destination}
    for path in tool_files():
        rel = path.relative_to(TOOL)
        project_rel = f"{tool_destination}/{rel.as_posix()}"
        parts = project_rel.split("/")
        for i in range(1, len(parts)):
            folders.add("/".join(parts[:i]))
        entries.append(
            (
                _guid(project_rel),
                project_rel,
                path.read_bytes(),
                (path.with_name(path.name + ".meta").read_text(encoding="utf-8")
                 if path.with_name(path.name + ".meta").exists() else _meta_for(project_rel)),
            )
        )
    for folder in sorted(folders):
        if folder == "Assets":
            continue
        entries.append((_guid(folder), folder, None, _folder_meta(_guid(folder))))

    with tarfile.open(out, "w:gz") as tar:
        for guid, pathname, asset, meta in entries:
            _add_entry(tar, guid, pathname, asset, meta)
    return out


def main() -> int:
    zip_path = build_zip()
    unity_path = build_unitypackage()
    print(f"zip: {zip_path}")
    print(f"unitypackage: {unity_path}")
    print(f"tool files: {len(tool_files())}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
