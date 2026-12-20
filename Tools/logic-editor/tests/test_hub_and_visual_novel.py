"""总览窗口、顶端配置菜单、视觉小说布局编辑与对白 JSON 的闭环测试。"""

from __future__ import annotations

import json
import os
import shutil
import sys
from pathlib import Path

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

import pytest  # noqa: E402
from PyQt6.QtCore import QPoint, Qt, QTimer  # noqa: E402
from PyQt6.QtGui import QAction, QPixmap  # noqa: E402
from PyQt6.QtTest import QTest  # noqa: E402
from PyQt6.QtWidgets import QApplication, QDialog  # noqa: E402

from pydantic import ValidationError  # noqa: E402

from schema import (  # noqa: E402
    DialogueBoxAlignment,
    DialogueBoxStyle,
    DialogueImageLayout,
    DialogueKind,
    VisualNovelImageProfile,
    load_bundle,
    save_bundle,
)
from ui.hub_window import HubWindow  # noqa: E402
from ui.main import DEFAULT_CASE, MainWindow  # noqa: E402
from ui.visual_novel_window import ArtResolver, VisualNovelWindow  # noqa: E402


@pytest.fixture(scope="module")
def app():
    return QApplication.instance() or QApplication([])


def _find_layer_frame(bundle, slot: str):
    """找第一帧包含指定图层（left/right/image）的脚本和帧号。"""
    for script in bundle.dialogues:
        for index, line in enumerate(script.lines):
            if slot == "left" and line.kind not in (DialogueKind.BlackScreen, DialogueKind.Image) and line.left_art_key:
                return script, index
            if slot == "right" and line.kind not in (DialogueKind.BlackScreen, DialogueKind.Image) and line.right_art_key:
                return script, index
            if slot == "image" and line.image_art_key and (
                line.kind == DialogueKind.Image
                or (line.kind in (DialogueKind.Line, DialogueKind.SceneChange) and line.image_art_key != "游戏桌面")
            ):
                return script, index
    raise AssertionError(f"没有找到整备 {slot} 图层的帧")


def test_hub_tool_buttons_and_config_menu(app) -> None:
    hub = HubWindow(DEFAULT_CASE)
    try:
        bundle = hub.bundle
        expected = {
            "logic",
            "recipes",
            "card_art",
            "person_film",
            "visual_novel",
            "cutout",
        }
        assert not hasattr(hub, "stat_labels")
        assert set(hub.tool_buttons) == expected
        assert set(hub.config_actions) == expected
        assert hub.tool_buttons["logic"].accessibleName() == "卡牌逻辑"
        assert "卡牌" in hub.tool_buttons["card_art"].toolTip()
        assert "抠图" in hub.tool_buttons["cutout"].toolTip()
        assert "胶片" in hub.tool_buttons["person_film"].toolTip()
        assert hub.config_actions["cutout"].text().startswith("抠图工具")
        assert hub.config_actions["person_film"].text().startswith("人物牌胶片")

        hub.tool_buttons["logic"].click()
        logic = hub._logic_window
        assert logic is not None
        try:
            assert logic.bundle is bundle
            assert logic.windowTitle().startswith("卡牌逻辑")
            logic.dirty = False
        finally:
            logic.close()
        assert hub._logic_window is None

        hub.tool_buttons["recipes"].click()
        recipes = hub._recipe_window
        assert recipes is not None
        try:
            assert recipes.bundle is hub.bundle
        finally:
            recipes.dirty = False
            recipes.close()
        assert hub._recipe_window is None

        hub.tool_buttons["visual_novel"].click()
        visual = hub._visual_window
        assert visual is not None
        try:
            assert visual.bundle is hub.bundle
            assert visual.bundle is recipes.bundle
        finally:
            visual.discard_and_close()
        assert hub._visual_window is None
    finally:
        hub.close()


