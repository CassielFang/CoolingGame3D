"""《迷城双探》剧情逻辑编辑器（PyQt6）。

第一版能力：

  - 打开一个案件目录（``Assets/Resources/Cases/<案件>``）
  - 左侧树列出全部数据，点一条 → 右侧属性面板
  - 中间两张图：卡牌图（卡/线索/问题页 + 配方边）、剧情图（阶段链 + 门控）
  - 右侧属性面板**可直接改**：改完写回内存，``Ctrl+S`` 落盘成 JSON
  - 底部校验面板：跑 ``validate_bundle``，分错误/警告

还没做：新建/删除条目、拖拽改边、图上的多选编辑。先保证「看得到 + 改得动 + 存得下」。

用法::

    python Tools/logic-editor/ui/main.py
    python Tools/logic-editor/ui/main.py Assets/Resources/Cases/Chapter1
"""

from __future__ import annotations

import copy
import sys
import types
from dataclasses import dataclass
from enum import Enum
from pathlib import Path
from typing import Any, Callable, Union, get_args, get_origin

from PyQt6.QtCore import Qt, QTimer
from PyQt6.QtGui import QAction, QColor, QFont, QIcon, QPalette
from PyQt6.QtWidgets import (
    QAbstractItemView,
    QApplication,
    QComboBox,
    QHBoxLayout,
    QDialog,
    QDialogButtonBox,
    QFileDialog,
    QLabel,
    QMainWindow,
    QMenu,
    QMessageBox,
    QPlainTextEdit,
    QPushButton,
    QRadioButton,
    QSpinBox,
    QSplitter,
    QTableWidget,
    QTableWidgetItem,
    QTabWidget,
    QToolButton,
    QTreeWidget,
    QTreeWidgetItem,
    QVBoxLayout,
    QWidget,
)

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from pydantic.alias_generators import to_pascal  # noqa: E402

from schema import (  # noqa: E402
    ActionKind,
    Card,
    CardCategory,
    CaseBundle,
    Clue,
    Contract,
    Detective,
    DialogueScript,
    FlowNode,
    Newspaper,
    QuestionPage,
    Recipe,
    Scene,
    load_bundle,
    save_bundle,
    sources_of_clue,
    validate_bundle,
)
from ui.graph import GraphView  # noqa: E402

PROJECT_ROOT = Path(__file__).resolve().parents[3]
DEFAULT_CASE = PROJECT_ROOT / "Assets" / "Resources" / "Cases" / "Chapter1"
ICON_PATH = Path(__file__).resolve().parents[1] / "assets" / "icon.png"

#: 左侧树的分组：(标题, 数据种类)
#: 卡牌单独处理（要按类别分子组）；场景 / 办案人不单列——它们的扩展字段挂在对应卡上
GROUPS: list[tuple[str, str]] = [
    ("线索", "clues"),
    ("问题页", "question_pages"),
    ("配方", "recipes"),
    ("剧情", "dialogues"),
    ("报纸", "newspapers"),
    ("流程节点", "flow_nodes"),
]

#: 卡牌子组
CARD_SUBGROUPS: list[tuple[str, CardCategory]] = [
    ("地点", CardCategory.Location),
    ("物品", CardCategory.Item),
    ("人物", CardCategory.Person),
]

#: 左侧筛选复选框写在 QTreeWidgetItem 的 UserRole+1 上，和具体数据对象的 kind 区分开
FILTER_CARD_GROUP = "filter:card_group"
FILTER_CARD_CATEGORY = "filter:card_category"
FILTER_CLUES = "filter:clues"
FILTER_PAGES = "filter:question_pages"
#: 会出现在卡牌图里的行类型；这些行逐项带筛选复选框
FILTER_NODE_KINDS = frozenset({"cards", "clues", "question_pages"})

#: 新建时的 ID 前缀与位数
ID_PREFIX: dict[str, tuple[str, int]] = {
    "cards": ("I", 2),
    "clues": ("C", 2),
    "question_pages": ("Q", 2),
    "recipes": ("R", 3),
    "scenes": ("S", 2),
    "detectives": ("MP", 2),
    "dialogues": ("VN", 2),
    "newspapers": ("N", 2),
    "flow_nodes": ("ST", 1),
}


def get_items(bundle: CaseBundle, kind: str) -> list:
    if kind == "flow_nodes":
        return bundle.flow.nodes
    return getattr(bundle, kind)


def next_id(existing: list[str], prefix: str, width: int) -> str:
    numbers: list[int] = []
    for item in existing:
        if item.startswith(prefix) and item[len(prefix) :].isdigit():
            numbers.append(int(item[len(prefix) :]))
    return f"{prefix}{(max(numbers) + 1) if numbers else 1:0{width}d}"


def make_new(bundle: CaseBundle, kind: str) -> object:
    """给每种数据造一个最小合法对象（ID 自动取当前最大 +1）。"""
    prefix, width = ID_PREFIX[kind]
    if kind == "flow_nodes":
        ids = [n.id for n in bundle.flow.nodes]
        return FlowNode(id=next_id(ids, prefix, width), display_name="新阶段")
    ids = [item.id for item in get_items(bundle, kind)]
    new_id = next_id(ids, prefix, width)

    if kind == "cards":
        return Card(id=new_id, display_name="新卡牌", category=CardCategory.Item)
    if kind == "clues":
        return Clue(id=new_id, text="新线索")
    if kind == "question_pages":
        return QuestionPage(id=new_id, title="新问题页")
    if kind == "recipes":
        return Recipe(id=new_id, note="新配方", action=ActionKind.Investigate)
    if kind == "scenes":
        return Scene(id=new_id)
    if kind == "detectives":
        return Detective(id=new_id)
    if kind == "dialogues":
        return DialogueScript(id=new_id, title="新剧情")
    if kind == "newspapers":
        return Newspaper(id=new_id, title="新报纸", body="")
    raise ValueError(f"不认识的数据种类：{kind}")


def item_label(obj: object) -> str:
    for attr in ("display_name", "title", "text", "note"):
        value = getattr(obj, attr, None)
        if value:
            return str(value)[:34]
    # 场景 / 办案人这类扩展表没有名字，退回 Id
    return str(getattr(obj, "id", "") or type(obj).__name__)


ACTION_LABEL = {
    ActionKind.Investigate: "调查",
    ActionKind.Talk: "交谈",
    ActionKind.Go: "前往",
}


def describe_recipe(bundle: CaseBundle, recipe: Recipe) -> str:
    """把配方讲成人话：「R019：雪莉 交谈「塞德里克」，带着「染血的衣服？」」。"""
    cards = {card.id: card for card in bundle.cards}

    def card_name(card_id: str | None) -> str:
        if card_id and card_id in cards:
            return cards[card_id].display_name
        return card_id or "?"

    detective = card_name(recipe.required_detective_id) if recipe.required_detective_id else "任一办案人"
    action = ACTION_LABEL.get(recipe.action, recipe.action.value)
    text = f"{recipe.id}　{detective} {action}「{card_name(recipe.primary_card_id)}」"
    if recipe.required_context_card_ids:
        context = "、".join(card_name(c) for c in recipe.required_context_card_ids)
        text += f"，带着「{context}」"
    return text


def format_value(value: object) -> str:
    if value is None:
        return ""
    if isinstance(value, bool):
        return "true" if value else "false"
    if isinstance(value, Enum):
        return str(value.value)
    if isinstance(value, list):
        return ", ".join(format_value(v) for v in value)
    return str(value)


