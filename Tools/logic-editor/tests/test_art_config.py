"""卡牌正面 / 通用卡背贴图配置的测试。

所有写盘测试都在临时项目里做，不碰仓库里的 ArtCatalog.asset。
"""

from __future__ import annotations

import os
import sys
from pathlib import Path

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from PIL import Image  # noqa: E402
import pytest  # noqa: E402

from art_config import (  # noqa: E402
    ArtConfigError,
    ensure_dialogue_box_texture,
    load_art_config,
)


def _guid(number: int) -> str:
    return f"{number:032x}"


def _write_image(path: Path, guid: str, readable: bool = True) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    Image.new("RGBA", (8, 8), (180, 120, 80, 255)).save(path)
    meta = f"""fileFormatVersion: 2
guid: {guid}
TextureImporter:
  isReadable: {1 if readable else 0}
  maxTextureSize: 1024
"""
    path.with_name(path.name + ".meta").write_text(meta, encoding="utf-8")


def _make_project(
    tmp_path: Path,
    *,
    case_card_ids: tuple[str, ...] = ("I01", "I02"),
    cards_text: str | None = None,
) -> dict[str, object]:
    """建一个只有美术资源和案件目录的最小 Unity 项目。"""
    root = tmp_path
    art = root / "Assets" / "Art"
    case_dir = root / "Assets" / "Resources" / "Cases" / "Chapter1"
    case_dir.mkdir(parents=True, exist_ok=True)

    guids = {
        "face1": _guid(101),
        "face2": _guid(102),
        "test_card": _guid(103),
        "old_face": _guid(104),
        "back": _guid(201),
        "frame": _guid(202),
        "new_back": _guid(203),
        "photo": _guid(105),
    }
    _write_image(art / "Cards" / "Face1.png", guids["face1"], readable=True)
    _write_image(art / "Cards" / "Face2.png", guids["face2"], readable=True)
    _write_image(art / "Test" / "Cards" / "TestCard.png", guids["test_card"], readable=False)
    _write_image(art / "Cards" / "OldFace.png", guids["old_face"], readable=True)
    _write_image(art / "Photos" / "Photo1.png", guids["photo"], readable=True)
    _write_image(art / "Cards" / "Back.png", guids["back"], readable=True)
    _write_image(art / "Cards" / "Frame.png", guids["frame"], readable=True)
    _write_image(art / "Cards" / "NewBack.png", guids["new_back"], readable=True)

    if cards_text is None:
        cards_text = (
            "  Cards:\n"
            "  - CardId: I01\n"
            "    Face: {fileID: 0}\n"
            "    Back: {fileID: 0}\n"
            "  - CardId: I02\n"
            "    Face: {fileID: 0}\n"
            "    Back: {fileID: 0}\n"
            "  - CardId: OLD01\n"
            f"    Face: {{fileID: 2800000, guid: {guids['old_face']}, type: 3}}\n"
            "    Back: {fileID: 0}\n"
        )
    catalog = (
        "%YAML 1.1\n"
        "%TAG !u! tag:unity3d.com,2011:\n"
        "--- !u!114 &11400000\n"
        "MonoBehaviour:\n"
        "  m_Name: ArtCatalog\n"
        f"  DefaultCardBack: {{fileID: 2800000, guid: {guids['back']}, type: 3}}\n"
        f"{cards_text}"
    )
    (art / "ArtCatalog.asset").write_text(catalog, encoding="utf-8")

    profile = (
        "%YAML 1.1\n"
        "%TAG !u! tag:unity3d.com,2011:\n"
        "--- !u!114 &11400000\n"
        "MonoBehaviour:\n"
        "  m_Name: CardVisualProfile\n"
        f"  BackTexture: {{fileID: 2800000, guid: {guids['back']}, type: 3}}\n"
        f"  FrameTexture: {{fileID: 2800000, guid: {guids['frame']}, type: 3}}\n"
    )
    (art / "CardVisualProfile.asset").write_text(profile, encoding="utf-8")
    return {
        "root": root,
        "case_dir": case_dir,
        "art": art,
        "case_card_ids": case_card_ids,
        "guids": guids,
    }


def _config(project) -> object:
    return load_art_config(project["case_dir"], project["case_card_ids"])


def test_dialogue_box_texture_registry_is_reused_and_appended(tmp_path: Path) -> None:
    project = _make_project(tmp_path)
    root = project["root"]
    catalog = project["art"] / "ArtCatalog.asset"
    first_guid = project["guids"]["photo"]
    second_guid = project["guids"]["face1"]

    first_key = ensure_dialogue_box_texture(root, first_guid)
    assert first_key == f"box/{first_guid}"
    text = catalog.read_text(encoding="utf-8")
    assert "DialogueBoxes:" in text
    assert f"guid: {first_guid}" in text

    assert ensure_dialogue_box_texture(root, first_guid) == first_key
    second_key = ensure_dialogue_box_texture(root, second_guid)
    assert second_key == f"box/{second_guid}"
    text = catalog.read_text(encoding="utf-8")
    assert text.count("DialogueBoxes:") == 1
    assert f"Key: {first_key}" in text and f"Key: {second_key}" in text
    # 原有卡面条目不丢
    assert f"guid: {project['guids']['old_face']}" in text


