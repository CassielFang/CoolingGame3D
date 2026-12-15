"""编辑器闭环测试：改字段 → 保存 → 重载，确认真的改了。

不需要真窗口（offscreen 平台），所以在 CI / 无显示器环境也能跑。
"""

from __future__ import annotations

import os
import sys
from pathlib import Path

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

import pytest  # noqa: E402
from PyQt6.QtWidgets import QApplication  # noqa: E402

from schema import load_bundle, save_bundle  # noqa: E402
from ui.main import DEFAULT_CASE, MainWindow  # noqa: E402


@pytest.fixture(scope="module")
def app():
    return QApplication.instance() or QApplication([])


@pytest.fixture()
def window(app):
    win = MainWindow(DEFAULT_CASE)
    yield win
    win.close()


def _row_of(window: MainWindow, json_key: str) -> int:
    table = window.props.table
    for row in range(table.rowCount()):
        item = table.item(row, 0)
        if item is not None and item.text() == json_key:
            return row
    raise AssertionError(f"属性面板里找不到字段 {json_key}")


def test_edit_string_field_and_save(window, tmp_path) -> None:
    recipe = window.bundle.recipes[0]
    window.props.show_object(recipe)

    assert window.props.apply_field(_row_of(window, "Note"), "测试改的备注")
    assert recipe.note == "测试改的备注", "改文本字段没写回对象"

    save_bundle(window.bundle, tmp_path)
    reloaded = load_bundle(tmp_path)
    assert reloaded.recipes[0].note == "测试改的备注", "保存后重新读取没有变化"


def test_edit_bool_field(window) -> None:
    recipe = window.bundle.recipes[0]
    window.props.show_object(recipe)
    assert window.props.apply_field(_row_of(window, "ConsumeContextCards"), "true")
    assert recipe.consume_context_cards is True


def test_edit_list_field(window) -> None:
    recipe = window.bundle.recipes[0]
    window.props.show_object(recipe)
    assert window.props.apply_field(_row_of(window, "OutputCardIds"), "I01, I02, I03")
    assert recipe.output_card_ids == ["I01", "I02", "I03"]


def test_new_flow_node_fields_are_editable(window) -> None:
    """新字段 RemoveNonPersonCards / AddQuestionPagesToFront 自动出现在属性面板且可改。"""
    node = window.bundle.flow.nodes[0]
    window.props.show_object(node)
    assert window.props.apply_field(_row_of(window, "RemoveNonPersonCards"), "true")
    assert node.remove_non_person_cards is True
    assert window.props.apply_field(_row_of(window, "AddQuestionPagesToFront"), "true")
    assert node.add_question_pages_to_front is True
    # 关回去也可以
    assert window.props.apply_field(_row_of(window, "RemoveNonPersonCards"), "false")
    assert node.remove_non_person_cards is False


def test_edit_list_accepts_chinese_comma(window) -> None:
    recipe = window.bundle.recipes[0]
    window.props.show_object(recipe)
    assert window.props.apply_field(_row_of(window, "OutputCardIds"), "I01，I02")
    assert recipe.output_card_ids == ["I01", "I02"]


def test_edit_enum_field(window) -> None:
    recipe = window.bundle.recipes[0]
    window.props.show_object(recipe)
    assert window.props.apply_field(_row_of(window, "Action"), "Talk")
    assert recipe.action.value == "Talk"


def test_invalid_enum_is_rejected(window) -> None:
    recipe = window.bundle.recipes[0]
    window.props.show_object(recipe)
    original = recipe.action
    row = _row_of(window, "Action")
    assert not window.props.apply_field(row, "NotAnAction")
    assert recipe.action == original, "非法值不应该写进对象"
    assert window.props.table.item(row, 1).text() == original.value


