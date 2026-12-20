"""文案导入器：``Documents/第一章文案.xlsx`` → 对话段 / 报纸。

两个 sheet + 一张报纸表：

- **关卡流程对话**（sheet1）：VN01–VN02（含被合并的 VN03）+ 一段没有脚本 ID 的「案件一的结局」
- **配方合成完成对话**（sheet2）：VN04–VN25，每段 1–8 句
- **报纸新闻**（sheet3）：3 篇，带「出现时机」

表格形状：

    A 脚本ID | B 左侧角色 | C 右侧角色 | D 说话人名字 | E 台词 | F 配图
    VN01     | 第一阶段结束                      ← 段首行：A=ID，B=标题
             | 左侧角色 | 右侧角色 | 说话人名字 | 台词 | 配图   ← 表头行
             | 莫里森   |          | 莫里森Morrison | 都一个月了…… | 游戏桌面
             | 莫里森（暗） | 警员   | 警员 | ……            |
             |          |          |          |              | 纯黑底，显示文本：1895年10月……

三种行：**段首行**、**表头行**（B=左侧角色）、**内容行**。
内容行里 E 有值 = 一句台词；E 空而 F 有值 = 一条演出指令（黑底字幕 / 插图 / 切场景）。
B/C/D 为空时**沿用上一句**（尸检报告连续三行、旁白续句都是这样写的）。

用法::

    python Tools/logic-editor/importer/wenan.py            # 只生成样例文档（干跑）
    python Tools/logic-editor/importer/wenan.py --write    # 同时写出 dialogues / newspapers
"""

from __future__ import annotations

import io
import re
import sys
import xml.etree.ElementTree as ET
import zipfile
from dataclasses import dataclass, field
from pathlib import Path
from typing import TypedDict

_ROOT = Path(__file__).resolve().parents[1]
if str(_ROOT) not in sys.path:
    sys.path.insert(0, str(_ROOT))

PROJECT_ROOT = Path(__file__).resolve().parents[3]
SOURCE_XLSX = PROJECT_ROOT / "Documents" / "第一章文案.xlsx"
SAMPLE_OUT = PROJECT_ROOT / "Documents" / "台词拆解样例.md"
CASE_DIR = PROJECT_ROOT / "Assets" / "Resources" / "Cases" / "Chapter1"

from importer.settei import ReviewLog  # noqa: E402
from schema import (  # noqa: E402
    CaseBundle,
    DialogueKind,
    DialogueLine,
    DialogueScript,
    Newspaper,
    load_bundle,
    save_bundle,
)

NS = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
RID = "{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id"

#: 中文角色名 → 立绘美术键
ROLE_ART = {
    "莫里森": "char/mp01_default",
    "雪莉": "char/mp02_default",
    "塞德里克": "char/p01_default",
    "哈罗德神父": "char/p02_default",
    "警员": "char/sp02_default",
    "舞女": "char/p06_default",
    "沙龙女主人": "char/p07_default",
}
#: GameArt 里确实有立绘的角色
ROLE_ART_READY = {"莫里森", "雪莉", "警员"}

#: 不是角色、没有立绘的说话人
NARRATORS = {"旁白", "信件文本", "尸检报告"}

#: 样例里要完整展示的段
SAMPLE_IDS = {"VN02", "VN08"}
#: 样例里只展示前 N 行的段（VN01 太长）
SAMPLE_LIMITS = {"VN01": 14}


# ---------------------------------------------------------------------------
# 读 xlsx（stdlib，不经 openpyxl：这份文件的样式表会让 openpyxl 报错）
# ---------------------------------------------------------------------------


def _col_index(ref: str) -> int:
    match = re.match(r"[A-Z]+", ref)
    if match is None:
        return 0
    n = 0
    for ch in match.group(0):
        n = n * 26 + (ord(ch) - 64)
    return n - 1


@dataclass
class Row:
    """xlsx 里的一行：非空单元格 + 原始行号（用来回指源表）。"""

    number: int
    cells: dict[int, str]

    def get(self, column: int) -> str:
        return self.cells.get(column, "")


