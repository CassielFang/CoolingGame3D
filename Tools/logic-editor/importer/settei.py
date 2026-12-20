"""设定集导入器：``Documents/第一章游戏元素设定集.xlsx`` → 案件 JSON + 校对清单。

做四件事：

  1. 读 6 个 sheet（地点 / 人物 / 物品 / 线索 / 问题 / 合成表），按「ID 列非空」把
     合并的说明行归到同一个条目下；
  2. 映射到 ``schema.py`` 的模型：Scenes / Cards / Clues / QuestionPages / Detectives / Recipes；
  3. 生成一个**占位** Flow（真正的阶段流程要等「关卡流程」表导入，见 v2）；
  4. 把「文档里是空的」「需要人判断的」「我推断的」全部记进 ``校对清单.md``。

导入器**不猜**：任何拿不准的映射都进清单，等人确认，而不是悄悄填一个值。

用法::

    python Tools/logic-editor/importer/settei.py            # 只生成校对清单（干跑）
    python Tools/logic-editor/importer/settei.py --write     # 同时写 JSON 到 Assets/Resources/Cases/Chapter1
"""

from __future__ import annotations

import argparse
import re
import sys
import warnings
from dataclasses import dataclass, field
from pathlib import Path

import openpyxl

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

from schema import (  # noqa: E402
    ActionKind,
    Card,
    CardCategory,
    CaseBundle,
    CaseMeta,
    CaseStage,
    Clue,
    Detective,
    Flow,
    FlowNode,
    FlowNodeKind,
    Gate,
    GateKind,
    QuestionPage,
    QuestionSlot,
    Recipe,
    Scene,
    flow_is_placeholder,
    load_bundle,
    save_bundle,
    validate_bundle,
)
# ---------------------------------------------------------------------------
# 路径与常量
# ---------------------------------------------------------------------------

PROJECT_ROOT = Path(__file__).resolve().parents[3]
SOURCE_XLSX = PROJECT_ROOT / "Documents" / "第一章游戏元素设定集.xlsx"
CASE_OUT = PROJECT_ROOT / "Assets" / "Resources" / "Cases" / "Chapter1"
REVIEW_OUT = PROJECT_ROOT / "Documents" / "校对清单.md"

ACTION_MAP = {
    "调查": ActionKind.Investigate,
    "交谈": ActionKind.Talk,
    "前往": ActionKind.Go,
}

#: 源表漏写的办案人：第一阶段雪莉还没登场，这些调查动作一律是莫里森做的。
#: 值 = 主卡牌 ID。补的时候会在校对清单里记一条「推断」，方便复核。
#: I00 是开场「调查案件档案」R001，设定集要求不指定办案人，不能在这里补。
DETECTIVE_FIXUPS: dict[str, str] = {
    "I01": "MP01",
    "I02": "MP01",
    "I03": "MP01",
    "I04": "MP01",
    "I06": "MP01",
    "I07": "MP01",
}

#: 源表没写答案的问题格。依据是证据链（凶手身份 / 短刀 / 教堂颜料）。
PAGE_ANSWER_FIXUPS: dict[tuple[str, str], list[str]] = {
    ("Q01", "culprit"): ["C23", "C24", "C25", "C26", "C27"],
    ("Q01", "weapon"): ["C28"],
    ("Q01", "evidence"): ["C34"],
    ("Q02", "culprit"): ["C23", "C24", "C25", "C26", "C27"],
    ("Q02", "weapon"): ["C28"],
    ("Q02", "evidence"): ["C34"],
    ("Q05", "evidence"): ["C34"],
}

#: 源表没写「哪条配方解锁这一页」。Q03 的最后一格是体貌特征 C17，
#: 所以挂在「调查血脚印拓印」这条配方上。
PAGE_UNLOCK_FIXUPS: dict[tuple[str, str], list[str]] = {
    ("I09", "Investigate"): ["Q03"],
}

#: 问题页的线索门槛。问题表写 `0/7`，但关卡流程写「收集线索 23~30」、
#: 报纸 N03 写「八个线索」——两处文案都是 8，而且 C23–C30 正好 8 条。
#: 问题页的线索门槛。问题表只写 `0/7`（数量），但真正要的是「教堂那 8 条」——
#: 不指明是哪几条的话，玩家第一阶段的任意 8 条就能把 Q04 混过去。
PAGE_REQUIRED_CLUES_FIXUPS: dict[str, list[str]] = {
    # 关卡流程 R64「在问题页Q04收集线索：23~30」；报纸 N03「教堂处的八个线索」
    "Q04": ["C23", "C24", "C25", "C26", "C27", "C28", "C29", "C30"],
}

CLUE_COUNT_FIXUPS: dict[str, int] = {"Q04": 8}

#: 源表里有、但**不做成桌面卡**的条目（内容决定，见校对清单）
#: 注：I12「画师的短刀」不再排除——新流程里它要作为可拖动卡牌随 P08/I13/P02
#: 一起在 ST5 揭示节点发放，也是 R030「调查 I13」的线索来源，见 R020 的产出补丁。
EXCLUDED_CARDS: dict[str, str] = {
    "P03": "老警长亨利只在 VN01 的信件里出现，不需要卡",
}

#: 合成表「产出」格漏写的卡牌（键 = 配方 Id）。R020（P02 交谈，产出 C26/C27/C28）
#: 在设定集里还应产出「画师的短刀」I12：问题页/结局需要这张卡作为可拖动卡牌，
#: 但源表「产出」列只写了三条线索。仅在导入器补，不改源表。
RECIPE_OUTPUT_CARD_FIXUPS: dict[str, list[str]] = {
    "R020": ["I12"],
}

