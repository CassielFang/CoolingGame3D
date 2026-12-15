"""图渲染：卡牌图 / 剧情图。

只负责「把 CaseBundle 画成图并报告点选」，不做任何编辑逻辑。
"""

from __future__ import annotations

from typing import Sequence

from PyQt6.QtCore import QPointF, QRectF, Qt, pyqtSignal
from PyQt6.QtGui import QBrush, QColor, QFont, QPainter, QPainterPath, QPen, QTransform
from PyQt6.QtWidgets import (
    QGraphicsPathItem,
    QGraphicsScene,
    QGraphicsTextItem,
    QGraphicsView,
)

from schema import CaseBundle, CardCategory

# 配色（深色桌面）
BG = QColor("#1b1a17")
EDGE = QColor("#6b6357")
EDGE_DIM = QColor("#3d3831")
TEXT = QColor("#f0e9dc")

CATEGORY_STYLE = {
    "location": ("#2e4a3f", "#7fd6b0"),
    "item": ("#3a3326", "#d8b877"),
    "person": ("#3b2a33", "#e08ca8"),
    "clue": ("#252f42", "#8fb4e8"),
    "page": ("#3a2f1e", "#e6c07a"),
}

NODE_W = 156.0
NODE_H = 34.0
COL_GAP = 78.0
ROW_GAP = 12.0
MARGIN = 40.0
PARALLELOGRAM_SKEW = 12.0

#: 门控类型的中文短名（图上空间小，不写全名）
GATE_LABEL = {
    "QuestionPageCompleted": "页完成",
    "FlagSet": "flag",
    "ClueRecorded": "得线索",
    "CardOnDesk": "桌上有卡",
    "CardInspected": "看过卡",
    "SceneIs": "在场景",
    "SceneEntered": "到过场景",
    "ClueCount": "线索数",
    "RecipePerformed": "已执行配方",
}


def shorten(text: str, limit: int) -> str:
    return text if len(text) <= limit else text[: limit - 1] + "…"


def edge_color(dst: str) -> QColor:
    """边按「产出物类型」着色：线索蓝、问题页黄、卡牌灰。"""
    if dst.startswith("C"):
        return QColor("#7a9cc8")
    if dst.startswith("Q"):
        return QColor("#c9a227")
    return EDGE_DIM


def card_graph_shape(style_key: str) -> str:
    """卡牌图里不同节点的边框形状：卡牌矩形、线索圆角、问题页平行四边形。"""
    if style_key in ("location", "item", "person"):
        return "rect"
    if style_key == "page":
        return "parallelogram"
    return "rounded"


