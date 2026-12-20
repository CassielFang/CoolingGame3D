"""人物牌胶片排版：位置/比例计算、写图与窗口保存。"""

from __future__ import annotations

import os
import shutil
import sys
from pathlib import Path

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

_ROOT = Path(__file__).resolve().parents[1]
_PROJECT_ROOT = _ROOT.parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

import pytest  # noqa: E402
from PIL import Image  # noqa: E402
from PyQt6.QtWidgets import QApplication, QDialog  # noqa: E402

from person_card_film import (  # noqa: E402
    WINDOW_RECT,
    FilmPortraitEntry,
    apply_entries,
    default_entries,
    layout_metrics,
    load_layouts,
    render_person_card,
)
from ui.person_card_film_dialog import PersonCardFilmDialog  # noqa: E402


@pytest.fixture(scope="module")
def app():
    return QApplication.instance() or QApplication([])


def _make_temp_project(tmp_path: Path) -> Path:
    root = tmp_path / "project"
    (root / "Assets" / "Art").mkdir(parents=True)
    (root / "Assets" / "Art" / "ArtCatalog.asset").write_text("", encoding="utf-8")
    template = root / "Assets" / "Art" / "Cards" / "胶片卡背_450x600_镂空透明.png"
    template.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(
        _PROJECT_ROOT / "Assets" / "Art" / "Cards" / "胶片卡背_450x600_镂空透明.png",
        template,
    )
    for entry in default_entries():
        portrait = root / entry.portrait
        portrait.parent.mkdir(parents=True, exist_ok=True)
        Image.new("RGBA", (100, 100), (190, 70, 70, 255)).save(portrait)
        output = root / entry.output
        output.parent.mkdir(parents=True, exist_ok=True)
        Image.new("RGBA", (450, 600), (0, 0, 0, 0)).save(output)
    return root


def test_layout_metrics_and_render_person_card() -> None:
    portrait = Image.new("RGBA", (200, 200), (0, 0, 0, 0))
    portrait.paste((190, 70, 70, 255), (50, 30, 150, 160))
    metrics = layout_metrics(portrait, 1.0, 0.0, 0.0)
    assert metrics.display_width == pytest.approx(340.0)
    assert metrics.display_height == pytest.approx(442.0)
    assert metrics.left == pytest.approx(58.0)
    assert metrics.bottom == pytest.approx(523.0)
    assert metrics.top == pytest.approx(81.0)

    moved = layout_metrics(portrait, 1.2, 10.0, 15.0)
    assert moved.display_width == pytest.approx(408.0)
    assert moved.left == pytest.approx(32.0 + (392.0 - 408.0) / 2 + 10.0)
    assert moved.bottom == pytest.approx(508.0)

    frame = Image.new("RGBA", (450, 600), (0, 0, 0, 0))
    card = render_person_card(portrait, frame, 1.0, 0.0, 0.0)
    assert card.size == (450, 600)
    assert card.getpixel((20, 20))[3] == 0
    assert card.getpixel((40, 90)) == (66, 66, 70, 255)
    assert card.getpixel((225, 327)) == (190, 70, 70, 255)


def test_apply_entries_saves_layout_and_keeps_meta(tmp_path) -> None:
    root = _make_temp_project(tmp_path)
    entry = FilmPortraitEntry(
        card_id="P01",
        display_name="画家塞德里克",
        portrait=default_entries()[0].portrait,
        output=default_entries()[0].output,
        scale=1.35,
        offset_x=12.0,
        offset_y=-20.0,
    )
    meta_path = root / "Assets" / "Art" / "Cards" / "PersonCard_P01.png.meta"
    meta_path.write_text("original-meta", encoding="utf-8")

    outputs = apply_entries(root, [entry])
    assert outputs == [root / entry.output]
    assert meta_path.read_text(encoding="utf-8") == "original-meta"
    with Image.open(root / entry.output) as output:
        assert output.size == (450, 600)
    loaded = load_layouts(root)
    assert len(loaded) == 1
    assert loaded[0].scale == pytest.approx(1.35)
    assert loaded[0].offset_x == pytest.approx(12.0)
    assert loaded[0].offset_y == pytest.approx(-20.0)


def test_person_film_dialog_is_modal_and_saves_both_cards(app, tmp_path) -> None:
    root = _make_temp_project(tmp_path)
    dialog = PersonCardFilmDialog(root)
    try:
        assert dialog.isModal()
        assert dialog.card_list.count() == 2
        assert dialog.scale_spin.value() == pytest.approx(120.0)
        dialog.scale_spin.setValue(150.0)
        dialog.offset_x_spin.setValue(12.0)
        dialog.offset_y_spin.setValue(8.0)
        assert dialog._states["P01"][0] == pytest.approx(1.5)
        assert dialog._states["P01"][1] == pytest.approx(12.0)
        assert dialog._states["P01"][2] == pytest.approx(8.0)

        dialog.card_list.setCurrentRow(1)
        assert dialog.scale_spin.value() == pytest.approx(115.0)
        dialog.scale_spin.setValue(110.0)
        dialog._on_save_clicked()
        assert dialog.result() == QDialog.DialogCode.Accepted
    finally:
        dialog.close()

    loaded = load_layouts(root)
    assert [entry.card_id for entry in loaded] == ["P01", "P02"]
    assert loaded[0].scale == pytest.approx(1.5)
    assert loaded[0].offset_x == pytest.approx(12.0)
    assert loaded[1].scale == pytest.approx(1.1)
    assert loaded[1].offset_x == pytest.approx(0.0)
    for entry in default_entries():
        with Image.open(root / entry.output) as output:
            assert output.size == (450, 600)
    assert WINDOW_RECT == (32, 81, 424, 523)
