# 报纸 UI 更新规格（team 共享）

目标：按美术终资产里的版式示意图重做游戏内报纸，替换现在运行时手搭的粗糙排版。只用现有素材、数据与规范，不引入排版库。

参考素材目录：`D:\Data\游戏开发\雷火+上交\美术终资产整理\资产整理_人物与道具\UI_界面与组件\报纸UI`
重点参考图：
- `空白底板与分件\分件素材_可导入PS\01_底纸与框线.png`：干净的 1920x1080 空白底板（无烘焙版画、无文字），是唯一底图。`UI-07_Newspaper_BG.png` 已烘焙 N01 版画，不能用作底图。
- `空白底板与分件\UI-07_Newspaper_字体字号色值标注图.png` 与 `UI-07_Newspaper_预览效果.png`：理想版式与字号/颜色标注。
- `报纸配图_01_砖瓦巷雾夜.png`、`报纸配图_02_警员封锁现场.png`、`报纸配图_03_哥特教堂祭坛.png`：三版 960x720 配图，按报纸 Id 映射。
- `空白底板与分件\分件素材_可导入PS\03_关闭按钮.png`：96x96 关闭按钮。

## 数据/资源契约（A 负责落地）
游戏内资源（资源名即 Resources.Load 路径，不带扩展名）：
- `Assets/Resources/UI/Newspaper/Background.png` ← `01_底纸与框线.png`
- `Assets/Resources/UI/Newspaper/N01.png` ← `报纸配图_01_砖瓦巷雾夜.png`
- `Assets/Resources/UI/Newspaper/N02.png` ← `报纸配图_02_警员封锁现场.png`
- `Assets/Resources/UI/Newspaper/N03.png` ← `报纸配图_03_哥特教堂祭坛.png`
- `Assets/Resources/UI/Newspaper/Close.png` ← `03_关闭按钮.png`
- 导入类型必须是 Sprite（Single、FullRect、pixelsPerUnit 100、alphaIsTransparency on、mipmaps off、maxTextureSize 2048、高质量/不压缩，细线别糊）。由 A 用 Unity Editor API 设置并保存 .meta，之后用 `AssetDatabase.LoadAssetAtPath<Sprite>` 验证。不要改其他资源。

## 布局（B 负责，1920x1080 纸面坐标，左上为原点；底图本身即 1920x1080）
纸面 `Root/Paper` 运行期改为居中 1920x1080（anchor 0.5, pivot 0.5, anchoredPosition 0, sizeDelta 1920x1080），Image 用 `Background`，preserveAspect=true。CanvasScaler 已是 1920x1080，因此以下坐标 1:1 对屏幕。
- 报头：文字框 x=430,y=70,w=1035,h=120，内容“斯威克邮报”，字号 88，香萃积雪宋，`#141313`，居中；字间距约 30-35（TMP characterSpacing，按参考图观感调）。
- 英文副标：x=430,y=202,w=1035,h=24，`THE SWICK POST`，15px，`#5A5856`，居中。
- 左上框（底板已有框线 x≈300..425,y≈185..275）：`EST. 1882 · SWICK`（14px）与 `每日晨刊 · 便士版`（18px），x=310,w=105，居中/左上，`#141313`。
- 右上红框（底板已有框线 x≈1472..1645）：`FRONT PAGE`（14px）与 `头版特刊`（20px），红色 `#8C2323`，居中。
- 卷期行 y≈290：左 `VOL. XIII  NO. 274   |   SWICK, ENGLAND`（15px，x=305,w=760，左对齐）；右 `PRICE: ONE PENNY`（15px，x=1470,w=180，右对齐），`#5A5856`。
- 动态主标题（数据 Title + 《》包裹）：x=305,y=345,w=1350,h=85，香萃积雪宋 50px，`#141313`，居中，自动缩字 min≈28。
- 版画：x=305,y=446,w=641,h=407（与底图框线内区域一致），Image preserveAspect=false 以贴合参考图；按报纸 Id 加载 `N01/N02/N03`。
- 图注：x=305,y=855,w=641,h=22，15px，`#5A5856`，左对齐。映射：N01 `FIG. 1 — BRICK LANE, EAST SWICK IN THE NIGHT FOG`；N02 `FIG. 2 — POLICE CORDON, EAST SWICK`；N03 `FIG. 3 — EAST SWICK CHURCH, MOONLIT ALTAR`。
- 通告框（底板已有框线 x≈305..946,y≈894..984）：标题 `斯威克东区警局治安通告 / POLICE NOTICE`，x=320,y=906,w=600,h=24，20px，寒蝉 Bold，`#8C2323`；正文 x=320,y=932,w=605,h=48，17px，寒蝉 Con Regular，`#2A2827`，两行：“近期夜间浓雾频发，请各位市民尽量减少深夜独行砖瓦巷一带。\n如发现可疑人员或异常线索，请立即向东区警署莫里森警长报告。”
- 右栏：日期行 x=1005,y=450,w=650,h=24，18px，红色，内容=Body 第一行（已含“斯威克邮报 1895年… 头版”）；副标题 x=1005,y=478,w=650,h=40，30px，香萃积雪宋，`#141313`，内容=Body 第二行；正文 x=1005,y=522,w=650,h=462，23px，寒蝉（正文参考为 ConBold 23px，本工程没有 ConBold，可用 `ChillHuoFangSongBold SDF`），`#141313`，行距 29px → TMP lineSpacing≈26，段距约 0.25~0.4（TMP paragraphSpacing 单位是 em；旧值 20 会把段距撑爆），可开启 autoSize（min≈16）确保 9 段正文不溢出。
- 关闭按钮：96x96，右上角，中心约 (1702,156)（相对纸面中心换算或用 anchor(1,1)/pivot 0.5/anchoredPosition(-218,-156)），Image 用 `Close`，preserveAspect=true，Button 保留原 Close 行为。

