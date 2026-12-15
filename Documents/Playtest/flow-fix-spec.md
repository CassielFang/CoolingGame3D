# 第一章流程修复规格（2026-12-15 团队协作）

本文件是 A（数据/导入）、B1（C# 引擎/测试）、B2（Python 逻辑工具）、C（G+M 面板）四个子代理的共同契约。以本文件和用户确认的裁决为准；发现冲突时停下并在回报中说明，不要自行改动其他代理负责的文件。

## 用户目标与已确认裁决

1. **P0 通关**：`I11`（祭坛彩绘）`Cards.cross_scene=true`，ST3 之后仍可用，R027 才能产出 C34。
2. **G+M 面板 Stage3**：`FocusTestJump.Replay` 先对 `S04` 执行 `Go`（R016，产生 P01/P02/S00），再进行后续交谈；现有步骤停在 ST3 之前就尝试 P01 Talk，必报“这张卡现在无法使用。”。
3. **Q05 之后按设定补齐流程**（详见下方数据契约），并修 I12 导入缺失。
4. **页面流程按设定**：Q03 在 Q04 阶段移除；Q04 完成后移除 Q01/Q02/Q04、添加 Q05；Q04 必须是问题本第一页（Primary）。
5. **开场/转场重排**：开场先黑屏（设定文本：`时间 1894年9月 英国 斯威克东区警长办公室`），然后 ST1 正常开局；进入 ST2 时黑屏 `三天后`；VN04/VN05 从 R001 移到 R002/R003（分别调查 I01/I02）；VN01/VN02 保持现有触发点。
6. **数据差异暂时忽略**：不要修 P07 描述、Q04 文本 0/7、I13 提前可得、R025/R026 拆分、VN03 合并、日期差等，除非上面的流程必需。
7. **用户已确认的裁决**：
   - N03《连环杀手落网》保持 **Q04 完成时（ST2.CompletedNewspaperId）**触发，不挪到 Q05。
   - P08（监牢中的塞德里克）**挪到 Q05 完成后**出现；ST3 不再发 P08。
   - Q05 后“调查 I13”必须执行**现有配方 R030 的 Investigate 动作**才进入结局，不是仅查看卡牌。
8. 不做视觉测试；只做数据、逻辑、单元测试验证。美术/演出表现只记录给用户。

## 引擎扩展契约（固定名称，A/B1/B2 必须一致）

### 1. FlowNodeData 新字段

在 `Assets/Scripts/Core/Model/FlowModel.cs` 的 `FlowNodeData` 中新增：

```csharp
public bool RemoveNonPersonCards;
public bool AddQuestionPagesToFront;
```

Python `Tools/logic-editor/schema.py` 的 `FlowNode` 同步新增同名 snake_case 字段，JSON 输出键必须是 `RemoveNonPersonCards`、`AddQuestionPagesToFront`（遵循现有 alias/serializer 风格），默认均为 `false`，保持旧 JSON 兼容。

语义：

- `RemoveNonPersonCards = true`：进入节点时，**在 GrantCardIds 之前**从桌面/会话中移除所有 `Category != CardCategory.Person` 的卡（Location/Item，包括已收起的旧卡和占位卡），保留人物卡；然后才执行 `GrantCardIds`。因此本节点新发的 I12/I13 不会被误删（设定 R83-R85 要求 I13 在移除旧非人物卡后仍可调查；按“先清旧物品，再发新物品”的意图实现）。
  - C# 核心需要新增事件（建议 `public event Action<IReadOnlyList<string>> CardsRemoved;`）并在 `CaseSession` 中维护 `_cards`/`_orderedCards` 一致；`TableInteraction` 必须订阅并销毁对应 CardView（不能只调用 `ClearCards`，那会销毁人物卡视图）。如果某卡正在播放/发牌中，处理要稳健，不要留下空引用。
  - Python `play.py` 的自动回放状态模拟也要实现同样顺序和移除语义（被移除的非人物卡不可再用；后续 GrantCardIds 仍可重新发放）。
