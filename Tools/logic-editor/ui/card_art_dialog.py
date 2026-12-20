"""卡牌正面贴图 / 分类型卡背贴图配置窗口。"""

from __future__ import annotations

from pathlib import Path
from typing import Sequence

from PyQt6.QtCore import QSize, Qt
from PyQt6.QtGui import QColor, QFont, QIcon, QPainter, QPixmap
from PyQt6.QtWidgets import (
    QComboBox,
    QDialog,
    QFileDialog,
    QGroupBox,
    QHBoxLayout,
    QLabel,
    QLineEdit,
    QListWidget,
    QListWidgetItem,
    QMessageBox,
    QPushButton,
    QSplitter,
    QStackedWidget,
    QTabBar,
    QVBoxLayout,
    QWidget,
)

from art_config import (
    CATEGORY_LABELS,
    CATEGORY_ORDER,
    ArtConfig,
    ArtConfigError,
    TextureAsset,
    load_art_config,
)

CATEGORY_KEY_BY_LABEL = {"物品": "Item", "地点": "Location", "人物": "Person"}
CATEGORY_COLOR = {
    "地点": QColor("#315b4a"),
    "物品": QColor("#5c4a2a"),
    "人物": QColor("#5a3044"),
}
PREVIEW_SIZE = QSize(280, 320)


def _load_pixmap(asset: TextureAsset | None, width: int, height: int) -> QPixmap:
    if asset is None:
        return QPixmap()
    pixmap = QPixmap(str(asset.abs_path))
    if pixmap.isNull():
        return QPixmap()
    return pixmap.scaled(
        width, height, Qt.AspectRatioMode.KeepAspectRatio, Qt.TransformationMode.SmoothTransformation
    )


def _aspect_ratio(asset: TextureAsset | None) -> float | None:
    """读取图片宽高比（宽 / 高）；图片损坏时返回 None。"""
    if asset is None:
        return None
    pixmap = QPixmap(str(asset.abs_path))
    if pixmap.isNull() or pixmap.height() <= 0:
        return None
    return pixmap.width() / float(pixmap.height())


def _aspect_warning(asset: TextureAsset, back_asset: TextureAsset | None) -> str:
    ratio = _aspect_ratio(asset)
    back_ratio = _aspect_ratio(back_asset)
    if ratio is None or back_ratio is None:
        return ""
    if abs(ratio - back_ratio) / back_ratio <= 0.02:
        return ""
    return (
        f"比例提示：这张图宽高比 {ratio:.2f}，该卡牌类型的卡背是 {back_ratio:.2f}。"
        "游戏里会等比缩放并居中留空，不会再被拉伸变形；"
        "若想翻面时大小完全一致，建议把图片裁成和卡背相同的比例。"
    )


def _placeholder_pixmap(color: QColor, size: int = 56) -> QPixmap:
    pixmap = QPixmap(size, size)
    pixmap.fill(Qt.GlobalColor.transparent)
    painter = QPainter(pixmap)
    painter.setRenderHint(QPainter.RenderHint.Antialiasing)
    painter.setPen(Qt.PenStyle.NoPen)
    painter.setBrush(color)
    painter.drawRoundedRect(4, 4, size - 8, size - 8, 8, 8)
    painter.end()
    return pixmap


def _scope_matches(asset: TextureAsset, scope: str) -> bool:
    if scope == "all":
        return True
    if scope == "test":
        return asset.is_test
    if asset.is_test:
        return False
    parts = asset.rel_path.split("/")
    return (
        "Cards" in parts
        or "Shapes" in parts
        or "Photos" in parts
        or asset.rel_path.startswith("Assets/Generated/Cards/")
    )