def test_field_dialog_returns_typed_values(app) -> None:
    """弹窗按字段类型返回正确的类型，而不是一律字符串。"""
    from schema import ActionKind
    from ui.main import FieldDialog

    enum_dialog = FieldDialog("Action", ActionKind.Investigate)
    enum_dialog.editor.setCurrentText("Talk")  # type: ignore[attr-defined]
    assert enum_dialog.value() is ActionKind.Talk

    bool_dialog = FieldDialog("ConsumeContextCards", False)
    bool_dialog.editor.setCurrentText("true")  # type: ignore[attr-defined]
    assert bool_dialog.value() is True

    int_dialog = FieldDialog("TimeCost", 1)
    int_dialog.editor.setValue(3)  # type: ignore[attr-defined]
    assert int_dialog.value() == 3

    text_dialog = FieldDialog("Note", "旧备注")
    text_dialog.editor.setPlainText("新备注")  # type: ignore[attr-defined]
    assert text_dialog.value() == "新备注"

    list_dialog = FieldDialog("OutputCardIds", ["I01"])
    list_dialog.editor.setPlainText("I01, I02")  # type: ignore[attr-defined]
    assert list_dialog.value() == ["I01", "I02"]


def test_validation_panel_reports(window) -> None:
    window.run_validation()
    assert window.report.toPlainText().strip() != ""


def test_icon_asset_exists_and_loads(app) -> None:
    from PyQt6.QtGui import QIcon

    from ui.main import ICON_PATH

    assert ICON_PATH.exists(), f"缺图标文件：{ICON_PATH}"
    assert not QIcon(str(ICON_PATH)).isNull(), "图标文件存在但 Qt 读不出来"


# ---------------------------------------------------------------------------
# 嵌套结构（Gate）编辑 —— 「手动配流程」的前提
# ---------------------------------------------------------------------------


def test_items_dialog_roundtrip(app) -> None:
    from schema import Gate, GateKind
    from ui.main import ItemsDialog

    dialog = ItemsDialog([Gate(kind=GateKind.FlagSet, target_id="x")], Gate, "测试")
    assert dialog.table.rowCount() == 1

    target_cell = dialog.table.item(0, 1)
    assert target_cell is not None
    target_cell.setText("y")  # TargetId
    items = dialog.items()
    assert items[0].target_id == "y"
    assert items[0].kind is GateKind.FlagSet


def test_items_dialog_add_and_remove(app) -> None:
    from schema import Gate
    from ui.main import ItemsDialog

    dialog = ItemsDialog([], Gate, "测试")
    assert dialog.table.rowCount() == 1, "空列表要自动给一行，否则没法开始填"

    dialog._add_row()
    assert dialog.table.rowCount() == 2

    dialog.table.selectRow(0)
    dialog._remove_selected()
    assert dialog.table.rowCount() == 1, "至少留一行"


def test_double_click_gate_field_opens_items_editor(window, monkeypatch) -> None:
    """双击 CompletedGate 应该走对象编辑器，而不是当成普通文本。"""
    from PyQt6.QtWidgets import QDialog

    from schema import Gate
    from ui import main as ui_main

    st1 = window.bundle.flow.nodes[0]
    window._show_object(st1)
    captured: dict[str, object] = {}

    def fake_exec(self):
        captured["cls"] = self._cls
        captured["single"] = self._single
        return QDialog.DialogCode.Rejected

    monkeypatch.setattr(ui_main.ItemsDialog, "exec", fake_exec)
    row = _row_of(window, "CompletedGate")
    window.props._on_double_click(window.props.table.item(row, 1))

    assert captured.get("cls") is Gate
    assert captured.get("single") is True, "单个对象应该用单行模式"


def test_double_click_gate_list_opens_items_editor(window, monkeypatch) -> None:
    from PyQt6.QtWidgets import QDialog

    from ui import main as ui_main

    st1 = window.bundle.flow.nodes[0]
    window._show_object(st1)
    captured: dict[str, object] = {}

    def fake_exec(self):
        captured["single"] = self._single
        captured["rows"] = self.table.rowCount()
        return QDialog.DialogCode.Rejected

    monkeypatch.setattr(ui_main.ItemsDialog, "exec", fake_exec)
    row = _row_of(window, "EnterGates")
    window.props._on_double_click(window.props.table.item(row, 1))

    assert captured.get("single") is False, "列表应该允许多行"
    assert captured.get("rows") == 1, "空列表会自动给一行，方便直接开始填"


