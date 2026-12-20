"""《迷城双探》剧情数据契约 —— 唯一事实来源。

本模块定义两件事：

  1. **数据模型**：一个案件的数据长什么样，分 9 个 JSON 文件落盘
     （见 ``CaseBundle`` 与 ``load_bundle`` / ``save_bundle``）；
  2. **校验**：``validate_bundle`` 给出错误与警告清单。

设计背景见 ``Documents/数据契约.md``。四条硬约定：

  - **字段名 PascalCase**：与 Unity 侧 C# 字段一一对应（由 ``to_pascal`` 自动生成），
    JSON 里出现的键就是 C# 字段名，不做二次映射。
  - **枚举一律字符串**：C# 侧用 Newtonsoft 读取，不依赖数字枚举。
  - **``extra="forbid"``**：JSON 里出现模型没定义的键直接报错，
    强制「Python 模型」与「C# 模型」同步，而不是静默丢字段。
  - **列表永远输出 ``[]``**，可空标量输出 ``null``：让 diff 干净、让 C# 不用判 null 数组。

数据分两层（这是新版与 2D 版最重要的区别）：

  - **组合层** ``Recipe``：玩家自由组合 → 产出线索/卡/flag。纯数据，无时序。
  - **导演层** ``Flow``：阶段/结局节点 + 门控条件 → 换场景、播剧情、出报纸、加减问题页。

一条配方**不允许**直接换场景或出报纸；一切主线时序由 ``Flow`` 调度。
"""

from __future__ import annotations

import json
import types
from dataclasses import dataclass, field
from enum import Enum
from pathlib import Path
from typing import Any, Iterable, TypeVar, Union, get_args, get_origin

from pydantic import BaseModel, ConfigDict, Field, model_validator
from pydantic.alias_generators import to_pascal

# ---------------------------------------------------------------------------
# 基础
# ---------------------------------------------------------------------------


class Contract(BaseModel):
    """所有模型的基类：统一别名、严格字段、赋值即校验。"""

    model_config = ConfigDict(
        alias_generator=to_pascal,
        populate_by_name=True,
        extra="forbid",
        validate_assignment=True,
        str_strip_whitespace=False,
    )


T = TypeVar("T", bound=Contract)


# ---------------------------------------------------------------------------
# 枚举
# ---------------------------------------------------------------------------


class CardCategory(str, Enum):
    """卡牌类别。表现层按类别取边框样式。"""

    Location = "Location"
    Item = "Item"
    Person = "Person"


class ActionKind(str, Enum):
    """三种基本行动。行动不是卡牌，是玩家对某张卡施加的行为。"""

    Investigate = "Investigate"
    Talk = "Talk"
    Go = "Go"


class GateKind(str, Enum):
    """门控条件的类型集合。故意保持小而固定：可视化工具才能穷举渲染。"""

    QuestionPageCompleted = "QuestionPageCompleted"
    FlagSet = "FlagSet"
    ClueRecorded = "ClueRecorded"
    #: 这张卡此刻在桌上
    CardOnDesk = "CardOnDesk"
    #: 玩家查看过这张卡（点开正面看过说明）——「打开案件档案后」用这个，
    #: 它和「在桌上」是两件事：卡在桌上不等于玩家看过。
    CardInspected = "CardInspected"
    #: 当前在这个场景
    SceneIs = "SceneIs"
    #: **进入过**这个场景（一次性事件）——「从其他场景返回警察局后触发」用这个。
    #: 不能用 SceneIs：开局就在警局，SceneIs(S00) 会立刻成立。
    SceneEntered = "SceneEntered"
    ClueCount = "ClueCount"
    #: 这条配方在**当前流程节点进入之后**成功 Perform 过（空产出配方也算）。
    #: TargetId 是配方 Id（如 R030）。进入新节点时重置，见 play.py / CaseSession。
    RecipePerformed = "RecipePerformed"


class FlowNodeKind(str, Enum):
    Stage = "Stage"
    Ending = "Ending"


class CaseStage(str, Enum):
    """案件一的阶段。控制剧情推进口与配方是否可用。

    由 ``FlowNode.case_stage`` 在进入节点时切换：VN01 播放前 = Stage1，
    播放后 = Stage2，结案 = None。成员名用 ``NONE`` 是因为 Python 不能用
    ``None`` 作标识符；**落盘的字符串值与 C# 的 ``CaseStage.None`` 一致**。
    """

    NONE = "None"
    Stage1 = "Stage1"
    Stage2 = "Stage2"
    Stage3 = "Stage3"


# ---------------------------------------------------------------------------
# 节点表：卡 / 线索 / 问题页 / 场景 / 办案人 / 剧情 / 报纸
# ---------------------------------------------------------------------------


class Card(Contract):
    """卡牌。**卡名只在这里定义一次**，其它表要用名字就按 Id 查这张表。"""

    id: str
    display_name: str
    category: CardCategory
    art_key: str = ""
    description: str = ""
    #: 翻开这张卡时自动记入笔记本的线索（卡牌本身就是线索时使用）
    clue_id: str | None = None
    #: 跨场景：换场景后这张卡仍留在桌上（设定集「跨场景」列）
    cross_scene: bool = False


class Clue(Contract):
    """线索。

    **不存来源**。线索的来源 = 产出它的那条配方，而配方本身就完整记录了
    「谁（办案人）+ 对什么（主卡）+ 带什么（附加卡）」。要查来源用
    :func:`sources_of_clue`，不要在这里再存一份。
    """

    id: str
    text: str
    keywords: list[str] = Field(default_factory=list)