class TexturePickerDialog(QDialog):
    """从项目已有美术资源里挑一张贴图，带缩略图和预览。"""

    def __init__(
        self,
        parent: QWidget | None,
        assets: Sequence[TextureAsset],
        current_guid: str | None,
        title: str = "选择贴图",
    ) -> None:
        super().__init__(parent)
        self.setWindowTitle(title)
        self.resize(1080, 720)
        self.setMinimumSize(860, 600)
        self.assets = list(assets)
        self.current_guid = current_guid
        self.selected_asset: TextureAsset | None = None
        self._assets_by_guid = {asset.guid: asset for asset in self.assets}
        self._visible_guids: list[str] = []

        layout = QVBoxLayout(self)
        title_label = QLabel("选择一张图片")
        title_label.setStyleSheet("color:#f0d9a8; font-size:16px; font-weight:bold;")
        layout.addWidget(title_label)
        hint = QLabel(
            "只显示项目里已经导入的图片。可以搜索名称或文件夹；双击图片直接使用。"
        )
        hint.setStyleSheet("color:#9c9384;")
        hint.setWordWrap(True)
        layout.addWidget(hint)

        filters = QHBoxLayout()
        self.search = QLineEdit()
        self.search.setPlaceholderText("搜索文件名 / 文件夹…")
        self.search.textChanged.connect(self._apply_filter)
        filters.addWidget(self.search, 1)
        self.scope = QComboBox()
        self.scope.addItem("卡牌 / 照片 / 生成素材（推荐）", "card")
        self.scope.addItem("测试素材", "test")
        self.scope.addItem("全部美术素材", "all")
        self.scope.currentIndexChanged.connect(self._apply_filter)
        filters.addWidget(self.scope)
        layout.addLayout(filters)

        self.count_label = QLabel()
        self.count_label.setStyleSheet("color:#9c9384;")
        layout.addWidget(self.count_label)

        splitter = QSplitter(Qt.Orientation.Horizontal)
        self.list_widget = QListWidget()
        self.list_widget.setViewMode(QListWidget.ViewMode.IconMode)
        self.list_widget.setFlow(QListWidget.Flow.LeftToRight)
        self.list_widget.setResizeMode(QListWidget.ResizeMode.Adjust)
        self.list_widget.setMovement(QListWidget.Movement.Static)
        self.list_widget.setWrapping(True)
        self.list_widget.setIconSize(QSize(104, 104))
        self.list_widget.setGridSize(QSize(148, 148))
        self.list_widget.setSpacing(4)
        self.list_widget.itemSelectionChanged.connect(self._on_selection_changed)
        self.list_widget.itemDoubleClicked.connect(lambda _item: self._accept_selected())
        splitter.addWidget(self.list_widget)

        preview_panel = QWidget()
        preview_layout = QVBoxLayout(preview_panel)
        preview_layout.setContentsMargins(12, 0, 0, 0)
        self.preview = QLabel("请选择一张图片")
        self.preview.setAlignment(Qt.AlignmentFlag.AlignCenter)
        self.preview.setWordWrap(True)
        self.preview.setFixedSize(360, 400)
        self.preview.setStyleSheet(
            "background:#161513; color:#9c9384; border:1px solid #4d463b; border-radius:6px;"
        )
        preview_layout.addWidget(self.preview, 0, Qt.AlignmentFlag.AlignHCenter)
        self.name_label = QLabel()
        self.name_label.setStyleSheet("color:#f0d9a8; font-size:15px; font-weight:bold;")
        self.name_label.setWordWrap(True)
        preview_layout.addWidget(self.name_label)
        self.meta_label = QLabel()
        self.meta_label.setWordWrap(True)
        self.meta_label.setStyleSheet("color:#c9bfa9;")
        preview_layout.addWidget(self.meta_label)
        self.readable_label = QLabel()
        self.readable_label.setWordWrap(True)
        preview_layout.addWidget(self.readable_label)
        preview_layout.addStretch(1)
        splitter.addWidget(preview_panel)
        splitter.setSizes([650, 400])
        layout.addWidget(splitter, 1)

        buttons = QHBoxLayout()
        buttons.addStretch(1)
        self.cancel_button = QPushButton("取消")
        self.cancel_button.clicked.connect(self.reject)
        buttons.addWidget(self.cancel_button)
        self.choose_button = QPushButton("使用这张贴图")
        self.choose_button.setDefault(True)
        self.choose_button.setEnabled(False)
        self.choose_button.clicked.connect(self._accept_selected)
        buttons.addWidget(self.choose_button)
        layout.addLayout(buttons)

        self._apply_filter()
        self.search.setFocus()

    def _apply_filter(self) -> None:
        tokens = [token for token in self.search.text().lower().split() if token]
        scope = self.scope.currentData() or "card"
        filtered = [
            asset
            for asset in self.assets
            if _scope_matches(asset, scope)
            and all(token in asset.rel_path.lower() or token in asset.name.lower() for token in tokens)
        ]
        self._visible_guids = [asset.guid for asset in filtered]
        selected_guid = self._selected_guid() or self.current_guid
        self.list_widget.blockSignals(True)
        self.list_widget.clear()
        for asset in filtered:
            pixmap = _load_pixmap(asset, 104, 104)
            icon = QIcon(pixmap) if not pixmap.isNull() else QIcon()
            label = ("★ " if asset.guid == self.current_guid else "") + asset.name
            item = QListWidgetItem(icon, label)
            item.setData(Qt.ItemDataRole.UserRole, asset.guid)
            item.setTextAlignment(Qt.AlignmentFlag.AlignHCenter | Qt.AlignmentFlag.AlignTop)
            item.setToolTip(asset.rel_path)
            tooltip = asset.rel_path
            if not asset.readable:
                tooltip += "\n未开启 Read/Write（卡牌运行时可能需要重新导入）"
            item.setToolTip(tooltip)
            self.list_widget.addItem(item)
        self.list_widget.blockSignals(False)
        self.count_label.setText(f"显示 {len(filtered)} / {len(self.assets)} 张图片")
        target_row = self._row_of_guid(selected_guid) if selected_guid else -1
        if target_row < 0 and self.list_widget.count():
            target_row = 0
        if target_row >= 0:
            self.list_widget.setCurrentRow(target_row)
        self._on_selection_changed()

    def _row_of_guid(self, guid: str | None) -> int:
        if not guid:
            return -1
        for row in range(self.list_widget.count()):
            item = self.list_widget.item(row)
            if item is not None and item.data(Qt.ItemDataRole.UserRole) == guid:
                return row
        return -1

    def _selected_guid(self) -> str | None:
        item = self.list_widget.currentItem()
        if item is None:
            return None
        value = item.data(Qt.ItemDataRole.UserRole)
        return str(value) if value else None

    def _on_selection_changed(self) -> None:
        asset = self._assets_by_guid.get(self._selected_guid() or "")
        self.choose_button.setEnabled(asset is not None)
        if asset is None:
            self.preview.clear()
            self.preview.setText("请选择一张图片")
            self.name_label.clear()
            self.meta_label.clear()
            self.readable_label.clear()
            return
        pixmap = QPixmap(str(asset.abs_path))
        if pixmap.isNull():
            self.preview.clear()
            self.preview.setText("这张图片无法生成预览\n" + asset.rel_path)
        else:
            self.preview.setPixmap(
                pixmap.scaled(
                    self.preview.size(),
                    Qt.AspectRatioMode.KeepAspectRatio,
                    Qt.TransformationMode.SmoothTransformation,
                )
            )
        self.name_label.setText(asset.name)
        ratio_text = (
            f"　宽高比：{pixmap.width() / pixmap.height():.2f}" if pixmap.height() > 0 else ""
        )
        self.meta_label.setText(
            f"位置：{asset.rel_path}\n尺寸：{pixmap.width()}×{pixmap.height()}"
            f"{ratio_text}　GUID：{asset.guid}"
        )
        if asset.readable:
            self.readable_label.setText("贴图设置：已开启 Read/Write，可直接用于卡牌。")
            self.readable_label.setStyleSheet("color:#7fd6b0;")
        else:
            self.readable_label.setText(
                "贴图设置：未开启 Read/Write。卡牌运行时需要读取像素；"
                "保存后请让 Unity 重新导入这张贴图，否则游戏里可能报错。"
            )
            self.readable_label.setStyleSheet("color:#f0c674;")

    def _accept_selected(self) -> None:
        guid = self._selected_guid()
        asset = self._assets_by_guid.get(guid or "")
        if asset is None:
            return
        self.selected_asset = asset
        super().accept()


