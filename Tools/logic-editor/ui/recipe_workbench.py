"""配方工坊：以表格为主的配方编辑器。

配方表占满窗口，类似 Excel：右键一行可「插入」（在它上方新增一条配方）或「修改」
（在它下方展开详细内容），也可以双击一行直接展开；表格最下方和上方按钮都能新增配方。
编号自动生成、不可手改。常用字段直接显示，Flag、附加卡、耗时等收进「高级设置」折叠区。

这个窗口只读写 ``CaseBundle.recipes``（以及保存时按现有 schema 写回 9 个 JSON），
所有字段都走下拉/列表选择器，避免手输 ID 打错。保存前会跑契约校验和设计规则检查，
有错误就拒绝落盘；警告照常允许保存。
"""

from __future__ import annotations

import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Callable

from PyQt6.QtCore import Qt, QTimer, pyqtSignal
from PyQt6.QtGui import QAction, QColor, QFont
from PyQt6.QtWidgets import (
    QAbstractItemView,
    QCheckBox,
    QComboBox,
    QFormLayout,
    QFrame,
    QGridLayout,
    QGroupBox,
    QHBoxLayout,
    QLabel,
    QLineEdit,
    QListWidget,
    QListWidgetItem,
    QMainWindow,
    QMenu,
    QMessageBox,
    QPlainTextEdit,
    QPushButton,
    QScrollArea,
    QSpinBox,
    QSplitter,
    QTableWidget,
    QTableWidgetItem,
    QVBoxLayout,
    QWidget,
)

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from checks import design_check  # noqa: E402
from schema import (  # noqa: E402
    ActionKind,
    CaseBundle,
    CaseStage,
    Recipe,
    Severity,
    save_bundle,
    validate_bundle,
)

ACTION_LABELS: dict[ActionKind, str] = {
    ActionKind.Investigate: "调查",
    ActionKind.Talk: "交谈",
    ActionKind.Go: "前往",
}

STAGE_LABELS: dict[CaseStage, str] = {
    CaseStage.Stage1: "阶段 1",
    CaseStage.Stage2: "阶段 2",
    CaseStage.NONE: "未设置（永远不可用）",
}

STAGE_SHORT: dict[CaseStage, str] = {
    CaseStage.Stage1: "阶段1",
    CaseStage.Stage2: "阶段2",
    CaseStage.NONE: "未设置",
}

OUTPUT_COLUMNS = [
    ("线索", 110),
    ("卡牌", 110),
    ("问题页", 76),
    ("剧情", 100),
    ("场景", 76),
    ("报纸", 64),
    ("标记", 100),
    ("消耗卡", 100),
    ("耗附加", 56),
]
TABLE_HEADERS = [
    "编号",
    "阶段",
    "动作",
    "操作（谁 · 做什么 · 对谁）",
    *[header for header, _width in OUTPUT_COLUMNS],
    "问题",
    "备注",
]
COLUMN_WIDTHS = [64, 50, 48, 260, *[width for _header, width in OUTPUT_COLUMNS], 44, 180]
PROBLEM_COLUMN = TABLE_HEADERS.index("问题")


@dataclass
class Catalog:
    """下拉/列表选择器可选的全部 ID 与展示文本。"""

    cards: list[tuple[str, str]]
    detectives: list[tuple[str, str]]
    scenes: list[tuple[str, str]]
    clues: list[tuple[str, str]]
    pages: list[tuple[str, str]]
    dialogues: list[tuple[str, str]]
    newspapers: list[tuple[str, str]]
    flags: list[tuple[str, str]]


@dataclass
class Names:
    """把 ID 翻成人话用的只读索引。"""

    cards: dict[str, str]
    clues: dict[str, str]
    pages: dict[str, str]
    dialogues: dict[str, str]
    newspapers: dict[str, str]
    dialogue_text: dict[str, str]


def _build_catalog(bundle: CaseBundle) -> Catalog:
    card_names = {card.id: card.display_name for card in bundle.cards}
    flags: set[str] = set()
    for recipe in bundle.recipes:
        flags.update(recipe.required_flags)
        flags.update(recipe.set_flags)
    for node in bundle.flow.nodes:
        flags.update(node.set_flags)
    return Catalog(
        cards=[(c.id, c.display_name) for c in bundle.cards],
        detectives=[(d.id, card_names.get(d.id, "")) for d in bundle.detectives],
        scenes=[(s.id, card_names.get(s.id, "")) for s in bundle.scenes],
        clues=[(c.id, c.text) for c in bundle.clues],
        pages=[(p.id, p.title) for p in bundle.question_pages],
        dialogues=[(d.id, d.title) for d in bundle.dialogues],
        newspapers=[(n.id, n.title) for n in bundle.newspapers],
        flags=[(flag, flag) for flag in sorted(flags)],
    )


def _build_names(bundle: CaseBundle) -> Names:
    return Names(
        cards={card.id: card.display_name for card in bundle.cards},
        clues={clue.id: clue.text for clue in bundle.clues},
        pages={page.id: page.title for page in bundle.question_pages},
        dialogues={dialogue.id: dialogue.title for dialogue in bundle.dialogues},
        newspapers={newspaper.id: newspaper.title for newspaper in bundle.newspapers},
        dialogue_text={
            dialogue.id: " ".join(
                part
                for line in dialogue.lines
                for part in (line.speaker, line.text)
                if part
            )
            for dialogue in bundle.dialogues
        },
    )


def _combo_label(value: str, label: str) -> str:
    if not label or label == value:
        return value
    return f"{value} · {label}"


def _with_name(names: dict[str, str], value: str | None, missing: str = "（引用不存在）") -> str:
    if not value:
        return ""
    name = names.get(value)
    return f"{value} {name}" if name else f"{value} {missing}"


def _short(text: str, limit: int = 24) -> str:
    text = text.replace("\n", " ").strip()
    return text if len(text) <= limit else text[: limit - 1] + "…"


def _card_short(names: Names, card_id: str | None, empty: str = "任意卡") -> str:
    if not card_id:
        return empty
    name = names.cards.get(card_id)
    return f"{card_id}「{name}」" if name else f"{card_id}「引用不存在」"


def _operation_short(names: Names, recipe: Recipe) -> str:
    detective = names.cards.get(recipe.required_detective_id or "", "")
    who = detective or ("任一" if not recipe.required_detective_id else recipe.required_detective_id)
    action = ACTION_LABELS.get(recipe.action, recipe.action.value)
    text = f"{who} · {action} · {_card_short(names, recipe.primary_card_id)}"
    if recipe.required_context_card_ids:
        text += " +" + ",".join(recipe.required_context_card_ids)
    return text


def _operation_tooltip(names: Names, recipe: Recipe) -> str:
    detective = _with_name(names.cards, recipe.required_detective_id) or "任一办案人"
    primary = _card_short(names, recipe.primary_card_id)
    lines = [
        f"办案人：{detective}",
        f"动作：{ACTION_LABELS.get(recipe.action, recipe.action.value)}（{recipe.action.value}）",
        f"对象：{primary}",
    ]
    if recipe.required_context_card_ids:
        lines.append(
            "附加卡："
            + "、".join(_with_name(names.cards, card_id) for card_id in recipe.required_context_card_ids)
        )
    else:
        lines.append("附加卡：无")
    if recipe.required_scene_id:
        lines.append(f"场景限制：{_with_name(names.cards, recipe.required_scene_id)}")
    if recipe.required_flags:
        lines.append("前置 flag：" + "、".join(recipe.required_flags))
    lines.append(f"阶段：{STAGE_LABELS.get(recipe.required_case_stage, str(recipe.required_case_stage))}")
    lines.append(f"优先级：{recipe.specificity}（精确卡 + 附加卡数 + flag 数）")
    return "\n".join(lines)