def parse_value(text: str, current: object) -> object:
    """按当前值的类型把输入框文本转回去。"""
    text = text.strip()
    if isinstance(current, bool):
        return text.lower() in ("true", "1", "是", "yes")
    if isinstance(current, int) and not isinstance(current, bool):
        return int(text) if text else 0
    if isinstance(current, Enum):
        return type(current)(text)
    if isinstance(current, list):
        if not text:
            return []
        for sep in ("，", ";", "；"):
            text = text.replace(sep, ",")
        return [part.strip() for part in text.split(",") if part.strip()]
    return text or None


def type_hint(value: object) -> str:
    if isinstance(value, Enum):
        return "（枚举，下拉选择）"
    if isinstance(value, bool):
        return "（true / false）"
    if isinstance(value, int):
        return "（整数）"
    if isinstance(value, list):
        return "（多个值，用逗号分隔；留空 = 空列表）"
    if value is None:
        return "（可留空）"
    return "（文本，可以多行）"


# ---------------------------------------------------------------------------
# Qt 小工具：PyQt6 的类型存根把很多访问器标成「可能返回 None」，
# 实际上构造完之后都不会是 None。这里集中收窄，免得每个调用点都写 if。
# ---------------------------------------------------------------------------


def tune_table(table: QTableWidget, widths: dict[int, int], editable: bool = False) -> QTableWidget:
    header = table.horizontalHeader()
    if header is not None:
        header.setStretchLastSection(True)
    for column, width in widths.items():
        table.setColumnWidth(column, width)
    vertical = table.verticalHeader()
    if vertical is not None:
        vertical.setVisible(False)
    # 默认禁用内联编辑，统一走双击弹窗；列表编辑器自己要能改，所以留了开关
    if not editable:
        table.setEditTriggers(QAbstractItemView.EditTrigger.NoEditTriggers)
    return table


def set_button_text(box: QDialogButtonBox, role, text: str) -> None:
    """Qt 自带按钮是英文的，换成中文。"""
    button = box.button(role)
    if button is not None:
        button.setText(text)


def set_cell_text(table: QTableWidget, row: int, column: int, text: str) -> None:
    item = table.item(row, column)
    if item is not None:
        item.setText(text)


def element_contract(annotation: Any) -> type[Contract] | None:
    """从类型注解里取出 Contract 子类（支持 ``X`` / ``list[X]`` / ``X | None``）。"""
    origin = get_origin(annotation)
    if origin is list:
        args = get_args(annotation)
        return element_contract(args[0]) if args else None
    if origin is Union or origin is types.UnionType:
        for arg in get_args(annotation):
            if arg is not type(None):
                return element_contract(arg)
        return None
    if isinstance(annotation, type) and issubclass(annotation, Contract):
        return annotation
    return None


def parse_by_annotation(text: str, annotation: Any) -> Any:
    """按字段注解把表格里的文本转回值（列表编辑器用）。"""
    text = text.strip()
    if isinstance(annotation, type):
        if issubclass(annotation, Enum):
            return annotation(text)
        if annotation is bool:
            return text.lower() in ("true", "1", "是", "yes")
        if annotation is int:
            return int(text) if text else 0
    # str / str | None：空字符串当 null
    return text or None


class FieldDialog(QDialog):
    """双击属性值 → 弹窗放大编辑。长文本、枚举、数字各给合适的控件。"""

    def __init__(self, key: str, value: object, parent: QWidget | None = None):
        super().__init__(parent)
        self.setWindowTitle(f"编辑 · {key}")
        self._original = value

        layout = QVBoxLayout(self)
        header = QLabel(f"<b>{key}</b>　<span style='color:#9c9384'>{type_hint(value)}</span>")
        header.setTextFormat(Qt.TextFormat.RichText)
        layout.addWidget(header)

        if isinstance(value, Enum):
            combo = QComboBox()
            for member in type(value):
                combo.addItem(str(member.value))
            combo.setCurrentText(str(value.value))
            self.editor: QWidget = combo
        elif isinstance(value, bool):
            combo = QComboBox()
            combo.addItems(["false", "true"])
            combo.setCurrentText("true" if value else "false")
            self.editor = combo
        elif isinstance(value, int):
            spin = QSpinBox()
            spin.setRange(-1_000_000, 1_000_000)
            spin.setValue(value)
            self.editor = spin
        else:
            text = QPlainTextEdit()
            text.setPlainText(format_value(value))
            text.setFont(QFont("Microsoft YaHei", 10))
            self.editor = text

        # 只有长文本才需要大窗口；枚举/布尔/数字给个小窗就够了，
        # 否则控件被 stretch 挤到中间，中间一大片空白
        if isinstance(self.editor, QPlainTextEdit):
            self.resize(760, 480)
            layout.addWidget(self.editor, 1)
        else:
            self.resize(440, 200)
            layout.addWidget(self.editor)
            layout.addStretch(1)

        buttons = QDialogButtonBox(
            QDialogButtonBox.StandardButton.Ok | QDialogButtonBox.StandardButton.Cancel
        )
        set_button_text(buttons, QDialogButtonBox.StandardButton.Ok, "确定")
        set_button_text(buttons, QDialogButtonBox.StandardButton.Cancel, "取消")
        buttons.accepted.connect(self.accept)
        buttons.rejected.connect(self.reject)
        layout.addWidget(buttons)

    def value(self) -> object:
        original = self._original
        if isinstance(original, Enum):
            return type(original)(self.editor.currentText())  # type: ignore[attr-defined]
        if isinstance(original, bool):
            return self.editor.currentText() == "true"  # type: ignore[attr-defined]
        if isinstance(original, int):
            return self.editor.value()  # type: ignore[attr-defined]
        return parse_value(self.editor.toPlainText(), original)  # type: ignore[attr-defined]


@dataclass
class _FieldRef:
    #: pydantic 模型实例（类型是动态的，用 Any 省掉一堆 model_fields 的类型报错）
    obj: Any
    field: str
    label: str


