"""设计规则检查（DRC）与自动播放的测试。

这两个功能是「数据能不能通关」的唯一把关，所以测试重点在：
  - 该报的问题必须报（死格、未解锁页面）；
  - 不该报的不能报（正常数据要干净）；
  - 自动播放卡住时必须说清楚卡在哪。

2026-11-29 之后，真实案件已经能通关、DRC 0 违例，所以针对真实数据的断言
改成「守护这个状态」，防止以后改数据时悄悄退化。
"""

from __future__ import annotations

import copy
import sys
from pathlib import Path

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from checks import design_check, flow_is_placeholder  # noqa: E402
from play import auto_play  # noqa: E402
from schema import (  # noqa: E402
    Card,
    CardCategory,
    Flow,
    FlowNode,
    QuestionSlot,
    _sample_bundle,
    load_bundle,
)

REAL_CASE = Path(__file__).resolve().parents[3] / "Assets" / "Resources" / "Cases" / "Chapter1"


# ---------------------------------------------------------------------------
# 样例数据：工具自身的基准
# ---------------------------------------------------------------------------


def test_sample_is_playable() -> None:
    """自带样例要能从头跑到尾，否则这两个工具本身就没基准。"""
    result = auto_play(_sample_bundle())
    assert result.solved, result.text()


def test_sample_has_no_errors() -> None:
    violations = design_check(_sample_bundle())
    errors = [v for v in violations if v.severity == "error"]
    assert not errors, [str(v) for v in errors]


# ---------------------------------------------------------------------------
# 规则本身：给什么坏数据就报什么
# ---------------------------------------------------------------------------


def test_dead_slot_is_reported() -> None:
    """格子没有任何正确答案——最致命的一种，必须报 error。"""
    bundle = _sample_bundle()
    bundle.question_pages[0].slots.append(QuestionSlot(id="empty", label="没有答案"))

    violations = design_check(bundle)
    dead = [v for v in violations if v.code == "R01" and "empty" in v.where]
    assert dead, [str(v) for v in violations]
    assert dead[0].severity == "error"


def test_unreachable_clue_answer_is_reported() -> None:
    """答案指向一条拿不到的线索。"""
    bundle = _sample_bundle()
    bundle.question_pages[0].slots[0].accepted_clue_ids = ["C99"]
    violations = design_check(bundle)
    assert any(v.code == "R02" and "C99" in v.message for v in violations), [
        str(v) for v in violations
    ]


def test_page_without_unlock_is_reported() -> None:
    """页面既没配方产出、也没阶段添加——永远打不开。"""
    bundle = _sample_bundle()
    # 样例里 Q01 由 ST1.AddQuestionPageIds 添加，所以正常情况下不报
    assert not any(v.code == "R06" for v in design_check(bundle))

    bundle2 = _sample_bundle()
    bundle2.flow.nodes[0].add_question_page_ids = []
    violations = design_check(bundle2)
    assert any(v.code == "R06" for v in violations), [str(v) for v in violations]


def test_unused_card_is_warning_not_error() -> None:
    """一张谁都不用的卡是内容冗余（警告），不是数据错误。"""
    bundle = copy.deepcopy(_sample_bundle())
    bundle.cards.append(Card(id="I77", display_name="幽灵卡", category=CardCategory.Item))
    violations = design_check(bundle)
    ghost = [v for v in violations if v.code == "R03" and "I77" in v.where]
    assert ghost, [str(v) for v in violations]
    assert ghost[0].severity == "warning"


def test_placeholder_flow_is_detected() -> None:
    """占位流程：没有任何阶段配发牌/换场景。"""
    bare = Flow(start_node_id="ST1", nodes=[FlowNode(id="ST1", display_name="空的")])
    assert flow_is_placeholder(
        type(_sample_bundle())(meta=_sample_bundle().meta, flow=bare)
    )
    assert not flow_is_placeholder(_sample_bundle())


def test_placeholder_downgrades_unreachable_rules() -> None:
    """占位流程下，「拿不到」降级成警告，免得一上来几十个红叉。"""
    bundle = copy.deepcopy(_sample_bundle())
    bundle.flow = Flow(start_node_id="ST1", nodes=[FlowNode(id="ST1", display_name="占位")])
    # 这个 flow 不发任何牌，除了开局手牌其他都拿不到
    violations = design_check(bundle)
    unreachable = [v for v in violations if v.code == "R03"]
    assert unreachable, [str(v) for v in violations]
    assert all(v.severity == "warning" for v in unreachable), [str(v) for v in unreachable]


def test_auto_play_reports_where_it_stuck() -> None:
    bundle = _sample_bundle()
    bundle.question_pages[0].slots.append(QuestionSlot(id="empty", label="没有答案"))
    result = auto_play(bundle)
    assert not result.solved
    assert "卡住" in result.text()
    assert "没有答案" in result.text(), "要指出具体哪一格填不上"


# ---------------------------------------------------------------------------
# 真实案件：守护「现在能通关」这个状态
# ---------------------------------------------------------------------------


def test_real_case_is_playable() -> None:
    result = auto_play(load_bundle(REAL_CASE))
    assert result.solved, result.text()[-1200:]
    assert result.clues == 34, f"应该拿到全部 34 条线索，实际 {result.clues}"


def test_real_case_has_no_drc_errors() -> None:
    violations = design_check(load_bundle(REAL_CASE))
    errors = [v for v in violations if v.severity == "error"]
    assert not errors, [str(v) for v in errors]


def test_real_case_flow_is_configured() -> None:
    bundle = load_bundle(REAL_CASE)
    assert not flow_is_placeholder(bundle), "真实案件的流程不该还是占位骨架"
    stages = [n for n in bundle.flow.nodes if n.kind.value == "Stage"]
    assert len(stages) == 3, f"应该是三个阶段，实际 {len(stages)}"
