# 交接说明（3D 版起点）

> 这份文档是给"下一个对话里的 AI"看的：读完它就能知道这个项目是什么、已经有什么、还差什么、以及 2D 版踩过的坑。
> 上一次工作区是 `CoolingGame`（2D / UGUI 版，已可通关但表现层放弃）；现在是 `CoolingGame3D`，**只重写表现层，玩法和内容沿用**。

---

## 1. 这是什么项目

《迷城双探》——桌面卡牌推理游戏。侦探的桌子就是界面：

- 场景、物品、人物都是桌上的卡；
- 把资料**拖到台灯下**看细节、把证据**拖到人身上**问话、把牌**拖到地点上**前往；
- 线索自动进笔记本，最后在问题页上结案。

2D 版已完成第一章并通关。现在换成 3D 桌面（正交相机 + 薄盒卡牌 + 真实灯光阴影），UI 面板（笔记本/对话/报纸）继续用 UGUI 叠在 Canvas 上。

---

## 2. 已就位 / 待写

| 内容 | 状态 | 位置 |
|---|---|---|
| 规则与数据层（纯 C#，无引擎依赖） | ✅ 已迁移 | `Assets/Scripts/Core/` |
| 第一章全部内容（卡/线索/配方/阶段/问题页） | ✅ | `Core/Samples/Chapter1Case.cs` |
| 剧情 253 句 / 报纸 3 篇 | ✅ | `Core/Samples/Chapter1Dialogue.cs`、`Chapter1Newspapers.cs` |
| 45 个 EditMode 测试 | ✅ | `Assets/Tests/EditMode/` |
| 内容导入工具（xlsx / xml → JSON） | ✅ | `Assets/Editor/ContentImporter.cs` 等 |
| 剧本编辑器 / 案件流程图 | ✅ | `Assets/Editor/DialogueEditorWindow.cs`、`CaseGraphWindow.cs` |
| 剧本模板 XML | ✅ | `Documents/剧本模板.xml` |
| 运行时数据 JSON | ✅ | `Assets/Resources/Cases/*.json` |
| 美术资产（2D 立绘/道具/UI） | ✅ | `GameArt/`（还没进 `Assets/`） |
| **表现层（桌面 3D、拖拽、翻牌、灯下、对话 UI…）** | ❌ 要重写 | — |

**重要**：Core 的 `CaseSession` 已经把所有规则做完了（配方的命中/优先级、阶段推进、问题页判定、事件通知）。表现层**只管画和输入**，不要在里面写规则。

---

## 3. 核心 API 速查（表现层要用的）

```csharp
var session = new CaseSession(Chapter1Case.Build());   // 或在 Editor 里读 Chapter1Case.asset
session.Perform(cardId, ActionKind.Investigate, contextCardIds);  // 返回 ActionResult
session.Reveal(cardId);                 // 翻牌
session.SetDetective("MP01");           // 换办案人
session.PlaceAnswer(pageId, slotId, cardId);  // 答题
session.GetActions(cardId);             // 这张牌现在能做什么（含 IsAvailable / 原因）
session.Cards / ActiveDetectiveId / CurrentStageId / CurrentSceneId / QuestionBook
```

事件（表现层订阅，不要在 Core 里加引擎代码）：

```
CardArrived, CardRevealed, ClueRecorded, FlagSet, TimeChanged,
ActionResolved, CaseFilled, DetectiveChanged, SceneChanged, StageEntered,
QuestionPageCompleted, NewspaperTriggered
```

数据入口：`CaseDefinition`（卡/线索/配方/阶段/场景/问题页/剧情/报纸/办案人）。
运行时优先读 `Assets/Resources/Cases/Chapter1Dialogues.json` 与 `Chapter1Newspapers.json`（JSON 覆盖 C# 里的默认数据），这样改台词不用重编译。

---

## 4. 玩法规格（3D 版必须保持）

| 操作 | 行为 |
|---|---|
| 点背面卡 | 翻牌（有翻转动画） |
| 点正面卡 | 显示该卡说明文字 |
| 拖卡到**台灯光斑**（1 张） | 浮现「调查「卡名」」→ 点它执行 |
| 拖 2–3 张到光斑 | 浮现「比对 N 张」→ 依次尝试组合 |
| 拖证据到**人物卡** | 拿它问这个人（Talk） |
| 拖任意牌到**地点卡** | 拿它去那儿（Go） |
| 拖到空白 | 只是摆放；**越晚放下的越在上面** |
| 点左下立绘 / 按钮 | 切换办案人（只认人物像素，点空气不算） |
| 右上 | 笔记本（线索页 / 问题页 + 结案）、重新开始 |

**规则细节**：
- 人物/地点才是"落点"；物品卡不作为落点（否则玩家随手放牌会误触发）；
- 落在人物/地点上，若该配方不需要附加卡，自动退回"空手前往/问话"；
- 办案人由 `RecipeDefinition.RequiredDetectiveId` 限制（同一张卡换人结果不同）。

---

## 5. 内容规模（第一章）

