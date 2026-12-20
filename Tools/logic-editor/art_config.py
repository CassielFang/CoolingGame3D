"""卡牌贴图配置：读写 Unity 的 ArtCatalog / CardVisualProfile。

这套配置是整个项目共用的，不按案件分开保存：

- 卡牌正面：``ArtCatalog.asset`` 的 ``Cards`` 列表，按 CardId 映射贴图。
- 卡牌背面：物品 / 地点 / 人物可各设一张，写入 ``ArtCatalog`` 的
  ``ItemCardBack`` / ``LocationCardBack`` / ``PersonCardBack``；未单独设置时沿用
  通用卡背。通用卡背写入 ``ArtCatalog.DefaultCardBack`` 和
  ``CardVisualProfile.BackTexture``，两者保持同步。

工具只直接改这两个 Unity 资源文件，不依赖 Unity 打开，也不改案件 JSON。
"""

from __future__ import annotations

import os
import re
from dataclasses import dataclass
from pathlib import Path
from typing import Sequence

ART_CATALOG_PATH = Path("Assets/Art/ArtCatalog.asset")
CARD_PROFILE_PATH = Path("Assets/Art/CardVisualProfile.asset")
ART_ROOT = "Assets/Art/"
GENERATED_CARDS_ROOT = "Assets/Generated/Cards/"
IMAGE_SUFFIXES = frozenset(
    {".png", ".jpg", ".jpeg", ".tga", ".bmp", ".tif", ".tiff", ".gif", ".psd"}
)
TEXTURE_REF = "{fileID: 2800000, guid: %s, type: 3}"
EMPTY_REF = "{fileID: 0}"
_GUID_RE = re.compile(r"^guid:\s*([0-9a-fA-F]{32})\s*$", re.MULTILINE)
_REF_GUID_RE = re.compile(r"guid:\s*([0-9a-fA-F]{32})")
_READABLE_RE = re.compile(r"^\s*isReadable:\s*([01])\s*$", re.MULTILINE)
CATEGORY_ORDER = ("Item", "Location", "Person")
CATEGORY_LABELS = {"Item": "物品", "Location": "地点", "Person": "人物"}
CATEGORY_FIELDS = {
    "Item": "ItemCardBack",
    "Location": "LocationCardBack",
    "Person": "PersonCardBack",
}
_LABEL_TO_CATEGORY = {label: key for key, label in CATEGORY_LABELS.items()}


def normalize_category(category: str) -> str:
    """接受 Item/Location/Person 或 物品/地点/人物，返回内部用的英文键。"""
    key = _LABEL_TO_CATEGORY.get(category, category)
    if key not in CATEGORY_FIELDS:
        raise ArtConfigError(f"未知的卡牌类型：{category}")
    return key


class ArtConfigError(RuntimeError):
    """美术资源文件格式不对，或无法定位项目根目录。"""


@dataclass(frozen=True)
class TextureAsset:
    """项目里一张有 .meta 的贴图。``rel_path`` 使用 / 分隔。"""

    project_root: Path
    rel_path: str
    guid: str
    readable: bool = False

    @property
    def abs_path(self) -> Path:
        return self.project_root / self.rel_path

    @property
    def name(self) -> str:
        return Path(self.rel_path).stem

    @property
    def folder(self) -> str:
        return str(Path(self.rel_path).parent).replace("\\", "/")

    @property
    def is_test(self) -> bool:
        return "/Test/" in ("/" + self.rel_path)


@dataclass
class CardArtEntry:
    card_id: str
    face_guid: str | None
    raw_lines: list[str]


def _guid_from_meta(meta_path: Path) -> str | None:
    try:
        text = meta_path.read_text(encoding="utf-8-sig")
    except OSError:
        return None
    match = _GUID_RE.search(text)
    return match.group(1).lower() if match else None


def _is_readable_meta(meta_path: Path) -> bool:
    try:
        text = meta_path.read_text(encoding="utf-8-sig")
    except OSError:
        return False
    match = _READABLE_RE.search(text)
    return bool(match and match.group(1) == "1")


def _asset_from_meta(project_root: Path, meta_path: Path) -> TextureAsset | None:
    """``foo.png.meta`` → TextureAsset；不是图片的 meta 返回 None。"""
    image_path = meta_path.with_suffix("")
    if image_path.suffix.lower() not in IMAGE_SUFFIXES or not image_path.is_file():
        return None
    guid = _guid_from_meta(meta_path)
    if not guid:
        return None
    try:
        rel_path = image_path.relative_to(project_root).as_posix()
    except ValueError:
        return None
    return TextureAsset(project_root, rel_path, guid, _is_readable_meta(meta_path))