def read_workbook(path: Path) -> dict[str, list[Row]]:
    result: dict[str, list[Row]] = {}
    with zipfile.ZipFile(path) as z:
        shared: list[str] = []
        if "xl/sharedStrings.xml" in z.namelist():
            root = ET.fromstring(z.read("xl/sharedStrings.xml"))
            for si in root.findall(NS + "si"):
                shared.append("".join(t.text or "" for t in si.iter(NS + "t")))

        workbook = ET.fromstring(z.read("xl/workbook.xml"))
        rels = ET.fromstring(z.read("xl/_rels/workbook.xml.rels"))
        rid_to_target = {r.get("Id"): r.get("Target") for r in rels}

        for sheet in workbook.iter(NS + "sheet"):
            name = sheet.get("name")
            target = rid_to_target.get(sheet.get(RID))
            if name is None or target is None:
                continue
            sheet_path = target.lstrip("/") if target.startswith("/") else "xl/" + target
            root = ET.fromstring(z.read(sheet_path))

            rows: list[Row] = []
            for row in root.iter(NS + "row"):
                cells: dict[int, str] = {}
                for cell in row.iter(NS + "c"):
                    ref = cell.get("r")
                    if ref is None:
                        continue
                    kind = cell.get("t")
                    value = cell.find(NS + "v")
                    if kind == "s" and value is not None:
                        index = int(value.text or 0)
                        text = shared[index] if 0 <= index < len(shared) else ""
                    elif kind == "inlineStr":
                        text = "".join(t.text or "" for t in cell.iter(NS + "t"))
                    elif value is not None:
                        text = value.text or ""
                    else:
                        text = ""
                    text = text.strip()
                    if text:
                        cells[_col_index(ref)] = text
                if cells:
                    try:
                        number = int(row.get("r") or "")
                    except ValueError:
                        number = 0
                    rows.append(Row(number, cells))

            result[name] = rows
    return result


# ---------------------------------------------------------------------------
# 拆解
# ---------------------------------------------------------------------------


@dataclass
class Step:
    """一句台词或一条演出指令。"""

    kind: str  # Line / BlackScreen / Image / SceneChange
    left: str = ""
    right: str = ""
    speaker: str = ""
    text: str = ""
    image: str = ""
    source_row: str = ""


@dataclass
class Section:
    id: str
    title: str
    source: str
    steps: list[Step] = field(default_factory=list)


def strip_dim(name: str) -> tuple[str, bool]:
    """「莫里森（暗）」→ ("莫里森", True)。"""
    if not name:
        return "", False
    dimmed = "暗" in name
    clean = re.sub(r"[（(].*?[）)]", "", name).strip()
    return clean, dimmed


def clean_speaker(name: str) -> str:
    """「莫里森Morrison」→ "莫里森"。"""
    match = re.match(r"^([^\x00-\x7F]+)", name)
    return match.group(1).strip() if match else name.strip()


def classify_direction(image: str) -> tuple[str, str, str]:
    """解析「配图」列单独出现时的演出指令。返回 (kind, text, image_key)。"""
    if "显示文本" in image:
        text = image.split("显示文本", 1)[1].lstrip("：: ").strip()
        return "BlackScreen", text, ""
    if "场景切换" in image:
        target = re.sub(r"^.*场景切换[，,:：]?", "", image).strip()
        return "SceneChange", target, ""
    return "Image", "", image