| 项 | 数量 |
|---|---|
| 卡牌 | 29（地点 5 / 物品 14 / 人物 10） |
| 线索 | 34 |
| 配方 | 30 |
| 阶段 | 3（警局 → 教堂 → 警局） |
| 场景 | 5 |
| 问题页 | 5（Q05 是结案页） |
| 剧情 | 25 段 / 253 句（VN01–VN25） |
| 报纸 | 3 篇 |
| 最短通关 | 16 次行动 / 22 条线索 |

---

## 6. 3D 表现规格（目标）

| 项 | 建议 |
|---|---|
| 相机 | **正交**（避免边缘卡牌变形），俯角 15–25° |
| 卡牌 | **薄立方体**（scale.y≈0.01）。Quad 是单面、没有体积，**投影出不来** |
| 桌面 | 3D Plane + 木纹贴图 |
| 台灯 | Point Light（暖色）+ Soft Shadow；光斑可用 Light Cookie 或贴花 |
| 抬起 | 抬高 Y + 放大 + 轻微倾斜；影子随高度变化（3D 自然产生，比 2D 贴图准） |
| UI | 笔记本 / 对话 / 报纸继续 UGUI（Screen Space Overlay），不要 3D 化 |
| 拾取 | `Physics.Raycast` → 与桌面平面求交 → 移动 transform |

2D 版的参数可作起点（需在 3D 里重调）：抬起缩放 1.12、倾斜 −2.5°、抬起 0.13s、落下 0.16s。

---

## 7. 协作约定（上一轮和项目负责人谈定的）

| 类型 | 谁定 | AI 做什么 |
|---|---|---|
| 手感（拖拽重量/动画节奏/回弹/镜头） | **人** | 提供**运行时调参面板**，参数外置，不写死在代码里 |
| 剧情/文案 | **人** | 只写结构草案 + 标 `[待确认]`；正文在 `Documents/剧本模板.xml` 里改 |
| 玩法规则 | **人** | 先要一句话规格，再实现 + 测试 |
| 视觉风格 | **人** | 同一处给 2–3 个变体让人选 |
| 基础设施/工具/迁移/测试/文档 | AI 包干 | 可验证的活 |

**硬性要求**：
- 遇到歧义**给选项**（A/B/C + 代价），不要自己拍板；
- 每块工作 **≤1 小时可验收**，让人 run 一遍；
- 所有手感参数进 ScriptableObject 或常数面板，人能自己调。

---

## 8. 2D 版踩过的坑（3D 版别再踩）

| 坑 | 教训 |
|---|---|
| `JsonUtility` **区分大小写** | JSON 键必须与 C# 字段完全一致（`Id` 不是 `id`），否则解析成空 |
| `alphaHitTestMinimumThreshold` 设太早 | 必须在 sprite **加载之后**设置，且纹理开 Read/Write |
| 父级 `Image.raycastTarget=true` | 会挡住子元素/底下的卡；不需要点击的容器要关掉 |
| `Destroy` 是延迟的 | 清空列表要 `SetParent(null)` 再 Destory，否则同帧内旧对象仍在层级里（会重复计数、位置写到已销毁对象） |
| 美术图的大透明边 | 对话框图上下有 39%/25% 透明边，直接拉伸会导致文字跑到框外；先裁到可见区 |
| 拖拽与 Button 冲突 | 卡片上的 Button 会和拖拽抢事件，拖拽阈值/顺序要处理 |
| 2D 影子靠贴图模拟 | 角度和距离容易假；3D 用真实光照后这个问题自然消失 |
| XLSX 读取 | 共享字符串要按 `t="s"` 判断，纯数字单元格（年份）不是索引 |

---

## 9. 建议的第一步

**先做 Spike，不要一次性铺开**：

1. 新建场景：3D 桌面 Plane + 台灯（Point Light，Soft Shadow）+ 正交相机；
2. 生成 5 张卡（薄盒 + 贴 `GameArt/道具一/*.png`），能拿起、拖动、放下；
3. 只验证三件事：影子是否真实、光照是否有层次、拖拽跟不跟手；
4. 手感对了，再迁移"灯下判定 / 翻牌 / 对话 / 笔记本"。

美术文件在 `GameArt/`（还没进 `Assets/`），接进 `Assets/Resources/Art/` 时记得：
- 立绘要开 **Read/Write**（alpha 点击用）；
- 九宫格 UI 图要写 border；
- 道具图当前 320×360，卡面够用；若做放大，需要 1024+。

---

## 10. 文档在哪

| 内容 | 位置 |
|---|---|
| 团队链接（腾讯文档，事实来源） | `Documents/团队链接.md` |
| 第一章元素设定集 | `Documents/第一章游戏元素设定集.xlsx` |
| 第一章文案（剧本/报纸原文） | `Documents/第一章文案.xlsx` |
| 剧本模板（可手写/可版本控制） | `Documents/剧本模板.xml` |
| 第一章数据整理 | `Documents/第一章案件数据表.md` |
| 通关流程 | `Documents/第一章通关流程.md` |
| 项目约定 | `AGENTS.md` |