## 数据映射修正（重要）
- `newspapers.json` 的 `Body`：第一行是日期行，第二行是副标题，其余是正文。`Sections` 包含同样三部分：第 0 段=日期行，第 1 段=副标题，第 2 段起才是正文。旧代码把全部 Sections 拼进 Article，会导致日期/副标题重复两次，必须跳过前两段。
- 未解锁段落逻辑保留：`UnlockClueId` 非空且 `_session.Notebook` 不含该线索时仍用 `StainLine` 污渍行（N03 的两段依赖 C23）。不过 `Sections[0]/[1]` 不参与正文。
- 保留 `Bind(CaseSession)`、`Open(NewspaperData)`、`Close()`、`IsOpen`、`Closed`、`Backdrop` 点击关闭、Play 中 OnValidate 实时调整字号等旧契约。
- 旧 `BuildSideLabel` 左上悬浮小标不在理想版式内，不再创建；若旧对象存在需清理。旧 prefab 的 `Paper` 下已烘焙旧版节点（Masthead 等），运行时必须忽略它们并重建新版式（不能因 `Find("Masthead")` 就 BindBuilt 旧版）。
- 移除旧的运行时程序化关闭按钮贴图，改用 `Close` 资产；保留必要 fallback 避免资源缺失时崩溃。
- 新 prefab 字体引用：`NewspaperPanel` 新增可序列化字段（建议名字）`serifFont`（香萃）、`bodyFont`（寒蝉 Con Regular）、`boldFont`（寒蝉 Bold）；运行期构建的所有 TMP 文本按版式选字体。Lead 会在编译后用 Editor 脚本把这些 font 字段、资源引用写进 prefab 并截图；B 不要改 prefab。
- 旧 prefab 已序列化旧 `fontSizes`（masthead 94 等）。B 必须确保真正生效的是新版默认字号，不能依赖旧 prefab 里的旧数字；可以用版本迁移/新默认字段，或直接在构建时设定，同时保留 Play 中可调。
- 颜色精确值：ink `#141313`、soft `#5A5856`、red `#8C2323`、notice body `#2A2827`。
- 参考图右侧正文只占右栏；确保 9 段（N01/N02）在 1920x1080 不溢出、不压到通告框或底边；N03 只有 5 段正文。

## 任务边界
- A（art-assets）只写 `Assets/Resources/UI/Newspaper/**`；可以调用 `unity command script eval` 做导入设置（先确保没有其他人在跑 Unity 操作），完成后回报资源路径与验证。
- B（newspaper-ui）只写 `Assets/Scripts/Runtime/UI/NewspaperPanel.cs`（如需临时文件放 `Temp/`）；用 `dotnet build Assembly-CSharp.csproj` 静态编译，不改 prefab/数据/其他脚本，不跑 Unity GUI/PlayMode。
- Lead 负责：编译后给 prefab 填字体引用/新字号、用 Unity CLI 打开报纸并截图、对照参考图调视觉、截图发给用户验收。
- 视觉验收以用户为准；至少提供 N01、N02、N03 三版截图和关闭按钮可用性的静态/逻辑验证。
