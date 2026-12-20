"""辅助工具主界面。

打开后先看到各配置工具的入口按钮；顶部「配置工具」菜单保留同样的入口。
主窗口和各编辑窗口共享同一个内存案件数据，保存后不再显示统计卡片。
"""

from __future__ import annotations

from pathlib import Path
from typing import Any

from PyQt6.QtCore import Qt
from PyQt6.QtGui import QAction, QPixmap
from PyQt6.QtWidgets import (
    QDialog,
    QFileDialog,
    QGridLayout,
    QHBoxLayout,
    QLabel,
    QMainWindow,
    QMessageBox,
    QPushButton,
    QSizePolicy,
    QVBoxLayout,
    QWidget,
)

from schema import CaseBundle, load_bundle

from ui.main import CARD_SUBGROUPS, MainWindow


class ToolButton(QPushButton):
    """大号工具入口按钮：标题 + 一句话说明。"""

    def __init__(self, title: str, description: str, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.title = title
        self.setObjectName("toolEntry")
        self.setAccessibleName(title)
        self.setToolTip(description)
        self.setMinimumHeight(156)
        self.setSizePolicy(QSizePolicy.Policy.Expanding, QSizePolicy.Policy.Expanding)
        self.setCursor(Qt.CursorShape.PointingHandCursor)

        layout = QVBoxLayout(self)
        layout.setContentsMargins(22, 18, 22, 18)
        layout.setSpacing(8)

        title_label = QLabel(title, self)
        title_label.setObjectName("toolEntryTitle")
        title_label.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents, True)
        desc_label = QLabel(description, self)
        desc_label.setObjectName("toolEntryDesc")
        desc_label.setWordWrap(True)
        desc_label.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents, True)
        layout.addWidget(title_label)
        layout.addWidget(desc_label)
        layout.addStretch(1)

        self.setStyleSheet(
            """
            QPushButton#toolEntry {
                text-align:left; padding:0; background:#2b2823;
                border:1px solid #4a4338; border-radius:10px;
            }
            QPushButton#toolEntry:hover { background:#35312a; border-color:#c79a55; }
            QPushButton#toolEntry:pressed { background:#24211d; }
            QLabel#toolEntryTitle { color:#f0d9a8; font-size:22px; font-weight:bold; background:transparent; }
            QLabel#toolEntryDesc { color:#c9bfa9; font-size:13px; background:transparent; }
            """
        )


