"""抠图工具：画笔/橡皮选区、明度透明映射、预览与保存测试。"""

from __future__ import annotations

import os
import sys
from pathlib import Path

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

import pytest  # noqa: E402
from PIL import Image  # noqa: E402
from PyQt6.QtCore import Qt  # noqa: E402
from PyQt6.QtGui import QColor, QPixmap  # noqa: E402
from PyQt6.QtWidgets import QApplication  # noqa: E402

from ui.cutout_dialog import CutoutDialog, pil_to_qimage  # noqa: E402


@pytest.fixture(scope="module")
def app():
    return QApplication.instance() or QApplication([])


def _pixmap(image: Image.Image) -> QPixmap:
    return QPixmap.fromImage(pil_to_qimage(image))


def test_cutout_luminance_mapping_threshold_and_modal(app, tmp_path) -> None:
    image = Image.new("RGBA", (3, 1), (0, 0, 0, 255))
    image.putpixel((0, 0), (0, 0, 0, 255))
    image.putpixel((1, 0), (128, 128, 128, 255))
    image.putpixel((2, 0), (255, 255, 255, 255))
    source = tmp_path / "source.png"
    image.save(source)
    dialog = CutoutDialog(
        None,
        source_pixmap=_pixmap(image),
        source_path=source,
        display_name="示例",
    )
    try:
        assert dialog.isModal()
        assert dialog.windowModality() == Qt.WindowModality.ApplicationModal
        assert dialog.default_save_path() == tmp_path / "source_cutout.png"
        dialog.canvas.full_mask.paste(255, (0, 0, 3, 1))
        dialog.canvas.preview_mask.paste(
            255,
            (0, 0, dialog.canvas.preview_mask.width, dialog.canvas.preview_mask.height),
        )

        result = dialog.render_result()
        assert [result.getpixel((x, 0))[3] for x in range(3)] == [255, 127, 0]

        # 不透明度阈值 60%：中间灰度只有约 50% 不透明度，会被直接抠掉。
        dialog.alpha_spin.setValue(60)
        result = dialog.render_result()
        assert [result.getpixel((x, 0))[3] for x in range(3)] == [255, 0, 0]

        # 明度下限 60% 时，中间灰(50%)低于下限，保持不透明。
        dialog.alpha_spin.setValue(0)
        dialog.low_spin.setValue(60)
        result = dialog.render_result()
        assert [result.getpixel((x, 0))[3] for x in range(3)] == [255, 255, 0]
    finally:
        dialog.close()


def test_cutout_brush_eraser_overlay_and_save(app, tmp_path) -> None:
    image = Image.new("RGBA", (60, 40), (0, 0, 0, 255))
    for x in range(30, 60):
        for y in range(40):
            image.putpixel((x, y), (255, 255, 255, 255))
    dialog = CutoutDialog(
        None,
        source_pixmap=_pixmap(image),
        source_path=tmp_path / "art.png",
    )
    try:
        canvas = dialog.canvas
        dialog.brush_size_spin.setValue(10)
        canvas.set_brush(10, False)
        canvas._paint_segment((5.0, 20.0), (25.0, 20.0))
        assert canvas.full_mask.getpixel((10, 20)) == 255
        assert canvas.full_mask.getpixel((40, 20)) == 0

        canvas.set_brush(10, True)
        canvas._paint_segment((5.0, 20.0), (25.0, 20.0))
        assert canvas.full_mask.getpixel((10, 20)) == 0

        # 再画一块，验证统一选区颜色预览和选区外不处理。
        canvas.set_brush(10, False)
        canvas._paint_segment((35.0, 20.0), (55.0, 20.0))
        dialog.selection_color = QColor("#00ff00")
        dialog._sync_color_button()
        dialog._update_preview()
        assert not canvas.preview_image.isNull()
        assert "#00ff00" in dialog.color_button.styleSheet()
        assert dialog.render_result().getpixel((10, 20))[3] == 255
        assert dialog.render_result().getpixel((45, 20))[3] == 0

        dialog.preview_check.setChecked(True)
        assert not canvas.preview_image.isNull()

        output = dialog.save_cutout(tmp_path / "saved")
        assert output.name == "saved.png"
        saved = Image.open(output)
        assert saved.size == (60, 40)
        assert saved.getpixel((45, 20))[3] == 0
        assert saved.getpixel((10, 20))[3] == 255

        canvas.clear_mask()
        assert canvas.full_mask.getpixel((45, 20)) == 0
    finally:
        dialog.close()


def test_image_edit_dialog_opens_cutout_dialog(app, monkeypatch, tmp_path) -> None:
    from ui.image_edit_dialog import ImageEditDialog

    image = Image.new("RGBA", (30, 40), (80, 80, 80, 255))
    source = tmp_path / "art.png"
    image.save(source)
    pixmap = _pixmap(image)
    seen: list[dict[str, object]] = []

    class FakeCutoutDialog:
        def __init__(self, parent, **kwargs) -> None:
            seen.append(kwargs)

        def exec(self):
            seen.append({"exec": True})
            return 0

    monkeypatch.setattr("ui.image_edit_dialog.CutoutDialog", FakeCutoutDialog)
    dialog = ImageEditDialog(
        None,
        art_key="char/example",
        pixmap=pixmap,
        profile=None,
        slot="left",
        source_path=source,
    )
    try:
        dialog.cutout_button.click()
        assert len(seen) == 2
        assert seen[0]["source_path"] == source
        assert seen[0]["display_name"] == "char/example"
        assert seen[1] == {"exec": True}
    finally:
        dialog.close()

def test_hub_cutout_button_uses_selected_image(app, monkeypatch, tmp_path) -> None:
    from ui import hub_window
    from ui.hub_window import HubWindow
    from ui.main import DEFAULT_CASE

    image = Image.new("RGBA", (24, 30), (90, 90, 90, 255))
    source = tmp_path / "pic.png"
    image.save(source)
    seen: list[dict[str, object]] = []

    class FakeCutoutDialog:
        def __init__(self, parent, **kwargs) -> None:
            seen.append(kwargs)

        def exec(self):
            seen.append({"exec": True})
            return 0

    monkeypatch.setattr(
        hub_window.QFileDialog,
        "getOpenFileName",
        lambda *args, **kwargs: (str(source), "图片 (*.png)"),
    )
    monkeypatch.setattr("ui.cutout_dialog.CutoutDialog", FakeCutoutDialog)
    hub = HubWindow(DEFAULT_CASE)
    try:
        assert hub.open_cutout() is True
        assert len(seen) == 2
        assert seen[0]["source_path"] == source
        assert seen[0]["display_name"] == "pic.png"
        assert not seen[0]["source_pixmap"].isNull()
        assert seen[1] == {"exec": True}
    finally:
        hub.close()
