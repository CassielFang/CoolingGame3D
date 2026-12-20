"""抠图工具：用画笔/橡皮画出选区，按明度生成透明通道，可另存为 PNG。

- 白色 = 全透明，黑色 = 不透明；明度上下限之间线性过渡。
- 只修改选区内的透明度，选区外保持原图不变。
- 选区可以用统一颜色显示，勾选“预览抠图结果”可随时查看抠图效果。
- 保存时另存为新 PNG，不会覆盖原图（除非用户主动选择覆盖）。
"""

from __future__ import annotations

from pathlib import Path

from PIL import Image, ImageChops, ImageDraw
from PyQt6.QtCore import QPointF, QRectF, QSize, Qt, pyqtSignal
from PyQt6.QtGui import (
    QBrush,
    QColor,
    QImage,
    QKeySequence,
    QPainter,
    QPen,
    QPixmap,
    QShortcut,
)
from PyQt6.QtWidgets import (
    QButtonGroup,
    QCheckBox,
    QColorDialog,
    QDialog,
    QDoubleSpinBox,
    QFileDialog,
    QFrame,
    QGridLayout,
    QGroupBox,
    QHBoxLayout,
    QLabel,
    QMessageBox,
    QPushButton,
    QSizePolicy,
    QSpinBox,
    QVBoxLayout,
    QWidget,
)

PREVIEW_MAX_SIDE = 1100
MAX_BRUSH_SIZE = 400
SELECTION_OVERLAY_ALPHA = 0.45
DEFAULT_SELECTION_COLOR = "#ff5a36"


def qimage_to_pil(qimage: QImage) -> Image.Image:
    """把 Qt 图像转成 Pillow RGBA 图像。"""
    converted = qimage.convertToFormat(QImage.Format.Format_RGBA8888)
    width = converted.width()
    height = converted.height()
    if width <= 0 or height <= 0:
        return Image.new("RGBA", (1, 1), (0, 0, 0, 0))
    ptr = converted.constBits()
    ptr.setsize(converted.sizeInBytes())
    data = bytes(ptr)
    return Image.frombuffer(
        "RGBA",
        (width, height),
        data,
        "raw",
        "RGBA",
        converted.bytesPerLine(),
        1,
    ).copy()


def pil_to_qimage(image: Image.Image) -> QImage:
    """把 Pillow RGBA 图像转成 Qt 图像（复制一份，避免缓冲区提前释放）。"""
    converted = image.convert("RGBA")
    data = converted.tobytes("raw", "RGBA")
    qimage = QImage(
        data,
        converted.width,
        converted.height,
        converted.width * 4,
        QImage.Format.Format_RGBA8888,
    )
    return qimage.copy()