def scan_texture_library(project_root: Path) -> dict[str, TextureAsset]:
    """扫描 Assets 下所有带 .meta 的图片，按 guid 建索引。"""
    assets_root = project_root / "Assets"
    library: dict[str, TextureAsset] = {}
    if not assets_root.is_dir():
        return library
    for meta_path in sorted(assets_root.rglob("*.meta")):
        asset = _asset_from_meta(project_root, meta_path)
        if asset is not None:
            library[asset.guid] = asset
    return library


def find_project_root(case_dir: Path) -> Path:
    """从案件目录向上找包含 ArtCatalog 的 Unity 项目根目录。"""
    start = Path(case_dir).resolve()
    if start.is_file():
        start = start.parent
    for candidate in (start, *start.parents):
        if (candidate / ART_CATALOG_PATH).is_file():
            return candidate
    raise ArtConfigError(
        f"从 {case_dir} 向上找不到 {ART_CATALOG_PATH.as_posix()}，"
        "请确认案件目录在 Unity 项目里。"
    )


def _parse_ref(value: str) -> str | None:
    if "fileID: 0" in value:
        return None
    match = _REF_GUID_RE.search(value)
    return match.group(1).lower() if match else None


def _format_ref(guid: str | None) -> str:
    return TEXTURE_REF % guid if guid else EMPTY_REF


def _field_ref(block: Sequence[str], field: str) -> str | None:
    prefix = field + ":"
    for line in block:
        stripped = line.strip()
        if stripped.startswith(prefix):
            return _parse_ref(stripped[len(prefix) :].strip())
    return None


def _set_ref_field(block: list[str], field: str, guid: str | None) -> None:
    target = f"    {field}: {_format_ref(guid)}"
    for index, line in enumerate(block):
        if line.strip().startswith(field + ":"):
            block[index] = target
            return
    # 缺这一行时补上：Face 放 CardId 后面，其他字段放列表项末尾前
    insert_at = 1
    if field == "Back":
        insert_at = len(block)
    block.insert(insert_at, target)


def _find_cards_section(lines: Sequence[str]) -> tuple[int, int]:
    """返回 Cards 列表内容在 lines 里的 [start, end) 区间。"""
    for index, line in enumerate(lines):
        stripped = line.strip()
        if stripped == "Cards: []":
            return index + 1, index + 1
        if stripped == "Cards:":
            start = index + 1
            end = start
            while end < len(lines):
                nxt = lines[end]
                if nxt.startswith("  - ") or nxt.startswith("    "):
                    end += 1
                else:
                    break
            return start, end
    raise ArtConfigError("ArtCatalog.asset 里找不到 Cards 列表")


def _parse_cards(
    lines: Sequence[str], start: int, end: int
) -> tuple[list[str], dict[str, CardArtEntry]]:
    order: list[str] = []
    entries: dict[str, CardArtEntry] = {}
    index = start
    while index < end:
        line = lines[index]
        if not line.startswith("  - "):
            index += 1
            continue
        block = [line]
        index += 1
        while index < end and lines[index].startswith("    "):
            block.append(lines[index])
            index += 1
        first = line[len("  - ") :]
        if first.startswith("CardId:"):
            card_id = first.split(":", 1)[1].strip()
            entries[card_id] = CardArtEntry(card_id, _field_ref(block, "Face"), block)
            if card_id not in order:
                order.append(card_id)
    return order, entries


def _join_like(original: str, lines: Sequence[str]) -> str:
    result = "\n".join(lines)
    if original.endswith("\n"):
        result += "\n"
    return result


def _replace_top_field(text: str, field: str, guid: str | None, source: str) -> str:
    lines = text.splitlines()
    prefix = field + ":"
    for index, line in enumerate(lines):
        if line.startswith("  ") and not line.startswith("   ") and line.strip().startswith(prefix):
            lines[index] = f"  {field}: {_format_ref(guid)}"
            return _join_like(text, lines)
    raise ArtConfigError(f"{source} 里找不到字段 {field}")


def _replace_or_insert_top_field(
    text: str, field: str, guid: str | None, source: str, after: str
) -> str:
    """替换顶层字段；旧资源里还没有该字段时，插到 ``after`` 后面。"""
    lines = text.splitlines()
    prefix = field + ":"
    for index, line in enumerate(lines):
        if line.startswith("  ") and not line.startswith("   ") and line.strip().startswith(prefix):
            lines[index] = f"  {field}: {_format_ref(guid)}"
            return _join_like(text, lines)

    insert_at = None
    for index, line in enumerate(lines):
        if line.startswith("  ") and not line.startswith("   ") and line.strip().startswith(after + ":"):
            insert_at = index + 1
            break
    if insert_at is None:
        raise ArtConfigError(f"{source} 里找不到字段 {after}，无法补上 {field}")
    lines.insert(insert_at, f"  {field}: {_format_ref(guid)}")
    return _join_like(text, lines)


