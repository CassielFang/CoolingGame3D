"""参考规则引擎 + 自动播放。

目的不是做游戏，而是**验证数据能不能通关**：让一个知道所有答案的「理想玩家」
把流程从头跑到尾，卡在哪一步就报在哪一步。

只读，不写任何数据文件。

用法::

    python Tools/logic-editor/play.py            # 打印通关过程
    python Tools/logic-editor/play.py --md       # 同时写成 Markdown 文档
"""

from __future__ import annotations

import sys
from dataclasses import dataclass, field
from pathlib import Path

_ROOT = Path(__file__).resolve().parent
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from schema import (  # noqa: E402
    ActionKind,
    CaseBundle,
    CaseStage,
    FlowNode,
    Gate,
    GateKind,
    QuestionPage,
    Recipe,
    load_bundle,
)

PROJECT_ROOT = _ROOT.parents[1]
DEFAULT_CASE = PROJECT_ROOT / "Assets" / "Resources" / "Cases" / "Chapter1"
PLAY_OUT = PROJECT_ROOT / "Documents" / "通关模拟.md"

ACTION_LABEL = {
    ActionKind.Investigate: "调查",
    ActionKind.Talk: "交谈",
    ActionKind.Go: "前往",
}


@dataclass
class GameState:
    """玩家此刻的世界状态。"""

    desk: set[str] = field(default_factory=set)
    clues: set[str] = field(default_factory=set)
    flags: set[str] = field(default_factory=set)
    inspected: set[str] = field(default_factory=set)
    visited_scenes: set[str] = field(default_factory=set)
    scene: str | None = None
    detective: str | None = None
    #: 案件当前阶段（由 flow 节点切换；配方按阶段过滤）
    stage: CaseStage = CaseStage.NONE
    pages: set[str] = field(default_factory=set)
    #: (page_id, slot_id) → 填进去的线索/卡 ID
    answers: dict[tuple[str, str], str] = field(default_factory=dict)
    executed: set[str] = field(default_factory=set)

    def clone(self) -> "GameState":
        return GameState(
            desk=set(self.desk),
            clues=set(self.clues),
            flags=set(self.flags),
            inspected=set(self.inspected),
            visited_scenes=set(self.visited_scenes),
            scene=self.scene,
            detective=self.detective,
            stage=self.stage,
            pages=set(self.pages),
            answers=dict(self.answers),
            executed=set(self.executed),
        )


