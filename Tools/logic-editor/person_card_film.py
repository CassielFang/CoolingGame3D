"""人物牌胶片排版：把人物头像放进竖版镂空胶片，并保存位置/比例。

工具只处理配置里列出的两张人物牌（P01 / P02）：
- 头像来源：``Assets/Art/Portraits/...``
- 胶片模板：``Assets/Art/Cards/胶片卡背_450x600_镂空透明.png``
- 输出：覆盖 ``Assets/Art/Cards/PersonCard_P01.png`` / ``PersonCard_P02.png``

坐标以 450×600 的最终卡面 PNG 为准：
``offset_x`` 向右为正，``offset_y`` 向上为正，单位 px；``scale`` 相对「头像
自动适配胶片窗口」的默认大小。头像始终按透明边缘裁紧后再适配，这样不会把
透明留白算进比例。
"""

from __future__ import annotations

import json
import math
import os
from dataclasses import asdict, dataclass
from pathlib import Path

from PIL import Image

TOOL_CONFIG_REL = Path("Tools") / "logic-editor" / "person_card_layouts.json"
FILM_TEMPLATE_REL = "Assets/Art/Cards/胶片卡背_450x600_镂空透明.png"

CARD_SIZE = (450, 600)
WINDOW_RECT = (32, 81, 424, 523)  # left, top, right, bottom（右/下不含）
WINDOW_BG = (66, 66, 70, 255)

# 这两项是工具的初始默认值，也是「恢复默认」使用的值。
_DEFAULT_CARDS = (
    {
        "card_id": "P01",
        "display_name": "画家塞德里克",
        "portrait": "Assets/Art/Portraits/P01_画家_塞德里克_半身立绘_450x480.png",
        "output": "Assets/Art/Cards/PersonCard_P01.png",
        "scale": 1.20,
        "offset_x": 0.0,
        "offset_y": -88.0,
    },
    {
        "card_id": "P02",
        "display_name": "哈罗德神父",
        "portrait": "Assets/Art/Portraits/P02_哈罗德神父_半身立绘_450x480.png",
        "output": "Assets/Art/Cards/PersonCard_P02.png",
        "scale": 1.15,
        "offset_x": 0.0,
        "offset_y": -66.0,
    },
)


class FilmConfigError(RuntimeError):
    """胶片排版配置或素材不合法。"""


@dataclass
class FilmPortraitEntry:
    card_id: str
    display_name: str
    portrait: str
    output: str
    scale: float = 1.0
    offset_x: float = 0.0
    offset_y: float = 0.0


@dataclass(frozen=True)
class FilmMetrics:
    left: float
    top: float
    right: float
    bottom: float
    base_width: float
    base_height: float
    display_width: float
    display_height: float


def default_entries() -> list[FilmPortraitEntry]:
    return [
        FilmPortraitEntry(
            card_id=str(item["card_id"]),
            display_name=str(item["display_name"]),
            portrait=str(item["portrait"]),
            output=str(item["output"]),
            scale=float(item["scale"]),
            offset_x=float(item["offset_x"]),
            offset_y=float(item["offset_y"]),
        )
        for item in _DEFAULT_CARDS
    ]


def config_path(project_root: Path) -> Path:
    return Path(project_root) / TOOL_CONFIG_REL


def film_template_path(project_root: Path) -> Path:
    return Path(project_root) / FILM_TEMPLATE_REL


def asset_path(project_root: Path, relative: str) -> Path:
    path = Path(project_root) / relative
    return path.resolve()


def load_layouts(project_root: Path) -> list[FilmPortraitEntry]:
    path = config_path(project_root)
    if not path.is_file():
        return default_entries()

    try:
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as error:
        raise FilmConfigError(f"读取排版配置失败：{path}\n{error}") from error

    raw_cards = data.get("cards") if isinstance(data, dict) else data
    if not isinstance(raw_cards, list):
        raise FilmConfigError(f"排版配置格式不对：{path}")

    defaults = {entry.card_id: entry for entry in default_entries()}
    entries: list[FilmPortraitEntry] = []
    for raw in raw_cards:
        if not isinstance(raw, dict):
            continue
        card_id = str(raw.get("card_id", "")).strip()
        if not card_id:
            continue
        fallback = defaults.get(card_id)
        try:
            scale = float(raw.get("scale", fallback.scale if fallback else 1.0))
            offset_x = float(raw.get("offset_x", fallback.offset_x if fallback else 0.0))
            offset_y = float(raw.get("offset_y", fallback.offset_y if fallback else 0.0))
        except (TypeError, ValueError) as error:
            raise FilmConfigError(f"排版配置里的数值不合法：{card_id}") from error
        if not all(math.isfinite(value) for value in (scale, offset_x, offset_y)) or scale <= 0:
            raise FilmConfigError(f"排版配置里的数值不合法：{card_id}")
        entries.append(
            FilmPortraitEntry(
                card_id=card_id,
                display_name=str(
                    raw.get("display_name", fallback.display_name if fallback else card_id)
                ),
                portrait=str(raw.get("portrait", fallback.portrait if fallback else "")),
                output=str(raw.get("output", fallback.output if fallback else "")),
                scale=scale,
                offset_x=offset_x,
                offset_y=offset_y,
            )
        )
    if not entries:
        return default_entries()
    return entries