def test_load_reports_current_refs_and_library(tmp_path: Path) -> None:
    project = _make_project(tmp_path)
    config = _config(project)

    assert config.face_guid("I01") is None
    assert config.face_guid("OLD01") == project["guids"]["old_face"]
    assert config.common_back_guid == project["guids"]["back"]
    assert config.default_back_guid == project["guids"]["back"]
    assert config.profile_back_guid == project["guids"]["back"]
    assert config.frame_texture_guid == project["guids"]["frame"]
    assert config.texture_for_guid(project["guids"]["face1"]).rel_path == "Assets/Art/Cards/Face1.png"
    assert config.missing_refs() == []


def test_set_face_saves_only_catalog_and_preserves_other_entries(tmp_path: Path) -> None:
    project = _make_project(tmp_path)
    config = _config(project)
    profile_before = (project["art"] / "CardVisualProfile.asset").read_text(encoding="utf-8")

    config.set_face("I01", project["guids"]["face1"])
    written = config.save()

    assert written == [project["art"] / "ArtCatalog.asset"]
    catalog_text = (project["art"] / "ArtCatalog.asset").read_text(encoding="utf-8")
    assert f"Face: {{fileID: 2800000, guid: {project['guids']['face1']}, type: 3}}" in catalog_text
    assert f"guid: {project['guids']['old_face']}" in catalog_text, "其他案件的旧卡面条目被改坏了"
    assert (project["art"] / "CardVisualProfile.asset").read_text(encoding="utf-8") == profile_before

    reloaded = _config(project)
    assert reloaded.face_guid("I01") == project["guids"]["face1"]
    assert reloaded.face_guid("I02") is None
    assert reloaded.face_guid("OLD01") == project["guids"]["old_face"]


def test_common_back_writes_catalog_and_profile(tmp_path: Path) -> None:
    project = _make_project(tmp_path)
    config = _config(project)

    config.set_common_back(project["guids"]["new_back"])
    written = config.save()

    assert {path.name for path in written} == {"ArtCatalog.asset", "CardVisualProfile.asset"}
    catalog_text = (project["art"] / "ArtCatalog.asset").read_text(encoding="utf-8")
    profile_text = (project["art"] / "CardVisualProfile.asset").read_text(encoding="utf-8")
    assert catalog_text.count(f"guid: {project['guids']['new_back']}") == 1
    assert f"BackTexture: {{fileID: 2800000, guid: {project['guids']['new_back']}, type: 3}}" in profile_text
    assert f"FrameTexture: {{fileID: 2800000, guid: {project['guids']['frame']}, type: 3}}" in profile_text

    reloaded = _config(project)
    assert reloaded.common_back_guid == project["guids"]["new_back"]
    assert reloaded.default_back_guid == project["guids"]["new_back"]
    assert reloaded.profile_back_guid == project["guids"]["new_back"]


def test_new_card_face_is_appended_without_touching_others(tmp_path: Path) -> None:
    project = _make_project(tmp_path, case_card_ids=("I01", "NEW01"))
    config = _config(project)

    config.set_face("NEW01", project["guids"]["face2"])
    config.save()

    catalog_text = (project["art"] / "ArtCatalog.asset").read_text(encoding="utf-8")
    assert "  - CardId: NEW01\n" in catalog_text
    assert "  - CardId: OLD01\n" in catalog_text
    reloaded = _config(project)
    assert reloaded.face_guid("NEW01") == project["guids"]["face2"]
    assert reloaded.face_guid("OLD01") == project["guids"]["old_face"]


def test_clearing_face_writes_empty_ref(tmp_path: Path) -> None:
    project = _make_project(tmp_path)
    config = _config(project)
    config.set_face("I01", project["guids"]["face1"])
    config.save()

    reloaded = _config(project)
    reloaded.set_face("I01", None)
    reloaded.save()

    catalog_text = (project["art"] / "ArtCatalog.asset").read_text(encoding="utf-8")
    assert "  - CardId: I01\n    Face: {fileID: 0}\n" in catalog_text
    assert _config(project).face_guid("I01") is None


