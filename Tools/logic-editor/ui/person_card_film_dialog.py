"""人物牌胶片排版窗口。

独立工具：只编辑配置里的 P01/P02 人物牌正面——把头像拖到胶片窗口中合适
的位置，并调整比例；保存后直接生成 450×600 的 PersonCard_*.png。
"""

from __future__ import annotations

import math
from pathlib import Path

from PIL import Image
from PyQt6.QtCore import QPointF, QRectF, Qt, pyqtSignal
from PyQt6.QtGui import QColor, QImage, QPainter, QPen, QPixmap
from PyQt6.QtWidgets import (
    QDialog,
    QDoubleSpinBox,
    QGroupBox,
    QHBoxLayout,
    QLabel,
    QListWidget,
    QMessageBox,
    QPushButton,
    QSizePolicy,
    QVBoxLayout,
    QWidget,
)

from art_config import ArtConfigError, find_project_root
from person_card_film import (
    CARD_SIZE,
    WINDOW_BG,
    WINDOW_RECT,
    FilmConfigError,
    FilmPortraitEntry,
    apply_entries,
    asset_path,
    crop_portrait,
    default_entries,
    layout_metrics,
    load_frame,
    load_layouts,
    load_portrait,
)


def _pil_to_pixmap(image: Image.Image) -> QPixmap:
    rgba = image.convert("RGBA")
    raw = rgba.tobytes("raw", "RGBA")
    qimage = QImage(
        raw,
        rgba.width,
        rgba.height,
        rgba.width * 4,
        QImage.Format.Format_RGBA8888,
    )
    return QPixmap.fromImage(qimage.copy())


