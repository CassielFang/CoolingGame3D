"""视觉小说编辑器：按时间轴预览并调整每帧图片的位置、翻转和大小。

工具直接读写案件 ``dialogues.json``。预览按 Unity 的 1920x1080 画布、
立绘/插图默认锚点和大小还原；每帧里每张图可以单独设置偏移、缩放和
水平翻转，保存时写进对白行的 LeftLayout / RightLayout / ImageLayout。
"""

from __future__ import annotations

import json
import re
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Callable, Sequence

from PyQt6.QtCore import QEvent, QPointF, QRectF, QSize, Qt, QTimer, pyqtSignal
from PyQt6.QtGui import (
    QBrush,
    QColor,
    QFont,
    QKeySequence,
    QLinearGradient,
    QPainter,
    QPen,
    QPixmap,
    QPolygonF,
    QShortcut,
)
from PyQt6.QtWidgets import (
    QAbstractSpinBox,
    QApplication,
    QCheckBox,
    QComboBox,
    QDialog,
    QDoubleSpinBox,
    QFrame,
    QGridLayout,
    QGroupBox,
    QHBoxLayout,
    QLabel,
    QListWidget,
    QListWidgetItem,
    QMainWindow,
    QMessageBox,
    QPushButton,
    QScrollArea,
    QSplitter,
    QToolTip,
    QVBoxLayout,
    QWidget,
)

from art_config import (
    ArtConfigError,
    ensure_dialogue_box_texture,
    find_project_root,
    load_art_config,
)
from schema import (
    CaseBundle,
    DialogueBoxAlignment,
    DialogueBoxStyle,
    DialogueImageLayout,
    DialogueKind,
    DialogueLine,
    DialogueScript,
    VisualNovelImageProfile,
    load_bundle,
    save_visual_novel,
)
from ui.card_art_dialog import TexturePickerDialog
from ui.image_edit_dialog import ImageEditDialog

CANVAS_WIDTH = 1920.0
CANVAS_HEIGHT = 1080.0
PORTRAIT_HEIGHT = 940.0
PORTRAIT_PREFAB_SCALE = 1.34
ILLUSTRATION_HEIGHT = 620.0
FRAME_CARD_WIDTH = 72
FRAME_CARD_HEIGHT = 40
FRAME_CARD_GAP = 4
TIMELINE_RULER_HEIGHT = 18
TIMELINE_MARGIN_X = 10
TIMELINE_HEIGHT = TIMELINE_RULER_HEIGHT + FRAME_CARD_HEIGHT + 8
UNDO_LIMIT = 80
UNDO_COALESCE_SECONDS = 0.8
PLAYBACK_BASE_MS = 1600
DESK_BACKGROUND_REL_PATH = Path("Assets/Art/Desk/Unlit/Desk_Wood_Gray_Unlit.png")

KIND_NAMES: dict[str, str] = {
    DialogueKind.Line.value: "台词",
    DialogueKind.BlackScreen.value: "黑屏字幕",
    DialogueKind.Image.value: "插图",
    DialogueKind.SceneChange.value: "切场景",
}

KIND_SHORT_NAMES: dict[str, str] = {
    DialogueKind.Line.value: "台词",
    DialogueKind.BlackScreen.value: "黑屏",
    DialogueKind.Image.value: "插图",
    DialogueKind.SceneChange.value: "场景",
}

SLOT_NAMES: dict[str, str] = {
    "left": "左侧立绘",
    "right": "右侧立绘",
    "image": "插图",
}

SLOT_LABELS: dict[str, str] = {
    "left": "LeftLayout",
    "right": "RightLayout",
    "image": "ImageLayout",
}

_REF_GUID_RE = re.compile(r"guid:\s*([0-9a-fA-F]{32})")
_DEFAULT_LAYOUT = DialogueImageLayout()


# ---------------------------------------------------------------------------
# 资源解析
# ---------------------------------------------------------------------------


def _parse_keyed_section(text: str, section: str) -> dict[str, str]:
    """解析 ArtCatalog.asset 的 Portraits / Backgrounds 列表。"""
    result: dict[str, str] = {}
    lines = text.splitlines()
    in_section = False
    current_key: str | None = None
    for line in lines:
        if (
            line.startswith("  ")
            and not line.startswith("   ")
            and not line.startswith("  - ")
        ):
            stripped = line.strip()
            in_section = stripped == f"{section}:"
            current_key = None
            continue
        if not in_section:
            continue
        stripped = line.strip()
        if stripped.startswith("- Key:"):
            raw = stripped[len("- Key:") :].strip()
            if raw.startswith('"') and raw.endswith('"'):
                try:
                    current_key = str(json.loads(raw))
                except json.JSONDecodeError:
                    current_key = raw.strip('"')
            elif raw.startswith("'") and raw.endswith("'"):
                current_key = raw[1:-1]
            else:
                current_key = raw
        elif stripped.startswith("Texture:") and current_key:
            match = _REF_GUID_RE.search(stripped)
            if match:
                result[current_key] = match.group(1).lower()
                current_key = None
    return result


class ArtResolver:
    """把对白里的 ArtKey 解析成 Unity 实际使用的贴图文件。"""

    def __init__(self, case_dir: Path, card_ids: Sequence[str]) -> None:
        self.portrait_paths: dict[str, Path] = {}
        self.background_paths: dict[str, Path] = {}
        self.dialogue_box_paths: dict[str, Path] = {}
        self.dialogue_box_entries: dict[str, str] = {}
        self.config = None
        self.chapter_background: Path | None = None
        self.desk_background: Path | None = None
        self._pixmaps: dict[Path, QPixmap | None] = {}
        self.error: str | None = None
        try:
            project_root = find_project_root(case_dir)
        except (ArtConfigError, OSError, ValueError) as exc:
            self.error = str(exc)
            return
        desk = project_root / DESK_BACKGROUND_REL_PATH
        if desk.exists():
            self.desk_background = desk
        try:
            config = load_art_config(case_dir, card_ids)
        except (ArtConfigError, OSError, ValueError) as exc:
            self.error = str(exc)
            return

        self.config = config
        portraits = _parse_keyed_section(config.catalog_text, "Portraits")
        backgrounds = _parse_keyed_section(config.catalog_text, "Backgrounds")
        dialogue_boxes = _parse_keyed_section(config.catalog_text, "DialogueBoxes")
        self.dialogue_box_entries = dict(dialogue_boxes)

        def path_for(guid: str | None) -> Path | None:
            asset = config.texture_for_guid(guid)
            return asset.abs_path if asset is not None else None

        for key, guid in portraits.items():
            path = path_for(guid)
            if path is not None:
                self.portrait_paths[key] = path
        for key, guid in backgrounds.items():
            path = path_for(guid)
            if path is not None:
                self.background_paths[key] = path
        for key, guid in dialogue_boxes.items():
            path = path_for(guid)
            if path is not None:
                self.dialogue_box_paths[key] = path

        prefab = project_root / "Assets" / "Prefabs" / "UI" / "DialogueUI.prefab"
        try:
            prefab_text = prefab.read_text(encoding="utf-8")
        except OSError:
            prefab_text = ""
        match = re.search(r"chapterBackground:\s*\{[^}]*guid:\s*([0-9a-fA-F]{32})", prefab_text)
        if match:
            self.chapter_background = path_for(match.group(1).lower())

    def portrait_key(self, art_key: str) -> str | None:
        if not art_key:
            return None
        if art_key in self.portrait_paths:
            return art_key
        if art_key == "char/p08_default":
            return self.portrait_key("char/p01_default")
        if art_key == "char/p01_default":
            return "char/sp01_default" if "char/sp01_default" in self.portrait_paths else None
        if art_key == "char/p02_default":
            return "char/sp02_default" if "char/sp02_default" in self.portrait_paths else None
        return None

    def portrait_path(self, art_key: str) -> Path | None:
        key = self.portrait_key(art_key)
        return self.portrait_paths.get(key) if key else None

    def background_path(self, art_key: str) -> Path | None:
        return self.background_paths.get(art_key)

    def pixmap(self, path: Path | None) -> QPixmap | None:
        if path is None:
            return None
        if path not in self._pixmaps:
            pixmap = QPixmap(str(path))
            self._pixmaps[path] = pixmap if not pixmap.isNull() else None
        return self._pixmaps[path]

    def chapter_background_pixmap(self) -> QPixmap | None:
        return self.pixmap(self.chapter_background)

    def desk_background_pixmap(self) -> QPixmap | None:
        return self.pixmap(self.desk_background)

    def dialogue_box_pixmap(self, art_key: str) -> QPixmap | None:
        if not art_key:
            return None
        return self.pixmap(self.dialogue_box_paths.get(art_key))


# ---------------------------------------------------------------------------
# 舞台画面
# ---------------------------------------------------------------------------


@dataclass
class StageLayer:
    slot: str
    title: str
    art_key: str
    pixmap: QPixmap | None
    rect: QRectF
    content_rect: QRectF
    flip: bool
    layout_x: float
    layout_y: float
    layout_scale: float
    source_rect: QRectF


@dataclass
class _UndoSnapshot:
    script_id: str
    lines: list[DialogueLine]
    profiles: list[VisualNovelImageProfile]
    dialogue_box: DialogueBoxStyle