def test_main_window_notifies_hub_callbacks(app) -> None:
    events = {"changed": 0, "saved": 0, "closed": 0}

    def changed() -> None:
        events["changed"] += 1

    def saved() -> None:
        events["saved"] += 1

    def closed(_window: MainWindow) -> None:
        events["closed"] += 1

    window = MainWindow(DEFAULT_CASE, on_changed=changed, on_saved=saved, on_closed=closed)
    try:
        window._mark_dirty()
        assert events["changed"] == 1
        assert window.windowTitle().startswith("* ")
        window._notify_saved()
        assert events["saved"] == 1
        window.dirty = False
    finally:
        window.close()
    assert events["closed"] == 1


def test_layout_persists_only_when_customized(app, tmp_path) -> None:
    case_copy = tmp_path / "case"
    shutil.copytree(DEFAULT_CASE, case_copy)
    window = VisualNovelWindow(case_copy)
    try:
        script, index = _find_layer_frame(window.bundle, "left")
        window.refresh_all(script_id=script.id, frame_index=index)
        line = window._current_line()
        assert line is not None

        # 默认布局应保持 JSON 干净：不写出 LeftLayout 字段。
        line.left_layout = DialogueImageLayout()
        assert window.save()
        raw = json.loads((case_copy / "dialogues.json").read_text(encoding="utf-8"))
        saved_line = next(item for item in raw if item["Id"] == script.id)["Lines"][index]
        assert "LeftLayout" not in saved_line

        # 改成非默认值，保存后重新读取应完整保留。
        window.refresh_all(script_id=script.id, frame_index=index)
        line = window._current_line()
        assert line is not None
        line.left_layout = DialogueImageLayout(x=120, y=-40, scale=1.25, flip_x=True)
        assert window.save()
        reloaded = load_bundle(case_copy)
        saved = next(s for s in reloaded.dialogues if s.id == script.id)
        layout = saved.lines[index].left_layout
        assert layout is not None
        assert layout.x == 120
        assert layout.y == -40
        assert layout.scale == 1.25
        assert layout.flip_x is True
    finally:
        window.dirty = False
        window.close()


def test_timeline_is_compact_and_has_hover_tooltip(app) -> None:
    window = VisualNovelWindow(DEFAULT_CASE)
    try:
        script, index = _find_layer_frame(window.bundle, "left")
        window.refresh_all(script_id=script.id, frame_index=index)
        timeline = window.timeline
        line = script.lines[index]

        # 时间轴只显示帧序号和类型，占用的高度应明显小于旧版大卡片。
        assert timeline.height() <= 80
        assert window.timeline_scroll.height() <= 110
        assert timeline.tooltip_for(-1) == ""
        assert timeline.tooltip_for(len(script.lines)) == ""

        # 文字、说话人、图片等补充信息移到悬停提示中。
        tip = timeline.tooltip_for(index)
        assert tip.startswith(f"第 {index + 1} 帧")
        assert "台词" in tip
        assert line.left_art_key in tip
        if line.speaker:
            assert line.speaker in tip
        if line.text.strip():
            assert line.text.strip().splitlines()[0] in tip
    finally:
        window.dirty = False
        window.close()


@pytest.mark.parametrize("slot", ["left", "image"])
def test_visual_novel_editor_controls_and_reset(app, tmp_path, slot) -> None:
    case_copy = tmp_path / f"case_{slot}"
    shutil.copytree(DEFAULT_CASE, case_copy)
    window = VisualNovelWindow(case_copy)
    try:
        script, index = _find_layer_frame(window.bundle, slot)
        window.refresh_all(script_id=script.id, frame_index=index)
        assert window._current_line() is not None
        assert any(layer.slot == slot for layer in window._layers)

        window.select_layer(slot)
        window.x_spin.setValue(100)
        window.y_spin.setValue(50)
        window.scale_spin.setValue(150)
        window.flip_check.setChecked(True)
        app.processEvents()

        line = window._current_line()
        assert line is not None
        layout = getattr(line, f"{slot}_layout")
        assert layout is not None
        assert layout.x == 100
        assert layout.y == 50
        assert layout.scale == 1.5
        assert layout.flip_x is True
        assert window.dirty is True
        layer = next(item for item in window._layers if item.slot == slot)
        assert layer.flip is True
        assert layer.rect.height() == pytest.approx((620.0 if slot == "image" else 940.0 * 1.34) * 1.5, abs=0.5)

        # 保存到副本，确认重新加载得到相同布局。
        assert window.save()
        reloaded = load_bundle(case_copy)
        saved = next(s for s in reloaded.dialogues if s.id == script.id)
        saved_layout = getattr(saved.lines[index], f"{slot}_layout")
        assert saved_layout == DialogueImageLayout(x=100, y=50, scale=1.5, flip_x=True)

        # 恢复默认。
        window.select_layer(slot)
        window._on_reset_clicked()
        assert getattr(window._current_line(), f"{slot}_layout") is None
    finally:
        window.dirty = False
        window.close()


