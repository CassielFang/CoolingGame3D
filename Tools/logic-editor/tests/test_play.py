"""自动回放 / 规则引擎回归测试。

用一张**合成的新流程小案**覆盖新语义（不依赖真实数据，A 改数据期间也能跑）：

  ST1（阶段 1，发 I00/I10/P01 + Q01）→ ST2（阶段 2，先移除旧非人物卡，再发 P08/I12/I13/P02，
  插前 Q03，清 Q01）→ ST3（清 Q03，插前 Q04，发 I00ST3）→ ST4（移除旧非人物卡，再发
  I12/I13/P02，门控 = ``RecipePerformed(R030)``，R030 空产出）→ ST5（Ending，清桌面）。

真实数据的自动回放断言在 ``test_checks.py``。
"""

from __future__ import annotations

import sys
from pathlib import Path

_ROOT = Path(__file__).resolve().parent.parent
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from play import Engine, auto_play  # noqa: E402
from schema import (  # noqa: E402
    ActionKind,
    Card,
    CardCategory,
    CaseBundle,
    CaseMeta,
    CaseStage,
    Clue,
    Flow,
    FlowNode,
    FlowNodeKind,
    Gate,
    GateKind,
    QuestionPage,
    QuestionSlot,
    Recipe,
)

ALL_STAGES = ["ST1", "ST2", "ST3", "ST4", "ST5"]


def _card(card_id: str, name: str, category: CardCategory = CardCategory.Item) -> Card:
    return Card(id=card_id, display_name=name, category=category)