def _atomic_write(path: Path, text: str) -> None:
    temp = path.with_name(path.name + ".tmp")
    temp.write_text(text, encoding="utf-8", newline="\n")
    os.replace(temp, path)


class ArtConfig:
    """内存里的一份贴图配置；``save()`` 前不会改动磁盘文件。"""

    def __init__(
        self,
        project_root: Path,
        catalog_path: Path,
        profile_path: Path,
        catalog_text: str,
        profile_text: str,
        order: list[str],
        entries: dict[str, CardArtEntry],
        case_card_ids: Sequence[str],
        default_back_guid: str | None,
        profile_back_guid: str | None,
        frame_texture_guid: str | None,
        library: dict[str, TextureAsset],
        category_back_guids: dict[str, str | None] | None = None,
    ) -> None:
        self.project_root = project_root
        self.catalog_path = catalog_path
        self.profile_path = profile_path
        self.catalog_text = catalog_text
        self.profile_text = profile_text
        self.order = order
        self.entries = entries
        self.case_card_ids = list(dict.fromkeys(case_card_ids))
        self._case_card_id_set = set(self.case_card_ids)
        self.default_back_guid = default_back_guid
        self.profile_back_guid = profile_back_guid
        self.frame_texture_guid = frame_texture_guid
        #: 运行时实际生效的卡背（与 CardFactory.ResolveBackTexture 的顺序一致）
        self.common_back_guid = (
            profile_back_guid or frame_texture_guid or default_back_guid
        )
        self.library = library
        self._back_changed = False
        self.category_back_guids = {
            key: (category_back_guids or {}).get(key) for key in CATEGORY_ORDER
        }
        self._category_backs_changed: set[str] = set()

    # -- 查询 -------------------------------------------------------------

    def face_guid(self, card_id: str) -> str | None:
        entry = self.entries.get(card_id)
        return entry.face_guid if entry is not None else None

    def texture_for_guid(self, guid: str | None) -> TextureAsset | None:
        if not guid:
            return None
        return self.library.get(guid.lower())

    def category_back_guid(self, category: str) -> str | None:
        """该类型单独设置的卡背；没设置返回 None。"""
        return self.category_back_guids.get(normalize_category(category))

    def effective_back_guid(self, category: str) -> str | None:
        """该类型在游戏中实际用到的卡背：单独设置优先，否则用通用卡背。"""
        return self.category_back_guid(category) or self.common_back_guid

    def texture_assets(self) -> list[TextureAsset]:
        """给选择器用：Assets/Art 和生成卡牌目录下的图片。"""
        result = [
            asset
            for asset in self.library.values()
            if asset.rel_path.startswith(ART_ROOT)
            or asset.rel_path.startswith(GENERATED_CARDS_ROOT)
        ]
        result.sort(key=lambda asset: (asset.rel_path.lower(), asset.name.lower()))
        return result

    def missing_refs(self) -> list[str]:
        messages: list[str] = []
        for card_id in self.case_card_ids:
            guid = self.face_guid(card_id)
            if guid and guid not in self.library:
                messages.append(f"卡牌 {card_id} 的正面贴图引用丢失")
        if self.common_back_guid and self.common_back_guid not in self.library:
            messages.append("通用卡背贴图引用丢失")
        for key in CATEGORY_ORDER:
            guid = self.category_back_guids.get(key)
            if guid and guid not in self.library:
                messages.append(f"{CATEGORY_LABELS[key]}卡背贴图引用丢失")
        return messages

    def unreadable_refs(self) -> list[str]:
        """当前案件实际用到的、未开启 Read/Write 的贴图路径（去重）。"""
        guids: list[str] = []
        for card_id in self.case_card_ids:
            guid = self.face_guid(card_id)
            if guid:
                guids.append(guid)
        if self.common_back_guid:
            guids.append(self.common_back_guid)
        for key in CATEGORY_ORDER:
            guid = self.category_back_guids.get(key)
            if guid:
                guids.append(guid)
        seen: set[str] = set()
        messages: list[str] = []
        for guid in guids:
            asset = self.texture_for_guid(guid)
            if asset is None or asset.readable or asset.rel_path in seen:
                continue
            seen.add(asset.rel_path)
            messages.append(asset.rel_path)
        return messages

    # -- 修改 -------------------------------------------------------------

    def _ensure_entry(self, card_id: str) -> CardArtEntry:
        entry = self.entries.get(card_id)
        if entry is None:
            entry = CardArtEntry(
                card_id=card_id,
                face_guid=None,
                raw_lines=[
                    f"  - CardId: {card_id}",
                    f"    Face: {EMPTY_REF}",
                    f"    Back: {EMPTY_REF}",
                ],
            )
            self.entries[card_id] = entry
            self.order.append(card_id)
        return entry

    def set_face(self, card_id: str, guid: str | None) -> None:
        new_guid = guid.lower() if guid else None
        entry = self.entries.get(card_id)
        if entry is None:
            if new_guid is None:
                return
            entry = self._ensure_entry(card_id)
        entry.face_guid = new_guid

    def set_common_back(self, guid: str) -> None:
        self.common_back_guid = guid.lower()
        self._back_changed = True

    def set_category_back(self, category: str, guid: str | None) -> None:
        key = normalize_category(category)
        new_guid = guid.lower() if guid else None
        if self.category_back_guids.get(key) == new_guid:
            return
        self.category_back_guids[key] = new_guid
        self._category_backs_changed.add(key)

    # -- 保存 -------------------------------------------------------------

    def _render_catalog(self) -> str:
        lines = self.catalog_text.splitlines()
        start, end = _find_cards_section(lines)
        # 其他案件的旧条目原样保留，不做删除；当前案件里新配了贴图的卡由
        # _ensure_entry 在 set_face 时补进来，保存空改动不会改文件。
        blocks: list[str] = []
        for card_id in self.order:
            entry = self.entries[card_id]
            block = list(entry.raw_lines)
            if card_id in self._case_card_id_set:
                _set_ref_field(block, "Face", entry.face_guid)
                entry.raw_lines = block
            blocks.extend(block)
        prefix_lines = list(lines[:start])
        if blocks and prefix_lines and prefix_lines[-1].strip() == "Cards: []":
            prefix_lines[-1] = prefix_lines[-1].replace("Cards: []", "Cards:")
        new_lines = [*prefix_lines, *blocks, *lines[end:]]
        result = _join_like(self.catalog_text, new_lines)
        if self._back_changed:
            result = _replace_top_field(
                result, "DefaultCardBack", self.common_back_guid, "ArtCatalog.asset"
            )
        for key in CATEGORY_ORDER:
            if key not in self._category_backs_changed:
                continue
            result = _replace_or_insert_top_field(
                result,
                CATEGORY_FIELDS[key],
                self.category_back_guids.get(key),
                "ArtCatalog.asset",
                "DefaultCardBack",
            )
        return result

    def _render_profile(self) -> str:
        return _replace_top_field(
            self.profile_text, "BackTexture", self.common_back_guid, "CardVisualProfile.asset"
        )

    def save(self) -> list[Path]:
        """把修改写回两个 Unity 资源文件，返回实际写入的文件。"""
        if self._back_changed and not self.common_back_guid:
            raise ArtConfigError("通用卡背不能为空，请选择一张卡背贴图。")
        missing = self.missing_refs()
        if missing:
            raise ArtConfigError("存在丢失的贴图引用：" + "；".join(missing))

        catalog_new = self._render_catalog()
        profile_new = self._render_profile() if self._back_changed else self.profile_text
        written: list[Path] = []
        if catalog_new != self.catalog_text:
            _atomic_write(self.catalog_path, catalog_new)
            self.catalog_text = catalog_new
            written.append(self.catalog_path)
        if profile_new != self.profile_text:
            _atomic_write(self.profile_path, profile_new)
            self.profile_text = profile_new
            written.append(self.profile_path)
        if self._back_changed:
            self.default_back_guid = self.common_back_guid
            self.profile_back_guid = self.common_back_guid
            self._back_changed = False
        self._category_backs_changed.clear()
        return written