def save_layouts(project_root: Path, entries: list[FilmPortraitEntry]) -> Path:
    path = config_path(project_root)
    payload = {
        "version": 1,
        "cards": [
            {
                **asdict(entry),
                "scale": round(entry.scale, 4),
                "offset_x": round(entry.offset_x, 2),
                "offset_y": round(entry.offset_y, 2),
            }
            for entry in entries
        ],
    }
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(
        json.dumps(payload, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    return path


def _content_bbox(image: Image.Image) -> tuple[int, int, int, int]:
    bbox = image.convert("RGBA").getchannel("A").getbbox()
    if bbox is None or bbox[2] <= bbox[0] or bbox[3] <= bbox[1]:
        return (0, 0, image.width, image.height)
    return bbox


def load_portrait(path: Path) -> Image.Image:
    try:
        with Image.open(path) as source:
            return source.convert("RGBA")
    except (OSError, ValueError) as error:
        raise FilmConfigError(f"读取头像失败：{path}\n{error}") from error


def crop_portrait(image: Image.Image) -> Image.Image:
    return image.crop(_content_bbox(image))


def layout_metrics(
    portrait: Image.Image, scale: float, offset_x: float, offset_y: float
) -> FilmMetrics:
    """计算头像在 450×600 卡面中的绘制矩形（单位 px）。"""
    cropped = crop_portrait(portrait)
    window_width = WINDOW_RECT[2] - WINDOW_RECT[0]
    window_height = WINDOW_RECT[3] - WINDOW_RECT[1]
    fit = min(window_width / cropped.width, window_height / cropped.height)
    base_width = cropped.width * fit
    base_height = cropped.height * fit
    display_width = base_width * scale
    display_height = base_height * scale
    left = WINDOW_RECT[0] + (window_width - display_width) / 2.0 + offset_x
    bottom = WINDOW_RECT[3] - offset_y
    top = bottom - display_height
    return FilmMetrics(
        left=left,
        top=top,
        right=left + display_width,
        bottom=bottom,
        base_width=base_width,
        base_height=base_height,
        display_width=display_width,
        display_height=display_height,
    )


def _composite_clipped(target: Image.Image, image: Image.Image, x: float, y: float) -> None:
    ix = round(x)
    iy = round(y)
    src_left = max(0, -ix)
    src_top = max(0, -iy)
    dst_left = max(0, ix)
    dst_top = max(0, iy)
    width = min(image.width - src_left, target.width - dst_left)
    height = min(image.height - src_top, target.height - dst_top)
    if width <= 0 or height <= 0:
        return
    patch = image.crop((src_left, src_top, src_left + width, src_top + height))
    target.alpha_composite(patch, (dst_left, dst_top))


def render_person_card(
    portrait: Image.Image,
    frame: Image.Image,
    scale: float,
    offset_x: float,
    offset_y: float,
) -> Image.Image:
    """生成 450×600 的人物牌正面：灰窗口 + 裁进窗口的头像 + 胶片框。"""
    if scale <= 0 or not all(math.isfinite(v) for v in (scale, offset_x, offset_y)):
        raise FilmConfigError("头像的比例或偏移不合法。")

    cropped = crop_portrait(portrait)
    metrics = layout_metrics(portrait, scale, offset_x, offset_y)
    size = (
        max(1, round(metrics.display_width)),
        max(1, round(metrics.display_height)),
    )
    resized = cropped.resize(size, Image.Resampling.LANCZOS)

    window_width = WINDOW_RECT[2] - WINDOW_RECT[0]
    window_height = WINDOW_RECT[3] - WINDOW_RECT[1]
    window = Image.new("RGBA", (window_width, window_height), WINDOW_BG)
    _composite_clipped(
        window,
        resized,
        metrics.left - WINDOW_RECT[0],
        metrics.top - WINDOW_RECT[1],
    )

    canvas = Image.new("RGBA", CARD_SIZE, (0, 0, 0, 0))
    canvas.alpha_composite(window, (WINDOW_RECT[0], WINDOW_RECT[1]))

    frame_image = frame.convert("RGBA")
    if frame_image.size != CARD_SIZE:
        frame_image = frame_image.resize(CARD_SIZE, Image.Resampling.LANCZOS)
    canvas.alpha_composite(frame_image, (0, 0))
    return canvas


def load_frame(project_root: Path) -> Image.Image:
    path = film_template_path(project_root)
    try:
        with Image.open(path) as source:
            return source.convert("RGBA")
    except (OSError, ValueError) as error:
        raise FilmConfigError(f"读取胶片模板失败：{path}\n{error}") from error


def render_entry(project_root: Path, entry: FilmPortraitEntry) -> Image.Image:
    portrait_path = asset_path(project_root, entry.portrait)
    if not portrait_path.is_file():
        raise FilmConfigError(f"找不到头像：{portrait_path}")
    portrait = load_portrait(portrait_path)
    frame = load_frame(project_root)
    return render_person_card(portrait, frame, entry.scale, entry.offset_x, entry.offset_y)


def apply_entry(project_root: Path, entry: FilmPortraitEntry) -> Path:
    """写出单张人物牌 PNG；不改 .meta，保持原 GUID 和导入设置。"""
    if not entry.output:
        raise FilmConfigError(f"{entry.card_id} 没有配置输出路径。")
    output = asset_path(project_root, entry.output)
    image = render_entry(project_root, entry)
    output.parent.mkdir(parents=True, exist_ok=True)
    temporary = output.with_name(output.name + ".tmp")
    image.save(temporary, format="PNG")
    os.replace(temporary, output)
    return output


def apply_entries(project_root: Path, entries: list[FilmPortraitEntry]) -> list[Path]:
    outputs = [apply_entry(project_root, entry) for entry in entries]
    save_layouts(project_root, entries)
    return outputs