def test_save_without_changes_does_not_touch_files(tmp_path: Path) -> None:
    project = _make_project(tmp_path, case_card_ids=("I01", "MISSING01"))
    catalog_path = project["art"] / "ArtCatalog.asset"
    profile_path = project["art"] / "CardVisualProfile.asset"
    catalog_before = catalog_path.read_bytes()
    profile_before = profile_path.read_bytes()

    config = _config(project)
    assert config.save() == []

    assert catalog_path.read_bytes() == catalog_before
    assert profile_path.read_bytes() == profile_before
    assert "MISSING01" not in catalog_path.read_text(encoding="utf-8")


def test_empty_cards_list_is_converted_when_adding_first_face(tmp_path: Path) -> None:
    project = _make_project(
        tmp_path,
        case_card_ids=("I01",),
        cards_text="  Cards: []\n",
    )
    config = _config(project)
    assert config.face_guid("I01") is None

    config.set_face("I01", project["guids"]["face1"])
    config.save()

    catalog_text = (project["art"] / "ArtCatalog.asset").read_text(encoding="utf-8")
    assert "  Cards: []\n" not in catalog_text
    assert "  Cards:\n  - CardId: I01\n" in catalog_text
    assert _config(project).face_guid("I01") == project["guids"]["face1"]


def test_missing_reference_blocks_save(tmp_path: Path) -> None:
    project = _make_project(tmp_path)
    config = _config(project)
    catalog_path = project["art"] / "ArtCatalog.asset"
    before = catalog_path.read_bytes()

    config.set_face("I01", _guid(999))
    assert "卡牌 I01 的正面贴图引用丢失" in config.missing_refs()
    with pytest.raises(ArtConfigError):
        config.save()
    assert catalog_path.read_bytes() == before


def test_unreadable_refs_lists_missing_readwrite(tmp_path: Path) -> None:
    project = _make_project(tmp_path)
    config = _config(project)
    config.set_face("I01", project["guids"]["test_card"])

    assert config.unreadable_refs() == ["Assets/Art/Test/Cards/TestCard.png"]

    readable_face = _config(project)
    readable_face.set_face("I01", project["guids"]["face1"])
    assert readable_face.unreadable_refs() == []


def test_unity_importer_treats_test_cards_as_card_surface() -> None:
    importer = _ROOT.parents[1] / "Assets" / "Editor" / "ArtTextureImporter.cs"
    text = importer.read_text(encoding="utf-8")
    assert 'ArtRoot + "Test/Cards/"' in text
    assert 'ArtRoot + "Photos/"' in text


def test_category_back_writes_catalog_and_falls_back_to_common(tmp_path: Path) -> None:
    project = _make_project(tmp_path)
    config = _config(project)
    profile_before = (project["art"] / "CardVisualProfile.asset").read_text(encoding="utf-8")

    assert config.category_back_guid("Item") is None
    assert config.category_back_guid("物品") is None
    assert config.effective_back_guid("Item") == project["guids"]["back"]
    assert config.effective_back_guid("Location") == project["guids"]["back"]

    config.set_category_back("物品", project["guids"]["new_back"])
    written = config.save()

    assert written == [project["art"] / "ArtCatalog.asset"]
    catalog_text = (project["art"] / "ArtCatalog.asset").read_text(encoding="utf-8")
    assert f"ItemCardBack: {{fileID: 2800000, guid: {project['guids']['new_back']}, type: 3}}" in catalog_text
    assert (project["art"] / "CardVisualProfile.asset").read_text(encoding="utf-8") == profile_before

    reloaded = _config(project)
    assert reloaded.category_back_guid("Item") == project["guids"]["new_back"]
    assert reloaded.category_back_guid("Location") is None
    assert reloaded.effective_back_guid("Item") == project["guids"]["new_back"]
    assert reloaded.effective_back_guid("Location") == project["guids"]["back"]
    assert reloaded.common_back_guid == project["guids"]["back"]

    reloaded.set_category_back("Item", None)
    reloaded.save()
    catalog_text = (project["art"] / "ArtCatalog.asset").read_text(encoding="utf-8")
    assert "ItemCardBack: {fileID: 0}" in catalog_text
    assert _config(project).effective_back_guid("Item") == project["guids"]["back"]


def test_category_back_reports_missing_and_unreadable_refs(tmp_path: Path) -> None:
    project = _make_project(tmp_path)
    config = _config(project)
    config.set_category_back("Person", project["guids"]["test_card"])

    assert config.unreadable_refs() == ["Assets/Art/Test/Cards/TestCard.png"]
    config.set_category_back("Person", _guid(999))
    assert "人物卡背贴图引用丢失" in config.missing_refs()
    with pytest.raises(ArtConfigError):
        config.save()


