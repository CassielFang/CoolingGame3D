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
    CaseStage,
    Flow,
    FlowNode,
    FlowNodeKind,
    Gate,
    GateKind,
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


def test_recipe_performed_gate_rules() -> None:
    """RecipePerformed 门控：配方必须在门控判定所在的节点内可执行（阶段匹配）。"""
    # 正常：ST1（Stage1）门控 R001（Stage1）→ 不报 R08
    ok = _sample_bundle()
    ok.flow.nodes[0].completed_gate = Gate(kind=GateKind.RecipePerformed, target_id="R001")
    assert not any(v.code == "R08" for v in design_check(ok)), [
        str(v) for v in design_check(ok) if v.code == "R08"
    ]

    # 阶段不匹配：R001 要求 Stage2，但门控在 ST1（Stage1）完成时判定 → error
    # （进入节点会重置「本节点已执行配方」，所以该配方在 ST1 内永远执行不了）
    mismatch = _sample_bundle()
    mismatch.flow.nodes[0].completed_gate = Gate(kind=GateKind.RecipePerformed, target_id="R001")
    next(r for r in mismatch.recipes if r.id == "R001").required_case_stage = CaseStage.Stage2
    bad = [v for v in design_check(mismatch) if v.code == "R08"]
    assert bad, "阶段不匹配的 RecipePerformed 门控必须报 R08"
    assert bad[0].severity == "error"
    assert "阶段" in bad[0].message

    # 指向不存在的配方 → error
    missing = _sample_bundle()
    missing.flow.nodes[0].completed_gate = Gate(kind=GateKind.RecipePerformed, target_id="R999")
    bad = [v for v in design_check(missing) if v.code == "R08" and "R999" in v.message]
    assert bad and bad[0].severity == "error", [str(v) for v in design_check(missing)]

    # 下一节点的 EnterGate 在上一节点判定：R001 要求 Stage2，上一节点 ST1 是 Stage1 → error
    enter = _sample_bundle()
    enter.flow.nodes[1].enter_gates = [
        Gate(kind=GateKind.RecipePerformed, target_id="R001")
    ]
    next(r for r in enter.recipes if r.id == "R001").required_case_stage = CaseStage.Stage2
    bad = [v for v in design_check(enter) if v.code == "R08" and v.where == "ST2"]
    assert bad and bad[0].severity == "error", [str(v) for v in design_check(enter)]
    assert "上一节点阶段" in bad[0].message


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
    """新流程：ST1 / ST2 / ST3 / ST4(Stage3) / ST5(揭示) / ST6(Ending)。"""
    bundle = load_bundle(REAL_CASE)
    assert not flow_is_placeholder(bundle), "真实案件的流程不该还是占位骨架"
    assert [n.id for n in bundle.flow.nodes] == ["ST1", "ST2", "ST3", "ST4", "ST5", "ST6"], (
        "新流程应为 ST1/ST2/ST3/ST4(Stage3)/ST5(揭示)/ST6(Ending)"
    )
    nodes = {node.id: node for node in bundle.flow.nodes}
    for stage_id in ("ST1", "ST2", "ST3", "ST4", "ST5"):
        assert nodes[stage_id].kind is FlowNodeKind.Stage, f"{stage_id} 应为 Stage"
    assert nodes["ST6"].kind is FlowNodeKind.Ending, "ST6 应为 Ending"
    assert nodes["ST6"].next_node_id is None
    assert nodes["ST1"].next_node_id == "ST2"
    assert nodes["ST2"].next_node_id == "ST3"
    assert nodes["ST3"].next_node_id == "ST4"
    assert nodes["ST4"].next_node_id == "ST5"
    assert nodes["ST5"].next_node_id == "ST6"