def _outputs_full(names: Names, recipe: Recipe) -> str:
    parts: list[str] = []
    if recipe.output_clue_ids:
        parts.append(
            "线索 "
            + "、".join(
                f"{clue_id}「{_short(names.clues.get(clue_id, '引用不存在'))}」"
                for clue_id in recipe.output_clue_ids
            )
        )
    if recipe.output_card_ids:
        parts.append("卡 " + "、".join(_with_name(names.cards, card_id) for card_id in recipe.output_card_ids))
    if recipe.set_flags:
        parts.append("flag " + "、".join(recipe.set_flags))
    if recipe.output_scene_id:
        parts.append("切场景 " + _with_name(names.cards, recipe.output_scene_id))
    if recipe.output_question_page_ids:
        parts.append(
            "问题页 "
            + "、".join(
                f"{page_id}「{_short(names.pages.get(page_id, '引用不存在'))}」"
                for page_id in recipe.output_question_page_ids
            )
        )
    if recipe.output_newspaper_id:
        parts.append("报纸 " + _with_name(names.newspapers, recipe.output_newspaper_id))
    if recipe.show_dialogue_ids:
        parts.append(
            "即时剧情 "
            + "、".join(
                f"{dialogue_id}「{_short(names.dialogues.get(dialogue_id, '引用不存在'))}」"
                for dialogue_id in recipe.show_dialogue_ids
            )
        )
    if recipe.consumed_card_ids:
        parts.append("消耗卡 " + "、".join(_with_name(names.cards, card_id) for card_id in recipe.consumed_card_ids))
    if recipe.consume_context_cards:
        parts.append("消耗全部附加卡")
    return "；".join(parts) or "（没有产出）"


def _named_list(values: list[str], formatter: Callable[[str], str]) -> str:
    return "、".join(formatter(value) for value in values)


def _output_cells(names: Names, recipe: Recipe) -> list[tuple[str, str]]:
    """产出表按类型拆列后，每列返回 (单元格文字, 悬浮提示)。"""

    clues = _named_list(
        recipe.output_clue_ids,
        lambda clue_id: f"{clue_id}「{_short(names.clues.get(clue_id, '引用不存在'))}」",
    )
    cards = _named_list(recipe.output_card_ids, lambda card_id: _card_short(names, card_id))
    pages = _named_list(
        recipe.output_question_page_ids,
        lambda page_id: f"{page_id}「{_short(names.pages.get(page_id, '引用不存在'))}」",
    )
    dialogues = _named_list(
        recipe.show_dialogue_ids,
        lambda dialogue_id: (
            f"{dialogue_id}「{_short(names.dialogues.get(dialogue_id, '引用不存在'))}」"
        ),
    )
    scene = _card_short(names, recipe.output_scene_id, empty="") if recipe.output_scene_id else ""
    newspaper = _with_name(names.newspapers, recipe.output_newspaper_id)
    flags = "、".join(recipe.set_flags)
    consumed = _named_list(
        recipe.consumed_card_ids, lambda card_id: _card_short(names, card_id)
    )
    consume_context = "是" if recipe.consume_context_cards else ""
    return [
        (clues, f"产出线索：{clues}" if clues else ""),
        (cards, f"产出卡牌：{cards}" if cards else ""),
        (pages, f"产出问题页：{pages}" if pages else ""),
        (dialogues, f"即时剧情：{dialogues}" if dialogues else ""),
        (scene, f"切换场景：{scene}" if scene else ""),
        (newspaper, f"产出报纸：{newspaper}" if newspaper else ""),
        (flags, f"设置标记：{flags}" if flags else ""),
        (consumed, f"消耗卡牌：{consumed}" if consumed else ""),
        (consume_context, "消耗全部附加卡" if consume_context else ""),
    ]


def _search_text(bundle: CaseBundle, names: Names, recipe: Recipe) -> str:
    parts: list[str] = [
        recipe.id,
        recipe.note,
        recipe.action.value,
        ACTION_LABELS.get(recipe.action, ""),
        recipe.required_case_stage.value,
        STAGE_SHORT.get(recipe.required_case_stage, ""),
        STAGE_LABELS.get(recipe.required_case_stage, ""),
    ]
    if recipe.required_detective_id:
        parts.extend([recipe.required_detective_id, names.cards.get(recipe.required_detective_id, "")])
    if recipe.primary_card_id:
        parts.extend([recipe.primary_card_id, names.cards.get(recipe.primary_card_id, "")])
    if recipe.required_scene_id:
        parts.extend([recipe.required_scene_id, names.cards.get(recipe.required_scene_id, "")])
    for card_id in recipe.required_context_card_ids + recipe.output_card_ids + recipe.consumed_card_ids:
        parts.extend([card_id, names.cards.get(card_id, "")])
    for clue_id in recipe.output_clue_ids:
        parts.extend([clue_id, names.clues.get(clue_id, "")])
    for page_id in recipe.output_question_page_ids:
        parts.append(page_id)
        page = next((p for p in bundle.question_pages if p.id == page_id), None)
        if page is not None:
            parts.extend([page.title, page.description])
    if recipe.output_scene_id:
        parts.extend([recipe.output_scene_id, names.cards.get(recipe.output_scene_id, "")])
    if recipe.output_newspaper_id:
        parts.extend([recipe.output_newspaper_id, names.newspapers.get(recipe.output_newspaper_id, "")])
    for dialogue_id in recipe.show_dialogue_ids:
        parts.extend(
            [
                dialogue_id,
                names.dialogues.get(dialogue_id, ""),
                names.dialogue_text.get(dialogue_id, ""),
            ]
        )
    parts.extend(recipe.required_flags)
    parts.extend(recipe.set_flags)
    return " ".join(part for part in parts if part).casefold()


def _summary_text(names: Names, recipe: Recipe) -> str:
    conditions = [f"阶段 {STAGE_SHORT.get(recipe.required_case_stage, recipe.required_case_stage.value)}"]
    if recipe.required_detective_id:
        conditions.append("办案人 " + _with_name(names.cards, recipe.required_detective_id))
    if recipe.required_scene_id:
        conditions.append("场景 " + _with_name(names.cards, recipe.required_scene_id))
    if recipe.required_context_card_ids:
        conditions.append(
            "附加卡 "
            + "、".join(_with_name(names.cards, card_id) for card_id in recipe.required_context_card_ids)
        )
    if recipe.required_flags:
        conditions.append("前置 flag " + "、".join(recipe.required_flags))
    return (
        f"操作：{_operation_short(names, recipe)}\n"
        f"条件：{' · '.join(conditions)}\n"
        f"产出：{_outputs_full(names, recipe)}"
    )


def _issue_belongs_to_recipe(issue_where: str, issue_message: str, recipe: Recipe) -> bool:
    if issue_where == f"recipe {recipe.id}" or issue_where == recipe.id:
        return True
    # id-format / duplicate-id 的 where 是表名或重复的 ID 本身。
    if issue_where in ("recipes", "recipes 表") and recipe.id in issue_message:
        return True
    return False