class Engine:
    def __init__(self, bundle: CaseBundle):
        self.bundle = bundle
        self.cards = {card.id: card for card in bundle.cards}
        self.clues = {clue.id: clue for clue in bundle.clues}
        self.pages = {page.id: page for page in bundle.question_pages}
        self.scenes = {scene.id: scene for scene in bundle.scenes}

    # -- 取名 ---------------------------------------------------------------

    def card_name(self, card_id: str | None) -> str:
        if not card_id:
            return "?"
        card = self.cards.get(card_id)
        return card.display_name if card else card_id

    def clue_text(self, clue_id: str) -> str:
        clue = self.clues.get(clue_id)
        return clue.text if clue else clue_id

    def scene_name(self, scene_id: str | None) -> str:
        if not scene_id:
            return "?"
        return scene_id

    # -- 初始状态 -----------------------------------------------------------

    def initial_state(self) -> GameState:
        meta = self.bundle.meta
        state = GameState(
            desk=set(meta.starting_card_ids),
            scene=meta.start_scene_id,
            detective=meta.starting_detective_id,
        )
        if state.scene:
            state.visited_scenes.add(state.scene)
        # 桌上已有的卡，视为玩家已经看过（否则 CardInspected 门控会误判卡住）
        state.inspected.update(state.desk)
        return state

    # -- 配方 ---------------------------------------------------------------

    def blocked_reason(self, recipe: Recipe, state: GameState) -> str | None:
        """能执行返回 None，否则返回人话原因。办案人不算阻塞（可以切）。"""
        if recipe.id in state.executed:
            return "已执行过"
        if recipe.primary_card_id and recipe.primary_card_id not in state.desk:
            return f"主卡 {recipe.primary_card_id}「{self.card_name(recipe.primary_card_id)}」不在桌上"
        for card_id in recipe.required_context_card_ids:
            if card_id not in state.desk:
                return f"附加卡 {card_id}「{self.card_name(card_id)}」不在桌上"
        for flag in recipe.required_flags:
            if flag not in state.flags:
                return f"缺前置 flag「{flag}」"
        if recipe.required_scene_id and recipe.required_scene_id != state.scene:
            return f"需要当前在场景 {recipe.required_scene_id}"
        if recipe.required_case_stage is CaseStage.NONE or recipe.required_case_stage != state.stage:
            return f"需要阶段 {recipe.required_case_stage.value}"
        return None

    def fire(self, recipe: Recipe, state: GameState) -> list[str]:
        lines: list[str] = []
        if recipe.required_detective_id and recipe.required_detective_id != state.detective:
            state.detective = recipe.required_detective_id
            lines.append(f"    ⇄ 切换办案人：{self.card_name(recipe.required_detective_id)}")

        label = f"{recipe.id} {ACTION_LABEL.get(recipe.action, recipe.action.value)}「{self.card_name(recipe.primary_card_id)}」"
        if recipe.required_context_card_ids:
            label += " + " + "、".join(
                f"「{self.card_name(c)}」" for c in recipe.required_context_card_ids
            )
        state.executed.add(recipe.id)

        produced: list[str] = []
        for card_id in recipe.output_card_ids:
            if card_id not in state.desk:
                state.desk.add(card_id)
                state.inspected.add(card_id)
                produced.append(f"牌 {card_id}「{self.card_name(card_id)}」")
        for clue_id in recipe.output_clue_ids:
            if clue_id not in state.clues:
                state.clues.add(clue_id)
                produced.append(f"线索 {clue_id}")
        for page_id in recipe.output_question_page_ids:
            if page_id not in state.pages:
                state.pages.add(page_id)
                produced.append(f"问题页 {page_id}")
        if recipe.output_scene_id and recipe.output_scene_id != state.scene:
            state.scene = recipe.output_scene_id
            state.visited_scenes.add(recipe.output_scene_id)
            produced.append(f"场景 → {recipe.output_scene_id}")
        for flag in recipe.set_flags:
            state.flags.add(flag)
        if recipe.consume_context_cards:
            for card_id in recipe.required_context_card_ids:
                state.desk.discard(card_id)

        if produced:
            lines.append(f"    {label} → {'、'.join(produced)}")
        return lines

    # -- 问题页 -------------------------------------------------------------

    def pick_answer(self, page: QuestionPage, slot_id: str, state: GameState) -> str | None:
        slot = next((s for s in page.slots if s.id == slot_id), None)
        if slot is None:
            return None
        if slot.auto_filled_card_id:
            return slot.auto_filled_card_id
        for clue_id in slot.accepted_clue_ids:
            if clue_id in state.clues:
                return clue_id
        for card_id in slot.accepted_card_ids:
            if card_id in state.desk:
                return card_id
        return None

    def fill_pages(self, state: GameState) -> list[str]:
        lines: list[str] = []
        for page_id in sorted(state.pages):
            page = self.pages.get(page_id)
            if page is None or not page.slots:
                continue
            for slot in page.slots:
                key = (page.id, slot.id)
                if key in state.answers:
                    continue
                choice = self.pick_answer(page, slot.id, state)
                if choice is None:
                    lines.append(f"    ✗ {page.id}.{slot.label or slot.id}：还没有可填的答案")
                    continue
                state.answers[key] = choice
                lines.append(f"    {page.id}.{slot.label or slot.id} ← {choice}")
        return lines

    def page_done(self, page: QuestionPage, state: GameState) -> bool:
        if page.required_clue_count > 0 and len(state.clues) < page.required_clue_count:
            return False
        for clue_id in page.required_clue_ids:
            if clue_id not in state.clues:
                return False
        if page.slots:
            return all((page.id, slot.id) in state.answers for slot in page.slots)
        return bool(page.required_clue_count or page.required_clue_ids)

    # -- 门控 ---------------------------------------------------------------

    def gate_ok(self, gate: Gate | None, state: GameState) -> bool:
        if gate is None:
            return True
        kind = gate.kind
        if kind is GateKind.QuestionPageCompleted:
            page = self.pages.get(gate.target_id)
            return page is not None and self.page_done(page, state)
        if kind is GateKind.ClueRecorded:
            return gate.target_id in state.clues
        if kind is GateKind.ClueCount:
            return len(state.clues) >= gate.count
        if kind is GateKind.CardOnDesk:
            return gate.target_id in state.desk
        if kind is GateKind.CardInspected:
            return gate.target_id in state.inspected
        if kind is GateKind.FlagSet:
            return gate.target_id in state.flags
        if kind is GateKind.SceneIs:
            return state.scene == gate.target_id
        if kind is GateKind.SceneEntered:
            return gate.target_id in state.visited_scenes
        return False

    def describe_gate(self, gate: Gate | None) -> str:
        if gate is None:
            return "（无门控）"
        text = f"{gate.kind.value}({gate.target_id or gate.count})"
        if gate.kind is GateKind.QuestionPageCompleted:
            page = self.pages.get(gate.target_id)
            if page:
                text += f"「{page.title}」"
        elif gate.kind is GateKind.CardInspected or gate.kind is GateKind.CardOnDesk:
            text += f"「{self.card_name(gate.target_id)}」"
        return text

    # -- 阶段 ---------------------------------------------------------------

    def enter_node(self, node: FlowNode, state: GameState) -> list[str]:
        lines: list[str] = []
        if node.case_stage is not state.stage:
            state.stage = node.case_stage
            lines.append(f"    阶段 → {state.stage.value}")
        if node.switch_to_scene_id:
            state.scene = node.switch_to_scene_id
            state.visited_scenes.add(node.switch_to_scene_id)
            lines.append(f"    场景 → {state.scene}")
        if node.clear_cards:
            state.desk.clear()
            lines.append("    清空桌面")
        for card_id in node.grant_card_ids:
            if card_id not in state.desk:
                state.desk.add(card_id)
                state.inspected.add(card_id)
                lines.append(f"    发牌 {card_id}「{self.card_name(card_id)}」")
        for page_id in node.add_question_page_ids:
            if page_id not in state.pages:
                state.pages.add(page_id)
                lines.append(f"    打开问题页 {page_id}")
        for page_id in node.remove_question_page_ids:
            if page_id in state.pages:
                state.pages.discard(page_id)
                lines.append(f"    收起问题页 {page_id}")
        state.flags.update(node.set_flags)
        return lines