#: 调查/对话后收走主卡（键 = 配方 Id）。第一阶段翻档案/证物是「看完收走」。
RECIPE_CONSUMED_FIXUPS: dict[str, list[str]] = {
    "R001": ["I00"],
    "R002": ["I01"],
    "R003": ["I02"],
    # 「前往教堂」：教堂票用掉就收走（回警局由 ST3 剧情自动切场景，不发回程票）
    "R016": ["S04"],
    "R017": ["S04"],
}

#: 场景切换时不自动补「警察局」回程票的主卡牌：
#: 前往教堂（S04）之后回警局靠 ST3 剧情跳转，不需要也不应留回程票。
SCENE_SWITCH_NO_RETURN_PRIMARIES: set[str] = {"S04"}

#: 手工润色过的卡名（键 = 卡牌 Id）：设定集里 I10 叫「染血的衣服？」。
CARD_DISPLAY_NAME_FIXUPS: dict[str, str] = {
    "I10": "染血的衣服？",
}

#: 跨场景补丁（键 = 卡牌 Id）。
CARD_CROSS_SCENE_FIXUPS: dict[str, bool] = {}

#: 设定集里的中文角色名 → 卡牌 ID（问题页备注写的是名字，不是 ID）
NAME_TO_ID_FALLBACK = {
    "珠宝店店主": "P04",
    "议员之子": "P05",
    "约翰·卡林顿": "P05",
}


# ---------------------------------------------------------------------------
# 校对清单
# ---------------------------------------------------------------------------


@dataclass
class ReviewItem:
    #: 阻断 / 缺口 / 推断 / 备注
    kind: str
    area: str
    ref: str
    message: str


@dataclass
class ReviewLog:
    items: list[ReviewItem] = field(default_factory=list)

    def block(self, area: str, ref: str, message: str) -> None:
        self.items.append(ReviewItem("阻断", area, ref, message))

    def gap(self, area: str, ref: str, message: str) -> None:
        self.items.append(ReviewItem("缺口", area, ref, message))

    def guess(self, area: str, ref: str, message: str) -> None:
        self.items.append(ReviewItem("推断", area, ref, message))

    def note(self, area: str, ref: str, message: str) -> None:
        self.items.append(ReviewItem("备注", area, ref, message))

    def by_kind(self, kind: str) -> list[ReviewItem]:
        return [i for i in self.items if i.kind == kind]

    def render(self) -> str:
        lines: list[str] = []
        lines.append("# 设定集导入 · 校对清单\n")
        lines.append(f"> 由 `Tools/logic-editor/importer/settei.py` 生成，源表：`{SOURCE_XLSX.name}`。")
        lines.append("> 「阻断」= 导入器拒绝猜测，必须人定；「缺口」= 源表本身是空的；「推断」= 导入器按规则填了，请确认。\n")

        order = ["阻断", "缺口", "推断", "备注"]
        table = [("阻断", "会导致数据不完整，发布前必须解决"),
                 ("缺口", "源表为空，可能是还没写，也可能是故意留空"),
                 ("推断", "导入器按规则推导，请在 JSON 里核对"),
                 ("备注", "其它记录，可以忽略")]
        counts = {k: len(self.by_kind(k)) for k in order}
        lines.append("## 概览\n")
        lines.append("| 级别 | 条数 | 含义 |")
        lines.append("|---|---|---|")
        for key, desc in table:
            lines.append(f"| {key} | {counts[key]} | {desc} |")
        lines.append("")

        for kind in order:
            items = self.by_kind(kind)
            lines.append(f"## {kind}（{len(items)}）\n")
            if not items:
                lines.append("_无_\n")
                continue
            lines.append("| 区域 | 位置 | 内容 |")
            lines.append("|---|---|---|")
            for item in items:
                lines.append(f"| {item.area} | {item.ref} | {item.message} |")
            lines.append("")
        return "\n".join(lines)


# ---------------------------------------------------------------------------
# 读表
# ---------------------------------------------------------------------------


@dataclass
class Row:
    index: int
    cells: dict[str, str]

    def get(self, key: str) -> str:
        return self.cells.get(key, "")


def cell_text(value: object) -> str:
    if value is None:
        return ""
    if isinstance(value, str):
        return value.strip()
    if isinstance(value, float) and value.is_integer():
        return str(int(value))
    return str(value).strip()


def read_sheet(ws, log: ReviewLog) -> list[Row]:
    headers = [cell_text(ws.cell(row=1, column=c).value) for c in range(1, ws.max_column + 1)]
    rows: list[Row] = []
    for r in range(2, ws.max_row + 1):
        cells = {
            headers[c - 1]: cell_text(ws.cell(row=r, column=c).value)
            for c in range(1, ws.max_column + 1)
        }
        if not any(cells.values()):
            continue
        rows.append(Row(r, cells))
    if not headers or not any(headers):
        log.block("读表", ws.title, "没读到表头")
    return rows


@dataclass
class Group:
    """一个 ID 条目 + 它下面那些只有说明的行。"""

    id: str
    first: Row
    rest: list[Row]

    def lines(self, key: str) -> list[str]:
        out = []
        for row in [self.first, *self.rest]:
            text = row.get(key)
            if text:
                out.append(text)
        return out

    def first_line(self, key: str) -> str:
        for row in [self.first, *self.rest]:
            text = row.get(key)
            if text:
                return text
        return ""


def group_by_id(rows: list[Row], id_key: str, log: ReviewLog, area: str) -> list[Group]:
    groups: list[Group] = []
    for row in rows:
        raw_id = row.get(id_key)
        if raw_id:
            groups.append(Group(raw_id, row, []))
        elif groups:
            groups[-1].rest.append(row)
        else:
            log.block(area, f"R{row.index}", "在第一个 ID 之前就有内容，无法归属")
    return groups


