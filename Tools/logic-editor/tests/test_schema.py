"""数据契约的回归测试。

这些测试守两件事：
  1. 落盘格式稳定（字段名 PascalCase、枚举是字符串），Unity 侧才能读；
  2. 校验器真的能抓到引用错误，而不是「看起来通过」。
"""

from __future__ import annotations

import copy

import pytest

from schema import (
    Card,
    CardCategory,
    CaseBundle,
    Gate,
    GateKind,
    load_bundle,
    save_bundle,
    validate_bundle,
    _sample_bundle,
)


@pytest.fixture()
def sample() -> CaseBundle:
    return _sample_bundle()


def test_sample_is_valid(sample: CaseBundle) -> None:
    report = validate_bundle(sample)
    assert report.ok, [str(i) for i in report.errors]
    # 样例把莫里森也发到手上，所以不该再有「卡不可达」的警告
    assert not report.warnings, [str(i) for i in report.warnings]


def test_round_trip_keeps_data(sample: CaseBundle, tmp_path) -> None:
    save_bundle(sample, tmp_path)
    reloaded = load_bundle(tmp_path)
    assert reloaded == sample


def test_json_keys_are_pascal_case_and_enums_are_strings(sample: CaseBundle, tmp_path) -> None:
    import json

    save_bundle(sample, tmp_path)
    raw = json.loads((tmp_path / "recipes.json").read_text(encoding="utf-8"))
    assert raw[0]["Action"] == "Investigate"
    assert isinstance(raw[0]["Action"], str)
    assert "PrimaryCardId" in raw[0]

    flow = json.loads((tmp_path / "flow.json").read_text(encoding="utf-8"))
    assert "StartNodeId" in flow
    assert flow["Nodes"][0]["CompletedGate"]["Kind"] == "QuestionPageCompleted"


def test_missing_reference_is_an_error(sample: CaseBundle) -> None:
    broken = copy.deepcopy(sample)
    broken.recipes[0].output_card_ids.append("I99")
    report = validate_bundle(broken)
    assert not report.ok
    assert any(i.code == "missing-ref" and "I99" in i.message for i in report.errors)


def test_duplicate_id_is_an_error(sample: CaseBundle) -> None:
    broken = copy.deepcopy(sample)
    broken.cards.append(Card(id="I00", display_name="重复", category=CardCategory.Item))
    report = validate_bundle(broken)
    assert any(i.code == "duplicate-id" for i in report.errors)


def test_dangling_flag_is_a_warning(sample: CaseBundle) -> None:
    broken = copy.deepcopy(sample)
    broken.flow.nodes[0].completed_gate = Gate(kind=GateKind.FlagSet, target_id="never_set")
    report = validate_bundle(broken)
    assert report.ok  # flag 缺失不阻断
    assert any(i.code == "dangling-flag" for i in report.warnings)


def test_flow_deadend_is_an_error(sample: CaseBundle) -> None:
    """nextNodeId 指向不存在的节点 → 走不到终局。"""
    broken = copy.deepcopy(sample)
    broken.flow.nodes[0].next_node_id = "ST9"
    report = validate_bundle(broken)
    assert any(i.code == "flow-deadend" for i in report.errors)


def test_stage_without_next_is_a_warning(sample: CaseBundle) -> None:
    broken = copy.deepcopy(sample)
    broken.flow.nodes[0].next_node_id = None
    report = validate_bundle(broken)
    assert any(i.code == "stage-without-next" for i in report.warnings)


def test_unknown_field_is_rejected(sample: CaseBundle) -> None:
    """契约之外的新字段必须报错，而不是被静默丢弃。"""
    from pydantic import ValidationError

    data = sample.model_dump(mode="json", by_alias=True)
    data["Recipes"][0]["SomethingNew"] = 1
    with pytest.raises(ValidationError):
        CaseBundle.model_validate(data)
