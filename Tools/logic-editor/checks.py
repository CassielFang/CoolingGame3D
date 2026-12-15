"""设计规则检查（DRC）——把"这一版数据能不能通关"变成一堆可跑的规则。

`play.py` 是动态模拟：让理想玩家跑一遍，卡在哪报在哪（只能看到当前路径）。
这里是静态检查：假设所有阶段都能进入，算出「理论上能拿到的一切」，然后把
拿不到的东西、填不满的格子、永远打不开的配方全部列出来。

两者互补：一个告诉你怎么死的，一个告诉你还有哪些东西是死的。

只读，不写任何数据文件。

用法::

    python Tools/logic-editor/checks.py
"""

from __future__ import annotations

import sys
from dataclasses import dataclass
from pathlib import Path

_ROOT = Path(__file__).resolve().parent
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from schema import CaseBundle, CardCategory, CaseStage, GateKind, Recipe, load_bundle  # noqa: E402

PROJECT_ROOT = _ROOT.parents[1]
DEFAULT_CASE = PROJECT_ROOT / "Assets" / "Resources" / "Cases" / "Chapter1"


@dataclass
class Violation:
    code: str
    severity: str  # error / warning
    where: str
    message: str

    def __str__(self) -> str:
        tag = "✗" if self.severity == "error" else "!"
        return f"{tag} [{self.code}] {self.where}　{self.message}"


@dataclass
class Reachable:
    cards: set[str]
    clues: set[str]
    flags: set[str]
    pages: set[str]


def compute_reachable(bundle: CaseBundle) -> Reachable:
    """假设所有阶段都能进入，求可达闭包（单调不动点，不会状态爆炸）。"""
    meta = bundle.meta
    cards: set[str] = set(meta.starting_card_ids)
    clues: set[str] = set()
    flags: set[str] = set()
    pages: set[str] = set()

    # 阶段发牌 / 加页 / 置 flag 都算进去：这里只看「数据本身能不能产出」，
    # 流程卡点由 play.py 负责发现。
    for node in bundle.flow.nodes:
        cards.update(node.grant_card_ids)
        flags.update(node.set_flags)
        pages.update(node.add_question_page_ids)

    # 问题页「自动填入」的卡不需要在桌上（Q05 的两个死者格就是自动填 P04/P05）
    for page in bundle.question_pages:
        for slot in page.slots:
            if slot.auto_filled_card_id:
                cards.add(slot.auto_filled_card_id)

    changed = True
    while changed:
        changed = False
        for recipe in bundle.recipes:
            if recipe.primary_card_id and recipe.primary_card_id not in cards:
                continue
            if any(c not in cards for c in recipe.required_context_card_ids):
                continue
            if any(f not in flags for f in recipe.required_flags):
                continue
            for card_id in recipe.output_card_ids:
                if card_id not in cards:
                    cards.add(card_id)
                    changed = True
            for clue_id in recipe.output_clue_ids:
                if clue_id not in clues:
                    clues.add(clue_id)
                    changed = True
            for flag in recipe.set_flags:
                if flag not in flags:
                    flags.add(flag)
                    changed = True
            for page_id in recipe.output_question_page_ids:
                if page_id not in pages:
                    pages.add(page_id)
                    changed = True

    return Reachable(cards, clues, flags, pages)


def _recipe_dead_reason(recipe: Recipe, reach: Reachable) -> str | None:
    """静态判断这条配方是否永远执行不了（只依赖可达卡/flag/阶段）。

    注意：不检查场景、办案人、消耗顺序——那些由 play.py 动态回放兜底。
    """
    if recipe.primary_card_id and recipe.primary_card_id not in reach.cards:
        return f"主卡 {recipe.primary_card_id} 不可达"
    missing = [c for c in recipe.required_context_card_ids if c not in reach.cards]
    if missing:
        return f"附加卡 {'、'.join(missing)} 不可达"
    missing_flags = [f for f in recipe.required_flags if f not in reach.flags]
    if missing_flags:
        return f"前置 flag {'、'.join(missing_flags)} 永远不被设置"
    if recipe.required_case_stage is CaseStage.NONE:
        return "没有填 RequiredCaseStage（空值等于永远无法使用）"
    return None


def flow_is_placeholder(bundle: CaseBundle) -> bool:
    """flow 里没有任何阶段配发牌/换场景，说明还是占位骨架。

    这时候「不可达」的一大半是流程没配，不是数据坏了——不区分开会把人吓跑。
    """
    return not any(
        node.grant_card_ids or node.switch_to_scene_id for node in bundle.flow.nodes
    )


