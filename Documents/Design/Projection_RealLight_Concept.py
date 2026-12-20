#!/usr/bin/env python3
"""Generate the real-light scene-projection schematic for review (concept only)."""
from __future__ import annotations

import math
import os
from PIL import Image, ImageDraw, ImageFont, ImageFilter

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
OUT_PATH = os.path.join(BASE_DIR, "Projection_RealLight_Concept.png")

W, H = 2400, 1600
S = 2

BG = (11, 15, 23)
PANEL = (18, 24, 35)
PANEL_2 = (23, 30, 43)
PANEL_3 = (16, 21, 31)
STROKE = (46, 62, 82)
TEXT = (232, 238, 248)
MUTED = (151, 166, 188)
DIM = (106, 121, 143)
CYAN = (92, 208, 255)
CYAN_SOFT = (70, 137, 170)
AMBER = (255, 195, 92)
ORANGE = (255, 153, 92)
GREEN = (152, 224, 136)
SHADOW = (4, 6, 10)
WOOD = (39, 46, 58)
WOOD_LINE = (49, 59, 73)
CARD_FILL = (226, 217, 199)
CARD_DARK = (29, 34, 42)

CN_REGULAR = r"C:\Windows\Fonts\msyh.ttc"
CN_BOLD = r"C:\Windows\Fonts\msyhbd.ttc"
MONO = r"C:\Windows\Fonts\consola.ttf"

_FONT_CACHE: dict[tuple[int, bool], ImageFont.FreeTypeFont] = {}


def font(size: float, bold: bool = False) -> ImageFont.FreeTypeFont:
    key = (int(round(size * S)), bold)
    if key not in _FONT_CACHE:
        _FONT_CACHE[key] = ImageFont.truetype(CN_BOLD if bold else CN_REGULAR, key[0])
    return _FONT_CACHE[key]


def sc(v: float) -> int:
    return int(round(v * S))


def pt(x: float, y: float) -> tuple[int, int]:
    return sc(x), sc(y)


def txt(d: ImageDraw.ImageDraw, x: float, y: float, s: str, size: float, fill=TEXT, bold=False,
        anchor="la", stroke=0, stroke_fill=BG) -> None:
    f = font(size, bold)
    if stroke:
        d.text(pt(x, y), s, font=f, fill=fill, anchor=anchor,
               stroke_width=sc(stroke), stroke_fill=stroke_fill)
    else:
        d.text(pt(x, y), s, font=f, fill=fill, anchor=anchor)


def text_width(s: str, size: float, bold=False) -> float:
    return font(size, bold).getlength(s) / S


def rrect(d, box, radius, fill=None, outline=None, width=1):
    d.rounded_rectangle([sc(box[0]), sc(box[1]), sc(box[2]), sc(box[3])],
                        radius=sc(radius), fill=fill, outline=outline, width=max(1, sc(width)))


def rect(d, box, fill=None, outline=None, width=1):
    d.rectangle([sc(box[0]), sc(box[1]), sc(box[2]), sc(box[3])],
                fill=fill, outline=outline, width=max(1, sc(width)))


def line(d, points, fill, width=1):
    d.line([pt(x, y) for x, y in points], fill=fill, width=max(1, sc(width)), joint="curve")


def poly(d, points, fill=None, outline=None, width=1):
    pts = [pt(x, y) for x, y in points]
    d.polygon(pts, fill=fill)
    if outline is not None:
        d.line(pts + [pts[0]], fill=outline, width=max(1, sc(width)), joint="curve")


def ellipse(d, cx, cy, rx, ry, fill=None, outline=None, width=1):
    d.ellipse([sc(cx - rx), sc(cy - ry), sc(cx + rx), sc(cy + ry)],
              fill=fill, outline=outline, width=max(1, sc(width)))


def dashed_line(d, p1, p2, fill, width=1.5, dash=12, gap=9):
    x1, y1 = p1
    x2, y2 = p2
    dx, dy = x2 - x1, y2 - y1
    length = math.hypot(dx, dy)
    if length <= 0:
        return
    ux, uy = dx / length, dy / length
    pos = 0.0
    while pos < length:
        end = min(pos + dash, length)
        d.line([pt(x1 + ux * pos, y1 + uy * pos), pt(x1 + ux * end, y1 + uy * end)],
               fill=fill, width=max(1, sc(width)))
        pos += dash + gap