def _dialogue_box_section(lines: list[str]) -> tuple[int, int] | None:
    """返回 ArtCatalog 里 DialogueBoxes 列表的 [start, end) 行号；没有则 None。"""
    for index, line in enumerate(lines):
        if line.strip() == "DialogueBoxes:" or line.strip() == "DialogueBoxes: []":
            end = index + 1
            while end < len(lines):
                candidate = lines[end]
                if (
                    candidate.startswith("  ")
                    and not candidate.startswith("   ")
                    and not candidate.startswith("  - ")
                ):
                    break
                end += 1
            return index, end
    return None


def _parse_dialogue_box_entries(lines: list[str], start: int, end: int) -> dict[str, str]:
    result: dict[str, str] = {}
    key: str | None = None
    for line in lines[start + 1 : end]:
        stripped = line.strip()
        if stripped.startswith("- Key:"):
            key = stripped[len("- Key:") :].strip().strip('"')
        elif stripped.startswith("Texture:") and key:
            match = _REF_GUID_RE.search(stripped)
            if match:
                result[key] = match.group(1).lower()
                key = None
    return result


def ensure_dialogue_box_texture(project_root: Path, guid: str) -> str:
    """把一个贴图登记到 ArtCatalog.DialogueBoxes，返回它的 ArtKey。

    同一张贴图重复选择时复用已有 key；不会动 Cards / Portraits / Backgrounds。
    """
    project_root = Path(project_root)
    guid = guid.lower()
    catalog_path = project_root / ART_CATALOG_PATH
    if not catalog_path.is_file():
        raise ArtConfigError(f"找不到 {catalog_path}")
    text = catalog_path.read_text(encoding="utf-8-sig")
    lines = text.splitlines()
    newline = "\r\n" if "\r\n" in text else "\n"
    section = _dialogue_box_section(lines)
    if section is not None:
        start, end = section
        existing = _parse_dialogue_box_entries(lines, start, end)
        for key, existing_guid in existing.items():
            if existing_guid == guid:
                return key
        header = "  DialogueBoxes:"
        if lines[start].strip() == "DialogueBoxes: []":
            lines[start] = header
            insert_at = start + 1
        else:
            insert_at = end
        new_key = f"box/{guid}"
        suffix = 2
        while new_key in existing:
            new_key = f"box/{guid}_{suffix}"
            suffix += 1
        block = [
            f"  - Key: {new_key}",
            f"    Texture: {TEXTURE_REF % guid}",
        ]
        lines[insert_at:insert_at] = block
    else:
        new_key = f"box/{guid}"
        block = [
            "  DialogueBoxes:",
            f"  - Key: {new_key}",
            f"    Texture: {TEXTURE_REF % guid}",
        ]
        insert_at = len(lines)
        for index, line in enumerate(lines):
            if line.startswith("  ActionPanelSprite:"):
                insert_at = index
                break
        lines[insert_at:insert_at] = block
    new_text = newline.join(lines)
    if text.endswith(("\n", "\r\n")):
        new_text += newline
    _atomic_write(catalog_path, new_text)
    return new_key