def test_save_bundle_keeps_dialogues_compact(tmp_path) -> None:
    bundle = load_bundle(DEFAULT_CASE)
    script = next(s for s in bundle.dialogues if s.lines)
    script.lines[0].left_layout = DialogueImageLayout()
    save_bundle(bundle, tmp_path)
    raw = json.loads((tmp_path / "dialogues.json").read_text(encoding="utf-8"))
    saved = next(s for s in raw if s["Id"] == script.id)
    assert "LeftLayout" not in saved["Lines"][0]


def test_main_window_has_no_config_toolbar_actions(app) -> None:
    """配置工具入口统一在总览窗口的顶端菜单，卡牌逻辑工具栏不再放快捷按钮。"""
    window = MainWindow(DEFAULT_CASE)
    try:
        texts = {action.text() for action in window.findChildren(QAction)}
        assert "配方工坊" not in texts
        assert "卡牌贴图" not in texts
    finally:
        window.close()


def test_visual_novel_shortcuts_playback_and_undo(app, tmp_path) -> None:
    case_copy = tmp_path / "case_shortcuts"
    shutil.copytree(DEFAULT_CASE, case_copy)
    window = VisualNovelWindow(case_copy)
    try:
        script = next(item for item in window.bundle.dialogues if len(item.lines) > 2)
        window.refresh_all(script_id=script.id, frame_index=0)
        assert window._prev_shortcut.key().toString() == "Left"
        assert window._next_shortcut.key().toString() == "Right"
        assert window.play_action.shortcut().toString() == "Space"
        assert window.undo_action.shortcut().toString() == "Ctrl+Z"

        window._next_shortcut.activated.emit()
        assert window._current_index == 1
        window._prev_shortcut.activated.emit()
        assert window._current_index == 0

        window.speed_spin.setValue(2.0)
        assert window._playback_interval_ms() == 800
        window.speed_spin.setValue(0.5)
        assert window._playback_interval_ms() == 3200

        window.speed_spin.setValue(2.0)
        window.toggle_playback()
        assert window._playback_timer.isActive()
        window._on_playback_tick()
        assert window._current_index == 1
        window.toggle_playback()
        assert not window._playback_timer.isActive()

        window.refresh_all(script_id=script.id, frame_index=0)
        slot = "left" if window._layers and window._layers[0].slot == "left" else None
        if slot is None:
            script, index = _find_layer_frame(window.bundle, "left")
            window.refresh_all(script_id=script.id, frame_index=index)
        window.select_layer("left")
        window.x_spin.setValue(100)
        app.processEvents()
        assert window._current_line().left_layout is not None
        assert window._current_line().left_layout.x == 100
        assert window.undo() is True
        assert window._current_line().left_layout is None
        assert window.dirty is True
    finally:
        window.dirty = False
        window.close()