def parse_sections(rows: list[Row], source: str) -> list[Section]:
    sections: list[Section] = []
    current: Section | None = None
    last_left, last_right, last_speaker = "", "", ""

    for index, row in enumerate(rows):
        col_id = row.get(0)
        col_left = row.get(1)
        col_right = row.get(2)
        col_speaker = row.get(3)
        col_text = row.get(4)
        col_image = row.get(5)
        where = f"{source}:R{row.number:03d}"

        if col_id == "脚本ID":  # 表头
            continue
        if col_left == "左侧角色":  # 列名行
            continue

        # 段首行：A 列有脚本 ID
        if col_id:
            last_left, last_right, last_speaker = "", "", ""
            title = "" if col_text else col_left
            current = Section(id=col_id, title=title, source=source)
            sections.append(current)
            if col_text:  # VN03 这种：段首行本身就是台词
                current.steps.append(
                    _line(col_left, col_right, col_speaker, col_text, col_image, where)
                )
                last_left, last_right, last_speaker = col_left, col_right, clean_speaker(col_speaker)
            continue

        # 段首行：A 列为空，B 列是标题，且下一行是列名行
        next_is_header = index + 1 < len(rows) and rows[index + 1].get(1) == "左侧角色"
        if col_left and not col_text and not col_image and next_is_header:
            last_left, last_right, last_speaker = "", "", ""
            current = Section(id="", title=col_left, source=source)
            sections.append(current)
            continue

        if current is None:
            continue

        if col_text:
            current.steps.append(
                _line(col_left or last_left, col_right or last_right,
                      col_speaker or last_speaker, col_text, col_image, where)
            )
            last_left = col_left or last_left
            last_right = col_right or last_right
            last_speaker = clean_speaker(col_speaker) or last_speaker
        elif col_image:
            kind, text, image_key = classify_direction(col_image)
            current.steps.append(Step(kind=kind, text=text, image=image_key, source_row=where))

    return sections


def _line(left: str, right: str, speaker: str, text: str, image: str, where: str) -> Step:
    return Step(kind="Line", left=left, right=right, speaker=clean_speaker(speaker),
                text=text, image=image, source_row=where)


# ---------------------------------------------------------------------------
# 报纸
# ---------------------------------------------------------------------------


@dataclass
class NewspaperDraft:
    id: str
    title: str
    trigger: str
    body: str


def parse_newspapers(rows: list[Row]) -> list[NewspaperDraft]:
    result: list[NewspaperDraft] = []
    for row in rows:
        title_raw = row.get(0)
        if not title_raw or title_raw == "题目":
            continue
        title = title_raw.strip("《》 ")
        trigger = row.get(1)
        body = row.get(2)
        result.append(
            NewspaperDraft(id=f"N{len(result) + 1:02d}", title=title, trigger=trigger, body=body)
        )
    return result


# ---------------------------------------------------------------------------
# 统计与样例
# ---------------------------------------------------------------------------


class Stats(TypedDict):
    sections: int
    lines: int
    directions: int
    direction_kinds: dict[str, int]
    speakers: list[str]
    roles: dict[str, int]
    untitled: list[str]


def summarize(sections: list[Section]) -> Stats:
    lines = [s for sec in sections for s in sec.steps if s.kind == "Line"]
    directions = [s for sec in sections for s in sec.steps if s.kind != "Line"]
    roles: dict[str, int] = {}
    for step in lines:
        for side in (step.left, step.right):
            name, _ = strip_dim(side)
            if name:
                roles[name] = roles.get(name, 0) + 1
    return {
        "sections": len(sections),
        "lines": len(lines),
        "directions": len(directions),
        "direction_kinds": {k: sum(1 for d in directions if d.kind == k) for k in {d.kind for d in directions}},
        "speakers": sorted({s.speaker for s in lines}),
        "roles": dict(sorted(roles.items(), key=lambda kv: -kv[1])),
        "untitled": [sec.title for sec in sections if not sec.id],
    }


def escape(text: str) -> str:
    return text.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n")


