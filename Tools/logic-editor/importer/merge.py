"""导入结果与现有数据的差异对比 + 合并。

两条硬规矩：

1. **只动设定集负责的 6 张表**（卡 / 线索 / 问题页 / 场景 / 办案人 / 配方）。
   `flow` / `dialogues` / `newspapers` 永远不碰——那是别的导入器（和编辑器手工调整）的地盘。
2. **合并模式只覆盖「xlsx 里有值」的字段**。xlsx 里是空的字段保留你手改的值，
   因为源表本来就大量留空，靠人补。
"""

from __future__ import annotations

from dataclasses import dataclass, field
from enum import Enum
from typing import Any

from pydantic.alias_generators import to_pascal


class Mode(str, Enum):
    #: xlsx 有值的字段覆盖，空的保留手改
    Merge = "merge"
    #: 完全以 xlsx 为准
    Replace = "replace"


#: (显示名, CaseBundle 字段名)
TABLES: list[tuple[str, str]] = [
    ("卡牌", "cards"),
    ("线索", "clues"),
    ("问题页", "question_pages"),
    ("场景", "scenes"),
    ("办案人", "detectives"),
    ("配方", "recipes"),
]


def is_blank(value: Any) -> bool:
    """xlsx 里「没内容」的判定。注意 False 和 0 不算空——它们是有意义的取值。"""
    if value is None:
        return True
    if isinstance(value, str):
        return value == ""
    if isinstance(value, list):
        return len(value) == 0
    return False


@dataclass
class Change:
    table: str
    obj_id: str
    kind: str  # 新增 / 修改 / 删除
    detail: str = ""


@dataclass
class Diff:
    changes: list[Change] = field(default_factory=list)

    def count(self, table: str, kind: str) -> int:
        return sum(1 for c in self.changes if c.table == table and c.kind == kind)

    def by_kind(self, kind: str) -> list[Change]:
        return [c for c in self.changes if c.kind == kind]

    @property
    def total(self) -> int:
        return len(self.changes)

    def summary_lines(self) -> list[str]:
        lines: list[str] = []
        for label, _attr in TABLES:
            added = self.count(label, "新增")
            changed = self.count(label, "修改")
            removed = self.count(label, "删除")
            if added or changed or removed:
                lines.append(f"{label}：新增 {added}　修改 {changed}　删除 {removed}")
        return lines or ["没有差异"]


def _changed_fields(old: object, new: object, mode: Mode) -> list[str]:
    """按模式算出「这次会改哪些字段」。"""
    fields: list[str] = []
    for name in type(new).model_fields:  # type: ignore[attr-defined]
        new_value = getattr(new, name)
        if mode is Mode.Merge and is_blank(new_value):
            continue  # 合并模式：xlsx 空值不覆盖
        if getattr(old, name) != new_value:
            fields.append(name)
    return fields


def diff_parts(bundle: Any, parts: Any, mode: Mode) -> Diff:
    result = Diff()
    for label, attr in TABLES:
        old_items = {item.id: item for item in getattr(bundle, attr)}
        new_items = {item.id: item for item in getattr(parts, attr)}

        for obj_id, new_obj in new_items.items():
            old_obj = old_items.get(obj_id)
            if old_obj is None:
                result.changes.append(Change(label, obj_id, "新增"))
                continue
            fields = _changed_fields(old_obj, new_obj, mode)
            if fields:
                # 显示成 JSON 里的键名（PascalCase），和编辑器属性面板一致
                detail = "、".join(to_pascal(name) for name in fields)
                result.changes.append(Change(label, obj_id, "修改", detail))

        if mode is Mode.Replace:
            for obj_id in old_items:
                if obj_id not in new_items:
                    result.changes.append(Change(label, obj_id, "删除"))

    return result


def apply_parts(bundle: Any, parts: Any, mode: Mode) -> None:
    """把导入结果写进 bundle（只在内存里，不落盘）。"""
    for _label, attr in TABLES:
        old_list = list(getattr(bundle, attr))
        new_list = list(getattr(parts, attr))

        if mode is Mode.Replace:
            setattr(bundle, attr, new_list)
            continue

        old_by_id = {item.id: item for item in old_list}
        merged: list[Any] = []
        for new_obj in new_list:
            old_obj = old_by_id.pop(new_obj.id, None)
            if old_obj is None:
                merged.append(new_obj)
                continue
            for name in type(new_obj).model_fields:  # type: ignore[attr-defined]
                value = getattr(new_obj, name)
                if is_blank(value):
                    continue
                if getattr(old_obj, name) != value:
                    setattr(old_obj, name, value)
            merged.append(old_obj)
        # 新表里没有的旧条目：合并模式下保留（可能是手工加的），替换模式才删
        merged.extend(old_by_id.values())
        setattr(bundle, attr, merged)