class IdPicker(QComboBox):
    """单值 ID 下拉：第一项是「不限/任意」，缺失引用也会列出并标注。"""

    def __init__(self, empty_label: str, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self._empty_label = empty_label
        self._choices: list[tuple[str, str]] = []
        self.setSizeAdjustPolicy(QComboBox.SizeAdjustPolicy.AdjustToMinimumContentsLengthWithIcon)
        self.setMinimumContentsLength(22)
        self._rebuild(None)

    def set_catalog(self, choices: list[tuple[str, str]]) -> None:
        self._choices = list(choices)
        self._rebuild(self.value())

    def set_value(self, value: str | None) -> None:
        self._rebuild(value)

    def value(self) -> str | None:
        data = self.currentData()
        return str(data) if data else None

    def _rebuild(self, current: str | None) -> None:
        blocked = self.blockSignals(True)
        try:
            self.clear()
            self.addItem(self._empty_label, "")
            ids: set[str] = set()
            for value, label in self._choices:
                ids.add(value)
                self.addItem(_combo_label(value, label), value)
                self.setItemData(
                    self.count() - 1,
                    label if label and label != value else value,
                    Qt.ItemDataRole.ToolTipRole,
                )
            if current and current not in ids:
                self.addItem(f"{current} · （引用不存在）", current)
            index = self.findData(current or "")
            self.setCurrentIndex(index if index >= 0 else 0)
        finally:
            self.blockSignals(blocked)


class IdListEditor(QWidget):
    """多值 ID 列表：从目录里选一项添加，可移除、上移、下移。"""

    changed = pyqtSignal()

    def __init__(
        self,
        allow_custom: bool = False,
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self._allow_custom = allow_custom
        self._choices: list[tuple[str, str]] = []
        self._labels: dict[str, str] = {}

        layout = QVBoxLayout(self)
        layout.setContentsMargins(0, 0, 0, 0)
        layout.setSpacing(3)

        first = QHBoxLayout()
        self.combo = QComboBox()
        self.combo.setSizeAdjustPolicy(QComboBox.SizeAdjustPolicy.AdjustToMinimumContentsLengthWithIcon)
        self.combo.setMinimumContentsLength(24)
        if allow_custom:
            self.combo.setEditable(True)
            self.combo.setInsertPolicy(QComboBox.InsertPolicy.NoInsert)
            line_edit = self.combo.lineEdit()
            if line_edit is not None:
                line_edit.setPlaceholderText("输入值后回车，或点「添加」")
                line_edit.returnPressed.connect(self.add_current)
        first.addWidget(self.combo, 1)
        self.add_button = QPushButton("添加")
        self.add_button.setFixedWidth(56)
        self.add_button.clicked.connect(lambda _checked=False: self.add_current())
        first.addWidget(self.add_button)
        layout.addLayout(first)

        self.list = QListWidget()
        self.list.setFixedHeight(82)
        self.list.setSelectionMode(QAbstractItemView.SelectionMode.SingleSelection)
        layout.addWidget(self.list)

        second = QHBoxLayout()
        self.remove_button = QPushButton("移除")
        self.remove_button.clicked.connect(lambda _checked=False: self._remove_selected())
        second.addWidget(self.remove_button)
        self.up_button = QPushButton("上移")
        self.up_button.clicked.connect(lambda _checked=False: self._move(-1))
        second.addWidget(self.up_button)
        self.down_button = QPushButton("下移")
        self.down_button.clicked.connect(lambda _checked=False: self._move(1))
        second.addWidget(self.down_button)
        second.addStretch(1)
        layout.addLayout(second)

        self.set_catalog([])

    def set_catalog(self, choices: list[tuple[str, str]]) -> None:
        self._choices = list(choices)
        self._labels = {value: label for value, label in self._choices}
        blocked = self.combo.blockSignals(True)
        saved_data = self.combo.currentData()
        saved_text = self.combo.currentText()
        try:
            self.combo.clear()
            for value, label in self._choices:
                self.combo.addItem(_combo_label(value, label), value)
                self.combo.setItemData(
                    self.combo.count() - 1,
                    label if label and label != value else value,
                    Qt.ItemDataRole.ToolTipRole,
                )
            if self._allow_custom:
                self.combo.setCurrentIndex(-1)
                self.combo.setEditText(saved_text)
                line_edit = self.combo.lineEdit()
                if line_edit is not None and not line_edit.placeholderText():
                    line_edit.setPlaceholderText("输入值后回车，或点「添加」")
            else:
                index = self.combo.findData(saved_data) if saved_data else -1
                if index < 0 and self.combo.count() > 0:
                    index = 0
                self.combo.setCurrentIndex(index)
        finally:
            self.combo.blockSignals(blocked)

    def set_values(self, values: list[str]) -> None:
        blocked = self.list.blockSignals(True)
        try:
            self.list.clear()
            for value in values:
                item = QListWidgetItem(self._label_for(value))
                item.setData(Qt.ItemDataRole.UserRole, value)
                item.setToolTip(self._label_for(value))
                self.list.addItem(item)
        finally:
            self.list.blockSignals(blocked)

    def values(self) -> list[str]:
        result: list[str] = []
        for row in range(self.list.count()):
            item = self.list.item(row)
            if item is not None:
                result.append(str(item.data(Qt.ItemDataRole.UserRole)))
        return result

    def _label_for(self, value: str) -> str:
        if value in self._labels:
            return _combo_label(value, self._labels[value])
        return f"{value} · （引用不存在）"

    def add_current(self) -> None:
        if self._allow_custom:
            value = self.combo.currentText().strip()
        else:
            data = self.combo.currentData()
            value = str(data) if data else ""
        if not value:
            return
        self.add_value(value)
        if self._allow_custom and self.combo.currentText().strip() == value:
            self.combo.setEditText("")

    def add_value(self, value: str) -> bool:
        value = value.strip()
        if not value:
            return False
        existing = self.values()
        if value in existing:
            self.list.setCurrentRow(existing.index(value))
            return False
        item = QListWidgetItem(self._label_for(value))
        item.setData(Qt.ItemDataRole.UserRole, value)
        item.setToolTip(self._label_for(value))
        self.list.addItem(item)
        self.list.setCurrentItem(item)
        self.list.scrollToItem(item)
        self.changed.emit()
        return True

    def _remove_selected(self) -> None:
        row = self.list.currentRow()
        if row < 0:
            return
        self.list.takeItem(row)
        self.changed.emit()

    def _move(self, delta: int) -> None:
        row = self.list.currentRow()
        if row < 0:
            return
        new_row = row + delta
        if new_row < 0 or new_row >= self.list.count():
            return
        item = self.list.takeItem(row)
        if item is None:
            return
        self.list.insertItem(new_row, item)
        self.list.setCurrentRow(new_row)
        self.changed.emit()


def _form_label(text: str, tooltip: str = "") -> QLabel:
    label = QLabel(text)
    label.setMinimumWidth(86)
    if tooltip:
        label.setToolTip(tooltip)
    return label


def _add_grid_pair(
    grid: QGridLayout,
    row: int,
    column: int,
    label_text: str,
    widget: QWidget,
    tooltip: str = "",
) -> None:
    """把一个「标签 + 控件」放在两列布局的第 column 组（0 或 1）。"""
    grid.addWidget(_form_label(label_text, tooltip), row, column * 2)
    grid.addWidget(widget, row, column * 2 + 1)


class RecipeEditorPanel(QWidget):
    """配方详细表单。常用字段平铺，程序性字段收进「高级设置」。

    每个控件变化都立即写回当前 Recipe 并发出 changed；展开/收起高级设置时
    发出 size_changed，让外面的表格行重新计算高度。
    """

    changed = pyqtSignal()
    size_changed = pyqtSignal()

    def __init__(self, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self._loading = False
        self.recipe: Recipe | None = None

        layout = QVBoxLayout(self)
        layout.setContentsMargins(2, 2, 2, 2)
        layout.setSpacing(10)

        # -- 基本信息（常用）---------------------------------------------
        self.id_edit = QLineEdit()
        self.id_edit.setReadOnly(True)
        self.id_edit.setToolTip("编号自动生成，不需要手动填写")
        self.note_edit = QLineEdit()
        self.note_edit.setPlaceholderText("写一句这条配方是做什么的，方便以后查找")
        self.note_edit.setToolTip("备注只在编辑器里显示，方便查找")
        self.action_combo = QComboBox()
        for action in (ActionKind.Investigate, ActionKind.Talk, ActionKind.Go):
            self.action_combo.addItem(ACTION_LABELS[action], action.value)
        self.action_combo.setToolTip("调查 / 交谈 / 前往")
        self.stage_combo = QComboBox()
        for stage in (CaseStage.Stage1, CaseStage.Stage2, CaseStage.NONE):
            self.stage_combo.addItem(STAGE_LABELS[stage], stage.value)
        self.stage_combo.setToolTip("这条配方只在对应阶段可用")
        self.detective = IdPicker("（不限办案人）")
        self.detective.setToolTip("空 = 任意办案人都能执行")
        self.scene = IdPicker("（不限场景）")
        self.scene.setToolTip("空 = 当前在哪个场景都能用")
        self.primary_card = IdPicker("（任意卡）")
        self.primary_card.setToolTip("行动对象。空 = 任意卡")

        basic_grid = QGridLayout()
        basic_grid.setContentsMargins(10, 14, 10, 10)
        basic_grid.setHorizontalSpacing(12)
        basic_grid.setVerticalSpacing(8)
        _add_grid_pair(basic_grid, 0, 0, "阶段", self.stage_combo, "这条配方只在对应阶段可用")
        _add_grid_pair(basic_grid, 0, 1, "动作", self.action_combo, "调查 / 交谈 / 前往")
        _add_grid_pair(basic_grid, 1, 0, "办案人", self.detective, "空 = 任意办案人都能执行")
        _add_grid_pair(basic_grid, 1, 1, "场景", self.scene, "空 = 当前在哪个场景都能用")
        _add_grid_pair(basic_grid, 2, 0, "操作对象", self.primary_card, "行动对象。空 = 任意卡")
        _add_grid_pair(basic_grid, 2, 1, "编号", self.id_edit, "编号自动生成，不需要手动填写")
        basic_grid.addWidget(_form_label("备注"), 3, 0)
        basic_grid.addWidget(self.note_edit, 3, 1, 1, 3)
        for column in (1, 3):
            basic_grid.setColumnStretch(column, 1)
        basic_box = QGroupBox("基本信息")
        basic_box.setLayout(basic_grid)
        layout.addWidget(basic_box)

        # -- 产出与效果（常用）-------------------------------------------
        self.output_clues = IdListEditor()
        self.output_cards = IdListEditor()
        self.output_pages = IdListEditor()
        self.dialogues = IdListEditor()

        out_grid = QGridLayout()
        out_grid.setContentsMargins(10, 14, 10, 10)
        out_grid.setHorizontalSpacing(12)
        out_grid.setVerticalSpacing(8)
        _add_grid_pair(out_grid, 0, 0, "产出线索", self.output_clues)
        _add_grid_pair(out_grid, 0, 1, "产出卡牌", self.output_cards)
        _add_grid_pair(out_grid, 1, 0, "产出问题页", self.output_pages)
        _add_grid_pair(out_grid, 1, 1, "即时剧情", self.dialogues)
        for column in (1, 3):
            out_grid.setColumnStretch(column, 1)
        out_box = QGroupBox("产出与效果")
        out_box.setLayout(out_grid)
        layout.addWidget(out_box)

        # -- 高级设置（默认折叠）-----------------------------------------
        self.context_cards = IdListEditor()
        self.context_cards.setToolTip("附加卡槽：提交的卡必须与本列表完全一致")
        self.consumed_cards = IdListEditor()
        self.consumed_cards.setToolTip("执行后从手中消耗的卡牌")
        self.required_flags = IdListEditor(allow_custom=True)
        self.required_flags.setToolTip("前置 flag：列表里的全部满足才可用。可手工输入新 flag。")
        self.set_flags = IdListEditor(allow_custom=True)
        self.set_flags.setToolTip("执行后设置的 flag。可手工输入新 flag。")
        self.output_scene = IdPicker("（不切换场景）")
        self.output_newspaper = IdPicker("（不出报纸）")
        self.time_spin = QSpinBox()
        self.time_spin.setRange(-1_000_000, 1_000_000)
        self.time_spin.setToolTip("每执行一次扣除的时间点（可为负）")
        self.consume_context = QCheckBox("执行后消耗全部附加卡")

        self.advanced_box = QGroupBox("高级设置")
        self.advanced_box.setCheckable(True)
        self.advanced_box.setChecked(False)
        self.advanced_box.setToolTip("点标题前的方框展开：Flag、附加卡、耗时等不常用字段")
        advanced_outer = QVBoxLayout(self.advanced_box)
        advanced_outer.setContentsMargins(10, 14, 10, 10)
        self.advanced_content = QWidget()
        adv_grid = QGridLayout(self.advanced_content)
        adv_grid.setContentsMargins(0, 0, 0, 0)
        adv_grid.setHorizontalSpacing(12)
        adv_grid.setVerticalSpacing(8)
        _add_grid_pair(adv_grid, 0, 0, "附加卡", self.context_cards, "提交时手里的卡必须与这些完全一致")
        _add_grid_pair(adv_grid, 0, 1, "消耗卡牌", self.consumed_cards, "执行后从手中消耗的卡牌")
        _add_grid_pair(adv_grid, 1, 0, "前置条件", self.required_flags, "前面的条件全部满足才可用")
        _add_grid_pair(adv_grid, 1, 1, "设置标记", self.set_flags, "执行后打开的开关")
        _add_grid_pair(adv_grid, 2, 0, "切换场景", self.output_scene, "执行后跳到哪个场景")
        _add_grid_pair(adv_grid, 2, 1, "产出报纸", self.output_newspaper, "执行后解锁的报纸")
        adv_grid.addWidget(_form_label("耗时"), 3, 0)
        time_row = QHBoxLayout()
        time_row.addWidget(self.time_spin)
        time_row.addWidget(self.consume_context, 1)
        adv_grid.addLayout(time_row, 3, 1, 1, 3)
        for column in (1, 3):
            adv_grid.setColumnStretch(column, 1)
        self.advanced_content.setVisible(False)
        advanced_outer.addWidget(self.advanced_content)
        layout.addWidget(self.advanced_box)
        self.advanced_box.toggled.connect(self._on_advanced_toggled)

        help_label = QLabel("改完点「完成」收起；每一步改动都会自动记录，窗口标题的 * 表示还没保存。")
        help_label.setWordWrap(True)
        help_label.setStyleSheet("color:#9c9384;")
        layout.addWidget(help_label)

        for widget in (
            self.id_edit.textChanged,
            self.note_edit.textChanged,
            self.action_combo.currentIndexChanged,
            self.stage_combo.currentIndexChanged,
            self.time_spin.valueChanged,
            self.consume_context.stateChanged,
            self.detective.currentIndexChanged,
            self.primary_card.currentIndexChanged,
            self.scene.currentIndexChanged,
            self.output_scene.currentIndexChanged,
            self.output_newspaper.currentIndexChanged,
            self.context_cards.changed,
            self.required_flags.changed,
            self.output_clues.changed,
            self.output_cards.changed,
            self.set_flags.changed,
            self.output_pages.changed,
            self.dialogues.changed,
            self.consumed_cards.changed,
        ):
            widget.connect(self._on_change)

        self.set_recipe(None)

    def _on_advanced_toggled(self, checked: bool) -> None:
        self.advanced_content.setVisible(checked)
        self.size_changed.emit()

    def refresh_catalogs(self, catalog: Catalog) -> None:
        """刷新下拉/列表可选项目；调用方随后应 set_recipe 一次以恢复当前值。"""
        self._loading = True
        try:
            self.primary_card.set_catalog(catalog.cards)
            self.detective.set_catalog(catalog.detectives)
            self.scene.set_catalog(catalog.scenes)
            self.output_scene.set_catalog(catalog.scenes)
            self.output_newspaper.set_catalog(catalog.newspapers)
            self.context_cards.set_catalog(catalog.cards)
            self.required_flags.set_catalog(catalog.flags)
            self.output_clues.set_catalog(catalog.clues)
            self.output_cards.set_catalog(catalog.cards)
            self.set_flags.set_catalog(catalog.flags)
            self.output_pages.set_catalog(catalog.pages)
            self.dialogues.set_catalog(catalog.dialogues)
            self.consumed_cards.set_catalog(catalog.cards)
        finally:
            self._loading = False

    def set_recipe(self, recipe: Recipe | None) -> None:
        self._loading = True
        try:
            self.recipe = recipe
            self.setEnabled(recipe is not None)
            if recipe is None:
                return
            self.id_edit.setText(recipe.id)
            self.note_edit.setText(recipe.note)
            action_index = self.action_combo.findData(recipe.action.value)
            self.action_combo.setCurrentIndex(action_index if action_index >= 0 else 0)
            stage_index = self.stage_combo.findData(recipe.required_case_stage.value)
            self.stage_combo.setCurrentIndex(stage_index if stage_index >= 0 else 0)
            self.time_spin.setValue(recipe.time_cost)
            self.consume_context.setChecked(recipe.consume_context_cards)
            self.detective.set_value(recipe.required_detective_id)
            self.primary_card.set_value(recipe.primary_card_id)
            self.scene.set_value(recipe.required_scene_id)
            self.context_cards.set_values(recipe.required_context_card_ids)
            self.required_flags.set_values(recipe.required_flags)
            self.output_clues.set_values(recipe.output_clue_ids)
            self.output_cards.set_values(recipe.output_card_ids)
            self.set_flags.set_values(recipe.set_flags)
            self.output_scene.set_value(recipe.output_scene_id)
            self.output_pages.set_values(recipe.output_question_page_ids)
            self.output_newspaper.set_value(recipe.output_newspaper_id)
            self.dialogues.set_values(recipe.show_dialogue_ids)
            self.consumed_cards.set_values(recipe.consumed_card_ids)
        finally:
            self._loading = False

    def _on_change(self, *_args: object) -> None:
        if self._loading or self.recipe is None:
            return
        self.commit()

    def commit(self) -> None:
        """把控件当前值写回 recipe。控件类型已经保证合法，因此这里不会抛校验异常。"""
        recipe = self.recipe
        if self._loading or recipe is None:
            return
        recipe.id = self.id_edit.text()
        recipe.note = self.note_edit.text()
        action_value = self.action_combo.currentData()
        if action_value is not None:
            recipe.action = ActionKind(str(action_value))
        stage_value = self.stage_combo.currentData()
        if stage_value is not None:
            recipe.required_case_stage = CaseStage(str(stage_value))
        recipe.time_cost = self.time_spin.value()
        recipe.consume_context_cards = self.consume_context.isChecked()
        recipe.required_detective_id = self.detective.value()
        recipe.primary_card_id = self.primary_card.value()
        recipe.required_scene_id = self.scene.value()
        recipe.required_context_card_ids = self.context_cards.values()
        recipe.required_flags = self.required_flags.values()
        recipe.output_clue_ids = self.output_clues.values()
        recipe.output_card_ids = self.output_cards.values()
        recipe.set_flags = self.set_flags.values()
        recipe.output_scene_id = self.output_scene.value()
        recipe.output_question_page_ids = self.output_pages.values()
        recipe.output_newspaper_id = self.output_newspaper.value()
        recipe.show_dialogue_ids = self.dialogues.values()
        recipe.consumed_card_ids = self.consumed_cards.values()
        self.changed.emit()


class RecipeWorkbenchWindow(QMainWindow):
    """独立配方工作台。可单独打开，也可从主编辑器工具栏打开并共用同一个 bundle。"""

    def __init__(
        self,
        bundle: CaseBundle,
        case_dir: Path | str,
        *,
        on_changed: Callable[[], None] | None = None,
        on_saved: Callable[[], None] | None = None,
        on_closed: Callable[[RecipeWorkbenchWindow], None] | None = None,
        standalone: bool = False,
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self.bundle = bundle
        self.case_dir = Path(case_dir)
        self._on_changed = on_changed
        self._on_saved = on_saved
        self._on_closed = on_closed
        self._standalone = standalone
        self.dirty = False
        self._current: Recipe | None = None
        self._rows: list[Recipe] = []
        self._row_by_obj: dict[int, int] = {}
        self._full_index: dict[int, int] = {}
        self._expanded_recipe: Recipe | None = None
        self._expanded_insert_row: int | None = None
        self._contract_report = validate_bundle(bundle)
        self._design_violations = design_check(bundle)
        self._names = _build_names(bundle)
        self._catalog = _build_catalog(bundle)
        self._base_title = f"配方工坊 — {self.case_dir.name}"

        self.setWindowTitle(self._base_title)
        self.resize(1480, 900)
        self.setMinimumSize(1100, 650)

        self._build_toolbar()
        self._build_ui()

        self.editor.refresh_catalogs(self._catalog)
        self._baseline_errors = self._error_keys()
        self.refresh_list(select_recipe=self.bundle.recipes[0] if self.bundle.recipes else None)

    # -- 界面 ---------------------------------------------------------------

    def _build_toolbar(self) -> None:
        bar = self.addToolBar("配方")
        assert bar is not None
        bar.setMovable(False)

        save_action = QAction("保存 (Ctrl+S)", self)
        save_action.setShortcut("Ctrl+S")
        save_action.triggered.connect(lambda _checked=False: self.save())
        bar.addAction(save_action)

        refresh_action = QAction("刷新 (F5)", self)
        refresh_action.setShortcut("F5")
        refresh_action.triggered.connect(lambda _checked=False: self.refresh_from_bundle())
        bar.addAction(refresh_action)

        bar.addSeparator()
        hint = QLabel("  右键配方 → 插入 / 修改 · 双击也能修改 · 保存前自动校验")
        hint.setStyleSheet("color:#b9b0a0;")
        bar.addWidget(hint)

    def _build_ui(self) -> None:
        self.search = QLineEdit()
        self.search.setPlaceholderText("搜索：编号 / 备注 / 卡牌 / 线索 / 剧情 / 产出…（空格分隔多个词）")
        self.search.setClearButtonEnabled(True)
        self.search.textChanged.connect(self._on_filter_changed)

        self.issues_only = QCheckBox("只看有问题")
        self.issues_only.stateChanged.connect(self._on_filter_changed)

        self.stage_filter = QComboBox()
        self.stage_filter.addItem("全部阶段", "")
        self.stage_filter.addItem(STAGE_SHORT[CaseStage.Stage1], CaseStage.Stage1.value)
        self.stage_filter.addItem(STAGE_SHORT[CaseStage.Stage2], CaseStage.Stage2.value)
        self.stage_filter.addItem(STAGE_SHORT[CaseStage.NONE], CaseStage.NONE.value)
        self.stage_filter.currentIndexChanged.connect(self._on_filter_changed)

        self.action_filter = QComboBox()
        self.action_filter.addItem("全部动作", "")
        for action in (ActionKind.Investigate, ActionKind.Talk, ActionKind.Go):
            self.action_filter.addItem(ACTION_LABELS[action], action.value)
        self.action_filter.currentIndexChanged.connect(self._on_filter_changed)

        self.count_label = QLabel("")
        self.count_label.setStyleSheet("color:#b9b0a0;")
        self.footer = QLabel("")
        self.footer.setStyleSheet("color:#b9b0a0;")

        self.table = QTableWidget(0, len(TABLE_HEADERS))
        self.table.setHorizontalHeaderLabels(TABLE_HEADERS)
        header = self.table.horizontalHeader()
        if header is not None:
            header.setStretchLastSection(True)
        for column, width in enumerate(COLUMN_WIDTHS):
            self.table.setColumnWidth(column, width)
        vertical = self.table.verticalHeader()
        if vertical is not None:
            vertical.setVisible(False)
        self.table.setEditTriggers(QAbstractItemView.EditTrigger.NoEditTriggers)
        self.table.setSelectionBehavior(QAbstractItemView.SelectionBehavior.SelectRows)
        self.table.setSelectionMode(QAbstractItemView.SelectionMode.SingleSelection)
        self.table.setAlternatingRowColors(True)
        self.table.setWordWrap(False)
        self.table.setToolTip("右键一行可以「插入」或「修改」；同条件时，表里靠前的配方先命中。")
        self.table.setContextMenuPolicy(Qt.ContextMenuPolicy.CustomContextMenu)
        self.table.customContextMenuRequested.connect(self._on_table_context_menu)
        self.table.itemSelectionChanged.connect(self._on_table_selection)
        self.table.itemDoubleClicked.connect(self._on_table_double_clicked)

        central = QWidget()
        layout = QVBoxLayout(central)
        layout.setContentsMargins(6, 6, 6, 6)
        layout.setSpacing(6)

        search_row = QHBoxLayout()
        search_row.addWidget(self.search, 1)
        search_row.addWidget(self.issues_only)
        layout.addLayout(search_row)

        filter_row = QHBoxLayout()
        filter_row.addWidget(QLabel("阶段"))
        filter_row.addWidget(self.stage_filter)
        filter_row.addSpacing(8)
        filter_row.addWidget(QLabel("动作"))
        filter_row.addWidget(self.action_filter)
        filter_row.addStretch(1)
        layout.addLayout(filter_row)

        button_row = QHBoxLayout()
        self.new_button = QPushButton("＋ 新增配方")
        self.new_button.setToolTip("在表格最下面新增一条配方")
        self.new_button.clicked.connect(lambda _checked=False: self.new_recipe())
        button_row.addWidget(self.new_button)
        self.duplicate_button = QPushButton("复制")
        self.duplicate_button.clicked.connect(lambda _checked=False: self.duplicate_recipe())
        button_row.addWidget(self.duplicate_button)
        self.delete_button = QPushButton("删除")
        self.delete_button.clicked.connect(lambda _checked=False: self.delete_recipe())
        button_row.addWidget(self.delete_button)
        button_row.addStretch(1)
        self.up_button = QPushButton("上移")
        self.up_button.setToolTip("提高在表内的命中顺序")
        self.up_button.clicked.connect(lambda _checked=False: self.move_recipe(-1))
        button_row.addWidget(self.up_button)
        self.down_button = QPushButton("下移")
        self.down_button.setToolTip("降低在表内的命中顺序")
        self.down_button.clicked.connect(lambda _checked=False: self.move_recipe(1))
        button_row.addWidget(self.down_button)
        layout.addLayout(button_row)

        layout.addWidget(self.count_label)
        layout.addWidget(self.table, 1)

        self.bottom_add_button = QPushButton("＋ 新增配方")
        self.bottom_add_button.setToolTip("在表格最下面新增一条配方")
        self.bottom_add_button.setStyleSheet(
            "QPushButton { background:#4a3b24; color:#ffe9bd; border:1px solid #80633a;"
            " padding:7px 12px; }"
            "QPushButton:hover { background:#57452a; }"
        )
        self.bottom_add_button.clicked.connect(lambda _checked=False: self.new_recipe())
        layout.addWidget(self.bottom_add_button)

        layout.addWidget(self.footer)
        self.setCentralWidget(central)

        # 这些标签只保留给旧调用方/测试读取，不再占用界面空间。
        self.header_label = QLabel("请选择一条配方")
        self.header_label.setStyleSheet("color:#e6c07a; font-size:15px; font-weight:bold; padding:2px;")
        self.summary_label = QLabel("")
        self.summary_label.setWordWrap(True)
        self.summary_label.setTextInteractionFlags(Qt.TextInteractionFlag.TextSelectableByMouse)
        self.summary_label.setStyleSheet("color:#c9bfa9; padding:2px;")
        self.issue_view = QPlainTextEdit()
        self.issue_view.setReadOnly(True)
        self.issue_view.setMaximumHeight(82)
        self.issue_view.setFont(QFont("Consolas", 9))
        self.issue_view.setLineWrapMode(QPlainTextEdit.LineWrapMode.WidgetWidth)
        for hidden in (self.header_label, self.summary_label, self.issue_view):
            hidden.setParent(self)
            hidden.setVisible(False)

        # 详细表单只有一份，平时挂在隐藏的宿主上，展开时放进表格下方的行里。
        self._editor_host = QWidget(self)
        self._editor_host.setVisible(False)
        self.editor = RecipeEditorPanel()
        self.editor.changed.connect(self._on_editor_changed)
        self.editor.size_changed.connect(self._resize_expanded_row)
        self.editor.setParent(self._editor_host)
        self.editor.hide()

    # -- 列表 / 选择 --------------------------------------------------------

    def _recompute_validation(self) -> None:
        self._contract_report = validate_bundle(self.bundle)
        self._design_violations = design_check(self.bundle)
        self._names = _build_names(self.bundle)

    def _recipe_problems(self, recipe: Recipe) -> list[tuple[str, str, str]]:
        problems: list[tuple[str, str, str]] = []
        for issue in self._contract_report.issues:
            if _issue_belongs_to_recipe(issue.where, issue.message, recipe):
                severity = "error" if issue.severity is Severity.Error else "warning"
                problems.append((severity, issue.code, issue.message))
        for violation in self._design_violations:
            if violation.where == recipe.id:
                problems.append((violation.severity, violation.code, violation.message))
        return problems

    def _total_counts(self) -> tuple[int, int]:
        contract_errors = len(self._contract_report.errors)
        contract_warnings = len(self._contract_report.warnings)
        design_errors = sum(1 for v in self._design_violations if v.severity == "error")
        design_warnings = len(self._design_violations) - design_errors
        return contract_errors + design_errors, contract_warnings + design_warnings

    def _error_keys(self) -> set[tuple[str, str, str, str]]:
        keys = {
            ("contract", issue.code, issue.where, issue.message)
            for issue in self._contract_report.errors
        }
        keys.update(
            ("drc", violation.code, violation.where, violation.message)
            for violation in self._design_violations
            if violation.severity == "error"
        )
        return keys

    def _recipe_error_keys(self) -> set[tuple[str, str, str, str]]:
        keys: set[tuple[str, str, str, str]] = set()
        for issue in self._contract_report.errors:
            if any(
                _issue_belongs_to_recipe(issue.where, issue.message, recipe)
                for recipe in self.bundle.recipes
            ):
                keys.add(("contract", issue.code, issue.where, issue.message))
        recipe_ids = {recipe.id for recipe in self.bundle.recipes}
        keys.update(
            ("drc", violation.code, violation.where, violation.message)
            for violation in self._design_violations
            if violation.severity == "error" and violation.where in recipe_ids
        )
        return keys

    def _blocking_keys(self) -> set[tuple[str, str, str, str]]:
        """配方相关的错误和本次编辑新出现的错误会阻止保存。

        其他表里原本就存在的错误（例如卡片 ID 格式）不归配方工坊管，
        保留显示但不阻断保存，否则打开数据就已经有错时根本改不了配方。
        """
        recipe_keys = self._recipe_error_keys()
        return {
            key
            for key in self._error_keys()
            if key in recipe_keys or key not in self._baseline_errors
        }

    def refresh_from_bundle(self) -> None:
        current = self._current
        self._catalog = _build_catalog(self.bundle)
        self.editor.refresh_catalogs(self._catalog)
        self.refresh_list(select_recipe=current)
        self.statusBar().showMessage("已从内存刷新", 3000)

    def refresh_list(
        self,
        select_recipe: Recipe | None = None,
        expand_recipe: Recipe | None = None,
    ) -> None:
        self._collapse_editor()
        self._recompute_validation()
        tokens = [token.casefold() for token in self.search.text().split()]
        stage = self.stage_filter.currentData()
        action = self.action_filter.currentData()
        only_issues = self.issues_only.isChecked()

        self._rows = []
        self._row_by_obj = {}
        self._full_index = {}
        table = self.table
        table.blockSignals(True)
        table.setRowCount(0)
        for full_index, recipe in enumerate(self.bundle.recipes, start=1):
            problems = self._recipe_problems(recipe)
            if stage and recipe.required_case_stage.value != str(stage):
                continue
            if action and recipe.action.value != str(action):
                continue
            if only_issues and not problems:
                continue
            if tokens:
                haystack = _search_text(self.bundle, self._names, recipe)
                if not all(token in haystack for token in tokens):
                    continue
            row = table.rowCount()
            table.insertRow(row)
            self._fill_row(row, recipe, problems)
            self._rows.append(recipe)
            self._row_by_obj[id(recipe)] = row
            self._full_index[id(recipe)] = full_index
        table.blockSignals(False)

        desired_row: int | None = None
        if select_recipe is not None:
            desired_row = self._row_by_obj.get(id(select_recipe))
        if desired_row is None and self._rows:
            desired_row = 0
        if desired_row is not None:
            table.blockSignals(True)
            table.setCurrentCell(desired_row, 0)
            table.selectRow(desired_row)
            table.blockSignals(False)
            selected = self._rows[desired_row]
            self._show_recipe(selected)
            if expand_recipe is selected:
                self.edit_recipe(selected)
        else:
            table.clearSelection()
            self._show_recipe(None)

        self._update_footer(len(self._rows))

    def _fill_row(
        self,
        row: int,
        recipe: Recipe,
        problems: list[tuple[str, str, str]] | None = None,
    ) -> None:
        problems = self._recipe_problems(recipe) if problems is None else problems
        error_count = sum(1 for severity, _code, _message in problems if severity == "error")
        warning_count = len(problems) - error_count
        problem_text = "错+警" if error_count and warning_count else "错" if error_count else "警" if warning_count else ""

        cells = [
            ("编号", recipe.id, f"配方 {recipe.id}（自动生成）"),
            ("阶段", STAGE_SHORT.get(recipe.required_case_stage, recipe.required_case_stage.value), STAGE_LABELS.get(recipe.required_case_stage, "")),
            ("动作", ACTION_LABELS.get(recipe.action, recipe.action.value), recipe.action.value),
            ("操作", _operation_short(self._names, recipe), _operation_tooltip(self._names, recipe)),
            *[
                (header, text, tooltip)
                for (header, _width), (text, tooltip) in zip(
                    OUTPUT_COLUMNS, _output_cells(self._names, recipe)
                )
            ],
            ("问题", problem_text, "\n".join(
                f"[{'错误' if severity == 'error' else '警告'}] {code}: {message}"
                for severity, code, message in problems
            )),
            ("备注", recipe.note.replace("\n", " "), recipe.note),
        ]
        for column, (_header, text, tooltip) in enumerate(cells):
            item = QTableWidgetItem(text)
            item.setToolTip(tooltip)
            if column == PROBLEM_COLUMN and problems:
                item.setForeground(QColor("#ff9db8" if error_count else "#f0c674"))
            self.table.setItem(row, column, item)

    def _update_footer(self, shown: int) -> None:
        errors, warnings = self._total_counts()
        blocking = len(self._blocking_keys())
        self.count_label.setText(f"显示 {shown} / {len(self.bundle.recipes)} 条")
        self.footer.setText(
            f"校验：{errors} 个错误 / {warnings} 个警告（{blocking} 个错误会阻止保存）"
        )
        self.footer.setStyleSheet("color:#ff9db8;" if blocking else "color:#9c9384;")

    def _on_filter_changed(self, *_args: object) -> None:
        self.refresh_list(select_recipe=self._current)

    # -- 表格行 ↔ 配方、展开编辑 -------------------------------------------

    def _table_row_for_base(self, base: int) -> int:
        if self._expanded_insert_row is not None and base >= self._expanded_insert_row:
            return base + 1
        return base

    def _recipe_at_table_row(self, row: int) -> Recipe | None:
        if row < 0:
            return None
        if self._expanded_insert_row is not None:
            if row == self._expanded_insert_row:
                return None
            if row > self._expanded_insert_row:
                row -= 1
        if 0 <= row < len(self._rows):
            return self._rows[row]
        return None

    def _select_recipe_row(self, recipe: Recipe) -> None:
        base = self._row_by_obj.get(id(recipe))
        if base is None:
            return
        row = self._table_row_for_base(base)
        self.table.blockSignals(True)
        try:
            self.table.setCurrentCell(row, 0)
            self.table.selectRow(row)
        finally:
            self.table.blockSignals(False)

    def _collapse_editor(self) -> None:
        row = self._expanded_insert_row
        if row is not None:
            # 先把表单摘出来，避免表格删除容器时连表单一起删掉。
            if self.editor.parent() is not self._editor_host:
                self.editor.setParent(self._editor_host)
            self.editor.hide()
            self.table.blockSignals(True)
            try:
                self.table.setCellWidget(row, 0, None)
                self.table.removeRow(row)
            finally:
                self.table.blockSignals(False)
        self._expanded_insert_row = None
        self._expanded_recipe = None

    def _resize_expanded_row(self) -> None:
        if self._expanded_insert_row is None:
            return
        container = self.table.cellWidget(self._expanded_insert_row, 0)
        if container is None:
            return
        layout = container.layout()
        if layout is not None:
            layout.activate()
        width = max(200, self.table.viewport().width() - 4)
        if container.hasHeightForWidth():
            height = container.heightForWidth(width)
        else:
            height = container.sizeHint().height()
        self.table.setRowHeight(self._expanded_insert_row, max(240, height))

    def edit_recipe(self, recipe: Recipe | None) -> None:
        if recipe is None:
            return
        if self._expanded_recipe is recipe:
            self._collapse_editor()
            return
        base = self._row_by_obj.get(id(recipe))
        if base is None:
            return
        self._collapse_editor()
        self._current = recipe
        self.editor.set_recipe(recipe)
        insert_at = base + 1
        self.table.insertRow(insert_at)
        self.table.setSpan(insert_at, 0, 1, self.table.columnCount())

        container = QWidget()
        box = QVBoxLayout(container)
        box.setContentsMargins(14, 12, 14, 14)
        box.setSpacing(8)
        head = QHBoxLayout()
        title = QLabel(f"修改配方 {recipe.id}")
        title.setStyleSheet("color:#f0d9a8; font-size:14px; font-weight:bold;")
        head.addWidget(title)
        head.addStretch(1)
        done = QPushButton("完成")
        done.setToolTip("收起详细内容；修改已经记录，记得保存")
        # 点击后延迟一行收起，避免在按钮自己的事件处理中删掉它的父容器。
        done.clicked.connect(lambda _checked=False: QTimer.singleShot(0, self._collapse_editor))
        head.addWidget(done)
        box.addLayout(head)
        box.addWidget(self.editor)
        self.editor.show()
        self.table.setCellWidget(insert_at, 0, container)
        self._expanded_recipe = recipe
        self._expanded_insert_row = insert_at
        self._select_recipe_row(recipe)
        self._resize_expanded_row()
        base_item = self.table.item(base, 0)
        if base_item is not None:
            self.table.scrollToItem(
                base_item, QAbstractItemView.ScrollHint.PositionAtTop
            )

    def _on_table_double_clicked(self, item: QTableWidgetItem | None) -> None:
        if item is None:
            return
        recipe = self._recipe_at_table_row(item.row())
        if recipe is not None:
            self.edit_recipe(recipe)

    def _on_table_context_menu(self, pos) -> None:
        row = self.table.rowAt(pos.y())
        recipe = self._recipe_at_table_row(row)
        if recipe is None:
            return
        if self._expanded_recipe is not None and self._expanded_recipe is not recipe:
            self._collapse_editor()
        self._select_recipe_row(recipe)
        self._show_recipe(recipe)
        menu = QMenu(self)
        menu.setToolTipsVisible(True)
        insert_action = menu.addAction("插入")
        insert_action.setToolTip("在这一行上方插入一条新配方")
        modify_action = menu.addAction("修改")
        modify_action.setToolTip("在这一行下方展开详细内容")
        chosen = menu.exec(self.table.viewport().mapToGlobal(pos))
        if chosen is insert_action:
            self.insert_recipe_above(recipe)
        elif chosen is modify_action:
            self.edit_recipe(recipe)

    def _on_table_selection(self) -> None:
        model = self.table.selectionModel()
        if model is None:
            return
        rows = model.selectedRows()
        if not rows:
            return
        recipe = self._recipe_at_table_row(rows[0].row())
        if recipe is None:
            if self._expanded_recipe is not None:
                self._select_recipe_row(self._expanded_recipe)
            return
        if self._expanded_recipe is not None and self._expanded_recipe is not recipe:
            self._collapse_editor()
            self._select_recipe_row(recipe)
        self._show_recipe(recipe)

    def _show_recipe(self, recipe: Recipe | None) -> None:
        self._current = recipe
        self.editor.set_recipe(recipe)
        if recipe is None:
            self.header_label.setText(
                "还没有配方，点「新增配方」开始" if not self.bundle.recipes else "没有匹配的配方"
            )
            self.summary_label.setText("")
            self.issue_view.setPlainText("")
            return
        self._update_header()
        self.summary_label.setText(_summary_text(self._names, recipe))
        self._update_issue_view()

    def _update_header(self) -> None:
        recipe = self._current
        if recipe is None:
            return
        self.header_label.setText(
            f"[{recipe.id}]  {STAGE_SHORT.get(recipe.required_case_stage, recipe.required_case_stage.value)}"
            f"  ·  {ACTION_LABELS.get(recipe.action, recipe.action.value)}"
            f"  ·  耗时 {recipe.time_cost}"
        )

    def _update_issue_view(self) -> None:
        recipe = self._current
        if recipe is None:
            return
        problems = self._recipe_problems(recipe)
        if not problems:
            self.issue_view.setPlainText("校验：此配方没有契约/DRC 问题。")
            self.issue_view.setStyleSheet("color:#7fd6b0;")
            return
        lines = [
            f"[{'错误' if severity == 'error' else '警告'}] {code}: {message}"
            for severity, code, message in problems
        ]
        self.issue_view.setPlainText("\n".join(lines))
        has_error = any(severity == "error" for severity, _code, _message in problems)
        self.issue_view.setStyleSheet("color:#ff9db8;" if has_error else "color:#f0c674;")

    def _on_editor_changed(self) -> None:
        recipe = self._current
        if recipe is None:
            return
        self._recompute_validation()
        base = self._row_by_obj.get(id(recipe))
        if base is not None:
            self._fill_row(self._table_row_for_base(base), recipe)
        # DRC 的可达性是全局的：别的配方的「问题」标记可能也跟着变，全部刷一遍。
        for other_base, other in enumerate(self._rows):
            if other is recipe:
                continue
            problems = self._recipe_problems(other)
            other_row = self._table_row_for_base(other_base)
            item = self.table.item(other_row, PROBLEM_COLUMN)
            if item is not None:
                error_count = sum(1 for severity, _code, _message in problems if severity == "error")
                warning_count = len(problems) - error_count
                item.setText("错+警" if error_count and warning_count else "错" if error_count else "警" if warning_count else "")
                if problems:
                    item.setForeground(QColor("#ff9db8" if error_count else "#f0c674"))
                else:
                    item.setData(Qt.ItemDataRole.ForegroundRole, None)
                item.setToolTip("\n".join(
                    f"[{'错误' if severity == 'error' else '警告'}] {code}: {message}"
                    for severity, code, message in problems
                ))
        self._update_header()
        self.summary_label.setText(_summary_text(self._names, recipe))
        self._update_issue_view()
        self._update_footer(len(self._rows))
        self._mark_dirty()

    def _mark_dirty(self) -> None:
        if not self.dirty:
            self.dirty = True
            self.setWindowTitle("* " + self._base_title)
        if self._on_changed is not None:
            self._on_changed()

    def resizeEvent(self, event) -> None:  # type: ignore[override]
        super().resizeEvent(event)
        if self._expanded_insert_row is not None:
            QTimer.singleShot(0, self._resize_expanded_row)

    # -- 增删改序 -----------------------------------------------------------

    def _next_recipe_id(self) -> str:
        numbers: list[int] = []
        for recipe in self.bundle.recipes:
            if recipe.id.startswith("R") and recipe.id[1:].isdigit():
                numbers.append(int(recipe.id[1:]))
        return f"R{(max(numbers) + 1) if numbers else 1:03d}"

    def _make_blank_recipe(self) -> Recipe:
        return Recipe(
            id=self._next_recipe_id(),
            note="新配方",
            action=ActionKind.Investigate,
            required_case_stage=CaseStage.Stage1,
        )

    def _reset_filters(self) -> None:
        widgets = (self.search, self.issues_only, self.stage_filter, self.action_filter)
        for widget in widgets:
            widget.blockSignals(True)
        try:
            self.search.clear()
            self.issues_only.setChecked(False)
            self.stage_filter.setCurrentIndex(0)
            self.action_filter.setCurrentIndex(0)
        finally:
            for widget in widgets:
                widget.blockSignals(False)

    def _after_added_recipe(self, recipe: Recipe) -> None:
        self._recompute_validation()
        self._catalog = _build_catalog(self.bundle)
        self.editor.refresh_catalogs(self._catalog)
        self._reset_filters()
        self.refresh_list(select_recipe=recipe, expand_recipe=recipe)
        self._mark_dirty()

    def new_recipe(self) -> None:
        recipe = self._make_blank_recipe()
        self.bundle.recipes.append(recipe)
        self._after_added_recipe(recipe)
        self.statusBar().showMessage(f"已在表尾新增 {recipe.id}", 3000)

    def insert_recipe_above(self, recipe: Recipe | None) -> None:
        if recipe is None or recipe not in self.bundle.recipes:
            return
        new = self._make_blank_recipe()
        index = self.bundle.recipes.index(recipe)
        self.bundle.recipes.insert(index, new)
        self._after_added_recipe(new)
        self.statusBar().showMessage(f"已在 {recipe.id} 上方插入 {new.id}", 3000)

    def duplicate_recipe(self) -> None:
        if self._current is None:
            return
        clone = self._current.model_copy(deep=True)
        clone.id = self._next_recipe_id()
        self.bundle.recipes.append(clone)
        self._recompute_validation()
        self.refresh_list(select_recipe=clone)
        self._mark_dirty()
        self.statusBar().showMessage(f"已复制为 {clone.id}", 3000)

    def delete_recipe(self) -> None:
        recipe = self._current
        if recipe is None:
            return
        answer = QMessageBox.question(
            self,
            "删除配方",
            f"删除 {recipe.id}？\n引用它的地方会立刻变成校验错误。",
            QMessageBox.StandardButton.Yes | QMessageBox.StandardButton.No,
            QMessageBox.StandardButton.No,
        )
        if answer != QMessageBox.StandardButton.Yes:
            return
        self.bundle.recipes.remove(recipe)
        self._recompute_validation()
        self.refresh_list()
        self._mark_dirty()
        self.statusBar().showMessage(f"已删除 {recipe.id}", 3000)

    def move_recipe(self, delta: int) -> None:
        recipe = self._current
        if recipe is None:
            return
        index = self.bundle.recipes.index(recipe)
        new_index = index + delta
        if new_index < 0 or new_index >= len(self.bundle.recipes):
            return
        self.bundle.recipes[index], self.bundle.recipes[new_index] = (
            self.bundle.recipes[new_index],
            self.bundle.recipes[index],
        )
        self._recompute_validation()
        self.refresh_list(select_recipe=recipe)
        self._mark_dirty()
        self.statusBar().showMessage(f"{recipe.id} 已移到表内第 {new_index + 1} 位", 3000)

    # -- 保存 ---------------------------------------------------------------

    def _problem_lines(self) -> list[str]:
        blocking = self._blocking_keys()
        errors: list[str] = []
        for issue in self._contract_report.errors:
            key = ("contract", issue.code, issue.where, issue.message)
            if key in blocking:
                errors.append(f"[错误] 契约 {issue.code}  {issue.where}  {issue.message}")
        for violation in self._design_violations:
            if violation.severity != "error":
                continue
            key = ("drc", violation.code, violation.where, violation.message)
            if key in blocking:
                errors.append(f"[错误] DRC {violation.code}  {violation.where}  {violation.message}")
        return errors

    def save(self) -> bool:
        self._recompute_validation()
        problems = self._problem_lines()
        if problems:
            shown = problems[:15]
            if len(problems) > len(shown):
                shown.append(f"……另有 {len(problems) - len(shown)} 条错误")
            QMessageBox.warning(self, "校验未通过，未保存", "\n".join(shown))
            self._update_issue_view()
            self._update_footer(len(self._rows))
            return False
        try:
            save_bundle(self.bundle, self.case_dir)
        except Exception as exc:
            QMessageBox.critical(self, "保存失败", str(exc))
            return False
        self.dirty = False
        self._baseline_errors = self._error_keys()
        self.setWindowTitle(self._base_title)
        if self._on_saved is not None:
            self._on_saved()
        self.statusBar().showMessage(f"已保存 → {self.case_dir}", 5000)
        return True

    def discard_and_close(self) -> None:
        """供主编辑器重新加载/导入前强制关窗使用。"""
        self.dirty = False
        self.close()

    def closeEvent(self, event) -> None:  # type: ignore[override]
        if self._standalone and self.dirty:
            answer = QMessageBox.question(
                self,
                "关闭配方工坊",
                "有未保存到磁盘的修改，确定关闭并丢弃吗？",
                QMessageBox.StandardButton.Yes | QMessageBox.StandardButton.No,
                QMessageBox.StandardButton.No,
            )
            if answer != QMessageBox.StandardButton.Yes:
                event.ignore()
                return
        if self._on_closed is not None:
            self._on_closed(self)
        super().closeEvent(event)
