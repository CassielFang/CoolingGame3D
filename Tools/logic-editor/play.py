"""参考规则引擎 + 自动播放。

目的不是做游戏，而是**验证数据能不能通关**：让一个知道所有答案的「理想玩家」
把流程从头跑到尾，卡在哪一步就报在哪一步。

行为尽量对齐 C# ``CaseSession``：

  - 进入节点时重置「本节点进入之后成功执行过的配方」记录（`RecipePerformed` 门控只看它）；
  - 配方**可以重复执行**（C# ``Select`` 只是优先选没用过的，不会排除用过的），
    所以阶段 2 提前做过的 R030 不会让 ST4 的「再执行一次 R030」失效；
  - 只有进入 Ending 节点后（``IsEnded``）才拒绝行动；Q05 已填但还在 ST4 时仍可执行 R030；
  - ``RemoveNonPersonCards`` 在 ``GrantCardIds`` 之前执行，移除桌面上的地点/物品卡，保留人物卡；
  - ``AddQuestionPagesToFront`` 把新增页按给定顺序插到问题本最前（第一页即 Primary）；
  - 配方消耗的卡（``ConsumedCardIds`` / ``ConsumeContextCards``）在执行成功后从桌面移除。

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
    CardCategory,
    CaseBundle,
    CaseStage,
    FlowNode,
    FlowNodeKind,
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
    #: 问题本当前顺序；第一页即 Primary（AddQuestionPagesToFront 插前时要用）
    page_order: list[str] = field(default_factory=list)
    #: (page_id, slot_id) → 填进去的线索/卡 ID
    answers: dict[tuple[str, str], str] = field(default_factory=dict)
    #: 本场会话里成功执行过的配方（历史记录，不阻止再次执行）
    executed: set[str] = field(default_factory=set)
    #: **当前流程节点进入之后**成功执行过的配方；进入新节点时清空。
    #: ``RecipePerformed`` 门控只看这个集合（空产出配方也算执行成功）。
    performed: set[str] = field(default_factory=set)
    #: 已经进入 Ending 节点（之后拒绝任何行动，对应 C# 的 IsEnded）
    ended: bool = False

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
            page_order=list(self.page_order),
            answers=dict(self.answers),
            executed=set(self.executed),
            performed=set(self.performed),
            ended=self.ended,
        )


class Engine:
    def __init__(self, bundle: CaseBundle):
        self.bundle = bundle
        self.cards = {card.id: card for card in bundle.cards}
        self.clues = {clue.id: clue for clue in bundle.clues}
        self.pages = {page.id: page for page in bundle.question_pages}
        self.scenes = {scene.id: scene for scene in bundle.scenes}
        self.recipes = {recipe.id: recipe for recipe in bundle.recipes}
        self.dialogues = {dialogue.id: dialogue for dialogue in bundle.dialogues}
        self.newspapers = {newspaper.id: newspaper for newspaper in bundle.newspapers}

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

    def dialogue_label(self, dialogue_id: str) -> str:
        """对白 Id + 标题，例如 VN27「第二阶段开场」；用于在回放里核对转场/对白绑定。"""
        dialogue = self.dialogues.get(dialogue_id)
        return f"{dialogue_id}「{dialogue.title}」" if dialogue and dialogue.title else dialogue_id

    def newspaper_label(self, newspaper_id: str) -> str:
        newspaper = self.newspapers.get(newspaper_id)
        return f"{newspaper_id}「{newspaper.title}」" if newspaper and newspaper.title else newspaper_id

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
        """能执行返回 None，否则返回人话原因。办案人不算阻塞（可以切）。

        与 C# 一致：**不按「是否执行过」阻塞**。配方可以重复执行（C# ``Select`` 只是
        优先选没用过的，不会排除用过的）；R030 在阶段 2 提前做过，进入 ST4 后还要再做
        一次才满足门控。自动回放靠「只在有新增产出 / 门控点名需要时才执行」避免打转。
        """
        if state.ended:
            return "已进入结局节点，不能再行动"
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

    def would_progress(self, recipe: Recipe, state: GameState) -> bool:
        """执行后是否会产生新状态（新卡 / 新线索 / 新页 / 新 flag / 换场景）。

        空产出配方（如 R030）永远返回 False —— 它们只在门控点名需要时执行。
        """
        if any(card_id not in state.desk for card_id in recipe.output_card_ids):
            return True
        if any(clue_id not in state.clues for clue_id in recipe.output_clue_ids):
            return True
        if any(page_id not in state.pages for page_id in recipe.output_question_page_ids):
            return True
        if any(flag not in state.flags for flag in recipe.set_flags):
            return True
        if recipe.output_scene_id and recipe.output_scene_id != state.scene:
            return True
        return False

    def fire(self, recipe: Recipe, state: GameState, *, log_empty: bool = False) -> list[str]:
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
        state.performed.add(recipe.id)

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
                self._open_page(state, page_id)
                produced.append(f"问题页 {page_id}")
        if recipe.output_scene_id and recipe.output_scene_id != state.scene:
            state.scene = recipe.output_scene_id
            state.visited_scenes.add(recipe.output_scene_id)
            produced.append(f"场景 → {recipe.output_scene_id}")
        for flag in recipe.set_flags:
            state.flags.add(flag)

        consumed: list[str] = []
        for card_id in recipe.consumed_card_ids:
            if card_id in state.desk:
                state.desk.discard(card_id)
                consumed.append(card_id)
        if recipe.consume_context_cards:
            for card_id in recipe.required_context_card_ids:
                if card_id in state.desk:
                    state.desk.discard(card_id)
                    consumed.append(card_id)
        if consumed:
            produced.append("消耗 " + "、".join(consumed))
        # 对白绑定（VN04/VN05 等）：Play 成功即播放；写进同一行，回放里能核对绑定没丢
        for dialogue_id in recipe.show_dialogue_ids:
            produced.append(f"对白 {self.dialogue_label(dialogue_id)}")

        if produced:
            lines.append(f"    {label} → {'、'.join(produced)}")
        elif log_empty:
            # 空产出配方（如 R030）：仍要留下一行，否则报告里只看得到门控「已执行」却看不到执行过什么
            lines.append(f"    {label} → 空产出（已成功执行，计入 RecipePerformed 门控）")
        return lines

    # -- 问题页 -------------------------------------------------------------

    def _open_page(self, state: GameState, page_id: str, front_index: int | None = None) -> bool:
        """打开问题页。已打开则保持原位（幂等，与 C# ``QuestionBookModel.AddAt`` 一致）。"""
        if page_id in state.pages:
            return False
        state.pages.add(page_id)
        if front_index is None:
            state.page_order.append(page_id)
        else:
            index = max(0, min(front_index, len(state.page_order)))
            state.page_order.insert(index, page_id)
        return True

    def _close_page(self, state: GameState, page_id: str) -> bool:
        """收起问题页：从问题本移除，并丢掉这页的作答（之后重新打开等于新页）。"""
        if page_id not in state.pages:
            return False
        state.pages.discard(page_id)
        if page_id in state.page_order:
            state.page_order.remove(page_id)
        for key in [key for key in state.answers if key[0] == page_id]:
            del state.answers[key]
        return True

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
        # 按问题本顺序（第一页即 Primary）填；不在 page_order 里的页兜底排在后面
        ordered = [page_id for page_id in state.page_order if page_id in state.pages]
        ordered += [page_id for page_id in sorted(state.pages) if page_id not in state.page_order]
        for page_id in ordered:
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

    def wanted_recipes(self, node: FlowNode, next_node: FlowNode | None = None) -> set[str]:
        """当前节点要推进，必须在本节点内成功执行哪些 ``RecipePerformed`` 配方。

        包含当前节点的 CompletedGate，以及下一节点的 EnterGates（进入下一节点前判定，
        此时仍在本节点内，看的仍是本节点的执行记录）。
        """
        gates: list[Gate] = []
        if node.completed_gate is not None:
            gates.append(node.completed_gate)
        if next_node is not None:
            gates.extend(next_node.enter_gates)
        return {
            gate.target_id
            for gate in gates
            if gate.kind is GateKind.RecipePerformed and gate.target_id
        }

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
        if kind is GateKind.RecipePerformed:
            # 只看「当前节点进入之后」是否成功执行过该配方（进入新节点时清空）。
            return gate.target_id in state.performed
        return False

    def describe_gate(self, gate: Gate | None) -> str:
        if gate is None:
            return "（无门控）"
        text = f"{gate.kind.value}({gate.target_id or gate.count})"
        if gate.kind is GateKind.QuestionPageCompleted:
            page = self.pages.get(gate.target_id)
            if page:
                text += f"「{page.title}」"
        elif gate.kind in (GateKind.CardInspected, GateKind.CardOnDesk):
            text += f"「{self.card_name(gate.target_id)}」"
        elif gate.kind is GateKind.RecipePerformed:
            recipe = self.recipes.get(gate.target_id)
            if recipe is not None:
                text += f"「本节点内已执行 {recipe.id}」"
        return text

    # -- 阶段 ---------------------------------------------------------------

    def _grant_node_cards(self, node: FlowNode, state: GameState, lines: list[str]) -> None:
        for card_id in node.grant_card_ids:
            if card_id not in state.desk:
                state.desk.add(card_id)
                state.inspected.add(card_id)
                lines.append(f"    发牌 {card_id}「{self.card_name(card_id)}」")

    def enter_node(self, node: FlowNode, state: GameState) -> list[str]:
        lines: list[str] = []

        # 0. 进入新节点：重置「本节点进入之后成功执行过的配方」记录。
        #    阶段 2 提前执行过的 R030 不能直接满足 ST4 的门控，必须在 ST4 里再执行一次。
        state.performed.clear()

        if node.case_stage is not state.stage:
            state.stage = node.case_stage
            lines.append(f"    阶段 → {state.stage.value}")
        if node.clear_cards:
            state.desk.clear()
            lines.append("    清空桌面")
        if node.switch_to_scene_id:
            state.scene = node.switch_to_scene_id
            state.visited_scenes.add(node.switch_to_scene_id)
            lines.append(f"    场景 → {state.scene}")

        # 先移除页、再加页：插前时按 AddQuestionPageIds 给定顺序插到最前，第一页即 Primary。
        for page_id in node.remove_question_page_ids:
            if self._close_page(state, page_id):
                lines.append(f"    收起问题页 {page_id}")
        front_index = 0
        for page_id in node.add_question_page_ids:
            if node.add_question_pages_to_front:
                added = self._open_page(state, page_id, front_index)
                front_index += 1
            else:
                added = self._open_page(state, page_id)
            if added:
                lines.append(f"    打开问题页 {page_id}")

        # 4.5 在发牌之前移除桌面上的非人物卡（地点 / 物品），保留人物卡。
        #     本节点新发的 I12/I13 也是物品卡，必须在移除之后才发，否则会被误删。
        if node.remove_non_person_cards:
            removed: list[str] = []
            for card_id in sorted(state.desk):
                card = self.cards.get(card_id)
                if card is not None and card.category is not CardCategory.Person:
                    removed.append(card_id)
            for card_id in removed:
                state.desk.discard(card_id)
            if removed:
                lines.append(
                    "    移除非人物卡："
                    + "、".join(f"{card_id}「{self.card_name(card_id)}」" for card_id in removed)
                )

        # 4.6 剧情强制换场景后，彻底移除已收起的现场人物卡（C# 里是 IsParked 的非跨场景卡）。
        #     play.py 没有记录卡牌的原场景，这里用“非跨场景”近似（ST3 回警局时即 P01/P02）。
        #     与 C# 顺序一致：先 RemoveNonPersonCards，再 RemoveParkedCards，最后发牌。
        if node.remove_parked_cards:
            removed_parked = [
                card_id
                for card_id in sorted(state.desk)
                if (card := self.cards.get(card_id)) is not None and not card.cross_scene
            ]
            for card_id in removed_parked:
                state.desk.discard(card_id)
            if removed_parked:
                lines.append(
                    "    移除现场卡："
                    + "、".join(f"{card_id}「{self.card_name(card_id)}」" for card_id in removed_parked)
                )

        # ST2 等节点的牌要等开场对白播完才发。play.py 没有表现层，进入节点即视为
        # 对白已经播完，所以状态上仍在这次 enter_node 结束前发牌，只是记录顺序放到对白之后。
        deferred_grants = bool(node.grant_cards_after_enter_dialogue and node.enter_dialogue_id)
        if not deferred_grants:
            self._grant_node_cards(node, state, lines)

        state.flags.update(node.set_flags)

        # 进入节点时的对白 / 报纸（ST2 的「三天后」黑屏 VN27、ST5 的结局 VN26 等）
        if node.enter_dialogue_id:
            lines.append(f"    ▶ 对白 {self.dialogue_label(node.enter_dialogue_id)}")
        if deferred_grants:
            self._grant_node_cards(node, state, lines)
        if node.enter_newspaper_id:
            lines.append(f"    ▶ 报纸 {self.newspaper_label(node.enter_newspaper_id)}")

        if node.kind is FlowNodeKind.Ending:
            state.ended = True
            lines.append("    （进入结局节点，之后拒绝行动）")
        return lines