class ItemsDialog(QDialog):
    """编辑一组同类型的小结构（`Gate` 这种）。表格化，一行一个对象。

    有了它，`EnterGates` / `CompletedGate` 才能在编辑器里手动配 —— 不然「手动配流程」
    只是个口号：属性面板那时只能把整个列表显示成一段看不懂的文本。
    """

    def __init__(
        self,
        items: list[Any],
        cls: type,
        title: str,
        parent: QWidget | None = None,
        single: bool = False,
    ):
        super().__init__(parent)
        self.setWindowTitle(f"编辑 · {title}")
        self.resize(760, 400)
        self._cls = cls
        self._fields = list(cls.model_fields)
        self._single = single

        layout = QVBoxLayout(self)
        header = QLabel(f"<b>{title}</b>　<span style='color:#9c9384'>{cls.__name__} × {len(items)}</span>")
        header.setTextFormat(Qt.TextFormat.RichText)
        layout.addWidget(header)

        self.table = QTableWidget(0, len(self._fields))
        self.table.setHorizontalHeaderLabels([to_pascal(name) for name in self._fields])
        # 按字段类型给列宽：枚举值比较长（QuestionPageCompleted），别被截断
        widths: dict[int, int] = {}
        for index, name in enumerate(self._fields):
            annotation = cls.model_fields[name].annotation
            if isinstance(annotation, type) and issubclass(annotation, Enum):
                widths[index] = 190
            elif annotation is int:
                widths[index] = 80
            else:
                widths[index] = 220
        tune_table(self.table, widths, editable=True)
        layout.addWidget(self.table, 1)

        if not single:
            tools = QWidget()
            tools_layout = QHBoxLayout(tools)
            tools_layout.setContentsMargins(0, 0, 0, 0)
            for label, slot in (
                ("+ 添加", self._add_row),
                ("删除选中", self._remove_selected),
                ("上移", lambda: self._move(-1)),
                ("下移", lambda: self._move(1)),
            ):
                button = QPushButton(label)
                button.clicked.connect(slot)
                tools_layout.addWidget(button)
            tools_layout.addStretch(1)
            layout.addWidget(tools)

        buttons = QDialogButtonBox(
            QDialogButtonBox.StandardButton.Ok | QDialogButtonBox.StandardButton.Cancel
        )
        set_button_text(buttons, QDialogButtonBox.StandardButton.Ok, "确定")
        set_button_text(buttons, QDialogButtonBox.StandardButton.Cancel, "取消")
        buttons.accepted.connect(self.accept)
        buttons.rejected.connect(self.reject)
        layout.addWidget(buttons)

        for obj in items:
            self._append(obj)
        if not items and not single:
            self._append(self._blank())

    # -- 行操作 -------------------------------------------------------------

    def _blank(self) -> Any:
        """造一个最小合法对象：枚举取第一个值，其余给空。"""
        kwargs: dict[str, Any] = {}
        for name, info in self._cls.model_fields.items():
            annotation = info.annotation
            if isinstance(annotation, type) and issubclass(annotation, Enum):
                kwargs[name] = list(annotation)[0]
            elif annotation is bool:
                kwargs[name] = False
            elif annotation is int:
                kwargs[name] = 0
            else:
                kwargs[name] = ""
        return self._cls(**kwargs)

    def _append(self, obj: Any) -> None:
        row = self.table.rowCount()
        self.table.insertRow(row)
        for column, name in enumerate(self._fields):
            value = getattr(obj, name)
            if isinstance(value, Enum):
                combo = QComboBox()
                for member in type(value):
                    combo.addItem(str(member.value))
                combo.setCurrentText(str(value.value))
                self.table.setCellWidget(row, column, combo)
            elif isinstance(value, bool):
                combo = QComboBox()
                combo.addItems(["false", "true"])
                combo.setCurrentText("true" if value else "false")
                self.table.setCellWidget(row, column, combo)
            else:
                self.table.setItem(row, column, QTableWidgetItem(format_value(value)))

    def _add_row(self) -> None:
        self._append(self._blank())

    def _remove_selected(self) -> None:
        rows = sorted({index.row() for index in self.table.selectedIndexes()}, reverse=True)
        for row in rows:
            self.table.removeRow(row)
        if self.table.rowCount() == 0:
            self._append(self._blank())

    def _move(self, delta: int) -> None:
        rows = sorted({index.row() for index in self.table.selectedIndexes()})
        if len(rows) != 1:
            return
        row = rows[0]
        target = row + delta
        if not (0 <= target < self.table.rowCount()):
            return
        # 交换单元格内容（含 combo）
        for column in range(len(self._fields)):
            left = self.table.takeItem(row, column)
            right = self.table.takeItem(target, column)
            self.table.setItem(row, column, right if right is not None else QTableWidgetItem(""))
            self.table.setItem(target, column, left if left is not None else QTableWidgetItem(""))
            left_widget = self.table.cellWidget(row, column)
            right_widget = self.table.cellWidget(target, column)
            if left_widget is not None and right_widget is not None and isinstance(left_widget, QComboBox) and isinstance(right_widget, QComboBox):
                left_text, right_text = left_widget.currentText(), right_widget.currentText()
                left_widget.setCurrentText(right_text)
                right_widget.setCurrentText(left_text)
        self.table.selectRow(target)

    # -- 结果 ---------------------------------------------------------------

    def items(self) -> list[Any]:
        result: list[Any] = []
        for row in range(self.table.rowCount()):
            kwargs: dict[str, Any] = {}
            for column, name in enumerate(self._fields):
                widget = self.table.cellWidget(row, column)
                if isinstance(widget, QComboBox):
                    text = widget.currentText()
                else:
                    item = self.table.item(row, column)
                    text = item.text() if item is not None else ""
                kwargs[name] = parse_by_annotation(
                    text, self._cls.model_fields[name].annotation
                )
            result.append(self._cls(**kwargs))
        return result


class ImportDialog(QDialog):
    """导入前先看差异：会改什么、会不会删，再选模式。"""

    def __init__(
        self,
        bundle: object,
        parts: object,
        source: Path,
        review_count: int,
        parent: QWidget | None = None,
    ):
        super().__init__(parent)
        self.setWindowTitle("从 xlsx 导入")
        self.resize(860, 600)
        self._bundle = bundle
        self._parts = parts

        from importer.merge import TABLES

        layout = QVBoxLayout(self)

        head = QLabel(f"<b>来源</b>　{source}")
        head.setTextFormat(Qt.TextFormat.RichText)
        head.setWordWrap(True)
        layout.addWidget(head)

        mode_row = QWidget()
        mode_layout = QVBoxLayout(mode_row)
        mode_layout.setContentsMargins(0, 0, 0, 0)
        self.merge_radio = QRadioButton("合并：xlsx 里有值的字段才覆盖")
        self.replace_radio = QRadioButton("整体替换：完全以 xlsx 为准")
        self.merge_radio.setChecked(True)
        mode_layout.addWidget(self.merge_radio)
        mode_layout.addWidget(self.replace_radio)
        layout.addWidget(mode_row)

        self.summary = QLabel()
        self.summary.setStyleSheet("color:#c9bfa9; padding:4px;")
        layout.addWidget(self.summary)

        self.table = QTableWidget(0, 4)
        self.table.setHorizontalHeaderLabels(["表", "ID", "变化", "字段"])
        tune_table(self.table, {0: 100, 1: 110, 2: 80})
        layout.addWidget(self.table, 1)

        self.note = QLabel()
        self.note.setStyleSheet("color:#8b8478;")
        self.note.setWordWrap(True)
        layout.addWidget(self.note)

        buttons = QDialogButtonBox(
            QDialogButtonBox.StandardButton.Ok | QDialogButtonBox.StandardButton.Cancel
        )
        set_button_text(buttons, QDialogButtonBox.StandardButton.Ok, "导入到编辑器")
        set_button_text(buttons, QDialogButtonBox.StandardButton.Cancel, "取消")
        buttons.accepted.connect(self.accept)
        buttons.rejected.connect(self.reject)
        layout.addWidget(buttons)

        self._review_count = review_count
        self._table_labels = [label for label, _ in TABLES]
        self.merge_radio.toggled.connect(self._refresh)
        self.replace_radio.toggled.connect(self._refresh)
        self._refresh()

    def mode(self):
        from importer.merge import Mode

        return Mode.Replace if self.replace_radio.isChecked() else Mode.Merge

    def _refresh(self) -> None:
        from importer.merge import diff_parts

        diff = diff_parts(self._bundle, self._parts, self.mode())
        lines = diff.summary_lines()
        self.summary.setText(
            f"<b>模式：{'整体替换' if self.mode().value == 'replace' else '合并'}</b>　"
            f"共 {diff.total} 处变更<br/>" + " | ".join(lines)
        )
        self.summary.setTextFormat(Qt.TextFormat.RichText)

        self.table.setRowCount(0)
        for change in diff.changes[:400]:
            row = self.table.rowCount()
            self.table.insertRow(row)
            for column, text in enumerate(
                (change.table, change.obj_id, change.kind, change.detail)
            ):
                item = QTableWidgetItem(text)
                if change.kind == "新增":
                    item.setForeground(QColor("#7fd6b0"))
                elif change.kind == "删除":
                    item.setForeground(QColor("#e08ca8"))
                self.table.setItem(row, column, item)

        hidden = diff.total - min(diff.total, 400)
        extra = f"（只显示前 400 条，还有 {hidden} 条）" if hidden > 0 else ""
        self.note.setText(
            f"解析时记了 {self._review_count} 处需要人工确认的地方，导入不会自动解决它们。"
            f"  导入只影响 {len(self._table_labels)} 张表，"
            f"阶段流程 / 台词 / 报纸不动。{extra}"
        )


