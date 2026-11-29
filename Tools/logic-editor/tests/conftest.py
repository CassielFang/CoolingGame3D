"""让 pytest 能直接 import 上一层的 schema.py（本文件只做路径准备）。"""

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