def test_apply_gate_change_writes_back(window, monkeypatch) -> None:
    from PyQt6.QtWidgets import QDialog

    from schema import Gate, GateKind
    from ui import main as ui_main

    st1 = window.bundle.flow.nodes[0]
    window._show_object(st1)

    def fake_exec(self):
        cell = self.table.item(0, 1)
        assert cell is not None
        cell.setText("S04")  # TargetId 改成 S04
        return QDialog.DialogCode.Accepted

    monkeypatch.setattr(ui_main.ItemsDialog, "exec", fake_exec)
    row = _row_of(window, "CompletedGate")
    window.props._on_double_click(window.props.table.item(row, 1))

    assert isinstance(st1.completed_gate, Gate)
    assert st1.completed_gate.target_id == "S04"
    assert st1.completed_gate.kind is GateKind.QuestionPageCompleted


# ---------------------------------------------------------------------------
# 增删
# ---------------------------------------------------------------------------


def test_create_recipe_gets_next_id(window) -> None:
    before = [r.id for r in window.bundle.recipes]
    window.create_item("recipes")
    assert len(window.bundle.recipes) == len(before) + 1
    new_id = window.bundle.recipes[-1].id
    assert new_id not in before
    assert new_id == f"R{len(before) + 1:03d}"


def test_create_each_kind_is_valid(window) -> None:
    from ui.main import GROUPS

    for _title, kind in GROUPS:
        before = len(window.get_kind(kind))
        window.create_item(kind)
        assert len(window.get_kind(kind)) == before + 1, kind


def test_create_location_card_also_creates_scene(window) -> None:
    """地点卡必带一条场景数据，否则它就没有背景可设。"""
    from schema import CardCategory

    before_cards = len(window.bundle.cards)
    before_scenes = len(window.bundle.scenes)
    window.create_card(CardCategory.Location)
    assert len(window.bundle.cards) == before_cards + 1
    assert len(window.bundle.scenes) == before_scenes + 1
    new_card = window.bundle.cards[-1]
    assert any(s.id == new_card.id for s in window.bundle.scenes)


def test_create_person_card_does_not_invent_detective(window) -> None:
    from schema import CardCategory

    before = len(window.bundle.detectives)
    window.create_card(CardCategory.Person)
    assert len(window.bundle.detectives) == before


def test_delete_location_card_also_removes_scene(window, monkeypatch) -> None:
    from PyQt6.QtWidgets import QMessageBox

    monkeypatch.setattr(
        QMessageBox, "question", staticmethod(lambda *a, **k: QMessageBox.StandardButton.Yes)
    )
    s01 = next(c for c in window.bundle.cards if c.id == "S01")
    window._select_in_tree(s01)
    window.delete_selected()
    assert s01 not in window.bundle.cards
    assert not any(s.id == "S01" for s in window.bundle.scenes), "删了地点卡但场景数据留下了"


def test_property_panel_only_shows_unique_extra_fields(window) -> None:
    """地点卡的「场景数据」块不应重复显示 Id / DisplayName。"""
    s00 = next(c for c in window.bundle.cards if c.id == "S00")
    window._show_object(s00)
    table = window.props.table
    keys = [table.item(row, 0).text() for row in range(table.rowCount())]
    assert "— 场景数据 —" in keys
    assert "BackgroundArtKey" in keys
    assert keys.count("Id") == 1, keys
    assert keys.count("DisplayName") == 1, keys


def test_person_card_with_detective_shows_portrait_fields(window) -> None:
    mp02 = next(c for c in window.bundle.cards if c.id == "MP02")
    window._show_object(mp02)
    table = window.props.table
    keys = [table.item(row, 0).text() for row in range(table.rowCount())]
    assert "— 办案人数据 —" in keys
    assert "PortraitArtKey" in keys


def test_created_item_roundtrips(window, tmp_path) -> None:
    window.create_item("clues")
    new_clue = window.bundle.clues[-1]
    save_bundle(window.bundle, tmp_path)
    reloaded = load_bundle(tmp_path)
    assert any(c.id == new_clue.id for c in reloaded.clues)