class PropertyPanel(QWidget):
    """通用字段编辑器：靠 pydantic 的 model_fields 反射，不为每种类型写表单。

    支持「一个主对象 + 若干扩展块」：地点卡额外挂它的场景数据、人物卡额外挂办案人立绘，
    这样左侧树里同一个 ID 不用列两次。
    """

    def __init__(self, on_changed) -> None:
        super().__init__()
        self.on_changed = on_changed
        self.target: object | None = None
        self._refs: list[_FieldRef | None] = []
        self._loading = False

        self.header = QLabel("（未选中）")
        self.header.setFont(QFont("Microsoft YaHei", 10))
        self.header.setStyleSheet("color:#e6c07a; padding:4px;")
        self.table = QTableWidget(0, 2)
        self.table.setHorizontalHeaderLabels(["字段", "值"])
        tune_table(self.table, {0: 170})
        self.table.itemDoubleClicked.connect(self._on_double_click)

        layout = QVBoxLayout(self)
        layout.setContentsMargins(0, 0, 0, 0)
        layout.addWidget(self.header)
        layout.addWidget(self.table)

    def show_object(
        self,
        obj: object | None,
        extras: list[tuple[str, object]] | None = None,
        notes: list[str] | None = None,
    ) -> None:
        self._loading = True
        self.target = obj
        self.table.setRowCount(0)
        self._refs.clear()
        if obj is None:
            self.header.setText("（未选中）")
            self._loading = False
            return

        self.header.setText(f"{type(obj).__name__} · {item_label(obj) or getattr(obj, 'id', '')}")
        self._add_block(obj)
        for caption, extra in extras or []:
            # 只列这个扩展块独有的字段：Id / DisplayName 这类和主对象重复的不再重复列一遍
            unique = [
                name
                for name in type(extra).model_fields  # type: ignore[attr-defined]
                if not (hasattr(obj, name) and getattr(obj, name) == getattr(extra, name))
            ]
            if not unique:
                continue
            self._add_caption(caption)
            self._add_block(extra, only=unique)
        if notes:
            self._add_caption("来源配方（只读，改配方才会变）")
            for text in notes:
                self._add_readonly_row(text)
        self._loading = False

    def _add_readonly_row(self, text: str) -> None:
        row = self.table.rowCount()
        self.table.insertRow(row)
        item = QTableWidgetItem(text)
        item.setFlags(Qt.ItemFlag.NoItemFlags)
        item.setForeground(QColor("#b9b0a0"))
        self.table.setItem(row, 0, item)
        self.table.setItem(row, 1, QTableWidgetItem(""))
        self.table.setSpan(row, 0, 1, 2)
        self._refs.append(None)

    def _add_caption(self, text: str) -> None:
        row = self.table.rowCount()
        self.table.insertRow(row)
        item = QTableWidgetItem(f"— {text} —")
        item.setFlags(Qt.ItemFlag.NoItemFlags)
        item.setForeground(QColor("#c9a227"))
        self.table.setItem(row, 0, item)
        self.table.setItem(row, 1, QTableWidgetItem(""))
        self._refs.append(None)

    def _add_block(self, obj: object, only: list[str] | None = None) -> None:
        for name in only if only is not None else type(obj).model_fields:  # type: ignore[attr-defined]
            value = getattr(obj, name)
            row = self.table.rowCount()
            self.table.insertRow(row)
            key_item = QTableWidgetItem(to_pascal(name))
            key_item.setFlags(key_item.flags() & ~Qt.ItemFlag.ItemIsEditable)
            key_item.setForeground(QColor("#9c9384"))
            value_item = QTableWidgetItem(format_value(value))
            value_item.setToolTip("双击打开大窗口编辑")
            self.table.setItem(row, 0, key_item)
            self.table.setItem(row, 1, value_item)
            self._refs.append(_FieldRef(obj, name, key_item.text()))

    def _ref_at(self, row: int) -> _FieldRef | None:
        if 0 <= row < len(self._refs):
            return self._refs[row]
        return None

    def _on_double_click(self, item: QTableWidgetItem) -> None:
        if item.column() != 1:
            return
        ref = self._ref_at(item.row())
        if ref is None:
            return
        current = getattr(ref.obj, ref.field)
        annotation = type(ref.obj).model_fields[ref.field].annotation

        # 嵌套结构（Gate 列表、单个 Gate）走对象编辑器，否则没法手动配流程
        element = element_contract(annotation)
        if element is not None:
            self._edit_items(ref, annotation, element, current)
            return

        dialog = FieldDialog(ref.label, current, self)
        if dialog.exec() != QDialog.DialogCode.Accepted:
            return
        try:
            setattr(ref.obj, ref.field, dialog.value())
        except Exception as exc:  # pydantic 校验失败
            QMessageBox.warning(self, "改不了", f"{ref.label} 的值不合法：\n{exc}")
            return
        self._refresh_row(ref)

    def _edit_items(self, ref: _FieldRef, annotation: Any, element: type[Contract], current: Any) -> None:
        is_list = get_origin(annotation) is list
        if is_list:
            dialog = ItemsDialog(list(current or []), element, ref.label, self)
        else:
            dialog = ItemsDialog(
                [current] if current is not None else [], element, ref.label, self, single=True
            )
        if dialog.exec() != QDialog.DialogCode.Accepted:
            return
        items = dialog.items()
        try:
            setattr(ref.obj, ref.field, items if is_list else (items[0] if items else None))
        except Exception as exc:
            QMessageBox.warning(self, "改不了", f"{ref.label} 的值不合法：\n{exc}")
            return
        self._refresh_row(ref)

    def _refresh_row(self, ref: _FieldRef) -> None:
        try:
            row = self._refs.index(ref)
        except ValueError:
            return
        self._loading = True
        set_cell_text(self.table, row, 1, format_value(getattr(ref.obj, ref.field)))
        self._loading = False
        self.on_changed()

    def apply_field(self, row: int, text: str) -> bool:
        """按行写入文本值（等价于弹窗点「确定」）。返回是否成功，供测试和脚本调用。"""
        ref = self._ref_at(row)
        if ref is None:
            return False
        current = getattr(ref.obj, ref.field)
        try:
            setattr(ref.obj, ref.field, parse_value(text, current))
        except Exception:
            return False
        self._loading = True
        set_cell_text(self.table, row, 1, format_value(getattr(ref.obj, ref.field)))
        self._loading = False
        self.on_changed()
        return True