def test_card_art_dialog_lists_cards_separated_by_category(tmp_path: Path) -> None:
    from PyQt6.QtWidgets import QApplication

    app = QApplication.instance() or QApplication([])  # noqa: F841
    from ui.card_art_dialog import CardArtDialog

    project = _make_project(tmp_path)
    dialog = CardArtDialog(
        project["case_dir"],
        [("I01", "第一张卡", "物品"), ("I02", "第二张卡", "地点")],
    )
    try:
        assert dialog.config.common_back_guid == project["guids"]["back"]
        assert dialog.category_tabs.count() == 4
        assert [dialog.category_tabs.tabText(i) for i in range(4)] == [
            "物品", "地点", "人物", "通用卡背"
        ]
        # 默认显示物品类型，只列出物品卡
        assert dialog._active_category == "Item"
        assert dialog.card_list.count() == 1
        assert dialog.card_title.text().startswith("I01")
        assert dialog.face_choose_button.isEnabled()
        assert dialog.back_choose_button.isEnabled()
        assert dialog.back_box.title() == "物品卡背"

        dialog.category_tabs.setCurrentIndex(1)
        assert dialog._active_category == "Location"
        assert dialog.card_list.count() == 1
        assert dialog.card_title.text().startswith("I02")
        assert dialog.back_box.title() == "地点卡背"

        dialog.card_search.setText("I01")
        assert dialog.card_list.count() == 0
        assert not dialog.face_choose_button.isEnabled()
        assert dialog.back_choose_button.isEnabled(), "没选中卡时仍要能换本类型卡背"

        dialog.card_search.setText("")
        dialog.category_tabs.setCurrentIndex(3)
        assert dialog.content_stack.currentWidget() is dialog.common_panel
        assert dialog.common_back_choose_button.isEnabled()
        assert dialog.common_back_info.text().startswith("当前：")
    finally:
        dialog.deleteLater()


def test_card_art_dialog_choose_and_clear_category_back(tmp_path: Path) -> None:
    from PyQt6.QtWidgets import QApplication

    app = QApplication.instance() or QApplication([])  # noqa: F841
    from ui.card_art_dialog import CardArtDialog

    project = _make_project(tmp_path)
    dialog = CardArtDialog(project["case_dir"], [("I01", "物品卡", "物品")])
    try:
        new_back = dialog.config.texture_for_guid(project["guids"]["new_back"])
        dialog._pick_texture = lambda _title, _guid: new_back
        dialog.back_choose_button.click()
        assert dialog.config.category_back_guid("Item") == project["guids"]["new_back"]
        assert dialog.back_clear_button.isEnabled()
        assert "仅物品使用" in dialog.back_info.text()
        assert dialog._dirty

        dialog.back_clear_button.click()
        assert dialog.config.category_back_guid("Item") is None
        assert not dialog.back_clear_button.isEnabled()
        assert "沿用通用卡背" in dialog.back_info.text()
    finally:
        dialog._dirty = False
        dialog.deleteLater()


def test_texture_picker_filters_and_returns_selected_asset(tmp_path: Path) -> None:
    from PyQt6.QtWidgets import QApplication

    app = QApplication.instance() or QApplication([])  # noqa: F841
    from ui.card_art_dialog import TexturePickerDialog

    project = _make_project(tmp_path)
    config = _config(project)
    picker = TexturePickerDialog(
        None,
        config.texture_assets(),
        config.common_back_guid,
        "选择卡背",
    )
    try:
        assert picker.list_widget.count() == len([a for a in config.texture_assets() if not a.is_test])
        picker.search.setText("NewBack")
        assert picker.list_widget.count() == 1
        assert picker.choose_button.isEnabled()
        picker._accept_selected()
        assert picker.selected_asset is not None
        assert picker.selected_asset.guid == project["guids"]["new_back"]

        photo_picker = TexturePickerDialog(
            None,
            config.texture_assets(),
            None,
            "选择照片",
        )
        try:
            photo_picker.search.setText("Photo1")
            assert photo_picker.list_widget.count() == 1
            photo_picker._accept_selected()
            assert photo_picker.selected_asset is not None
            assert photo_picker.selected_asset.guid == project["guids"]["photo"]
        finally:
            photo_picker.deleteLater()
    finally:
        picker.deleteLater()


def test_art_dialog_works_with_no_cards(tmp_path: Path) -> None:
    from PyQt6.QtWidgets import QApplication

    app = QApplication.instance() or QApplication([])  # noqa: F841
    from ui.card_art_dialog import CardArtDialog

    project = _make_project(tmp_path, case_card_ids=())
    dialog = CardArtDialog(project["case_dir"], [])
    try:
        assert dialog.card_list.count() == 0
        assert not dialog.face_choose_button.isEnabled()
        assert dialog.back_choose_button.isEnabled()
        dialog.category_tabs.setCurrentIndex(3)
        assert dialog.common_back_choose_button.isEnabled()
    finally:
        dialog.deleteLater()