def test_visual_novel_shortcuts_while_spinbox_focused(app, tmp_path, monkeypatch) -> None:
    """数值框有焦点时，快捷键仍要切帧/播放/撤销，不能被输入框吞掉。"""
    case_copy = tmp_path / "case_shortcuts_focus"
    shutil.copytree(DEFAULT_CASE, case_copy)
    window = VisualNovelWindow(case_copy)
    try:
        script, index = _find_layer_frame(window.bundle, "left")
        window.refresh_all(script_id=script.id, frame_index=index)
        window.show()
        window.activateWindow()
        app.processEvents()
        if not window.isActiveWindow():
            pytest.skip("当前窗口管理器未激活测试窗口")
        window.select_layer("left")
        window.x_spin.setFocus()
        app.processEvents()
        assert QApplication.focusWidget() is window.x_spin

        before = window._current_index
        QTest.keyClick(window.x_spin, Qt.Key.Key_Right)
        app.processEvents()
        assert window._current_index == before + 1
        QTest.keyClick(window.x_spin, Qt.Key.Key_Left)
        app.processEvents()
        assert window._current_index == before

        QTest.keyClick(window.x_spin, Qt.Key.Key_Space)
        app.processEvents()
        assert window._playback_timer.isActive()
        QTest.keyClick(window.x_spin, Qt.Key.Key_Space)
        app.processEvents()
        assert not window._playback_timer.isActive()

        window.x_spin.setValue(window.x_spin.value() + 20)
        app.processEvents()
        assert window._current_line().left_layout is not None
        QTest.keyClick(window.x_spin, Qt.Key.Key_Z, Qt.KeyboardModifier.ControlModifier)
        app.processEvents()
        assert window._current_line().left_layout is None

        window.select_layer("left")
        window.x_spin.setFocus()
        QTest.keyClick(window.x_spin, Qt.Key.Key_F)
        app.processEvents()
        assert window._current_line().left_layout is not None
        assert window._current_line().left_layout.flip_x is True
        QTest.keyClick(window.x_spin, Qt.Key.Key_Z)
        app.processEvents()
        assert window._selected_slot == "left"
        if any(layer.slot == "right" for layer in window._layers):
            QTest.keyClick(window.x_spin, Qt.Key.Key_X)
            app.processEvents()
            assert window._selected_slot == "right"

        calls = []

        class FakeDialog:
            def __init__(self, parent, **kwargs):
                calls.append(kwargs)

            def exec(self):
                return QDialog.DialogCode.Rejected

        monkeypatch.setattr("ui.visual_novel_window.ImageEditDialog", FakeDialog)
        window.select_layer("left")
        window.x_spin.setFocus()
        QTest.keyClick(window.x_spin, Qt.Key.Key_E)
        app.processEvents()
        assert calls and calls[-1]["slot"] == "left"
    finally:
        window.dirty = False
        window.close()


def test_visual_novel_portrait_selection_edit_and_flip_shortcuts(
    app, tmp_path, monkeypatch
) -> None:
    case_copy = tmp_path / "case_portrait_shortcuts"
    shutil.copytree(DEFAULT_CASE, case_copy)
    window = VisualNovelWindow(case_copy)
    try:
        script, index = next(
            (script, index)
            for script in window.bundle.dialogues
            for index, line in enumerate(script.lines)
            if line.kind not in (DialogueKind.BlackScreen, DialogueKind.Image)
            and line.left_art_key
            and line.right_art_key
        )
        line = script.lines[index]
        line.left_layout = None
        line.right_layout = None
        window.refresh_all(script_id=script.id, frame_index=index)
        assert window._left_shortcut.key().toString() == "Z"
        assert window._right_shortcut.key().toString() == "X"
        assert window._edit_shortcut.key().toString() == "E"
        assert window._flip_shortcut.key().toString() == "F"
        assert window._left_shortcut.autoRepeat() is False
        assert window._edit_shortcut.autoRepeat() is False

        window.select_layer("right")
        window._left_shortcut.activated.emit()
        assert window._selected_slot == "left"
        window._right_shortcut.activated.emit()
        assert window._selected_slot == "right"

        calls = []

        class FakeDialog:
            def __init__(self, parent, **kwargs):
                calls.append(kwargs)

            def exec(self):
                return QDialog.DialogCode.Rejected

        monkeypatch.setattr("ui.visual_novel_window.ImageEditDialog", FakeDialog)
        window._edit_shortcut.activated.emit()
        line = window._current_line()
        assert line is not None
        assert calls and calls[-1]["slot"] == "right"
        assert calls[-1]["art_key"] == line.right_art_key

        assert line.right_layout is None
        window._flip_shortcut.activated.emit()
        assert line.right_layout is not None
        assert line.right_layout.flip_x is True
        assert window.flip_check.isChecked()
        assert window.dirty is True
        assert window.undo() is True
        assert window._current_line().right_layout is None
        assert not window.flip_check.isChecked()
        window.select_layer("right")
        window._flip_shortcut.activated.emit()
        assert window._current_line().right_layout is not None
        window._flip_shortcut.activated.emit()
        assert window._current_line().right_layout is None
        assert not window.flip_check.isChecked()
    finally:
        window.dirty = False
        window.close()