def test_duplicate_gets_new_id(window) -> None:
    recipe = window.bundle.recipes[0]
    window._select_in_tree(recipe)
    window.duplicate_selected()
    clones = [r for r in window.bundle.recipes if r.id != recipe.id and r.note == recipe.note]
    assert clones, "复制没生成新条目"


def test_delete_removes_item(window, monkeypatch) -> None:
    from PyQt6.QtWidgets import QMessageBox

    monkeypatch.setattr(
        QMessageBox, "question", staticmethod(lambda *a, **k: QMessageBox.StandardButton.Yes)
    )
    target = window.bundle.recipes[0]
    window._select_in_tree(target)
    window.delete_selected()
    assert target not in window.bundle.recipes


def test_delete_cancelled_keeps_item(window, monkeypatch) -> None:
    from PyQt6.QtWidgets import QMessageBox

    monkeypatch.setattr(
        QMessageBox, "question", staticmethod(lambda *a, **k: QMessageBox.StandardButton.No)
    )
    target = window.bundle.recipes[0]
    window._select_in_tree(target)
    window.delete_selected()
    assert target in window.bundle.recipes


# ---------------------------------------------------------------------------
# 左侧筛选复选框 → 控制右侧卡牌图显示
# ---------------------------------------------------------------------------


def _filter_item(window: MainWindow, marker: str, category: str | None = None):
    from PyQt6.QtCore import Qt

    from ui.main import FILTER_CARD_CATEGORY

    for item in window._iter_tree_items():
        if item.data(0, Qt.ItemDataRole.UserRole + 1) != marker:
            continue
        if marker == FILTER_CARD_CATEGORY:
            if item.data(0, Qt.ItemDataRole.UserRole + 2) == category:
                return item
        else:
            return item
    raise AssertionError(f"找不到筛选复选框 {marker} {category}")


def _node_item(window: MainWindow, obj_id: str):
    from PyQt6.QtCore import Qt

    for item in window._iter_tree_items():
        obj = item.data(0, Qt.ItemDataRole.UserRole)
        if obj is not None and getattr(obj, "id", None) == obj_id:
            return item
    raise AssertionError(f"找不到树节点 {obj_id}")


def test_uncheck_clues_hides_clues_from_card_graph(window) -> None:
    from PyQt6.QtCore import Qt

    from ui.main import FILTER_CLUES

    clue_ids = {c.id for c in window.bundle.clues}
    card_ids = {c.id for c in window.bundle.cards}
    assert clue_ids <= set(window.graph._nodes)

    _filter_item(window, FILTER_CLUES).setCheckState(0, Qt.CheckState.Unchecked)

    assert not (clue_ids & set(window.graph._nodes)), "取消勾选线索后，图里不应该再有线索"
    assert card_ids <= set(window.graph._nodes), "只隐藏线索，卡牌要保留"
    assert all(
        _node_item(window, clue_id).checkState(0) == Qt.CheckState.Unchecked
        for clue_id in clue_ids
    ), "父级取消勾选时，下面的每条线索也要跟着取消"

    # 左树重建（改字段、增删后都会重建）后筛选状态要保留
    window._populate_tree()
    assert _filter_item(window, FILTER_CLUES).checkState(0) == Qt.CheckState.Unchecked
    assert not (clue_ids & set(window.graph._nodes))
    _filter_item(window, FILTER_CLUES).setCheckState(0, Qt.CheckState.Checked)
    assert clue_ids <= set(window.graph._nodes)


def test_uncheck_single_clue_hides_only_that_clue(window) -> None:
    from PyQt6.QtCore import Qt

    from ui.main import FILTER_CLUES

    target = window.bundle.clues[0]
    other_clues = {c.id for c in window.bundle.clues[1:]}

    _node_item(window, target.id).setCheckState(0, Qt.CheckState.Unchecked)

    assert target.id not in window.graph._nodes
    assert other_clues <= set(window.graph._nodes)
    assert target.id in window._hidden_node_ids
    assert _filter_item(window, FILTER_CLUES).checkState(0) == Qt.CheckState.PartiallyChecked

    window._populate_tree()
    assert _node_item(window, target.id).checkState(0) == Qt.CheckState.Unchecked
    assert target.id not in window.graph._nodes
    assert other_clues <= set(window.graph._nodes)