def _new_flow_bundle() -> CaseBundle:
    """合成新流程案：5 个节点，ST4 门控是空产出的 R030。"""
    return CaseBundle(
        meta=CaseMeta(
            id="newflow",
            title="新流程合成案",
            start_scene_id="S00",
            starting_detective_id="MP01",
            starting_card_ids=[],
            final_question_page_id="Q04",
        ),
        cards=[
            _card("S00", "警察局", CardCategory.Location),
            _card("I00", "案件档案"),
            _card("I01", "旧资料"),
            _card("I10", "旧证物"),
            _card("P01", "证人甲", CardCategory.Person),
            _card("P08", "档案管理员", CardCategory.Person),
            _card("P02", "警长", CardCategory.Person),
            _card("MP01", "莫里森", CardCategory.Person),
            _card("I11", "旧证词"),
            _card("I12", "新证物"),
            _card("I13", "关键物证"),
            _card("I00ST3", "阶段三档案"),
        ],
        clues=[
            Clue(id=f"C{n:02d}", text=f"线索{n:02d}") for n in range(1, 17)
        ],
        question_pages=[
            QuestionPage(
                id="Q01",
                title="第一页",
                slots=[
                    QuestionSlot(id="dead", label="死者", accepted_clue_ids=["C01"]),
                    QuestionSlot(id="weapon", label="凶器", accepted_clue_ids=["C02"]),
                ],
            ),
            QuestionPage(
                id="Q03",
                title="阶段二页",
                slots=[
                    QuestionSlot(id="a", label="甲", accepted_clue_ids=["C11"]),
                    QuestionSlot(id="b", label="乙", accepted_clue_ids=["C12"]),
                    QuestionSlot(id="c", label="丙", accepted_clue_ids=["C13"]),
                    QuestionSlot(id="d", label="丁", accepted_clue_ids=["C14"]),
                ],
            ),
            QuestionPage(
                id="Q04",
                title="阶段三页",
                slots=[
                    QuestionSlot(id="e", label="戊", accepted_clue_ids=["C15"]),
                    QuestionSlot(id="f", label="己", accepted_clue_ids=["C16"]),
                ],
            ),
        ],
        scenes=[],  # 场景名统一走 Cards
        detectives=[],
        dialogues=[],
        newspapers=[],
        recipes=[
            # 阶段 1：I00 → I01 + C01/C02，消耗 I00
            Recipe(
                id="R001",
                action=ActionKind.Investigate,
                primary_card_id="I00",
                required_case_stage=CaseStage.Stage1,
                output_card_ids=["I01"],
                output_clue_ids=["C01", "C02"],
                consumed_card_ids=["I00"],
            ),
            # 阶段 2：P01（人物卡，移除非人物卡后保留）→ I11 + C11
            Recipe(
                id="R002",
                action=ActionKind.Talk,
                primary_card_id="P01",
                required_case_stage=CaseStage.Stage2,
                output_card_ids=["I11"],
                output_clue_ids=["C11"],
            ),
            # 阶段 2：P01 + I12（ST2 移除后新发的物品卡）→ C12
            Recipe(
                id="R003",
                action=ActionKind.Talk,
                primary_card_id="P01",
                required_context_card_ids=["I12"],
                required_case_stage=CaseStage.Stage2,
                output_clue_ids=["C12"],
            ),
            # 阶段 2：P08 → I00 + C13
            Recipe(
                id="R004",
                action=ActionKind.Investigate,
                primary_card_id="P08",
                required_case_stage=CaseStage.Stage2,
                output_card_ids=["I00"],
                output_clue_ids=["C13"],
            ),
            # 阶段 2：I00 + I12 → C14
            Recipe(
                id="R005",
                action=ActionKind.Investigate,
                primary_card_id="I00",
                required_context_card_ids=["I12"],
                required_case_stage=CaseStage.Stage2,
                output_clue_ids=["C14"],
            ),
            # 阶段 2：I00ST3（ST3 发）→ C15
            Recipe(
                id="R006",
                action=ActionKind.Investigate,
                primary_card_id="I00ST3",
                required_case_stage=CaseStage.Stage2,
                output_clue_ids=["C15"],
            ),
            # 阶段 2：P02 → 空产出；只有 ST4 的 RecipePerformed 门控点名它
            Recipe(
                id="R030",
                note="阶段二可提前执行的空产出配方",
                action=ActionKind.Investigate,
                primary_card_id="P02",
                required_case_stage=CaseStage.Stage2,
            ),
            # 阶段 2：P02 → C16
            Recipe(
                id="R031",
                action=ActionKind.Talk,
                primary_card_id="P02",
                required_case_stage=CaseStage.Stage2,
                output_clue_ids=["C16"],
            ),
        ],
        flow=Flow(
            start_node_id="ST1",
            nodes=[
                FlowNode(
                    id="ST1",
                    display_name="第一阶段",
                    case_stage=CaseStage.Stage1,
                    switch_to_scene_id="S00",
                    grant_card_ids=["I00", "I10", "P01"],
                    add_question_page_ids=["Q01"],
                    completed_gate=Gate(kind=GateKind.QuestionPageCompleted, target_id="Q01"),
                    next_node_id="ST2",
                ),
                FlowNode(
                    id="ST2",
                    display_name="第二阶段",
                    case_stage=CaseStage.Stage2,
                    switch_to_scene_id="S00",
                    remove_non_person_cards=True,
                    grant_card_ids=["P08", "I12", "I13", "P02"],
                    add_question_page_ids=["Q03"],
                    add_question_pages_to_front=True,
                    remove_question_page_ids=["Q01"],
                    completed_gate=Gate(kind=GateKind.QuestionPageCompleted, target_id="Q03"),
                    next_node_id="ST3",
                ),
                FlowNode(
                    id="ST3",
                    display_name="第三阶段",
                    case_stage=CaseStage.Stage2,
                    grant_card_ids=["I00ST3"],
                    add_question_page_ids=["Q04"],
                    add_question_pages_to_front=True,
                    remove_question_page_ids=["Q03"],
                    completed_gate=Gate(kind=GateKind.QuestionPageCompleted, target_id="Q04"),
                    next_node_id="ST4",
                ),
                FlowNode(
                    id="ST4",
                    display_name="揭示",
                    case_stage=CaseStage.Stage2,
                    switch_to_scene_id="S00",
                    remove_non_person_cards=True,
                    grant_card_ids=["I12", "I13", "P02"],
                    completed_gate=Gate(kind=GateKind.RecipePerformed, target_id="R030"),
                    next_node_id="ST5",
                ),
                FlowNode(
                    id="ST5",
                    kind=FlowNodeKind.Ending,
                    display_name="结案",
                    clear_cards=True,
                ),
            ],
        ),
    )


# ---------------------------------------------------------------------------
# 新流程自动回放
# ---------------------------------------------------------------------------


def test_new_flow_auto_play_reaches_ending_and_solves():
    result = auto_play(_new_flow_bundle())

    assert result.solved is True
    assert result.ended is True
    assert result.stuck_at == ""
    assert result.nodes_entered == ALL_STAGES
    assert result.clues == 8
    # Q01 在 ST1 填满后被 ST2 移除，Q03 在 ST2 填满后被 ST3 移除，Q04 填满后一直留到结局
    assert result.completed_pages == {"Q01", "Q03", "Q04"}
    assert result.pages_done == 3
    assert "可以通关" in result.text()