def render_section(sec: Section, limit: int | None = None) -> str:
    out = io.StringIO()
    title = sec.title or "（无标题）"
    out.write(f"### {sec.id or '（无脚本 ID）'} · {title}\n\n")
    out.write(f"源表：`{sec.source}`　步数：{len(sec.steps)}"
              + (f"（下面只展示前 {limit} 步）" if limit else "") + "\n\n")

    out.write("| 源行 | 左 | 右 | 说话人 | 台词 | 配图 |\n|---|---|---|---|---|---|\n")
    for step in (sec.steps[:limit] if limit else sec.steps):
        if step.kind == "Line":
            out.write(f"| {step.source_row} | {step.left or '·'} | {step.right or '·'} | "
                      f"{step.speaker or '·'} | {step.text} | {step.image or '·'} |\n")
        else:
            out.write(f"| {step.source_row} | · | · | · | · | **{step.kind}** {step.text or step.image} |\n")

    out.write("\n**拆成 JSON 的样子**（提案，字段名待确认）：\n\n```json\n")
    out.write("{\n")
    out.write(f'  "Id": "{sec.id or "VN??"}",\n')
    out.write(f'  "Title": "{escape(sec.title)}",\n')
    out.write('  "Lines": [\n')
    rendered: list[str] = []
    for step in (sec.steps[:limit] if limit else sec.steps):
        if step.kind == "Line":
            left_name, left_dim = strip_dim(step.left)
            right_name, right_dim = strip_dim(step.right)
            rendered.append(
                "    {\n"
                '      "Kind": "Line",\n'
                f'      "LeftArtKey": "{ROLE_ART.get(left_name, "")}",\n'
                f'      "RightArtKey": "{ROLE_ART.get(right_name, "")}",\n'
                f'      "LeftDimmed": {str(left_dim).lower()},\n'
                f'      "RightDimmed": {str(right_dim).lower()},\n'
                f'      "Speaker": "{escape(step.speaker)}",\n'
                f'      "Text": "{escape(step.text)}",\n'
                f'      "ImageArtKey": "{escape(step.image)}"\n'
                "    }"
            )
        else:
            rendered.append(
                "    {\n"
                f'      "Kind": "{step.kind}",\n'
                f'      "ArtKey": "{escape(step.image)}",\n'
                f'      "Text": "{escape(step.text)}"\n'
                "    }"
            )
    out.write(",\n".join(rendered))
    out.write("\n  ]\n}\n```\n\n")
    return out.getvalue()


