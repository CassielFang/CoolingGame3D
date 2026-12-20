"""导入合并逻辑的测试。

重点守两件事：
  1. 合并模式**绝不**用 xlsx 的空值覆盖手改的值；
  2. 导入只碰设定的那几张表，不碰 flow / 台词 / 报纸。
"""

from __future__ import annotations

import shutil
import sys
from pathlib import Path
from types import SimpleNamespace

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from importer import settei, wenan  # noqa: E402
from importer.merge import Mode, apply_parts, diff_parts, is_blank  # noqa: E402
from schema import (  # noqa: E402
    Card,
    CardCategory,
    CaseMeta,
    CaseBundle,
    Flow,
    load_bundle,
    validate_bundle,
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


def _copy_case(tmp_path: Path) -> Path:
    """把真实第一章数据拷到临时目录，供重导入测试用（不碰仓库里的数据）。"""
    target = tmp_path / "Chapter1"
    shutil.copytree(settei.CASE_OUT, target)
    return target


def _fresh_bundle() -> CaseBundle:
    """按真实设定集 + 文案表现算一遍「从头导入」的完整结果。"""
    log = settei.ReviewLog()
    bundle = settei.build_bundle(log)
    workbook = wenan.read_workbook(wenan.SOURCE_XLSX)
    sections = []
    sections += wenan.parse_sections(workbook["关卡流程对话"], "关卡流程对话")
    sections += wenan.parse_sections(workbook["配方合成完成对话"], "配方合成完成对话")
    bundle.dialogues = wenan.build_dialogues(sections)
    wenan.bind_to_recipes(bundle, log)
    return bundle


def test_import_parts_from_real_xlsx() -> None:
    """真实设定集：解析结果要对得上已知数量和导入器补丁。"""
    from importer.settei import SOURCE_XLSX, ReviewLog, import_parts

    assert SOURCE_XLSX.exists(), f"找不到设定集：{SOURCE_XLSX}"
    parts = import_parts(SOURCE_XLSX, ReviewLog())
    assert len(parts.cards) == 28, "原 27 张 + 新流程补入的 I12「画师的短刀」；P03 老警长仍不做桌面卡"
    assert len(parts.clues) == 34
    assert len(parts.recipes) == 30
    assert len(parts.question_pages) == 5
    assert len(parts.scenes) == 5
    assert len(parts.detectives) == 2

    cards = {card.id: card for card in parts.cards}
    assert "I12" in cards, "I12 不再被排除，随 ST5 揭示节点发放"
    assert cards["I12"].display_name == "画师的短刀"
    assert cards["I12"].category is CardCategory.Item
    assert "P03" not in cards, "老警长亨利只在 VN01 信件里出现，不做桌面卡"
    assert "I00ST3" not in cards, "没有导入占位卡 I00ST3"
    assert cards["I11"].cross_scene is False, "工作区设定集里 I11 未勾跨场景"
    assert cards["I10"].display_name == "染血的衣服？", "卡名在导入时保持设定集写法"

    recipes = {recipe.id: recipe for recipe in parts.recipes}
    assert recipes["R001"].required_detective_id is None, "R001 开场调查不指定办案人"
    assert recipes["R001"].consumed_card_ids == ["I00"]
    for rid, consumed in (("R002", ["I01"]), ("R003", ["I02"])):
        assert recipes[rid].required_detective_id == "MP01", f"{rid} 第一阶段只能由莫里森执行"
        assert recipes[rid].consumed_card_ids == consumed, f"{rid} 调查/打开后应消耗主卡"
    assert recipes["R025"].consumed_card_ids == []
    assert recipes["R026"].consumed_card_ids == []
    assert recipes["R027"].primary_card_id == "I00"
    assert recipes["R027"].consumed_card_ids == []
    assert recipes["R027"].required_detective_id == "MP02"
    assert recipes["R027"].required_context_card_ids == ["I11"]
    assert recipes["R020"].output_card_ids == ["I12"], "R020 漏写的 I12 由导入器补进产出"
    assert recipes["R023"].output_card_ids == ["I00"], "R023 审问后要重新发 I00 给 R025/R026 翻档案"
    assert recipes["R024"].output_card_ids == ["I00"]


def test_build_bundle_matches_target_flow_and_bindings() -> None:
    """新流程契约：ST1/ST2/ST3/ST4(Stage3)/ST5(揭示)/ST6(Ending) + 剧情/报纸挂载。"""
    bundle = _fresh_bundle()
    assert [node.id for node in bundle.flow.nodes] == ["ST1", "ST2", "ST3", "ST4", "ST5", "ST6"]
    nodes = {node.id: node for node in bundle.flow.nodes}
    st1, st2, st3, st4, st5, st6 = (
        nodes[name] for name in ("ST1", "ST2", "ST3", "ST4", "ST5", "ST6")
    )

    # ST1：第一阶段，Q03 完成进入 ST2
    assert st1.case_stage.value == "Stage1"
    assert st1.grant_card_ids == ["I00"]
    assert st1.completed_gate is not None and st1.completed_gate.kind.value == "QuestionPageCompleted"
    assert st1.completed_gate.target_id == "Q03"
    assert st1.completed_dialogue_id == "VN01", "第一阶段收尾播 VN01（雪莉登场）"
    assert st1.next_node_id == "ST2"

    # ST2：进入清桌，移除 Q03、把 Q04 插到最前；进入播「三天后」，完成播 VN02；N03 不在此触发
    assert st2.case_stage.value == "Stage2"
    assert st2.clear_cards is True
    assert st2.add_question_page_ids == ["Q04"] and st2.add_question_pages_to_front is True
    assert st2.remove_question_page_ids == ["Q03"]
    assert st2.grant_card_ids == ["MP01", "MP02", "I10", "S04"]
    assert st2.enter_dialogue_id == "VN27"
    assert st2.completed_dialogue_id == "VN02"
    assert st2.completed_newspaper_id is None
    assert st2.completed_gate is not None and st2.completed_gate.target_id == "Q04"
    assert st2.next_node_id == "ST3"

    # ST3：换到警察局并清桌；清掉 Q01/Q02/Q04，加 Q05；重发 MP01/MP02/I00；
    # 进入时弹出报纸 N03
    assert st3.case_stage.value == "Stage2"
    assert st3.clear_cards is True
    assert st3.grant_card_ids == ["MP01", "MP02", "I00"]
    assert "P08" not in st3.grant_card_ids
    assert st3.remove_question_page_ids == ["Q01", "Q02", "Q04"]
    assert st3.add_question_page_ids == ["Q05"]
    assert st3.enter_newspaper_id == "N03"
    assert st3.completed_newspaper_id is None
    assert st3.completed_gate is not None and st3.completed_gate.target_id == "Q05"
    assert st3.next_node_id == "ST4"

    # ST4（第四阶段/收束）：移除旧非人物卡、不清整桌，只补 I13/P02；
    # 门控 = 本节点内执行过 R033
    assert st4.case_stage.value == "Stage3"
    assert st4.display_name == "第四阶段：血染的证词"
    assert st4.remove_non_person_cards is True
    assert st4.clear_cards is False
    assert st4.grant_card_ids == ["I13", "P02"]
    assert st4.completed_gate is not None
    assert st4.completed_gate.kind.value == "RecipePerformed"
    assert st4.completed_gate.target_id == "R033"
    assert st4.enter_dialogue_id is None and st4.completed_dialogue_id is None
    assert st4.next_node_id == "ST5"

    # ST5（原 ST4 揭示）：先清旧非人物卡再发牌；门控 = 本节点内执行过 R030
    assert st5.case_stage.value == "Stage2"
    assert st5.display_name == "Q05 后揭示"
    assert st5.remove_non_person_cards is True
    assert st5.grant_card_ids == ["P08", "I12", "I13", "P02"]
    assert st5.completed_gate is not None
    assert st5.completed_gate.kind.value == "RecipePerformed"
    assert st5.completed_gate.target_id == "R030"
    assert st5.enter_dialogue_id is None and st5.completed_dialogue_id is None
    assert st5.next_node_id == "ST6"

    # ST6：结局节点，清桌后播 VN26，不再有 gate / next
    assert st6.kind.value == "Ending"
    assert st6.case_stage.value == "None"
    assert st6.clear_cards is True
    assert st6.enter_dialogue_id == "VN26"
    assert st6.completed_gate is None and st6.next_node_id is None

    # 开场/结局对话与手工黑屏（1894 不能被 DATE_FIX 改成 1895）
    assert bundle.meta.opening_dialogue_id == "VN00"
    assert bundle.meta.closing_dialogue_id is None
    assert [script.id for script in bundle.dialogues][:5] == [
        "VN00",
        "VN01",
        "VN27",
        "VN02",
        "VN26",
    ]
    dialogues = {script.id: script for script in bundle.dialogues}
    assert dialogues["VN00"].lines[0].text == "时间 1894年9月 英国 斯威克东区警长办公室"
    assert dialogues["VN27"].lines[0].text == "三天后"
    assert "VN04" in dialogues and "VN05" in dialogues, "VN04/VN05 只是换了绑定，台词本身不能丢"

    # VN04/VN05 从 R001 挪到 R002/R003；R020 完成后播 VN20；报纸挂到 N01/N02 与 ST3 进入
    recipes = {recipe.id: recipe for recipe in bundle.recipes}
    assert recipes["R001"].show_dialogue_ids == []
    assert recipes["R002"].show_dialogue_ids == ["VN04"]
    assert recipes["R003"].show_dialogue_ids == ["VN05"]
    assert recipes["R020"].show_dialogue_ids == ["VN20"]
    assert recipes["R001"].output_newspaper_id == "N01"
    assert recipes["R013"].output_newspaper_id == "N02"


def test_reimport_keeps_manual_cards_and_target_data(tmp_path: Path, monkeypatch) -> None:
    """合并重导入（settei --write，不带 --flow）不回退手工卡、补丁与新流程。"""
    target = _copy_case(tmp_path)
    before = load_bundle(target)
    monkeypatch.setattr(settei, "CASE_OUT", target)
    monkeypatch.setattr(settei, "REVIEW_OUT", tmp_path / "校对清单.md")

    assert settei.main(["--write"]) == 0, "合并后的数据应通过契约校验"
    after = load_bundle(target)
    # 无 --flow 时流程保留现有数据；「关卡流程」表里新增的剧情/报纸绑定不归设定集导入管。
    assert after.flow.model_dump(mode="json", by_alias=True) == before.flow.model_dump(
        mode="json", by_alias=True
    ), "无 --flow 的合并重导入应保留现有流程"

    ids = [card.id for card in after.cards]
    assert "I12" in ids and ids.index("I12") == ids.index("I11") + 1, "I12 补在 I11 后面"
    assert next(card for card in after.cards if card.id == "I11").cross_scene is False
    assert next(card for card in after.cards if card.id == "I10").display_name == "染血的衣服？"

    nodes = {node.id: node for node in after.flow.nodes}
    assert list(nodes) == ["ST1", "ST2", "ST3", "ST4", "ST5", "ST6"]
    assert nodes["ST3"].clear_cards is True
    assert nodes["ST3"].grant_card_ids == ["MP01", "MP02", "I00"]
    assert nodes["ST4"].remove_non_person_cards is True
    assert nodes["ST4"].grant_card_ids == ["I13", "P02"]
    assert nodes["ST4"].completed_gate is not None and nodes["ST4"].completed_gate.target_id == "R033"
    assert nodes["ST5"].remove_non_person_cards is True
    assert nodes["ST5"].grant_card_ids == ["P08", "I12", "I13", "P02"]
    assert nodes["ST5"].completed_gate is not None and nodes["ST5"].completed_gate.target_id == "R030"

    recipes = {recipe.id: recipe for recipe in after.recipes}
    assert recipes["R001"].show_dialogue_ids == []
    assert recipes["R002"].show_dialogue_ids == ["VN04"]
    assert recipes["R003"].show_dialogue_ids == ["VN05"]
    assert recipes["R020"].output_card_ids == ["I12"]
    assert recipes["R027"].primary_card_id == "I00"
    assert recipes["R001"].required_detective_id is None
    assert recipes["R031"].primary_card_id == "I11" and recipes["R031"].required_case_stage.value == "Stage2"
    assert recipes["R032"].primary_card_id == "I11" and recipes["R032"].required_detective_id == "MP02"
    assert recipes["R033"].primary_card_id == "I13" and recipes["R033"].required_case_stage.value == "Stage3"
    assert validate_bundle(after).errors == [], "手工配方 R031–R033 应在重导入后保留，ST4 门控仍有效"


def test_reimport_with_flow_rebuilds_same_target_flow(tmp_path: Path, monkeypatch) -> None:
    """带 --flow 重导入：流程按目标契约重建，文案/报纸绑定与手工对话不丢。"""
    target = _copy_case(tmp_path)
    before = load_bundle(target)
    monkeypatch.setattr(settei, "CASE_OUT", target)
    monkeypatch.setattr(settei, "REVIEW_OUT", tmp_path / "校对清单.md")

    assert settei.main(["--write", "--flow"]) == 0
    after = load_bundle(target)
    assert after.flow.model_dump(mode="json", by_alias=True) == before.flow.model_dump(
        mode="json", by_alias=True
    ), "--flow 重建出的流程应与目标数据一致"
    nodes = {node.id: node for node in after.flow.nodes}
    assert nodes["ST1"].completed_dialogue_id == "VN01"
    assert nodes["ST2"].enter_dialogue_id == "VN27" and nodes["ST2"].completed_dialogue_id == "VN02"
    assert nodes["ST2"].completed_newspaper_id is None
    assert nodes["ST3"].enter_newspaper_id == "N03"
    assert nodes["ST6"].enter_dialogue_id == "VN26"
    recipes = {recipe.id: recipe for recipe in after.recipes}
    assert "R031" in recipes and "R032" in recipes and "R033" in recipes
    assert validate_bundle(after).errors == [], "重建流程后 ST4 的 R033 门控仍应有效"
    assert after.meta.opening_dialogue_id == "VN00"
    assert [script.id for script in after.dialogues][:4] == ["VN00", "VN01", "VN27", "VN02"]


def test_wenan_reimport_is_idempotent(tmp_path: Path, monkeypatch) -> None:
    """文案重导入（wenan --write）不回退：手工 VN00/VN27、新流程与报纸 Sections 都保留。"""
    target = _copy_case(tmp_path)
    before = load_bundle(target)
    monkeypatch.setattr(wenan, "CASE_DIR", target)
    monkeypatch.setattr(wenan, "SAMPLE_OUT", tmp_path / "台词拆解样例.md")

    assert wenan.main(["--write"]) == 0
    after = load_bundle(target)
    assert after.model_dump(mode="json", by_alias=True) == before.model_dump(
        mode="json", by_alias=True
    ), "文案重导入不应改变目标数据"
    assert after.meta.opening_dialogue_id == "VN00"
    dialogues = {script.id: script for script in after.dialogues}
    assert dialogues["VN00"].lines[0].text == "时间 1894年9月 英国 斯威克东区警长办公室"
    assert dialogues["VN27"].lines[0].text == "三天后"
    assert all(paper.sections for paper in after.newspapers), "报纸的线索解锁段落不能被重导入清空"
    nodes = {node.id: node for node in after.flow.nodes}
    assert list(nodes) == ["ST1", "ST2", "ST3", "ST4", "ST5", "ST6"]
    assert nodes["ST3"].grant_card_ids == ["MP01", "MP02", "I00"]