def load_art_config(case_dir: Path, case_card_ids: Sequence[str]) -> ArtConfig:
    """读取项目里全局的 ArtCatalog / CardVisualProfile。"""
    project_root = find_project_root(case_dir)
    catalog_path = project_root / ART_CATALOG_PATH
    profile_path = project_root / CARD_PROFILE_PATH
    if not catalog_path.is_file():
        raise ArtConfigError(f"找不到 {catalog_path}")
    if not profile_path.is_file():
        raise ArtConfigError(f"找不到 {profile_path}")

    catalog_text = catalog_path.read_text(encoding="utf-8-sig")
    profile_text = profile_path.read_text(encoding="utf-8-sig")
    catalog_lines = catalog_text.splitlines()
    start, end = _find_cards_section(catalog_lines)
    order, entries = _parse_cards(catalog_lines, start, end)

    default_back_guid: str | None = None
    for index, line in enumerate(catalog_lines):
        if line.startswith("  DefaultCardBack:"):
            default_back_guid = _parse_ref(line.split(":", 1)[1].strip())
            break

    category_back_guids: dict[str, str | None] = {key: None for key in CATEGORY_ORDER}
    for line in catalog_lines:
        if not line.startswith("  ") or line.startswith("   "):
            continue
        stripped = line.strip()
        for key, field in CATEGORY_FIELDS.items():
            if stripped.startswith(field + ":"):
                category_back_guids[key] = _parse_ref(stripped.split(":", 1)[1].strip())

    profile_fields: dict[str, str | None] = {}
    for line in profile_text.splitlines():
        stripped = line.strip()
        for field in ("BackTexture", "FrameTexture"):
            if stripped.startswith(field + ":"):
                profile_fields[field] = _parse_ref(stripped.split(":", 1)[1].strip())
    library = scan_texture_library(project_root)
    return ArtConfig(
        project_root=project_root,
        catalog_path=catalog_path,
        profile_path=profile_path,
        catalog_text=catalog_text,
        profile_text=profile_text,
        order=order,
        entries=entries,
        case_card_ids=case_card_ids,
        default_back_guid=default_back_guid,
        profile_back_guid=profile_fields.get("BackTexture"),
        frame_texture_guid=profile_fields.get("FrameTexture"),
        library=library,
        category_back_guids=category_back_guids,
    )