# ---------------------------------------------------------------------------
# ID 解析
# ---------------------------------------------------------------------------

#: MP / SP 必须排在 P 前面，否则 "MP01" 会被当成 "P01"
ID_RE = re.compile(r"(MP|SP|C|Q|I|S|P)\d{2}")
RANGE_RE = re.compile(r"([A-Z]{1,2})(\d{2})\s*[~～\-—]\s*([A-Z]{1,2})(\d{2})")


def split_ids(text: str) -> list[str]:
    """从一段中文里挑出 ID，支持 ``C23~C27`` 这种范围写法。"""
    if not text:
        return []

    found: list[str] = []
    for match in RANGE_RE.finditer(text):
        prefix_a, num_a, prefix_b, num_b = match.groups()
        if prefix_a != prefix_b:
            found.extend([f"{prefix_a}{num_a}", f"{prefix_b}{num_b}"])
            continue
        low, high = int(num_a), int(num_b)
        for i in range(min(low, high), max(low, high) + 1):
            found.append(f"{prefix_a}{i:02d}")

    remainder = RANGE_RE.sub(" ", text)
    found.extend(match.group(0) for match in ID_RE.finditer(remainder))

    unique: list[str] = []
    for item in found:
        if item not in unique:
            unique.append(item)
    return unique


# ---------------------------------------------------------------------------
# 各类表
# ---------------------------------------------------------------------------


def parse_places(rows: list[Row], log: ReviewLog) -> tuple[list[Scene], list[Card]]:
    scenes: list[Scene] = []
    cards: list[Card] = []
    for group in group_by_id(rows, "ID", log, "地点"):
        notes = group.lines("说明")
        description = "\n".join(notes)
        scenes.append(Scene(id=group.id))
        cards.append(
            Card(
                id=group.id,
                display_name=group.first.get("地点名"),
                category=CardCategory.Location,
                description=description,
                cross_scene=group.first.get("跨场景") == "是",
            )
        )
    return scenes, cards


def parse_people(rows: list[Row], log: ReviewLog) -> tuple[list[Card], list[Detective], list[str]]:
    cards: list[Card] = []
    detectives: list[Detective] = []
    skipped: list[str] = []

    for group in group_by_id(rows, "ID", log, "人物"):
        page_id = group.id
        if page_id in EXCLUDED_CARDS:
            log.note("人物", page_id, EXCLUDED_CARDS[page_id] + "（已排除）")
            continue
        if page_id.startswith("SP"):
            # SP01–SP04 是「备用人物（剪影）」，第一章不用，导进来只会变孤儿数据
            skipped.append(page_id)
            continue

        description = "\n".join(group.lines("说明"))
        cards.append(
            Card(
                id=page_id,
                display_name=group.first.get("人物名"),
                category=CardCategory.Person,
                description=description,
                cross_scene=group.first.get("跨场景") == "是",
            )
        )
        if page_id.startswith("MP"):
            detectives.append(
                Detective(id=page_id)
            )

    if skipped:
        log.note("人物", "、".join(skipped), "备用人物（剪影）未导入；需要时再补")
    return cards, detectives, skipped


def parse_items(rows: list[Row], log: ReviewLog) -> list[Card]:
    cards: list[Card] = []
    for group in group_by_id(rows, "ID", log, "物品"):
        if group.id in EXCLUDED_CARDS:
            log.note("物品", group.id, EXCLUDED_CARDS[group.id] + "（已排除）")
            continue
        cross_scene = group.first.get("跨场景") == "是"
        if group.id in CARD_CROSS_SCENE_FIXUPS and cross_scene != CARD_CROSS_SCENE_FIXUPS[group.id]:
            cross_scene = CARD_CROSS_SCENE_FIXUPS[group.id]
            log.guess(
                "物品",
                group.id,
                "「跨场景」列没写「是」；按「ST3 之后仍要用它调 R027 产出 C34」改成跨场景",
            )
        cards.append(
            Card(
                id=group.id,
                display_name=CARD_DISPLAY_NAME_FIXUPS.get(group.id, group.first.get("物品名")),
                category=CardCategory.Item,
                description="\n".join(group.lines("说明")),
                cross_scene=cross_scene,
            )
        )
    return cards


def parse_clues(rows: list[Row], log: ReviewLog) -> tuple[list[Clue], dict[str, str]]:
    """线索 + 源表「来源」列的原文。

    原文**不进数据**（数据里只存 SourceCardId），只留着给校对清单做对照。
    """
    clues: list[Clue] = []
    source_texts: dict[str, str] = {}
    for group in group_by_id(rows, "ID", log, "线索"):
        clue = Clue(id=group.id, text=group.first.get("内容"))
        clues.append(clue)
        original = group.first.get("来源")
        if original:
            source_texts[clue.id] = original
    return clues, source_texts


def _slot_label(label: str) -> str:
    """把中文格名转成稳定的 slot id。"""
    table = {
        "死者": "dead",
        "凶手": "culprit",
        "凶器": "weapon",
        "证据": "evidence",
        "仇杀？情杀？": "motive",
        "劫财？": "motive_money",
        "体貌特征": "appearance",
    }
    return table.get(label, re.sub(r"[^0-9a-zA-Z]+", "_", label).strip("_").lower() or "slot")