def render_sample(sections: list[Section], stats: Stats,
                  newspapers: list[NewspaperDraft]) -> str:
    roles: dict[str, int] = stats["roles"]
    out = io.StringIO()
    out.write("# 台词拆解样例（第一阶段）\n\n")
    out.write("> 由 `Tools/logic-editor/importer/wenan.py` 生成，源表：`Documents/第一章文案.xlsx`。\n")
    out.write("> 这个阶段**没有写任何 JSON 到工程里**，只用来对齐拆法。你确认后我再接 `schema.py` 批量导入。\n\n")

    out.write("## 1. 全量统计\n\n")
    out.write("| 项 | 数量 | 对账 |\n|---|---|---|\n")
    out.write(f"| 对话段 | {stats['sections']} | HANDOFF 写 25 段（VN01–VN25）；多出的 1 段是「案件一的结局」，旧版把它并进了 VN03 |\n")
    out.write(f"| 台词句 | {stats['lines']} | HANDOFF 写 253 句；旧版 `Chapter1Dialogue.cs` 实际 **250 句**，与本表逐段一致 |\n")
    out.write(f"| 演出指令 | {stats['directions']} | {stats['direction_kinds']} |\n")
    out.write(f"| 报纸 | {len(newspapers)} | 文案表「报纸新闻」3 篇 |\n")
    out.write(f"| 无脚本 ID 的段 | {len(stats['untitled'])} | {stats['untitled']} |\n\n")

    out.write("**出场角色**（左/右立绘出现次数，不含只有对白没有立绘的）：\n\n")
    out.write("| 角色 | 次数 | 立绘键 | 美术 |\n|---|---|---|---|\n")
    for name, count in stats["roles"].items():  # type: ignore[union-attr]
        art = ROLE_ART.get(name, "—")
        if name in ROLE_ART_READY:
            note = "✅ 有"
        elif name in ROLE_ART:
            note = "⚠️ 缺"
        else:
            note = "⚠️ 未映射"
        out.write(f"| {name} | {count} | `{art}` | {note} |\n")

    out.write("\n**说话人**（含无立绘的旁白类）：\n\n")
    for speaker in stats["speakers"]:  # type: ignore[union-attr]
        kind = "旁白类" if speaker in NARRATORS else "角色"
        out.write(f"- `{speaker}`（{kind}）\n")

    out.write("\n## 2. 报纸（3 篇）\n\n")
    out.write("| ID | 标题 | 出现时机（源表原文） | 正文首段 |\n|---|---|---|---|\n")
    for paper in newspapers:
        first = paper.body.split("\n")[0]
        out.write(f"| {paper.id} | {paper.title} | {paper.trigger} | {first} |\n")
    out.write("\n「出现时机」是中文描述，得决定它归配方还是归流程节点——见第 4 节。\n\n")

    out.write("## 3. 样例段\n\n")
    for sec in sections:
        if sec.id in SAMPLE_IDS:
            out.write(render_section(sec))
        elif sec.id in SAMPLE_LIMITS:
            out.write(render_section(sec, SAMPLE_LIMITS[sec.id]))

    out.write("## 4. 需要你确认的\n\n")
    out.write(
        "1. **演出指令怎么表达**。源表「配图」列有两种用法：和台词同行 = 这条台词显示的图；"
        "单独一行 = 演出指令（黑底字幕 / 插画 / 切场景）。现在 `DialogueLine` 装不下后者，"
        "我提案加一个 `Kind` 枚举（`Line` / `BlackScreen` / `Image` / `SceneChange`），"
        "复用 `Text` 和 `ArtKey` 字段。你同意吗？\n"
        "2. **说话人空 = 沿用上一句**。尸检报告连写三行、旁白续句都是这么写的，我按「继承」处理。对吗？\n"
        "3. **`莫里森Morrison` 取中文名**。说话人名字列是「中文+英文」拼接，我截断到中文为止，对吗？\n"
        "4. **警员 → `SP02`**。美术里 `人物剪影/SP02_警员` 是警员，但设定集里 SP02 写的是「路人男2」。"
        "以美术为准、并把设定集的 SP 名字改掉？\n"
        f"5. **塞德里克 / 哈罗德神父没有立绘**。按左右出场次数：塞德里克 {roles.get('塞德里克', 0)} 次、"
        f"神父 {roles.get('哈罗德神父', 0)} 次，是台词量最大的两个配角，但 GameArt 里没有 P01/P02 的图。"
        "先用剪影顶，还是等美术？\n"
        "6. **无脚本 ID 的「案件一的结局」段**怎么编号？我暂时叫 `VN26`（旧版把它并进了 VN03，共 77 句）。\n"
        "7. **台词行的「配图」怎么映射美术键**。源表写的是中文（`游戏桌面` / `信封` / `打开的信件` / "
        "`染血的衣服` / `两张尸体照片` / `祭坛彩绘`）。`游戏桌面` 是「回到桌面背景」而不是一张图，"
        "其余要对应到 `GameArt/` 里的具体文件——需要一份「中文名 → 美术键」的对照表，你给还是我按文件名猜？\n"
        "8. **报纸的出现时机**：\n"
        "   - N01「打开案件档案之后」→ 配方 `R001`（调查 I00）的 `OutputNewspaperId`\n"
        "   - N02「从其他场景返回警察局后触发」→ 没有对应配方，得做成流程门控或特殊条件\n"
        "   - N03「完成教堂处的八个线索收集后触发」→ 对应 Q04 完成，可挂流程节点\n"
        "   这三条我按上面的方案填，你确认？\n"
    )
    return out.getvalue()


# ---------------------------------------------------------------------------
# 转成游戏数据
# ---------------------------------------------------------------------------

#: 角色名 → 立绘键。GameArt 里还没有塞德里克 / 神父的图，先留键名占位。
ROLE_ART_KEY = {
    "莫里森": "char/mp01_default",
    "雪莉": "char/mp02_default",
    "塞德里克": "char/p01_default",
    "哈罗德神父": "char/p02_default",
    "警员": "char/sp02_default",
    "舞女": "char/p06_default",
    "沙龙女主人": "char/p07_default",
}

#: 这几段其实是上一段的收尾（源表没给新标题），合并播放
MERGE_INTO_PREVIOUS = {"VN03"}

#: 源表里没有脚本 ID 的段 → 分到这个 ID
UNTITLED_ID = "VN26"

#: 开场黑屏对话（手工维护，见 MANUAL_DIALOGUES）→ 挂在 case.json 的 OpeningDialogueId
OPENING_DIALOGUE_ID = "VN00"

#: 第二阶段开场黑屏「三天后」→ 挂在 ST2.EnterDialogueId
ST2_ENTER_DIALOGUE_ID = "VN27"