class MainWindow(QMainWindow):
    def __init__(
        self,
        case_dir: Path,
        *,
        bundle: CaseBundle | None = None,
        on_changed: Callable[[], None] | None = None,
        on_saved: Callable[[], None] | None = None,
        on_reloaded: Callable[[CaseBundle], None] | None = None,
        on_closed: Callable[[MainWindow], None] | None = None,
        parent: QWidget | None = None,
    ) -> None:
        super().__init__(parent)
        self.case_dir = case_dir
        self.bundle: CaseBundle = bundle if bundle is not None else load_bundle(case_dir)
        self.dirty = False
        self._on_changed = on_changed
        self._on_saved = on_saved
        self._on_reloaded = on_reloaded
        self._on_closed = on_closed
        self._recipe_workbench: Any | None = None
        #: 左侧取消勾选的节点 id；树重建后靠它恢复每一行的勾选状态
        self._hidden_node_ids: set[str] = set()
        self._base_title = f"卡牌逻辑 — {case_dir.parent.name}/{case_dir.name}"

        self.setWindowTitle(self._base_title)
        self.resize(1600, 950)

        # 左：数据树（节点类别的勾选框只控制右侧「卡牌图」显示）
        self.tree = QTreeWidget()
        self.tree.setHeaderLabels(["数据（勾选=卡牌图显示）"])
        self.tree.setColumnWidth(0, 240)
        self.tree.setToolTip(
            "勾选或取消左侧类别，控制右侧「卡牌图」显示哪些节点；剧情图不受影响。"
        )
        self.tree.itemSelectionChanged.connect(self._on_tree_selection)
        self.tree.itemChanged.connect(self._on_tree_item_changed)

        # 中：图
        self.graph = GraphView()
        self.graph.nodeClicked.connect(lambda obj: self._on_node_clicked(obj, self.graph))
        self.tabs = QTabWidget()
        self.card_tab = QWidget()
        card_layout = QVBoxLayout(self.card_tab)
        card_layout.setContentsMargins(0, 0, 0, 0)
        card_layout.addWidget(self.graph)
        self.tabs.addTab(self.card_tab, "卡牌图")
        self.flow_graph = GraphView()
        self.flow_graph.nodeClicked.connect(
            lambda obj: self._on_node_clicked(obj, self.flow_graph)
        )
        flow_tab = QWidget()
        flow_layout = QVBoxLayout(flow_tab)
        flow_layout.setContentsMargins(0, 0, 0, 0)
        flow_layout.addWidget(self.flow_graph)
        self.tabs.addTab(flow_tab, "剧情图")

        # 右：属性
        self.props = PropertyPanel(self._mark_dirty)

        split = QSplitter(Qt.Orientation.Horizontal)
        split.addWidget(self.tree)
        split.addWidget(self.tabs)
        split.addWidget(self.props)
        split.setSizes([280, 900, 400])

        # 下：校验
        self.report = QPlainTextEdit()
        self.report.setReadOnly(True)
        self.report.setMaximumHeight(190)
        self.report.setFont(QFont("Consolas", 9))

        self.status = QLabel("")
        self._build_toolbar()

        central = QWidget()
        layout = QVBoxLayout(central)
        layout.setContentsMargins(6, 6, 6, 6)
        layout.addWidget(split, 1)
        layout.addWidget(QLabel("校验"))
        layout.addWidget(self.report)
        layout.addWidget(self.status)
        self.setCentralWidget(central)

        self._populate_tree()
        self.refresh_graphs()
        self.run_validation()

    # -- 工具栏 -------------------------------------------------------------

    def _build_toolbar(self) -> None:
        bar = self.addToolBar("主")
        assert bar is not None
        bar.setMovable(False)

        save = QAction("保存 (Ctrl+S)", self)
        save.setShortcut("Ctrl+S")
        save.triggered.connect(self.save)
        bar.addAction(save)

        reload_action = QAction("重新加载", self)
        reload_action.triggered.connect(self.reload)
        bar.addAction(reload_action)

        check = QAction("校验", self)
        check.triggered.connect(self.run_validation)
        bar.addAction(check)

        fit = QAction("适应窗口", self)
        fit.triggered.connect(self._fit_all)
        bar.addAction(fit)

        bar.addSeparator()

        new_button = QToolButton()
        new_button.setText("新建")
        new_button.setPopupMode(QToolButton.ToolButtonPopupMode.InstantPopup)
        menu = QMenu(new_button)
        for label, category in CARD_SUBGROUPS:
            short = label.split("（")[0]
            action = menu.addAction(f"{short}卡")
            assert action is not None
            action.triggered.connect(lambda _checked=False, c=category: self.create_card(c))
        menu.addSeparator()
        for title, kind in GROUPS:
            action = menu.addAction(title)
            assert action is not None
            action.triggered.connect(lambda _checked=False, k=kind: self.create_item(k))
        new_button.setMenu(menu)
        bar.addWidget(new_button)

        duplicate = QAction("复制 (Ctrl+D)", self)
        duplicate.setShortcut("Ctrl+Shift+D")
        duplicate.triggered.connect(self.duplicate_selected)
        bar.addAction(duplicate)

        remove = QAction("删除", self)
        remove.triggered.connect(self.delete_selected)
        bar.addAction(remove)

        bar.addSeparator()

        layout_button = QToolButton()
        layout_button.setText("布局")
        layout_button.setPopupMode(QToolButton.ToolButtonPopupMode.InstantPopup)
        layout_menu = QMenu(layout_button)
        layout_menu.addAction("分层（按依赖深度）", lambda: self.set_layout("layered"))
        layout_menu.addAction("按卡牌类别", lambda: self.set_layout("category"))
        layout_button.setMenu(layout_menu)
        bar.addWidget(layout_button)

        bar.addSeparator()

        import_button = QToolButton()
        import_button.setText("导入")
        import_button.setPopupMode(QToolButton.ToolButtonPopupMode.InstantPopup)
        import_menu = QMenu(import_button)
        import_menu.addAction("从设定集 xlsx 导入…", self.import_from_xlsx)
        later = import_menu.addAction("从文案 xlsx 导入…")  # 台词导入还没接
        if later is not None:
            later.setEnabled(False)
        import_button.setMenu(import_menu)
        bar.addWidget(import_button)

        bar.addSeparator()

        play_button = QToolButton()
        play_button.setText("自动播放")
        play_button.clicked.connect(self.auto_play)
        bar.addWidget(play_button)

        bar.addSeparator()
        hint = QLabel("  拖动/滚轮缩放 · 鼠标扫过节点看它的边 · 点节点看字段")
        hint.setStyleSheet("color:#8b8478;")
        bar.addWidget(hint)

    # -- 数据树 -------------------------------------------------------------

    def _populate_tree(self, select_id: str | None = None) -> None:
        self.tree.blockSignals(True)
        self.tree.clear()
        target: QTreeWidgetItem | None = None

        def add_child(parent: QTreeWidgetItem, obj: Any, kind: str) -> None:
            nonlocal target
            child = QTreeWidgetItem([f"{obj.id}  {item_label(obj)}"])
            child.setData(0, Qt.ItemDataRole.UserRole, obj)
            child.setData(0, Qt.ItemDataRole.UserRole + 1, kind)
            if kind in FILTER_NODE_KINDS:
                child.setFlags(child.flags() | Qt.ItemFlag.ItemIsUserCheckable)
                child.setCheckState(
                    0,
                    Qt.CheckState.Unchecked
                    if obj.id in self._hidden_node_ids
                    else Qt.CheckState.Checked,
                )
                child.setToolTip(
                    0, "取消勾选后，这个节点不会出现在右侧「卡牌图」里"
                )
            parent.addChild(child)
            if select_id is not None and getattr(obj, "id", None) == select_id:
                target = child

        def make_group(title: str, marker: str | None = None) -> QTreeWidgetItem:
            group = QTreeWidgetItem([title])
            group.setForeground(0, QColor("#e6c07a"))
            if marker is not None:
                group.setData(0, Qt.ItemDataRole.UserRole + 1, marker)
                group.setFlags(
                    group.flags()
                    | Qt.ItemFlag.ItemIsUserCheckable
                    | Qt.ItemFlag.ItemIsAutoTristate
                )
                group.setToolTip(
                    0, "勾选控制右侧「卡牌图」中是否显示此类节点（剧情图不受影响）"
                )
            self.tree.addTopLevelItem(group)
            return group

        cards = self.bundle.cards
        card_root = make_group(f"卡牌（{len(cards)}）", FILTER_CARD_GROUP)
        for label, category in CARD_SUBGROUPS:
            subset = [c for c in cards if c.category is category]
            sub = QTreeWidgetItem([f"{label}（{len(subset)}）"])
            sub.setForeground(0, QColor("#c9bfa9"))
            sub.setData(0, Qt.ItemDataRole.UserRole + 1, FILTER_CARD_CATEGORY)
            sub.setData(0, Qt.ItemDataRole.UserRole + 2, category.value)
            sub.setFlags(
                sub.flags()
                | Qt.ItemFlag.ItemIsUserCheckable
                | Qt.ItemFlag.ItemIsAutoTristate
            )
            sub.setToolTip(0, "取消勾选后，卡牌图隐藏该类别的卡牌")
            card_root.addChild(sub)
            for card in subset:
                add_child(sub, card, "cards")

        for title, kind in GROUPS:
            items = get_items(self.bundle, kind)
            marker = None
            if kind == "clues":
                marker = FILTER_CLUES
            elif kind == "question_pages":
                marker = FILTER_PAGES
            group = make_group(f"{title}（{len(items)}）", marker)
            for obj in items:
                add_child(group, obj, kind)

        self.tree.expandAll()
        self.tree.blockSignals(False)
        if target is not None:
            self.tree.setCurrentItem(target)
            self.tree.scrollToItem(target)
            self._show_object(target.data(0, Qt.ItemDataRole.UserRole))

    def _show_object(self, obj: Any) -> None:
        self.props.show_object(obj, self._extras_for(obj), self._notes_for(obj))

    def _notes_for(self, obj: Any) -> list[str]:
        """线索不存来源，来源就是产出它的配方——选中线索时把配方讲给人看。"""
        if isinstance(obj, Clue):
            return [
                describe_recipe(self.bundle, recipe)
                for recipe in sources_of_clue(self.bundle, obj.id)
            ]
        return []

    def _extras_for(self, obj: Any) -> list[tuple[str, object]]:
        """地点卡带出它的场景数据，人物卡带出办案人立绘——树里就不必列两份。"""
        if not isinstance(obj, Card):
            return []
        extras: list[tuple[str, object]] = []
        if obj.category is CardCategory.Location:
            scene = next((s for s in self.bundle.scenes if s.id == obj.id), None)
            if scene is not None:
                extras.append(("场景数据", scene))
        elif obj.category is CardCategory.Person:
            detective = next((d for d in self.bundle.detectives if d.id == obj.id), None)
            if detective is not None:
                extras.append(("办案人数据", detective))
        return extras

    def showEvent(self, event) -> None:  # type: ignore[override]
        super().showEvent(event)
        # 窗口尺寸定下来之后再 fit 一次，否则会按构造时的默认小尺寸算缩放
        QTimer.singleShot(0, self._fit_all)

    def _on_tree_selection(self) -> None:
        items = self.tree.selectedItems()
        if not items:
            return
        obj = items[0].data(0, Qt.ItemDataRole.UserRole)
        if obj is not None:
            self._show_object(obj)
            self._highlight_all(getattr(obj, "id", None))

    def _selected(self) -> tuple[str | None, object | None]:
        items = self.tree.selectedItems()
        if not items:
            return None, None
        node = items[0]
        return (
            node.data(0, Qt.ItemDataRole.UserRole + 1),
            node.data(0, Qt.ItemDataRole.UserRole),
        )

    # -- 增删 ---------------------------------------------------------------

    def create_item(self, kind: str) -> None:
        obj: Any = make_new(self.bundle, kind)
        get_items(self.bundle, kind).append(obj)
        self._after_change(f"已新建 {obj.id}", obj.id)

    def create_card(self, category: CardCategory) -> None:
        """新建卡牌。地点卡会顺手建一条场景数据，否则它就没有背景可设。"""
        prefix = {
            CardCategory.Location: "S",
            CardCategory.Item: "I",
            CardCategory.Person: "P",
        }[category]
        name = {
            CardCategory.Location: "新地点",
            CardCategory.Item: "新物品",
            CardCategory.Person: "新人物",
        }[category]
        new_id = next_id([c.id for c in self.bundle.cards], prefix, 2)
        card = Card(id=new_id, display_name=name, category=category)
        self.bundle.cards.append(card)
        if category is CardCategory.Location:
            self.bundle.scenes.append(Scene(id=new_id))
        self._after_change(f"已新建 {new_id}", new_id)

    def duplicate_selected(self) -> None:
        kind, obj = self._selected()
        if obj is None or kind is None:
            return
        clone: Any = copy.deepcopy(obj)
        prefix, width = ID_PREFIX[kind]
        clone.id = next_id([item.id for item in get_items(self.bundle, kind)], prefix, width)
        get_items(self.bundle, kind).append(clone)
        self._after_change(f"已复制为 {clone.id}", clone.id)

    def delete_selected(self) -> None:
        kind, obj = self._selected()
        if obj is None or kind is None:
            return
        answer = QMessageBox.question(
            self,
            "删除",
            f"删除 {getattr(obj, 'id', '?')}？\n引用了它的地方会立刻变成校验错误。",
            QMessageBox.StandardButton.Yes | QMessageBox.StandardButton.No,
            QMessageBox.StandardButton.No,
        )
        if answer != QMessageBox.StandardButton.Yes:
            return
        # 删卡牌时把它挂着的场景 / 办案人数据一起删掉，否则会留下孤儿
        if kind == "cards" and isinstance(obj, Card):
            if obj.category is CardCategory.Location:
                self.bundle.scenes = [s for s in self.bundle.scenes if s.id != obj.id]
            elif obj.category is CardCategory.Person:
                self.bundle.detectives = [d for d in self.bundle.detectives if d.id != obj.id]
        get_items(self.bundle, kind).remove(obj)
        self._after_change(f"已删除 {getattr(obj, 'id', '')}", None)

    def _after_change(self, message: str, select_id: str | None) -> None:
        self._mark_dirty()
        self._populate_tree(select_id)
        self.refresh_graphs()
        self.run_validation()
        self.status.setText(message)

    def get_kind(self, kind: str) -> list:
        """给测试用的便捷入口。"""
        return get_items(self.bundle, kind)

    # -- 图 -----------------------------------------------------------------

    def refresh_graphs(self) -> None:
        self._refresh_card_graph()
        self.flow_graph.show_flow_graph(self.bundle)

    def _refresh_card_graph(self) -> None:
        self.graph.show_card_graph(self.bundle, hidden_node_ids=self._hidden_node_ids)

    def _sync_hidden_from_tree(self) -> None:
        """以左侧复选框为准，重算哪些节点该从卡牌图隐藏。"""
        hidden: set[str] = set()
        for item in self._iter_tree_items():
            if item.data(0, Qt.ItemDataRole.UserRole + 1) not in FILTER_NODE_KINDS:
                continue
            obj = item.data(0, Qt.ItemDataRole.UserRole)
            if obj is None:
                continue
            if item.checkState(0) != Qt.CheckState.Checked:
                hidden.add(obj.id)
        self._hidden_node_ids = hidden

    def _on_tree_item_changed(self, item: QTreeWidgetItem, column: int) -> None:
        """左侧筛选复选框变化 → 重画卡牌图；父级三态由 Qt 自动维护。"""
        if column != 0:
            return
        marker = item.data(0, Qt.ItemDataRole.UserRole + 1)
        if marker not in (
            FILTER_CARD_GROUP,
            FILTER_CARD_CATEGORY,
            FILTER_CLUES,
            FILTER_PAGES,
            *FILTER_NODE_KINDS,
        ):
            return
        self._sync_hidden_from_tree()
        self._refresh_card_graph()

    def _fit_all(self) -> None:
        self.graph._fit()
        self.flow_graph._fit()

    def set_layout(self, mode: str) -> None:
        self.graph.layout_mode = mode
        self._refresh_card_graph()
        self.status.setText("布局：分层" if mode == "layered" else "布局：按类别")

    def _on_node_clicked(self, obj: Any, view: GraphView) -> None:
        if obj is None:  # 点空白：取消高亮
            view.highlight(None)
            return
        self._show_object(obj)
        view.highlight(getattr(obj, "id", None))
        self._select_in_tree(obj)

    def _highlight_all(self, key: str | None) -> None:
        for view in (self.graph, self.flow_graph):
            view.highlight(key)

    def _iter_tree_items(self):
        """深度优先遍历整棵树（卡牌现在在第三层：卡牌 → 类别 → 具体卡）。"""

        def walk(item: QTreeWidgetItem):
            yield item
            for index in range(item.childCount()):
                child = item.child(index)
                if child is not None:
                    yield from walk(child)

        for index in range(self.tree.topLevelItemCount()):
            top = self.tree.topLevelItem(index)
            if top is not None:
                yield from walk(top)

    def _select_in_tree(self, obj: Any) -> None:
        for item in self._iter_tree_items():
            if item.data(0, Qt.ItemDataRole.UserRole) is obj:
                self.tree.blockSignals(True)
                self.tree.setCurrentItem(item)
                self.tree.scrollToItem(item)
                self.tree.blockSignals(False)
                return

    # -- 校验与保存 ---------------------------------------------------------

    def run_validation(self) -> None:
        from checks import design_check

        result = validate_bundle(self.bundle)
        design = design_check(self.bundle)
        lines: list[str] = []
        for issue in result.errors:
            lines.append(f"[错误] {issue.code}  {issue.where}  {issue.message}")
        for issue in result.warnings:
            lines.append(f"[警告] {issue.code}  {issue.where}  {issue.message}")
        if design:
            lines.append("")
            lines.append("—— 设计规则检查（DRC）——")
            for violation in design:
                lines.append(str(violation))
        if not lines:
            lines.append("没有发现问题")
        self.report.setPlainText("\n".join(lines))
        design_errors = sum(1 for v in design if v.severity == "error")
        design_warnings = len(design) - design_errors
        self.status.setText(
            f"{'有错误' if not result.ok or design_errors else '通过'} — "
            f"契约 {len(result.errors)} 错 / {len(result.warnings)} 警　"
            f"DRC {design_errors} 违例 / {design_warnings} 警告　"
            f"卡 {len(self.bundle.cards)} · 线索 {len(self.bundle.clues)} · "
            f"配方 {len(self.bundle.recipes)} · 问题页 {len(self.bundle.question_pages)}"
        )
        self.report_error_count = len(result.errors) + design_errors

    def _mark_dirty(self) -> None:
        self.dirty = True
        self.setWindowTitle("* " + self._base_title)
        if self._on_changed is not None:
            self._on_changed()

    def _notify_saved(self) -> None:
        if self._on_saved is not None:
            self._on_saved()

    def save(self) -> None:
        try:
            save_bundle(self.bundle, self.case_dir)
        except Exception as exc:
            QMessageBox.critical(self, "保存失败", str(exc))
            return
        self.dirty = False
        self.setWindowTitle(self._base_title)
        self.status.setText(f"已保存 → {self.case_dir}")
        self._notify_saved()

    def auto_play(self) -> None:
        """让理想玩家跑一遍，把过程显示出来——流程通不通、卡在哪。"""
        from play import auto_play as run_play

        result = run_play(self.bundle)
        dialog = QDialog(self)
        dialog.setWindowTitle("自动播放（理想玩家）")
        dialog.resize(940, 680)
        layout = QVBoxLayout(dialog)
        text = QPlainTextEdit()
        text.setReadOnly(True)
        text.setPlainText(result.text())
        text.setFont(QFont("Consolas", 9))
        layout.addWidget(text)
        buttons = QDialogButtonBox(QDialogButtonBox.StandardButton.Ok)
        set_button_text(buttons, QDialogButtonBox.StandardButton.Ok, "关闭")
        buttons.accepted.connect(dialog.accept)
        layout.addWidget(buttons)
        dialog.exec()

    # -- 配方工坊 -----------------------------------------------------------

    def open_recipe_workbench(self) -> None:
        if self._recipe_workbench is not None:
            self._recipe_workbench.show()
            self._recipe_workbench.raise_()
            self._recipe_workbench.activateWindow()
            return
        from ui.recipe_workbench import RecipeWorkbenchWindow

        window = RecipeWorkbenchWindow(
            self.bundle,
            self.case_dir,
            on_changed=self._on_workbench_changed,
            on_saved=self._on_workbench_saved,
            on_closed=self._on_workbench_closed,
            parent=self,
        )
        self._recipe_workbench = window
        window.show()

    def _on_workbench_changed(self) -> None:
        self._mark_dirty()

    def _on_workbench_saved(self) -> None:
        self.dirty = False
        self.setWindowTitle(self._base_title)
        self.run_validation()
        self.status.setText(f"已保存 → {self.case_dir}")
        self._notify_saved()

    def _on_workbench_closed(self, window: Any) -> None:
        if self._recipe_workbench is window:
            self._recipe_workbench = None
        self._populate_tree()
        self.refresh_graphs()
        self.run_validation()

    # -- 卡牌贴图 -----------------------------------------------------------

    def open_card_art(self) -> None:
        """按卡牌配置正面贴图，并配置全项目通用的卡背贴图。"""
        from ui.card_art_dialog import CardArtDialog

        labels = {category: label for label, category in CARD_SUBGROUPS}
        cards = [
            (card.id, card.display_name, labels.get(card.category, str(card.category)))
            for card in self.bundle.cards
        ]
        dialog = CardArtDialog(self.case_dir, cards, self)
        if dialog.exec() == QDialog.DialogCode.Accepted:
            self.status.setText("卡牌贴图已保存，切回 Unity 后会自动重新导入。")

    def closeEvent(self, event) -> None:  # type: ignore[override]
        if self._on_closed is not None:
            self._on_closed(self)
        super().closeEvent(event)

    def _close_recipe_workbench(self) -> None:
        window = self._recipe_workbench
        if window is None:
            return
        self._recipe_workbench = None
        window.discard_and_close()

    def reload(self) -> None:
        self._close_recipe_workbench()
        self.bundle = load_bundle(self.case_dir)
        self.dirty = False
        self.setWindowTitle(self._base_title)
        self.props.show_object(None)
        self._populate_tree()
        self.refresh_graphs()
        self.run_validation()
        self.status.setText("已重新加载")
        if self._on_reloaded is not None:
            self._on_reloaded(self.bundle)

    def import_from_xlsx(self) -> None:
        """从设定集 xlsx 导入。只影响 6 张表，不自动存盘。"""
        from importer.merge import apply_parts
        from importer.settei import SOURCE_XLSX, ReviewLog, import_parts

        start = str(SOURCE_XLSX) if SOURCE_XLSX.exists() else str(PROJECT_ROOT / "Documents")
        path_text, _ = QFileDialog.getOpenFileName(
            self, "选择设定集 xlsx", start, "Excel 文件 (*.xlsx)"
        )
        if not path_text:
            return

        log = ReviewLog()
        QApplication.setOverrideCursor(Qt.CursorShape.WaitCursor)
        try:
            parts = import_parts(Path(path_text), log)
        except Exception as exc:
            QApplication.restoreOverrideCursor()
            QMessageBox.critical(self, "导入失败", f"{exc}")
            return
        QApplication.restoreOverrideCursor()

        dialog = ImportDialog(self.bundle, parts, Path(path_text), len(log.items), self)
        if dialog.exec() != QDialog.DialogCode.Accepted:
            return

        self._close_recipe_workbench()
        apply_parts(self.bundle, parts, dialog.mode())
        self._after_change("已从 xlsx 导入（未存盘）— Ctrl+S 保存", None)