# ---------------------------------------------------------------------------
# 自动播放
# ---------------------------------------------------------------------------


def _state_signature(state: GameState) -> tuple:
    """世界状态指纹：用于识别「纯打转」的配方循环（如来回切场景）。

    刻意不含 ``executed`` / ``performed``（它们不影响可执行性与产出）；
    门控点名的 ``RecipePerformed`` 配方在自动回放里单独放行。
    """
    return (
        frozenset(state.desk),
        frozenset(state.clues),
        frozenset(state.flags),
        frozenset(state.inspected),
        frozenset(state.visited_scenes),
        state.scene,
        state.detective,
        state.stage,
        frozenset(state.pages),
        tuple(state.page_order),
        tuple(sorted(state.answers.items())),
        state.ended,
    )


@dataclass
class PlayResult:
    lines: list[str] = field(default_factory=list)
    solved: bool = False
    ended: bool = False
    stuck_at: str = ""
    recipes_run: int = 0
    clues: int = 0
    pages_done: int = 0
    #: 曾经填满过的页面（被阶段移除的也算，否则统计会漏）
    completed_pages: set[str] = field(default_factory=set)
    #: 按顺序进入过的流程节点
    nodes_entered: list[str] = field(default_factory=list)
    #: 实际执行过的配方：(节点 Id, 配方 Id)。同一配方可在多个节点各执行一次（如 R030）
    fired_recipes: list[tuple[str, str]] = field(default_factory=list)
    #: 每个节点处理完（配方 + 填页）后的问题本顺序，用来验证插前 / 移除
    pages_by_node: dict[str, list[str]] = field(default_factory=dict)
    #: 每个节点处理完（配方 + 填页）后的桌面卡牌，用来验证移除非人物卡 / 发牌
    board_by_node: dict[str, set[str]] = field(default_factory=dict)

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
    if bundle.meta.opening_dialogue_id:
        result.lines.append(f"▶ 开场对白 {engine.dialogue_label(bundle.meta.opening_dialogue_id)}")

    visited: set[str] = set()
    for _ in range(max_rounds):
        if node is None:
            break
        if node.id in visited:
            result.lines.append(f"\n❌ 流程出现环：又回到 {node.id}")
            result.stuck_at = node.id
            break
        visited.add(node.id)
        result.nodes_entered.append(node.id)

        result.lines.append("")
        result.lines.append(f"## [{node.id}] {node.display_name}")
        result.lines.extend(engine.enter_node(node, state))

        next_node = by_id.get(node.next_node_id or "")
        # 只有门控点名的空产出配方（如 R030）才会在「没有新增产出」时也执行
        wanted = engine.wanted_recipes(node, next_node)

        # 反复「跑配方 + 填页」直到没有新进展：
        #   - 配方可重复执行（消耗后重新产出），但只在会产生新状态时执行；
        #   - 门控点名的 RecipePerformed 配方即使空产出也执行一次；
        #   - 每轮至少要新增一个产出 / 填一个格 / 满足一个门控，否则结束。
        seen_lines: set[str] = set()
        seen_states: set[tuple] = {_state_signature(state)}
        max_inner = len(bundle.recipes) * 4 + len(bundle.question_pages) * 4 + 16
        for _round in range(max_inner):
            progress = False
            for recipe in bundle.recipes:
                if engine.blocked_reason(recipe, state) is not None:
                    continue
                run_for_gate = recipe.id in wanted and recipe.id not in state.performed
                if not run_for_gate and not engine.would_progress(recipe, state):
                    continue
                before = state.clone()
                fired = engine.fire(recipe, state, log_empty=run_for_gate)
                sig = _state_signature(state)
                if sig in seen_states and not run_for_gate:
                    # 纯打转（例如 R010/R013/R014 来回切场景）：回滚，不算执行、不算进展
                    state.__dict__.update(before.__dict__)
                    continue
                seen_states.add(sig)
                for line in fired:
                    if line not in seen_lines:
                        seen_lines.add(line)
                        result.lines.append(line)
                result.recipes_run += 1
                result.fired_recipes.append((node.id, recipe.id))
                progress = True
            answers_before = len(state.answers)
            for line in engine.fill_pages(state):
                if line not in seen_lines:
                    seen_lines.add(line)
                    result.lines.append(line)
            if len(state.answers) > answers_before:
                progress = True
            if not progress:
                break

        result.pages_by_node[node.id] = list(state.page_order)
        result.board_by_node[node.id] = set(state.desk)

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
        next_gates_ok = next_node is None or all(
            engine.gate_ok(gate, state) for gate in next_node.enter_gates
        )
        if engine.gate_ok(node.completed_gate, state) and next_gates_ok:
            # 门控满足时的完成对白 / 报纸（VN01、VN02、N03 等）
            if node.completed_dialogue_id:
                result.lines.append(
                    f"    ▶ 完成对白 {engine.dialogue_label(node.completed_dialogue_id)}"
                )
            if node.completed_newspaper_id:
                result.lines.append(
                    f"    ▶ 解锁报纸 {engine.newspaper_label(node.completed_newspaper_id)}"
                )
            result.lines.append(f"\n✅ 推进条件满足：{engine.describe_gate(node.completed_gate)}")
            node = next_node
            continue

        # 卡住了：把没填上的格子 / 没执行的配方说清楚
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
        if gate is not None and gate.kind is GateKind.RecipePerformed:
            recipe = engine.recipes.get(gate.target_id)
            if recipe is None:
                result.lines.append(f"   - 门控指向的配方 {gate.target_id} 根本不存在")
            else:
                why = engine.blocked_reason(recipe, state)
                if why:
                    result.lines.append(f"   - 配方 {gate.target_id} 在本节点内执行不了：{why}")
                else:
                    result.lines.append(
                        f"   - 配方 {gate.target_id} 在本节点内还没有成功执行过"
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

    # 结局判定：必须真的进入 Ending 节点，且结案页已填完
    final_id = bundle.meta.final_question_page_id
    final_page = engine.pages.get(final_id or "")
    result.ended = state.ended
    if final_page is not None and engine.page_done(final_page, state) and state.ended:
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


def _force_utf8_stdout() -> None:
    """Windows 控制台默认 GBK，结果里的 ✅/❌/✓/✗ 会触发 UnicodeEncodeError。"""
    for stream in (sys.stdout, sys.stderr):
        try:
            if hasattr(stream, "reconfigure"):
                stream.reconfigure(encoding="utf-8", errors="replace")
        except Exception:  # pragma: no cover - 极端环境（管道/被替换的流）
            pass


def main(argv: list[str] | None = None) -> int:
    _force_utf8_stdout()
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