class CardArtDialog(QDialog):
    """卡牌正面（按卡牌）与卡背（按类型 / 通用兜底）的贴图配置。"""

    def __init__(
        self,
        case_dir: Path,
        cards: Sequence[tuple[str, str, str]],
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self.case_dir = case_dir
        self._cards = list(cards)
        self._card_by_id = {card[0]: card for card in self._cards}
        self._cards_by_category: dict[str, list[tuple[str, str, str]]] = {
            key: [] for key in CATEGORY_ORDER
        }
        for card in self._cards:
            key = CATEGORY_KEY_BY_LABEL.get(card[2], CATEGORY_ORDER[0])
            self._cards_by_category[key].append(card)
        self._active_category = CATEGORY_ORDER[0]
        self.config: ArtConfig = load_art_config(case_dir, [card[0] for card in self._cards])
        self._assets = self.config.texture_assets()
        self._dirty = False
        self._current_card_id: str | None = None

        self.setWindowTitle("卡牌贴图配置")
        self.resize(1240, 820)
        self.setMinimumSize(1040, 700)

        root = QVBoxLayout(self)
        title = QLabel("卡牌贴图")
        title.setStyleSheet("color:#f0d9a8; font-size:18px; font-weight:bold;")
        root.addWidget(title)
        intro = QLabel(
            "按类型分开配置：物品 / 地点 / 人物 可以各自设置卡背，没单独设置时沿用通用卡背；"
            "正面仍按卡牌单独配置。这是整个项目的全局配置，不按案件分开保存；"
            "其他案件已有的卡牌贴图不会被删除。保存后会直接写入 Unity 资源，切回 Unity 重新导入即可看到。"
        )
        intro.setWordWrap(True)
        intro.setStyleSheet("color:#c9bfa9;")
        root.addWidget(intro)

        self.category_tabs = QTabBar()
        for key in CATEGORY_ORDER:
            self.category_tabs.addTab(CATEGORY_LABELS[key])
        self.category_tabs.addTab("通用卡背")
        self.category_tabs.setStyleSheet(
            "QTabBar::tab { padding:8px 22px; margin-right:4px; color:#c9bfa9; "
            "background:#2b2722; border:1px solid #4d463b; border-bottom:none; }"
            "QTabBar::tab:selected { color:#f0d9a8; background:#3a3126; "
            "border-color:#c79a55; font-weight:bold; }"
        )
        self.category_tabs.currentChanged.connect(self._on_tab_changed)
        root.addWidget(self.category_tabs)

        self.content_stack = QStackedWidget()
        workspace = QWidget()
        workspace_layout = QVBoxLayout(workspace)
        workspace_layout.setContentsMargins(0, 0, 0, 0)
        splitter = QSplitter(Qt.Orientation.Horizontal)
        splitter.addWidget(self._build_card_list_panel())
        splitter.addWidget(self._build_detail_panel())
        splitter.setSizes([320, 900])
        splitter.setStretchFactor(0, 0)
        splitter.setStretchFactor(1, 1)
        workspace_layout.addWidget(splitter, 1)
        self.content_stack.addWidget(workspace)
        self.common_panel = self._build_common_panel()
        self.content_stack.addWidget(self.common_panel)
        root.addWidget(self.content_stack, 1)

        footer_row = QHBoxLayout()
        self.footer = QLabel("修改先留在窗口中；点「保存并关闭」才会写入 Unity 资源。")
        self.footer.setWordWrap(True)
        self.footer.setStyleSheet("color:#9c9384;")
        footer_row.addWidget(self.footer, 1)
        self.cancel_button = QPushButton("取消")
        self.cancel_button.clicked.connect(self.reject)
        footer_row.addWidget(self.cancel_button)
        self.save_button = QPushButton("保存并关闭")
        self.save_button.setStyleSheet(
            "QPushButton { background:#7a5c2e; border-color:#c79a55; font-weight:bold; padding:6px 16px; }"
            "QPushButton:hover { background:#8c6a36; }"
        )
        self.save_button.clicked.connect(self._save_and_close)
        footer_row.addWidget(self.save_button)
        root.addLayout(footer_row)

        self._populate_cards()
        self._refresh_back()
        self._refresh_common_back()

    # -- 左侧卡牌列表 ------------------------------------------------------

    def _build_card_list_panel(self) -> QWidget:
        panel = QWidget()
        layout = QVBoxLayout(panel)
        layout.setContentsMargins(0, 0, 8, 0)
        search_row = QHBoxLayout()
        self.card_search = QLineEdit()
        self.card_search.setPlaceholderText("搜索当前类型的卡牌 ID / 名称…")
        self.card_search.textChanged.connect(lambda _text: self._populate_cards())
        search_row.addWidget(self.card_search, 1)
        layout.addLayout(search_row)
        self.card_count = QLabel()
        self.card_count.setStyleSheet("color:#9c9384;")
        layout.addWidget(self.card_count)

        self.card_list = QListWidget()
        self.card_list.setIconSize(QSize(48, 48))
        self.card_list.setSpacing(2)
        self.card_list.currentItemChanged.connect(self._on_card_selected)
        layout.addWidget(self.card_list, 1)
        return panel

    def _on_tab_changed(self, index: int) -> None:
        if index < 0:
            return
        if index >= len(CATEGORY_ORDER):
            self.content_stack.setCurrentWidget(self.common_panel)
            self._current_card_id = None
            self._refresh_common_back()
            return

        self._active_category = CATEGORY_ORDER[index]
        self.content_stack.setCurrentIndex(0)
        self.card_search.blockSignals(True)
        self.card_search.clear()
        self.card_search.blockSignals(False)
        self._populate_cards()
        self._refresh_back()
        self._refresh_face()

    def _current_card_key(self) -> str:
        card = self._card_by_id.get(self._current_card_id or "")
        if card is None:
            return self._active_category
        return CATEGORY_KEY_BY_LABEL.get(card[2], self._active_category)

    def _card_status(self, card_id: str) -> str:
        guid = self.config.face_guid(card_id)
        if not guid:
            return "正面：未设置（占位）"
        if self.config.texture_for_guid(guid) is None:
            return "正面：贴图丢失"
        return "正面：已设置"

    def _card_icon(self, card_id: str, category: str) -> QPixmap:
        asset = self.config.texture_for_guid(self.config.face_guid(card_id))
        pixmap = _load_pixmap(asset, 48, 48)
        if not pixmap.isNull():
            return pixmap
        return _placeholder_pixmap(CATEGORY_COLOR.get(category, QColor("#4a4438")), 48)

    def _populate_cards(self, select_id: str | None = None) -> None:
        target = select_id or self._current_card_id
        tokens = [token for token in self.card_search.text().lower().split() if token]
        category_cards = self._cards_by_category.get(self._active_category, [])
        visible = [
            card
            for card in category_cards
            if all(
                token in f"{card[0]} {card[1]} {card[2]}".lower()
                for token in tokens
            )
        ]
        self.card_list.blockSignals(True)
        self.card_list.clear()
        target_row = -1
        for row, (card_id, name, category) in enumerate(visible):
            item = QListWidgetItem(
                QIcon(self._card_icon(card_id, category)),
                f"{card_id}  {name}\n{category} · {self._card_status(card_id)}",
            )
            item.setData(Qt.ItemDataRole.UserRole, card_id)
            item.setToolTip(f"{card_id}  {name}\n{category}\n{self._card_status(card_id)}")
            item.setSizeHint(QSize(0, 66))
            self.card_list.addItem(item)
            if card_id == target:
                target_row = row
        if target_row < 0 and self.card_list.count():
            target_row = 0
        if target_row >= 0:
            self.card_list.setCurrentRow(target_row)
        self.card_list.blockSignals(False)
        label = CATEGORY_LABELS.get(self._active_category, "")
        self.card_count.setText(
            f"显示 {len(visible)} / {len(category_cards)} 张{label}卡牌"
        )
        current_item = self.card_list.currentItem()
        self._on_card_selected(current_item, None)

    def _on_card_selected(
        self, current: QListWidgetItem | None, _previous: QListWidgetItem | None
    ) -> None:
        if current is None:
            self._current_card_id = None
            self._refresh_face()
            return
        value = current.data(Qt.ItemDataRole.UserRole)
        self._current_card_id = str(value) if value else None
        self._refresh_face()

    # -- 右侧详情 ----------------------------------------------------------

    def _build_detail_panel(self) -> QWidget:
        panel = QWidget()
        layout = QVBoxLayout(panel)
        layout.setContentsMargins(8, 0, 0, 0)
        self.card_title = QLabel("没有卡牌")
        self.card_title.setStyleSheet("color:#f0d9a8; font-size:16px; font-weight:bold;")
        self.card_title.setWordWrap(True)
        layout.addWidget(self.card_title)
        self.card_subtitle = QLabel()
        self.card_subtitle.setStyleSheet("color:#9c9384;")
        layout.addWidget(self.card_subtitle)

        groups = QHBoxLayout()
        groups.setSpacing(14)
        face_box = QGroupBox("卡牌正面")
        face_layout = QVBoxLayout(face_box)
        face_hint = QLabel("每张卡牌可以单独换一张正面贴图。")
        face_hint.setWordWrap(True)
        face_hint.setStyleSheet("color:#9c9384;")
        face_layout.addWidget(face_hint)
        self.face_preview = self._make_preview_label()
        face_layout.addWidget(self.face_preview, 0, Qt.AlignmentFlag.AlignHCenter)
        self.face_info = QLabel()
        self.face_info.setWordWrap(True)
        self.face_info.setMinimumHeight(42)
        face_layout.addWidget(self.face_info)
        self.face_warning = QLabel()
        self.face_warning.setWordWrap(True)
        face_layout.addWidget(self.face_warning)
        face_buttons = QHBoxLayout()
        self.face_choose_button = QPushButton("选择正面贴图…")
        self.face_choose_button.clicked.connect(self._choose_face)
        face_buttons.addWidget(self.face_choose_button)
        self.face_clear_button = QPushButton("改用占位卡面")
        self.face_clear_button.setToolTip("清除正面贴图；游戏里会自动生成带卡名的占位卡面。")
        self.face_clear_button.clicked.connect(self._clear_face)
        face_buttons.addWidget(self.face_clear_button)
        face_layout.addLayout(face_buttons)
        groups.addWidget(face_box, 1)

        self.back_box = QGroupBox("物品卡背")
        back_layout = QVBoxLayout(self.back_box)
        self.back_hint = QLabel()
        self.back_hint.setWordWrap(True)
        self.back_hint.setStyleSheet("color:#9c9384;")
        back_layout.addWidget(self.back_hint)
        self.back_preview = self._make_preview_label()
        back_layout.addWidget(self.back_preview, 0, Qt.AlignmentFlag.AlignHCenter)
        self.back_info = QLabel()
        self.back_info.setWordWrap(True)
        self.back_info.setMinimumHeight(42)
        back_layout.addWidget(self.back_info)
        self.back_warning = QLabel()
        self.back_warning.setWordWrap(True)
        back_layout.addWidget(self.back_warning)
        back_buttons = QHBoxLayout()
        self.back_choose_button = QPushButton("选择物品卡背…")
        self.back_choose_button.clicked.connect(self._choose_back)
        back_buttons.addWidget(self.back_choose_button)
        self.back_clear_button = QPushButton("改用通用卡背")
        self.back_clear_button.setToolTip("清除该类型单独的卡背，改回继承通用卡背。")
        self.back_clear_button.clicked.connect(self._clear_back)
        back_buttons.addWidget(self.back_clear_button)
        back_buttons.addStretch(1)
        back_layout.addLayout(back_buttons)
        groups.addWidget(self.back_box, 1)
        layout.addLayout(groups)
        layout.addStretch(1)
        return panel

    def _build_common_panel(self) -> QWidget:
        panel = QWidget()
        layout = QHBoxLayout(panel)
        box = QGroupBox("通用卡背 · 所有类型未单独设置时使用")
        box_layout = QVBoxLayout(box)
        hint = QLabel(
            "通用卡背是所有类型卡牌的共同兜底。某个类型如果单独设置了卡背，"
            "该类型优先使用自己的卡背；没设置时使用这里这张。"
        )
        hint.setWordWrap(True)
        hint.setStyleSheet("color:#9c9384;")
        box_layout.addWidget(hint)
        self.common_back_preview = self._make_preview_label()
        box_layout.addWidget(self.common_back_preview, 0, Qt.AlignmentFlag.AlignHCenter)
        self.common_back_info = QLabel()
        self.common_back_info.setWordWrap(True)
        self.common_back_info.setMinimumHeight(42)
        box_layout.addWidget(self.common_back_info)
        self.common_back_warning = QLabel()
        self.common_back_warning.setWordWrap(True)
        box_layout.addWidget(self.common_back_warning)
        buttons = QHBoxLayout()
        self.common_back_choose_button = QPushButton("更换通用卡背…")
        self.common_back_choose_button.clicked.connect(self._choose_common_back)
        buttons.addWidget(self.common_back_choose_button)
        buttons.addStretch(1)
        box_layout.addLayout(buttons)
        layout.addWidget(box, 1)
        return panel

    @staticmethod
    def _make_preview_label() -> QLabel:
        label = QLabel()
        label.setAlignment(Qt.AlignmentFlag.AlignCenter)
        label.setWordWrap(True)
        label.setFixedSize(PREVIEW_SIZE)
        label.setStyleSheet(
            "background:#161513; color:#9c9384; border:1px solid #4d463b; border-radius:6px;"
        )
        return label

    def _show_preview(self, label: QLabel, asset: TextureAsset | None) -> QPixmap | None:
        label.clear()
        if asset is None:
            return None
        pixmap = QPixmap(str(asset.abs_path))
        if pixmap.isNull():
            label.setText("这张图片无法生成预览\n" + asset.rel_path)
            return None
        label.setPixmap(
            pixmap.scaled(
                label.size(),
                Qt.AspectRatioMode.KeepAspectRatio,
                Qt.TransformationMode.SmoothTransformation,
            )
        )
        return pixmap

    def _refresh_face(self) -> None:
        card_id = self._current_card_id
        if card_id is None or card_id not in self._card_by_id:
            self.card_title.setText("没有匹配的卡牌")
            self.card_subtitle.setText("可以在右侧配置本类型卡背；清空搜索后选择卡牌配置正面。")
            self.face_preview.clear()
            self.face_preview.setText("当前没有选中卡牌")
            self.face_info.setText("请先在左侧选择一张卡牌。")
            self.face_warning.clear()
            self.face_choose_button.setEnabled(False)
            self.face_clear_button.setEnabled(False)
            return

        _id, name, category = self._card_by_id[card_id]
        self.card_title.setText(f"{card_id}　{name}")
        self.card_subtitle.setText(category)
        self.face_choose_button.setEnabled(True)
        guid = self.config.face_guid(card_id)
        asset = self.config.texture_for_guid(guid)
        self.face_warning.clear()
        if not guid:
            self.face_preview.clear()
            self.face_preview.setText("未设置正面贴图\n\n游戏里会自动生成带卡名的占位卡面")
            self.face_info.setText("当前：未设置（使用占位卡面）")
            self.face_clear_button.setEnabled(False)
            return
        if asset is None:
            self.face_preview.clear()
            self.face_preview.setText("引用的贴图在项目里找不到了")
            self.face_info.setText(f"当前引用：{guid}")
            self.face_warning.setText("这张正面贴图已丢失，请重新选择。")
            self.face_warning.setStyleSheet("color:#ff9db8;")
            self.face_clear_button.setEnabled(True)
            return
        self._show_preview(self.face_preview, asset)
        self.face_info.setText(f"当前：{asset.rel_path}")
        self.face_clear_button.setEnabled(True)
        warnings: list[str] = []
        if not asset.readable:
            warnings.append("这张图还没开启可读；保存后请让 Unity 重新导入。")
        category_key = CATEGORY_KEY_BY_LABEL.get(category, self._active_category)
        back_asset = self.config.texture_for_guid(
            self.config.effective_back_guid(category_key)
        )
        aspect_note = _aspect_warning(asset, back_asset)
        if aspect_note:
            warnings.append(aspect_note)
        if warnings:
            self.face_warning.setText("\n".join(warnings))
            self.face_warning.setStyleSheet("color:#f0c674;")

    def _refresh_back(self) -> None:
        key = self._active_category
        label = CATEGORY_LABELS.get(key, key)
        self.back_box.setTitle(f"{label}卡背")
        self.back_choose_button.setText(f"选择{label}卡背…")
        self.back_warning.clear()
        self.back_warning.setStyleSheet("")

        specific_guid = self.config.category_back_guid(key)
        effective_guid = self.config.effective_back_guid(key)
        specific_asset = self.config.texture_for_guid(specific_guid)
        effective_asset = self.config.texture_for_guid(effective_guid)
        self.back_clear_button.setEnabled(bool(specific_guid))

        if effective_guid is None:
            self.back_hint.setText(f"{label}卡牌背面没有单独设置，也还没有通用卡背。")
            self.back_preview.clear()
            self.back_preview.setText("还没有设置卡背\n\n游戏里这类卡牌背面会缺少贴图")
            self.back_info.setText("当前：未设置")
            self.back_warning.setText("请选择一张卡背贴图，或在「通用卡背」里设置兜底。")
            self.back_warning.setStyleSheet("color:#ff9db8;")
            return

        if specific_guid and specific_asset is None:
            self.back_hint.setText(f"{label}卡牌背面单独设置的贴图丢失了。")
            self.back_preview.clear()
            self.back_preview.setText("引用的卡背贴图在项目里找不到了")
            self.back_info.setText(f"当前引用：{specific_guid}")
            self.back_warning.setText("这张卡背贴图已丢失，请重新选择，或改用通用卡背。")
            self.back_warning.setStyleSheet("color:#ff9db8;")
            return

        if effective_asset is None:
            self.back_hint.setText(f"{label}卡牌背面沿用的通用卡背找不到贴图。")
            self.back_preview.clear()
            self.back_preview.setText("引用的卡背贴图在项目里找不到了")
            self.back_info.setText(f"当前引用：{effective_guid}")
            self.back_warning.setText("请到「通用卡背」里重新选择这张贴图。")
            self.back_warning.setStyleSheet("color:#ff9db8;")
            return

        self._show_preview(self.back_preview, effective_asset)
        ratio = _aspect_ratio(effective_asset)
        ratio_text = f"（宽高比 {ratio:.2f}）" if ratio is not None else ""
        if specific_guid:
            self.back_hint.setText(f"这张卡背只用于{label}卡牌。")
            self.back_info.setText(f"当前：{effective_asset.rel_path}{ratio_text}（仅{label}使用）")
        else:
            self.back_hint.setText(f"{label}卡牌没有单独设置卡背，当前沿用通用卡背。")
            self.back_info.setText(
                f"未单独设置，当前沿用通用卡背：{effective_asset.rel_path}{ratio_text}"
            )
        if not effective_asset.readable:
            self.back_warning.setText("这张图还没开启可读；保存后请让 Unity 重新导入。")
            self.back_warning.setStyleSheet("color:#f0c674;")

    def _refresh_common_back(self) -> None:
        self.common_back_warning.clear()
        self.common_back_warning.setStyleSheet("")
        guid = self.config.common_back_guid
        asset = self.config.texture_for_guid(guid)
        if not guid:
            self.common_back_preview.clear()
            self.common_back_preview.setText("还没有设置通用卡背\n\n未单独设置卡背的类型会缺少背面")
            self.common_back_info.setText("当前：未设置")
            self.common_back_warning.setText("请选择一张卡背贴图。")
            self.common_back_warning.setStyleSheet("color:#ff9db8;")
            return
        if asset is None:
            self.common_back_preview.clear()
            self.common_back_preview.setText("引用的卡背贴图在项目里找不到了")
            self.common_back_info.setText(f"当前引用：{guid}")
            self.common_back_warning.setText("这张卡背贴图已丢失，请重新选择。")
            self.common_back_warning.setStyleSheet("color:#ff9db8;")
            return
        self._show_preview(self.common_back_preview, asset)
        ratio = _aspect_ratio(asset)
        ratio_text = f"（宽高比 {ratio:.2f}）" if ratio is not None else ""
        self.common_back_info.setText(f"当前：{asset.rel_path}{ratio_text}")
        if not asset.readable:
            self.common_back_warning.setText("这张图还没开启可读；保存后请让 Unity 重新导入。")
            self.common_back_warning.setStyleSheet("color:#f0c674;")

    # -- 贴图选择与编辑 ----------------------------------------------------

    def _pick_texture(self, title: str, current_guid: str | None) -> TextureAsset | None:
        if not self._assets:
            QMessageBox.information(
                self,
                "没有可用贴图",
                "项目里没有找到可选择的图片。请确认 Assets/Art 下有图片和对应的 .meta 文件。",
            )
            return None
        dialog = TexturePickerDialog(self, self._assets, current_guid, title)
        if dialog.exec() != QDialog.DialogCode.Accepted:
            return None
        return dialog.selected_asset

    def _mark_dirty(self) -> None:
        self._dirty = True
        self.setWindowTitle("* 卡牌贴图配置")

    def _choose_face(self) -> None:
        if self._current_card_id is None:
            return
        asset = self._pick_texture("选择卡牌正面贴图", self.config.face_guid(self._current_card_id))
        if asset is None:
            return
        self.config.set_face(self._current_card_id, asset.guid)
        self._mark_dirty()
        self._populate_cards(self._current_card_id)
        self._refresh_face()

    def _clear_face(self) -> None:
        if self._current_card_id is None:
            return
        self.config.set_face(self._current_card_id, None)
        self._mark_dirty()
        self._populate_cards(self._current_card_id)
        self._refresh_face()

    def _choose_back(self) -> None:
        key = self._active_category
        label = CATEGORY_LABELS.get(key, key)
        current_guid = self.config.category_back_guid(key) or self.config.common_back_guid
        asset = self._pick_texture(f"选择{label}卡背贴图", current_guid)
        if asset is None:
            return
        self.config.set_category_back(key, asset.guid)
        self._mark_dirty()
        self._refresh_back()
        self._refresh_face()

    def _clear_back(self) -> None:
        key = self._active_category
        if not self.config.category_back_guid(key):
            return
        self.config.set_category_back(key, None)
        self._mark_dirty()
        self._refresh_back()
        self._refresh_face()

    def _choose_common_back(self) -> None:
        asset = self._pick_texture("选择通用卡背贴图", self.config.common_back_guid)
        if asset is None:
            return
        self.config.set_common_back(asset.guid)
        self._mark_dirty()
        self._refresh_common_back()
        self._refresh_back()
        self._refresh_face()

    # -- 保存 / 关闭 -------------------------------------------------------

    def _save_and_close(self) -> None:
        missing = self.config.missing_refs()
        if missing:
            QMessageBox.warning(
                self,
                "还有贴图引用丢失",
                "以下贴图在项目里找不到：\n\n"
                + "\n".join(f"· {message}" for message in missing)
                + "\n\n请先重新选择对应贴图，再保存。",
            )
            return
        try:
            written = self.config.save()
        except Exception as exc:
            QMessageBox.critical(self, "保存失败", str(exc))
            return
        self._dirty = False
        self.setWindowTitle("卡牌贴图配置")
        unreadable = self.config.unreadable_refs()
        if written:
            lines = "\n".join(f"· {path.relative_to(self.config.project_root)}" for path in written)
            text = f"卡牌贴图配置已保存：\n{lines}\n\n切回 Unity 后会自动重新导入。"
        else:
            text = "没有需要保存的修改。"
        if unreadable:
            text += (
                "\n\n注意：以下贴图还没有开启 Read/Write：\n"
                + "\n".join(f"· {path}" for path in unreadable)
                + "\n如果 Unity 提示贴图读不到，请执行菜单 Tools/美术/重新应用导入设置。"
            )
        QMessageBox.information(self, "保存成功", text)
        super().accept()

    def _confirm_discard(self) -> bool:
        return (
            QMessageBox.question(
                self,
                "放弃修改",
                "还有未保存的贴图修改，确定放弃吗？",
                QMessageBox.StandardButton.Yes | QMessageBox.StandardButton.No,
                QMessageBox.StandardButton.No,
            )
            == QMessageBox.StandardButton.Yes
        )

    def reject(self) -> None:
        if self._dirty and not self._confirm_discard():
            return
        self._dirty = False
        super().reject()

    def closeEvent(self, event) -> None:  # noqa: N802 - Qt 接口名
        if self._dirty and not self._confirm_discard():
            event.ignore()
            return
        self._dirty = False
        super().closeEvent(event)