- `AddQuestionPagesToFront = true`：`AddQuestionPageIds` 按给定顺序插入到问题本最前面（而不是追加到末尾）；插完后第一页即 Primary。`QuestionBookModel` 需要新的插入方法或 Add 重载，保持 PageAdded 事件、完成状态同步逻辑正常。
- **行动守卫补充（2026-12-15 Lead 发现）**：`CaseSession.cs` 原 `Perform` 开头 `if (IsCaseFilled)` 会拒绝行动。新流程 Q05 填完进入 ST4（Stage）时 `IsCaseFilled == true` 但尚未 Ending，R030 必须还能执行。因此行动守卫改为仅 `IsEnded`（进入 Ending 后拒绝后续行动）；Python `play.py` 同步。需要测试“Q05 已填但未 Ending 时 R030 可执行”和“Ending 后拒绝行动”。
- `GateKind` 新增 `RecipePerformed`：
  - `CompletedGate.Kind == GateKind.RecipePerformed`，`TargetId` 是配方 Id（如 `R030`）。
  - 语义（2026-12-15 Lead 追加，用户确认场景）：该配方在**当前流程节点进入之后**成功 `Perform` 过（无论是否有卡/线索产出；空产出配方也算）。即进入新节点时重置/快照这一记录（不能是整场会话只要成功过就永久为真）：玩家可能在阶段2提前获得 I13 并执行 R030，但完成 Q05 后仍必须停在 ST4 揭示节点，并在 ST4 再成功执行一次 R030 才进入 ST5。在 `CaseSession.Perform` 成功路径记录 `_performedRecipeIds`，`GateHolds` 查询“本节点内”的记录；Start/进入节点时重置，并检查存档/加载是否需要（项目当前若无持久化则忽略）。
  - `CaseBundle.Validate` 校验 `TargetId` 是已存在配方 Id；`CaseSession` gate 的可达性检查（如果现有 checks 会展开门控）也支持。
  - Python `GateKind` 新增 `RecipePerformed`，schema 校验引用必须是配方 Id；`checks.py` Reachable/门控检查、`play.py` 自动回放、UI 门控编辑控件预览支持；已有 `CardInspected` 语义不变。
- 其他新增字段需在 flow 编辑器/预览/保存加载中不丢字段。

### 2. 目标 flow.json（A 实现，最终数据）

保留节点 Id 含义清晰，采用：

- **ST1**（Stage1，现有）：
  - Enter：保持 `SwitchToSceneId: S00`、`GrantCardIds: [I00]` 等现状；开场黑屏放到 `case.json.OpeningDialogueId` 指向的新增黑屏对话（不再用 ST1.EnterDialogueId，以免序列化/入口顺序歧义）。
  - CompletedGate：`QuestionPageCompleted` Q03。
  - CompletedDialogueId：`VN01`。
  - NextNodeId：`ST2`。
- **ST2**（Stage2，现有）：
  - `SwitchToSceneId: S04`（教堂）。
  - `ClearCards: true`（清空上一阶段手牌）。
  - `GrantCardIds: [MP01, MP02, I10, S04]`。
  - `EnterDialogueId`：新增黑屏对话 Id（建议 `VN27`，Title `第二阶段开场`），内容仅一条 `Kind: "BlackScreen"`、`Text: "三天后"`，其余字段按现有 BlackScreen 行格式留空。
  - `AddQuestionPageIds: [Q04]`，`AddQuestionPagesToFront: true`。
  - `RemoveQuestionPageIds: [Q03]`（替换旧的空列表）。
  - CompletedGate：`QuestionPageCompleted` Q04。
  - CompletedDialogueId：`VN02`。
  - CompletedNewspaperId：`N03`（用户确认保持这里）。
  - NextNodeId：`ST3`。
- **ST3**（Stage2，现有）：
  - `SwitchToSceneId: S00`（警局）。
  - `ClearCards: false`。
  - `GrantCardIds: [I00ST3]`（**不再发 P08**；若需给 ST3 的 I00 占位卡保留，保持 I00ST3）。
  - `AddQuestionPageIds: [Q05]`。
  - `RemoveQuestionPageIds: [Q01, Q02, Q04]`（替换旧的仅 Q04）。
  - CompletedGate：`QuestionPageCompleted` Q05。
  - CompletedDialogueId：null/省略。
  - CompletedNewspaperId：null（N03 已在 ST2 完成时播放）。
  - NextNodeId：`ST4`（揭示节点）。
- **ST4**（Stage2，新增揭示节点，DisplayName 建议 `Q05 后揭示`）：
  - `Kind: Stage`，`CaseStage: Stage2`，`SwitchToSceneId: S00`（已经是 S00，可省略/保留）。
  - `ClearCards: false`。
  - `RemoveNonPersonCards: true`（**在发牌前**清掉上一阶段的旧物品/地点卡，保留人物卡）。
  - `GrantCardIds: [P08, I12, I13, P02]`（P02 已由 R016/R017 发放，重复发应幂等；不要发 I11 之外未要求的卡）。
  - `EnterDialogueId` / `EnterNewspaperId`：无。
  - `CompletedGate`: `{ "Kind": "RecipePerformed", "TargetId": "R030" }`（执行“调查 I13”动作成功）。
  - `CompletedDialogueId`: 无；NextNodeId：`ST5`。
  - 说明：设定 R81-R84 的“出现 P08/I12、I13 出现、P02 出现、移除非人物卡牌”在本节点一次性完成；N03 不在此处播放。