def dashed_rect(d, box, fill, width=1.5, dash=12, gap=9):
    x1, y1, x2, y2 = box
    dashed_line(d, (x1, y1), (x2, y1), fill, width, dash, gap)
    dashed_line(d, (x2, y1), (x2, y2), fill, width, dash, gap)
    dashed_line(d, (x2, y2), (x1, y2), fill, width, dash, gap)
    dashed_line(d, (x1, y2), (x1, y1), fill, width, dash, gap)


def arrow(d, p1, p2, fill, width=1.8, head=9):
    x1, y1 = p1
    x2, y2 = p2
    dx, dy = x2 - x1, y2 - y1
    length = math.hypot(dx, dy)
    if length <= 0:
        return
    ux, uy = dx / length, dy / length
    px, py = -uy, ux
    line(d, [p1, p2], fill, width)
    base = (x2 - ux * head, y2 - uy * head)
    poly(d, [p2, (base[0] + px * head * 0.48, base[1] + py * head * 0.48),
             (base[0] - px * head * 0.48, base[1] - py * head * 0.48)], fill=fill)


def pill(d, x, y, s, size, fg, bg=PANEL_2, border=None, pad_x=16, pad_y=8, bold=False):
    w = text_width(s, size, bold)
    box = (x, y, x + w + pad_x * 2, y + size + pad_y * 2 + 2)
    rrect(d, box, 9, fill=bg, outline=border, width=1.5)
    txt(d, (box[0] + box[2]) / 2, (box[1] + box[3]) / 2, s, size, fg, bold, anchor="mm")
    return box


def local_points(basis, cx, cy, pts, scale=1.0):
    ux, uy, vx, vy = basis
    return [(cx + scale * (u * ux + v * vx), cy + scale * (u * uy + v * vy)) for u, v in pts]


def ellipse_local(center_u, center_v, ru, rv, n=28):
    return [(center_u + math.cos(2 * math.pi * i / n) * ru,
             center_v + math.sin(2 * math.pi * i / n) * rv) for i in range(n)]


def basis_from_angle(ang):
    ux, uy = math.cos(ang), math.sin(ang)
    return ux, uy, -uy, ux


def draw_lamp_silhouette(d, cx, cy, scale, basis, fill):
    base = local_points(basis, cx, cy, ellipse_local(-0.38, 0, 0.08, 0.26), scale)
    stem = local_points(basis, cx, cy, [(-0.33, -0.055), (0.17, -0.055), (0.17, 0.055), (-0.33, 0.055)], scale)
    shade = local_points(basis, cx, cy, [(0.08, -0.38), (0.37, -0.16), (0.37, 0.16), (0.08, 0.38)], scale)
    cap = local_points(basis, cx, cy, ellipse_local(0.42, 0, 0.035, 0.10), scale)
    for part in (base, stem, shade, cap):
        poly(d, part, fill=fill)


def draw_cup_silhouette(d, cx, cy, scale, basis, fill, handle_width):
    saucer = local_points(basis, cx, cy, ellipse_local(-0.36, 0, 0.055, 0.31), scale)
    body = local_points(basis, cx, cy, [(-0.32, -0.19), (-0.32, 0.19), (0.08, 0.28), (0.08, -0.28)], scale)
    for part in (saucer, body):
        poly(d, part, fill=fill)
    ring = local_points(basis, cx, cy, ellipse_local(-0.12, 0.39, 0.115, 0.135), scale)
    d.line([pt(x, y) for x, y in ring + [ring[0]]], fill=fill, width=max(1, sc(handle_width)), joint="curve")


def draw_blinds_silhouette(d, cx, cy, w, h, fill, bars=6):
    """Front-view blinds card: horizontal slats."""
    top = cy - h / 2
    for i in range(bars):
        yy = top + h * (0.12 + i * 0.76 / (bars - 1))
        rrect(d, (cx - w * 0.34, yy - h * 0.032, cx + w * 0.34, yy + h * 0.032), 2, fill=fill)


def draw_board_front_icon(d, kind, cx, cy, w, h, accent):
    rrect(d, (cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2), 5, fill=(14, 19, 28), outline=accent, width=1.6)
    if kind == "A":
        draw_blinds_silhouette(d, cx, cy, w, h, (242, 246, 252), bars=6)
    elif kind == "B":
        draw_lamp_silhouette(d, cx, cy + 2, h * 0.52, (0, -1, 1, 0), (242, 246, 252))
    elif kind == "C":
        draw_cup_silhouette(d, cx - 2, cy + 2, h * 0.46, (0, -1, 1, 0), (242, 246, 252), 3.2)