class CutoutCanvas(QWidget):
    """显示图片并绘制选区。mask 使用整张原图分辨率，预览使用缩小后的副本。"""

    maskChanged = pyqtSignal()
    brushSizeChanged = pyqtSignal(int)

    def __init__(self, source: Image.Image, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.source = source
        self.source_size = source.size
        scale = min(1.0, PREVIEW_MAX_SIDE / max(1, max(source.size)))
        self.preview_size = (
            max(1, round(source.width * scale)),
            max(1, round(source.height * scale)),
        )
        self.full_mask = Image.new("L", source.size, 0)
        self.preview_mask = Image.new("L", self.preview_size, 0)
        self.preview_image = QImage()
        self.brush_size = 48
        self.erase = False
        self._last_point: tuple[float, float] | None = None
        self._drawing = False
        self._hover_point: QPointF | None = None
        self.setMouseTracking(True)
        self.setMinimumSize(640, 480)
        self.setSizePolicy(QSizePolicy.Policy.Expanding, QSizePolicy.Policy.Expanding)
        self.setFocusPolicy(Qt.FocusPolicy.StrongFocus)

    def set_preview_image(self, image: QImage) -> None:
        self.preview_image = image
        self.update()

    def set_brush(self, size: int, erase: bool) -> None:
        self.brush_size = max(1, min(MAX_BRUSH_SIZE, int(size)))
        self.erase = erase
        self.update()

    def clear_mask(self) -> None:
        self.full_mask = Image.new("L", self.source_size, 0)
        self.preview_mask = Image.new("L", self.preview_size, 0)
        self._last_point = None
        self._drawing = False
        self.maskChanged.emit()
        self.update()

    def sizeHint(self) -> QSize:  # noqa: N802
        return QSize(860, 640)

    def _image_rect(self) -> QRectF:
        if self.preview_size[0] <= 0 or self.preview_size[1] <= 0:
            return QRectF()
        margin = 12.0
        available_width = max(1.0, self.width() - margin * 2)
        available_height = max(1.0, self.height() - margin * 2)
        scale = min(
            available_width / self.preview_size[0],
            available_height / self.preview_size[1],
        )
        width = self.preview_size[0] * scale
        height = self.preview_size[1] * scale
        left = (self.width() - width) / 2.0
        top = (self.height() - height) / 2.0
        return QRectF(left, top, width, height)

    def _source_point(self, pos: QPointF) -> tuple[float, float] | None:
        rect = self._image_rect()
        if rect.isEmpty() or not rect.contains(pos):
            return None
        fx = (pos.x() - rect.left()) / rect.width()
        fy = (pos.y() - rect.top()) / rect.height()
        fx = min(1.0, max(0.0, fx))
        fy = min(1.0, max(0.0, fy))
        return (
            fx * max(0, self.source_size[0] - 1),
            fy * max(0, self.source_size[1] - 1),
        )

    def _paint_segment(
        self,
        start: tuple[float, float],
        end: tuple[float, float],
    ) -> None:
        value = 0 if self.erase else 255
        for mask, scale in (
            (self.full_mask, 1.0),
            (
                self.preview_mask,
                self.preview_mask.width / max(1, self.source_size[0]),
            ),
        ):
            draw = ImageDraw.Draw(mask)
            radius = max(0.5, self.brush_size * scale / 2.0)
            width = max(1, round(radius * 2.0))
            p0 = (start[0] * scale, start[1] * scale)
            p1 = (end[0] * scale, end[1] * scale)
            draw.line([p0, p1], fill=value, width=width)
            for point in (p0, p1):
                draw.ellipse(
                    (
                        point[0] - radius,
                        point[1] - radius,
                        point[0] + radius,
                        point[1] + radius,
                    ),
                    fill=value,
                )
        self.maskChanged.emit()
        self.update()

    def mousePressEvent(self, event) -> None:  # noqa: N802
        if event.button() != Qt.MouseButton.LeftButton:
            return super().mousePressEvent(event)
        point = self._source_point(event.position())
        if point is None:
            return
        self._drawing = True
        self._last_point = point
        self._hover_point = event.position()
        self._paint_segment(point, point)
        event.accept()

    def mouseMoveEvent(self, event) -> None:  # noqa: N802
        self._hover_point = event.position()
        if self._drawing and self._last_point is not None:
            point = self._source_point(event.position())
            if point is not None:
                self._paint_segment(self._last_point, point)
                self._last_point = point
        self.update()
        event.accept()

    def mouseReleaseEvent(self, event) -> None:  # noqa: N802
        if event.button() == Qt.MouseButton.LeftButton:
            self._drawing = False
            self._last_point = None
            event.accept()
            return
        super().mouseReleaseEvent(event)

    def leaveEvent(self, event) -> None:  # noqa: N802
        self._hover_point = None
        self.update()
        super().leaveEvent(event)

    def wheelEvent(self, event) -> None:  # noqa: N802
        # 滚轮调整笔刷大小，方便快速修改。
        step = 4 if event.angleDelta().y() > 0 else -4
        self.brush_size = max(1, min(MAX_BRUSH_SIZE, self.brush_size + step))
        self.brushSizeChanged.emit(self.brush_size)
        event.accept()

    def _draw_checkerboard(self, painter: QPainter, rect: QRectF) -> None:
        tile = getattr(self, "_checker_tile", None)
        if tile is None:
            tile = QPixmap(24, 24)
            tile.fill(QColor("#232622"))
            tile_painter = QPainter(tile)
            light = QColor("#2d312c")
            tile_painter.fillRect(0, 0, 12, 12, light)
            tile_painter.fillRect(12, 12, 12, 12, light)
            tile_painter.end()
            self._checker_tile = tile
        painter.fillRect(rect, QBrush(tile))

    def paintEvent(self, event) -> None:  # noqa: N802
        painter = QPainter(self)
        painter.fillRect(self.rect(), QColor("#181a17"))
        rect = self._image_rect()
        if rect.isEmpty():
            return
        self._draw_checkerboard(painter, rect)
        if not self.preview_image.isNull():
            painter.drawImage(rect, self.preview_image)
        painter.setPen(QPen(QColor("#4a4438"), 1))
        painter.drawRect(rect)

        if self._hover_point is not None and rect.contains(self._hover_point):
            cursor_radius = max(
                2.0,
                self.brush_size
                * rect.width()
                / max(1, self.source_size[0])
                / 2.0,
            )
            pen_color = QColor("#ffd58a") if not self.erase else QColor("#8fc7ff")
            painter.setPen(QPen(pen_color, 1.5))
            painter.setBrush(Qt.BrushStyle.NoBrush)
            painter.drawEllipse(self._hover_point, cursor_radius, cursor_radius)


class CutoutDialog(QDialog):
    """应用级模态的抠图弹窗。"""

    def __init__(
        self,
        parent: QWidget | None,
        *,
        source_pixmap: QPixmap | None,
        source_path: Path | None = None,
        display_name: str = "",
    ) -> None:
        super().__init__(parent)
        self.setWindowTitle("抠图工具")
        self.setModal(True)
        self.setWindowModality(Qt.WindowModality.ApplicationModal)
        self.setMinimumSize(1100, 700)
        self.resize(1360, 860)
        self.source_path = Path(source_path) if source_path else None
        self._display_name = display_name or (
            self.source_path.name if self.source_path else "当前图片"
        )
        self._updating = False
        self.selection_color = QColor(DEFAULT_SELECTION_COLOR)

        self._missing = source_pixmap is None or source_pixmap.isNull()
        self._source = (
            Image.new("RGBA", (1, 1), (0, 0, 0, 0))
            if self._missing
            else qimage_to_pil(source_pixmap.toImage())
        )
        self._preview_source = self._resize_preview(self._source)
        self._preview_luma = self._preview_source.convert("L")
        self._source_luma = self._source.convert("L")
        self._preview_factor = Image.new("L", self._preview_source.size, 255)

        heading = QLabel("抠图")
        heading.setStyleSheet("font-size:20px; font-weight:bold; color:#f0d9a8;")
        subtitle = QLabel(
            f"{self._display_name} · 在图片上涂画选区，选区内的颜色按明度变为透明；"
            "不会改动原图，可另存为 PNG。"
        )
        subtitle.setWordWrap(True)
        subtitle.setStyleSheet("color:#c9bfa9;")

        self.canvas = CutoutCanvas(self._source, self)
        self.canvas.preview_size = self._preview_source.size
        self.canvas.set_preview_image(pil_to_qimage(self._preview_source))
        self.canvas.maskChanged.connect(self._on_mask_changed)

        self.brush_button = QPushButton("画笔")
        self.eraser_button = QPushButton("橡皮")
        self.brush_button.setCheckable(True)
        self.eraser_button.setCheckable(True)
        self.brush_button.setChecked(True)
        self.eraser_button.setChecked(False)
        self.brush_button.setObjectName("cutoutToolButton")
        self.eraser_button.setObjectName("cutoutToolButton")
        tool_group = QButtonGroup(self)
        tool_group.setExclusive(True)
        tool_group.addButton(self.brush_button)
        tool_group.addButton(self.eraser_button)
        self.brush_button.clicked.connect(lambda: self._set_tool(False))
        self.eraser_button.clicked.connect(lambda: self._set_tool(True))

        self.brush_size_spin = QSpinBox()
        self.brush_size_spin.setRange(1, MAX_BRUSH_SIZE)
        self.brush_size_spin.setSingleStep(2)
        self.brush_size_spin.setValue(48)
        self.brush_size_spin.setSuffix(" px")
        self.brush_size_spin.setToolTip("笔刷直径，按原图像素计算；画布上滚轮也可调整")
        self.brush_size_spin.valueChanged.connect(self._on_tool_changed)
        self.canvas.brushSizeChanged.connect(self.brush_size_spin.setValue)

        self.color_button = QPushButton("选区颜色")
        self.color_button.setToolTip("所有选区统一用这个颜色显示；只影响选区显示，不影响抠图结果")
        self.color_button.clicked.connect(self._choose_color)

        self.preview_check = QCheckBox("预览抠图结果")
        self.preview_check.setToolTip("不勾选时显示选区颜色；勾选后显示抠图后的透明效果")
        self.preview_check.toggled.connect(self._update_preview)

        self.low_spin = QDoubleSpinBox()
        self.high_spin = QDoubleSpinBox()
        for spin in (self.low_spin, self.high_spin):
            spin.setRange(0.0, 100.0)
            spin.setDecimals(0)
            spin.setSuffix(" %")
            spin.setSingleStep(1)
            spin.setKeyboardTracking(False)
            spin.setAlignment(Qt.AlignmentFlag.AlignRight)
        self.low_spin.setRange(0.0, 99.0)
        self.high_spin.setRange(1.0, 100.0)
        self.low_spin.setValue(0.0)
        self.high_spin.setValue(100.0)
        self.low_spin.setToolTip("亮度不高于此值的区域保持不透明（黑色）")
        self.high_spin.setToolTip("亮度不低于此值的区域完全透明（白色）")
        self.low_spin.valueChanged.connect(self._on_threshold_changed)
        self.high_spin.valueChanged.connect(self._on_threshold_changed)

        self.alpha_spin = QDoubleSpinBox()
        self.alpha_spin.setRange(0.0, 100.0)
        self.alpha_spin.setDecimals(0)
        self.alpha_spin.setSuffix(" %")
        self.alpha_spin.setSingleStep(1)
        self.alpha_spin.setKeyboardTracking(False)
        self.alpha_spin.setAlignment(Qt.AlignmentFlag.AlignRight)
        self.alpha_spin.setValue(0.0)
        self.alpha_spin.setToolTip(
            "计算出的不透明度低于此值的像素直接变为全透明；0% 表示不启用"
        )
        self.alpha_spin.valueChanged.connect(self._on_threshold_changed)

        self._sync_color_button()

        settings_group = QGroupBox("明度与透明度")
        settings_layout = QGridLayout(settings_group)
        settings_layout.setHorizontalSpacing(8)
        settings_layout.setVerticalSpacing(6)
        settings_layout.addWidget(QLabel("明度下限（黑→不透明）"), 0, 0)
        settings_layout.addWidget(self.low_spin, 0, 1)
        settings_layout.addWidget(QLabel("明度上限（白→透明）"), 1, 0)
        settings_layout.addWidget(self.high_spin, 1, 1)
        settings_layout.addWidget(QLabel("透明度阈值"), 2, 0)
        settings_layout.addWidget(self.alpha_spin, 2, 1)
        threshold_hint = QLabel(
            "明度低于下限 → 不透明；高于上限 → 全透明；中间按明度线性过渡。\n"
            "透明度阈值：不透明度低于该值时直接变透明（默认 0% 不启用）。"
        )
        threshold_hint.setWordWrap(True)
        threshold_hint.setStyleSheet("color:#9c9384;")
        settings_layout.addWidget(threshold_hint, 3, 0, 1, 2)

        brush_group = QGroupBox("操作提示")
        brush_layout = QVBoxLayout(brush_group)
        brush_hint = QLabel(
            "左键涂画选区；橡皮擦掉选区。滚轮可快速调笔刷大小。\n"
            "选区外的图片保持原样，只处理选区范围内的透明度。"
        )
        brush_hint.setWordWrap(True)
        brush_hint.setStyleSheet("color:#9c9384;")
        brush_layout.addWidget(brush_hint)

        self.status_label = QLabel("")
        self.status_label.setWordWrap(True)
        self.status_label.setStyleSheet("color:#b9d3a4;")

        self.clear_button = QPushButton("清空选区")
        self.clear_button.clicked.connect(self.canvas.clear_mask)
        self.reset_button = QPushButton("阈值恢复默认")
        self.reset_button.clicked.connect(self._on_reset)
        self.save_button = QPushButton("保存 PNG...")
        self.save_button.clicked.connect(self._on_save)
        self.close_button = QPushButton("关闭")
        self.close_button.setAutoDefault(False)
        self.close_button.clicked.connect(self.accept)

        main_row = QHBoxLayout()
        main_row.setSpacing(14)
        preview_frame = QFrame()
        preview_frame.setObjectName("cutoutPreviewFrame")
        preview_layout = QVBoxLayout(preview_frame)
        preview_layout.setContentsMargins(8, 8, 8, 8)
        preview_layout.addWidget(self.canvas, 1)
        main_row.addWidget(preview_frame, 1)

        right = QWidget()
        right_layout = QVBoxLayout(right)
        right_layout.setContentsMargins(0, 0, 0, 0)
        right_layout.addWidget(brush_group)
        right_layout.addWidget(settings_group)
        right_layout.addWidget(self.status_label)
        right_layout.addStretch(1)
        right.setMinimumWidth(320)
        right.setMaximumWidth(380)
        main_row.addWidget(right, 0)

        tools_row = QHBoxLayout()
        tools_row.addWidget(self.brush_button)
        tools_row.addWidget(self.eraser_button)
        tools_row.addWidget(QLabel("笔刷大小"))
        tools_row.addWidget(self.brush_size_spin)
        tools_row.addWidget(self.color_button)
        tools_row.addWidget(self.preview_check)
        tools_row.addStretch(1)

        buttons = QHBoxLayout()
        buttons.addWidget(self.clear_button)
        buttons.addWidget(self.reset_button)
        buttons.addStretch(1)
        buttons.addWidget(self.save_button)
        buttons.addWidget(self.close_button)

        root = QVBoxLayout(self)
        root.setContentsMargins(18, 16, 18, 16)
        root.setSpacing(10)
        root.addWidget(heading)
        root.addWidget(subtitle)
        root.addLayout(tools_row)
        root.addLayout(main_row, 1)
        root.addLayout(buttons)

        self.setStyleSheet(
            """
            QPushButton#cutoutToolButton {
                padding: 7px 18px;
                border: 1px solid #4a4338;
                border-radius: 4px;
                background: #2b2a26;
                color: #d8cfbe;
            }
            QPushButton#cutoutToolButton:checked {
                background: #5a4928;
                border-color: #d8b36a;
                color: #fff2d2;
            }
            QFrame#cutoutPreviewFrame {
                background: #1f201d;
                border: 1px solid #3d3a33;
                border-radius: 4px;
            }
            """
        )

        if self._missing:
            for widget in (
                self.brush_button,
                self.eraser_button,
                self.brush_size_spin,
                self.color_button,
                self.preview_check,
                self.low_spin,
                self.high_spin,
                self.alpha_spin,
                self.clear_button,
                self.reset_button,
                self.save_button,
            ):
                widget.setEnabled(False)
            self.status_label.setText("找不到图片，无法抠图。")

        escape = QShortcut(QKeySequence(Qt.Key.Key_Escape), self)
        escape.setContext(Qt.ShortcutContext.WindowShortcut)
        escape.activated.connect(self.reject)

        self._set_tool(False)
        self._on_threshold_changed()

    @staticmethod
    def _resize_preview(source: Image.Image) -> Image.Image:
        scale = min(1.0, PREVIEW_MAX_SIDE / max(1, max(source.size)))
        size = (
            max(1, round(source.width * scale)),
            max(1, round(source.height * scale)),
        )
        if size == source.size:
            return source.copy()
        return source.resize(size, Image.Resampling.LANCZOS)

    def _lut(self) -> list[int]:
        low = self.low_spin.value() / 100.0
        high = self.high_spin.value() / 100.0
        if high <= low:
            high = min(1.0, low + 0.01)
        cutoff = self.alpha_spin.value() / 100.0
        values: list[int] = []
        for lum in range(256):
            normalized = lum / 255.0
            if normalized <= low:
                factor = 1.0
            elif normalized >= high:
                factor = 0.0
            else:
                factor = (high - normalized) / max(1e-6, high - low)
            if factor < cutoff:
                factor = 0.0
            values.append(max(0, min(255, round(factor * 255.0))))
        return values

    def _compute_alpha(
        self,
        source_alpha: Image.Image,
        luma: Image.Image,
        mask: Image.Image,
    ) -> Image.Image:
        factor = luma.point(self._lut())
        # 选区外保持原 alpha；选区内 alpha = 原 alpha * factor。
        combined = ImageChops.add(
            ImageChops.invert(mask),
            ImageChops.multiply(factor, mask),
        )
        return ImageChops.multiply(source_alpha, combined)

    def _selection_overlay(self) -> Image.Image:
        alpha = self.canvas.preview_mask.point(
            lambda value: int(value * SELECTION_OVERLAY_ALPHA)
        )
        color = self.selection_color
        overlay = Image.new(
            "RGBA",
            self._preview_source.size,
            (color.red(), color.green(), color.blue(), 0),
        )
        overlay.putalpha(alpha)
        return Image.alpha_composite(self._preview_source, overlay)

    def _update_preview(self, *_args: object) -> None:
        if self._missing:
            return
        if self.preview_check.isChecked():
            alpha = self._compute_alpha(
                self._preview_source.getchannel("A"),
                self._preview_luma,
                self.canvas.preview_mask,
            )
            preview = self._preview_source.copy()
            preview.putalpha(alpha)
        else:
            preview = self._selection_overlay()
        self.canvas.set_preview_image(pil_to_qimage(preview))

    def _on_mask_changed(self) -> None:
        self._update_preview()

    def _on_threshold_changed(self, *_args: object) -> None:
        if self._updating:
            return
        self._updating = True
        try:
            low = self.low_spin.value()
            high = self.high_spin.value()
            if low >= high:
                if self.sender() is self.low_spin:
                    self.high_spin.setValue(min(100.0, low + 1.0))
                elif self.sender() is self.high_spin:
                    self.low_spin.setValue(max(0.0, high - 1.0))
                else:
                    self.high_spin.setValue(min(100.0, low + 1.0))
        finally:
            self._updating = False
        self._update_preview()

    def _on_tool_changed(self, *_args: object) -> None:
        self.canvas.set_brush(self.brush_size_spin.value(), self.eraser_button.isChecked())

    def _set_tool(self, erase: bool) -> None:
        self.brush_button.setChecked(not erase)
        self.eraser_button.setChecked(erase)
        self._on_tool_changed()

    def _choose_color(self) -> None:
        color = QColorDialog.getColor(
            self.selection_color,
            self,
            "选择选区显示颜色",
        )
        if not color.isValid():
            return
        self.selection_color = color
        self._sync_color_button()
        self._update_preview()

    def _sync_color_button(self) -> None:
        color = self.selection_color
        luminance = 0.299 * color.red() + 0.587 * color.green() + 0.114 * color.blue()
        text_color = "#121212" if luminance > 150 else "#f5f0e6"
        self.color_button.setStyleSheet(
            f"background:{color.name()}; color:{text_color}; border:1px solid #4a4338;"
            " border-radius:4px; padding:6px 12px;"
        )

    def _on_reset(self) -> None:
        self._updating = True
        try:
            self.low_spin.setValue(0.0)
            self.high_spin.setValue(100.0)
            self.alpha_spin.setValue(0.0)
        finally:
            self._updating = False
        self._update_preview()

    def render_result(self) -> Image.Image:
        """返回整张原图分辨率、应用选区与阈值后的 RGBA 结果。"""
        if self._missing:
            return Image.new("RGBA", (1, 1), (0, 0, 0, 0))
        alpha = self._compute_alpha(
            self._source.getchannel("A"),
            self._source_luma,
            self.canvas.full_mask,
        )
        result = self._source.copy()
        result.putalpha(alpha)
        return result

    def default_save_path(self) -> Path:
        if self.source_path is not None:
            return self.source_path.with_name(f"{self.source_path.stem}_cutout.png")
        return Path.cwd() / "cutout.png"

    def save_cutout(self, path: str | Path) -> Path:
        target = Path(path)
        if target.suffix.lower() != ".png":
            target = target.with_suffix(".png")
        target.parent.mkdir(parents=True, exist_ok=True)
        self.render_result().save(target, format="PNG")
        self.status_label.setText(f"已保存：{target}")
        return target

    def _on_save(self) -> None:
        if self._missing:
            return
        path, _selected = QFileDialog.getSaveFileName(
            self,
            "保存抠图 PNG",
            str(self.default_save_path()),
            "PNG 图片 (*.png)",
        )
        if not path:
            return
        try:
            saved = self.save_cutout(path)
        except OSError as exc:
            QMessageBox.warning(self, "保存失败", f"保存 PNG 失败：\n{exc}")
            return
        QMessageBox.information(self, "抠图已保存", f"已保存到：\n{saved}")

    def sizeHint(self) -> QSize:  # noqa: N802
        return QSize(1360, 860)
