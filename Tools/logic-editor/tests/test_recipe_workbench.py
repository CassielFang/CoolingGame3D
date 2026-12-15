"""配方工坊测试：搜索/筛选/编辑/增删改序/校验与保存。"""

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

from schema import ActionKind, Card, CardCategory, CaseStage, load_bundle  # noqa: E402
from ui import recipe_workbench as rw  # noqa: E402
from ui.main import DEFAULT_CASE, MainWindow  # noqa: E402
from ui.recipe_workbench import IdListEditor, RecipeWorkbenchWindow  # noqa: E402


@pytest.fixture(scope="module")
def app():
    return QApplication.instance() or QApplication([])


@pytest.fixture()
def window(app):
    win = RecipeWorkbenchWindow(load_bundle(DEFAULT_CASE), DEFAULT_CASE)
    yield win
    win.dirty = False
    win.close()


def _selected_recipe_id(win: RecipeWorkbenchWindow) -> str | None:
    return win._current.id if win._current is not None else None


def test_search_by_id_note_and_missing_token(window) -> None:
    total = len(window.bundle.recipes)
    assert window.table.rowCount() == total

    window.search.setText("R027")
    assert window.table.rowCount() == 1
    assert _selected_recipe_id(window) == "R027"

    target = window.bundle.recipes[0]
    assert target.note
    window.search.setText(target.note)
    assert target in window._rows

    window.search.setText("R027 绝对不会出现的词")
    assert window.table.rowCount() == 0
    assert window.editor.recipe is None
    assert window.header_label.text() == "没有匹配的配方"

    window.search.clear()
    assert window.table.rowCount() == total


def test_stage_and_action_filters(window) -> None:
    total = len(window.bundle.recipes)

    for stage in (CaseStage.Stage1, CaseStage.Stage2):
        window.stage_filter.setCurrentIndex(window.stage_filter.findData(stage.value))
        expected = [r for r in window.bundle.recipes if r.required_case_stage is stage]
        assert [r.id for r in window._rows] == [r.id for r in expected]
    window.stage_filter.setCurrentIndex(0)

    for action in (ActionKind.Investigate, ActionKind.Talk, ActionKind.Go):
        window.action_filter.setCurrentIndex(window.action_filter.findData(action.value))
        expected = [r for r in window.bundle.recipes if r.action is action]
        assert [r.id for r in window._rows] == [r.id for r in expected]
    window.action_filter.setCurrentIndex(0)
    assert window.table.rowCount() == total


def test_issue_only_filter_shows_only_flagged_recipes(window) -> None:
    window.issues_only.setChecked(True)
    assert all(window._recipe_problems(recipe) for recipe in window._rows)
    assert window.table.rowCount() == len(window._rows)

    # 先明确选中一条配方（数据本来没有问题时，问题过滤器是空列表），
    # 再把它改成永远不可用的阶段，它必须出现在「只看有问题」结果里。
    window.issues_only.setChecked(False)
    window.stage_filter.setCurrentIndex(0)
    window.action_filter.setCurrentIndex(0)
    window.search.clear()
    target = window.bundle.recipes[0]
    window.search.setText(target.id)
    current = window._current
    assert current is target
    window.editor.stage_combo.setCurrentIndex(
        window.editor.stage_combo.findData(CaseStage.NONE.value)
    )
    window.refresh_from_bundle()
    window.issues_only.setChecked(True)
    assert current in window._rows
    assert any(
        code == "recipe-stage" for _severity, code, _message in window._recipe_problems(current)
    )


def test_edit_form_writes_back_and_marks_dirty(window) -> None:
    recipe = window._current
    assert recipe is not None
    assert not window.dirty

    window.editor.note_edit.setText("工坊测试备注")
    assert recipe.note == "工坊测试备注"
    assert window.dirty
    assert window.windowTitle().startswith("* ")

    window.editor.time_spin.setValue(7)
    assert recipe.time_cost == 7

    window.editor.action_combo.setCurrentIndex(
        window.editor.action_combo.findData(ActionKind.Talk.value)
    )
    assert recipe.action is ActionKind.Talk

    window.editor.stage_combo.setCurrentIndex(
        window.editor.stage_combo.findData(CaseStage.Stage2.value)
    )
    assert recipe.required_case_stage is CaseStage.Stage2

    window.editor.consume_context.setChecked(True)
    assert recipe.consume_context_cards is True