def parse_questions(
    rows: list[Row], all_cards: list[Card], log: ReviewLog
) -> list[QuestionPage]:
    pages: list[QuestionPage] = []
    name_to_id = {card.display_name: card.id for card in all_cards}
    for name, card_id in NAME_TO_ID_FALLBACK.items():
        name_to_id.setdefault(name, card_id)

    for group in group_by_id(rows, "编号", log, "问题"):
        page_id = group.id
        notes = group.lines("说明")

        # 第一行说明 = 页标题，其余 = 页描述
        title = notes[0] if notes else page_id
        description = "\n".join(notes[1:]) if len(notes) > 1 else ""

        slots: list[QuestionSlot] = []
        used_ids: set[str] = set()
        required_clue_count = 0

        if page_id == "Q04":
            # 「下面写着“线索：0/7”」
            found = re.search(r"(\d+)\s*/\s*(\d+)", description)
            if found:
                required_clue_count = int(found.group(2))
            else:
                log.gap("问题", page_id, "进度页没找到「线索 x/y」的写法，RequiredClueCount 留 0")

        # 问题表写 0/7，但关卡流程「收集线索 23~30」和报纸「八个线索」都是 8
        if page_id in CLUE_COUNT_FIXUPS:
            fixed = CLUE_COUNT_FIXUPS[page_id]
            if required_clue_count != fixed:
                log.guess(
                    "问题",
                    page_id,
                    f"线索门槛 {required_clue_count} → {fixed}"
                    f"（问题表写 0/{required_clue_count}，但两处文案都说 8 条）",
                )
            required_clue_count = fixed

        # 同一页里的每一行都可能贡献一个 slot
        for row in [group.first, *group.rest]:
            label = row.get("填空")
            if not label:
                continue
            answer_text = row.get("答案的线索来源")
            remark = row.get("备注")

            accepted_clues = [i for i in split_ids(answer_text) if i.startswith("C")]
            accepted_cards = [i for i in split_ids(answer_text) if not i.startswith("C")]
            accepted_clues += [i for i in split_ids(remark) if i.startswith("C")]

            auto_card: str | None = None
            if "自动填" in remark:
                target_name = remark.split("自动填成")[-1]
                for separator in ("，", ",", "。", " "):
                    target_name = target_name.split(separator)[0]
                target_name = target_name.strip()
                auto_card = name_to_id.get(target_name)
                if auto_card is None:
                    log.block("问题", page_id, f"备注要求自动填入「{target_name}」，但找不到同名卡牌（备注原文：{remark}）")

            slot_id = _slot_label(label)
            if slot_id in used_ids:
                suffix = 2
                while f"{slot_id}{suffix}" in used_ids:
                    suffix += 1
                slot_id = f"{slot_id}{suffix}"
            used_ids.add(slot_id)

            # 源表这一格是空的，按证据链补
            fixup = PAGE_ANSWER_FIXUPS.get((page_id, slot_id))
            if fixup and not accepted_clues and not accepted_cards and not auto_card:
                accepted_clues = list(fixup)
                log.guess(
                    "问题",
                    f"{page_id}.{label}",
                    f"补上正确答案 {'、'.join(fixup)}（源表为空，依据证据链）",
                )

            if not accepted_clues and not accepted_cards and not auto_card:
                log.gap("问题", f"{page_id}.{label}", "这一格没有答案（源表「答案的线索来源」是空的）")

            slots.append(
                QuestionSlot(
                    id=slot_id,
                    label=label,
                    accepted_clue_ids=list(dict.fromkeys(accepted_clues)),
                    accepted_card_ids=list(dict.fromkeys(accepted_cards)),
                    auto_filled_card_id=auto_card,
                    strike_through_when_correct="划去" in remark,
                )
            )

        if not slots and not required_clue_count:
            log.gap("问题", page_id, "既没有填空格也没有线索数量要求，这页无法判定完成")

        required_clue_ids = list(PAGE_REQUIRED_CLUES_FIXUPS.get(page_id, []))
        if required_clue_ids:
            log.guess(
                "问题",
                page_id,
                "补上「本页要哪几条线索」：" + "、".join(required_clue_ids)
                + "（源表只写了数量，不指明的话任意 N 条都能混过去）",
            )

        pages.append(
            QuestionPage(
                id=page_id,
                title=title,
                description=description,
                required_clue_count=required_clue_count,
                required_clue_ids=required_clue_ids,
                slots=slots,
            )
        )
    return pages


@dataclass
class ParsedRecipe:
    recipe: Recipe
    row_index: int


#: 合成表分组标题（「关卡一第一阶段」等）→ 案件阶段。
#: VN01 在第一阶段末尾播放，所以「第一阶段」= Stage1，第二阶段与第三阶段都是 Stage2，
#: 收束阶段「第四阶段」= Stage3（R033 在新 ST4 里执行）。
STAGE_HEADER_MAP: dict[str, CaseStage] = {
    "第一阶段": CaseStage.Stage1,
    "第二阶段": CaseStage.Stage2,
    "第三阶段": CaseStage.Stage2,
    "第四阶段": CaseStage.Stage3,
}


def stage_of_header(header: str) -> CaseStage:
    for key, stage in STAGE_HEADER_MAP.items():
        if key in header:
            return stage
    return CaseStage.NONE