class FilmPreview(QWidget):
    """胶片预览：在窗口中拖动头像，滚轮缩放。"""

    layoutChanged = pyqtSignal(float, float, float)

    def __init__(self, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.setMinimumSize(500, 640)
        self.setSizePolicy(QSizePolicy.Policy.Expanding, QSizePolicy.Policy.Expanding)
        self.setCursor(Qt.CursorShape.OpenHandCursor)
        self._portrait: Image.Image | None = None
        self._frame_pixmap: QPixmap | None = None
        self._portrait_pixmap: QPixmap | None = None
        self._scale = 1.0
        self._offset_x = 0.0
        self._offset_y = 0.0
        self._dragging = False
        self._drag_start = QPointF()
        self._drag_values = (1.0, 0.0, 0.0)

    def set_images(self, portrait: Image.Image, frame: Image.Image) -> None:
        self._portrait = portrait
        self._frame_pixmap = _pil_to_pixmap(frame)
        self._portrait_pixmap = _pil_to_pixmap(crop_portrait(portrait))
        self.update()

    def set_transform(self, scale: float, offset_x: float, offset_y: float) -> None:
        self._scale = scale
        self._offset_x = offset_x
        self._offset_y = offset_y
        self.update()

    def _canvas_rect(self) -> QRectF:
        margin = 12.0
        available_w = max(1.0, self.width() - margin * 2)
        available_h = max(1.0, self.height() - margin * 2)
        factor = min(available_w / CARD_SIZE[0], available_h / CARD_SIZE[1])
        width = CARD_SIZE[0] * factor
        height = CARD_SIZE[1] * factor
        left = (self.width() - width) / 2.0
        top = (self.height() - height) / 2.0
        return QRectF(left, top, width, height)

    def _window_rect(self, canvas: QRectF) -> QRectF:
        factor = canvas.width() / CARD_SIZE[0]
        left, top, right, bottom = WINDOW_RECT
        return QRectF(
            canvas.x() + left * factor,
            canvas.y() + top * factor,
            (right - left) * factor,
            (bottom - top) * factor,
        )

    def paintEvent(self, event) -> None:  # noqa: N802 - Qt naming
        painter = QPainter(self)
        painter.fillRect(self.rect(), QColor("#1b1a18"))
        canvas = self._canvas_rect()
        window = self._window_rect(canvas)
        painter.fillRect(window, QColor(*WINDOW_BG))

        if self._portrait is not None and self._portrait_pixmap is not None:
            factor = canvas.width() / CARD_SIZE[0]
            metrics = layout_metrics(
                self._portrait, self._scale, self._offset_x, self._offset_y
            )
            target = QRectF(
                canvas.x() + metrics.left * factor,
                canvas.y() + metrics.top * factor,
                metrics.display_width * factor,
                metrics.display_height * factor,
            )
            painter.save()
            painter.setClipRect(window)
            painter.setRenderHint(QPainter.RenderHint.SmoothPixmapTransform, True)
            painter.drawPixmap(
                target,
                self._portrait_pixmap,
                QRectF(self._portrait_pixmap.rect()),
            )
            painter.restore()

        if self._frame_pixmap is not None:
            painter.setRenderHint(QPainter.RenderHint.SmoothPixmapTransform, True)
            painter.drawPixmap(
                canvas,
                self._frame_pixmap,
                QRectF(self._frame_pixmap.rect()),
            )

        pen = QPen(QColor("#c79a55"), 1.0, Qt.PenStyle.DashLine)
        painter.setPen(pen)
        painter.drawRect(window)

    def mousePressEvent(self, event) -> None:  # noqa: N802 - Qt naming
        if event.button() == Qt.MouseButton.LeftButton and self._portrait is not None:
            self._dragging = True
            self._drag_start = event.position()
            self._drag_values = (self._scale, self._offset_x, self._offset_y)
            self.setCursor(Qt.CursorShape.ClosedHandCursor)
            event.accept()
            return
        super().mousePressEvent(event)

    def mouseMoveEvent(self, event) -> None:  # noqa: N802 - Qt naming
        if not self._dragging:
            return
        canvas = self._canvas_rect()
        factor = canvas.width() / CARD_SIZE[0]
        delta = event.position() - self._drag_start
        scale, start_x, start_y = self._drag_values
        offset_x = start_x + delta.x() / factor
        offset_y = start_y - delta.y() / factor
        self.layoutChanged.emit(scale, offset_x, offset_y)
        event.accept()

    def mouseReleaseEvent(self, event) -> None:  # noqa: N802 - Qt naming
        if self._dragging:
            self._dragging = False
            self.setCursor(Qt.CursorShape.OpenHandCursor)
            event.accept()
            return
        super().mouseReleaseEvent(event)

    def wheelEvent(self, event) -> None:  # noqa: N802 - Qt naming
        if self._portrait is None:
            return
        delta = event.angleDelta().y()
        if delta == 0:
            return
        factor = 1.1 ** (delta / 120.0)
        self.layoutChanged.emit(
            self._scale * factor, self._offset_x, self._offset_y
        )
        event.accept()


class PersonCardFilmDialog(QDialog):
    """编辑 P01/P02 头像在胶片中的位置和比例。"""

    def __init__(self, case_dir: Path | str, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.setWindowTitle("人物牌胶片排版")
        self.setModal(True)
        self.setMinimumSize(1080, 760)
        self.resize(1240, 840)

        self.project_root = find_project_root(Path(case_dir))
        self.entries: list[FilmPortraitEntry] = []
        self._states: dict[str, list[float]] = {}
        self._portraits: dict[str, Image.Image] = {}
        self._frame: Image.Image | None = None
        self._updating = False
        self._load_error: str | None = None
        try:
            self.entries = load_layouts(self.project_root)
            self._frame = load_frame(self.project_root)
            self._states = {
                entry.card_id: [entry.scale, entry.offset_x, entry.offset_y]
                for entry in self.entries
            }
        except (FilmConfigError, ArtConfigError) as error:
            self._load_error = str(error)

        self._build_ui()
        if self._load_error:
            self.status_label.setText(self._load_error)
            QMessageBox.warning(self, "人物牌胶片排版", self._load_error)

    def _build_ui(self) -> None:
        root = QVBoxLayout(self)
        root.setContentsMargins(18, 16, 18, 14)
        root.setSpacing(10)

        title = QLabel("人物牌胶片排版")
        title.setStyleSheet("color:#f0d9a8; font-size:20px; font-weight:bold;")
        root.addWidget(title)

        description = QLabel(
            "拖动预览中的头像调整位置，滚轮调整比例。只修改 P01/P02 的人物牌正面 PNG，"
            "不改动立绘原图和卡背；超出胶片窗口的部分会自动裁掉。"
        )
        description.setStyleSheet("color:#c9bfa9;")
        description.setWordWrap(True)
        root.addWidget(description)

        body = QHBoxLayout()
        body.setSpacing(14)

        left = QVBoxLayout()
        left.setSpacing(6)
        self.card_list = QListWidget()
        self.card_list.setFixedWidth(190)
        for entry in self.entries:
            self.card_list.addItem(f"{entry.card_id}  {entry.display_name}")
        left.addWidget(QLabel("要编辑的人物牌"))
        left.addWidget(self.card_list, 1)
        body.addLayout(left)

        self.preview = FilmPreview()
        body.addWidget(self.preview, 1)

        right = QVBoxLayout()
        right.setSpacing(10)
        self.card_title = QLabel("未选择")
        self.card_title.setStyleSheet("color:#f0d9a8; font-size:14px; font-weight:bold;")
        right.addWidget(self.card_title)

        group = QGroupBox("头像在胶片中的位置和比例")
        form = QVBoxLayout(group)
        grid = QHBoxLayout()
        labels = QVBoxLayout()
        for text in ("比例（100% = 自动适配）", "水平偏移 X（向右为正）", "垂直偏移 Y（向上为正）"):
            label = QLabel(text)
            labels.addWidget(label)
        grid.addLayout(labels)
        spins = QVBoxLayout()
        self.scale_spin = QDoubleSpinBox()
        self.scale_spin.setRange(20.0, 500.0)
        self.scale_spin.setSingleStep(5.0)
        self.scale_spin.setDecimals(1)
        self.scale_spin.setSuffix(" %")
        self.offset_x_spin = QDoubleSpinBox()
        self.offset_x_spin.setRange(-600.0, 600.0)
        self.offset_x_spin.setSingleStep(1.0)
        self.offset_x_spin.setDecimals(1)
        self.offset_x_spin.setSuffix(" px")
        self.offset_y_spin = QDoubleSpinBox()
        self.offset_y_spin.setRange(-600.0, 600.0)
        self.offset_y_spin.setSingleStep(1.0)
        self.offset_y_spin.setDecimals(1)
        self.offset_y_spin.setSuffix(" px")
        spins.addWidget(self.scale_spin)
        spins.addWidget(self.offset_x_spin)
        spins.addWidget(self.offset_y_spin)
        grid.addLayout(spins, 1)
        form.addLayout(grid)

        hint = QLabel(
            "头像按透明边缘裁紧后再计算比例；偏移单位是最终卡面像素。\n"
            "胶片窗口固定为 392×442，位置超出窗口不会写进卡面。"
        )
        hint.setStyleSheet("color:#9c9384;")
        hint.setWordWrap(True)
        form.addWidget(hint)
        self.metrics_label = QLabel()
        self.metrics_label.setStyleSheet("color:#a8cc8c;")
        self.metrics_label.setWordWrap(True)
        form.addWidget(self.metrics_label)
        self.reset_button = QPushButton("恢复默认大小和位置")
        form.addWidget(self.reset_button)
        right.addWidget(group)
        right.addStretch(1)
        body.addLayout(right)
        root.addLayout(body, 1)

        bottom = QHBoxLayout()
        self.status_label = QLabel("修改保留在当前窗口，点“保存并应用”后才写入人物牌 PNG。")
        self.status_label.setStyleSheet("color:#c9bfa9;")
        bottom.addWidget(self.status_label, 1)
        self.cancel_button = QPushButton("取消")
        self.save_button = QPushButton("保存并应用到两张牌")
        self.save_button.setDefault(True)
        bottom.addWidget(self.cancel_button)
        bottom.addWidget(self.save_button)
        root.addLayout(bottom)

        self.card_list.currentRowChanged.connect(self._on_card_changed)
        self.scale_spin.valueChanged.connect(self._on_controls_changed)
        self.offset_x_spin.valueChanged.connect(self._on_controls_changed)
        self.offset_y_spin.valueChanged.connect(self._on_controls_changed)
        self.reset_button.clicked.connect(self._on_reset_clicked)
        self.cancel_button.clicked.connect(self.reject)
        self.save_button.clicked.connect(self._on_save_clicked)
        self.preview.layoutChanged.connect(self._on_preview_changed)

        has_entries = bool(self.entries) and self._frame is not None
        self.save_button.setEnabled(has_entries)
        self.reset_button.setEnabled(has_entries)
        self.scale_spin.setEnabled(has_entries)
        self.offset_x_spin.setEnabled(has_entries)
        self.offset_y_spin.setEnabled(has_entries)
        if has_entries:
            self.card_list.setCurrentRow(0)

    def _current_entry(self) -> FilmPortraitEntry | None:
        row = self.card_list.currentRow()
        if row < 0 or row >= len(self.entries):
            return None
        return self.entries[row]

    def _load_current_portrait(self, entry: FilmPortraitEntry) -> bool:
        if entry.card_id in self._portraits:
            return True
        path = asset_path(self.project_root, entry.portrait)
        try:
            self._portraits[entry.card_id] = load_portrait(path)
        except FilmConfigError as error:
            QMessageBox.warning(self, "人物牌胶片排版", str(error))
            return False
        return True

    def _on_card_changed(self, row: int) -> None:
        if self._frame is None or row < 0 or row >= len(self.entries):
            return
        entry = self.entries[row]
        if not self._load_current_portrait(entry):
            return
        self._updating = True
        self.card_title.setText(f"{entry.card_id} · {entry.display_name}")
        scale, offset_x, offset_y = self._states[entry.card_id]
        self.scale_spin.setValue(scale * 100.0)
        self.offset_x_spin.setValue(offset_x)
        self.offset_y_spin.setValue(offset_y)
        portrait = self._portraits[entry.card_id]
        self.preview.set_images(portrait, self._frame)
        self._updating = False
        self._apply_preview_and_metrics()

    def _apply_preview_and_metrics(self) -> None:
        entry = self._current_entry()
        if entry is None:
            return
        scale, offset_x, offset_y = self._states[entry.card_id]
        self.preview.set_transform(scale, offset_x, offset_y)
        portrait = self._portraits.get(entry.card_id)
        if portrait is not None:
            metrics = layout_metrics(portrait, scale, offset_x, offset_y)
            self.metrics_label.setText(
                f"头像显示尺寸：{metrics.display_width:.0f} × {metrics.display_height:.0f} px"
                "（胶片窗口 392 × 442）"
            )

    def _set_current_state(self, scale: float, offset_x: float, offset_y: float) -> None:
        entry = self._current_entry()
        if entry is None:
            return
        scale = max(0.2, min(5.0, float(scale)))
        offset_x = max(-600.0, min(600.0, float(offset_x)))
        offset_y = max(-600.0, min(600.0, float(offset_y)))
        if not all(math.isfinite(value) for value in (scale, offset_x, offset_y)):
            return
        self._states[entry.card_id] = [scale, offset_x, offset_y]
        self._updating = True
        self.scale_spin.setValue(scale * 100.0)
        self.offset_x_spin.setValue(offset_x)
        self.offset_y_spin.setValue(offset_y)
        self._updating = False
        self._apply_preview_and_metrics()

    def _on_controls_changed(self, _value: float) -> None:
        if self._updating:
            return
        self._set_current_state(
            self.scale_spin.value() / 100.0,
            self.offset_x_spin.value(),
            self.offset_y_spin.value(),
        )

    def _on_preview_changed(self, scale: float, offset_x: float, offset_y: float) -> None:
        self._set_current_state(scale, offset_x, offset_y)

    def _on_reset_clicked(self) -> None:
        entry = self._current_entry()
        if entry is None:
            return
        defaults = {item.card_id: item for item in default_entries()}
        default = defaults.get(entry.card_id)
        if default is None:
            return
        self._set_current_state(default.scale, default.offset_x, default.offset_y)

    def _on_save_clicked(self) -> None:
        updated: list[FilmPortraitEntry] = []
        for entry in self.entries:
            scale, offset_x, offset_y = self._states[entry.card_id]
            updated.append(
                FilmPortraitEntry(
                    card_id=entry.card_id,
                    display_name=entry.display_name,
                    portrait=entry.portrait,
                    output=entry.output,
                    scale=scale,
                    offset_x=offset_x,
                    offset_y=offset_y,
                )
            )
        try:
            apply_entries(self.project_root, updated)
        except (FilmConfigError, ArtConfigError) as error:
            QMessageBox.warning(self, "保存失败", str(error))
            return
        self.status_label.setText("已保存人物牌 PNG，Unity 重新导入后生效。")
        self.accept()