#: 配方 → 它完成后播的剧情（「配方合成完成对话」那张表）
#: VN04/VN05 从 R001（打开档案）挪到 R002/R003（分别调查 I01/I02），
#: 让两起案子的旁白在玩家真正查看两份文件时再播。
DIALOGUE_BINDINGS: dict[str, list[str]] = {
    "R001": [],                # 打开案件档案：不再播剧情（VN04/VN05 已挪到 R002/R003）
    "R002": ["VN04"],          # 调查 I01：第一起案子的旁白
    "R003": ["VN05"],          # 调查 I02：第二起案子的旁白
    "R004": ["VN06"],          # 调查现场记录一
    "R005": ["VN07"],          # 调查问话记录一
    "R006": ["VN08"],          # 调查尸检报告一
    "R007": ["VN09"],          # 调查现场记录二
    "R008": ["VN10"],          # 调查问话记录二
    "R009": ["VN11"],          # 调查尸检报告二
    "R010": ["VN12"],          # 前往私人俱乐部
    "R011": ["VN13"],          # 问舞女
    "R012": ["VN14"],          # 调查血脚印
    "R014": ["VN15"],          # 前往读书沙龙
    "R015": ["VN16"],          # 问沙龙女主人
    "R016": ["VN17"],          # 前往教堂
    "R017": ["VN17"],
    "R018": ["VN18"],          # 莫里森问塞德里克
    "R019": ["VN19"],          # 雪莉问塞德里克
    "R020": ["VN20"],          # 莫里森问神父
    "R021": ["VN21"],          # 雪莉问神父
    "R022": ["VN22"],          # 雪莉问神父（祭坛彩绘）
    "R023": ["VN23"],          # 审监牢里的塞德里克
    "R024": ["VN23"],
    "R025": ["VN24"],          # 重新翻案件档案
    "R026": ["VN24"],
    "R027": ["VN25"],          # 雪莉发现教堂颜料
}

#: 阶段 → 主线剧情（「关卡流程对话」那张表）
#: 新流程：ST1 完成 VN01；ST2 进入播「三天后」黑屏 + 完成播 VN02；
#: ST4 是第四阶段收束（无对白）；ST5 是揭示节点（无对白）；ST6 结局播 VN26
#: （VN26 首句配图「染血的衣服」）。
FLOW_DIALOGUES: dict[str, dict[str, str]] = {
    "ST1": {"completed": "VN01"},  # 第一阶段结束：雪莉登场
    "ST2": {"enter": ST2_ENTER_DIALOGUE_ID, "completed": "VN02"},  # 三天后黑屏 → 带走塞德里克
    "ST6": {"enter": UNTITLED_ID},  # 结局（原 ST5）
}

#: 报纸 → 哪里触发（配方完成时挂 OutputNewspaperId / 阶段完成时挂 CompletedNewspaperId）
NEWSPAPER_BINDINGS: dict[str, str] = {
    "N01": "R001",   # 打开案件档案后
    "N02": "R013",   # 从其他场景回警局后（R013 是"前往警察局"）
}

#: 报纸 → 进入阶段时触发（挂 EnterNewspaperId）
NEWSPAPER_ENTER_BINDINGS: dict[str, str] = {
    "N03": "ST3",    # 回到警局进入第三阶段时弹出（不再挂在 ST2 完成上）
}


def merge_sections(sections: list[Section]) -> list[Section]:
    """把 MERGE_INTO_PREVIOUS 里的段落并进上一段。"""
    merged: list[Section] = []
    for section in sections:
        if section.id in MERGE_INTO_PREVIOUS and merged:
            merged[-1].steps.extend(section.steps)
            continue
        merged.append(section)
    return merged


#: 源表日期修正：
#:   1. 年份写成 1894，实际是 **1895 年**（报纸三篇本来就是这个年份）
#:   2. 报纸日期整体提前一个月（N01/N02 落在 9 月，N03 落在 10 月中）
DATE_FIX: dict[str, str] = {
    "1894年9月": "1895年9月",
    "1894年10月": "1895年10月",
    "1895年10月4日": "1895年9月4日",
    "1895年10月5日": "1895年9月5日",
    "1895年11月12日": "1895年10月12日",
}