def test_visual_novel_global_image_processing(app, tmp_path, monkeypatch) -> None:
    case_copy = tmp_path / "case_global"
    shutil.copytree(DEFAULT_CASE, case_copy)
    window = VisualNovelWindow(case_copy)
    try:
        # 临时案件目录不在 Unity 项目下，借用正式案件的贴图解析器验证画面计算。
        window._resolver = ArtResolver(
            DEFAULT_CASE, [card.id for card in window.bundle.cards]
        )
        script, index = _find_layer_frame(window.bundle, "left")
        window.refresh_all(script_id=script.id, frame_index=index)
        window.select_layer("left")
        layer = window._layers[0]
        key = layer.art_key
        original_rect = layer.rect
        original_source = layer.source_rect
        assert original_source.width() == layer.pixmap.width()

        target_profile = VisualNovelImageProfile(
            art_key=key, crop_left=0.1, anchor_x=25.0, scale=1.2
        )
        captured: dict[str, object] = {}

        class FakeDialog:
            def __init__(
                self,
                parent,
                *,
                art_key,
                pixmap,
                profile,
                slot,
                desk_pixmap=None,
                source_path=None,
            ) -> None:
                captured.update(
                    parent=parent,
                    art_key=art_key,
                    pixmap=pixmap,
                    profile=profile,
                    slot=slot,
                    desk_pixmap=desk_pixmap,
                    source_path=source_path,
                )

            def exec(self):
                return QDialog.DialogCode.Accepted

            def result_profile(self):
                return target_profile

        monkeypatch.setattr("ui.visual_novel_window.ImageEditDialog", FakeDialog)
        window.global_edit_button.click()
        app.processEvents()
        assert captured["parent"] is window
        assert captured["art_key"] == key
        assert captured["profile"] is None
        assert captured["slot"] == "left"
        assert captured["pixmap"] is not None
        assert captured["desk_pixmap"] is not None
        assert captured["source_path"] is not None

        profile = window._profile_for(key)
        assert profile is not None
        assert profile.crop_left == pytest.approx(0.1)
        assert profile.anchor_x == 25.0
        assert profile.scale == 1.2
        layer = window._layers[0]
        assert layer.source_rect.width() == pytest.approx(layer.pixmap.width() * 0.9)
        assert layer.rect.height() == pytest.approx(original_rect.height() * 1.2, abs=0.5)
        assert layer.rect.left() == pytest.approx(-30.0 + 25.0, abs=0.5)
        assert window._current_line().left_layout is None

        # 一次弹窗应用就是一步撤销；撤销后回到未做全局处理的状态。
        assert window.undo() is True
        assert window._profile_for(key) is None
        window.global_edit_button.click()
        app.processEvents()
        assert window._profile_for(key) is not None

        # 同一张图片在另一帧也应使用这条全局处理。
        other = next(
            (
                (item, frame)
                for item in window.bundle.dialogues
                for frame, line in enumerate(item.lines)
                if item is not script and frame >= 0 and line.left_art_key == key
                and line.kind not in (DialogueKind.BlackScreen, DialogueKind.Image)
            ),
            None,
        )
        if other is not None:
            other_script, other_index = other
            window.refresh_all(script_id=other_script.id, frame_index=other_index)
            other_layer = next(item for item in window._layers if item.slot == "left")
            assert other_layer.source_rect.width() == pytest.approx(
                other_layer.pixmap.width() * 0.9
            )

        window.refresh_all(script_id=script.id, frame_index=index)
        assert window.save()
        raw = json.loads((case_copy / "case.json").read_text(encoding="utf-8"))
        saved_profile = next(
            item for item in raw["VisualNovelImages"] if item["ArtKey"] == key
        )
        assert saved_profile["CropLeft"] == pytest.approx(0.1)
        # 全局处理不应写进某一帧的专属布局。
        dialogues = json.loads((case_copy / "dialogues.json").read_text(encoding="utf-8"))
        saved_line = next(item for item in dialogues if item["Id"] == script.id)["Lines"][index]
        assert "LeftLayout" not in saved_line
        reloaded = load_bundle(case_copy)
        reloaded_profile = next(
            item for item in reloaded.meta.visual_novel_images if item.art_key == key
        )
        assert reloaded_profile.anchor_x == 25.0

        window.refresh_all(script_id=script.id, frame_index=index)
        window.select_layer("left")
        window.global_reset_button.click()
        app.processEvents()
        assert window._profile_for(key) is None
        assert window.save()
        raw = json.loads((case_copy / "case.json").read_text(encoding="utf-8"))
        assert all(
            item["ArtKey"] != key for item in raw.get("VisualNovelImages", [])
        )
        assert "Id" in raw and "Title" in raw
    finally:
        window.dirty = False
        window.close()