def parse_recipes(rows: list[Row], log: ReviewLog) -> list[ParsedRecipe]:
    parsed: list[ParsedRecipe] = []
    counter = 0
    stage_header = ""

    for row in rows:
        product = row.get("产出")
        primary = row.get("主卡牌")
        action_text = row.get("操作")

        # 分组标题行（「关卡一第一阶段」）：只更新当前阶段，不产出配方
        if product and not primary and not action_text:
            stage_header = product
            continue

        if not primary and not action_text and not product:
            continue

        counter += 1
        recipe_id = f"R{counter:03d}"
        where = f"R{row.index}"

        # 导入配方时阶段必须存在：认不出分组标题 = 这条配方永远不可用
        required_case_stage = stage_of_header(stage_header)
        if required_case_stage is CaseStage.NONE:
            log.block(
                "合成表",
                where,
                f"分组标题「{stage_header or '空'}」认不出属于哪个阶段"
                "（应含「第一阶段 / 第二阶段 / 第三阶段 / 第四阶段」）",
            )

        if not action_text:
            log.block("合成表", where, f"缺「操作」列（主卡牌={primary or '空'}，产出={product or '空'}）")
            continue
        action = ACTION_MAP.get(action_text)
        if action is None:
            log.block("合成表", where, f"「操作」是不认识的值「{action_text}」")
            continue
        if not primary:
            log.block("合成表", where, f"缺「主卡牌」（操作={action_text}，产出={product or '空'}）")
            continue

        # 产出列：场景切换 / 目标场景 / 卡牌 / 线索 / 问题页
        output_scene: str | None = None
        output_cards: list[str] = []
        output_clues: list[str] = []
        output_pages: list[str] = []

        switches_scene = "场景切换" in product
        body = product.replace("场景切换", " ")
        for separator in ("，", "、", ",", "；", ";"):
            body = body.replace(separator, " ")

        for item in split_ids(body):
            if item.startswith("C"):
                output_clues.append(item)
            elif item.startswith("Q"):
                output_pages.append(item)
            elif item.startswith("S") and switches_scene and output_scene is None:
                output_scene = item
            else:
                output_cards.append(item)

        if switches_scene:
            if output_scene is None:
                if primary.startswith("S"):
                    output_scene = primary
                    log.guess(
                        "合成表",
                        where,
                        f"写着「场景切换」但没给目标场景，按主卡牌推断切到 {primary}（请确认）",
                    )
                else:
                    log.block("合成表", where, f"写着「场景切换」但没给目标场景，主卡牌 {primary} 不是地点卡")
            elif primary.startswith("S") and output_scene != primary:
                # 「前往 somewhere」的目标场景就该是 somewhere 本身。
                # 源表 R012/R016 写成 S00（警局），会把玩家从俱乐部扔回警局。
                log.guess(
                    "合成表",
                    where,
                    f"「前往」主卡牌是 {primary}，但源表「场景切换」目标写的是 {output_scene}；"
                    f"按主卡牌修正为 {primary}",
                )
                output_scene = primary

            # 离开警局时补一张「警察局」卡，否则玩家回不去
            # （前往教堂后由剧情切回警局，不补回程票）
            if (output_scene and output_scene != "S00"
                    and primary not in SCENE_SWITCH_NO_RETURN_PRIMARIES
                    and "S00" not in output_cards):
                output_cards.append("S00")
                log.guess(
                    "合成表",
                    where,
                    f"前往 {output_scene} 时补一张「警察局」卡（S00）—— 否则离开后就回不来了",
                )

        if not product:
            log.gap("合成表", where, f"{primary} 的「{action_text}」没有写产出（这条配方现在什么都不产生）")

        # 源表「产出」格漏写的卡牌（按配方 Id 查补丁，不改源表）
        for card_id in RECIPE_OUTPUT_CARD_FIXUPS.get(recipe_id, []):
            if card_id not in output_cards:
                output_cards.append(card_id)
                log.guess(
                    "合成表",
                    where,
                    f"「产出」列没写 {card_id}；按设定集补进产出（这张卡要在 ST5 揭示节点发放，是可拖动卡牌）",
                )

        # 办案人 / 附加卡：「卡牌」列是办案人（MP*），「卡牌2–4」是附加卡
        detective: str | None = None
        context: list[str] = []
        for key in ("卡牌", "卡牌2", "卡牌3", "卡牌4"):
            raw = row.get(key)
            for item in split_ids(raw):
                if item.startswith("MP") and detective is None:
                    detective = item
                else:
                    context.append(item)

        # 被消耗的卡：源表「被消耗卡牌ID」列，可写多张
        consumed: list[str] = []
        for item in split_ids(row.get("被消耗卡牌ID")):
            consumed.append(item)
        # 源表这一列整列是空的；按「调查/对话完收走主卡」补上（见 RECIPE_CONSUMED_FIXUPS）
        for card_id in RECIPE_CONSUMED_FIXUPS.get(recipe_id, []):
            if card_id not in consumed:
                consumed.append(card_id)
                log.guess(
                    "合成表",
                    where,
                    f"「被消耗卡牌ID」列没写 {card_id}；按「调查/对话完收走主卡」补上",
                )

        recipe = Recipe(
            id=recipe_id,
            note=f"[{stage_header}] {product} ← {action_text} {primary}".strip(),
            action=action,
            primary_card_id=primary,
            required_context_card_ids=list(dict.fromkeys(context)),
            required_detective_id=detective,
            required_case_stage=required_case_stage,
            output_card_ids=list(dict.fromkeys(output_cards)),
            output_clue_ids=list(dict.fromkeys(output_clues)),
            output_question_page_ids=list(dict.fromkeys(output_pages)),
            output_scene_id=output_scene,
            consumed_card_ids=list(dict.fromkeys(consumed)),
        )

        # 源表没写办案人，但按关卡流程这里应该是莫里森
        if recipe.required_detective_id is None and primary in DETECTIVE_FIXUPS:
            recipe.required_detective_id = DETECTIVE_FIXUPS[primary]
            log.guess(
                "合成表",
                where,
                f"{primary} 的「{action_text}」源表没写办案人；按「第一阶段雪莉未登场」补 "
                f"{DETECTIVE_FIXUPS[primary]}（请确认）",
            )

        # 源表没写这条配方会解锁哪一页
        unlock = PAGE_UNLOCK_FIXUPS.get((primary, action.value))
        if unlock:
            for page_id in unlock:
                if page_id not in recipe.output_question_page_ids:
                    recipe.output_question_page_ids.append(page_id)
            log.guess(
                "合成表",
                where,
                f"补上「这条配方解锁 {'、'.join(unlock)}」—— 源表没写，依据是该页最后一格答案来自这里",
            )

        parsed.append(ParsedRecipe(recipe, row.index))

    return parsed