# ---------------------------------------------------------------------------
# 自动播放
# ---------------------------------------------------------------------------


@dataclass
class PlayResult:
    lines: list[str] = field(default_factory=list)
    solved: bool = False
    stuck_at: str = ""
    recipes_run: int = 0
    clues: int = 0
    pages_done: int = 0
    #: 曾经填满过的页面（被阶段移除的也算，否则统计会漏）
    completed_pages: set[str] = field(default_factory=set)

    def text(self) -> str:
        return "\n".join(self.lines)


def auto_play(bundle: CaseBundle, max_rounds: int = 40) -> PlayResult:
    engine = Engine(bundle)
    state = engine.initial_state()
    result = PlayResult()

    node: FlowNode | None = bundle.flow.nodes[0] if bundle.flow.nodes else None
    by_id = {n.id: n for n in bundle.flow.nodes}
    if bundle.flow.start_node_id in by_id:
        node = by_id[bundle.flow.start_node_id]

    result.lines.append(f"# 自动播放：{bundle.meta.title}")
    result.lines.append("")
    result.lines.append(
        f"开局：场景 {state.scene}　办案人 {engine.card_name(state.detective)}　"
        f"手牌 {sorted(state.desk)}"
    )

    visited: set[str] = set()
    for _ in range(max_rounds):
        if node is None:
            break
        if node.id in visited:
            result.lines.append(f"\n❌ 流程出现环：又回到 {node.id}")
            result.stuck_at = node.id
            break
        visited.add(node.id)

        result.lines.append("")
        result.lines.append(f"## [{node.id}] {node.display_name}")
        result.lines.extend(engine.enter_node(node, state))

        # 反复「跑配方 + 填页」直到没有新进展
        seen_lines: set[str] = set()
        for _round in range(max_rounds):
            progress = False
            for recipe in bundle.recipes:
                if engine.blocked_reason(recipe, state) is not None:
                    continue
                for line in engine.fire(recipe, state):
                    if line not in seen_lines:
                        seen_lines.add(line)
                        result.lines.append(line)
                result.recipes_run += 1
                progress = True
            for line in engine.fill_pages(state):
                if line not in seen_lines:
                    seen_lines.add(line)
                    result.lines.append(line)
                progress = True
            if not progress:
                break

        done_pages = [
            p for p in engine.pages.values()
            if p.id in state.pages and engine.page_done(p, state)
        ]
        result.completed_pages.update(p.id for p in done_pages)
        result.pages_done = len(result.completed_pages)

        # 推进
        if node.completed_gate is None and node.next_node_id is None:
            result.lines.append("\n（到达终局节点）")
            break
        if engine.gate_ok(node.completed_gate, state):
            result.lines.append(f"\n✅ 推进条件满足：{engine.describe_gate(node.completed_gate)}")
            node = by_id.get(node.next_node_id or "")
            continue

        # 卡住了：把没填上的格子说清楚
        result.lines.append(f"\n❌ **卡住**：{engine.describe_gate(node.completed_gate)} 未满足")
        gate = node.completed_gate
        if gate is not None and gate.kind is GateKind.QuestionPageCompleted:
            gate_page = engine.pages.get(gate.target_id)
            if gate_page is None:
                result.lines.append(f"   - 门控指向的问题页 {gate.target_id} 根本不存在")
            elif gate_page.id not in state.pages:
                result.lines.append(
                    f"   - 页面 {gate_page.id}「{gate_page.title}」**从未被解锁**："
                    f"没有任何配方的 OutputQuestionPageIds 指向它，也没有阶段 AddQuestionPageIds 它"
                )
        for page in engine.pages.values():
            if page.id not in state.pages or engine.page_done(page, state):
                continue
            missing = [
                f"{slot.label or slot.id}（正确答案 "
                + ("、".join(slot.accepted_clue_ids + slot.accepted_card_ids) or "**空**")
                + "）"
                for slot in page.slots
                if (page.id, slot.id) not in state.answers
            ]
            if missing:
                result.lines.append(f"   - {page.id}「{page.title}」还缺：{'；'.join(missing)}")
            if page.required_clue_count and len(state.clues) < page.required_clue_count:
                result.lines.append(
                    f"   - {page.id} 要求线索 {page.required_clue_count} 条，"
                    f"当前 {len(state.clues)} 条"
                )
        result.stuck_at = node.id
        break

    # 结局判定
    final_id = bundle.meta.final_question_page_id
    final_page = engine.pages.get(final_id or "")
    if final_page is not None and engine.page_done(final_page, state):
        result.solved = True

    result.clues = len(state.clues)
    result.lines.append("")
    result.lines.append("## 结果")
    result.lines.append("")
    result.lines.append(f"- 执行配方：{result.recipes_run} 条")
    result.lines.append(f"- 获得线索：{result.clues} / {len(bundle.clues)}")
    result.lines.append(f"- 完成问题页：{result.pages_done} / {len(bundle.question_pages)}")
    result.lines.append(f"- {'✅ 可以通关' if result.solved else '❌ 无法通关'}")
    if not result.solved and result.stuck_at:
        result.lines.append(f"- 卡在：{result.stuck_at}")
    return result


def main(argv: list[str] | None = None) -> int:
    argv = sys.argv if argv is None else argv
    case_dir = Path(argv[1]) if len(argv) > 1 and not argv[1].startswith("--") else DEFAULT_CASE
    if not case_dir.is_absolute():
        case_dir = PROJECT_ROOT / case_dir

    bundle = load_bundle(case_dir)
    result = auto_play(bundle)
    print(result.text())

    if "--md" in argv:
        PLAY_OUT.write_text(result.text() + "\n", encoding="utf-8", newline="\n")
        print(f"\n（已写入 {PLAY_OUT}）")
    return 0 if result.solved else 1


if __name__ == "__main__":
    raise SystemExit(main())
