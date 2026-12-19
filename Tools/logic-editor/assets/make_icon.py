"""从游戏美术生成编辑器图标。

源图用 `Assets/Art/Icon/版式A_西式圆章雾海_桌面图标_1024x1024.png`。

输出（本目录）：
  icon.png   256×256，带透明通道，给 Qt 用
  icon.ico   多尺寸，给 exe / 快捷方式用

改了源图重跑一次即可：

    python Tools/logic-editor/assets/make_icon.py
"""

from __future__ import annotations

from pathlib import Path

from PIL import Image

HERE = Path(__file__).resolve().parent
PROJECT_ROOT = HERE.parents[2]
SOURCE = (
    PROJECT_ROOT
    / "Assets"
    / "Art"
    / "Icon"
    / "版式A_西式圆章雾海_桌面图标_1024x1024.png"
)

CANVAS = 256
INNER = 238  # 留一点边距，避免贴满被裁


def main() -> int:
    if not SOURCE.exists():
        print(f"找不到源图：{SOURCE}")
        return 1

    image = Image.open(SOURCE).convert("RGBA")
    box = image.getbbox()
    if box:
        image = image.crop(box)

    ratio = min(INNER / image.width, INNER / image.height)
    size = (max(1, round(image.width * ratio)), max(1, round(image.height * ratio)))
    image = image.resize(size, Image.Resampling.LANCZOS)

    canvas = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    canvas.paste(image, ((CANVAS - size[0]) // 2, (CANVAS - size[1]) // 2), image)

    png_path = HERE / "icon.png"
    ico_path = HERE / "icon.ico"
    canvas.save(png_path)
    canvas.save(
        ico_path,
        sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)],
    )
    print(f"{png_path}")
    print(f"{ico_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