def test_real_case_new_flow_fields() -> None:
    """新字段契约：ST2 插前/移除 Q03、ST3 清 Q01/Q02/Q04 并加 Q05、
    ST4(Stage3) 移除非人物卡 + RecipePerformed(R033)、ST5 揭示 + RecipePerformed(R030)。"""
    bundle = load_bundle(REAL_CASE)
    nodes = {node.id: node for node in bundle.flow.nodes}

    # ST2：进入时移除 Q03，AddQuestionPageIds 按顺序插到最前（Q04 成为 Primary）
    st2 = nodes["ST2"]
    assert st2.add_question_page_ids == ["Q04"]
    assert st2.add_question_pages_to_front, "ST2 的 AddQuestionPageIds 应插到最前"
    assert "Q03" in st2.remove_question_page_ids
    assert "Q04" not in st2.remove_question_page_ids

    # ST3：Q04 完成后进入 ST3，移除 Q01/Q02/Q04 并追加 Q05
    st3 = nodes["ST3"]
    assert st3.case_stage is CaseStage.Stage2
    assert set(st3.remove_question_page_ids) == {"Q01", "Q02", "Q04"}
    assert st3.add_question_page_ids == ["Q05"]
    # ST3 清桌后重发 MP01/MP02/I00；I11 由 R025/R026（调查 I00）在新版设定集里产出。
    assert st3.clear_cards, "ST3 应清桌"
    assert st3.grant_card_ids == ["MP01", "MP02", "I00"], "ST3 重发两张人物卡与 I00"
    assert "I11" not in st3.grant_card_ids

    # ST4：第四阶段（Stage3）。不整桌清卡，只移除旧非人物卡；只补 I13 / P02；
    # 门控 = 本节点内执行 R033「调查 I13」
    st4 = nodes["ST4"]
    assert st4.case_stage is CaseStage.Stage3
    assert st4.remove_non_person_cards, "ST4 应开启 RemoveNonPersonCards"
    assert not st4.clear_cards, "ST4 不清空整桌"
    assert st4.grant_card_ids == ["I13", "P02"]
    gate = st4.completed_gate
    assert gate is not None
    assert gate.kind is GateKind.RecipePerformed
    assert gate.target_id == "R033"

    # ST5（原 ST4）：旧揭示节点，移除旧非人物卡后发 P08/I12/I13/P02，门控 R030
    st5 = nodes["ST5"]
    assert st5.case_stage is CaseStage.Stage2
    assert st5.remove_non_person_cards
    assert st5.grant_card_ids == ["P08", "I12", "I13", "P02"]
    gate = st5.completed_gate
    assert gate is not None
    assert gate.kind is GateKind.RecipePerformed
    assert gate.target_id == "R030"

    # 空产出的 R030：阶段 2 可执行；R033：阶段 3 可执行，成功 Perform 过即算（产出为空也算）
    r030 = next(r for r in bundle.recipes if r.id == "R030")
    assert r030.required_case_stage is CaseStage.Stage2
    assert not r030.output_card_ids and not r030.output_clue_ids
    assert not r030.output_question_page_ids
    assert not r030.consumed_card_ids
    r033 = next(r for r in bundle.recipes if r.id == "R033")
    assert r033.required_case_stage is CaseStage.Stage3
    assert r033.primary_card_id == "I13"
    assert not r033.required_context_card_ids
    assert not r033.output_card_ids and not r033.output_clue_ids
    assert not r033.output_question_page_ids
    assert not r033.consumed_card_ids


def test_real_case_new_flow_auto_play() -> None:
    """自动回放要真的走到 Ending，R033 在 ST4、R030 在 ST5 各执行一次，
    Q01/Q02 移除后不再要求完成。"""
    bundle = load_bundle(REAL_CASE)
    result = auto_play(bundle)

    assert result.solved, result.text()[-1500:]
    assert result.ended, "必须真的进入 ST6 Ending 节点"
    assert result.stuck_at == ""
    assert result.nodes_entered == ["ST1", "ST2", "ST3", "ST4", "ST5", "ST6"]
    assert result.clues == 34, f"应该拿到全部 34 条线索，实际 {result.clues}"

    # Q01/Q02 在 ST3 进入时被移除（此时还没填满，属于设定取舍），不要求完成；
    # 完成过的是 Q03、Q04、Q05。
    assert result.completed_pages == {"Q03", "Q04", "Q05"}

    # 空产出的 R033 只在 ST4 执行一次，R030 只在 ST5 执行一次（阶段不匹配的节点不提前执行）
    r033_nodes = [node for node, recipe in result.fired_recipes if recipe == "R033"]
    assert r033_nodes == ["ST4"], f"R033 应在 ST4 执行一次，实际 {r033_nodes}"
    r030_nodes = [node for node, recipe in result.fired_recipes if recipe == "R030"]
    assert r030_nodes == ["ST5"], f"R030 应在 ST5 执行一次，实际 {r030_nodes}"
    # 空产出配方也要在回放记录里留下执行痕迹（否则只看到门控「已执行」却查不到执行过什么）
    assert "R033 调查" in result.text() and "R030 调查" in result.text(), result.text()[-800:]
    assert "空产出" in result.text()

    # 问题本顺序：ST2 插前 Q04；ST3 移除三页后只剩 Q05；ST4/ST5/ST6 保持 Q05
    assert result.pages_by_node["ST2"][0] == "Q04"
    assert result.pages_by_node["ST3"] == ["Q05"]
    assert result.pages_by_node["ST4"] == ["Q05"]
    assert result.pages_by_node["ST5"] == ["Q05"]
    assert result.pages_by_node["ST6"] == ["Q05"]

    # ST4 进入时移除旧非人物卡（保留人物卡），只补 I13/P02；旧的 I10/S04/I00 不回来
    board = result.board_by_node["ST4"]
    for gone in ("I10", "S04", "I00", "I11", "P01"):
        assert gone not in board, f"{gone} 不应在 ST4 桌面上"
    for kept in ("I13", "P02", "MP01", "MP02"):
        assert kept in board, f"{kept} 应在 ST4 桌面上"

    # ST5（原 ST4 揭示节点）在 R033 后进入：移除旧非人物卡后发 P08/I12/I13/P02
    board5 = result.board_by_node["ST5"]
    for gone in ("I10", "S04", "P01"):
        assert gone not in board5, f"{gone} 不应在 ST5 桌面上"
    for kept in ("I00", "I11", "I12", "I13", "P02", "MP01", "MP02", "P08"):
        assert kept in board5, f"{kept} 应在 ST5 桌面上"

    # ST6 清桌面
    assert result.board_by_node["ST6"] == set()


