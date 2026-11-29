"""导入合并逻辑的测试。

重点守两件事：
  1. 合并模式**绝不**用 xlsx 的空值覆盖手改的值；
  2. 导入只碰设定的那几张表，不碰 flow / 台词 / 报纸。
"""

from __future__ import annotations

import sys
from pathlib import Path
from types import SimpleNamespace

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from importer.merge import Mode, apply_parts, diff_parts, is_blank  # noqa: E402
from schema import (  # noqa: E402
    Card,
    CardCategory,
    CaseMeta,
    CaseBundle,
    Flow,
)


def make_parts(**overrides) -> SimpleNamespace:
    base = dict(
        cards=[],
        clues=[],
        question_pages=[],
        scenes=[],
        detectives=[],
        recipes=[],
    )
    base.update(overrides)
    return SimpleNamespace(**base)


def make_bundle(cards=None) -> CaseBundle:
    return CaseBundle(
        meta=CaseMeta(id="t", title="测试"),
        cards=cards or [],
        flow=Flow(start_node_id="ST1", nodes=[]),
    )


def test_is_blank_treats_false_and_zero_as_values() -> None:
    assert is_blank(None)
    assert is_blank("")
    assert is_blank([])
    assert not is_blank(False)
    assert not is_blank(0)
    assert not is_blank("x")


def test_merge_keeps_manual_value_when_xlsx_is_blank() -> None:
    bundle = make_bundle(
        [Card(id="I00", display_name="旧名", category=CardCategory.Item, description="我手补的说明")]
    )
    incoming = make_parts(
        cards=[Card(id="I00", display_name="新名", category=CardCategory.Item, description="")]
    )

    diff = diff_parts(bundle, incoming, Mode.Merge)
    assert diff.total == 1, "空描述不该算作变更"

    apply_parts(bundle, incoming, Mode.Merge)
    card = bundle.cards[0]
    assert card.display_name == "新名", "xlsx 有值就该覆盖"
    assert card.description == "我手补的说明", "xlsx 为空不该覆盖手改的值"


def test_merge_keeps_items_missing_from_xlsx() -> None:
    bundle = make_bundle(
        [
            Card(id="I00", display_name="甲", category=CardCategory.Item),
            Card(id="I99", display_name="手工加的", category=CardCategory.Item),
        ]
    )
    incoming = make_parts(cards=[Card(id="I00", display_name="甲", category=CardCategory.Item)])

    apply_parts(bundle, incoming, Mode.Merge)
    assert any(c.id == "I99" for c in bundle.cards), "合并模式不该删掉 xlsx 里没有的条目"


def test_replace_mode_uses_xlsx_verbatim() -> None:
    bundle = make_bundle(
        [
            Card(id="I00", display_name="旧名", category=CardCategory.Item, description="手补"),
            Card(id="I99", display_name="多余", category=CardCategory.Item),
        ]
    )
    incoming = make_parts(
        cards=[Card(id="I00", display_name="新名", category=CardCategory.Item, description="")]
    )

    diff = diff_parts(bundle, incoming, Mode.Replace)
    kinds = {(c.obj_id, c.kind) for c in diff.changes}
    assert ("I00", "修改") in kinds
    assert ("I99", "删除") in kinds

    apply_parts(bundle, incoming, Mode.Replace)
    assert [c.id for c in bundle.cards] == ["I00"]
    assert bundle.cards[0].description == "", "替换模式以 xlsx 为准"


def test_diff_marks_new_items() -> None:
    bundle = make_bundle([])
    incoming = make_parts(cards=[Card(id="I07", display_name="新卡", category=CardCategory.Item)])
    diff = diff_parts(bundle, incoming, Mode.Merge)
    assert diff.total == 1
    assert diff.changes[0].kind == "新增"
    assert diff.changes[0].table == "卡牌"


def test_apply_does_not_touch_flow_dialogues_newspapers() -> None:
    bundle = make_bundle([])
    bundle.flow.start_node_id = "ST9"
    before_flow = bundle.flow.model_dump()
    before_dialogues = len(bundle.dialogues)
    before_newspapers = len(bundle.newspapers)

    incoming = make_parts(cards=[Card(id="I07", display_name="新卡", category=CardCategory.Item)])
    apply_parts(bundle, incoming, Mode.Replace)

    assert bundle.flow.model_dump() == before_flow, "导入不该动流程"
    assert len(bundle.dialogues) == before_dialogues
    assert len(bundle.newspapers) == before_newspapers


def test_import_parts_from_real_xlsx() -> None:
    """真实设定集：解析结果要对得上已知数量。"""
    from importer.settei import SOURCE_XLSX, ReviewLog, import_parts

    assert SOURCE_XLSX.exists(), f"找不到设定集：{SOURCE_XLSX}"
    parts = import_parts(SOURCE_XLSX, ReviewLog())
    assert len(parts.cards) == 27, "I12 短刀 / P03 老警长按内容决定不做成桌面卡"
    assert len(parts.clues) == 34
    assert len(parts.recipes) == 30
    assert len(parts.question_pages) == 5
    assert len(parts.scenes) == 5
    assert len(parts.detectives) == 2