def fix_date(text: str) -> str:
    for old, new in DATE_FIX.items():
        text = text.replace(old, new)
    return text


def step_to_line(step: Step) -> DialogueLine:
    if step.kind == "Line":
        left_name, left_dim = strip_dim(step.left)
        right_name, right_dim = strip_dim(step.right)
        return DialogueLine(
            kind=DialogueKind.Line,
            left_art_key=ROLE_ART_KEY.get(left_name, ""),
            right_art_key=ROLE_ART_KEY.get(right_name, ""),
            left_dimmed=left_dim,
            right_dimmed=right_dim,
            speaker=step.speaker,
            text=fix_date(step.text),
            image_art_key=step.image,
        )
    if step.kind == "BlackScreen":
        return DialogueLine(kind=DialogueKind.BlackScreen, text=fix_date(step.text))
    if step.kind == "Image":
        return DialogueLine(kind=DialogueKind.Image, image_art_key=step.image)
    return DialogueLine(kind=DialogueKind.SceneChange, text=fix_date(step.text))


#: 手工维护的黑屏转场对话。源表里没有这两段，所以不走 step_to_line/fix_date，
#: 文本保持设定原样（1894 年，不能被 DATE_FIX 改成 1895）：
#: - VN00「开场」→ case.json.OpeningDialogueId；
#: - VN27「第二阶段开场」→ ST2.EnterDialogueId。
MANUAL_DIALOGUES: dict[str, DialogueScript] = {
    OPENING_DIALOGUE_ID: DialogueScript(
        id=OPENING_DIALOGUE_ID,
        title="开场",
        lines=[
            DialogueLine(
                kind=DialogueKind.BlackScreen,
                text="时间 1894年9月 英国 斯威克东区警长办公室",
            )
        ],
    ),
    ST2_ENTER_DIALOGUE_ID: DialogueScript(
        id=ST2_ENTER_DIALOGUE_ID,
        title="第二阶段开场",
        lines=[DialogueLine(kind=DialogueKind.BlackScreen, text="三天后")],
    ),
}


def build_dialogues(sections: list[Section]) -> list[DialogueScript]:
    scripts: list[DialogueScript] = []
    for section in merge_sections(sections):
        script_id = section.id or UNTITLED_ID
        scripts.append(
            DialogueScript(
                id=script_id,
                title=section.title,
                lines=[step_to_line(step) for step in section.steps],
            )
        )
    # 手工黑屏按播放顺序插入：VN00（开场）→ VN01（第一阶段收尾）→ VN27（三天后）→ 其余。
    # 这样数据文件里对话的排列顺序与玩家实际看到的一致；幂等重导入不会丢这两段。
    opening = MANUAL_DIALOGUES[OPENING_DIALOGUE_ID]
    interlude = MANUAL_DIALOGUES[ST2_ENTER_DIALOGUE_ID]
    return [opening, *scripts[:1], interlude, *scripts[1:]]


def build_newspapers(drafts: list[NewspaperDraft]) -> list[Newspaper]:
    return [
        Newspaper(id=draft.id, title=draft.title, body=fix_date(draft.body))
        for draft in drafts
    ]