class NodeItem(QGraphicsTextItem):
    """一个可点选的节点。payload 指向 schema 里的对象。"""

    def __init__(
        self,
        key: str,
        label: str,
        style: str,
        payload: object,
        shape_kind: str = "rounded",
    ):
        super().__init__(label)
        self.key = key
        self.payload = payload
        self.style_key = style
        self.shape_kind = shape_kind
        self.dimmed = False
        self.setFont(QFont("Microsoft YaHei", 9))
        self.setDefaultTextColor(TEXT)
        self.setTextWidth(NODE_W - 16)
        self.setFlag(QGraphicsTextItem.GraphicsItemFlag.ItemIsSelectable, True)
        # 鼠标扫过就聚焦它的边（不用点）
        self.setAcceptHoverEvents(True)

    def hoverEnterEvent(self, event) -> None:  # type: ignore[override]
        scene = self.scene()
        if isinstance(scene, GraphScene):
            scene.nodeHovered.emit(self.payload)
        super().hoverEnterEvent(event)

    def boundingRect(self) -> QRectF:
        rect = super().boundingRect()
        return QRectF(0, 0, NODE_W, max(NODE_H, rect.height() + 14))

    def center_left(self) -> QPointF:
        return self.pos() + QPointF(0, self.boundingRect().height() / 2)

    def center_right(self) -> QPointF:
        return self.pos() + QPointF(NODE_W, self.boundingRect().height() / 2)

    def _parallelogram_skew(self) -> float:
        return min(PARALLELOGRAM_SKEW, self.boundingRect().width() * 0.18)

    def border_path(self) -> QPainterPath:
        """节点边框路径，供绘制和测试使用。"""
        rect = self.boundingRect().adjusted(0.5, 0.5, -0.5, -0.5)
        path = QPainterPath()
        if self.shape_kind == "rect":
            path.addRect(rect)
        elif self.shape_kind == "parallelogram":
            skew = min(PARALLELOGRAM_SKEW, rect.width() * 0.18)
            path.moveTo(rect.left() + skew, rect.top())
            path.lineTo(rect.right(), rect.top())
            path.lineTo(rect.right() - skew, rect.bottom())
            path.lineTo(rect.left(), rect.bottom())
            path.closeSubpath()
        else:
            path.addRoundedRect(rect, 6, 6)
        return path

    def shape(self) -> QPainterPath:  # type: ignore[override]
        """点击/悬停命中区域跟边框形状保持一致。"""
        return self.border_path()

    def _text_rect(self) -> QRectF:
        rect = self.boundingRect()
        if self.shape_kind == "parallelogram":
            skew = self._parallelogram_skew()
            return rect.adjusted(skew + 2, 5, -skew - 2, -5)
        return rect.adjusted(8, 5, -8, -5)

    def paint(self, painter: QPainter | None, option, widget=None) -> None:
        if painter is None:
            return
        fill, stroke = CATEGORY_STYLE.get(self.style_key, ("#33302a", "#888"))
        path = self.border_path()
        painter.setRenderHint(QPainter.RenderHint.Antialiasing, True)
        painter.fillPath(path, QBrush(QColor(fill)))
        pen = QPen(QColor(stroke), 2.0 if self.isSelected() else 1.0)
        painter.setPen(pen)
        painter.drawPath(path)
        # 文本：多行居中
        painter.setPen(QPen(TEXT))
        painter.setFont(self.font())
        text_rect = self._text_rect()
        flags = (
            int(Qt.AlignmentFlag.AlignLeft)
            | int(Qt.AlignmentFlag.AlignVCenter)
            | int(Qt.TextFlag.TextWordWrap)
        )
        painter.drawText(text_rect, flags, self.toPlainText())


class EdgeItem(QGraphicsPathItem):
    def __init__(
        self,
        path: QPainterPath,
        color: QColor,
        width: float = 1.4,
        src_key: str = "",
        dst_key: str = "",
        label: str = "",
    ):
        super().__init__(path)
        self.src_key = src_key
        self.dst_key = dst_key
        self.label = label
        self.dimmed = False
        self.setPen(QPen(color, width))

    def paint(self, painter: QPainter | None, option, widget=None) -> None:
        if painter is None:
            return
        painter.setRenderHint(QPainter.RenderHint.Antialiasing, True)
        painter.setPen(self.pen())
        painter.drawPath(self.path())


class GraphScene(QGraphicsScene):
    """点节点 → 发信号（把 schema 对象抛出去）；点空白 → 发 None（清除高亮）。"""

    nodeClicked = pyqtSignal(object)  # pyright: ignore[reportCallIssue]
    nodeHovered = pyqtSignal(object)  # pyright: ignore[reportCallIssue]

    def __init__(self) -> None:
        super().__init__()
        self.setBackgroundBrush(QBrush(BG))

    def mousePressEvent(self, event) -> None:  # type: ignore[override]
        item = self.itemAt(event.scenePos(), QTransform())
        while item is not None and not isinstance(item, NodeItem):
            item = item.parentItem()
        if isinstance(item, NodeItem):
            self.nodeClicked.emit(item.payload)
        else:
            self.nodeClicked.emit(None)
        super().mousePressEvent(event)


