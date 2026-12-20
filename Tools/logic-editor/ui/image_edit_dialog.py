"""视觉小说专用图片编辑弹窗。

裁剪、位置和缩放是视觉小说所有帧共用的全局设置，不修改原始图片文件。
弹窗打开后为应用级模态，关闭前不能操作原窗口。
"""

from __future__ import annotations

from pathlib import Path

from PyQt6.QtCore import QPointF, QRectF, QSize, Qt, pyqtSignal
from PyQt6.QtGui import (
    QColor,
    QKeySequence,
    QPainter,
    QPen,
    QPixmap,
    QShortcut,
)
from PyQt6.QtWidgets import (
    QButtonGroup,
    QDialog,
    QDoubleSpinBox,
    QFrame,
    QGridLayout,
    QGroupBox,
    QHBoxLayout,
    QLabel,
    QPushButton,
    QSizePolicy,
    QVBoxLayout,
    QWidget,
)

from schema import VisualNovelImageProfile
from ui.cutout_dialog import CutoutDialog

CANVAS_WIDTH = 1920.0
CANVAS_HEIGHT = 1080.0
PORTRAIT_HEIGHT = 940.0
PORTRAIT_PREFAB_SCALE = 1.34
ILLUSTRATION_HEIGHT = 620.0
MIN_CROP_VISIBLE = 0.02
# 裁剪框最多可向外扩出原图尺寸的 200%，对应 crop_* 的下限 -2.0。
MAX_CROP_EXTEND = 2.0

HANDLE_CURSORS = {
    "tl": Qt.CursorShape.SizeFDiagCursor,
    "br": Qt.CursorShape.SizeFDiagCursor,
    "tr": Qt.CursorShape.SizeBDiagCursor,
    "bl": Qt.CursorShape.SizeBDiagCursor,
    "left": Qt.CursorShape.SizeHorCursor,
    "right": Qt.CursorShape.SizeHorCursor,
    "top": Qt.CursorShape.SizeVerCursor,
    "bottom": Qt.CursorShape.SizeVerCursor,
    "move": Qt.CursorShape.SizeAllCursor,
}