def search_light_icon(d, x, y, r=21):
    ellipse(d, x, y, r, r, fill=(255, 182, 70))
    ellipse(d, x, y, r * 0.48, r * 0.48, fill=(255, 247, 221))
    for i in range(8):
        a = i * math.pi / 4 + math.pi / 8
        line(d, [(x + math.cos(a) * (r + 6), y + math.sin(a) * (r + 6)),
                 (x + math.cos(a) * (r + 13), y + math.sin(a) * (r + 13))], (255, 190, 80), 2.2)


def camera_icon(d, x, y, scale=1.0, color=CYAN, lens_down=False):
    # x,y = center of the body; lens is on the lower edge if lens_down else centered as a tiny lens ring.
    bw, bh = 54 * scale, 30 * scale
    rrect(d, (x - bw / 2, y - bh / 2, x + bw / 2, y + bh / 2), 6 * scale, fill=(15, 25, 37), outline=color, width=2)
    rect(d, (x - bw * 0.18, y - bh * 0.72, x + bw * 0.12, y - bh * 0.50), fill=color)
    if lens_down:
        ellipse(d, x, y + bh / 2 + 2 * scale, 9 * scale, 9 * scale, fill=(15, 25, 37), outline=color, width=2)
        ellipse(d, x, y + bh / 2 + 2 * scale, 4.2 * scale, 4.2 * scale, fill=color)
    else:
        ellipse(d, x, y, 10 * scale, 10 * scale, fill=(15, 25, 37), outline=color, width=2)
        ellipse(d, x, y, 4.2 * scale, 4.2 * scale, fill=color)


def make_base():
    im = Image.new("RGBA", (W * S, H * S), BG + (255,))
    d = ImageDraw.Draw(im)
    return im, d


def draw_header(d):
    rect(d, (62, 55, 70, 101), fill=AMBER)
    txt(d, 86, 47, "场景投影改法示意", 58, TEXT, True)
    txt(d, 86, 129,
        "默认方案：投影光复用现有 KeyLight，不额外加第二盏主光；剪影板竖直、悬空在左上角镜头外，真实阴影投入画面。",
        22, MUTED)
    pill(d, 2018, 55, "概念图 · 待检阅", 22, AMBER, bg=(34, 28, 18), border=(120, 91, 48), bold=True)