def design_check(bundle: CaseBundle) -> list[Violation]:
    reach = compute_reachable(bundle)
    pages = {page.id: page for page in bundle.question_pages}
    violations: list[Violation] = []
    # 占位流程下，凡是「因为东西拿不到」的规则都降级成警告：那是流程没配完，不是数据错
    dep = "warning" if flow_is_placeholder(bundle) else "error"

    # --- R01 死格：格子没有正确答案 ---------------------------------------
    for page in bundle.question_pages:
        for slot in page.slots:
            if slot.auto_filled_card_id:
                continue
            if slot.accept_any_card or slot.accept_any_clue:
                continue
            if slot.accepted_card_ids or slot.accepted_clue_ids:
                continue
            violations.append(
                Violation(
                    "R01",
                    "error",
                    f"{page.id}.{slot.id}",
                    f"「{slot.label}」没有正确答案 —— 玩家填什么都判错，这一页永远无法结案",
                )
            )

    # --- R02 答案不可达 ---------------------------------------------------
    for page in bundle.question_pages:
        for slot in page.slots:
            for clue_id in slot.accepted_clue_ids:
                if clue_id in reach.clues:
                    continue
                violations.append(
                    Violation(
                        "R02",
                        dep,
                        f"{page.id}.{slot.id}",
                        f"正确答案 {clue_id} 玩家永远拿不到（没有任何可达配方产出它）",
                    )
                )
            for card_id in slot.accepted_card_ids:
                if card_id in reach.cards:
                    continue
                violations.append(
                    Violation(
                        "R02",
                        dep,
                        f"{page.id}.{slot.id}",
                        f"正确答案 {card_id} 玩家永远拿不到",
                    )
                )

    # --- R03 不可达卡 -----------------------------------------------------
    for card in bundle.cards:
        if card.id in reach.cards:
            continue
        # 地点卡可能只是场景的表示，不当错误；但如果是某条「前往」配方的主卡就得管
        users = [
            r
            for r in bundle.recipes
            if r.primary_card_id == card.id
            or card.id in r.required_context_card_ids
        ]
        if not users and card.category is CardCategory.Location:
            continue

        # 区分「被引用过但拿不到」（硬错误）和「压根没人用」（内容冗余，警告）
        referenced = bool(users) or card.id in bundle.meta.starting_card_ids
        referenced = referenced or any(
            card.id in node.grant_card_ids for node in bundle.flow.nodes
        )
        referenced = referenced or any(
            card.id == slot.auto_filled_card_id or card.id in slot.accepted_card_ids
            for page in bundle.question_pages
            for slot in page.slots
        )
        if not referenced:
            violations.append(
                Violation(
                    "R03",
                    "warning",
                    card.id,
                    f"「{card.display_name}」没有任何配方/阶段/问题页用到它，"
                    f"玩家也永远拿不到——是漏配了，还是可以删？",
                )
            )
            continue

        reason = (
            f"但它被 {len(users)} 条配方用作主卡/附加卡，这些配方永远执行不了"
            if users
            else "永远不会出现在桌上"
        )
        violations.append(
            Violation("R03", dep, card.id, f"不可达卡「{card.display_name}」：{reason}")
        )

    # --- R04 不可达线索 ---------------------------------------------------
    for clue in bundle.clues:
        if clue.id in reach.clues:
            continue
        violations.append(
            Violation("R04", dep, clue.id, f"不可达线索「{clue.text[:24]}」")
        )

    # --- R05 死配方 -------------------------------------------------------
    for recipe in bundle.recipes:
        blocked = _recipe_dead_reason(recipe, reach)
        if blocked:
            violations.append(
                Violation("R05", "warning", recipe.id, f"这条配方永远执行不了：{blocked}")
            )

    # --- R06 页面未解锁 ---------------------------------------------------
    for page in bundle.question_pages:
        if page.id in reach.pages:
            continue
        violations.append(
            Violation(
                "R06",
                "error",
                page.id,
                f"问题页「{page.title}」从未被解锁：没有配方 OutputQuestionPageIds 指向它，"
                f"也没有阶段 AddQuestionPageIds 它",
            )
        )

    # --- R07 结案页不可达 -------------------------------------------------
    final_id = bundle.meta.final_question_page_id
    if final_id:
        final_page = pages.get(final_id)
        if final_page is None:
            violations.append(
                Violation("R07", "error", final_id, "FinalQuestionPageId 指向不存在的问题页")
            )
        elif final_page.id not in reach.pages:
            violations.append(
                Violation("R07", "error", final_id, "结案页从未被解锁，案件无法结束")
            )

    # --- R08 门控依赖不可达 / 永不满足 -------------------------------------
    recipes_by_id = {recipe.id: recipe for recipe in bundle.recipes}
    predecessors: dict[str, list[str]] = {}
    for node in bundle.flow.nodes:
        if node.next_node_id:
            predecessors.setdefault(node.next_node_id, []).append(node.id)

    for node in bundle.flow.nodes:
        gates = [*node.enter_gates, *( [node.completed_gate] if node.completed_gate else [] )]
        for gate in gates:
            target = gate.target_id
            problem = None
            severity = dep
            if gate.kind is GateKind.QuestionPageCompleted and target not in reach.pages:
                problem = f"问题页 {target} 不可达"
            elif gate.kind is GateKind.ClueRecorded and target not in reach.clues:
                problem = f"线索 {target} 不可达"
            elif gate.kind in (GateKind.CardOnDesk, GateKind.CardInspected) and target not in reach.cards:
                problem = f"卡牌 {target} 不可达"
            elif gate.kind is GateKind.FlagSet and target not in reach.flags:
                problem = f"flag「{target}」永远不被设置"
            elif gate.kind is GateKind.RecipePerformed:
                # 配方在「当前流程节点进入之后」执行过才算数（进入节点会重置记录）。
                # 所以除了配方本身可达，还必须能在门控判定所在的节点里执行（阶段要匹配）。
                recipe = recipes_by_id.get(target)
                if not target:
                    problem = "RecipePerformed 门控缺少 TargetId"
                elif recipe is None:
                    problem = f"配方 {target} 不存在"
                elif gate is node.completed_gate:
                    if recipe.required_case_stage is not node.case_stage:
                        problem = (
                            f"配方 {target} 要求阶段 {recipe.required_case_stage.value}，"
                            f"但节点 {node.id} 的阶段是 {node.case_stage.value}；"
                            f"进入节点时「本节点已执行配方」会重置，"
                            f"该配方在本节点内永远无法执行"
                        )
                        severity = "error"
                    else:
                        dead = _recipe_dead_reason(recipe, reach)
                        if dead:
                            problem = f"配方 {target} 永远执行不了（{dead}）"
                else:
                    pred_stages = [
                        pred.case_stage
                        for pred in bundle.flow.nodes
                        if pred.id in predecessors.get(node.id, [])
                    ]
                    if pred_stages and recipe.required_case_stage not in pred_stages:
                        stages = "、".join(sorted({stage.value for stage in pred_stages}))
                        problem = (
                            f"配方 {target} 要求阶段 {recipe.required_case_stage.value}，"
                            f"但该门控在进入 {node.id} 前判定（上一节点阶段 {stages}），"
                            f"永远无法满足"
                        )
                        severity = "error"
                    else:
                        dead = _recipe_dead_reason(recipe, reach)
                        if dead:
                            problem = f"配方 {target} 永远执行不了（{dead}）"
            if problem:
                violations.append(
                    Violation("R08", severity, node.id, f"门控永远满足不了：{problem}")
                )

    return violations