def test_real_case_i11_rederived_in_st3() -> None:
    """ST3 清桌后 I11 被清掉，由 R025/R026（调查 I00）重新产出，再被 R027 使用。"""
    bundle = load_bundle(REAL_CASE)
    result = auto_play(bundle)
    assert result.solved, result.text()[-1500:]
    assert "I11" in result.board_by_node["ST2"], "ST2 的 R018 应把 I11 放上桌面"
    assert "I11" in result.board_by_node["ST3"], "ST3 的 R025/R026 应重新产出 I11"
    assert ("ST3", "R027") in result.fired_recipes, "ST3 的 R027 以 I11 为材料"
    assert any(r in ("R025", "R026") for n, r in result.fired_recipes if n == "ST3")


def test_real_case_dialogue_and_card_bindings() -> None:
    """转场/对白/卡牌绑定不丢：VN00 开场、VN27 三天后、VN04/VN05 移到 R002/R003、VN26 结局、
    R020→I12、I11 跨场景；并且这些绑定在自动回放轨迹里真的出现过。"""
    bundle = load_bundle(REAL_CASE)
    nodes = {node.id: node for node in bundle.flow.nodes}
    recipes = {recipe.id: recipe for recipe in bundle.recipes}
    cards = {card.id: card for card in bundle.cards}

    # 开场黑屏挪到 OpeningDialogueId；「三天后」黑屏挂 ST2 进入；
    # N03 挂在 ST3 进入（EnterNewspaperId），不再挂在 ST2 完成
    assert bundle.meta.opening_dialogue_id == "VN00"
    assert bundle.meta.closing_dialogue_id is None
    assert nodes["ST1"].enter_dialogue_id is None
    assert nodes["ST2"].enter_dialogue_id == "VN27"
    assert nodes["ST1"].completed_dialogue_id == "VN01"
    assert nodes["ST2"].completed_dialogue_id == "VN02"
    assert nodes["ST2"].completed_newspaper_id is None, "N03 已从 ST2 完成挪到 ST3 进入"
    assert nodes["ST3"].enter_newspaper_id == "N03"
    assert nodes["ST3"].completed_newspaper_id is None
    assert nodes["ST6"].enter_dialogue_id == "VN26", "结局对白挂在 ST6 进入"

    # VN04/VN05 从 R001 移到 R002/R003（分别调查 I01/I02）
    assert recipes["R001"].show_dialogue_ids == []
    assert recipes["R002"].show_dialogue_ids == ["VN04"]
    assert recipes["R003"].show_dialogue_ids == ["VN05"]

    # R020 = MP01 与 P02 的 Talk，产出 I12 短刀；I11 在 ST3 由 R025/R026 重新产出，不需要跨场景
    assert recipes["R020"].primary_card_id == "P02"
    assert recipes["R020"].required_detective_id == "MP01"
    assert "I12" in recipes["R020"].output_card_ids
    assert recipes["R027"].primary_card_id == "I00"
    assert "I11" in recipes["R027"].required_context_card_ids
    assert cards["I11"].cross_scene is False, "I11 不跨场景：ST3 清桌后靠 R025/R026 重新产出"
    assert cards["I12"].display_name == "画师的短刀"

    # 回放轨迹里能看到这些绑定真的触发过
    result = auto_play(bundle)
    assert result.solved, result.text()[-1500:]
    text = result.text()
    for expected in (
        "开场对白 VN00「开场」",
        "对白 VN27「第二阶段开场」",
        "对白 VN04",
        "对白 VN05",
        "完成对白 VN01「第一阶段结束」",
        "完成对白 VN02「教堂问讯之后」",
        "报纸 N03「连环杀手落网」",
        "对白 VN26「案件一的结局」",
    ):
        assert expected in text, f"回放轨迹里应记录：{expected}"