def draw_top_view(im, d):
    # Panel
    rrect(d, (60, 216, 1495, 1128), 18, fill=PANEL, outline=STROKE, width=1.5)
    txt(d, 94, 238, "俯视｜桌面平面", 31, TEXT, True)
    txt(d, 94, 283, "屏幕上方 = 桌面远端；虚线内是镜头画面；剪影板全部在画面外、悬在光路里", 19, MUTED)

    # Geometry
    frame = (340, 470, 1370, 1049)
    table = (440, 555, 1270, 960)
    light = (128, 360)
    targets = {"A": (735, 650), "B": (800, 790), "C": (570, 850)}
    colors = {"A": CYAN, "B": AMBER, "C": GREEN}
    board_t = 0.26

    # Table first
    rrect(d, table, 14, fill=WOOD, outline=(76, 92, 113), width=1.5)
    rng = __import__("random").Random(20261220)
    for i in range(10):
        yy = rng.uniform(table[1] + 16, table[3] - 16)
        x1 = rng.uniform(table[0] + 20, table[0] + 220)
        x2 = rng.uniform(table[2] - 240, table[2] - 18)
        col = WOOD_LINE if i % 2 == 0 else (33, 40, 51)
        line(d, [(x1, yy), (x2, yy + rng.uniform(-9, 9))], col, 1.1)
    for kx, ky in ((1000, 635), (672, 884)):
        ellipse(d, kx, ky, 46, 15, outline=(33, 39, 50), width=1.4)
        ellipse(d, kx + 6, ky, 18, 6, outline=(33, 39, 50), width=1.2)
    txt(d, 454, 568, "桌面", 17, (128, 145, 166), stroke=1.5, stroke_fill=WOOD)

    # Clue card (drawn before shadows so they can fall on it)
    card = (744, 602, 824, 730)
    rrect(d, card, 5, fill=CARD_FILL, outline=CARD_DARK, width=1.6)
    rrect(d, (753, 612, 815, 666), 2, fill=(122, 132, 139), outline=(60, 67, 74), width=1)
    line(d, [(760, 626), (808, 626)], (210, 214, 217), 1.2)
    line(d, [(760, 638), (800, 638)], (194, 199, 203), 1.2)
    line(d, [(760, 650), (804, 650)], (178, 184, 190), 1.2)
    txt(d, 784, 681, "线 索", 15, (45, 51, 59), True, anchor="ma")
    line(d, [(756, 708), (812, 708)], (151, 143, 126), 1)
    txt(d, 784, 714, "CLUE", 10, (110, 100, 85), True, anchor="ma")

    # Translucent light cone (composite before shadow layer)
    cone = Image.new("RGBA", im.size, (0, 0, 0, 0))
    cd = ImageDraw.Draw(cone)
    poly(cd, [light, (1270, 565), (470, 958)], fill=(255, 187, 84, 20))
    im = Image.alpha_composite(im, cone)
    d = ImageDraw.Draw(im)

    # Frame (visible camera range)
    dashed_rect(d, frame, CYAN, 2.2, dash=15, gap=10)
    # corner ticks
    for cx, cy, sx, sy in ((frame[0], frame[1], 1, 1), (frame[2], frame[1], -1, 1),
                           (frame[0], frame[3], 1, -1), (frame[2], frame[3], -1, -1)):
        line(d, [(cx, cy), (cx + 24 * sx, cy)], CYAN, 2.4)
        line(d, [(cx, cy), (cx, cy + 24 * sy)], CYAN, 2.4)
    txt(d, 354, 478, "镜头可见范围", 16, CYAN, stroke=1.6, stroke_fill=BG)

    # Camera above center
    cam_x = (frame[0] + frame[2]) / 2
    camera_icon(d, cam_x, 436, 0.86, lens_down=True)
    txt(d, cam_x + 42, 425, "Main Camera（正上方 · 俯拍）", 17, (157, 211, 235), stroke=1.2, stroke_fill=BG)

    # Rays (light -> target) and boards outside the frame
    board_info = {}
    for key in ("A", "B", "C"):
        tx, ty = targets[key]
        dx, dy = tx - light[0], ty - light[1]
        length = math.hypot(dx, dy)
        ux, uy = dx / length, dy / length
        dashed_line(d, light, (tx, ty), (193, 151, 77), 1.5, dash=13, gap=9)
        bx, by = light[0] + dx * board_t, light[1] + dy * board_t
        vx, vy = -uy, ux
        half = 19
        board_info[key] = ((bx, by), (bx + vx * half, by + vy * half), (bx - vx * half, by - vy * half))

    # Shadow overlay
    shadow = Image.new("RGBA", im.size, (0, 0, 0, 0))
    sd = ImageDraw.Draw(shadow)
    shadow_color = (5, 7, 11, 238)

    # A: blinds shadow - bars across the ray, spaced along the ray
    ang_a = math.atan2(targets["A"][1] - light[1], targets["A"][0] - light[0])
    ux, uy, vx, vy = basis_from_angle(ang_a)
    ax, ay = targets["A"]
    for i in range(-3, 4):
        offset = i * 25
        p1 = (ax + ux * offset - vx * 88, ay + uy * offset - vy * 88)
        p2 = (ax + ux * offset + vx * 88, ay + uy * offset + vy * 88)
        sd.line([pt(*p1), pt(*p2)], fill=shadow_color, width=sc(9.5))

    # B: table lamp shadow
    ang_b = math.atan2(targets["B"][1] - light[1], targets["B"][0] - light[0])
    draw_lamp_silhouette(sd, targets["B"][0], targets["B"][1], 150, basis_from_angle(ang_b), shadow_color)

    # C: tea cup shadow
    ang_c = math.atan2(targets["C"][1] - light[1], targets["C"][0] - light[0])
    draw_cup_silhouette(sd, targets["C"][0], targets["C"][1], 140, basis_from_angle(ang_c), shadow_color,
                        handle_width=10)

    shadow = shadow.filter(ImageFilter.GaussianBlur(radius=sc(2.4)))
    im = Image.alpha_composite(im, shadow)
    d = ImageDraw.Draw(im)

    # Card label
    arrow(d, (905, 584), (826, 611), CYAN, 1.6, 8)
    txt(d, 916, 566, "卡牌也会接影", 18, (187, 228, 246), stroke=1.5, stroke_fill=BG)

    # Real-shadow label + arrow
    arrow(d, (927, 811), (824, 803), (180, 193, 211), 1.6, 8)
    txt(d, 938, 796, "真实阴影", 20, TEXT, True, stroke=1.4, stroke_fill=BG)

    # Boards in top view = short colored line segments, perpendicular to rays.
    # Letters are carried by the inset, so the top-left corner stays uncluttered.
    for key in ("A", "B", "C"):
        center, p1, p2 = board_info[key]
        line(d, [p1, p2], colors[key], 8)
        line(d, [p1, p2], (245, 250, 255), 2.2)
        ellipse(d, center[0], center[1], 4, 4, fill=colors[key])

    # Light source label
    search_light_icon(d, *light, r=20)
    rrect(d, (62, 390, 252, 454), 9, fill=(17, 22, 32), outline=(93, 74, 43), width=1.4)
    txt(d, 76, 397, "斜向投影光", 21, AMBER, True)
    txt(d, 76, 425, "建议复用 KeyLight", 16, MUTED)

    # "off camera" callout
    rrect(d, (68, 520, 330, 628), 10, fill=PANEL_3, outline=(91, 71, 42), width=1.4)
    txt(d, 84, 530, "镜头外 · 左上角", 20, AMBER, True)
    for i, key in enumerate(("A", "B", "C")):
        ellipse(d, 94 + i * 25, 573, 9, 9, fill=colors[key])
        txt(d, 94 + i * 25, 573, key, 12, (18, 23, 32), True, anchor="mm")
    txt(d, 160, 562, "剪影板悬在光路中", 18, TEXT)
    txt(d, 84, 594, "不接触桌面", 18, TEXT)

    # Inset: board front view
    rrect(d, (1150, 238, 1450, 398), 12, fill=PANEL_2, outline=STROKE, width=1.3)
    txt(d, 1166, 248, "剪影板正视（白 = 遮光）", 16, TEXT, True)
    for key, cx in (("A", 1190), ("B", 1262), ("C", 1334)):
        draw_board_front_icon(d, key, cx, 316, 52, 78, colors[key])
        txt(d, cx, 363, key, 15, colors[key], True, anchor="ma")

    # Legend
    txt(d, 84, 648, "图例", 19, TEXT, True)
    ly = 686
    dashed_line(d, (84, ly), (146, ly), AMBER, 2, dash=9, gap=6)
    txt(d, 160, ly - 12, "光线（斜向）", 17, MUTED)
    line(d, [(84, ly + 36), (110, ly + 32)], CYAN, 7)
    line(d, [(112, ly + 32), (138, ly + 36)], GREEN, 7)
    txt(d, 160, ly + 24, "剪影板（俯视 = 一条线）", 17, MUTED)
    rrect(d, (88, ly + 58, 142, ly + 74), 4, fill=SHADOW, outline=(42, 49, 61), width=1)
    txt(d, 160, ly + 58, "真实阴影", 17, MUTED)
    dashed_line(d, (84, ly + 100), (146, ly + 100), CYAN, 1.8, dash=10, gap=6)
    txt(d, 160, ly + 88, "镜头画面边界", 17, MUTED)

    # Caption
    txt(d, 94, 1086,
        "俯视里，竖直的剪影板投影成一条线；板的底边必须离开桌面，否则影子根部会留在画面外。",
        18, (190, 202, 220))
    return im