def test_image_edit_dialog_is_modal_and_has_crop_controls(app) -> None:
    from ui.image_edit_dialog import ImageEditDialog

    pixmap = QPixmap(480, 600)
    pixmap.fill(Qt.GlobalColor.gray)
    dialog = ImageEditDialog(
        None,
        art_key="char/example",
        pixmap=pixmap,
        profile=VisualNovelImageProfile(
            art_key="char/example", crop_left=0.1, anchor_x=20.0, scale=1.2
        ),
        slot="left",
    )
    try:
        assert dialog.isModal()
        assert dialog.windowModality() == Qt.WindowModality.ApplicationModal
        assert dialog.crop_left_spin.value() == pytest.approx(10.0)
        assert dialog.anchor_x_spin.value() == pytest.approx(20.0)
        assert dialog.scale_spin.value() == pytest.approx(120.0)
        assert dialog.canvas.mode == "crop"

        dialog.place_mode_button.click()
        assert dialog.canvas.mode == "place"
        dialog.crop_mode_button.click()
        assert dialog.canvas.mode == "crop"

        dialog.crop_right_spin.setValue(20.0)
        dialog.anchor_x_spin.setValue(-15.0)
        dialog.scale_spin.setValue(150.0)
        profile = dialog.result_profile()
        assert profile is not None
        assert profile.crop_left == pytest.approx(0.1)
        assert profile.crop_right == pytest.approx(0.2)
        assert profile.anchor_x == -15.0
        assert profile.scale == 1.5

        # 裁剪比例始终被限制在最多 98%，不会留下无效的空区域。
        dialog.crop_left_spin.setValue(60.0)
        dialog.crop_right_spin.setValue(50.0)
        assert dialog.crop_left_spin.value() + dialog.crop_right_spin.value() <= 98.01

        dialog.reset_button.click()
        assert dialog.result_profile() is None
        assert dialog.crop_left_spin.value() == 0.0
        assert dialog.scale_spin.value() == 100.0

        # 弹窗执行期间是应用级模态，原窗口收不到输入。
        seen = {}

        def check_modal() -> None:
            seen["active"] = QApplication.activeModalWidget() is dialog
            dialog.reject()

        QTimer.singleShot(20, check_modal)
        dialog.exec()
        assert seen.get("active") is True
    finally:
        dialog.close()