class GraphView(QGraphicsView):
    nodeClicked = pyqtSignal(object)  # pyright: ignore[reportCallIssue]

    def __init__(self) -> None:
        super().__init__()
        self._scene = GraphScene()
        self._scene.nodeClicked.connect(self.nodeClicked)
        self._scene.nodeHovered.connect(
            lambda obj: self.highlight(getattr(obj, "id", None))
        )
        self.setScene(self._scene)
        self._nodes: dict[str, NodeItem] = {}
        self._edges: list[EdgeItem] = []
        self._labels: list[QGraphicsTextItem] = []
        #: "layered" = 按依赖深度分列（默认，交叉少）；"category" = 按卡牌类别分列
        self.layout_mode = "layered"
        self.setRenderHints(
            QPainter.RenderHint.Antialiasing | QPainter.RenderHint.TextAntialiasing
        )
        self.setDragMode(QGraphicsView.DragMode.ScrollHandDrag)
        self.setTransformationAnchor(QGraphicsView.ViewportAnchor.AnchorUnderMouse)

    # -- 高亮（边过滤） -----------------------------------------------------

    def highlight(self, key: str | None) -> None:
        """只留下与 key 直接相连的边和节点，其余变淡。key=None 恢复全部。"""
        if not key or key not in self._nodes:
            self._clear_highlight()
            return

        related = {key}
        for edge in self._edges:
            if edge.src_key == key:
                related.add(edge.dst_key)
            elif edge.dst_key == key:
                related.add(edge.src_key)

        for name, node in self._nodes.items():
            node.dimmed = name not in related
            node.setOpacity(0.20 if node.dimmed else 1.0)
        for edge in self._edges:
            edge.dimmed = key not in (edge.src_key, edge.dst_key)
            edge.setOpacity(0.08 if edge.dimmed else 1.0)
        for label in self._labels:
            label.setOpacity(1.0 if label.toPlainText().split(" · ")[-1] == key else 0.2)

    def _clear_highlight(self) -> None:
        for node in self._nodes.values():
            if node.dimmed:
                node.dimmed = False
                node.setOpacity(1.0)
        for edge in self._edges:
            if edge.dimmed:
                edge.dimmed = False
                edge.setOpacity(1.0)
        for label in self._labels:
            label.setOpacity(1.0)

    def _reset(self) -> None:
        self._scene.clear()
        self._nodes.clear()
        self._edges.clear()
        self._labels.clear()

    def wheelEvent(self, event) -> None:  # type: ignore[override]
        factor = 1.15 if event.angleDelta().y() > 0 else 1 / 1.15
        self.scale(factor, factor)

    # -- 布局 ---------------------------------------------------------------

    def _lay_out_columns(
        self,
        columns: Sequence[tuple[str, Sequence[tuple[str, str, str, object]]]],
        max_per_column: int = 12,
    ) -> dict[str, NodeItem]:
        """columns: [(列名, [(key, label, style, payload), ...]), ...]

        一列太长会拆成多个物理列（物品 14 个、线索 34 个），否则图会高得没法看。
        """
        placed: dict[str, NodeItem] = {}
        x = MARGIN
        for title, nodes in columns:
            if not nodes:
                continue
            header = QGraphicsTextItem(title)
            header.setDefaultTextColor(QColor("#9c9384"))
            header.setFont(QFont("Microsoft YaHei", 8))
            header.setPos(x, MARGIN - 22)
            self._scene.addItem(header)

            chunks = [
                nodes[i : i + max_per_column] for i in range(0, len(nodes), max_per_column)
            ]
            for chunk in chunks:
                y = MARGIN
                for key, label, style, payload in chunk:
                    item = NodeItem(
                        key, label, style, payload, shape_kind=card_graph_shape(style)
                    )
                    item.setPos(x, y)
                    self._scene.addItem(item)
                    placed[key] = item
                    self._nodes[key] = item
                    y += item.boundingRect().height() + ROW_GAP
                x += NODE_W + COL_GAP
        return placed

    def _connect(
        self,
        src: NodeItem | None,
        dst: NodeItem | None,
        color: QColor,
        width: float = 1.4,
    ) -> None:
        if src is None or dst is None or src is dst:
            return
        start = src.center_right()
        end = dst.center_left()
        backwards = end.x() < start.x()
        if backwards:
            start, end = src.center_left(), dst.center_right()
        # 控制点别太靠外：太靠外会让所有边的「垂直段」挤在同一个 x 上，糊成一根竖线束
        dx = max(20.0, abs(end.x() - start.x()) * 0.15)
        path = QPainterPath(start)
        path.cubicTo(
            start + QPointF(dx if not backwards else -dx, 0),
            end + QPointF(-dx if not backwards else dx, 0),
            end,
        )
        edge = EdgeItem(path, color, width, src.key, dst.key, src.key)
        edge.setOpacity(0.55)
        self._scene.addItem(edge)
        self._edges.append(edge)

    # -- 卡牌图 -------------------------------------------------------------

    def show_card_graph(
        self,
        bundle: CaseBundle,
        *,
        show_cards: bool = True,
        show_clues: bool = True,
        show_pages: bool = True,
        card_categories: set[CardCategory] | None = None,
        hidden_node_ids: set[str] | None = None,
    ) -> None:
        """画卡牌图。类别开关和单节点隐藏都来自左侧筛选复选框；默认全部显示。"""
        self._reset()
        lookup = self._node_lookup(
            bundle,
            show_cards=show_cards,
            show_clues=show_clues,
            show_pages=show_pages,
            card_categories=card_categories,
            hidden_node_ids=hidden_node_ids,
        )
        if not lookup:
            self._fit()
            return
        if self.layout_mode == "layered":
            self._show_layered(bundle, lookup)
        else:
            self._show_by_category(bundle, lookup)
        self._fit()

    # -- 分层布局（默认）：列 = 依赖深度 --------------------------------

    @staticmethod
    def _node_lookup(
        bundle: CaseBundle,
        *,
        show_cards: bool = True,
        show_clues: bool = True,
        show_pages: bool = True,
        card_categories: set[CardCategory] | None = None,
        hidden_node_ids: set[str] | None = None,
    ) -> dict[str, tuple[str, str, object]]:
        """id → (显示文本, 样式, 对象)。只收进筛选后可见的节点。"""
        hidden = hidden_node_ids or set()
        table: dict[str, tuple[str, str, object]] = {}
        if show_cards:
            for card in bundle.cards:
                if card.id in hidden:
                    continue
                if card_categories is None or card.category in card_categories:
                    table[card.id] = (card.display_name, card.category.value.lower(), card)
        if show_clues:
            for clue in bundle.clues:
                if clue.id not in hidden:
                    table[clue.id] = (shorten(clue.text, 22), "clue", clue)
        if show_pages:
            for page in bundle.question_pages:
                if page.id not in hidden:
                    table[page.id] = (page.title, "page", page)
        return table

    @staticmethod
    def _edges_of(bundle: CaseBundle, allowed: set[str]) -> list[tuple[str, str]]:
        edges: list[tuple[str, str]] = []
        for recipe in bundle.recipes:
            src = recipe.primary_card_id
            if not src or src not in allowed:
                continue
            for dst in (
                *recipe.output_card_ids,
                *recipe.output_clue_ids,
                *recipe.output_question_page_ids,
            ):
                if dst in allowed and dst != src:
                    edges.append((src, dst))
        return edges

    @staticmethod
    def _order_layer(
        nodes: list[str],
        neighbours: dict[str, list[str]],
        reference: dict[str, int],
    ) -> list[str]:
        """按「邻居在参考列里的平均位置」重排本列；没有邻居的保持原顺序放后面。"""
        indexed = list(enumerate(nodes))

        def key(pair: tuple[int, str]) -> tuple[int, float, int]:
            original, node = pair
            positions = [reference[n] for n in neighbours[node] if n in reference]
            if not positions:
                return (1, 0.0, original)
            return (0, sum(positions) / len(positions), original)

        indexed.sort(key=key)
        return [node for _, node in indexed]

    def _layered_layout(
        self,
        bundle: CaseBundle,
        lookup: dict[str, tuple[str, str, object]],
    ) -> dict[str, tuple[int, int]]:
        """层级 = 从「没有前驱的节点」出发的最短距离；层内用重心法减少交叉。"""
        allowed = set(lookup)
        edges = self._edges_of(bundle, allowed)

        preds: dict[str, list[str]] = {k: [] for k in allowed}
        succs: dict[str, list[str]] = {k: [] for k in allowed}
        for src, dst in edges:
            succs[src].append(dst)
            preds[dst].append(src)

        # 1) 分层：无前驱的当第 0 层，BFS 取最短层级
        #    完全孤立的节点（在配方里根本没出现过）不参与主线，统一丢到最后一列
        isolated = {k for k in allowed if not preds[k] and not succs[k]}
        layer: dict[str, int] = {}
        queue = [k for k in allowed if not preds[k] and k not in isolated]
        for key in queue:
            layer[key] = 0
        head = 0
        while head < len(queue):
            current = queue[head]
            head += 1
            for nxt in succs[current]:
                if nxt not in layer:
                    layer[nxt] = layer[current] + 1
                    queue.append(nxt)

        # 环里的节点（配方互指）BFS 到不了，统一塞到最后一层
        tail = max(layer.values(), default=-1)
        for key in allowed:
            if key not in layer and key not in isolated:
                tail += 1
                layer[key] = tail
        for key in isolated:
            layer[key] = tail + 1

        # 2) 按层分组，初始顺序：类别 + ID
        columns: dict[int, list[str]] = {}
        for key in allowed:
            columns.setdefault(layer[key], []).append(key)

        def category_rank(node_id: str) -> tuple[int, str]:
            for index, prefix in enumerate(("S", "I", "MP", "P", "C", "Q")):
                if node_id.startswith(prefix):
                    return (index, node_id)
            return (9, node_id)

        for column in columns.values():
            column.sort(key=category_rank)

        sorted_layers = sorted(columns)
        # 3) 重心法：左右各扫几轮，让相邻层之间的连线尽量平行
        for _ in range(3):
            for index in range(1, len(sorted_layers)):
                prev_layer = sorted_layers[index - 1]
                reference = {node: i for i, node in enumerate(columns[prev_layer])}
                columns[sorted_layers[index]] = self._order_layer(
                    columns[sorted_layers[index]], preds, reference
                )
            for index in range(len(sorted_layers) - 2, -1, -1):
                next_layer = sorted_layers[index + 1]
                reference = {node: i for i, node in enumerate(columns[next_layer])}
                columns[sorted_layers[index]] = self._order_layer(
                    columns[sorted_layers[index]], succs, reference
                )

        return {
            node: (column_index, row)
            for column_index, (_, nodes) in enumerate(
                (layer_id, columns[layer_id]) for layer_id in sorted_layers
            )
            for row, node in enumerate(nodes)
        }

    def _show_layered(
        self,
        bundle: CaseBundle,
        lookup: dict[str, tuple[str, str, object]],
    ) -> None:
        positions = self._layered_layout(bundle, lookup)

        by_column: dict[int, list[tuple[int, str]]] = {}
        for node_id, (column, row) in positions.items():
            by_column.setdefault(column, []).append((row, node_id))

        for column in sorted(by_column):
            x = MARGIN + column * (NODE_W + COL_GAP)
            y = MARGIN + 20
            for _, node_id in sorted(by_column[column]):
                label, style, payload = lookup[node_id]
                item = NodeItem(
                    node_id, label, style, payload, shape_kind=card_graph_shape(style)
                )
                item.setPos(x, y)
                self._scene.addItem(item)
                self._nodes[node_id] = item
                y += item.boundingRect().height() + ROW_GAP

        for src, dst in self._edges_of(bundle, set(lookup)):
            self._connect(self._nodes.get(src), self._nodes.get(dst), edge_color(dst))

    # -- 分类布局（旧版，保留作对照） ---------------------------------------

    def _show_by_category(
        self,
        bundle: CaseBundle,
        lookup: dict[str, tuple[str, str, object]],
    ) -> None:
        locations: list[tuple[str, str, str, object]] = []
        items: list[tuple[str, str, str, object]] = []
        people: list[tuple[str, str, str, object]] = []
        for card in bundle.cards:
            if card.id not in lookup:
                continue
            entry = (card.id, card.display_name, card.category.value.lower(), card)
            if card.category is CardCategory.Location:
                locations.append(entry)
            elif card.category is CardCategory.Item:
                items.append(entry)
            else:
                people.append(entry)

        clues = [
            (c.id, shorten(c.text, 22), "clue", c)
            for c in bundle.clues
            if c.id in lookup
        ]
        pages = [
            (p.id, p.title, "page", p)
            for p in bundle.question_pages
            if p.id in lookup
        ]

        placed = self._lay_out_columns(
            [("地点 S", locations), ("物品 I", items), ("人物 P/MP", people),
             ("线索 C", clues), ("问题页 Q", pages)]
        )

        for src, dst in self._edges_of(bundle, set(lookup)):
            self._connect(placed.get(src), placed.get(dst), edge_color(dst))

    # -- 剧情图 -------------------------------------------------------------

    def show_flow_graph(self, bundle: CaseBundle) -> None:
        self._reset()
        flow = bundle.flow
        nodes = flow.nodes
        x = MARGIN
        placed: dict[str, NodeItem] = {}
        for node in nodes:
            style = "page" if node.kind.value == "Ending" else "location"
            item = NodeItem(node.id, f"{node.id}\n{node.display_name}", style, node)
            item.setPos(x, MARGIN + 80)
            self._scene.addItem(item)
            placed[node.id] = item
            self._nodes[node.id] = item
            x += NODE_W + 130

        for node in nodes:
            src = placed.get(node.id)
            dst = placed.get(node.next_node_id or "")
            if src is None or dst is None:
                continue
            start = src.center_right()
            end = dst.center_left()
            path = QPainterPath(start)
            path.lineTo(end)
            edge = EdgeItem(path, EDGE, 2.0, node.id, node.next_node_id or "")
            self._scene.addItem(edge)
            self._edges.append(edge)
            if node.completed_gate is not None:
                kind = node.completed_gate.kind.value
                label = QGraphicsTextItem(
                    f"{GATE_LABEL.get(kind, kind)} · {node.completed_gate.target_id}"
                )
                label.setDefaultTextColor(QColor("#c9a227"))
                label.setFont(QFont("Microsoft YaHei", 8))
                mid_x = (start.x() + end.x()) / 2
                label.setPos(mid_x - 46, start.y() - 56)
                self._scene.addItem(label)
                self._labels.append(label)

        self._fit()

    def _fit(self) -> None:
        rect = self._scene.itemsBoundingRect()
        if rect.isNull():
            return
        self._scene.setSceneRect(rect.adjusted(-20, -20, 20, 20))
        self.fitInView(rect.adjusted(-20, -20, 20, 20), Qt.AspectRatioMode.KeepAspectRatio)
        # fit 到窗口时如果缩得太狠，文字就看不清了；给一个最小缩放，超出的部分靠滚动
        if self.transform().m11() < self.MIN_SCALE:
            self.resetTransform()
            self.scale(self.MIN_SCALE, self.MIN_SCALE)
            # 从左上角开始看，而不是居中（居中会同时裁掉左右两边）
            self._scroll_to_origin()

    def _scroll_to_origin(self) -> None:
        for scroll_bar in (self.horizontalScrollBar(), self.verticalScrollBar()):
            if scroll_bar is not None:
                scroll_bar.setValue(scroll_bar.minimum())

    MIN_SCALE = 0.75