def apply_dark_theme(app: QApplication) -> None:
    palette = QPalette()
    palette.setColor(QPalette.ColorRole.Window, QColor("#232220"))
    palette.setColor(QPalette.ColorRole.WindowText, QColor("#e8e0d0"))
    palette.setColor(QPalette.ColorRole.Base, QColor("#211f1c"))
    palette.setColor(QPalette.ColorRole.AlternateBase, QColor("#2a2723"))
    palette.setColor(QPalette.ColorRole.Text, QColor("#f2ecdf"))
    palette.setColor(QPalette.ColorRole.PlaceholderText, QColor("#a89e8b"))
    palette.setColor(QPalette.ColorRole.Button, QColor("#2e2c28"))
    palette.setColor(QPalette.ColorRole.ButtonText, QColor("#e8e0d0"))
    palette.setColor(QPalette.ColorRole.Highlight, QColor("#7a5c2e"))
    palette.setColor(QPalette.ColorRole.HighlightedText, QColor("#fff6e0"))
    app.setPalette(palette)
    app.setStyleSheet(
        """
        QTreeWidget, QTableWidget, QPlainTextEdit { background:#1b1a17; color:#e8e0d0; }
        QLineEdit, QComboBox, QSpinBox, QDoubleSpinBox, QListWidget, QTextEdit {
            background:#262320; color:#f2ecdf;
            border:1px solid #4d463b; border-radius:4px; padding:4px 6px;
            selection-background-color:#7a5c2e; selection-color:#fff6e0;
        }
        QLineEdit:focus, QComboBox:focus, QSpinBox:focus, QDoubleSpinBox:focus, QListWidget:focus, QTextEdit:focus {
            border:1px solid #c79a55;
        }
        QLineEdit:disabled, QComboBox:disabled, QSpinBox:disabled, QDoubleSpinBox:disabled, QListWidget:disabled {
            background:#201e1a; color:#8f8778;
        }
        QComboBox::drop-down { border:0; width:22px; }
        QComboBox QAbstractItemView {
            background:#262320; color:#f2ecdf; border:1px solid #4d463b;
            selection-background-color:#7a5c2e; selection-color:#fff6e0;
        }
        QPushButton {
            background:#35312a; color:#f2ecdf;
            border:1px solid #575043; border-radius:4px; padding:5px 12px;
        }
        QPushButton:hover { background:#403b32; border-color:#8a7a5e; }
        QPushButton:pressed { background:#2c2822; }
        QPushButton:disabled { background:#25231f; color:#7d766a; }
        QCheckBox { color:#e8e0d0; spacing:6px; }
        QGroupBox {
            border:1px solid #423d35; border-radius:6px; margin-top:10px;
            padding-top:8px; color:#f0d9a8; font-weight:bold;
        }
        QGroupBox::title { subcontrol-origin:margin; left:12px; padding:0 4px; }
        QTableWidget::item:selected { background:#5a4526; color:#fff6e0; }
        QHeaderView::section { background:#2e2c28; color:#c9bfa9; border:0; padding:4px; }
        QTabBar::tab { background:#2a2824; color:#b9b0a0; padding:6px 14px; }
        QTabBar::tab:selected { background:#3a352c; color:#f3e8cf; }
        QToolBar { background:#262420; spacing:6px; padding:4px; }
        QLabel { color:#c9bfa9; }
        QMenu { background:#2a2723; color:#f2ecdf; border:1px solid #4d463b; padding:4px; }
        QMenu::item { padding:6px 22px; }
        QMenu::item:selected { background:#7a5c2e; color:#fff6e0; }
        """
    )