- **ST5**（Ending，替换原 ST4）：
  - `Kind: Ending`，`CaseStage: None`（按现有 Ending 节点格式）。
  - `ClearCards: true`（调查 I13 后清除其他卡牌）。
  - `EnterDialogueId: VN26`（结局对白；VN26 首句配图是 `染血的衣服`，即“放大血衣”）。
  - 无 CompletedGate/NextNodeId。
- `case.json`：`OpeningDialogueId` 改为新增开场黑屏对话 Id（建议 `VN00`，Title `开场`），仅一条 BlackScreen 行 `Text: "时间 1894年9月 英国 斯威克东区警长办公室"`。`ClosingDialogueId` 保持 null。
- 其他页面顺序：ST1 现有 `AddQuestionPageIds` 为 `[]`（保持；Q01/Q02 由配方 R004–R009 等的 `OutputQuestionPageIds` 解锁，Q03 由 R012 解锁），ST2 加 Q04 在前并移除 Q03，于是问题本为 Q04、Q01、Q02 且 Primary=Q04；ST3 进入时移除 Q01/Q02/Q04 并加 Q05，于是问题本仅 Q05。注意：设计 R79 就是在 Q04 完成对话后移除 Q01/Q02/Q04，因此 Q01/Q02 之后无法再完成（这是设定流程本身的取舍）。自动回放/测试不要硬编码 5/5，只验证 Q03→Q04→Q05 与结局 ST5。
- 数据 JSON 必须保持 2 空格缩进、原有键顺序风格；用 Python 写入以防 PowerShell 转义破坏。不要改写无关数据。

## 数据/导入任务（A）

写作用域：`Assets/Resources/Cases/Chapter1/**`、`Tools/logic-editor/importer/**`、`Tools/logic-editor/tests/test_import_merge.py`、`Tools/logic-editor/tests/test_wenan*.py`（如存在）；不要动 `Assets/Scripts/**`、`Assets/Editor/**`、`Tools/logic-editor/schema.py`/`checks.py`/`play.py`/`ui/**`。

1. `Assets/Resources/Cases/Chapter1/cards.json`：I11 的 `CrossScene` 改为 `true`（只改这一项）。
2. **I12 导入**：
   - 在 `Tools/logic-editor/importer/settei.py` 中把 I12 从 `EXCLUDED_CARDS` 移除（保留 P03 排除）；确认 `parse_items` 会解析设定集“调查物品”表的 `画师的短刀` 作为 Item 卡，生成的 Id 为 `I12`、DisplayName `画师的短刀`，描述按设定表，不填 ArtKey（与现有卡一致由 ArtCatalog 映射；美术 `Assets/Art/Cards/裁布刀.png` 已存在）。
   - 更新导入器测试 `test_import_merge.py`：原断言 27 张改为 28 张（I12 计入，P03/SP 排除），并加断言 I12 存在、类别 Item。
   - `Assets/Resources/Cases/Chapter1/cards.json` 直接补上 I12（与导入结果一致）。并更新配方 R020 的 `OutputCardIds`，按设定集组合表 R23 补 `I12`（当前 R020 输出仅 C26/C27/C28）。检查导入器生成 R020 时也会得到 I12；若设定集导入器合并会删改，需同步修正生成逻辑。
   - 注意：R020 是 P02 与 MP01 的 Talk，现有 `ShowDialogueIds: ["VN20"]`、上下文/时间等不变。
