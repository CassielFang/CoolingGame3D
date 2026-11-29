"""离屏渲染两张图，用来在不开窗口的情况下检查布局（开发自检用）。

    python Tools/logic-editor/ui/preview.py

输出 ``Tools/logic-editor/preview_card.png`` 与 ``preview_flow.png``。
"""

from __future__ import annotations

import os
import sys
from pathlib import Path

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from PyQt6.QtCore import QRectF  # noqa: E402
from PyQt6.QtGui import QColor, QFontDatabase, QImage, QPainter  # noqa: E402
from PyQt6.QtWidgets import QApplication  # noqa: E402

from ui.main import DEFAULT_CASE, MainWindow, apply_dark_theme  # noqa: E402

#: offscreen 模式下 Qt 不带字体，手动挂系统字体（真实窗口下不需要）
FONT_CANDIDATES = [
    r"C:\Windows\Fonts\msyh.ttc",
    r"C:\Windows\Fonts\msyhbd.ttc",
    r"C:\Windows\Fonts\simsun.ttc",
]


def save_full_graph(view, path: Path) -> None:
    """把整张图（不只是视口可见部分）渲染成 PNG。"""
    scene = view.scene()
    rect = scene.itemsBoundingRect().adjusted(-20, -20, 20, 20)
    image = QImage(int(rect.width()), int(rect.height()), QImage.Format.Format_ARGB32)
    image.fill(QColor("#1b1a17"))
    painter = QPainter(image)
    painter.setRenderHint(QPainter.RenderHint.Antialiasing, True)
    scene.render(painter, QRectF(0, 0, rect.width(), rect.height()), rect)
    painter.end()
    image.save(str(path))


def main() -> int:
    app = QApplication([])
    for font in FONT_CANDIDATES:
        if Path(font).exists():
            QFontDatabase.addApplicationFont(font)
    apply_dark_theme(app)

    window = MainWindow(DEFAULT_CASE)
    window.resize(1700, 1000)
    window.show()

    for _ in range(8):
        app.processEvents()

    print("card sceneRect:", window.graph.sceneRect())
    viewport = window.graph.viewport()
    if viewport is not None:
        print("card viewport :", viewport.size())

    # 展示属性面板 + 边过滤：选中多来源线索 C23（右侧会列出它的两条来源配方）
    c23 = next((c for c in window.bundle.clues if c.id == "C23"), None)
    if c23 is not None:
        window._on_node_clicked(c23, window.graph)
    for _ in range(4):
        app.processEvents()

    card_out = _ROOT / "preview_card.png"
    window.grab().save(str(card_out))

    # 另存一张「整张图」的渲染：先清掉高亮，否则别处全被压暗看不清布局
    window.graph.highlight(None)
    for _ in range(2):
        app.processEvents()
    save_full_graph(window.graph, _ROOT / "preview_card_full.png")

    window.tabs.setCurrentIndex(1)
    for _ in range(8):
        app.processEvents()
    flow_out = _ROOT / "preview_flow.png"
    window.grab().save(str(flow_out))

    # 字段弹窗（双击属性值打开的那个）——枚举用小窗，长文本用大窗
    from schema import CardCategory  # noqa: E402
    from ui.main import FieldDialog  # noqa: E402

    enum_dialog = FieldDialog("Category", CardCategory.Item)
    enum_dialog.show()
    for _ in range(6):
        app.processEvents()
    enum_dialog.grab().save(str(_ROOT / "preview_dialog_enum.png"))
    enum_dialog.close()

    dialog = FieldDialog(
        "Description",
        "女主角，雪莉(Shirley)\n前任老警长推荐的作家，在游轮上与老亨利相识。\n敏锐、毒舌、不按常理出牌。",
    )
    dialog.show()
    for _ in range(6):
        app.processEvents()
    dialog.grab().save(str(_ROOT / "preview_dialog.png"))
    dialog.close()

    # 导入差异对话框（故意改一张卡，好让截图里有「修改」条目）
    from importer.settei import SOURCE_XLSX, ReviewLog, import_parts  # noqa: E402
    from ui.main import ImportDialog  # noqa: E402

    review = ReviewLog()
    parts = import_parts(SOURCE_XLSX, review) if SOURCE_XLSX.exists() else None
    if parts is not None:
        parts.cards[0].display_name = "（示例改名）"
        parts.clues[0].text = "（示例改线索）"
        import_dialog = ImportDialog(
            window.bundle, parts, SOURCE_XLSX, len(review.items)
        )
        import_dialog.show()
        for _ in range(6):
            app.processEvents()
        import_dialog.grab().save(str(_ROOT / "preview_import.png"))
        import_dialog.close()

    # 嵌套结构编辑器：打开 ST1 的 CompletedGate
    from ui.main import ItemsDialog  # noqa: E402

    st1 = next((n for n in window.bundle.flow.nodes if n.id == "ST1"), None)
    if st1 is not None and st1.completed_gate is not None:
        gate_dialog = ItemsDialog([st1.completed_gate], type(st1.completed_gate), "CompletedGate", single=True)
        gate_dialog.show()
        for _ in range(6):
            app.processEvents()
        gate_dialog.grab().save(str(_ROOT / "preview_gate.png"))
        gate_dialog.close()

    print(card_out)
    print(flow_out)
    print(_ROOT / "preview_card_full.png")
    print(_ROOT / "preview_dialog.png")
    print(_ROOT / "preview_dialog_enum.png")
    print(_ROOT / "preview_import.png")
    print(_ROOT / "preview_gate.png")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