def test_new_flow_deferred_grant_is_logged_after_enter_dialogue():
    bundle = _new_flow_bundle()
    st1 = bundle.flow.nodes[0]
    st2 = next(node for node in bundle.flow.nodes if node.id == "ST2")
    st2.enter_dialogue_id = "VN27"
    st2.grant_cards_after_enter_dialogue = True

    engine = Engine(bundle)
    state = engine.initial_state()
    engine.enter_node(st1, state)
    lines = engine.enter_node(st2, state)
    text = "\n".join(lines)

    assert "对白 VN27" in text
    assert "发牌 P08" in text
    assert text.index("对白 VN27") < text.index("发牌 P08")
    assert {"P08", "I12", "I13", "P02"} <= state.desk


def test_new_flow_recipe_performed_gate_is_satisfied_by_r030_empty_output():
    result = auto_play(_new_flow_bundle())

    # 空产出的 R030 只在门控点名的 ST4 执行一次；阶段 2 的 ST2/ST3 不会白白执行
    assert [node for node, recipe in result.fired_recipes if recipe == "R030"] == ["ST4"]

    # R030 在门控满足后不再重复执行（performed 已记录）
    assert result.fired_recipes.count(("ST4", "R030")) == 1
    assert result.recipes_run == len(result.fired_recipes)
    assert "R030" in result.text()


def test_new_flow_remove_non_person_runs_before_grant():
    result = auto_play(_new_flow_bundle())

    # ST2：移除旧非人物卡 I10/I01，保留人物卡 P01；随后发的 I12/I13 不被误删
    assert result.board_by_node["ST1"] == {"I10", "P01", "I01"}
    assert result.board_by_node["ST2"] == {
        "P01", "P08", "I12", "I13", "P02", "I11", "I00",
    }
    # ST4：旧非人物卡 I10（ST1 的旧证物）与 I00ST3（ST3 发）被移除；
    # 本节点新发的物品卡 I12/I13 必须在移除之后发，所以还在；
    # 人物卡 P01/P08/P02 保留。
    board = result.board_by_node["ST4"]
    assert {"P01", "P08", "P02", "I12", "I13"} <= board
    assert "I10" not in board
    assert "I00ST3" not in board
    # ST5 清桌面
    assert result.board_by_node["ST5"] == set()


def test_new_flow_question_page_order_and_removal():
    result = auto_play(_new_flow_bundle())

    assert result.pages_by_node["ST1"] == ["Q01"]
    assert result.pages_by_node["ST2"] == ["Q03"]
    assert result.pages_by_node["ST3"] == ["Q04"]
    assert result.pages_by_node["ST4"] == ["Q04"]
    assert result.pages_by_node["ST5"] == ["Q04"]
    text = result.text()
    assert "收起问题页 Q01" in text
    assert "移除非人物卡" in text


def test_early_r030_does_not_satisfy_st4_gate_and_is_repeatable():
    """阶段 2 提前执行 R030 不能直接满足 ST4 门控；进入 ST4 后必须再执行一次。"""
    bundle = _new_flow_bundle()
    engine = Engine(bundle)
    state = engine.initial_state()
    by_id = {node.id: node for node in bundle.flow.nodes}
    st1, st2, st3, st4 = by_id["ST1"], by_id["ST2"], by_id["ST3"], by_id["ST4"]
    r030 = engine.recipes["R030"]

    engine.enter_node(st1, state)
    engine.fire(engine.recipes["R001"], state)
    engine.fill_pages(state)
    assert engine.gate_ok(st1.completed_gate, state)

    # ST2：提前执行 R030。空产出也算执行成功。
    engine.enter_node(st2, state)
    assert engine.blocked_reason(r030, state) is None
    assert engine.fire(r030, state) == []
    assert "R030" in state.performed
    assert "R030" in state.executed
    assert engine.gate_ok(st4.completed_gate, state)  # 当前 performed 里有

    # 进入 ST3：performed 清空，提前执行不能带到 ST4
    engine.enter_node(st3, state)
    assert "R030" not in state.performed
    assert not engine.gate_ok(st4.completed_gate, state)

    # 进入 ST4 后门控未满足，但 R030 仍可再执行（不是一次性配方）
    engine.enter_node(st4, state)
    assert engine.blocked_reason(r030, state) is None  # 可重复执行
    assert not engine.gate_ok(st4.completed_gate, state)
    engine.fire(r030, state)
    assert engine.gate_ok(st4.completed_gate, state)
    assert "R030" in state.performed

    # 可以继续再执行一次（repeatable），仍然记在 performed 里
    assert engine.blocked_reason(r030, state) is None
    engine.fire(r030, state)
    assert engine.gate_ok(st4.completed_gate, state)


# ---------------------------------------------------------------------------
# 问题本：插前顺序 / 移除 / 幂等
# ---------------------------------------------------------------------------


def _page(id_: str) -> QuestionPage:
    return QuestionPage(id=id_, title=id_)