3. **flow.json + 对话**按上面的目标契约实现。VN04/VN05 从 R001.ShowDialogueIds 移到 R002/R003（R001 变空数组，R002 为 ["VN04"]，R003 为 ["VN05"]）；其他配方不变。
4. 新增开场/三天后黑屏对话（建议 VN00/VN27，避免复用设计里被合并的 VN03；Id 符合现有校验格式）。对话 JSON 结构照现有 `dialogues.json` 中 BlackScreen 行（字段齐全：Kind/LeftArtKey/RightArtKey/LeftDimmed/RightDimmed/Speaker/Text/ImageArtKey）。Title 可为中文短名。
5. 更新导入器的硬编码流程生成：`settei.py build_flow`（约 708-764）与 `wenan.py` 的 `FLOW_DIALOGUES`（当前 ST1 completed VN01、ST2 completed VN02、ST4 enter 结局；N03 绑定 ST2）以及 `DIALOGUE_BINDINGS`（当前 R001→VN04,VN05）要与新 flow 一致；确保重新导入设定集/文案不会回退本修复。如导入器 `DATE_FIX` 会把新开场 1894 年改成 1895，需为这两条黑屏单独保持设定文本（或确认导入流程路径并不会覆盖手工数据，并在回报中说明）。`wenan.py` 还会生成 `UNTITLED_ID` 结局对白，需确保映射到新 Ending 节点 ST5。
6. 运行 `Tools/logic-editor/.venv/Scripts/python.exe -m pytest Tools/logic-editor/tests/test_import_merge.py -q`（路径用绝对路径）；若需新增针对新 flow 的测试可以加，但不要改 schema/checks 测试文件。
7. 回报：改动文件与关键字段、pytest 结果、任何与契约冲突/未能确认的点。不要提交 git。

## C# 引擎/测试任务（B1）

写作用域：`Assets/Scripts/Core/**`、`Assets/Scripts/Runtime/Presentation/TableInteraction.cs`（及同一流程事件需要的最小 Runtime 文件）、`Assets/Tests/**`、`Assets/Editor/PlaythroughCheck.cs`；不要动数据 JSON、`Assets/Scripts/Focus/**`、`Tools/logic-editor/**`。

1. 实现上面“引擎扩展契约”的三个能力：
   - `FlowNodeData.RemoveNonPersonCards` + 核心移除逻辑 + 事件 + `TableInteraction` 视图处理。
   - `FlowNodeData.AddQuestionPagesToFront` + `QuestionBookModel` 插到最前 + `CaseSession.AddQuestionPage` 支持插前。
   - `GateKind.RecipePerformed` + 会话内成功配方集合 + `GateHolds` + `CaseBundle.Validate` 配方 Id 校验。
   - 确保 `CaseSession.Flow.cs` 的 EnterNode 顺序满足：`RemoveNonPersonCards` 在发牌之前；插前页在移除页之后执行（所有新增页插到最前，保持 AddQuestionPageIds 顺序）；新字段兼容旧数据缺省 false。
   - 注意 `CaseSession.Pages.cs` 自动填充、PageCompleted 边沿、`_completedPageIds` 清理、Primary 事件等；`RemoveNonPersonCards` 移除卡片时不要破坏人物卡和 `_orderedCards`；如果卡已被 park/Consumed 也要保持一致性。
2. 读取（不要改）目标 flow.json 后，确保 `CaseBundle.Validate` 对新增字段与新门控无错误；当前数据在 A 完成前可能仍是旧数据，等 A 提交后再验证。
3. 更新 C# 单元测试 `Assets/Tests/EditMode/SessionPlaythroughTests.cs` 等：按新流程写端到端测试：ST1 → Q03 完成进入 ST2（Q03 移除、Q04 最前、三天后对话、N03 不触发）→ 完成 Q04 进入 ST3（Q01/Q02/Q04 移除、Q05 添加、P08 尚未发放、N03 触发、N03 只触发一次）→ 收集 C34（I11 跨场景）→ 完成 Q05 进入 ST4（旧非人物卡移除、P08/I12/I13/P02 发放、P08 等人物卡保留）→ 执行 R030 调查 I13 → 进入 ST5 Ending（清卡、VN26 请求）。断言 I12 导入、R020 输出 I12、VN04/VN05 绑定。保留/更新现有测试以匹配新数据。
   - 测试中不要依赖 Unity 才能运行的 `CaseJsonLoader`/NUnit 吗？项目现有 EditMode 测试可用 Unity Test Runner；本环境可尝试用与 `Documents/Playtest/harness` 类似的独立 dotnet 编译核心源码 + 手写 JSON 加载器（或引用打包 DLL）验证核心逻辑。尽量实际运行能运行的测试，并在回报中明确哪些只能由 Unity 编辑器运行、为什么；不要声称未运行的 Unity 测试已通过。
   - `dotnet` 路径：`D:\usage\gamer\Unity\Unity6\Editor\Data\DotNetSdk\dotnet.exe`；Python 工具 venv：`Tools/logic-editor/.venv`。Unity 编辑器当前可能已打开，不要长时间阻塞等待。