class ImageEditCanvas(QWidget):
    """左侧编辑画布：裁剪模式显示原图，位置模式显示游戏画面中的效果。"""

    valuesChanged = pyqtSignal()

    def __init__(
        self,
        pixmap: QPixmap | None,
        desk_pixmap: QPixmap | None,
        slot: str,
        profile: VisualNovelImageProfile | None,
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self.pixmap = pixmap if pixmap is not None else QPixmap()
        self.desk_pixmap = desk_pixmap
        self.slot = slot
        self.mode = "crop"

        self.crop_left = profile.crop_left if profile is not None else 0.0
        self.crop_top = profile.crop_top if profile is not None else 0.0
        self.crop_right = profile.crop_right if profile is not None else 0.0
        self.crop_bottom = profile.crop_bottom if profile is not None else 0.0
        self.anchor_x = profile.anchor_x if profile is not None else 0.0
        self.anchor_y = profile.anchor_y if profile is not None else 0.0
        self.scale = profile.scale if profile is not None else 1.0

        self._active_handle: str | None = None
        self._drag_start = QPointF()
        self._drag_start_crop: tuple[float, float, float, float] = (0, 0, 0, 0)
        self._drag_start_anchor = (0.0, 0.0)
        # 拖动裁剪窗时冻结预览缩放，松手后再重新适配窗口。
        self._drag_image_rect: QRectF | None = None

        self.setMinimumSize(600, 480)
        self.setSizePolicy(QSizePolicy.Policy.Expanding, QSizePolicy.Policy.Expanding)
        self.setMouseTracking(True)

    # -- 数值接口 -----------------------------------------------------------
    def set_values(
        self,
        crop_left: float,
        crop_top: float,
        crop_right: float,
        crop_bottom: float,
        anchor_x: float,
        anchor_y: float,
        scale: float,
    ) -> None:
        self.crop_left = max(-MAX_CROP_EXTEND, min(0.999, float(crop_left)))
        self.crop_top = max(-MAX_CROP_EXTEND, min(0.999, float(crop_top)))
        self.crop_right = max(-MAX_CROP_EXTEND, min(0.999, float(crop_right)))
        self.crop_bottom = max(-MAX_CROP_EXTEND, min(0.999, float(crop_bottom)))
        self.anchor_x = float(anchor_x)
        self.anchor_y = float(anchor_y)
        self.scale = float(scale)
        self.update()

    def set_mode(self, mode: str) -> None:
        self.mode = mode if mode in ("crop", "place") else "crop"
        self._active_handle = None
        self._drag_image_rect = None
        self.setCursor(Qt.CursorShape.ArrowCursor)
        self.update()

    def values(self) -> tuple[float, float, float, float, float, float, float]:
        return (
            self.crop_left,
            self.crop_top,
            self.crop_right,
            self.crop_bottom,
            self.anchor_x,
            self.anchor_y,
            self.scale,
        )

    # -- 几何计算 -----------------------------------------------------------
    def _crop_source_rect(self) -> QRectF:
        """裁剪框在原图像素坐标中的范围；负裁剪会超出原图边界。"""
        if self.pixmap.isNull() or self.pixmap.width() <= 0 or self.pixmap.height() <= 0:
            return QRectF()
        width = float(self.pixmap.width())
        height = float(self.pixmap.height())
        return QRectF(
            width * self.crop_left,
            height * self.crop_top,
            width * (1.0 - self.crop_left - self.crop_right),
            height * (1.0 - self.crop_top - self.crop_bottom),
        )

    def _visible_source_rect(self) -> QRectF:
        """原图里真正可见的源矩形（负裁剪不参与源图范围）。"""
        if self.pixmap.isNull():
            return QRectF()
        left = max(0.0, self.crop_left)
        right = max(0.0, self.crop_right)
        top = max(0.0, self.crop_top)
        bottom = max(0.0, self.crop_bottom)
        if left + right >= 1.0 or top + bottom >= 1.0:
            return QRectF()
        return QRectF(
            self.pixmap.width() * left,
            self.pixmap.height() * top,
            self.pixmap.width() * (1.0 - left - right),
            self.pixmap.height() * (1.0 - top - bottom),
        )

    def _image_rect(self) -> QRectF:
        """裁剪模式下原图在窗口中的显示区域。

        视图会同时容纳原图和裁剪框，裁剪框拉出原图时自动缩小以显示完整空位。
        """
        if self.pixmap.isNull() or self.pixmap.width() <= 0 or self.pixmap.height() <= 0:
            return QRectF()
        width = float(self.pixmap.width())
        height = float(self.pixmap.height())
        bounds = QRectF(0.0, 0.0, width, height)
        crop = self._crop_source_rect()
        if crop.width() > 0.0 and crop.height() > 0.0:
            bounds = bounds.united(crop)
        available_w = max(80.0, self.width() - 64.0)
        available_h = max(80.0, self.height() - 64.0)
        factor = min(
            available_w / max(1.0, bounds.width()),
            available_h / max(1.0, bounds.height()),
        )
        left = (self.width() - bounds.width() * factor) / 2.0 - bounds.x() * factor
        top = (self.height() - bounds.height() * factor) / 2.0 - bounds.y() * factor
        return QRectF(left, top, width * factor, height * factor)

    def _display_image_rect(self) -> QRectF:
        if self._drag_image_rect is not None:
            return self._drag_image_rect
        return self._image_rect()

    def _crop_display_rect(self) -> QRectF:
        image = self._display_image_rect()
        crop = self._crop_source_rect()
        if (
            image.isEmpty()
            or crop.isEmpty()
            or crop.width() <= 0.0
            or crop.height() <= 0.0
            or self.pixmap.width() <= 0
        ):
            return QRectF()
        factor = image.width() / self.pixmap.width()
        return QRectF(
            image.left() + crop.left() * factor,
            image.top() + crop.top() * factor,
            crop.width() * factor,
            crop.height() * factor,
        )

    def _stage_rect(self) -> QRectF:
        """位置模式下 16:9 游戏画面的显示区域。"""
        available_w = max(120.0, self.width() - 56.0)
        available_h = max(120.0, self.height() - 56.0)
        width = min(available_w, available_h * CANVAS_WIDTH / CANVAS_HEIGHT)
        height = width * CANVAS_HEIGHT / CANVAS_WIDTH
        return QRectF(
            (self.width() - width) / 2.0,
            (self.height() - height) / 2.0,
            width,
            height,
        )

    def _placed_geometry(self, stage: QRectF) -> tuple[QRectF, QRectF]:
        """返回 (裁剪框/画布矩形, 图片内容矩形)，均为画布像素。

        内容尺寸只由可见源图和缩放决定；负裁剪只会扩大透明画布，
        不会把图片内容拉伸，因此添加空位时图片保持原大小。
        """
        if (
            self.pixmap.isNull()
            or self.crop_left + self.crop_right >= 1.0
            or self.crop_top + self.crop_bottom >= 1.0
        ):
            return QRectF(), QRectF()
        source = self._visible_source_rect()
        if source.width() <= 0.0 or source.height() <= 0.0:
            return QRectF(), QRectF()
        aspect = source.width() / source.height()
        factor = stage.width() / CANVAS_WIDTH
        if self.slot in ("left", "right"):
            content_h = PORTRAIT_HEIGHT * PORTRAIT_PREFAB_SCALE * self.scale * factor
        else:
            content_h = ILLUSTRATION_HEIGHT * self.scale * factor
        content_w = content_h * aspect

        display_per_source = content_h / source.height()
        pad_l = max(0.0, -self.crop_left) * self.pixmap.width() * display_per_source
        pad_r = max(0.0, -self.crop_right) * self.pixmap.width() * display_per_source
        pad_t = max(0.0, -self.crop_top) * self.pixmap.height() * display_per_source
        pad_b = max(0.0, -self.crop_bottom) * self.pixmap.height() * display_per_source
        box_w = content_w + pad_l + pad_r
        box_h = content_h + pad_t + pad_b

        if self.slot == "left":
            box_left = stage.left() + (-30.0 + self.anchor_x) * factor
            bottom = stage.bottom() + 10.0 * factor - self.anchor_y * factor
            box_top = bottom - box_h
        elif self.slot == "right":
            box_right = stage.right() + 30.0 * factor + self.anchor_x * factor
            box_left = box_right - box_w
            bottom = stage.bottom() + 10.0 * factor - self.anchor_y * factor
            box_top = bottom - box_h
        else:
            center_x = stage.center().x() + self.anchor_x * factor
            center_y = stage.center().y() - self.anchor_y * factor
            box_left = center_x - box_w / 2.0
            box_top = center_y - box_h / 2.0

        box = QRectF(box_left, box_top, box_w, box_h)
        content = QRectF(box_left + pad_l, box_top + pad_t, content_w, content_h)
        return box, content

    def _placed_rect(self, stage: QRectF) -> QRectF:
        """当前图片裁剪框（含透明空位）在画布上的矩形。"""
        return self._placed_geometry(stage)[0]

    def _handle_points(self, rect: QRectF) -> dict[str, QPointF]:
        mx = rect.center().x()
        my = rect.center().y()
        return {
            "tl": QPointF(rect.left(), rect.top()),
            "tr": QPointF(rect.right(), rect.top()),
            "bl": QPointF(rect.left(), rect.bottom()),
            "br": QPointF(rect.right(), rect.bottom()),
            "left": QPointF(rect.left(), my),
            "right": QPointF(rect.right(), my),
            "top": QPointF(mx, rect.top()),
            "bottom": QPointF(mx, rect.bottom()),
        }

    def _hit_handle(self, pos: QPointF) -> str | None:
        crop = self._crop_display_rect()
        if crop.isEmpty():
            return None
        nearest: tuple[float, str] | None = None
        for name, point in self._handle_points(crop).items():
            distance = (point.x() - pos.x()) ** 2 + (point.y() - pos.y()) ** 2
            if distance <= 14.0**2 and (nearest is None or distance < nearest[0]):
                nearest = (distance, name)
        if nearest is not None:
            return nearest[1]
        if crop.contains(pos):
            return "move"
        return None

    # -- 绘制 ---------------------------------------------------------------
    def paintEvent(self, event) -> None:  # noqa: N802 (Qt naming)
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing, True)
        painter.setRenderHint(QPainter.RenderHint.SmoothPixmapTransform, True)
        painter.fillRect(self.rect(), QColor("#1f201d"))

        if self.pixmap.isNull():
            painter.setPen(QColor("#bcb3a2"))
            painter.drawText(
                self.rect(),
                Qt.AlignmentFlag.AlignCenter,
                "项目里找不到这张图片，无法预览或编辑。",
            )
            return

        if self.mode == "crop":
            self._paint_crop_mode(painter)
        else:
            self._paint_place_mode(painter)

    @staticmethod
    def _paint_checkerboard(painter: QPainter, rect: QRectF) -> None:
        """在裁剪框内绘制棋盘格，空位（裁剪框超出原图的部分）表示透明。"""
        visible = rect.intersected(QRectF(painter.device().rect()))
        if visible.isEmpty():
            return
        painter.save()
        painter.setClipRect(visible)
        painter.fillRect(visible, QColor("#34332f"))
        light = QColor("#474540")
        tile = 14.0
        start_x = int(visible.left() // tile) - 1
        end_x = int(visible.right() // tile) + 1
        start_y = int(visible.top() // tile) - 1
        end_y = int(visible.bottom() // tile) + 1
        for row in range(start_y, end_y + 1):
            for column in range(start_x, end_x + 1):
                if (row + column) % 2 == 0:
                    painter.fillRect(
                        QRectF(column * tile, row * tile, tile, tile), light
                    )
        painter.restore()

    def _paint_crop_mode(self, painter: QPainter) -> None:
        crop = self._crop_display_rect()
        image = self._display_image_rect()
        # 先在裁剪框内画透明棋盘格，再叠原图；裁剪框超出原图的部分就会显示为空位。
        if not crop.isEmpty():
            self._paint_checkerboard(painter, crop)
        painter.drawPixmap(image, self.pixmap, QRectF(self.pixmap.rect()))

        shade = QColor(0, 0, 0, 150)
        widget_rect = QRectF(0.0, 0.0, float(self.width()), float(self.height()))
        visible_crop = crop.intersected(widget_rect)
        if visible_crop.isEmpty():
            painter.fillRect(widget_rect, shade)
        else:
            painter.fillRect(
                QRectF(0.0, 0.0, float(self.width()), max(0.0, visible_crop.top())),
                shade,
            )
            painter.fillRect(
                QRectF(
                    0.0,
                    visible_crop.bottom(),
                    float(self.width()),
                    max(0.0, self.height() - visible_crop.bottom()),
                ),
                shade,
            )
            painter.fillRect(
                QRectF(
                    0.0,
                    visible_crop.top(),
                    max(0.0, visible_crop.left()),
                    visible_crop.height(),
                ),
                shade,
            )
            painter.fillRect(
                QRectF(
                    visible_crop.right(),
                    visible_crop.top(),
                    max(0.0, self.width() - visible_crop.right()),
                    visible_crop.height(),
                ),
                shade,
            )

        if crop.width() <= 0.0 or crop.height() <= 0.0:
            return
        grid_pen = QPen(QColor(255, 255, 255, 70))
        grid_pen.setWidthF(1.0)
        painter.setPen(grid_pen)
        for fraction in (1.0 / 3.0, 2.0 / 3.0):
            x = crop.left() + crop.width() * fraction
            y = crop.top() + crop.height() * fraction
            painter.drawLine(QPointF(x, crop.top()), QPointF(x, crop.bottom()))
            painter.drawLine(QPointF(crop.left(), y), QPointF(crop.right(), y))

        border_pen = QPen(QColor("#e8c37a"))
        border_pen.setWidthF(2.0)
        painter.setPen(border_pen)
        painter.setBrush(Qt.BrushStyle.NoBrush)
        painter.drawRect(crop)

        painter.setBrush(QColor("#f4ddb0"))
        handle_size = 8.0
        for point in self._handle_points(crop).values():
            painter.drawRect(
                QRectF(
                    point.x() - handle_size / 2.0,
                    point.y() - handle_size / 2.0,
                    handle_size,
                    handle_size,
                )
            )

    def _paint_place_mode(self, painter: QPainter) -> None:
        stage = self._stage_rect()
        painter.fillRect(stage, QColor("#141512"))
        if self.desk_pixmap is not None and not self.desk_pixmap.isNull():
            painter.drawPixmap(stage, self.desk_pixmap, QRectF(self.desk_pixmap.rect()))

        box, content = self._placed_geometry(stage)
        source = self._visible_source_rect()
        painter.save()
        painter.setClipRect(stage)
        if not content.isEmpty() and not source.isEmpty():
            painter.drawPixmap(content, self.pixmap, source)
        if not box.isEmpty():
            outline = QPen(QColor(255, 255, 255, 110))
            outline.setStyle(Qt.PenStyle.DashLine)
            painter.setPen(outline)
            painter.setBrush(Qt.BrushStyle.NoBrush)
            painter.drawRect(box)
        painter.restore()

        painter.setPen(QPen(QColor(255, 255, 255, 80)))
        painter.setBrush(Qt.BrushStyle.NoBrush)
        painter.drawRect(stage)

    # -- 鼠标操作 -----------------------------------------------------------
    def mousePressEvent(self, event) -> None:  # noqa: N802
        if event.button() != Qt.MouseButton.LeftButton or self.pixmap.isNull():
            return
        pos = event.position()
        if self.mode == "crop":
            handle = self._hit_handle(pos)
            if handle is None:
                return
            self._active_handle = handle
            self._drag_start = pos
            self._drag_start_crop = (
                self.crop_left,
                self.crop_top,
                self.crop_right,
                self.crop_bottom,
            )
            self._drag_image_rect = self._image_rect()
            event.accept()
            return
        stage = self._stage_rect()
        placed = self._placed_rect(stage)
        if stage.contains(pos) and (placed.isEmpty() or placed.contains(pos)):
            self._active_handle = "place"
            self._drag_start = pos
            self._drag_start_anchor = (self.anchor_x, self.anchor_y)
            self.setCursor(Qt.CursorShape.ClosedHandCursor)
            event.accept()

    def mouseMoveEvent(self, event) -> None:  # noqa: N802
        pos = event.position()
        if self._active_handle is None:
            self._update_hover_cursor(pos)
            return
        if self.mode == "crop" and self.pixmap.width() > 0:
            image = self._display_image_rect()
            if image.isEmpty():
                return
            if self._active_handle == "move":
                dx = (pos.x() - self._drag_start.x()) / image.width()
                dy = (pos.y() - self._drag_start.y()) / image.height()
                start_l, start_t, start_r, start_b = self._drag_start_crop
                # 框尺寸保持不变，只整体平移；负裁剪允许把空位带到任意一侧。
                dx_min = max(-MAX_CROP_EXTEND - start_l, start_r - 0.999)
                dx_max = min(start_r + MAX_CROP_EXTEND, 0.999 - start_l)
                dy_min = max(-MAX_CROP_EXTEND - start_t, start_b - 0.999)
                dy_max = min(start_b + MAX_CROP_EXTEND, 0.999 - start_t)
                dx = max(dx_min, min(dx_max, dx))
                dy = max(dy_min, min(dy_max, dy))
                self.crop_left = round(start_l + dx, 4)
                self.crop_right = round(start_r - dx, 4)
                self.crop_top = round(start_t + dy, 4)
                self.crop_bottom = round(start_b - dy, 4)
            else:
                image_x = (pos.x() - image.left()) / image.width()
                image_y = (pos.y() - image.top()) / image.height()
                handle = self._active_handle
                if "left" in handle or handle in ("tl", "bl"):
                    new_left = min(
                        image_x,
                        1.0 - self.crop_right - MIN_CROP_VISIBLE,
                        0.999,
                    )
                    self.crop_left = round(max(-MAX_CROP_EXTEND, new_left), 4)
                if "right" in handle or handle in ("tr", "br"):
                    new_right = 1.0 - image_x
                    self.crop_right = round(
                        max(
                            -MAX_CROP_EXTEND,
                            min(
                                new_right,
                                1.0 - self.crop_left - MIN_CROP_VISIBLE,
                                0.999,
                            ),
                        ),
                        4,
                    )
                if "top" in handle or handle in ("tl", "tr"):
                    new_top = min(
                        image_y,
                        1.0 - self.crop_bottom - MIN_CROP_VISIBLE,
                        0.999,
                    )
                    self.crop_top = round(max(-MAX_CROP_EXTEND, new_top), 4)
                if "bottom" in handle or handle in ("bl", "br"):
                    new_bottom = 1.0 - image_y
                    self.crop_bottom = round(
                        max(
                            -MAX_CROP_EXTEND,
                            min(
                                new_bottom,
                                1.0 - self.crop_top - MIN_CROP_VISIBLE,
                                0.999,
                            ),
                        ),
                        4,
                    )
            self.update()
            self.valuesChanged.emit()
            event.accept()
            return
        if self.mode == "place" and self._active_handle == "place":
            stage = self._stage_rect()
            if stage.width() <= 0 or stage.height() <= 0:
                return
            dx = (pos.x() - self._drag_start.x()) * CANVAS_WIDTH / stage.width()
            dy = -(pos.y() - self._drag_start.y()) * CANVAS_HEIGHT / stage.height()
            self.anchor_x = round(self._drag_start_anchor[0] + dx, 1)
            self.anchor_y = round(self._drag_start_anchor[1] + dy, 1)
            self.update()
            self.valuesChanged.emit()
            event.accept()

    def mouseReleaseEvent(self, event) -> None:  # noqa: N802
        if event.button() == Qt.MouseButton.LeftButton:
            self._active_handle = None
            self._drag_image_rect = None
            self.update()
            self._update_hover_cursor(event.position())
            event.accept()

    def wheelEvent(self, event) -> None:  # noqa: N802
        if self.mode != "place" or self.pixmap.isNull():
            return
        steps = event.angleDelta().y() / 120.0
        if abs(steps) < 0.01:
            return
        self.scale = round(max(0.05, min(10.0, self.scale * (1.06**steps))), 4)
        self.update()
        self.valuesChanged.emit()
        event.accept()

    def _update_hover_cursor(self, pos: QPointF) -> None:
        if self.pixmap.isNull():
            return
        if self.mode == "crop":
            handle = self._hit_handle(pos)
            self.setCursor(
                HANDLE_CURSORS.get(handle, Qt.CursorShape.ArrowCursor)
                if handle is not None
                else Qt.CursorShape.ArrowCursor
            )
            return
        stage = self._stage_rect()
        placed = self._placed_rect(stage)
        if stage.contains(pos) and (placed.isEmpty() or placed.contains(pos)):
            self.setCursor(Qt.CursorShape.OpenHandCursor)
        else:
            self.setCursor(Qt.CursorShape.ArrowCursor)

    def sizeHint(self) -> QSize:  # noqa: N802
        return QSize(760, 640)


class ImageEditDialog(QDialog):
    """应用级模态的图片编辑窗口。"""

    def __init__(
        self,
        parent: QWidget | None,
        *,
        art_key: str,
        pixmap: QPixmap | None,
        profile: VisualNovelImageProfile | None,
        slot: str,
        desk_pixmap: QPixmap | None = None,
        source_path: Path | None = None,
    ) -> None:
        super().__init__(parent)
        self.art_key = art_key
        self.pixmap = pixmap if pixmap is not None else QPixmap()
        self.source_path = source_path
        self._missing = self.pixmap.isNull()
        self._updating = False

        self.setWindowTitle(f"图片编辑 — {art_key}")
        self.setModal(True)
        self.setWindowModality(Qt.WindowModality.ApplicationModal)
        self.setMinimumSize(1080, 680)
        self.resize(1280, 820)

        heading = QLabel("图片编辑")
        heading.setStyleSheet("font-size:20px; font-weight:bold; color:#f0d9a8;")
        subtitle = QLabel(
            f"{art_key} · 这里的修改只影响视觉小说中这张图片的显示（全局），不会改动原始图片文件。"
        )
        subtitle.setWordWrap(True)
        subtitle.setStyleSheet("color:#c9bfa9;")

        self.crop_mode_button = QPushButton("裁剪图片")
        self.place_mode_button = QPushButton("位置 / 缩放")
        self.crop_mode_button.setCheckable(True)
        self.place_mode_button.setCheckable(True)
        self.crop_mode_button.setChecked(True)
        self.crop_mode_button.setObjectName("imageToolButton")
        self.place_mode_button.setObjectName("imageToolButton")
        mode_group = QButtonGroup(self)
        mode_group.setExclusive(True)
        mode_group.addButton(self.crop_mode_button)
        mode_group.addButton(self.place_mode_button)
        self.crop_mode_button.clicked.connect(lambda: self._set_mode("crop"))
        self.place_mode_button.clicked.connect(lambda: self._set_mode("place"))
        self.crop_mode_button.setToolTip(
            "拖动裁剪框的边缘、角或框内；拖出原图可增加透明空位"
        )
        self.place_mode_button.setToolTip("查看图片在游戏画面中的效果，拖动移动、滚轮缩放")

        self.cutout_button = QPushButton("抠图...")
        self.cutout_button.setObjectName("imageToolButton")
        self.cutout_button.setToolTip(
            "打开抠图工具：用画笔/橡皮圈选，按明度生成透明区域，另存为 PNG，不修改原图"
        )

        self.canvas = ImageEditCanvas(
            self.pixmap,
            desk_pixmap,
            slot,
            profile,
            self,
        )

        self.crop_left_spin = self._make_spin(-200.0, 90.0, 1, " %")
        self.crop_top_spin = self._make_spin(-200.0, 90.0, 1, " %")
        self.crop_right_spin = self._make_spin(-200.0, 90.0, 1, " %")
        self.crop_bottom_spin = self._make_spin(-200.0, 90.0, 1, " %")
        self.anchor_x_spin = self._make_spin(-5000.0, 5000.0, 1, " px")
        self.anchor_y_spin = self._make_spin(-5000.0, 5000.0, 1, " px")
        self.scale_spin = self._make_spin(5.0, 1000.0, 0, " %")
        self._load_profile(profile)

        self.crop_left_spin.valueChanged.connect(self._on_spins_changed)
        self.crop_top_spin.valueChanged.connect(self._on_spins_changed)
        self.crop_right_spin.valueChanged.connect(self._on_spins_changed)
        self.crop_bottom_spin.valueChanged.connect(self._on_spins_changed)
        self.anchor_x_spin.valueChanged.connect(self._on_spins_changed)
        self.anchor_y_spin.valueChanged.connect(self._on_spins_changed)
        self.scale_spin.valueChanged.connect(self._on_spins_changed)
        self.canvas.valuesChanged.connect(self._on_canvas_changed)

        crop_group = QGroupBox("裁剪与空位（负数 = 向外扩出透明空位）")
        crop_grid = QGridLayout(crop_group)
        crop_grid.setHorizontalSpacing(8)
        crop_grid.setVerticalSpacing(6)
        crop_grid.addWidget(QLabel("左边"), 0, 0)
        crop_grid.addWidget(self.crop_left_spin, 0, 1)
        crop_grid.addWidget(QLabel("右边"), 0, 2)
        crop_grid.addWidget(self.crop_right_spin, 0, 3)
        crop_grid.addWidget(QLabel("上边"), 1, 0)
        crop_grid.addWidget(self.crop_top_spin, 1, 1)
        crop_grid.addWidget(QLabel("下边"), 1, 2)
        crop_grid.addWidget(self.crop_bottom_spin, 1, 3)
        crop_hint = QLabel(
            "正数 = 裁掉该边；负数 = 向外扩出空位。\n"
            "拖动框内可整体平移裁剪窗，图片大小不变；向外拖动边/角可增加空位。"
        )
        crop_hint.setWordWrap(True)
        crop_hint.setStyleSheet("color:#9c9384;")
        crop_grid.addWidget(crop_hint, 2, 0, 1, 4)

        position_group = QGroupBox("位置与缩放（视觉小说全局）")
        position_layout = QVBoxLayout(position_group)
        position_form = QGridLayout()
        position_form.setHorizontalSpacing(8)
        position_form.setVerticalSpacing(6)
        position_form.addWidget(QLabel("水平偏移 X"), 0, 0)
        position_form.addWidget(self.anchor_x_spin, 0, 1)
        position_form.addWidget(QLabel("垂直偏移 Y"), 1, 0)
        position_form.addWidget(self.anchor_y_spin, 1, 1)
        position_form.addWidget(QLabel("缩放比例"), 2, 0)
        position_form.addWidget(self.scale_spin, 2, 1)
        position_layout.addLayout(position_form)
        position_hint = QLabel("X 向右为正，Y 向上为正；100% 表示原图默认大小。")
        position_hint.setWordWrap(True)
        position_hint.setStyleSheet("color:#9c9384;")
        position_layout.addWidget(position_hint)

        self.summary_label = QLabel("")
        self.summary_label.setWordWrap(True)
        self.summary_label.setStyleSheet("color:#d8cfbe;")

        self.mode_hint = QLabel("")
        self.mode_hint.setWordWrap(True)
        self.mode_hint.setStyleSheet("color:#9c9384;")

        self.reset_button = QPushButton("全部恢复默认")
        self.reset_button.clicked.connect(self._on_reset)
        cancel_button = QPushButton("取消")
        cancel_button.setAutoDefault(False)
        cancel_button.clicked.connect(self.reject)
        self.apply_button = QPushButton("应用")
        self.apply_button.setDefault(True)
        self.apply_button.clicked.connect(self.accept)

        preview_frame = QFrame()
        preview_frame.setObjectName("imageEditPreviewFrame")
        preview_layout = QVBoxLayout(preview_frame)
        preview_layout.setContentsMargins(8, 8, 8, 8)
        preview_layout.addWidget(self.canvas, 1)
        preview_layout.addWidget(self.mode_hint)

        right = QWidget()
        right_layout = QVBoxLayout(right)
        right_layout.setContentsMargins(0, 0, 0, 0)
        right_layout.addWidget(self.summary_label)
        right_layout.addWidget(crop_group)
        right_layout.addWidget(position_group)
        right_layout.addStretch(1)
        right.setMinimumWidth(360)
        right.setMaximumWidth(430)

        tools_row = QHBoxLayout()
        tools_row.addWidget(self.crop_mode_button)
        tools_row.addWidget(self.place_mode_button)
        tools_row.addSpacing(10)
        tools_row.addWidget(self.cutout_button)
        tools_row.addStretch(1)

        content = QHBoxLayout()
        content.setSpacing(14)
        content.addWidget(preview_frame, 1)
        content.addWidget(right, 0)

        buttons = QHBoxLayout()
        buttons.addWidget(self.reset_button)
        buttons.addStretch(1)
        buttons.addWidget(cancel_button)
        buttons.addWidget(self.apply_button)

        root = QVBoxLayout(self)
        root.setContentsMargins(18, 16, 18, 16)
        root.setSpacing(10)
        root.addWidget(heading)
        root.addWidget(subtitle)
        root.addLayout(tools_row)
        root.addLayout(content, 1)
        root.addLayout(buttons)

        self.setStyleSheet(
            """
            QPushButton#imageToolButton {
                padding: 7px 18px;
                border: 1px solid #4a4338;
                border-radius: 4px;
                background: #2b2a26;
                color: #d8cfbe;
            }
            QPushButton#imageToolButton:checked {
                background: #5a4928;
                border-color: #d8b36a;
                color: #fff2d2;
            }
            QFrame#imageEditPreviewFrame {
                background: #1f201d;
                border: 1px solid #3d3a33;
                border-radius: 4px;
            }
            """
        )

        self._set_mode("crop")
        self._update_summary()
        self.cutout_button.clicked.connect(self._on_cutout_clicked)
        if self._missing:
            for widget in (
                self.crop_mode_button,
                self.place_mode_button,
                self.cutout_button,
                self.crop_left_spin,
                self.crop_top_spin,
                self.crop_right_spin,
                self.crop_bottom_spin,
                self.anchor_x_spin,
                self.anchor_y_spin,
                self.scale_spin,
                self.reset_button,
                self.apply_button,
            ):
                widget.setEnabled(False)
            self.mode_hint.setText("项目里找不到这张图片，无法编辑。")

        escape = QShortcut(QKeySequence(Qt.Key.Key_Escape), self)
        escape.setContext(Qt.ShortcutContext.WindowShortcut)
        escape.activated.connect(self.reject)

    @staticmethod
    def _make_spin(minimum: float, maximum: float, decimals: int, suffix: str) -> QDoubleSpinBox:
        spin = QDoubleSpinBox()
        spin.setRange(minimum, maximum)
        spin.setDecimals(decimals)
        spin.setSuffix(suffix)
        spin.setKeyboardTracking(False)
        spin.setAlignment(Qt.AlignmentFlag.AlignRight)
        return spin

    def _load_profile(self, profile: VisualNovelImageProfile | None) -> None:
        self._updating = True
        try:
            if profile is None:
                self.crop_left_spin.setValue(0.0)
                self.crop_top_spin.setValue(0.0)
                self.crop_right_spin.setValue(0.0)
                self.crop_bottom_spin.setValue(0.0)
                self.anchor_x_spin.setValue(0.0)
                self.anchor_y_spin.setValue(0.0)
                self.scale_spin.setValue(100.0)
            else:
                self.crop_left_spin.setValue(profile.crop_left * 100.0)
                self.crop_top_spin.setValue(profile.crop_top * 100.0)
                self.crop_right_spin.setValue(profile.crop_right * 100.0)
                self.crop_bottom_spin.setValue(profile.crop_bottom * 100.0)
                self.anchor_x_spin.setValue(profile.anchor_x)
                self.anchor_y_spin.setValue(profile.anchor_y)
                self.scale_spin.setValue(profile.scale * 100.0)
        finally:
            self._updating = False
        if hasattr(self, "canvas"):
            self.canvas.set_values(
                self.crop_left_spin.value() / 100.0,
                self.crop_top_spin.value() / 100.0,
                self.crop_right_spin.value() / 100.0,
                self.crop_bottom_spin.value() / 100.0,
                self.anchor_x_spin.value(),
                self.anchor_y_spin.value(),
                self.scale_spin.value() / 100.0,
            )

    def _set_mode(self, mode: str) -> None:
        self.canvas.set_mode(mode)
        self.crop_mode_button.setChecked(mode == "crop")
        self.place_mode_button.setChecked(mode == "place")
        if self._missing:
            return
        if mode == "crop":
            self.mode_hint.setText(
                "裁剪：拖动边/角调整框，框内拖动可整体平移裁剪窗；把框拖出原图会生成透明空位，棋盘格处为空位。不会改动原文件。"
            )
        else:
            self.mode_hint.setText(
                "位置 / 缩放：拖动图片调整位置，滚轮调整大小；X 向右、Y 向上为正。"
            )

    def _read_spins(self) -> tuple[float, float, float, float, float, float, float]:
        return (
            self.crop_left_spin.value() / 100.0,
            self.crop_top_spin.value() / 100.0,
            self.crop_right_spin.value() / 100.0,
            self.crop_bottom_spin.value() / 100.0,
            self.anchor_x_spin.value(),
            self.anchor_y_spin.value(),
            self.scale_spin.value() / 100.0,
        )

    def _on_spins_changed(self, *_args: object) -> None:
        if self._updating:
            return
        self._updating = True
        try:
            left = self.crop_left_spin.value()
            right = self.crop_right_spin.value()
            if left + right > 98.0:
                if self.sender() is self.crop_left_spin:
                    self.crop_right_spin.setValue(max(0.0, 98.0 - left))
                elif self.sender() is self.crop_right_spin:
                    self.crop_left_spin.setValue(max(0.0, 98.0 - right))
                else:
                    self.crop_right_spin.setValue(max(0.0, 98.0 - left))
            top = self.crop_top_spin.value()
            bottom = self.crop_bottom_spin.value()
            if top + bottom > 98.0:
                if self.sender() is self.crop_top_spin:
                    self.crop_bottom_spin.setValue(max(0.0, 98.0 - top))
                elif self.sender() is self.crop_bottom_spin:
                    self.crop_top_spin.setValue(max(0.0, 98.0 - bottom))
                else:
                    self.crop_bottom_spin.setValue(max(0.0, 98.0 - top))
            values = self._read_spins()
            self.canvas.set_values(*values)
            self._update_summary()
        finally:
            self._updating = False

    def _on_canvas_changed(self) -> None:
        if self._updating:
            return
        self._updating = True
        try:
            (
                crop_left,
                crop_top,
                crop_right,
                crop_bottom,
                anchor_x,
                anchor_y,
                scale,
            ) = self.canvas.values()
            self.crop_left_spin.setValue(round(crop_left * 100.0, 1))
            self.crop_top_spin.setValue(round(crop_top * 100.0, 1))
            self.crop_right_spin.setValue(round(crop_right * 100.0, 1))
            self.crop_bottom_spin.setValue(round(crop_bottom * 100.0, 1))
            self.anchor_x_spin.setValue(round(anchor_x, 1))
            self.anchor_y_spin.setValue(round(anchor_y, 1))
            self.scale_spin.setValue(round(scale * 100.0))
            self.canvas.set_values(*self._read_spins())
            self._update_summary()
        finally:
            self._updating = False

    def _update_summary(self) -> None:
        if self._missing:
            self.summary_label.setText("找不到图片，无法计算预览。")
            return
        left, top, right, bottom, anchor_x, anchor_y, scale = self._read_spins()
        width = max(1, round(self.pixmap.width() * (1.0 - left - right)))
        height = max(1, round(self.pixmap.height() * (1.0 - top - bottom)))
        padding_note = (
            "（含向外扩出的透明空位）"
            if any(value < 0.0 for value in (left, top, right, bottom))
            else ""
        )
        self.summary_label.setText(
            f"原图 {self.pixmap.width()} × {self.pixmap.height()}，输出画布 {width} × {height}{padding_note}；"
            f"偏移 X {anchor_x:+.1f} / Y {anchor_y:+.1f} px；缩放 {scale * 100.0:.0f}%"
        )

    def _on_reset(self) -> None:
        self._load_profile(None)
        self._update_summary()

    def _on_cutout_clicked(self) -> None:
        if self._missing:
            return
        dialog = CutoutDialog(
            self,
            source_pixmap=self.pixmap,
            source_path=self.source_path,
            display_name=self.art_key,
        )
        dialog.exec()

    def result_profile(self) -> VisualNovelImageProfile | None:
        left, top, right, bottom, anchor_x, anchor_y, scale = self._read_spins()
        profile = VisualNovelImageProfile(
            art_key=self.art_key,
            crop_left=round(left, 4),
            crop_top=round(top, 4),
            crop_right=round(right, 4),
            crop_bottom=round(bottom, 4),
            anchor_x=round(anchor_x, 2),
            anchor_y=round(anchor_y, 2),
            scale=round(scale, 4),
        )
        return None if profile.is_default() else profile

    def sizeHint(self) -> QSize:  # noqa: N802
        return QSize(1280, 820)