def test_lists_add_remove_reorder_and_custom_flags(window) -> None:
    recipe = window._current
    assert recipe is not None

    first_clue = window.bundle.clues[0].id
    editor = window.editor.output_clues
    index = editor.combo.findData(first_clue)
    assert index >= 0
    editor.combo.setCurrentIndex(index)
    editor.add_current()
    assert first_clue in recipe.output_clue_ids

    # 添加同一项不会重复
    editor.add_value(first_clue)
    assert recipe.output_clue_ids.count(first_clue) == 1

    # 自定义 flag 可直接输入
    window.editor.set_flags.combo.setEditText("new_flag")
    window.editor.set_flags.add_current()
    assert "new_flag" in recipe.set_flags
    assert "new_flag" in window.editor.set_flags.values()


def test_id_list_editor_move_and_remove(app) -> None:
    editor = IdListEditor()
    editor.set_catalog([("A", "a"), ("B", "b"), ("C", "c")])
    editor.add_value("A")
    editor.add_value("B")
    editor.add_value("B")
    editor.add_value("C")
    assert editor.values() == ["A", "B", "C"]

    editor.list.setCurrentRow(2)
    editor._move(-1)
    assert editor.values() == ["A", "C", "B"]
    editor._move(10)
    assert editor.values() == ["A", "C", "B"]
    editor.list.setCurrentRow(1)
    editor._remove_selected()
    assert editor.values() == ["A", "B"]


def test_new_duplicate_delete_and_reorder(app, monkeypatch) -> None:
    win = RecipeWorkbenchWindow(load_bundle(DEFAULT_CASE), DEFAULT_CASE)
    before = len(win.bundle.recipes)

    win.new_recipe()
    new = win._current
    assert new is not None
    assert len(win.bundle.recipes) == before + 1
    assert new.id == f"R{before + 1:03d}"
    assert win.dirty

    win.duplicate_recipe()
    clone = win._current
    assert clone is not None
    assert clone is not new
    assert clone.id == f"R{before + 2:03d}"
    assert clone.note == new.note

    monkeypatch.setattr(
        rw.QMessageBox, "question", lambda *args, **kwargs: rw.QMessageBox.StandardButton.Yes
    )
    win.delete_recipe()
    assert len(win.bundle.recipes) == before + 1
    assert clone not in win.bundle.recipes

    win.search.setText("R002")
    assert win.table.rowCount() == 1
    assert win._current is not None and win._current.id == "R002"
    win.move_recipe(-1)
    assert win.bundle.recipes[0].id == "R002"
    assert win._current is not None and win._current.id == "R002"
    win.dirty = False
    win.close()


def test_missing_id_is_rejected_by_save_and_then_roundtrip(app, tmp_path, monkeypatch) -> None:
    win = RecipeWorkbenchWindow(load_bundle(DEFAULT_CASE), tmp_path)
    captured: list[str] = []
    monkeypatch.setattr(
        rw.QMessageBox,
        "warning",
        lambda *args, **kwargs: captured.append(str(args[2]) if len(args) > 2 else "warn"),
    )

    win.editor.id_edit.setText("BAD")
    assert win.save() is False
    assert captured
    assert "id-format" in captured[0]
    assert not (tmp_path / "recipes.json").exists()

    win.editor.id_edit.setText("R001")
    assert win.save() is True
    assert (tmp_path / "recipes.json").exists()
    assert not win.dirty
    assert not win.windowTitle().startswith("* ")

    reloaded = load_bundle(tmp_path)
    assert reloaded.recipes[0].id == "R001"
    win.close()


def test_refresh_rebuilds_catalogs(app) -> None:
    bundle = load_bundle(DEFAULT_CASE)
    win = RecipeWorkbenchWindow(bundle, DEFAULT_CASE)
    bundle.cards.append(
        Card(id="I99", display_name="测试新卡", category=CardCategory.Item)
    )
    win.refresh_from_bundle()
    assert win.editor.context_cards.combo.findData("I99") >= 0
    assert win.editor.primary_card.findData("I99") >= 0
    win.dirty = False
    win.close()