4. 更新 `Assets/Editor/PlaythroughCheck.cs` 使其按新流程跑通（旧脚本用 P08/I00 在 ST3 直接拿 C34、只到 ST4，需要改为 ST3 按 I11 跨场景走 R027 → Q05 → ST4 → R030 → ST5）；若该脚本只作为编辑器工具可仅做逻辑更新并说明未在 Unity 内执行。
5. 不修改 `Assets/Scripts/Focus/**`，那是 C 的写作用域。回报：实现要点、改动文件、实际运行的测试与结果、未验证风险。

## Python 逻辑/编辑器工具任务（B2）

写作用域：`Tools/logic-editor/schema.py`、`checks.py`、`play.py`、`ui/**`、`Tools/logic-editor/tests/**`（只改与功能相关的测试；不要改 importer 测试，那是 A 的范围）；不要动 `Assets/**`。

1. 按“引擎扩展契约”给 `schema.py` 增加 `RemoveNonPersonCards`、`AddQuestionPagesToFront`、`GateKind.RecipePerformed` 与此前所有字段对应（保持 camelCase JSON 输出与 pydantic 校验风格）；确保未知字段不会静默丢失。`GateKind` 尽量保持与 C# 枚举同名、序列化值完全一致；检查 `checks.py` 门控校验引用、图形/预览逻辑。
2. `checks.py`：新门控的引用校验（R030 存在）、可达性/死锁检查、校验 `RemoveNonPersonCards`/`AddQuestionPagesToFront` 类型和兼容性；不要误报旧数据或新流程。
3. `play.py`：自动回放/状态模拟必须支持：新字段（先移除旧非人物卡再发新卡）、插前页、`RecipePerformed` 门控（空产出也记录）、Q03/Q04/Q05 新流程、I11 跨场景、I12/R020、VN04/VN05 绑定；检查 `play.py` 是否模拟 `ClearCards`/parking 等（以新流程最终能到 Ending 为准，旧数据兼容）。
4. `ui/**`：如果 flow/门控编辑控件、预览中有新字段/新门控的显示或保存路径，补最小支持以保证保存加载不丢字段；不要进行视觉测试/不启动 GUI。纯 import/无头可测的逻辑优先。
5. 运行全部 Python 工具测试：`Tools/logic-editor/.venv/Scripts/python.exe -m pytest Tools/logic-editor/tests -q`，报告结果。注意：A 正在同时改数据/导入器，测试若因数据未就绪失败，区分“我的代码”与“A 未完成”并回报；不要修改 A 的文件。
6. 回报：改动文件、关键 API/字段名、实际 pytest 结果、是否发现规格矛盾。

## G+M 面板任务（C）

写作用域：`Assets/Scripts/Focus/**`；不要动 Core/Runtime/数据/工具。

1. 修 `FocusTestJump.Replay` 的 Stage3 路径：进入 ST2 后、开始 P01/P02 对话之前，先对 `S04` 做 `Go`（R016），拿到 P01/P02/S00；然后按现有步骤完成 Q04 并停在 ST3。确保 Stage2 目标仍然只到 ST2（不额外做 S04 Go，但思考新数据下 ST2 已有 S04 卡，Stage2 面板是否要播放“三天后”黑屏：在 Stage2/Stage3 重载前的回放发生在订阅前，面板手动播放 ST1 完成后的 VN01；新增的 ST2.EnterDialogueId 应在开启自动播放时按顺序补播，避免缺失“三天后”黑屏；如无法从面板代码可靠拿到 ST2 对话 Id 可公开读取 bundle/flow 数据，勿硬编码新 Id 或硬编码剧透文本）。
2. 更新相关注释/枚举说明，避免仍写旧的“P01/P02 已发到桌上”。保持 `ProgressPoint` 枚举与面板按钮兼容（不要随意改枚举值/按钮含义，除非必要）。
3. 不进行视觉测试、不启动 Unity GUI；尽量检查编译正确性（如用 Unity 打开/已有程序集，或仅做代码静态检查）。回报改动文件、关键行、如何验证/未验证项。
4. 之后在 A/B1/B2 完成时可能追加端到端验证任务。

## 通用约束

- 只改各自写作用域；如果必须改别的代理文件，先停下回报，不要编辑。
- 不提交 git、不改 `.gitignore`、不删除现有文件；保留 UTF-8/中文编码与现有 JSON 风格。
- 测试只做逻辑验证，不做视觉测试；不要用截图判断效果。
- 每次运行命令前确认工作目录；不要启动替代服务器或替换运行中的 Unity。
- 回报时列出：改了哪些文件（相对路径）、验证命令与结果、未解决/风险点、需要 lead 裁决的事项。