# ---------------------------------------------------------------------------
# 组装
# ---------------------------------------------------------------------------


def build_flow(log: ReviewLog) -> Flow:
    """阶段流程：ST1 两起命案 → ST2 警局出发前往教堂 → ST3 警局结案
    → ST4 第四阶段收束（R033）→ ST5 Q05 后揭示（R030）→ ST6 结局。

    机制部分（换场景 / 发牌 / 问题页增删 / 推进条件 / 清旧非人物卡）在这里落实；
    台词与报纸先留空，由 importer/wenan.py 的 ``bind_to_recipes`` 按绑定表挂上
    （ST1 完成 VN01、ST2 进入 VN27 / 完成 VN02、ST3 进入报纸 N03、ST6 进入 VN26；
    开场黑屏 VN00 挂在 case.json 的 OpeningDialogueId 上）。这样两边各维护一份
    数据、重新导入任意一边都不会把对方挂好的剧情清掉。
    """
    log.note(
        "流程",
        "flow",
        "阶段机制已按「关卡流程」表配好（换场景/发牌/问题页增删/推进条件）；"
        "剧情与报纸由文案导入器绑到 EnterDialogueId / EnterNewspaperId 上",
    )
    return Flow(
        start_node_id="ST1",
        nodes=[
            # 第一阶段：警局里独自查两起命案（雪莉还没登场）。
            # 不加问题页：Q01/Q02 由 R004–R009 解锁，Q03 由 R012 解锁。
            FlowNode(
                id="ST1",
                kind=FlowNodeKind.Stage,
                case_stage=CaseStage.Stage1,
                display_name="第一阶段：两起命案",
                switch_to_scene_id="S00",
                grant_card_ids=["I00"],
                completed_gate=Gate(kind=GateKind.QuestionPageCompleted, target_id="Q03"),
                next_node_id="ST2",
            ),
            # 第二阶段：从警局出发。清空桌面，雪莉加入，并发 S04「去教堂」票；
            # 玩家在警局用 S04 走 Go 配方前往教堂后才会切到 S04。
            # Q04 插到问题本最前面（Primary=Q04），并移除 Q03。
            FlowNode(
                id="ST2",
                kind=FlowNodeKind.Stage,
                case_stage=CaseStage.Stage2,
                display_name="第二阶段：锁定画师",
                switch_to_scene_id="S00",
                clear_cards=True,
                grant_card_ids=["MP01", "MP02", "I10", "S04"],
                grant_cards_after_enter_dialogue=True,
                add_question_page_ids=["Q04"],
                add_question_pages_to_front=True,
                remove_question_page_ids=["Q03"],
                completed_gate=Gate(kind=GateKind.QuestionPageCompleted, target_id="Q04"),
                next_node_id="ST3",
            ),
            # 第三阶段：回警局结案。清桌后重发两张人物卡与 I00（加页在发牌之前），
            # 便于新配方 R025/R026/R027 用 I00 继续调查；N03 在进入本节点时弹出。
            FlowNode(
                id="ST3",
                kind=FlowNodeKind.Stage,
                case_stage=CaseStage.Stage2,
                display_name="第三阶段：警局结案",
                switch_to_scene_id="S00",
                clear_cards=True,
                grant_card_ids=["MP01", "MP02", "I00"],
                add_question_page_ids=["Q05"],
                remove_question_page_ids=["Q01", "Q02", "Q04"],
                completed_gate=Gate(kind=GateKind.QuestionPageCompleted, target_id="Q05"),
                next_node_id="ST4",
            ),
            # 第四阶段（收束）：Q05 完成后进入。保留人物卡，清掉旧的非人物卡，
            # 只补 I13 / P02；执行 R033「调查 I13」成功后才进入揭示节点。
            FlowNode(
                id="ST4",
                kind=FlowNodeKind.Stage,
                case_stage=CaseStage.Stage3,
                display_name="第四阶段：血染的证词",
                switch_to_scene_id="S00",
                remove_non_person_cards=True,
                grant_card_ids=["I13", "P02"],
                completed_gate=Gate(kind=GateKind.RecipePerformed, target_id="R033"),
                next_node_id="ST5",
            ),
            # 揭示节点：R033 完成后进入。先清掉旧的非人物卡（保留人物卡），再发
            # P08 / I12 / I13 / P02；执行 R030「调查 I13」成功后才进入结局。
            FlowNode(
                id="ST5",
                kind=FlowNodeKind.Stage,
                case_stage=CaseStage.Stage2,
                display_name="Q05 后揭示",
                switch_to_scene_id="S00",
                remove_non_person_cards=True,
                grant_card_ids=["P08", "I12", "I13", "P02"],
                completed_gate=Gate(kind=GateKind.RecipePerformed, target_id="R030"),
                next_node_id="ST6",
            ),
            # 结局：清卡并播放结局对白 VN26（首句配图「染血的衣服」）。
            FlowNode(
                id="ST6",
                kind=FlowNodeKind.Ending,
                case_stage=CaseStage.NONE,
                display_name="结案",
                clear_cards=True,
            ),
        ],
    )


@dataclass
class ImportedParts:
    """设定集里能导出的那几张表（不含 flow / 台词 / 报纸）。"""

    source: Path
    cards: list[Card]
    clues: list[Clue]
    question_pages: list[QuestionPage]
    scenes: list[Scene]
    detectives: list[Detective]
    recipes: list[Recipe]