def draw_side_view(im, d):
    # Panel
    rrect(d, (1515, 216, 2340, 785), 18, fill=PANEL, outline=STROKE, width=1.5)
    txt(d, 1548, 238, "侧视｜沿光路剖开", 31, TEXT, True)
    txt(d, 1548, 283, "剪影板竖直、悬空；相机看不到它，它只负责把光挡成影子", 19, MUTED)

    light = (1582, 340)
    cam = (1957, 340)
    lens = (1957, 372)
    desk_y = 690
    frame_l, frame_r = 1730, 2185
    board_x = 1697
    board_top, board_bottom = 440, 590

    # Desk
    rrect(d, (1524, desk_y, 2330, desk_y + 16), 4, fill=WOOD, outline=(86, 102, 123), width=1.4)
    for xx in range(1580, 2300, 120):
        line(d, [(xx, desk_y + 8), (xx + 72, desk_y + 8)], (34, 41, 52), 1.0)

    # Shadow landing x range from ray slopes
    slope_top = (board_top - light[1]) / (board_x - light[0])
    slope_bottom = (board_bottom - light[1]) / (board_x - light[0])
    land_left = board_x + (desk_y - board_bottom) / slope_bottom
    land_right = board_x + (desk_y - board_top) / slope_top

    # Translucent beam
    beam = Image.new("RGBA", im.size, (0, 0, 0, 0))
    bd = ImageDraw.Draw(beam)
    poly(bd, [light, (land_left, desk_y), (land_right, desk_y)], fill=(255, 185, 82, 38))
    im = Image.alpha_composite(im, beam)
    d = ImageDraw.Draw(im)

    # Camera frustum
    dashed_line(d, lens, (frame_l, desk_y), CYAN, 1.8, dash=13, gap=8)
    dashed_line(d, lens, (frame_r, desk_y), CYAN, 1.8, dash=13, gap=8)
    # frame ticks at desk
    for xx in (frame_l, frame_r):
        line(d, [(xx, desk_y - 8), (xx, desk_y + 24)], CYAN, 2)

    # Real rays through board edges
    dashed_line(d, light, (land_left, desk_y), (238, 184, 91), 2, dash=13, gap=8)
    dashed_line(d, light, (land_right, desk_y), (238, 184, 91), 2, dash=13, gap=8)

    # Shadow segment on desk
    line(d, [(land_left, desk_y + 2), (land_right, desk_y + 2)], SHADOW, 13)
    line(d, [(land_left, desk_y + 2), (land_right, desk_y + 2)], (12, 16, 22), 11)

    # Board (vertical, suspended) with glow
    glow = Image.new("RGBA", im.size, (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.rounded_rectangle([sc(board_x - 14), sc(board_top - 6), sc(board_x + 14), sc(board_bottom + 6)],
                         radius=sc(8), fill=(92, 208, 255, 120))
    glow = glow.filter(ImageFilter.GaussianBlur(radius=sc(8)))
    im = Image.alpha_composite(im, glow)
    d = ImageDraw.Draw(im)
    rrect(d, (board_x - 7, board_top, board_x + 7, board_bottom), 3, fill=CYAN, outline=(223, 247, 255), width=1.5)
    line(d, [(board_x, board_top + 10), (board_x, board_bottom - 10)], (36, 103, 137), 2)

    # Light + camera icons
    search_light_icon(d, *light, r=19)
    camera_icon(d, cam[0], cam[1], 0.9, lens_down=True)
    txt(d, 1618, 306, "投影光", 20, AMBER, True, stroke=1.4, stroke_fill=BG)
    txt(d, 1618, 332, "建议复用 KeyLight", 15, MUTED, stroke=1.2, stroke_fill=BG)
    txt(d, 1992, 322, "相机（俯拍）", 18, (157, 211, 235), stroke=1.2, stroke_fill=BG)
    txt(d, 2012, 500, "相机视锥", 15, CYAN_SOFT, stroke=1.0, stroke_fill=BG)

    # Board annotations
    txt(d, 1532, 452, "A 剪影板", 21, CYAN, True, stroke=1.4, stroke_fill=BG)
    txt(d, 1532, 482, "贴图垂直桌面", 17, TEXT, stroke=1.2, stroke_fill=BG)
    txt(d, 1532, 510, "板底悬空", 17, TEXT, stroke=1.2, stroke_fill=BG)

    # Desk labels / shadow label
    txt(d, 2248, 700, "桌面", 16, MUTED, stroke=1.2, stroke_fill=BG)
    txt(d, 1596, 718, "镜头外", 16, AMBER, stroke=1.2, stroke_fill=BG)
    txt(d, 1995, 718, "镜头画面内", 16, CYAN, stroke=1.2, stroke_fill=BG)
    arrow(d, (1790, 724), (1832, 699), (207, 218, 235), 1.5, 7)
    txt(d, 1796, 728, "真实阴影", 18, TEXT, True, stroke=1.2, stroke_fill=BG)

    # Screen-range bracket
    by = 750
    line(d, [(frame_l, by), (frame_l, by - 8)], CYAN, 1.5)
    line(d, [(frame_r, by), (frame_r, by - 8)], CYAN, 1.5)
    line(d, [(frame_l, by), (frame_r, by)], CYAN_SOFT, 1.3)
    txt(d, (frame_l + frame_r) / 2, by + 5, "镜头拍到的桌面范围", 15, (151, 190, 208), anchor="ma")
    return im


def draw_meaning(d):
    rrect(d, (1515, 800, 2340, 1128), 18, fill=PANEL, outline=STROKE, width=1.5)
    txt(d, 1548, 818, "这样改意味着什么", 29, TEXT, True)
    lines = [
        ("阴影由真实 Shadow Map 产生，竖板用 Alpha Clip 抠出剪影", CYAN),
        ("软硬与深浅来自灯光：半径 / 阴影设置 / 板距 / 强度", AMBER),
        ("影子落点由灯位、板位和板尺寸决定，可以连续调节", GREEN),
        ("卡牌、报纸、笔记本都会自然接影；UI 不受影响", CYAN),
    ]
    y = 868
    for s, col in lines:
        ellipse(d, 1562, y + 13, 5, 5, fill=col)
        txt(d, 1580, y, s, 20, TEXT)
        y += 47
    # highlighted design assumption
    rrect(d, (1548, 1057, 2306, 1108), 9, fill=(39, 31, 19), outline=(121, 91, 46), width=1.3)
    ellipse(d, 1571, 1082, 5, 5, fill=AMBER)
    txt(d, 1588, 1068, "默认建议：投影光直接复用 KeyLight，不再新增第二盏主光", 19, AMBER, True)


def draw_bottom(d):
    rrect(d, (60, 1148, 2340, 1542), 18, fill=PANEL, outline=STROKE, width=1.5)
    txt(d, 94, 1163, "和现有系统的衔接", 28, TEXT, True)
    x_positions = [84, 841, 1598]
    card_w = 718
    top, bottom = 1210, 1512
    cards = [
        ("01", "保留", CYAN, [
            "遮罩美术（5 个地点现有贴图）",
            "地点切换、投影开关",
            "按地点的灯光基准（S00 中心亮度）",
        ]),
        ("02", "改造", AMBER, [
            "移除桌面阴影 Quad 与 SceneProjectionShadow",
            "遮罩改贴竖直板：ShadowCaster + Alpha Clip",
            "KeyLight 改为从左上斜射",
            "摆位工具改为：灯位 / 板位 / 板尺寸与朝向",
        ]),
        ("03", "关键注意", ORANGE, [
            "剪影板必须悬空在灯和桌面之间",
            "板底若贴桌且在画面外，影子根部会被画面裁掉",
            "板离桌越远：影子越大、边缘越软",
        ]),
    ]
    for x, (num, title, accent, bullets) in zip(x_positions, cards):
        rrect(d, (x, top, x + card_w, bottom), 13, fill=PANEL_2, outline=STROKE, width=1.2)
        rect(d, (x, top + 16, x + 5, top + 50), fill=accent)
        txt(d, x + 24, top + 16, num, 18, accent, True)
        txt(d, x + 64, top + 10, title, 24, TEXT, True)
        y = top + 66
        size = 20.0
        while size > 17 and max(text_width(s, size) for s in bullets) > card_w - 72:
            size -= 0.5
        for s in bullets:
            ellipse(d, x + 33, y + 13, 4.5, 4.5, fill=accent)
            txt(d, x + 48, y, s, size, (218, 226, 238))
            y += 43


def main():
    im, d = make_base()
    draw_header(d)
    im = draw_top_view(im, d)
    d = ImageDraw.Draw(im)
    im = draw_side_view(im, d)
    d = ImageDraw.Draw(im)
    draw_meaning(d)
    draw_bottom(d)
    # footer
    txt(d, 84, 1562, "示意不按比例｜只表达 光源 — 剪影板 — 桌面 — 镜头 的位置关系", 16, DIM)
    txt(d, 2316, 1562, "概念图 v1", 16, DIM, anchor="ra")
    im = im.resize((W, H), Image.Resampling.LANCZOS).convert("RGB")
    im.save(OUT_PATH)
    print(OUT_PATH)


if __name__ == "__main__":
    main()