def test_image_edit_canvas_drag_syncs_spins_and_allows_padding(app) -> None:
    from ui.image_edit_dialog import ImageEditDialog

    pixmap = QPixmap(400, 500)
    pixmap.fill(Qt.GlobalColor.gray)
    dialog = ImageEditDialog(
        None, art_key="char/example", pixmap=pixmap, profile=None, slot="left"
    )
    dialog.resize(1100, 760)
    dialog.show()
    app.processEvents()
    try:
        canvas = dialog.canvas
        crop_rect = canvas._crop_display_rect()
        right = canvas._handle_points(crop_rect)["right"].toPoint()
        QTest.mousePress(canvas, Qt.MouseButton.LeftButton, pos=right)
        QTest.mouseMove(canvas, QPoint(right.x() - 40, right.y()))
        QTest.mouseRelease(
            canvas, Qt.MouseButton.LeftButton, pos=QPoint(right.x() - 40, right.y())
        )
        app.processEvents()
        assert dialog.crop_right_spin.value() > 0.0

        # 抓住裁剪框内部，整体拖到原图左侧之外，产生透明空位。
        crop_rect = canvas._crop_display_rect()
        center = crop_rect.center().toPoint()
        QTest.mousePress(canvas, Qt.MouseButton.LeftButton, pos=center)
        QTest.mouseMove(canvas, QPoint(center.x() - 150, center.y()))
        QTest.mouseRelease(
            canvas, Qt.MouseButton.LeftButton, pos=QPoint(center.x() - 150, center.y())
        )
        app.processEvents()
        assert dialog.crop_left_spin.value() < 0.0

        box, content = canvas._placed_geometry(canvas._stage_rect())
        visible = canvas._visible_source_rect()
        assert box.width() > content.width()
        assert content.width() / content.height() == pytest.approx(
            visible.width() / visible.height(), abs=1e-4
        )
    finally:
        dialog.close()


def test_visual_novel_preview_padding_keeps_content_size(app) -> None:
    window = VisualNovelWindow(DEFAULT_CASE)
    try:
        window._resolver = ArtResolver(
            DEFAULT_CASE, [card.id for card in window.bundle.cards]
        )
        script, index = _find_layer_frame(window.bundle, "left")
        window.refresh_all(script_id=script.id, frame_index=index)
        window.select_layer("left")
        base = window._layers[0]
        profile = VisualNovelImageProfile(
            art_key=base.art_key, crop_left=-0.2, crop_bottom=-0.1
        )
        window.bundle.meta.visual_novel_images.append(profile)
        window.refresh_all(script_id=script.id, frame_index=index)
        window.select_layer("left")
        padded = window._layers[0]
        assert padded.content_rect.size() == base.content_rect.size()
        assert padded.rect.width() > padded.content_rect.width()
        assert padded.rect.height() > padded.content_rect.height()
        assert padded.content_rect.left() > padded.rect.left()
    finally:
        window.dirty = False
        window.close()


def test_visual_novel_background_uses_desk_except_black_screen(app) -> None:
    window = VisualNovelWindow(DEFAULT_CASE)
    try:
        assert window._resolver.desk_background is not None
        assert window._resolver.desk_background.name == "Desk_Wood_Gray_Unlit.png"
        desk = window._resolver.desk_background_pixmap()
        assert desk is not None and not desk.isNull()
        assert window.stage.background_pixmap is not None
        line = next(
            line
            for script in window.bundle.dialogues
            for line in script.lines
            if line.kind == DialogueKind.Line
        )
        background = window._background_for_line(line)
        assert background is not None
        assert background.cacheKey() == desk.cacheKey()
        black = next(
            line
            for script in window.bundle.dialogues
            for line in script.lines
            if line.kind == DialogueKind.BlackScreen
        )
        chapter = window._resolver.chapter_background_pixmap()
        if chapter is not None:
            assert window._background_for_line(black).cacheKey() == chapter.cacheKey()
    finally:
        window.dirty = False
        window.close()