def summarize(bundle: CaseBundle, violations: list[Violation]) -> str:
    reach = compute_reachable(bundle)
    errors = sum(1 for v in violations if v.severity == "error")
    warnings = len(violations) - errors
    return (
        f"{len(bundle.cards)} 卡 / {len(bundle.clues)} 线索 / {len(bundle.recipes)} 配方　→　"
        f"可达 {len(reach.cards)} 卡 / {len(reach.clues)} 线索　｜　"
        f"{errors} 违例 / {warnings} 警告"
    )


def main(argv: list[str] | None = None) -> int:
    argv = sys.argv if argv is None else argv
    case_dir = Path(argv[1]) if len(argv) > 1 and not argv[1].startswith("--") else DEFAULT_CASE
    if not case_dir.is_absolute():
        case_dir = PROJECT_ROOT / case_dir

    bundle = load_bundle(case_dir)
    violations = design_check(bundle)
    print(f"# 设计规则检查：{bundle.meta.title}\n")
    if flow_is_placeholder(bundle):
        print("⚠ 流程还是占位骨架（没有任何阶段配了发牌/换场景）。")
        print("  标着 ! 的警告大半是流程没配导致的，配完 flow 再跑一次。\n")
    for violation in violations:
        print(violation)
    if not violations:
        print("没有违例。")
    print()
    print(summarize(bundle, violations))
    return 0 if not any(v.severity == "error" for v in violations) else 1


if __name__ == "__main__":
    raise SystemExit(main())