def test_uncheck_single_card_hides_only_that_card(window) -> None:
    from PyQt6.QtCore import Qt

    from schema import CardCategory
    from ui.main import FILTER_CARD_CATEGORY, FILTER_CARD_GROUP

    target = next(c for c in window.bundle.cards if c.category is CardCategory.Item)
    siblings = {
        c.id for c in window.bundle.cards
        if c.category is CardCategory.Item and c.id != target.id
    }

    _node_item(window, target.id).setCheckState(0, Qt.CheckState.Unchecked)

    assert target.id not in window.graph._nodes
    assert siblings <= set(window.graph._nodes)
    assert _filter_item(
        window, FILTER_CARD_CATEGORY, CardCategory.Item.value
    ).checkState(0) == Qt.CheckState.PartiallyChecked
    assert _filter_item(window, FILTER_CARD_GROUP).checkState(0) == Qt.CheckState.PartiallyChecked


def test_uncheck_card_category_hides_only_that_category(window) -> None:
    from PyQt6.QtCore import Qt

    from schema import CardCategory
    from ui.main import FILTER_CARD_GROUP

    people = CardCategory.Person
    person_ids = {c.id for c in window.bundle.cards if c.category is people}
    other_ids = {c.id for c in window.bundle.cards if c.category is not people}
    assert person_ids

    _filter_item(window, "filter:card_category", people.value).setCheckState(
        0, Qt.CheckState.Unchecked
    )

    assert not (person_ids & set(window.graph._nodes))
    assert other_ids <= set(window.graph._nodes)
    group = _filter_item(window, FILTER_CARD_GROUP)
    assert group.checkState(0) == Qt.CheckState.PartiallyChecked

    # 切换布局后筛选仍然生效
    window.set_layout("category")
    assert not (person_ids & set(window.graph._nodes))
    assert other_ids <= set(window.graph._nodes)
    window.set_layout("layered")

    # 父级取消勾选 → 所有卡牌类别一起隐藏
    group.setCheckState(0, Qt.CheckState.Unchecked)
    assert not ({c.id for c in window.bundle.cards} & set(window.graph._nodes))
    # 线索和问题页不受父级影响
    assert {c.id for c in window.bundle.clues} <= set(window.graph._nodes)


def test_uncheck_pages_hides_pages(window) -> None:
    from PyQt6.QtCore import Qt

    from ui.main import FILTER_PAGES

    page_ids = {p.id for p in window.bundle.question_pages}
    assert page_ids
    _filter_item(window, FILTER_PAGES).setCheckState(0, Qt.CheckState.Unchecked)
    assert not (page_ids & set(window.graph._nodes))
    assert {c.id for c in window.bundle.cards} <= set(window.graph._nodes)


def test_card_graph_node_shapes(window) -> None:
    from PyQt6.QtCore import QPointF

    from ui.graph import card_graph_shape

    assert card_graph_shape("location") == "rect"
    assert card_graph_shape("item") == "rect"
    assert card_graph_shape("person") == "rect"
    assert card_graph_shape("clue") == "rounded"
    assert card_graph_shape("page") == "parallelogram"

    for layout in ("layered", "category"):
        window.set_layout(layout)
        nodes = window.graph._nodes
        assert nodes, f"{layout} 布局没有画出节点"

        for card in window.bundle.cards:
            item = nodes[card.id]
            assert item.shape_kind == "rect"
            assert item.border_path().contains(QPointF(1.5, 1.5)), "卡牌应为直角矩形"

        for clue in window.bundle.clues:
            item = nodes[clue.id]
            assert item.shape_kind == "rounded"
            assert not item.border_path().contains(QPointF(1.5, 1.5)), "线索应保持圆角矩形"
            assert item.border_path().contains(item.boundingRect().center())

        for page in window.bundle.question_pages:
            item = nodes[page.id]
            assert item.shape_kind == "parallelogram"
            path = item.border_path()
            rect = item.boundingRect()
            assert not path.contains(QPointF(2, 2)), "问题页左上角应为斜边"
            assert path.contains(QPointF(2, rect.height() - 2)), "问题页左下角应为直角"