class HubWindow(QMainWindow):
    """辅助工具主界面：各配置工具的按钮入口。"""

    TOOLS: list[tuple[str, str, str]] = [
        ("logic", "卡牌逻辑", "编辑卡牌、线索、问题页、配方、剧情、报纸和流程节点。"),
        ("recipes", "配方工坊", "用表格维护卡牌组合配方，支持筛选、插入和批量编辑。"),
        ("card_art", "卡牌贴图", "配置每张卡牌的正面贴图，以及全局共用的卡背贴图。"),
        ("person_film", "人物牌胶片", "调整 P01/P02 人物牌头像在胶片中的位置和比例。"),
        ("visual_novel", "视觉小说", "按时间轴预览并调整每帧图片的位置、翻转、大小和对话框样式。"),
        ("cutout", "抠图工具", "选择一张图片，用画笔/橡皮圈选并按明度抠图，另存为 PNG。"),
    ]

    def __init__(self, case_dir: Path | str, *, bundle: CaseBundle | None = None) -> None:
        super().__init__()
        self.case_dir = Path(case_dir)
        self.bundle: CaseBundle = bundle if bundle is not None else load_bundle(self.case_dir)
        self._logic_window: MainWindow | None = None
        self._recipe_window: Any | None = None
        self._visual_window: Any | None = None
        self.tool_buttons: dict[str, ToolButton] = {}

        self.setWindowTitle(f"迷城双探 · 辅助工具 — {self.case_dir.parent.name}/{self.case_dir.name}")
        self.resize(1180, 820)
        self.setMinimumSize(900, 620)

        self._build_menu()
        self._build_ui()

    # -- 菜单 ---------------------------------------------------------------

    def _build_menu(self) -> None:
        menu_bar = self.menuBar()
        assert menu_bar is not None

        config_menu = menu_bar.addMenu("配置工具")
        assert config_menu is not None

        logic = QAction("卡牌逻辑…", self)
        logic.setStatusTip("编辑卡牌、线索、问题页、配方、剧情、报纸和流程节点")
        logic.triggered.connect(lambda _checked=False: self.open_logic())
        config_menu.addAction(logic)

        recipes = QAction("配方工坊…", self)
        recipes.setStatusTip("以表格方式维护卡牌组合配方")
        recipes.triggered.connect(lambda _checked=False: self.open_recipes())
        config_menu.addAction(recipes)

        art = QAction("卡牌贴图…", self)
        art.setStatusTip("配置每张卡牌的正面贴图和全项目共用的卡背贴图")
        art.triggered.connect(lambda _checked=False: self.open_card_art())
        config_menu.addAction(art)

        person_film = QAction("人物牌胶片…", self)
        person_film.setStatusTip("调整人物牌头像在胶片中的位置和比例")
        person_film.triggered.connect(
            lambda _checked=False: self.open_person_film()
        )
        config_menu.addAction(person_film)

        visual = QAction("视觉小说…", self)
        visual.setStatusTip("按时间轴预览并编辑每帧图片的位置、翻转和大小")
        visual.triggered.connect(lambda _checked=False: self.open_visual_novel())
        config_menu.addAction(visual)

        cutout = QAction("抠图工具…", self)
        cutout.setStatusTip("选择图片，用画笔/橡皮圈选并按明度抠图，另存为 PNG")
        cutout.triggered.connect(lambda _checked=False: self.open_cutout())
        config_menu.addAction(cutout)

        # 对外暴露动作，方便测试/自动化直接触发
        self.config_actions: dict[str, QAction] = {
            "logic": logic,
            "recipes": recipes,
            "card_art": art,
            "person_film": person_film,
            "visual_novel": visual,
            "cutout": cutout,
        }

    # -- 界面 ---------------------------------------------------------------

    def _build_ui(self) -> None:
        central = QWidget()
        root = QVBoxLayout(central)
        root.setContentsMargins(30, 24, 30, 22)
        root.setSpacing(18)

        header = QHBoxLayout()
        title_box = QVBoxLayout()
        title = QLabel("迷城双探 · 辅助工具")
        title.setStyleSheet("color:#f0d9a8; font-size:26px; font-weight:bold;")
        subtitle = QLabel(f"当前案件：{self.case_dir.parent.name}/{self.case_dir.name}　·　{self.case_dir}")
        subtitle.setStyleSheet("color:#9c9384;")
        subtitle.setTextInteractionFlags(Qt.TextInteractionFlag.TextSelectableByMouse)
        title_box.addWidget(title)
        title_box.addWidget(subtitle)
        header.addLayout(title_box, 1)
        root.addLayout(header)

        intro = QLabel("选择一个配置工具开始。各工具共享同一份案件数据，保存后自动同步。")
        intro.setStyleSheet("color:#c9bfa9;")
        root.addWidget(intro)

        grid = QGridLayout()
        grid.setContentsMargins(0, 4, 0, 0)
        grid.setHorizontalSpacing(18)
        grid.setVerticalSpacing(18)

        handlers = {
            "logic": self.open_logic,
            "recipes": self.open_recipes,
            "card_art": self.open_card_art,
            "person_film": self.open_person_film,
            "visual_novel": self.open_visual_novel,
            "cutout": self.open_cutout,
        }
        for index, (key, title_text, description) in enumerate(self.TOOLS):
            button = ToolButton(title_text, description)
            button.setObjectName("toolEntry")
            button.clicked.connect(
                lambda _checked=False, key=key: handlers[key]()
            )
            self.tool_buttons[key] = button
            grid.addWidget(button, index // 2, index % 2)
        for column in range(2):
            grid.setColumnStretch(column, 1)
        root.addLayout(grid, 1)

        self.status = QLabel("请选择一个工具。")
        self.status.setStyleSheet("color:#a8cc8c;")
        root.addWidget(self.status)

        self.setCentralWidget(central)

    # -- 打开各配置工具 -----------------------------------------------------

    def _show_existing(self, window: Any) -> None:
        window.show()
        window.raise_()
        window.activateWindow()

    def open_logic(self) -> MainWindow:
        if self._logic_window is not None:
            self._show_existing(self._logic_window)
            return self._logic_window
        window = MainWindow(
            self.case_dir,
            bundle=self.bundle,
            on_changed=self._on_child_changed,
            on_saved=self._on_child_saved,
            on_reloaded=self._on_logic_reloaded,
            on_closed=self._on_logic_closed,
            parent=self,
        )
        self._logic_window = window
        window.show()
        self.status.setText("已打开：卡牌逻辑")
        return window

    def open_recipes(self) -> Any:
        if self._recipe_window is not None:
            self._show_existing(self._recipe_window)
            return self._recipe_window
        from ui.recipe_workbench import RecipeWorkbenchWindow

        window = RecipeWorkbenchWindow(
            self.bundle,
            self.case_dir,
            on_changed=self._on_child_changed,
            on_saved=self._on_child_saved,
            on_closed=self._on_recipe_closed,
            standalone=True,
            parent=self,
        )
        self._recipe_window = window
        window.show()
        self.status.setText("已打开：配方工坊")
        return window

    def open_card_art(self) -> bool:
        from ui.card_art_dialog import CardArtDialog

        labels = {category: label for label, category in CARD_SUBGROUPS}
        cards = [
            (card.id, card.display_name, labels.get(card.category, str(card.category)))
            for card in self.bundle.cards
        ]
        dialog = CardArtDialog(self.case_dir, cards, self)
        if dialog.exec() == QDialog.DialogCode.Accepted:
            self.status.setText("卡牌贴图已保存，切回 Unity 后会自动重新导入。")
            self._on_child_saved()
            return True
        return False

    def open_person_film(self) -> bool:
        from ui.person_card_film_dialog import PersonCardFilmDialog

        dialog = PersonCardFilmDialog(self.case_dir, self)
        if dialog.exec() == QDialog.DialogCode.Accepted:
            self.status.setText("人物牌胶片排版已保存，切回 Unity 后会自动重新导入。")
            self._on_child_saved()
            return True
        return False

    def open_visual_novel(self) -> Any:
        if self._visual_window is not None:
            self._show_existing(self._visual_window)
            return self._visual_window
        from ui.visual_novel_window import VisualNovelWindow

        window = VisualNovelWindow(
            self.case_dir,
            bundle=self.bundle,
            on_changed=self._on_child_changed,
            on_saved=self._on_child_saved,
            on_closed=self._on_visual_closed,
            parent=self,
        )
        self._visual_window = window
        window.show()
        self.status.setText("已打开：视觉小说")
        return window

    def open_cutout(self) -> bool:
        from ui.cutout_dialog import CutoutDialog

        art_root = self.case_dir.parents[2] / "Art"
        start_dir = art_root if art_root.exists() else self.case_dir
        path, _selected = QFileDialog.getOpenFileName(
            self,
            "选择要抠图的图片",
            str(start_dir),
            "图片 (*.png *.jpg *.jpeg *.webp *.bmp);;所有文件 (*)",
        )
        if not path:
            return False
        image_path = Path(path)
        pixmap = QPixmap(str(image_path))
        if pixmap.isNull():
            QMessageBox.warning(self, "无法打开图片", f"读取图片失败：\n{image_path}")
            return False
        dialog = CutoutDialog(
            self,
            source_pixmap=pixmap,
            source_path=image_path,
            display_name=image_path.name,
        )
        dialog.exec()
        self.status.setText("抠图工具已关闭。")
        return True

    # -- 子窗口回调 ---------------------------------------------------------

    def _on_child_changed(self) -> None:
        self.status.setText("有未保存的修改，请在对应工具里保存。")

    def _on_child_saved(self) -> None:
        self.status.setText(f"已保存 → {self.case_dir}")

    def _on_logic_reloaded(self, bundle: CaseBundle) -> None:
        self.bundle = bundle
        if self._visual_window is not None:
            self._visual_window.set_bundle(bundle)
        self.status.setText("卡牌逻辑已重新加载案件数据。")

    def _on_logic_closed(self, window: MainWindow) -> None:
        if self._logic_window is window:
            self._logic_window = None

    def _on_recipe_closed(self, window: Any) -> None:
        if self._recipe_window is window:
            self._recipe_window = None

    def _on_visual_closed(self, window: Any) -> None:
        if self._visual_window is window:
            self._visual_window = None