class VisualStage(QWidget):
    """1920x1080 逻辑画布的预览与鼠标拖动编辑区域。"""

    selectionChanged = pyqtSignal(str)
    layoutEdited = pyqtSignal(str, float, float, float, bool)

    def __init__(self, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.setMinimumSize(620, 380)
        self.setFocusPolicy(Qt.FocusPolicy.StrongFocus)
        self.setMouseTracking(True)
        self.line: DialogueLine | None = None
        self.layers: list[StageLayer] = []
        self.selected_slot = ""
        self.background_pixmap: QPixmap | None = None
        self.dialogue_box_style = DialogueBoxStyle()
        self.dialogue_box_pixmap: QPixmap | None = None

        self._mode: str = ""
        self._active_slot = ""
        self._press_canvas = QPointF()
        self._orig_x = 0.0
        self._orig_y = 0.0
        self._start_height = 1.0
        self._start_scale = 1.0

    def set_scene(
        self,
        line: DialogueLine | None,
        layers: list[StageLayer],
        selected_slot: str,
        background_pixmap: QPixmap | None,
        dialogue_box_style: DialogueBoxStyle | None = None,
        dialogue_box_pixmap: QPixmap | None = None,
    ) -> None:
        self.line = line
        self.layers = layers
        self.selected_slot = selected_slot
        self.background_pixmap = background_pixmap
        self.dialogue_box_style = dialogue_box_style or DialogueBoxStyle()
        self.dialogue_box_pixmap = dialogue_box_pixmap
        self.update()

    def set_selected(self, slot: str) -> None:
        self.selected_slot = slot
        self.update()

    # -- 坐标映射 -----------------------------------------------------------

    def _canvas_transform(self) -> tuple[float, float, float]:
        margin = 12.0
        fit_w = max(1.0, self.width() - margin * 2)
        fit_h = max(1.0, self.height() - margin * 2)
        scale = min(fit_w / CANVAS_WIDTH, fit_h / CANVAS_HEIGHT)
        offset_x = (self.width() - CANVAS_WIDTH * scale) / 2
        offset_y = (self.height() - CANVAS_HEIGHT * scale) / 2
        return scale, offset_x, offset_y

    def _to_canvas(self, pos: QPointF) -> QPointF:
        scale, offset_x, offset_y = self._canvas_transform()
        return QPointF((pos.x() - offset_x) / scale, (pos.y() - offset_y) / scale)

    def _layer_at(self, pos: QPointF) -> StageLayer | None:
        for layer in reversed(self._paint_order()):
            if layer.rect.contains(pos):
                return layer
        return None

    def _selected_layer(self) -> StageLayer | None:
        for layer in self.layers:
            if layer.slot == self.selected_slot:
                return layer
        return None

    def _paint_order(self) -> list[StageLayer]:
        # 插图在背后，立绘在上，便于同时看见两种元素
        priority = {"image": 0, "left": 1, "right": 2}
        return sorted(self.layers, key=lambda item: priority.get(item.slot, 3))

    # -- 绘制 ---------------------------------------------------------------

    def paintEvent(self, event) -> None:  # noqa: N802
        painter = QPainter(self)
        painter.fillRect(self.rect(), QColor("#11100e"))
        scale, offset_x, offset_y = self._canvas_transform()
        painter.setRenderHint(QPainter.RenderHint.Antialiasing, True)
        painter.setRenderHint(QPainter.RenderHint.SmoothPixmapTransform, True)
        painter.translate(offset_x, offset_y)
        painter.scale(scale, scale)

        self._paint_backdrop(painter)
        if self.line is not None:
            for layer in self._paint_order():
                self._paint_layer(painter, layer)
            self._paint_text(painter)
            if not self.layers and self.line.kind in (
                DialogueKind.Line,
                DialogueKind.SceneChange,
            ):
                pass
        if not self.layers and self.line is None:
            self._draw_panel_text(
                painter,
                QRectF(200, 440, 1520, 200),
                "没有可显示的视觉小说内容",
                38,
                QColor("#c9bfa9"),
                align=Qt.AlignmentFlag.AlignCenter,
            )
        painter.end()

    def _paint_backdrop(self, painter: QPainter) -> None:
        gradient = QLinearGradient(0, 0, 0, CANVAS_HEIGHT)
        gradient.setColorAt(0.0, QColor("#26231f"))
        gradient.setColorAt(1.0, QColor("#141310"))
        painter.fillRect(QRectF(0, 0, CANVAS_WIDTH, CANVAS_HEIGHT), QBrush(gradient))

        is_black = self.line is not None and self.line.kind == DialogueKind.BlackScreen
        bg = self.background_pixmap
        if bg is not None and not bg.isNull():
            target = QRectF(0, 0, CANVAS_WIDTH, CANVAS_HEIGHT)
            painter.save()
            painter.setOpacity(1.0 if is_black else 0.88)
            self._draw_cover(painter, bg, target)
            painter.restore()
        painter.fillRect(
            QRectF(0, 0, CANVAS_WIDTH, CANVAS_HEIGHT),
            QColor(8, 7, 6, 70 if is_black else 45),
        )

    @staticmethod
    def _draw_cover(painter: QPainter, pixmap: QPixmap, target: QRectF) -> None:
        """按 cover 方式把背景铺满 16:9 画布。"""
        if pixmap.isNull() or pixmap.width() <= 0 or pixmap.height() <= 0:
            return
        image_aspect = pixmap.width() / pixmap.height()
        target_aspect = target.width() / target.height()
        if image_aspect > target_aspect:
            source_h = pixmap.height()
            source_w = source_h * target_aspect
            source = QRectF((pixmap.width() - source_w) / 2, 0, source_w, source_h)
        else:
            source_w = pixmap.width()
            source_h = source_w / target_aspect
            source = QRectF(0, (pixmap.height() - source_h) / 2, source_w, source_h)
        painter.drawPixmap(target, pixmap, source)

    def _paint_layer(self, painter: QPainter, layer: StageLayer) -> None:
        rect = layer.rect
        content = layer.content_rect
        if layer.pixmap is not None and not layer.pixmap.isNull():
            painter.save()
            if layer.flip:
                center = content.center()
                painter.translate(center)
                painter.scale(-1.0, 1.0)
                painter.translate(-center)
            source = layer.source_rect
            if source.width() <= 0 or source.height() <= 0:
                source = QRectF(layer.pixmap.rect())
            painter.drawPixmap(content, layer.pixmap, source)
            painter.restore()
        else:
            painter.save()
            painter.setPen(QPen(QColor("#8a7a5e"), 3, Qt.PenStyle.DashLine))
            painter.setBrush(QColor(45, 42, 36, 210))
            painter.drawRoundedRect(rect, 10, 10)
            self._draw_panel_text(
                painter,
                rect.adjusted(16, 16, -16, -16),
                f"缺少贴图\n{layer.art_key}",
                26,
                QColor("#d6c7ab"),
                align=Qt.AlignmentFlag.AlignCenter,
            )
            painter.restore()

        if layer.slot == self.selected_slot:
            painter.save()
            painter.setPen(QPen(QColor("#e6b85c"), 4, Qt.PenStyle.DashLine))
            painter.setBrush(QBrush(Qt.BrushStyle.NoBrush))
            painter.drawRect(rect)
            handle = QRectF(rect.right() - 16, rect.bottom() - 16, 24, 24)
            painter.setPen(QPen(QColor("#3a2c16"), 2))
            painter.setBrush(QColor("#e6b85c"))
            painter.drawRect(handle)
            # 元素名称标签
            font = QFont("Microsoft YaHei")
            font.setPixelSize(22)
            painter.setFont(font)
            label_rect = QRectF(rect.left(), max(0.0, rect.top() - 34), 260, 30)
            painter.fillRect(label_rect, QColor(20, 18, 15, 210))
            painter.setPen(QColor("#f0d9a8"))
            painter.drawText(label_rect, Qt.AlignmentFlag.AlignLeft | Qt.AlignmentFlag.AlignVCenter, layer.title)
            painter.restore()

    def _paint_text(self, painter: QPainter) -> None:
        assert self.line is not None
        line = self.line
        if line.kind == DialogueKind.BlackScreen:
            self._draw_panel_text(
                painter,
                QRectF(180, 280, 1560, 520),
                line.text,
                42,
                QColor("#f2e7d0"),
                align=Qt.AlignmentFlag.AlignCenter,
            )
            return
        if line.kind == DialogueKind.Image:
            if line.text:
                self._draw_panel_text(
                    painter,
                    QRectF(200, 900, 1520, 140),
                    line.text,
                    30,
                    QColor("#eadfc8"),
                    align=Qt.AlignmentFlag.AlignCenter,
                )
            return

        style = self.dialogue_box_style
        width = max(200.0, min(2560.0, float(style.width)))
        height = max(120.0, min(1800.0, float(style.height)))
        alignment = (
            style.alignment.value
            if isinstance(style.alignment, DialogueBoxAlignment)
            else str(style.alignment)
        )
        if alignment == "Left":
            left = 0.0
        elif alignment == "Right":
            left = CANVAS_WIDTH - width
        else:
            left = (CANVAS_WIDTH - width) / 2.0
        box = QRectF(left, CANVAS_HEIGHT - height, width, height)
        opacity = max(0.0, min(1.0, float(style.opacity)))
        painter.save()
        if self.dialogue_box_pixmap is not None and not self.dialogue_box_pixmap.isNull():
            painter.setOpacity(opacity)
            painter.drawPixmap(box, self.dialogue_box_pixmap, QRectF(self.dialogue_box_pixmap.rect()))
        else:
            gradient = QLinearGradient(0, box.bottom(), 0, box.top())
            gradient.setColorAt(0.0, QColor(20, 20, 20, int(round(202 * opacity))))
            gradient.setColorAt(0.25, QColor(20, 20, 20, 0))
            gradient.setColorAt(1.0, QColor(20, 20, 20, 0))
            painter.fillRect(box, QBrush(gradient))
        painter.restore()
        if line.speaker:
            speaker_x = box.left() + min(280.0, max(20.0, width * (280.0 / 1920.0)))
            self._draw_panel_text(
                painter,
                QRectF(speaker_x, CANVAS_HEIGHT - 185.0, 620, 44),
                line.speaker,
                30,
                QColor("#f0d9a8"),
                bold=True,
            )
        text_width = max(200.0, min(1260.0, width - 120.0))
        text_left = left + (width - text_width) / 2.0
        self._draw_panel_text(
            painter,
            QRectF(text_left, CANVAS_HEIGHT - 140.0, text_width, 160),
            line.text,
            28,
            QColor("#f2ecdf"),
        )

    @staticmethod
    def _draw_panel_text(
        painter: QPainter,
        rect: QRectF,
        text: str,
        pixel_size: int,
        color: QColor,
        *,
        align: Qt.AlignmentFlag = Qt.AlignmentFlag.AlignLeft | Qt.AlignmentFlag.AlignTop,
        bold: bool = False,
    ) -> None:
        font = QFont("Microsoft YaHei")
        font.setPixelSize(pixel_size)
        font.setBold(bold)
        painter.save()
        painter.setFont(font)
        painter.setPen(color)
        align_value = align.value if hasattr(align, "value") else int(align)
        flags = int(align_value) | int(Qt.TextFlag.TextWordWrap.value)
        painter.drawText(rect, flags, text)
        painter.restore()

    # -- 交互 ---------------------------------------------------------------

    def mousePressEvent(self, event) -> None:  # noqa: N802
        if self.line is None or event.button() != Qt.MouseButton.LeftButton:
            return super().mousePressEvent(event)
        pos = self._to_canvas(event.position())
        selected = self._selected_layer()
        if selected is not None:
            handle_center = selected.rect.bottomRight()
            if abs(pos.x() - handle_center.x()) <= 20 and abs(pos.y() - handle_center.y()) <= 20:
                self._mode = "resize"
                self._active_slot = selected.slot
                self._press_canvas = pos
                self._start_height = max(1.0, selected.rect.height())
                self._start_scale = selected.layout_scale
                return

        layer = self._layer_at(pos)
        if layer is None:
            if self.selected_slot:
                self.selected_slot = ""
                self.selectionChanged.emit("")
            return
        self._mode = "move"
        self._active_slot = layer.slot
        self._press_canvas = pos
        self._orig_x = layer.layout_x
        self._orig_y = layer.layout_y
        if self.selected_slot != layer.slot:
            self.selected_slot = layer.slot
            self.selectionChanged.emit(layer.slot)
        self.update()

    def mouseMoveEvent(self, event) -> None:  # noqa: N802
        if not self._mode:
            return super().mouseMoveEvent(event)
        layer = next((item for item in self.layers if item.slot == self._active_slot), None)
        if layer is None:
            self._mode = ""
            return
        pos = self._to_canvas(event.position())
        if self._mode == "move":
            x = self._orig_x + (pos.x() - self._press_canvas.x())
            y = self._orig_y - (pos.y() - self._press_canvas.y())
            self.layoutEdited.emit(layer.slot, x, y, layer.layout_scale, layer.flip)
        elif self._mode == "resize":
            delta_y = pos.y() - self._press_canvas.y()
            ratio = max(0.01, (self._start_height + delta_y) / self._start_height)
            scale = max(0.05, min(10.0, self._start_scale * ratio))
            self.layoutEdited.emit(
                layer.slot, layer.layout_x, layer.layout_y, scale, layer.flip
            )

    def mouseReleaseEvent(self, event) -> None:  # noqa: N802
        self._mode = ""
        super().mouseReleaseEvent(event)

    def wheelEvent(self, event) -> None:  # noqa: N802
        layer = self._selected_layer()
        if layer is None:
            return super().wheelEvent(event)
        steps = event.angleDelta().y() / 120.0
        if steps == 0:
            return
        scale = max(0.05, min(10.0, layer.layout_scale * (1.03**steps)))
        self.layoutEdited.emit(
            layer.slot, layer.layout_x, layer.layout_y, scale, layer.flip
        )
        event.accept()

    def keyPressEvent(self, event) -> None:  # noqa: N802
        layer = self._selected_layer()
        if layer is None:
            return super().keyPressEvent(event)
        step = 10.0 if event.modifiers() & Qt.KeyboardModifier.ShiftModifier else 1.0
        dx = dy = 0.0
        ctrl = bool(event.modifiers() & Qt.KeyboardModifier.ControlModifier)
        if event.key() == Qt.Key.Key_Left and ctrl:
            dx = -step
        elif event.key() == Qt.Key.Key_Right and ctrl:
            dx = step
        elif event.key() == Qt.Key.Key_Up and ctrl:
            dy = step
        elif event.key() == Qt.Key.Key_Down and ctrl:
            dy = -step
        else:
            # 普通左右键交给窗口快捷键切帧，不再移动图片。
            return super().keyPressEvent(event)
        self.layoutEdited.emit(
            layer.slot,
            layer.layout_x + dx,
            layer.layout_y + dy,
            layer.layout_scale,
            layer.flip,
        )
        event.accept()


# ---------------------------------------------------------------------------
# 时间轴
# ---------------------------------------------------------------------------


class TimelineWidget(QWidget):
    frameSelected = pyqtSignal(int)

    def __init__(self, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.script: DialogueScript | None = None
        self.selected_index = -1
        self._hover_index = -1
        self.setMouseTracking(True)
        self.setMinimumHeight(TIMELINE_HEIGHT)
        self.setFixedHeight(TIMELINE_HEIGHT)

    @staticmethod
    def _frame_x(index: int) -> float:
        return TIMELINE_MARGIN_X + index * (FRAME_CARD_WIDTH + FRAME_CARD_GAP)

    def set_script(self, script: DialogueScript | None, selected_index: int) -> None:
        self.script = script
        self.selected_index = selected_index
        self._hover_index = -1
        self.setToolTip("")
        count = len(script.lines) if script is not None else 0
        last_right = (
            self._frame_x(count - 1) + FRAME_CARD_WIDTH if count else TIMELINE_MARGIN_X
        )
        self.setMinimumWidth(max(600, int(last_right + TIMELINE_MARGIN_X)))
        self.updateGeometry()
        self.update()

    def sizeHint(self) -> QSize:  # noqa: N802
        count = len(self.script.lines) if self.script is not None else 0
        last_right = (
            self._frame_x(count - 1) + FRAME_CARD_WIDTH if count else TIMELINE_MARGIN_X
        )
        return QSize(max(600, int(last_right + TIMELINE_MARGIN_X)), TIMELINE_HEIGHT)

    def _index_at(self, x: float) -> int:
        if self.script is None:
            return -1
        index = int((x - TIMELINE_MARGIN_X) // (FRAME_CARD_WIDTH + FRAME_CARD_GAP))
        if 0 <= index < len(self.script.lines):
            return index
        return -1

    @staticmethod
    def _kind_color(kind: str) -> QColor:
        return {
            DialogueKind.Line.value: QColor("#3f6356"),
            DialogueKind.BlackScreen.value: QColor("#3d3a35"),
            DialogueKind.Image.value: QColor("#3a5673"),
            DialogueKind.SceneChange.value: QColor("#5d4536"),
        }.get(kind, QColor("#3f6356"))

    def tooltip_for(self, index: int) -> str:
        if self.script is None or not (0 <= index < len(self.script.lines)):
            return ""
        line = self.script.lines[index]
        kind_name = KIND_NAMES.get(line.kind.value, line.kind.value)
        rows = [f"第 {index + 1} 帧 · {kind_name}"]
        if line.speaker.strip():
            rows.append(f"说话人：{line.speaker.strip()}")
        text = line.text.replace("\r\n", "\n").replace("\r", "\n").strip()
        if text:
            if len(text) > 160:
                text = text[:157] + "..."
            rows.append(text)
        pictures: list[str] = []
        if line.left_art_key:
            pictures.append(f"左侧立绘：{line.left_art_key}")
        if line.right_art_key:
            pictures.append(f"右侧立绘：{line.right_art_key}")
        if line.image_art_key:
            pictures.append(f"插图：{line.image_art_key}")
        if pictures:
            rows.append("；".join(pictures))
        return "\n".join(rows)

    def _update_hover(self, index: int) -> None:
        if index == self._hover_index:
            return
        self._hover_index = index
        self.setToolTip(self.tooltip_for(index))

    def mouseMoveEvent(self, event) -> None:  # noqa: N802
        self._update_hover(self._index_at(event.position().x()))
        super().mouseMoveEvent(event)

    def leaveEvent(self, event) -> None:  # noqa: N802
        self._hover_index = -1
        self.setToolTip("")
        super().leaveEvent(event)

    def event(self, event) -> bool:
        if event.type() == QEvent.Type.ToolTip and self.script is not None:
            index = self._index_at(event.pos().x())
            if index >= 0:
                QToolTip.showText(event.globalPos(), self.tooltip_for(index), self)
            else:
                QToolTip.hideText()
            event.accept()
            return True
        return super().event(event)

    def paintEvent(self, event) -> None:  # noqa: N802
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing, True)
        painter.fillRect(self.rect(), QColor("#1d1b18"))
        if self.script is None:
            painter.end()
            return

        count = len(self.script.lines)
        end_x = (
            self._frame_x(count - 1) + FRAME_CARD_WIDTH
            if count
            else TIMELINE_MARGIN_X
        )
        ruler_y = TIMELINE_RULER_HEIGHT - 6
        painter.setPen(QPen(QColor("#4d463b"), 1))
        painter.drawLine(
            QPointF(TIMELINE_MARGIN_X, ruler_y),
            QPointF(end_x + TIMELINE_MARGIN_X, ruler_y),
        )

        font = QFont("Microsoft YaHei")
        for index, line in enumerate(self.script.lines):
            x = self._frame_x(index)
            center_x = x + FRAME_CARD_WIDTH / 2
            painter.setPen(QPen(QColor("#6b6253"), 1))
            painter.drawLine(
                QPointF(center_x, ruler_y - 4),
                QPointF(center_x, ruler_y + 4),
            )

            selected = index == self.selected_index
            rect = QRectF(x, TIMELINE_RULER_HEIGHT + 2, FRAME_CARD_WIDTH, FRAME_CARD_HEIGHT)
            fill = self._kind_color(line.kind.value)
            painter.setPen(
                QPen(QColor("#e6b85c"), 2)
                if selected
                else QPen(QColor("#4d463b"), 1)
            )
            painter.setBrush(fill.lighter(112) if selected else fill)
            painter.drawRoundedRect(rect, 4, 4)

            font.setBold(True)
            font.setPixelSize(12)
            painter.setFont(font)
            painter.setPen(QColor("#f2ecdf"))
            painter.drawText(
                QRectF(x + 5, rect.top(), 32, FRAME_CARD_HEIGHT),
                Qt.AlignmentFlag.AlignLeft | Qt.AlignmentFlag.AlignVCenter,
                f"#{index + 1}",
            )

            kind_short = KIND_SHORT_NAMES.get(line.kind.value, line.kind.value[:2])
            font.setBold(False)
            font.setPixelSize(11)
            painter.setFont(font)
            painter.setPen(QColor(242, 236, 223, 190))
            painter.drawText(
                QRectF(x + 34, rect.top(), FRAME_CARD_WIDTH - 38, FRAME_CARD_HEIGHT),
                Qt.AlignmentFlag.AlignRight | Qt.AlignmentFlag.AlignVCenter,
                kind_short,
            )

        if 0 <= self.selected_index < count:
            playhead_x = self._frame_x(self.selected_index)
            painter.setPen(QPen(QColor("#e6b85c"), 2))
            painter.drawLine(
                QPointF(playhead_x, 1),
                QPointF(playhead_x, self.height() - 2),
            )
            painter.setPen(QPen(Qt.PenStyle.NoPen))
            painter.setBrush(QColor("#e6b85c"))
            painter.drawPolygon(
                QPolygonF(
                    [
                        QPointF(playhead_x - 4, 1),
                        QPointF(playhead_x + 4, 1),
                        QPointF(playhead_x, 7),
                    ]
                )
            )
        painter.end()

    def mousePressEvent(self, event) -> None:  # noqa: N802
        if event.button() != Qt.MouseButton.LeftButton or self.script is None:
            return
        index = self._index_at(event.position().x())
        if index >= 0:
            self.frameSelected.emit(index)


# ---------------------------------------------------------------------------
# 编辑窗口
# ---------------------------------------------------------------------------


class VisualNovelWindow(QMainWindow):
    """视觉小说时间轴/画面布局编辑器。"""

    def __init__(
        self,
        case_dir: Path | str,
        *,
        bundle: CaseBundle | None = None,
        on_changed: Callable[[], None] | None = None,
        on_saved: Callable[[], None] | None = None,
        on_closed: Callable[[VisualNovelWindow], None] | None = None,
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self.case_dir = Path(case_dir)
        self.bundle: CaseBundle = bundle if bundle is not None else load_bundle(self.case_dir)
        self._on_changed = on_changed
        self._on_saved = on_saved
        self._on_closed = on_closed
        self.dirty = False
        self._base_title = f"视觉小说 — {self.case_dir.name}"
        self._current_script: DialogueScript | None = None
        self._current_index = -1
        self._selected_slot = ""
        self._layers: list[StageLayer] = []
        self._updating = False
        self._undo_stack: list[_UndoSnapshot] = []
        self._last_undo_key: tuple[Any, ...] | None = None
        self._last_undo_time = 0.0
        self._playback_timer = QTimer(self)
        self._playback_timer.timeout.connect(self._on_playback_tick)
        self._resolver = ArtResolver(self.case_dir, [card.id for card in self.bundle.cards])

        self.setWindowTitle(self._base_title)
        self.resize(1520, 930)
        self.setMinimumSize(1120, 700)
        self._build_toolbar()
        self._build_ui()
        self._install_shortcuts()
        app = QApplication.instance()
        if app is not None:
            # 数值输入框获得焦点时，左右键/空格/Ctrl+Z 会被控件自己吃掉；
            # 用应用级事件过滤器保证窗口内这些快捷键始终切帧/播放/撤销。
            app.installEventFilter(self)
        self.refresh_all()

    # -- 界面 ---------------------------------------------------------------

    def _build_toolbar(self) -> None:
        bar = self.addToolBar("视觉小说")
        assert bar is not None
        bar.setMovable(False)

        save_action = self.add_action("保存 (Ctrl+S)", "Ctrl+S", self.save, bar)
        save_action.setShortcut("Ctrl+S")
        bar.addSeparator()
        self.undo_action = self.add_action("撤销 (Ctrl+Z)", "Ctrl+Z", self.undo, bar)
        self.play_action = self.add_action("播放 (Space)", "Space", self.toggle_playback, bar)
        bar.addWidget(QLabel("速度"))
        self.speed_spin = QDoubleSpinBox()
        self.speed_spin.setRange(0.25, 4.0)
        self.speed_spin.setSingleStep(0.25)
        self.speed_spin.setDecimals(2)
        self.speed_spin.setSuffix(" x")
        self.speed_spin.setValue(1.0)
        self.speed_spin.setKeyboardTracking(False)
        self.speed_spin.setToolTip("播放速度，越往右越快")
        self.speed_spin.valueChanged.connect(self._on_speed_changed)
        bar.addWidget(self.speed_spin)
        bar.addSeparator()
        hint = QLabel(
            "  ←/→ 切帧 · 空格 播放 · Ctrl+Z 撤销 · Z/X 选左右立绘 · "
            "E 编辑图片 · F 翻转 · Ctrl+方向键 微调"
        )
        hint.setStyleSheet("color:#b9b0a0;")
        bar.addWidget(hint)

    def _install_shortcuts(self) -> None:
        self._prev_shortcut = QShortcut(QKeySequence(Qt.Key.Key_Left), self)
        self._prev_shortcut.setContext(Qt.ShortcutContext.WindowShortcut)
        self._prev_shortcut.activated.connect(lambda: self._step_frame(-1))
        self._next_shortcut = QShortcut(QKeySequence(Qt.Key.Key_Right), self)
        self._next_shortcut.setContext(Qt.ShortcutContext.WindowShortcut)
        self._next_shortcut.activated.connect(lambda: self._step_frame(1))

        self._left_shortcut = QShortcut(QKeySequence("Z"), self)
        self._left_shortcut.setContext(Qt.ShortcutContext.WindowShortcut)
        self._left_shortcut.setAutoRepeat(False)
        self._left_shortcut.activated.connect(lambda: self._select_portrait_shortcut("left"))
        self._right_shortcut = QShortcut(QKeySequence("X"), self)
        self._right_shortcut.setContext(Qt.ShortcutContext.WindowShortcut)
        self._right_shortcut.setAutoRepeat(False)
        self._right_shortcut.activated.connect(lambda: self._select_portrait_shortcut("right"))
        self._edit_shortcut = QShortcut(QKeySequence("E"), self)
        self._edit_shortcut.setContext(Qt.ShortcutContext.WindowShortcut)
        self._edit_shortcut.setAutoRepeat(False)
        self._edit_shortcut.activated.connect(self._on_image_edit_clicked)
        self._flip_shortcut = QShortcut(QKeySequence("F"), self)
        self._flip_shortcut.setContext(Qt.ShortcutContext.WindowShortcut)
        self._flip_shortcut.setAutoRepeat(False)
        self._flip_shortcut.activated.connect(self._toggle_selected_flip)

    def _select_portrait_shortcut(self, slot: str) -> None:
        if any(layer.slot == slot for layer in self._layers):
            self.select_layer(slot)

    def _toggle_selected_flip(self) -> None:
        line = self._current_line()
        layer = next(
            (item for item in self._layers if item.slot == self._selected_slot), None
        )
        if line is None or layer is None:
            return
        layout = self._layout_for(line, layer.slot)
        if self._set_layout(
            layer.slot,
            x=layout.x,
            y=layout.y,
            scale=layout.scale,
            flip=not layout.flip_x,
        ):
            self.mark_dirty()
        self._refresh_stage()

    def eventFilter(self, watched: Any, event: QEvent) -> bool:  # noqa: N802
        if event.type() == QEvent.Type.KeyPress and self.isActiveWindow():
            focus = QApplication.focusWidget()
            if (
                focus is not None
                and focus.window() is self
                and isinstance(focus, QAbstractSpinBox)
            ):
                key = event.key()  # type: ignore[attr-defined]
                mods = event.modifiers() & ~Qt.KeyboardModifier.KeypadModifier  # type: ignore[attr-defined]
                plain = mods == Qt.KeyboardModifier.NoModifier
                if plain and key == Qt.Key.Key_Left:
                    self._step_frame(-1)
                    event.accept()
                    return True
                if plain and key == Qt.Key.Key_Right:
                    self._step_frame(1)
                    event.accept()
                    return True
                if plain and key == Qt.Key.Key_Space:
                    self.toggle_playback()
                    event.accept()
                    return True
                if mods == Qt.KeyboardModifier.ControlModifier and key == Qt.Key.Key_Z:
                    self.undo()
                    event.accept()
                    return True
                if plain and not event.isAutoRepeat():
                    if key == Qt.Key.Key_Z:
                        self._select_portrait_shortcut("left")
                        event.accept()
                        return True
                    if key == Qt.Key.Key_X:
                        self._select_portrait_shortcut("right")
                        event.accept()
                        return True
                    if key == Qt.Key.Key_E:
                        self._on_image_edit_clicked()
                        event.accept()
                        return True
                    if key == Qt.Key.Key_F:
                        self._toggle_selected_flip()
                        event.accept()
                        return True
        return super().eventFilter(watched, event)

    @staticmethod
    def add_action(text: str, shortcut: str, slot: Callable[[], Any], bar) -> Any:
        from PyQt6.QtGui import QAction

        action = QAction(text, bar)
        if shortcut:
            action.setShortcut(shortcut)
        action.triggered.connect(lambda _checked=False: slot())
        bar.addAction(action)
        return action

    def _build_ui(self) -> None:
        central = QWidget()
        root = QVBoxLayout(central)
        root.setContentsMargins(8, 8, 8, 8)
        root.setSpacing(8)

        top = QHBoxLayout()
        top.addWidget(QLabel("脚本"))
        self.script_combo = QComboBox()
        self.script_combo.setMinimumWidth(300)
        self.script_combo.currentIndexChanged.connect(self._on_script_changed)
        top.addWidget(self.script_combo, 1)
        self.prev_button = QPushButton("← 上一帧")
        self.prev_button.clicked.connect(lambda: self._step_frame(-1))
        top.addWidget(self.prev_button)
        self.next_button = QPushButton("下一帧 →")
        self.next_button.clicked.connect(lambda: self._step_frame(1))
        top.addWidget(self.next_button)
        self.frame_counter = QLabel("")
        self.frame_counter.setStyleSheet("color:#f0d9a8;")
        self.frame_counter.setMinimumWidth(120)
        self.frame_counter.setAlignment(Qt.AlignmentFlag.AlignCenter)
        top.addWidget(self.frame_counter)
        root.addLayout(top)

        splitter = QSplitter(Qt.Orientation.Horizontal)
        left = QWidget()
        left_layout = QVBoxLayout(left)
        left_layout.setContentsMargins(0, 0, 0, 0)
        left_layout.setSpacing(6)

        self.stage = VisualStage()
        self.stage.selectionChanged.connect(self._on_stage_selection)
        self.stage.layoutEdited.connect(self._on_stage_layout_edited)
        left_layout.addWidget(self.stage, 1)

        timeline_label = QLabel("时间轴（点击帧切换，悬停查看详情）")
        timeline_label.setStyleSheet("color:#c9bfa9;")
        left_layout.addWidget(timeline_label)
        self.timeline = TimelineWidget()
        self.timeline.frameSelected.connect(self._on_timeline_frame)
        self.timeline_scroll = QScrollArea()
        self.timeline_scroll.setWidgetResizable(True)
        self.timeline_scroll.setHorizontalScrollBarPolicy(
            Qt.ScrollBarPolicy.ScrollBarAsNeeded
        )
        self.timeline_scroll.setVerticalScrollBarPolicy(
            Qt.ScrollBarPolicy.ScrollBarAlwaysOff
        )
        self.timeline_scroll.setWidget(self.timeline)
        self.timeline_scroll.setFixedHeight(TIMELINE_HEIGHT + 18)
        left_layout.addWidget(self.timeline_scroll)
        splitter.addWidget(left)

        right = QWidget()
        right.setMinimumWidth(330)
        right.setMaximumWidth(420)
        right_layout = QVBoxLayout(right)
        right_layout.setContentsMargins(8, 0, 0, 0)
        right_layout.setSpacing(10)

        frame_group = QGroupBox("当前帧")
        frame_layout = QVBoxLayout(frame_group)
        self.frame_kind_label = QLabel("")
        self.frame_kind_label.setStyleSheet("color:#f0d9a8; font-weight:bold;")
        self.frame_speaker_label = QLabel("")
        self.frame_text_label = QLabel("")
        self.frame_text_label.setWordWrap(True)
        self.frame_text_label.setTextInteractionFlags(
            Qt.TextInteractionFlag.TextSelectableByMouse
        )
        self.frame_text_label.setStyleSheet("color:#d8cfbe;")
        frame_layout.addWidget(self.frame_kind_label)
        frame_layout.addWidget(self.frame_speaker_label)
        frame_layout.addWidget(self.frame_text_label)
        right_layout.addWidget(frame_group)

        elements_group = QGroupBox("画面中的图片")
        elements_layout = QVBoxLayout(elements_group)
        self.element_list = QListWidget()
        self.element_list.setMaximumHeight(116)
        self.element_list.currentRowChanged.connect(self._on_element_row_changed)
        elements_layout.addWidget(self.element_list)
        right_layout.addWidget(elements_group)

        layout_group = QGroupBox("单帧专属布局（只影响当前这一帧）")
        layout_layout = QVBoxLayout(layout_group)
        self.layout_label = QLabel("未选中图片")
        self.layout_label.setStyleSheet("color:#f0d9a8; font-weight:bold;")
        layout_layout.addWidget(self.layout_label)

        form = QVBoxLayout()
        self.x_spin = self._make_spin(-5000, 5000, 1, " px")
        self.y_spin = self._make_spin(-5000, 5000, 1, " px")
        self.scale_spin = self._make_spin(5, 1000, 0, " %")
        self.scale_spin.setValue(100)
        self.x_spin.valueChanged.connect(self._on_controls_changed)
        self.y_spin.valueChanged.connect(self._on_controls_changed)
        self.scale_spin.valueChanged.connect(self._on_controls_changed)
        self.flip_check = QCheckBox("水平翻转")
        self.flip_check.toggled.connect(self._on_flip_toggled)
        form.addWidget(QLabel("水平偏移 X（向右为正）"))
        form.addWidget(self.x_spin)
        form.addWidget(QLabel("垂直偏移 Y（向上为正）"))
        form.addWidget(self.y_spin)
        form.addWidget(QLabel("大小（100% = 默认大小）"))
        form.addWidget(self.scale_spin)
        form.addWidget(self.flip_check)
        layout_layout.addLayout(form)

        self.reset_button = QPushButton("恢复默认位置和大小")
        self.reset_button.clicked.connect(self._on_reset_clicked)
        layout_layout.addWidget(self.reset_button)

        hint = QLabel(
            "也可以直接在左侧画面中拖动图片移动；滚轮或右下角手柄调整大小；"
            "Ctrl+方向键微调位置（按住 Shift 每次 10 像素）。这里的修改只影响当前帧。"
        )
        hint.setWordWrap(True)
        hint.setStyleSheet("color:#9c9384;")
        layout_layout.addWidget(hint)
        right_layout.addWidget(layout_group)

        self.global_group = QGroupBox("全局图片处理（影响这张图在所有视觉小说帧中的显示）")
        global_layout = QVBoxLayout(self.global_group)
        self.global_label = QLabel("未选中图片")
        self.global_label.setStyleSheet("color:#f0d9a8; font-weight:bold;")
        global_layout.addWidget(self.global_label)
        self.global_summary = QLabel("选择一张图片后，可以打开图片编辑窗口。")
        self.global_summary.setWordWrap(True)
        self.global_summary.setStyleSheet("color:#c9bfa9;")
        global_layout.addWidget(self.global_summary)
        global_buttons = QHBoxLayout()
        self.global_edit_button = QPushButton("打开图片编辑…")
        self.global_edit_button.clicked.connect(self._on_image_edit_clicked)
        self.global_reset_button = QPushButton("清除全局处理")
        self.global_reset_button.clicked.connect(self._on_global_reset_clicked)
        global_buttons.addWidget(self.global_edit_button)
        global_buttons.addWidget(self.global_reset_button)
        global_layout.addLayout(global_buttons)
        global_hint = QLabel(
            "裁剪、位置和缩放都在独立的图片编辑窗口中调整；"
            "窗口关闭前不能操作本界面。这里的设置只影响视觉小说中的显示，不会改动原始图片文件。"
        )
        global_hint.setWordWrap(True)
        global_hint.setStyleSheet("color:#9c9384;")
        global_layout.addWidget(global_hint)
        right_layout.addWidget(self.global_group)

        self.dialogue_box_group = QGroupBox("对话框样式（全局，所有视觉小说共用）")
        box_layout = QVBoxLayout(self.dialogue_box_group)
        box_form = QGridLayout()
        box_form.setHorizontalSpacing(8)
        box_form.setVerticalSpacing(4)
        self.box_width_spin = self._make_spin(200, 2560, 0, " px")
        self.box_width_spin.setValue(1920)
        self.box_height_spin = self._make_spin(120, 1800, 0, " px")
        self.box_height_spin.setValue(1440)
        self.box_opacity_spin = self._make_spin(0, 100, 0, " %")
        self.box_opacity_spin.setValue(100)
        self.box_alignment_combo = QComboBox()
        self.box_alignment_combo.addItem("居中（屏幕中心）", DialogueBoxAlignment.Center.value)
        self.box_alignment_combo.addItem("左对齐边缘", DialogueBoxAlignment.Left.value)
        self.box_alignment_combo.addItem("右对齐边缘", DialogueBoxAlignment.Right.value)
        box_form.addWidget(QLabel("宽度（默认 1920）"), 0, 0)
        box_form.addWidget(self.box_width_spin, 0, 1)
        box_form.addWidget(QLabel("高度（默认 1440）"), 1, 0)
        box_form.addWidget(self.box_height_spin, 1, 1)
        box_form.addWidget(QLabel("不透明度"), 2, 0)
        box_form.addWidget(self.box_opacity_spin, 2, 1)
        box_form.addWidget(QLabel("对齐方式"), 3, 0)
        box_form.addWidget(self.box_alignment_combo, 3, 1)
        box_layout.addLayout(box_form)
        self.box_background_label = QLabel("")
        self.box_background_label.setWordWrap(True)
        self.box_background_label.setStyleSheet("color:#c9bfa9;")
        box_layout.addWidget(self.box_background_label)
        box_buttons = QHBoxLayout()
        self.box_background_button = QPushButton("选择底图…")
        self.box_background_button.clicked.connect(self._choose_dialogue_box_background)
        self.box_background_reset_button = QPushButton("恢复默认渐变")
        self.box_background_reset_button.clicked.connect(self._reset_dialogue_box_background)
        box_buttons.addWidget(self.box_background_button)
        box_buttons.addWidget(self.box_background_reset_button)
        box_layout.addLayout(box_buttons)
        box_hint = QLabel(
            "默认就是游戏里的暗色渐变：底端深、向上逐渐透明。"
            "底图会拉伸铺满对话框，长宽、透明度和位置会写入案件配置，对所有视觉小说生效。"
        )
        box_hint.setWordWrap(True)
        box_hint.setStyleSheet("color:#9c9384;")
        box_layout.addWidget(box_hint)
        self.box_width_spin.valueChanged.connect(self._on_dialogue_box_controls_changed)
        self.box_height_spin.valueChanged.connect(self._on_dialogue_box_controls_changed)
        self.box_opacity_spin.valueChanged.connect(self._on_dialogue_box_controls_changed)
        self.box_alignment_combo.currentIndexChanged.connect(
            self._on_dialogue_box_controls_changed
        )
        right_layout.addWidget(self.dialogue_box_group)
        right_layout.addStretch(1)

        right_scroll = QScrollArea()
        right_scroll.setWidgetResizable(True)
        right_scroll.setHorizontalScrollBarPolicy(Qt.ScrollBarPolicy.ScrollBarAlwaysOff)
        right_scroll.setWidget(right)
        right_scroll.setMinimumWidth(360)
        right_scroll.setMaximumWidth(460)
        splitter.addWidget(right_scroll)
        splitter.setStretchFactor(0, 1)
        splitter.setStretchFactor(1, 0)
        splitter.setSizes([1100, 360])
        root.addWidget(splitter, 1)

        self.status = QLabel("")
        self.status.setStyleSheet("color:#a8cc8c;")
        root.addWidget(self.status)
        self.setCentralWidget(central)

    @staticmethod
    def _make_spin(minimum: float, maximum: float, decimals: int, suffix: str) -> QDoubleSpinBox:
        spin = QDoubleSpinBox()
        spin.setRange(minimum, maximum)
        spin.setDecimals(decimals)
        spin.setSuffix(suffix)
        spin.setKeyboardTracking(False)
        return spin

    # -- 数据与刷新 ---------------------------------------------------------

    def set_bundle(self, bundle: CaseBundle) -> None:
        self._stop_playback()
        self.bundle = bundle
        self.dirty = False
        self._undo_stack.clear()
        self._last_undo_key = None
        self.setWindowTitle(self._base_title)
        self.refresh_all()

    def refresh_all(
        self,
        *,
        script_id: str | None = None,
        frame_index: int | None = None,
    ) -> None:
        if script_id is None and self._current_script is not None:
            script_id = self._current_script.id
        if frame_index is None:
            frame_index = max(0, self._current_index)

        self.script_combo.blockSignals(True)
        self.script_combo.clear()
        selected_index = 0
        for index, script in enumerate(self.bundle.dialogues):
            self.script_combo.addItem(f"{script.id} · {script.title or '（无标题）'}", script.id)
            if script_id is not None and script.id == script_id:
                selected_index = index
        if self.bundle.dialogues:
            self.script_combo.setCurrentIndex(selected_index)
        self.script_combo.blockSignals(False)

        if not self.bundle.dialogues:
            self._current_script = None
            self._current_index = -1
            self._selected_slot = ""
            self._layers = []
            self.timeline.set_script(None, -1)
            self._set_stage_scene(None, [], "")
            self._refresh_frame_panel()
            self._sync_dialogue_box_controls()
            return

        self._current_script = self.bundle.dialogues[selected_index]
        self._current_index = max(0, min(len(self._current_script.lines) - 1, frame_index))
        self._selected_slot = ""
        self._load_current_frame(select_first=True)

    def _on_script_changed(self, index: int) -> None:
        if index < 0 or index >= len(self.bundle.dialogues):
            return
        self._stop_playback()
        self._current_script = self.bundle.dialogues[index]
        self._current_index = 0 if self._current_script.lines else -1
        self._selected_slot = ""
        self._last_undo_key = None
        self._load_current_frame(select_first=True)

    def _load_current_frame(self, *, select_first: bool = False) -> None:
        script = self._current_script
        line = self._current_line()
        if script is None or line is None:
            self._layers = []
            self._selected_slot = ""
            self._set_stage_scene(None, [], "")
            self.timeline.set_script(script, self._current_index)
            self._refresh_frame_panel()
            return

        self._layers = self._build_layers(line)
        available = [layer.slot for layer in self._layers]
        if select_first:
            self._selected_slot = available[0] if available else ""
        elif self._selected_slot not in available:
            self._selected_slot = available[0] if available else ""

        self.timeline.set_script(script, self._current_index)
        self._refresh_element_list()
        self._refresh_stage()
        self._refresh_frame_panel()

    def _current_line(self) -> DialogueLine | None:
        script = self._current_script
        if script is None or not (0 <= self._current_index < len(script.lines)):
            return None
        return script.lines[self._current_index]

    def _build_layers(self, line: DialogueLine) -> list[StageLayer]:
        layers: list[StageLayer] = []
        hides_portraits = line.kind in (DialogueKind.BlackScreen, DialogueKind.Image)

        if not hides_portraits:
            for slot, key, is_left in (
                ("left", line.left_art_key, True),
                ("right", line.right_art_key, False),
            ):
                if not key:
                    continue
                pixmap = self._resolver.pixmap(self._resolver.portrait_path(key))
                profile = self._profile_for(key)
                source, aspect = self._source_rect(pixmap, profile, 0.667)
                layout = self._layout_for(line, slot)
                global_scale = profile.scale if profile is not None else 1.0
                height = (
                    PORTRAIT_HEIGHT
                    * layout.scale
                    * PORTRAIT_PREFAB_SCALE
                    * global_scale
                )
                width = (
                    PORTRAIT_HEIGHT
                    * aspect
                    * layout.scale
                    * PORTRAIT_PREFAB_SCALE
                    * global_scale
                )
                anchor_x = profile.anchor_x if profile is not None else 0.0
                anchor_y = profile.anchor_y if profile is not None else 0.0
                pad_l, pad_r, pad_t, pad_b = self._padding_display(
                    pixmap, profile, source, height
                )
                box_width = width + pad_l + pad_r
                box_height = height + pad_t + pad_b
                bottom_y = CANVAS_HEIGHT + 10.0 - layout.y - anchor_y
                top = bottom_y - box_height
                if is_left:
                    x = -30.0 + layout.x + anchor_x
                else:
                    x = CANVAS_WIDTH + 30.0 + layout.x + anchor_x - box_width
                layers.append(
                    StageLayer(
                        slot=slot,
                        title=SLOT_NAMES[slot],
                        art_key=key,
                        pixmap=pixmap,
                        rect=QRectF(x, top, box_width, box_height),
                        content_rect=QRectF(x + pad_l, top + pad_t, width, height),
                        flip=layout.flip_x,
                        layout_x=layout.x,
                        layout_y=layout.y,
                        layout_scale=layout.scale,
                        source_rect=source,
                    )
                )

        show_image = False
        if line.kind == DialogueKind.Image:
            show_image = bool(line.image_art_key)
        elif line.kind in (DialogueKind.Line, DialogueKind.SceneChange):
            show_image = bool(line.image_art_key) and line.image_art_key != "游戏桌面"
        if show_image:
            key = line.image_art_key
            pixmap = self._resolver.pixmap(self._resolver.background_path(key))
            profile = self._profile_for(key)
            source, aspect = self._source_rect(pixmap, profile, 1.5)
            layout = self._layout_for(line, "image")
            global_scale = profile.scale if profile is not None else 1.0
            height = ILLUSTRATION_HEIGHT * layout.scale * global_scale
            width = height * aspect
            anchor_x = profile.anchor_x if profile is not None else 0.0
            anchor_y = profile.anchor_y if profile is not None else 0.0
            pad_l, pad_r, pad_t, pad_b = self._padding_display(
                pixmap, profile, source, height
            )
            box_width = width + pad_l + pad_r
            box_height = height + pad_t + pad_b
            center_x = CANVAS_WIDTH / 2 + layout.x + anchor_x
            center_y = CANVAS_HEIGHT / 2 - layout.y - anchor_y
            box_left = center_x - box_width / 2
            box_top = center_y - box_height / 2
            layers.append(
                StageLayer(
                    slot="image",
                    title=SLOT_NAMES["image"],
                    art_key=key,
                    pixmap=pixmap,
                    rect=QRectF(box_left, box_top, box_width, box_height),
                    content_rect=QRectF(
                        box_left + pad_l, box_top + pad_t, width, height
                    ),
                    flip=layout.flip_x,
                    layout_x=layout.x,
                    layout_y=layout.y,
                    layout_scale=layout.scale,
                    source_rect=source,
                )
            )
        return layers

    @staticmethod
    def _padding_display(
        pixmap: QPixmap | None,
        profile: VisualNovelImageProfile | None,
        source: QRectF,
        content_height: float,
    ) -> tuple[float, float, float, float]:
        """负裁剪（透明空位）在画布上的显示尺寸：左、右、上、下。"""
        if (
            pixmap is None
            or pixmap.isNull()
            or profile is None
            or source.height() <= 0.0
        ):
            return 0.0, 0.0, 0.0, 0.0
        display_per_source = content_height / source.height()
        left = max(0.0, -profile.crop_left) * pixmap.width() * display_per_source
        right = max(0.0, -profile.crop_right) * pixmap.width() * display_per_source
        top = max(0.0, -profile.crop_top) * pixmap.height() * display_per_source
        bottom = max(0.0, -profile.crop_bottom) * pixmap.height() * display_per_source
        return left, right, top, bottom

    @staticmethod
    def _source_rect(
        pixmap: QPixmap | None,
        profile: VisualNovelImageProfile | None,
        default_aspect: float,
    ) -> tuple[QRectF, float]:
        if pixmap is None or pixmap.isNull() or pixmap.height() <= 0:
            return QRectF(), default_aspect
        width = float(pixmap.width())
        height = float(pixmap.height())
        if profile is None:
            return QRectF(0.0, 0.0, width, height), width / height
        left = max(0.0, profile.crop_left)
        right = max(0.0, profile.crop_right)
        top = max(0.0, profile.crop_top)
        bottom = max(0.0, profile.crop_bottom)
        if left + right >= 1.0 or top + bottom >= 1.0:
            return QRectF(0.0, 0.0, width, height), width / height
        source = QRectF(
            width * left,
            height * top,
            width * (1.0 - left - right),
            height * (1.0 - top - bottom),
        )
        return source, source.width() / source.height()

    def _profile_for(self, art_key: str) -> VisualNovelImageProfile | None:
        for profile in self.bundle.meta.visual_novel_images:
            if profile.art_key == art_key:
                return profile
        return None

    def _set_profile(
        self, art_key: str, profile: VisualNovelImageProfile | None
    ) -> None:
        profiles = self.bundle.meta.visual_novel_images
        index = next(
            (i for i, item in enumerate(profiles) if item.art_key == art_key), -1
        )
        if profile is None or profile.is_default():
            if index >= 0:
                del profiles[index]
            return
        if index >= 0:
            profiles[index] = profile
        else:
            profiles.append(profile)

    @staticmethod
    def _layout_for(line: DialogueLine, slot: str) -> DialogueImageLayout:
        layout = {
            "left": line.left_layout,
            "right": line.right_layout,
            "image": line.image_layout,
        }[slot]
        return layout if layout is not None else _DEFAULT_LAYOUT

    def _set_layout(
        self,
        slot: str,
        *,
        x: float,
        y: float,
        scale: float,
        flip: bool,
    ) -> bool:
        line = self._current_line()
        if line is None:
            return False
        field = {
            "left": "left_layout",
            "right": "right_layout",
            "image": "image_layout",
        }[slot]
        scale = max(0.05, min(10.0, float(scale)))
        new_layout = DialogueImageLayout(
            x=float(round(x, 2)),
            y=float(round(y, 2)),
            scale=round(scale, 4),
            flip_x=bool(flip),
        )
        normalized: DialogueImageLayout | None = None if new_layout == _DEFAULT_LAYOUT else new_layout
        if getattr(line, field) == normalized:
            return False
        script = self._current_script
        if script is not None:
            self._push_undo(("layout", script.id, self._current_index, slot))
        setattr(line, field, normalized)
        return True

    def _refresh_element_list(self) -> None:
        self.element_list.blockSignals(True)
        self.element_list.clear()
        selected_row = -1
        for row, layer in enumerate(self._layers):
            item = QListWidgetItem(f"{layer.title}：{layer.art_key}")
            item.setData(Qt.ItemDataRole.UserRole, layer.slot)
            self.element_list.addItem(item)
            if layer.slot == self._selected_slot:
                selected_row = row
        if selected_row >= 0:
            self.element_list.setCurrentRow(selected_row)
        self.element_list.blockSignals(False)

    def _background_for_line(self, line: DialogueLine | None) -> QPixmap | None:
        if line is not None and line.kind == DialogueKind.BlackScreen:
            return self._resolver.chapter_background_pixmap()
        desk = self._resolver.desk_background_pixmap()
        return desk if desk is not None else self._resolver.chapter_background_pixmap()

    def _set_stage_scene(
        self, line: DialogueLine | None, layers: list[StageLayer], selected_slot: str
    ) -> None:
        style = self.bundle.meta.dialogue_box
        self.stage.set_scene(
            line,
            layers,
            selected_slot,
            self._background_for_line(line),
            style,
            self._resolver.dialogue_box_pixmap(style.background_art_key),
        )

    def _refresh_stage(self) -> None:
        line = self._current_line()
        self._layers = self._build_layers(line) if line else []
        self._set_stage_scene(line, self._layers, self._selected_slot)
        self._sync_layout_controls()
        self._sync_dialogue_box_controls()

    def _refresh_frame_panel(self) -> None:
        line = self._current_line()
        script = self._current_script
        has_frames = script is not None and bool(script.lines)
        self.prev_button.setEnabled(has_frames and self._current_index > 0)
        self.next_button.setEnabled(
            has_frames and self._current_index < len(script.lines) - 1
        )
        if script is None:
            self.frame_counter.setText("")
            self.frame_kind_label.setText("没有视觉小说脚本")
            self.frame_speaker_label.setText("")
            self.frame_text_label.setText("")
            self.element_list.clear()
            self.layout_label.setText("未选中图片")
            self._set_controls_enabled(False)
            return
        self.frame_counter.setText(
            f"第 {self._current_index + 1} / {len(script.lines)} 帧" if has_frames else "0 帧"
        )

        if line is None:
            self.frame_kind_label.setText("当前帧为空")
            self.frame_speaker_label.setText("")
            self.frame_text_label.setText("")
        else:
            self.frame_kind_label.setText(
                f"类型：{KIND_NAMES.get(line.kind.value, line.kind.value)}"
            )
            self.frame_speaker_label.setText(f"说话人：{line.speaker or '（无）'}")
            self.frame_text_label.setText(line.text or "（无文本）")
        self._refresh_element_list()
        self._sync_layout_controls()

    def _sync_layout_controls(self) -> None:
        line = self._current_line()
        layer = next(
            (item for item in self._layers if item.slot == self._selected_slot), None
        )
        self._updating = True
        try:
            if line is None or layer is None:
                self.layout_label.setText("未选中图片")
                self.global_label.setText("未选中图片")
                self.global_summary.setText("选择一张图片后，可以打开图片编辑窗口。")
                self.x_spin.setValue(0)
                self.y_spin.setValue(0)
                self.scale_spin.setValue(100)
                self.flip_check.setChecked(False)
                self._set_controls_enabled(False)
                return
            layout = self._layout_for(line, layer.slot)
            self.layout_label.setText(f"正在编辑：{layer.title}")
            self.x_spin.setValue(layout.x)
            self.y_spin.setValue(layout.y)
            self.scale_spin.setValue(layout.scale * 100.0)
            self.flip_check.setChecked(layout.flip_x)
            profile = self._profile_for(layer.art_key)
            self.global_label.setText(f"全局图片：{layer.art_key}")
            if profile is None:
                self.global_summary.setText("当前：未做全局图片处理（使用原图）。")
            else:
                self.global_summary.setText(
                    f"当前：裁剪 左{profile.crop_left * 100:.0f}% / 右{profile.crop_right * 100:.0f}% / "
                    f"上{profile.crop_top * 100:.0f}% / 下{profile.crop_bottom * 100:.0f}%，"
                    f"偏移 X {profile.anchor_x:+.0f} / Y {profile.anchor_y:+.0f}，"
                    f"缩放 {profile.scale * 100:.0f}%"
                )
            self._set_controls_enabled(True)
            self.global_reset_button.setEnabled(profile is not None)
        finally:
            self._updating = False

    def _set_controls_enabled(self, enabled: bool) -> None:
        for widget in (
            self.x_spin,
            self.y_spin,
            self.scale_spin,
            self.flip_check,
            self.reset_button,
            self.global_edit_button,
            self.global_reset_button,
        ):
            widget.setEnabled(enabled)

    # -- 交互回调 -----------------------------------------------------------

    def _on_timeline_frame(self, index: int) -> None:
        script = self._current_script
        if script is None or not (0 <= index < len(script.lines)):
            return
        self._stop_playback()
        self._current_index = index
        self._selected_slot = ""
        self._last_undo_key = None
        self._load_current_frame(select_first=True)

    def _on_element_row_changed(self, row: int) -> None:
        if row < 0 or row >= len(self._layers):
            return
        self.select_layer(self._layers[row].slot)

    def select_layer(self, slot: str) -> None:
        if slot not in [layer.slot for layer in self._layers]:
            slot = ""
        self._selected_slot = slot
        self._refresh_element_list()
        self.stage.set_selected(slot)
        self._sync_layout_controls()

    def _on_stage_selection(self, slot: str) -> None:
        self.select_layer(slot)

    def _on_stage_layout_edited(
        self, slot: str, x: float, y: float, scale: float, flip: bool
    ) -> None:
        if self._set_layout(slot, x=x, y=y, scale=scale, flip=flip):
            self.mark_dirty()
        self._refresh_stage()

    def _on_controls_changed(self) -> None:
        if self._updating or not self._selected_slot:
            return
        if self._set_layout(
            self._selected_slot,
            x=self.x_spin.value(),
            y=self.y_spin.value(),
            scale=self.scale_spin.value() / 100.0,
            flip=self.flip_check.isChecked(),
        ):
            self.mark_dirty()
        self._refresh_stage()

    def _on_flip_toggled(self, checked: bool) -> None:
        if self._updating or not self._selected_slot:
            return
        line = self._current_line()
        if line is None:
            return
        layout = self._layout_for(line, self._selected_slot)
        if self._set_layout(
            self._selected_slot,
            x=layout.x,
            y=layout.y,
            scale=layout.scale,
            flip=checked,
        ):
            self.mark_dirty()
        self._refresh_stage()

    def _on_reset_clicked(self) -> None:
        if not self._selected_slot:
            return
        line = self._current_line()
        if line is None:
            return
        field = {
            "left": "left_layout",
            "right": "right_layout",
            "image": "image_layout",
        }[self._selected_slot]
        if getattr(line, field) is not None:
            script = self._current_script
            if script is not None:
                self._push_undo(("layout", script.id, self._current_index, self._selected_slot))
            setattr(line, field, None)
            self.mark_dirty()
        self._refresh_stage()

    def _on_image_edit_clicked(self) -> None:
        layer = next(
            (item for item in self._layers if item.slot == self._selected_slot), None
        )
        if layer is None:
            return
        self._stop_playback()
        source_path = (
            self._resolver.portrait_path(layer.art_key)
            if layer.slot in ("left", "right")
            else self._resolver.background_path(layer.art_key)
        )
        dialog = ImageEditDialog(
            self,
            art_key=layer.art_key,
            pixmap=layer.pixmap,
            profile=self._profile_for(layer.art_key),
            slot=layer.slot,
            desk_pixmap=self._resolver.desk_background_pixmap(),
            source_path=source_path,
        )
        if dialog.exec() != QDialog.DialogCode.Accepted:
            return
        if self._apply_global_profile(layer.art_key, dialog.result_profile()):
            self.status.setText(f"已更新全局图片处理：{layer.art_key}")

    def _apply_global_profile(
        self, art_key: str, profile: VisualNovelImageProfile | None
    ) -> bool:
        normalized: VisualNovelImageProfile | None = (
            None if profile is None or profile.is_default() else profile
        )
        if self._profile_for(art_key) == normalized:
            return False
        self._push_undo(("global", art_key))
        self._set_profile(art_key, normalized)
        self.mark_dirty()
        self._refresh_stage()
        return True

    def _on_global_reset_clicked(self) -> None:
        layer = next(
            (item for item in self._layers if item.slot == self._selected_slot), None
        )
        if layer is None:
            return
        self._apply_global_profile(layer.art_key, None)

    def _sync_dialogue_box_controls(self) -> None:
        style = self.bundle.meta.dialogue_box
        self._updating = True
        try:
            self.box_width_spin.setValue(style.width)
            self.box_height_spin.setValue(style.height)
            self.box_opacity_spin.setValue(style.opacity * 100.0)
            index = self.box_alignment_combo.findData(style.alignment.value)
            if index < 0:
                index = self.box_alignment_combo.findData(DialogueBoxAlignment.Center.value)
            self.box_alignment_combo.setCurrentIndex(max(0, index))
            if not style.background_art_key:
                self.box_background_label.setText("当前底图：默认渐变（底部向上淡出）")
            else:
                path = self._resolver.dialogue_box_paths.get(style.background_art_key)
                if path is None:
                    self.box_background_label.setText(
                        f"当前底图：{style.background_art_key}（项目里找不到这张图）"
                    )
                else:
                    config = self._resolver.config
                    root = config.project_root if config is not None else None
                    try:
                        display = str(path.relative_to(root)) if root is not None else path.name
                    except ValueError:
                        display = path.name
                    self.box_background_label.setText(f"当前底图：{display}")
        finally:
            self._updating = False

    def _on_dialogue_box_controls_changed(self, *_args: object) -> None:
        if self._updating:
            return
        style = self.bundle.meta.dialogue_box
        alignment = self.box_alignment_combo.currentData() or DialogueBoxAlignment.Center.value
        new_style = DialogueBoxStyle(
            width=float(round(self.box_width_spin.value())),
            height=float(round(self.box_height_spin.value())),
            opacity=round(self.box_opacity_spin.value() / 100.0, 4),
            background_art_key=style.background_art_key,
            alignment=DialogueBoxAlignment(alignment),
        )
        if new_style == style:
            return
        self._push_undo(("dialogue_box",))
        self.bundle.meta.dialogue_box = new_style
        self.mark_dirty()
        self._refresh_stage()

    def _choose_dialogue_box_background(self) -> None:
        config = self._resolver.config
        if config is None or not config.library:
            QMessageBox.information(
                self,
                "没有可用贴图",
                "项目里没有找到可选择的图片。请确认 Assets/Art 下有图片和对应的 .meta 文件。",
            )
            return
        style = self.bundle.meta.dialogue_box
        current_guid = self._resolver.dialogue_box_entries.get(
            style.background_art_key, ""
        )
        dialog = TexturePickerDialog(
            self,
            list(config.library.values()),
            current_guid,
            "选择对话框底图",
        )
        if dialog.exec() != QDialog.DialogCode.Accepted:
            return
        asset = dialog.selected_asset
        if asset is None:
            return
        try:
            project_root = find_project_root(self.case_dir)
            key = ensure_dialogue_box_texture(project_root, asset.guid)
        except (ArtConfigError, OSError, ValueError) as exc:
            QMessageBox.critical(self, "设置底图失败", str(exc))
            return
        if key == style.background_art_key:
            self.status.setText(f"对话框底图已经是：{asset.rel_path}")
            return
        self._push_undo(("dialogue_box",))
        self.bundle.meta.dialogue_box = style.model_copy(
            update={"background_art_key": key}
        )
        self._resolver.dialogue_box_entries[key] = asset.guid
        self._resolver.dialogue_box_paths[key] = asset.abs_path
        self.mark_dirty()
        self._refresh_stage()
        self.status.setText(f"已选择对话框底图：{asset.rel_path}（还需要保存）")

    def _reset_dialogue_box_background(self) -> None:
        style = self.bundle.meta.dialogue_box
        if not style.background_art_key:
            return
        self._push_undo(("dialogue_box",))
        self.bundle.meta.dialogue_box = style.model_copy(
            update={"background_art_key": ""}
        )
        self.mark_dirty()
        self._refresh_stage()
        self.status.setText("已恢复默认渐变对话框底图（还需要保存）")

    def _step_frame(self, delta: int) -> None:
        script = self._current_script
        if script is None or not script.lines:
            return
        self._stop_playback()
        index = max(0, min(len(script.lines) - 1, self._current_index + delta))
        if index != self._current_index:
            self._on_timeline_frame(index)

    # -- 撤销 ---------------------------------------------------------------

    def _push_undo(self, key: tuple[Any, ...]) -> None:
        script = self._current_script
        now = time.monotonic()
        if (
            self._last_undo_key == key
            and now - self._last_undo_time <= UNDO_COALESCE_SECONDS
        ):
            self._last_undo_time = now
            return
        snapshot = _UndoSnapshot(
            script_id=script.id if script is not None else "",
            lines=[line.model_copy(deep=True) for line in script.lines] if script else [],
            profiles=[
                profile.model_copy(deep=True)
                for profile in self.bundle.meta.visual_novel_images
            ],
            dialogue_box=self.bundle.meta.dialogue_box.model_copy(deep=True),
        )
        self._undo_stack.append(snapshot)
        if len(self._undo_stack) > UNDO_LIMIT:
            del self._undo_stack[0]
        self._last_undo_key = key
        self._last_undo_time = now

    def undo(self) -> bool:
        if not self._undo_stack:
            self.status.setText("没有可撤销的修改")
            return False
        snapshot = self._undo_stack.pop()
        target = next(
            (script for script in self.bundle.dialogues if script.id == snapshot.script_id),
            None,
        )
        if target is None and snapshot.lines:
            self.status.setText("无法撤销：对应的视觉小说脚本已不存在")
            return False
        if target is not None:
            target.lines = [line.model_copy(deep=True) for line in snapshot.lines]
        self.bundle.meta.visual_novel_images = [
            profile.model_copy(deep=True) for profile in snapshot.profiles
        ]
        self.bundle.meta.dialogue_box = snapshot.dialogue_box.model_copy(deep=True)
        self._last_undo_key = None
        self._last_undo_time = 0.0
        self.mark_dirty()
        frame_index = max(0, self._current_index)
        self.refresh_all(
            script_id=target.id if target is not None else None,
            frame_index=frame_index,
        )
        self.status.setText("已撤销上一步修改")
        return True

    # -- 播放 ---------------------------------------------------------------

    def _playback_interval_ms(self) -> int:
        speed = max(0.25, min(4.0, self.speed_spin.value()))
        return max(80, int(round(PLAYBACK_BASE_MS / speed)))

    def toggle_playback(self) -> None:
        if self._playback_timer.isActive():
            self._stop_playback()
            self.status.setText("已暂停")
            return
        script = self._current_script
        if script is None or len(script.lines) <= 1:
            self.status.setText("当前没有可播放的多帧脚本")
            return
        if self._current_index >= len(script.lines) - 1:
            self._on_timeline_frame(0)
        self._playback_timer.start(self._playback_interval_ms())
        self.play_action.setText("暂停 (Space)")
        self.status.setText(f"正在播放（{self.speed_spin.value():g}x）")

    def _stop_playback(self) -> None:
        if self._playback_timer.isActive():
            self._playback_timer.stop()
        if hasattr(self, "play_action"):
            self.play_action.setText("播放 (Space)")

    def _on_playback_tick(self) -> None:
        script = self._current_script
        if script is None:
            self._stop_playback()
            return
        next_index = self._current_index + 1
        if next_index >= len(script.lines):
            self._stop_playback()
            return
        self._current_index = next_index
        self._selected_slot = ""
        self._last_undo_key = None
        self._load_current_frame(select_first=True)

    def _on_speed_changed(self) -> None:
        if self._playback_timer.isActive():
            self._playback_timer.start(self._playback_interval_ms())

    # -- 保存与关闭 ---------------------------------------------------------

    def mark_dirty(self) -> None:
        self.dirty = True
        if not self.windowTitle().startswith("* "):
            self.setWindowTitle("* " + self._base_title)
        if self._on_changed is not None:
            self._on_changed()

    def save(self) -> bool:
        try:
            save_visual_novel(self.bundle, self.case_dir)
        except Exception as exc:
            QMessageBox.critical(self, "保存失败", str(exc))
            return False
        self.dirty = False
        self._last_undo_key = None
        self.setWindowTitle(self._base_title)
        self.status.setText(
            f"已保存 → {self.case_dir / 'dialogues.json'}、{self.case_dir / 'case.json'}"
        )
        if self._on_saved is not None:
            self._on_saved()
        return True

    def discard_and_close(self) -> None:
        self.dirty = False
        self.close()

    def closeEvent(self, event) -> None:  # type: ignore[override]
        self._stop_playback()
        if self.dirty:
            answer = QMessageBox.question(
                self,
                "关闭视觉小说",
                "有未保存到磁盘的修改，确定关闭并丢弃吗？",
                QMessageBox.StandardButton.Yes | QMessageBox.StandardButton.No,
                QMessageBox.StandardButton.No,
            )
            if answer != QMessageBox.StandardButton.Yes:
                event.ignore()
                return
        app = QApplication.instance()
        if app is not None:
            app.removeEventFilter(self)
        if self._on_closed is not None:
            self._on_closed(self)
        super().closeEvent(event)