def test_add_question_pages_to_front_keeps_given_order_and_removal_drops_answers():
    bundle = CaseBundle(
        meta=CaseMeta(id="pages", title="页面顺序", start_scene_id="S00"),
        cards=[],
        clues=[],
        question_pages=[_page(f"Q0{n}") for n in range(1, 6)],
        scenes=[],
        detectives=[],
        dialogues=[],
        newspapers=[],
        recipes=[],
        flow=Flow(
            start_node_id="A",
            nodes=[
                FlowNode(
                    id="A",
                    add_question_page_ids=["Q01", "Q02"],
                ),
                FlowNode(
                    id="B",
                    add_question_page_ids=["Q03"],
                    remove_question_page_ids=["Q02"],
                ),
                FlowNode(
                    id="C",
                    add_question_page_ids=["Q04", "Q05"],
                    add_question_pages_to_front=True,
                ),
                FlowNode(
                    id="D",
                    add_question_page_ids=["Q03", "Q02"],
                    remove_question_page_ids=["Q05"],
                    add_question_pages_to_front=True,
                ),
            ],
        ),
    )
    engine = Engine(bundle)
    state = engine.initial_state()
    nodes = {node.id: node for node in bundle.flow.nodes}

    engine.enter_node(nodes["A"], state)
    assert state.page_order == ["Q01", "Q02"]

    # 追加（默认）
    engine.enter_node(nodes["B"], state)
    assert state.page_order == ["Q01", "Q03"]

    # 插前：按 AddQuestionPageIds 给定顺序插到最前（不是倒序）
    engine.enter_node(nodes["C"], state)
    assert state.page_order == ["Q04", "Q05", "Q01", "Q03"]
    assert state.pages == {"Q01", "Q03", "Q04", "Q05"}

    # 收起 Q05 时丢掉这页的作答（之后重新打开等于新页）
    state.answers[("Q05", "x")] = "C01"
    state.answers[("Q01", "dead")] = "C01"
    engine.enter_node(nodes["D"], state)
    # 移除 Q05 → [Q04,Q01,Q03]；再插前 Q03（已存在，保持原位）、Q02 → [Q04,Q02,Q01,Q03]？
    # 注意：Q03 已存在时 AddAt 不移位，但 frontIndex 仍按给定列表递增，所以 Q02 插到 index 1。
    assert state.page_order == ["Q04", "Q02", "Q01", "Q03"]
    assert ("Q05", "x") not in state.answers
    assert state.answers[("Q01", "dead")] == "C01"

    # 幂等：重新打开已存在的页不会移位
    engine.enter_node(nodes["D"], state)
    assert state.page_order == ["Q04", "Q02", "Q01", "Q03"]


def test_scene_ping_pong_recipes_do_not_loop_forever():
    """来回切场景的配方（旧数据 R010/R013/R014 那类）不能把自动回放拖进死循环。"""
    bundle = CaseBundle(
        meta=CaseMeta(id="pingpong", title="切场景打转", start_scene_id="S00"),
        cards=[],
        clues=[],
        question_pages=[],
        scenes=[],
        detectives=[],
        dialogues=[],
        newspapers=[],
        recipes=[
            Recipe(
                id="G1", action=ActionKind.Go, primary_card_id="S02",
                required_case_stage=CaseStage.Stage1, output_scene_id="S02",
            ),
            Recipe(
                id="G2", action=ActionKind.Go, primary_card_id="S00",
                required_case_stage=CaseStage.Stage1, output_scene_id="S00",
            ),
        ],
        flow=Flow(
            start_node_id="A",
            nodes=[
                FlowNode(
                    id="A",
                    case_stage=CaseStage.Stage1,
                    switch_to_scene_id="S00",
                    grant_card_ids=["S00", "S02"],
                    completed_gate=Gate(kind=GateKind.FlagSet, target_id="never"),
                    next_node_id="B",
                ),
                FlowNode(id="B", display_name="终点"),
            ],
        ),
    )
    result = auto_play(bundle)

    assert result.solved is False
    assert result.stuck_at == "A"
    # 两张场景卡各切一次就够；回到已出现过的状态会被回滚，不会无限来回
    assert result.recipes_run == 2


def test_ending_blocks_further_actions():
    bundle = _new_flow_bundle()
    engine = Engine(bundle)
    state = engine.initial_state()
    nodes = {node.id: node for node in bundle.flow.nodes}
    engine.enter_node(nodes["ST5"], state)
    assert state.ended is True
    for recipe in bundle.recipes:
        assert engine.blocked_reason(recipe, state) is not None
    assert "结局" in (engine.blocked_reason(bundle.recipes[0], state) or "")