class QuestionSlot(Contract):
    id: str
    label: str = ""
    hint: str = ""
    #: 正确卡牌 / 正确线索（都可多解）
    accepted_card_ids: list[str] = Field(default_factory=list)
    accepted_clue_ids: list[str] = Field(default_factory=list)
    accept_any_card: bool = False
    accept_any_clue: bool = False
    #: 进入页面时自动填入，玩家无需操作（例如 Q05 的两个死者格）
    auto_filled_card_id: str | None = None
    #: 答对后划掉（Q03「仇杀？」「劫财？」），只影响渲染
    strike_through_when_correct: bool = False


class QuestionPage(Contract):
    id: str
    title: str
    description: str = ""
    background_art_key: str = ""
    #: 收齐这些线索才允许完成本页
    required_clue_ids: list[str] = Field(default_factory=list)
    #: 或者：线索数量达到 N 条（Q04「线索 0/7」），0 = 不按数量要求
    required_clue_count: int = 0
    slots: list[QuestionSlot] = Field(default_factory=list)
    #: 本页填满时播放的剧情段。源表里写成「这三个都填好后，播放效果，自动写出…」
    completed_dialogue_id: str | None = None


class Scene(Contract):
    """场景的**扩展数据**。显示名和说明都在 Cards 里，这里只放场景独有的东西。"""

    id: str
    background_art_key: str = ""


class Detective(Contract):
    """办案人的**扩展数据**。显示名和说明都在 Cards 里，这里只放立绘。"""

    id: str
    portrait_art_key: str = ""
    portrait_smile_key: str = ""
    portrait_question_key: str = ""


class DialogueKind(str, Enum):
    """剧情里的一步可以是台词，也可以是演出指令。"""

    #: 普通台词（有说话人、左右立绘）
    Line = "Line"
    #: 黑底字幕：「纯黑底，显示文本：1895年10月 英国…」
    BlackScreen = "BlackScreen"
    #: 显示一张插图：「打开的信件」「两张尸体照片」
    Image = "Image"
    #: 切场景：「场景切换，监牢」
    SceneChange = "SceneChange"


class DialogueImageLayout(Contract):
    """视觉小说中一张图片相对默认位置的布局。

    x/y 是画布像素偏移（1920x1080 参考分辨率，向右/向上为正），
    scale 是相对默认显示大小的倍率，flip_x 表示水平翻转。
    """

    x: float = 0.0
    y: float = 0.0
    scale: float = Field(default=1.0, gt=0.05, le=10.0)
    flip_x: bool = False


class DialogueLine(Contract):
    kind: DialogueKind = DialogueKind.Line
    left_art_key: str = ""
    right_art_key: str = ""
    left_dimmed: bool = False
    right_dimmed: bool = False
    #: 显示名：「莫里森」「旁白」「信件文本」
    speaker: str = ""
    text: str = ""
    #: 这一步同时显示的插图（源表「配图」列，和台词同行时用）
    image_art_key: str = ""
    #: 视觉小说编辑器里的图片布局；None 表示沿用 Unity 里的默认位置/大小
    left_layout: DialogueImageLayout | None = None
    right_layout: DialogueImageLayout | None = None
    image_layout: DialogueImageLayout | None = None


class DialogueScript(Contract):
    id: str
    title: str = ""
    lines: list[DialogueLine] = Field(default_factory=list)


class VisualNovelImageProfile(Contract):
    """同一张图片在所有视觉小说帧里共用的显示调整。

    crop_* 是裁剪框相对原图四条边的偏移（0~1）：正数表示裁掉该边，
    负数（最低 -2.0）表示向该侧外扩透明空位。左右和、上下和仍须小于 1。
    anchor_x/y 是画布像素偏移，与单帧布局的 x/y 相加；scale 会与单帧 scale 相乘。
    这些设置只作用于视觉小说，不会影响卡牌、桌面常驻立绘等其它显示。
    """

    art_key: str
    crop_left: float = Field(default=0.0, ge=-2.0, lt=1.0)
    crop_top: float = Field(default=0.0, ge=-2.0, lt=1.0)
    crop_right: float = Field(default=0.0, ge=-2.0, lt=1.0)
    crop_bottom: float = Field(default=0.0, ge=-2.0, lt=1.0)
    anchor_x: float = 0.0
    anchor_y: float = 0.0
    scale: float = Field(default=1.0, gt=0.05, le=10.0)

    @model_validator(mode="after")
    def _validate_crop(self) -> VisualNovelImageProfile:
        if self.crop_left + self.crop_right >= 1.0:
            raise ValueError("左右裁剪之和必须小于 100%")
        if self.crop_top + self.crop_bottom >= 1.0:
            raise ValueError("上下裁剪之和必须小于 100%")
        return self

    def is_default(self) -> bool:
        return (
            self.crop_left == 0.0
            and self.crop_top == 0.0
            and self.crop_right == 0.0
            and self.crop_bottom == 0.0
            and self.anchor_x == 0.0
            and self.anchor_y == 0.0
            and self.scale == 1.0
        )


class DialogueBoxAlignment(str, Enum):
    """对话框在屏幕上的水平位置。"""

    Left = "Left"
    Center = "Center"
    Right = "Right"


class DialogueBoxStyle(Contract):
    """视觉小说对话框的全局外观。

    默认值就是游戏原有 prefab 的样式：1920×1440、底部对齐屏幕底边、
    居中、不透明度 1，底图用 prefab 自带的暗色渐变。
    所有尺寸都用 1920×1080 参考画布的像素。
    """

    width: float = Field(default=1920.0, ge=200.0, le=2560.0)
    height: float = Field(default=1440.0, ge=120.0, le=1800.0)
    opacity: float = Field(default=1.0, ge=0.0, le=1.0)
    background_art_key: str = ""
    alignment: DialogueBoxAlignment = DialogueBoxAlignment.Center

    def is_default(self) -> bool:
        return (
            self.width == 1920.0
            and self.height == 1440.0
            and self.opacity == 1.0
            and self.background_art_key == ""
            and self.alignment is DialogueBoxAlignment.Center
        )