def bind_to_recipes(bundle: CaseBundle, log: ReviewLog, *, flow: bool = True) -> None:
    """把剧情 / 报纸挂到配方和阶段上。挂不上的地方记进校对清单。

    flow=False 时只挂配方上的台词/报纸（现存流程还是旧结构、等 --flow 重建时用）。
    """
    by_id = {recipe.id: recipe for recipe in bundle.recipes}
    nodes = {node.id: node for node in bundle.flow.nodes}
    for recipe_id, dialogue_ids in DIALOGUE_BINDINGS.items():
        recipe = by_id.get(recipe_id)
        if recipe is None:
            log.block("剧情", recipe_id, "这条配方不存在，剧情挂不上去")
            continue
        if recipe.show_dialogue_ids != dialogue_ids:
            recipe.show_dialogue_ids = list(dialogue_ids)

    # 先清掉绑定表里所有报纸的旧挂法，避免换绑后旧节点/配方上残留
    # （例如 N03 曾挂在 ST2.CompletedNewspaperId 上，现在是 ST3.EnterNewspaperId）。
    bound_newspapers = set(NEWSPAPER_BINDINGS) | set(NEWSPAPER_ENTER_BINDINGS)
    for recipe in bundle.recipes:
        if recipe.output_newspaper_id in bound_newspapers:
            recipe.output_newspaper_id = None
    for node in bundle.flow.nodes:
        if node.completed_newspaper_id in bound_newspapers:
            node.completed_newspaper_id = None
        if node.enter_newspaper_id in bound_newspapers:
            node.enter_newspaper_id = None

    for newspaper_id, target in NEWSPAPER_BINDINGS.items():
        recipe = by_id.get(target)
        if recipe is not None:
            recipe.output_newspaper_id = newspaper_id
            continue
        node = nodes.get(target)
        if node is not None:
            node.completed_newspaper_id = newspaper_id
            continue
        log.block("报纸", newspaper_id, f"挂载目标 {target} 既不是配方也不是阶段")

    for newspaper_id, target in NEWSPAPER_ENTER_BINDINGS.items():
        node = nodes.get(target)
        if node is not None:
            node.enter_newspaper_id = newspaper_id
            continue
        log.block("报纸", newspaper_id, f"进入阶段的挂载目标 {target} 不是阶段节点")

    if flow:
        for node_id, spec in FLOW_DIALOGUES.items():
            node = nodes.get(node_id)
            if node is None:
                log.block("剧情", node_id, "这个阶段节点不存在，主线剧情挂不上去")
                continue
            if "enter" in spec:
                node.enter_dialogue_id = spec["enter"]
            if "completed" in spec:
                node.completed_dialogue_id = spec["completed"]

    # 开场黑屏挂在 case.json 上（ST1 不用 EnterDialogueId 播开场，避免入口顺序歧义）。
    # 只有对话真的在 bundle 里才挂，防止 settei --flow 先于文案导入落盘时留下悬空引用。
    if any(dialogue.id == OPENING_DIALOGUE_ID for dialogue in bundle.dialogues):
        bundle.meta.opening_dialogue_id = OPENING_DIALOGUE_ID


def main(argv: list[str] | None = None) -> int:
    argv = sys.argv if argv is None else argv
    write = "--write" in argv

    workbook = read_workbook(SOURCE_XLSX)
    sections: list[Section] = []
    sections += parse_sections(workbook["关卡流程对话"], "关卡流程对话")
    sections += parse_sections(workbook["配方合成完成对话"], "配方合成完成对话")
    drafts = parse_newspapers(workbook["报纸新闻"])
    stats = summarize(sections)

    SAMPLE_OUT.write_text(render_sample(sections, stats, drafts), encoding="utf-8", newline="\n")
    print(f"样例 → {SAMPLE_OUT}")
    print(f"  段 {stats['sections']} / 台词 {stats['lines']} / 演出 {stats['directions']} / 报纸 {len(drafts)}")

    if write:
        log = ReviewLog()
        bundle = load_bundle(CASE_DIR, lenient=True)
        bind_to_recipes(bundle, log)
        bundle.dialogues = build_dialogues(sections)
        # 报纸正文归文案导入器管，但「线索解锁段落」Sections 是手工维护的（源表没有
        # 这一列）；重导入时按报纸 Id 接住旧 Sections，否则会被空列表冲掉。
        old_sections = {paper.id: paper.sections for paper in bundle.newspapers}
        incoming_papers = build_newspapers(drafts)
        for paper in incoming_papers:
            if not paper.sections and old_sections.get(paper.id):
                paper.sections = old_sections[paper.id]
        bundle.newspapers = incoming_papers
        save_bundle(bundle, CASE_DIR)
        print(f"数据已写入 {CASE_DIR}")
        print(
            f"  剧情 {len(bundle.dialogues)} 段 / "
            f"{sum(len(s.lines) for s in bundle.dialogues)} 步　"
            f"报纸 {len(bundle.newspapers)} 篇"
        )
        for item in log.items:
            print(f"  {item}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