def main(argv: list[str] | None = None) -> int:
    argv = sys.argv if argv is None else argv

    positional = [a for a in argv[1:] if not a.startswith("--")]
    case_dir = Path(positional[0]) if positional else DEFAULT_CASE
    if not case_dir.is_absolute():
        case_dir = PROJECT_ROOT / case_dir
    if not case_dir.exists():
        print(f"案件目录不存在：{case_dir}")
        return 1

    # 只校验、不开窗口（CI / run-editor.bat --check 用）
    if "--check" in argv:
        from checks import design_check

        bundle = load_bundle(case_dir)
        report = validate_bundle(bundle)
        design = design_check(bundle)
        for issue in report.errors:
            print(f"[错误] {issue.code}  {issue.where}  {issue.message}")
        for issue in report.warnings:
            print(f"[警告] {issue.code}  {issue.where}  {issue.message}")
        design_errors = [v for v in design if v.severity == "error"]
        for violation in design:
            print(str(violation))
        print(
            f"{'通过' if report.ok and not design_errors else '有错误'} — "
            f"契约 {len(report.errors)} 错 / {len(report.warnings)} 警　"
            f"DRC {len(design_errors)} 违例 / {len(design) - len(design_errors)} 警告　"
            f"卡 {len(bundle.cards)} · 线索 {len(bundle.clues)} · 配方 {len(bundle.recipes)} · "
            f"问题页 {len(bundle.question_pages)}"
        )
        return 0 if report.ok and not design_errors else 1

    app = QApplication(argv)
    if ICON_PATH.exists():
        app.setWindowIcon(QIcon(str(ICON_PATH)))
    apply_dark_theme(app)

    if "--recipes" in argv:
        from ui.recipe_workbench import RecipeWorkbenchWindow

        recipes_window = RecipeWorkbenchWindow(
            load_bundle(case_dir), case_dir, standalone=True
        )
        recipes_window.show()
        return app.exec()

    if "--logic" in argv:
        window = MainWindow(case_dir)
        window.show()
        return app.exec()

    from ui.hub_window import HubWindow

    hub = HubWindow(case_dir)
    hub.show()
    return app.exec()


if __name__ == "__main__":
    raise SystemExit(main())