class NewspaperSection(Contract):
    """报纸里的一段。unlock_clue_id 为空表示一开始就能看，
    否则要拿到这条线索才显示（没拿到时用污渍遮住）。"""
    text: str
    unlock_clue_id: str | None = None


class Newspaper(Contract):
    id: str
    title: str
    body: str
    sections: list[NewspaperSection] = Field(default_factory=list)


# ---------------------------------------------------------------------------
# 组合层：配方（图上的边）
# ---------------------------------------------------------------------------


class Recipe(Contract):
    """一次「卡牌(+附加卡) + 行动」能产生什么。

    注意这里**没有** ``OutputSceneId`` / ``OutputNewspaperId`` / 主线 ``StoryNodeId``：
    换场景、出报纸、进行主线剧情都由 ``FlowNode`` 调度。
    ``show_dialogue_ids`` 只用于「点了就立刻播一段短对白」的即时反馈，可以串多段。
    """

    id: str
    #: 人读备注，通常抄自设定集「合成表」那一行
    note: str = ""
    action: ActionKind

    #: 行动对象：精确卡 ID；为空 = 任意卡
    primary_card_id: str | None = None

    #: 附加卡槽。数量即操作 UI 的卡槽数，提交的卡必须与此集合完全一致（不多不少）
    required_context_card_ids: list[str] = Field(default_factory=list)
    #: 前置 flag
    required_flags: list[str] = Field(default_factory=list)
    #: 必须由这个办案人执行；空 = 谁都能办
    required_detective_id: str | None = None
    #: 只在这个场景可用；空 = 任意场景
    required_scene_id: str | None = None
    #: 只在这个阶段可用；None = 永远不可用（「空等于无法使用」，导入时必须填）
    required_case_stage: CaseStage = CaseStage.NONE

    output_clue_ids: list[str] = Field(default_factory=list)
    output_card_ids: list[str] = Field(default_factory=list)
    set_flags: list[str] = Field(default_factory=list)
    #: 命中后切换到的场景（「前往」类配方）。主线阶段推进仍由 Flow 管，这里只表达玩家自己的移动。
    output_scene_id: str | None = None
    #: 命中后解锁的问题页（设定集「合成表」产出列里出现的 Q 编号）
    output_question_page_ids: list[str] = Field(default_factory=list)
    #: 命中后触发的报纸
    output_newspaper_id: str | None = None
    #: 即时演出（短对白）。一条配方可以串多段——「打开档案」就先播两句旁白。
    show_dialogue_ids: list[str] = Field(default_factory=list)

    #: 执行后从桌上移除的卡（主卡或附加卡都行）。
    #: 第一章只有「文件夹」类卡会被消耗：调查完 I00/I01/I02 后它们变成里面的资料。
    consumed_card_ids: list[str] = Field(default_factory=list)

    consume_context_cards: bool = False
    time_cost: int = 1

    @property
    def specificity(self) -> int:
        """多个配方同时命中时取最具体的那个。与 2D 版算法一致。

        标签匹配已经删掉了，现在只剩「精确卡 ID > 通配」和附加卡 / flag 数量。
        """
        score = 4 if self.primary_card_id else 0
        score += min(len(self.required_context_card_ids), 3)
        score += min(len(self.required_flags), 3)
        return score

    @property
    def context_slot_count(self) -> int:
        return len(self.required_context_card_ids)


# ---------------------------------------------------------------------------
# 导演层：门控 + 流程节点
# ---------------------------------------------------------------------------


class Gate(Contract):
    """一个门控条件。扁平结构（Kind + TargetId），因为 C# 侧不支持多态反序列化。"""

    kind: GateKind
    #: 目标 ID / flag 名；``ClueCount`` 时留空
    target_id: str = ""
    #: 数量，仅 ``ClueCount`` 使用
    count: int = 1


class FlowNode(Contract):
    """一个流程节点。进入时执行效果，满足 ``completed_gate`` 后走 ``next_node_id``。"""

    id: str
    kind: FlowNodeKind = FlowNodeKind.Stage
    #: 进入本节点后案件的阶段；None = 清掉阶段（结案后）
    case_stage: CaseStage = CaseStage.NONE
    display_name: str = ""

    #: 进入前提（全部满足）
    enter_gates: list[Gate] = Field(default_factory=list)

    # 进入效果 ---------------------------------------------------------------
    switch_to_scene_id: str | None = None
    clear_cards: bool = False
    #: 进入节点时，**在 GrantCardIds 之前**移除所有 Category != Person 的卡
    #: （Location/Item，已收起的旧卡与占位卡也算），保留人物卡；随后才发牌，
    #: 所以本节点新发的 I12/I13 不会被误删。C# 对应 FlowNodeData.RemoveNonPersonCards。
    remove_non_person_cards: bool = False
    #: 进入节点时移除所有已收起的卡（别的场景拿到的非跨场景卡），在 GrantCardIds 之前执行。
    #: C# 对应 FlowNodeData.RemoveParkedCards。ST3 回警局时用来清掉教堂现场卡（I11 等）。
    remove_parked_cards: bool = False
    grant_card_ids: list[str] = Field(default_factory=list)
    #: 进入节点时先记下 GrantCardIds，等 EnterDialogueId 对白播完后再发（C# 用
    #: CaseSession.ReleaseDeferredCardGrants() 释放）。当前 ST2 使用；无界面的
    #: play.py 把对白视为立刻播完，所以会在同一次 enter_node 里、对白记录之后发牌。
    grant_cards_after_enter_dialogue: bool = False
    add_question_page_ids: list[str] = Field(default_factory=list)
    #: True = AddQuestionPageIds 按给定顺序插到问题本最前面（第一页即 Primary），
    #: 而不是追加到末尾。C# 对应 FlowNodeData.AddQuestionPagesToFront。
    add_question_pages_to_front: bool = False
    remove_question_page_ids: list[str] = Field(default_factory=list)
    set_flags: list[str] = Field(default_factory=list)
    enter_dialogue_id: str | None = None
    enter_newspaper_id: str | None = None

    # 推进条件 ---------------------------------------------------------------
    completed_gate: Gate | None = None
    completed_dialogue_id: str | None = None
    completed_newspaper_id: str | None = None
    #: 空 = 终局节点（Ending），靠结案页判定
    next_node_id: str | None = None