def import_parts(xlsx: Path, log: ReviewLog) -> ImportedParts:
    """读 xlsx、解析成结构化的几张表。编辑器导入和命令行都走这里。"""
    warnings.filterwarnings("ignore", category=UserWarning)
    wb = openpyxl.load_workbook(xlsx, data_only=True)

    required = ["地点", "人物", "物品", "线索", "问题", "合成表"]
    missing = [name for name in required if name not in wb.sheetnames]
    if missing:
        raise ValueError(f"xlsx 里缺少这些工作表：{missing}（实际有：{wb.sheetnames}）")

    sheets = {name: read_sheet(wb[name], log) for name in required}

    scenes, place_cards = parse_places(sheets["地点"], log)
    people_cards, detectives, _ = parse_people(sheets["人物"], log)
    item_cards = parse_items(sheets["物品"], log)
    clues, source_texts = parse_clues(sheets["线索"], log)
    cards = place_cards + item_cards + people_cards
    pages = parse_questions(sheets["问题"], cards, log)
    parsed_recipes = parse_recipes(sheets["合成表"], log)
    recipes = [p.recipe for p in parsed_recipes]

    # 线索来源反推：某条线索出现在哪些配方的产出里 → 那几条配方的主卡牌
    # （线索本身不存来源，这里只用于校对提示）
    produced_at: dict[str, list[str]] = {}
    for recipe in recipes:
        for clue_id in recipe.output_clue_ids:
            produced_at.setdefault(clue_id, []).append(recipe.primary_card_id or "")

    for clue in clues:
        sources = produced_at.get(clue.id)
        original = source_texts.get(clue.id, "")
        if not sources:
            log.gap("线索", clue.id, f"没有配方产出这条线索（来源列写的是「{original}」）")
            continue
        # 源表「来源」列是人写的原文（含动作、办案人），数据里只存配方；
        # 两者对不上时提示一下，方便人工核对，但不写进数据。
        if original:
            names = [(next((c.display_name for c in cards if c.id == s), s), s) for s in sources]
            if not any(name in original or card_id in original for name, card_id in names):
                log.note(
                    "线索",
                    clue.id,
                    f"来源列原文「{original}」，反推出的来源卡是 {'、'.join(n for n, _ in names)}",
                )
        if len(sources) > 1:
            log.note(
                "线索",
                clue.id,
                f"有 {len(sources)} 条配方都会产出它（{'、'.join(sources)}）——这是正常的多路径，不是错误",
            )

    # 问题页：Q01/Q02/Q03 由配方产出；Q04/Q05 由阶段添加
    page_owner: dict[str, list[str]] = {}
    for recipe in recipes:
        for page_id in recipe.output_question_page_ids:
            page_owner.setdefault(page_id, []).append(recipe.id)
    for page in pages:
        if page.id not in page_owner and page.id not in ("Q04", "Q05"):
            log.gap("问题", page.id, "没有任何配方或阶段会把它加到笔记本里")

    return ImportedParts(
        source=xlsx,
        cards=cards,
        clues=clues,
        question_pages=pages,
        scenes=scenes,
        detectives=detectives,
        recipes=recipes,
    )


def build_bundle(log: ReviewLog) -> CaseBundle:
    """命令行入口用：完整案件（设定集导入 + 占位 flow）。"""
    parts = import_parts(SOURCE_XLSX, log)

    meta = CaseMeta(
        id="chapter1",
        title="第一章：斯威克的连环杀手",
        summary="1895 年秋，斯威克东区。两起手法相同的凶案，一个拒绝认罪的画师。",
        start_scene_id="S00",
        starting_detective_id="MP01",
        starting_card_ids=["I00"],
        final_question_page_id="Q05",
    )

    return CaseBundle(
        meta=meta,
        cards=parts.cards,
        clues=parts.clues,
        question_pages=parts.question_pages,
        scenes=parts.scenes,
        detectives=parts.detectives,
        dialogues=[],
        newspapers=[],
        recipes=parts.recipes,
        flow=build_flow(log),
    )


# ---------------------------------------------------------------------------
# 入口
# ---------------------------------------------------------------------------


def _merge_cards(existing_cards: list[Card], incoming_cards: list[Card]) -> list[Card]:
    """把设定集导入的卡表并进现有卡表。

    - 现有顺序为准：设定集里有的卡用新版本（名称、描述、跨场景等以设定集为准）；
    - 设定集里没有的卡（手工卡）原样保留；
    - 设定集里新增的卡插在它在设定集里的前一张卡之后（I12 落在 I11 后面）。
    """
    incoming_by_id = {card.id: card for card in incoming_cards}
    merged = [incoming_by_id.get(card.id, card) for card in existing_cards]
    for index, card in enumerate(incoming_cards):
        if any(item.id == card.id for item in merged):
            continue
        insert_at = len(merged)
        for previous in reversed(incoming_cards[:index]):
            positions = [i for i, item in enumerate(merged) if item.id == previous.id]
            if positions:
                insert_at = positions[-1] + 1
                break
        merged.insert(insert_at, card)
    return merged


def _merge_recipes(existing_recipes: list[Recipe], incoming_recipes: list[Recipe]) -> list[Recipe]:
    """把设定集导入的配方并进现有配方。

    - 现有顺序为准：设定集里有的配方按 Id 用新版本（设定集是配方字段的来源）；
    - 设定集里没有的配方（手工配方，如 R031/R032/R033）原样保留，
      避免重新导入设定集时把流程门控引用的配方删掉；
    - 设定集里新增的配方插在它在设定集里的前一条之后。
    """
    incoming_by_id = {recipe.id: recipe for recipe in incoming_recipes}
    merged = [incoming_by_id.get(recipe.id, recipe) for recipe in existing_recipes]
    for index, recipe in enumerate(incoming_recipes):
        if any(item.id == recipe.id for item in merged):
            continue
        insert_at = len(merged)
        for previous in reversed(incoming_recipes[:index]):
            positions = [i for i, item in enumerate(merged) if item.id == previous.id]
            if positions:
                insert_at = positions[-1] + 1
                break
        merged.insert(insert_at, recipe)
    return merged