def test_dialogue_box_style_controls_undo_and_save(app, tmp_path) -> None:
    case_copy = tmp_path / "case"
    shutil.copytree(DEFAULT_CASE, case_copy)
    window = VisualNovelWindow(case_copy)
    try:
        assert window.bundle.meta.dialogue_box == DialogueBoxStyle()
        assert window.box_width_spin.value() == 1920
        assert window.box_height_spin.value() == 1440
        assert window.box_opacity_spin.value() == 100

        window.box_width_spin.setValue(1500)
        app.processEvents()
        assert window.bundle.meta.dialogue_box.width == 1500
        assert window.dirty

        window.undo()
        app.processEvents()
        assert window.bundle.meta.dialogue_box.width == 1920

        window.box_width_spin.setValue(1500)
        window.box_height_spin.setValue(900)
        window.box_opacity_spin.setValue(50)
        index = window.box_alignment_combo.findData(DialogueBoxAlignment.Left.value)
        window.box_alignment_combo.setCurrentIndex(index)
        app.processEvents()
        assert window.save()

        raw = json.loads((case_copy / "case.json").read_text(encoding="utf-8"))
        assert raw["DialogueBox"] == {
            "Width": 1500.0,
            "Height": 900.0,
            "Opacity": 0.5,
            "BackgroundArtKey": "",
            "Alignment": "Left",
        }
        reloaded = load_bundle(case_copy)
        assert reloaded.meta.dialogue_box.width == 1500
        assert reloaded.meta.dialogue_box.alignment == DialogueBoxAlignment.Left
        # 没有修改对白布局时，原有对白文件不被顺手改写。
        assert (case_copy / "dialogues.json").read_text(encoding="utf-8") == (
            DEFAULT_CASE / "dialogues.json"
        ).read_text(encoding="utf-8")
    finally:
        window.dirty = False
        window.close()


def test_dialogue_box_default_style_not_written(app, tmp_path) -> None:
    case_copy = tmp_path / "case"
    shutil.copytree(DEFAULT_CASE, case_copy)
    raw_before = json.loads((case_copy / "case.json").read_text(encoding="utf-8"))
    window = VisualNovelWindow(case_copy)
    try:
        window.box_width_spin.setValue(1800)
        app.processEvents()
        window.undo()
        app.processEvents()
        assert window.bundle.meta.dialogue_box.is_default()
        assert window.save()
        raw = json.loads((case_copy / "case.json").read_text(encoding="utf-8"))
        assert "DialogueBox" not in raw
        assert {key: raw[key] for key in ("Id", "Title")} == {
            key: raw_before[key] for key in ("Id", "Title")
        }
    finally:
        window.dirty = False
        window.close()


def test_visual_novel_image_profile_validation() -> None:
    with pytest.raises(ValidationError):
        VisualNovelImageProfile(art_key="x", crop_left=0.6, crop_right=0.5)
    with pytest.raises(ValidationError):
        VisualNovelImageProfile(art_key="x", crop_top=0.5, crop_bottom=0.5)
    with pytest.raises(ValidationError):
        VisualNovelImageProfile(art_key="x", scale=0.0)
    profile = VisualNovelImageProfile(art_key="x")
    assert profile.is_default()
    # 负裁剪表示透明空位，允许向图片外侧扩出。
    padded = VisualNovelImageProfile(art_key="x", crop_left=-0.5, crop_bottom=-0.25)
    assert padded.crop_left == pytest.approx(-0.5)
    assert not padded.is_default()
    profile = VisualNovelImageProfile(
        art_key="x", crop_left=0.1, crop_top=0.2, crop_right=0.05, crop_bottom=0.05,
        anchor_x=10, anchor_y=-5, scale=1.2,
    )
    assert not profile.is_default()