class Flow(Contract):
    start_node_id: str
    nodes: list[FlowNode] = Field(default_factory=list)


# ---------------------------------------------------------------------------
# 案件元数据 + 聚合
# ---------------------------------------------------------------------------


class CaseMeta(Contract):
    id: str
    title: str
    summary: str = ""
    #: 数据契约版本。模型有不兼容变更时 +1，并写迁移说明。
    schema_version: int = 1
    #: 行动预算；-1 = 不限时
    time_budget: int = -1
    start_scene_id: str | None = None
    starting_detective_id: str | None = None
    starting_card_ids: list[str] = Field(default_factory=list)
    final_question_page_id: str | None = None
    opening_dialogue_id: str | None = None
    closing_dialogue_id: str | None = None
    #: 视觉小说里按图片 ArtKey 生效的全局裁剪 / 锚点 / 缩放
    visual_novel_images: list[VisualNovelImageProfile] = Field(default_factory=list)
    #: 视觉小说对话框全局样式；默认值等于游戏原 prefab 样式
    dialogue_box: DialogueBoxStyle = Field(default_factory=DialogueBoxStyle)


class CaseBundle(Contract):
    """一个案件的全部数据。工具内部用它，落盘时拆成 9 个文件。"""

    meta: CaseMeta
    cards: list[Card] = Field(default_factory=list)
    clues: list[Clue] = Field(default_factory=list)
    question_pages: list[QuestionPage] = Field(default_factory=list)
    scenes: list[Scene] = Field(default_factory=list)
    detectives: list[Detective] = Field(default_factory=list)
    dialogues: list[DialogueScript] = Field(default_factory=list)
    newspapers: list[Newspaper] = Field(default_factory=list)
    recipes: list[Recipe] = Field(default_factory=list)
    flow: Flow


def sources_of_clue(bundle: CaseBundle, clue_id: str) -> list[Recipe]:
    """这条线索由哪些配方产出。

    线索不存来源——来源就是配方。多数线索只有一条配方，但有些（例如「塞德里克
    说他没有多余的衣服」）莫里森问和雪莉带着血衣问是两条不同的配方，都会产出它。
    """
    return [recipe for recipe in bundle.recipes if clue_id in recipe.output_clue_ids]


def flow_is_placeholder(bundle: CaseBundle) -> bool:
    """流程里没有任何阶段配发牌/换场景，说明还是占位骨架。"""
    return not any(
        node.grant_card_ids or node.switch_to_scene_id for node in bundle.flow.nodes
    )


# ---------------------------------------------------------------------------
# 读写：一个案件 = 一个目录 + 9 个 JSON
# ---------------------------------------------------------------------------

#: 文件名 → CaseBundle 字段名
FILE_MAP: dict[str, str] = {
    "case.json": "meta",
    "cards.json": "cards",
    "clues.json": "clues",
    "questionPages.json": "question_pages",
    "scenes.json": "scenes",
    "detectives.json": "detectives",
    "dialogues.json": "dialogues",
    "newspapers.json": "newspapers",
    "recipes.json": "recipes",
    "flow.json": "flow",
}

#: 单对象文件（其余是列表）
SINGLE_FILES = {"case.json", "flow.json"}


def _read_json(path: Path) -> object:
    return json.loads(path.read_text(encoding="utf-8"))