def test_table_is_excel_like_and_edit_expands_below_row(window) -> None:
    headers = [
        window.table.horizontalHeaderItem(column).text()
        for column in range(window.table.columnCount())
    ]
    assert headers == rw.TABLE_HEADERS
    assert "编号" in headers
    assert "序" not in headers

    recipe = window.bundle.recipes[1]
    window.edit_recipe(recipe)
    assert window._expanded_recipe is recipe
    assert window._expanded_insert_row == 2
    assert window.table.rowCount() == len(window._rows) + 1
    assert window.table.cellWidget(2, 0) is not None
    assert window.editor.parent() is not window._editor_host

    # 展开行只是编辑器，不应该被当成一条配方。
    assert window._recipe_at_table_row(0) is window._rows[0]
    assert window._recipe_at_table_row(2) is None
    assert window._recipe_at_table_row(3) is window._rows[2]

    window.edit_recipe(recipe)
    assert window._expanded_recipe is None
    assert window._expanded_insert_row is None
    assert window.table.rowCount() == len(window._rows)
    assert window.editor.parent() is window._editor_host

    window._on_table_double_clicked(window.table.item(0, 0))
    assert window._expanded_recipe is window._rows[0]
    window._on_table_double_clicked(window.table.item(0, 0))
    assert window._expanded_recipe is None


def test_output_columns_are_split_by_type(window) -> None:
    headers = [
        window.table.horizontalHeaderItem(column).text()
        for column in range(window.table.columnCount())
    ]
    assert "产出" not in headers
    for header in ("线索", "卡牌", "问题页", "剧情", "场景", "报纸", "标记", "消耗卡", "耗附加"):
        assert header in headers
    assert headers.index("线索") < headers.index("耗附加") < headers.index("问题")

    def cell(recipe, header):
        row = window._row_by_obj[id(recipe)]
        item = window.table.item(row, headers.index(header))
        assert item is not None
        return item.text()

    r001 = next(recipe for recipe in window.bundle.recipes if recipe.id == "R001")
    assert "I01" in cell(r001, "卡牌") and "I02" in cell(r001, "卡牌")
    assert "N01" in cell(r001, "报纸")
    assert "I00" in cell(r001, "消耗卡")
    assert cell(r001, "线索") == ""
    assert cell(r001, "问题页") == ""

    r004 = next(recipe for recipe in window.bundle.recipes if recipe.id == "R004")
    assert "C01" in cell(r004, "线索")
    assert "Q01" in cell(r004, "问题页")
    assert "VN06" in cell(r004, "剧情")
    assert cell(r004, "卡牌") == ""
    assert cell(r004, "报纸") == ""


def test_new_and_insert_recipe_use_inline_editor(window) -> None:
    before = len(window.bundle.recipes)
    window.new_recipe()
    added = window.bundle.recipes[-1]
    assert len(window.bundle.recipes) == before + 1
    assert window._current is added
    assert window._expanded_recipe is added
    assert window._expanded_insert_row == len(window._rows)
    assert window.bottom_add_button.isEnabled()

    target = window.bundle.recipes[0]
    window.insert_recipe_above(target)
    inserted = window.bundle.recipes[0]
    assert inserted is not target
    assert window.bundle.recipes.index(inserted) == window.bundle.recipes.index(target) - 1
    assert len(window.bundle.recipes) == before + 2
    assert window._current is inserted
    assert window._expanded_recipe is inserted
    assert window._expanded_insert_row == 1


def test_main_window_opens_shared_workbench(app) -> None:
    main = MainWindow(DEFAULT_CASE)
    main.open_recipe_workbench()
    workbench = main._recipe_workbench
    assert workbench is not None
    assert workbench.bundle is main.bundle

    workbench.editor.note_edit.setText("共享内存修改")
    assert main.bundle.recipes[0].note == "共享内存修改"
    assert main.dirty is True

    # 再次点击工具栏动作不会重复创建窗口
    main.open_recipe_workbench()
    assert main._recipe_workbench is workbench

    main._close_recipe_workbench()
    assert main._recipe_workbench is None
    main.close()