def _merge_into_existing(
    existing: CaseBundle, incoming: CaseBundle, log: ReviewLog, *, flow: bool
) -> bool:
    """把设定集导入结果并进现有案件，返回是否重建了 flow。

    - 6 张设定集表：卡表与配方表合并（保留手工卡/手工配方、补上 I12），其余 4 张以设定集为准；
      配方里漏写的办案人/消耗卡/主卡占位/产卡/备注由 parse_recipes 的补丁补齐，
      剧情与报纸不归设定集管，随后由 wenan.bind_to_recipes 重新挂上；
    - meta 用设定集的，但开场/结局对话是文案导入器挂在 case.json 上的，要保留；
    - flow 只在 --flow 或旧流程仍是占位骨架时才用新生成的，否则保留现存的；
    - 合并后重新挂剧情/报纸绑定（R001 的旧台词会在这里被清掉）。
    """
    regenerate_flow = flow or flow_is_placeholder(existing)
    old_opening = existing.meta.opening_dialogue_id
    old_closing = existing.meta.closing_dialogue_id
    existing.meta = incoming.meta
    existing.meta.opening_dialogue_id = old_opening or incoming.meta.opening_dialogue_id
    existing.meta.closing_dialogue_id = old_closing or incoming.meta.closing_dialogue_id
    existing.cards = _merge_cards(existing.cards, incoming.cards)
    existing.clues = incoming.clues
    existing.question_pages = incoming.question_pages
    existing.scenes = incoming.scenes
    existing.detectives = incoming.detectives
    existing.recipes = _merge_recipes(existing.recipes, incoming.recipes)
    if regenerate_flow:
        existing.flow = incoming.flow

    # 延迟导入：wenan 顶层依赖本模块的 ReviewLog，不能在文件顶部 import。
    from importer import wenan

    # 剧情绑定表按新流程的节点 Id 写（ST2/ST6）；现存流程还是旧结构时先别挂，
    # 等 --flow 重建后再挂，避免刷出「阶段节点不存在」。
    node_ids = {node.id for node in existing.flow.nodes}
    bind_flow = regenerate_flow or "ST6" in node_ids
    wenan.bind_to_recipes(existing, log, flow=bind_flow)
    return regenerate_flow


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="设定集 → 案件 JSON + 校对清单")
    parser.add_argument("--write", action="store_true", help="同时写出 JSON 到 Assets/Resources/Cases/Chapter1")
    parser.add_argument("--flow", action="store_true", help="同时用「关卡流程」表重新生成 flow（覆盖现有）")
    args = parser.parse_args(argv)

    log = ReviewLog()
    incoming = build_bundle(log)

    # 干跑也按「并进现有数据」来校验：现有数据里可能有手工卡，
    # 只看设定集结果会误报 ST3 发牌引用不存在的卡。
    if CASE_OUT.exists():
        # 宽松读取：旧数据里可能有本版已经删掉的字段
        existing = load_bundle(CASE_OUT, lenient=True)
        regenerated = _merge_into_existing(existing, incoming, log, flow=args.flow)
        bundle = existing
    else:
        regenerated = True
        from importer import wenan

        wenan.bind_to_recipes(incoming, log, flow=True)
        bundle = incoming

    report = validate_bundle(bundle)
    for issue in report.errors:
        log.block("契约校验", issue.where or "-", issue.message)

    # 「卡还没有来源」几乎全是「关卡流程」的发牌没导入，合成表本身管不了这个，合并成一条
    no_source = [i for i in report.warnings if i.code == "card-unreachable"]
    for issue in report.warnings:
        if issue.code == "card-unreachable":
            continue
        log.note("契约校验", issue.where or "-", f"（警告 {issue.code}）{issue.message}")
    if no_source:
        names = "、".join(i.message.split("「")[1].split("」")[0] for i in no_source)
        log.note(
            "契约校验",
            "cards",
            f"{len(no_source)} 张卡目前没有来源（{names}）。这些应该由「关卡流程」的发牌产生；"
            f"flow 导入后这条会自然消失，不是卡表的问题",
        )

    REVIEW_OUT.write_text(log.render(), encoding="utf-8", newline="\n")
    print(f"校对清单 → {REVIEW_OUT}")
    print(f"  阻断 {len(log.by_kind('阻断'))} / 缺口 {len(log.by_kind('缺口'))} / "
          f"推断 {len(log.by_kind('推断'))} / 备注 {len(log.by_kind('备注'))}")
    print(f"  卡 {len(bundle.cards)} / 线索 {len(bundle.clues)} / 问题页 {len(bundle.question_pages)} / "
          f"场景 {len(bundle.scenes)} / 办案人 {len(bundle.detectives)} / 配方 {len(bundle.recipes)}")

    if args.write:
        if CASE_OUT.exists():
            if regenerated:
                print("（已按「关卡流程」表重新生成 flow，并重新挂上剧情/报纸绑定）")
            else:
                print("（已保留现存的流程，并重新挂上剧情/报纸绑定）")
        save_bundle(bundle, CASE_OUT)
        print(f"数据已写入 {CASE_OUT}")
    else:
        print("（干跑。加 --write 才会写 JSON）")
    return 0 if report.ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