def _dump_json(data: object, path: Path) -> None:
    # newline="\n" 保证 Windows 上也是 LF，避免和仓库里其它文件混用行尾
    path.write_text(
        json.dumps(data, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
        newline="\n",
    )


def load_bundle(case_dir: Path | str, lenient: bool = False) -> CaseBundle:
    """从一个案件目录读入全部数据。

    ``lenient=True``：把模型不认识的键丢掉再校验，用于读**旧版本**数据
    （模型删过字段之后，用严格模式会直接拒绝加载）。
    """
    case_dir = Path(case_dir)
    payload: dict[str, object] = {}
    for filename, attr in FILE_MAP.items():
        path = case_dir / filename
        if not path.exists():
            raise FileNotFoundError(f"缺少数据文件：{path}")
        data = _read_json(path)
        if lenient:
            annotation = CaseBundle.model_fields[attr].annotation
            data = _prune(annotation, data)
        payload[attr] = data
    return CaseBundle.model_validate(payload)


def _prune(annotation: Any, value: Any) -> Any:
    """按类型注解递归删掉模型没定义的键。"""
    if value is None:
        return None

    origin = get_origin(annotation)
    args = get_args(annotation)

    if origin is list:
        inner = args[0] if args else Any
        return [_prune(inner, item) for item in value]

    # X | None 这种联合类型（typing.Union 或 PEP 604 的 UnionType）
    if origin is Union or origin is types.UnionType:
        non_none = [a for a in args if a is not type(None)]
        return _prune(non_none[0], value) if non_none else value

    if isinstance(annotation, type) and issubclass(annotation, Contract):
        if not isinstance(value, dict):
            return value
        fields = {
            to_pascal(name): info.annotation
            for name, info in annotation.model_fields.items()
        }
        return {
            key: _prune(fields[key], item) for key, item in value.items() if key in fields
        }

    return value


def _dialogue_layout_payload(layout: DialogueImageLayout | None) -> dict[str, object] | None:
    if layout is None or layout == DialogueImageLayout():
        return None
    return layout.model_dump(mode="json", by_alias=True)


def _dialogues_payload(bundle: CaseBundle) -> list[object]:
    """对白里默认/未设置的布局不落盘，保持已有 JSON 文件干净。"""
    items: list[object] = []
    for script in bundle.dialogues:
        script_data = script.model_dump(mode="json", by_alias=True)
        lines: list[dict[str, object]] = []
        for line in script.lines:
            line_data = line.model_dump(mode="json", by_alias=True)
            for key, field_name in (
                ("LeftLayout", "left_layout"),
                ("RightLayout", "right_layout"),
                ("ImageLayout", "image_layout"),
            ):
                if _dialogue_layout_payload(getattr(line, field_name)) is None:
                    line_data.pop(key, None)
            lines.append(line_data)
        script_data["Lines"] = lines
        items.append(script_data)
    return items


def save_dialogues(bundle: CaseBundle, case_dir: Path | str) -> None:
    """只写 dialogues.json，供视觉小说编辑器保存，避免覆盖其它窗口的未保存修改。"""
    case_dir = Path(case_dir)
    case_dir.mkdir(parents=True, exist_ok=True)
    _dump_json(_dialogues_payload(bundle), case_dir / "dialogues.json")


def save_visual_novel_images(bundle: CaseBundle, case_dir: Path | str) -> None:
    """只合并写 case.json 的 VisualNovelImages，保留磁盘上其它字段。

    没有全局调整时删掉这个键，保持 case.json 干净；游戏侧缺省即为空列表。
    """
    case_dir = Path(case_dir)
    case_dir.mkdir(parents=True, exist_ok=True)
    path = case_dir / "case.json"
    data: dict[str, object] = {}
    if path.exists():
        loaded = json.loads(path.read_text(encoding="utf-8"))
        if isinstance(loaded, dict):
            data = loaded
    profiles = bundle.meta.visual_novel_images
    if profiles:
        data["VisualNovelImages"] = [
            profile.model_dump(mode="json", by_alias=True) for profile in profiles
        ]
    else:
        data.pop("VisualNovelImages", None)
    _dump_json(data, path)


def save_dialogue_box(bundle: CaseBundle, case_dir: Path | str) -> None:
    """只合并写 case.json 的 DialogueBox，保留磁盘上其它字段。

    默认样式不落盘（游戏侧缺省即原 prefab 样式），避免污染 case.json。
    """
    case_dir = Path(case_dir)
    case_dir.mkdir(parents=True, exist_ok=True)
    path = case_dir / "case.json"
    data: dict[str, object] = {}
    if path.exists():
        loaded = json.loads(path.read_text(encoding="utf-8"))
        if isinstance(loaded, dict):
            data = loaded
    style = bundle.meta.dialogue_box
    if style.is_default():
        data.pop("DialogueBox", None)
    else:
        data["DialogueBox"] = style.model_dump(mode="json", by_alias=True)
    _dump_json(data, path)


def save_visual_novel(bundle: CaseBundle, case_dir: Path | str) -> None:
    """视觉小说窗口保存：对白、图片全局配置、对话框样式分开合并，避免覆盖其它工具字段。"""
    save_dialogues(bundle, case_dir)
    save_visual_novel_images(bundle, case_dir)
    save_dialogue_box(bundle, case_dir)


def _case_meta_payload(meta: CaseMeta) -> dict[str, object]:
    """case.json 写入：默认对话框样式不落盘，保持旧文件干净。"""
    data = meta.model_dump(mode="json", by_alias=True)
    if meta.dialogue_box.is_default():
        data.pop("DialogueBox", None)
    return data


def save_bundle(bundle: CaseBundle, case_dir: Path | str) -> None:
    """把案件数据按 FILE_MAP 中的文件写出（会覆盖）。"""
    case_dir = Path(case_dir)
    case_dir.mkdir(parents=True, exist_ok=True)
    for filename, attr in FILE_MAP.items():
        value = getattr(bundle, attr)
        if attr == "dialogues":
            data: object = _dialogues_payload(bundle)
        elif attr == "meta":
            data = _case_meta_payload(bundle.meta)
        elif isinstance(value, list):
            data = [item.model_dump(mode="json", by_alias=True) for item in value]
        else:
            data = value.model_dump(mode="json", by_alias=True)
        _dump_json(data, case_dir / filename)


# ---------------------------------------------------------------------------
# 校验
# ---------------------------------------------------------------------------


class Severity(str, Enum):
    Error = "error"
    Warning = "warning"


@dataclass
class Issue:
    severity: Severity
    code: str
    message: str
    where: str = ""

    def __str__(self) -> str:
        tag = "错误" if self.severity is Severity.Error else "警告"
        loc = f" [{self.where}]" if self.where else ""
        return f"{tag} {self.code}{loc}: {self.message}"


@dataclass
class Report:
    issues: list[Issue] = field(default_factory=list)

    @property
    def errors(self) -> list[Issue]:
        return [i for i in self.issues if i.severity is Severity.Error]

    @property
    def warnings(self) -> list[Issue]:
        return [i for i in self.issues if i.severity is Severity.Warning]

    @property
    def ok(self) -> bool:
        return not self.errors

    def add_error(self, code: str, message: str, where: str = "") -> None:
        self.issues.append(Issue(Severity.Error, code, message, where))

    def add_warning(self, code: str, message: str, where: str = "") -> None:
        self.issues.append(Issue(Severity.Warning, code, message, where))


#: ID 格式（数据契约 §3.5）
ID_RULES: dict[str, str] = {
    # 卡牌覆盖地点卡(S)、物品卡(I)、人物卡(MP/SP/P)：设定集里这三类共用「人物/物品/地点」前缀。
    # 允许 \d{2}ST\d+ 后缀，用于需要按阶段拆分卡牌 ID 的场合。
    "card": r"^(?:I|S|MP|SP|P)\d{2}(?:ST\d+)?$",
    "clue": r"^C\d{2}$",
    "question_page": r"^Q\d{2}$",
    "scene": r"^S\d{2}$",
    "detective": r"^MP\d{2}$",
    "dialogue": r"^VN\d{2}$",
    "newspaper": r"^N\d{2}$",
    "node": r"^ST\d+$",
    "recipe": r"^R\d{3}$",
}


def _dupe_check(
    report: Report, items: Iterable[Contract], label: str, id_attr: str = "id"
) -> dict[str, Any]:
    table: dict[str, Any] = {}
    for item in items:
        key = getattr(item, id_attr)
        if key in table:
            report.add_error("duplicate-id", f"{label} 里 ID 重复：{key}", key)
        else:
            table[key] = item
    return table


def _check_id(report: Report, kind: str, value: str, where: str) -> None:
    import re

    pattern = ID_RULES.get(kind)
    if pattern and not re.match(pattern, value):
        report.add_error("id-format", f"ID 格式不符合契约（应为 {pattern}）：{value}", where)


def validate_bundle(bundle: CaseBundle) -> Report:
    """跨表校验：唯一性、引用完整性、门控目标、流程可达性、孤立内容。"""
    report = Report()

    cards = _dupe_check(report, bundle.cards, "cards")
    clues = _dupe_check(report, bundle.clues, "clues")
    pages = _dupe_check(report, bundle.question_pages, "questionPages")
    scenes = _dupe_check(report, bundle.scenes, "scenes")
    detectives = _dupe_check(report, bundle.detectives, "detectives")
    dialogues = _dupe_check(report, bundle.dialogues, "dialogues")
    newspapers = _dupe_check(report, bundle.newspapers, "newspapers")
    recipes = _dupe_check(report, bundle.recipes, "recipes")
    nodes = _dupe_check(report, bundle.flow.nodes, "flow.nodes")

    for card in bundle.cards:
        _check_id(report, "card", card.id, "cards")
    for clue in bundle.clues:
        _check_id(report, "clue", clue.id, "clues")
    for page in bundle.question_pages:
        _check_id(report, "question_page", page.id, "questionPages")
    for scene in bundle.scenes:
        _check_id(report, "scene", scene.id, "scenes")
    for detective in bundle.detectives:
        _check_id(report, "detective", detective.id, "detectives")
    for dialogue in bundle.dialogues:
        _check_id(report, "dialogue", dialogue.id, "dialogues")
    for newspaper in bundle.newspapers:
        _check_id(report, "newspaper", newspaper.id, "newspapers")
    for node in bundle.flow.nodes:
        _check_id(report, "node", node.id, "flow")
    for recipe in bundle.recipes:
        _check_id(report, "recipe", recipe.id, "recipes")

    def need(where: str, ref: str | None, table: dict[str, Any], what: str) -> None:
        if ref and ref not in table:
            report.add_error("missing-ref", f"{what} 引用了不存在的 {ref}", where)

    # --- 配方引用 ---------------------------------------------------------
    for recipe in bundle.recipes:
        where = f"recipe {recipe.id}"
        need(where, recipe.primary_card_id, cards, "primaryCardId")
        need(where, recipe.required_detective_id, detectives, "requiredDetectiveId")
        need(where, recipe.required_scene_id, scenes, "requiredSceneId")
        if recipe.required_case_stage is CaseStage.NONE:
            report.add_error(
                "recipe-stage",
                "配方没有填 RequiredCaseStage，空值等于永远无法使用",
                where,
            )
        for dialogue_id in recipe.show_dialogue_ids:
            need(where, dialogue_id, dialogues, "showDialogueIds")
        need(where, recipe.output_scene_id, scenes, "outputSceneId")
        need(where, recipe.output_newspaper_id, newspapers, "outputNewspaperId")
        for page_id in recipe.output_question_page_ids:
            need(where, page_id, pages, "outputQuestionPageIds")
        for card_id in recipe.required_context_card_ids:
            need(where, card_id, cards, "requiredContextCardIds")
        for card_id in recipe.output_card_ids:
            need(where, card_id, cards, "outputCardIds")
        for clue_id in recipe.output_clue_ids:
            need(where, clue_id, clues, "outputClueIds")
        if len(set(recipe.required_context_card_ids)) != len(recipe.required_context_card_ids):
            report.add_error("recipe-dup-context", "附加卡里有重复 ID", where)

    # --- 卡牌 / 线索 / 问题页引用 ------------------------------------------
    for card in bundle.cards:
        need(f"card {card.id}", card.clue_id, clues, "clueId")

    for page in bundle.question_pages:
        where = f"page {page.id}"
        for clue_id in page.required_clue_ids:
            need(where, clue_id, clues, "requiredClueIds")
        need(where, page.completed_dialogue_id, dialogues, "completedDialogueId")
        for slot in page.slots:
            for card_id in slot.accepted_card_ids:
                need(f"{where} slot {slot.id}", card_id, cards, "acceptedCardIds")
            for clue_id in slot.accepted_clue_ids:
                need(f"{where} slot {slot.id}", clue_id, clues, "acceptedClueIds")
            need(f"{where} slot {slot.id}", slot.auto_filled_card_id, cards, "autoFilledCardId")

    # --- 元数据引用 -------------------------------------------------------
    need("case", bundle.meta.start_scene_id, scenes, "startSceneId")
    need("case", bundle.meta.starting_detective_id, detectives, "startingDetectiveId")
    need("case", bundle.meta.final_question_page_id, pages, "finalQuestionPageId")
    need("case", bundle.meta.opening_dialogue_id, dialogues, "openingDialogueId")
    need("case", bundle.meta.closing_dialogue_id, dialogues, "closingDialogueId")
    for card_id in bundle.meta.starting_card_ids:
        need("case", card_id, cards, "startingCardIds")

    # --- 门控 -------------------------------------------------------------
    gate_targets: dict[GateKind, tuple[str, dict[str, Any]]] = {
        GateKind.QuestionPageCompleted: ("问题页", pages),
        GateKind.ClueRecorded: ("线索", clues),
        GateKind.CardOnDesk: ("卡牌", cards),
        GateKind.CardInspected: ("卡牌", cards),
        GateKind.SceneIs: ("场景", scenes),
        GateKind.SceneEntered: ("场景", scenes),
        GateKind.RecipePerformed: ("配方", recipes),
    }
    # 先把所有「设置 flag」的地方收集齐，再检查门控是否在等一个永远不来的 flag
    flag_setters: set[str] = set()
    for recipe in bundle.recipes:
        flag_setters.update(recipe.set_flags)
    for node in bundle.flow.nodes:
        flag_setters.update(node.set_flags)

    gate_flag_targets: list[str] = []

    def check_gate(gate: Gate | None, where: str) -> None:
        if gate is None:
            return
        if gate.kind is GateKind.ClueCount:
            if gate.target_id:
                report.add_error("gate-target", "ClueCount 门控不应填 TargetId", where)
            if gate.count < 1:
                report.add_error("gate-count", "ClueCount 门控的 Count 必须 ≥ 1", where)
            return
        if not gate.target_id:
            report.add_error("gate-target", f"{gate.kind.value} 门控缺少 TargetId", where)
            return
        if gate.kind is GateKind.FlagSet:
            gate_flag_targets.append(gate.target_id)
            return
        label, table = gate_targets[gate.kind]
        if gate.target_id not in table:
            report.add_error("gate-target", f"{gate.kind.value} 门控指向不存在的{label}：{gate.target_id}", where)

    for node in bundle.flow.nodes:
        where = f"node {node.id}"
        for gate in node.enter_gates:
            check_gate(gate, where)
        check_gate(node.completed_gate, where)
        need(where, node.switch_to_scene_id, scenes, "switchToSceneId")
        need(where, node.enter_dialogue_id, dialogues, "enterDialogueId")
        need(where, node.enter_newspaper_id, newspapers, "enterNewspaperId")
        need(where, node.completed_dialogue_id, dialogues, "completedDialogueId")
        need(where, node.completed_newspaper_id, newspapers, "completedNewspaperId")
        need(where, node.next_node_id, nodes, "nextNodeId")
        for card_id in node.grant_card_ids:
            need(where, card_id, cards, "grantCardIds")
        for page_id in node.add_question_page_ids:
            need(where, page_id, pages, "addQuestionPageIds")
        for page_id in node.remove_question_page_ids:
            need(where, page_id, pages, "removeQuestionPageIds")
        # 扩展字段的兼容性：只报警告，不阻断旧数据/新流程（旧 JSON 缺省 false 即为合法）
        if node.add_question_pages_to_front and not node.add_question_page_ids:
            report.add_warning(
                "add-front-without-pages",
                "AddQuestionPagesToFront=true 但 AddQuestionPageIds 为空，这个标记不会产生任何效果",
                where,
            )
        if node.remove_non_person_cards and node.clear_cards:
            report.add_warning(
                "remove-non-person-redundant",
                "ClearCards 已经清空全部手牌，RemoveNonPersonCards 不会产生额外效果",
                where,
            )

    # FlagSet 引用的 flag 必须真的有人设置
    for flag_name in gate_flag_targets:
        if flag_name not in flag_setters:
            report.add_warning("dangling-flag", f"门控等待 flag「{flag_name}」，但没有任何配方或节点会设置它", "flow")

    # --- 流程图可达性 -----------------------------------------------------
    if bundle.flow.start_node_id not in nodes:
        report.add_error("flow-start", f"startNodeId 指向不存在的节点：{bundle.flow.start_node_id}", "flow")
    else:
        visited: set[str] = set()
        cursor: str | None = bundle.flow.start_node_id
        reached_ending = False
        while cursor and cursor in nodes:
            if cursor in visited:
                report.add_error("flow-cycle", f"流程出现环：{cursor}", "flow")
                break
            visited.add(cursor)
            node = nodes[cursor]
            if node.kind is FlowNodeKind.Ending or not node.next_node_id:
                reached_ending = True
                break
            cursor = node.next_node_id
        if not reached_ending:
            report.add_error("flow-deadend", "从 startNodeId 走不到任何终局节点", "flow")
        for node in bundle.flow.nodes:
            if node.id not in visited:
                report.add_warning("flow-unreachable", f"节点 {node.id} 从起点不可达", "flow")
            if node.kind is not FlowNodeKind.Ending and not node.next_node_id:
                report.add_warning(
                    "stage-without-next",
                    f"阶段节点 {node.id} 没配 nextNodeId，会被当作终局（若是有意为之，请把 Kind 设为 Ending）",
                    "flow",
                )

    # --- 孤立内容（警告，不阻断） -----------------------------------------
    produced_cards: set[str] = set(bundle.meta.starting_card_ids)
    produced_clues: set[str] = {c.clue_id for c in bundle.cards if c.clue_id}
    for recipe in bundle.recipes:
        produced_cards.update(recipe.output_card_ids)
        produced_clues.update(recipe.output_clue_ids)
    for node in bundle.flow.nodes:
        produced_cards.update(node.grant_card_ids)
    # 问题页「自动填入」的卡不需要在桌上（Q05 的两个死者格就是自动填 P04/P05）
    for page in bundle.question_pages:
        for slot in page.slots:
            if slot.auto_filled_card_id:
                produced_cards.add(slot.auto_filled_card_id)

    for card in bundle.cards:
        if card.id not in produced_cards and card.category is not CardCategory.Location:
            report.add_warning(
                "card-unreachable",
                f"卡牌 {card.id}「{card.display_name}」永远不会出现在桌上（不在开局手牌、发牌、配方产出里）",
                "cards",
            )

    for clue in bundle.clues:
        if clue.id not in produced_clues:
            report.add_warning("clue-orphan", f"线索 {clue.id} 没有任何配方产出", "clues")

    used_dialogues: set[str | None] = {
        bundle.meta.opening_dialogue_id,
        bundle.meta.closing_dialogue_id,
    }
    used_newspapers: set[str | None] = set()
    for recipe in bundle.recipes:
        used_dialogues.update(recipe.show_dialogue_ids)
        used_newspapers.add(recipe.output_newspaper_id)
    for node in bundle.flow.nodes:
        used_dialogues.update({node.enter_dialogue_id, node.completed_dialogue_id})
        used_newspapers.update({node.enter_newspaper_id, node.completed_newspaper_id})
    for dialogue in bundle.dialogues:
        if dialogue.id not in used_dialogues:
            report.add_warning("dialogue-unused", f"剧情 {dialogue.id} 没有被任何配方或节点引用", "dialogues")
    for newspaper in bundle.newspapers:
        if newspaper.id not in used_newspapers:
            report.add_warning("newspaper-unused", f"报纸 {newspaper.id} 没有被任何节点引用", "newspapers")

    used_pages: set[str] = set()
    if bundle.meta.final_question_page_id:
        used_pages.add(bundle.meta.final_question_page_id)
    for recipe in bundle.recipes:
        used_pages.update(recipe.output_question_page_ids)
    for node in bundle.flow.nodes:
        used_pages.update(node.add_question_page_ids)
    for page in bundle.question_pages:
        if page.id not in used_pages:
            report.add_warning("page-unused", f"问题页 {page.id} 没有被任何阶段添加", "questionPages")

    if not bundle.recipes:
        report.add_warning("no-recipes", "这个案件没有任何配方", "recipes")

    return report


# ---------------------------------------------------------------------------
# 自检
# ---------------------------------------------------------------------------


def _sample_bundle() -> CaseBundle:
    return CaseBundle(
        meta=CaseMeta(
            id="chapter1",
            title="第一章：斯威克的连环杀手",
            summary="样例，仅用于自检",
            start_scene_id="S00",
            starting_detective_id="MP01",
            starting_card_ids=["I00"],
            final_question_page_id="Q01",
        ),
        cards=[
            Card(id="I00", display_name="案件档案", category=CardCategory.Item),
            Card(id="I01", display_name="死者文件一", category=CardCategory.Item),
            Card(id="S00", display_name="警察局", category=CardCategory.Location),
            Card(id="MP01", display_name="莫里森", category=CardCategory.Person),
        ],
        clues=[Clue(id="C01", text="尸体仰面倒在血泊里")],
        question_pages=[
            QuestionPage(
                id="Q01",
                title="珠宝店店主被杀页",
                slots=[QuestionSlot(id="dead", label="死者", accepted_clue_ids=["C01"])],
            )
        ],
        scenes=[Scene(id="S00", background_art_key="bg/police")],
        detectives=[Detective(id="MP01", portrait_art_key="char/mp01_default")],
        dialogues=[
            DialogueScript(
                id="VN01",
                title="开场",
                lines=[DialogueLine(speaker="旁白", text="1894 年 9 月，英国 斯威克东区警长办公室。")],
            )
        ],
        newspapers=[Newspaper(id="N01", title="斯威克的连环杀手", body="……")],
        recipes=[
            Recipe(
                id="R001",
                note="打开案件档案",
                action=ActionKind.Investigate,
                primary_card_id="I00",
                required_case_stage=CaseStage.Stage1,
                output_card_ids=["I01"],
                output_clue_ids=["C01"],
            )
        ],
        flow=Flow(
            start_node_id="ST1",
            nodes=[
                FlowNode(
                    id="ST1",
                    display_name="第一阶段",
                    case_stage=CaseStage.Stage1,
                    switch_to_scene_id="S00",
                    enter_dialogue_id="VN01",
                    enter_newspaper_id="N01",
                    grant_card_ids=["I00", "MP01"],
                    add_question_page_ids=["Q01"],
                    completed_gate=Gate(kind=GateKind.QuestionPageCompleted, target_id="Q01"),
                    next_node_id="ST2",
                ),
                FlowNode(id="ST2", kind=FlowNodeKind.Ending, display_name="结案"),
            ],
        ),
    )


def _selftest() -> None:
    import tempfile

    bundle = _sample_bundle()
    report = validate_bundle(bundle)
    with tempfile.TemporaryDirectory() as tmp:
        save_bundle(bundle, tmp)
        reloaded = load_bundle(tmp)
    assert reloaded == bundle, "round-trip 不一致"
    dumped = bundle.model_dump(mode="json", by_alias=True)
    assert "StartNodeId" in dumped["Flow"], dumped["Flow"]
    assert "StartNodeId" in dumped["Flow"], list(dumped)
    assert dumped["Recipes"][0]["Action"] == "Investigate"
    assert isinstance(dumped["Recipes"][0]["Action"], str)

    print("round-trip 一致；样例校验：", "通过" if report.ok else "有错误")
    for issue in report.issues:
        print("  ", issue)


if __name__ == "__main__":
    _selftest()
