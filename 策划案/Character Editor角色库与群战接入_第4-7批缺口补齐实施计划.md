# Character Editor 角色库与群战接入
# 第 4-7 批缺口补齐实施计划

## 文档定位

本文档补充《Character Editor角色库与群战接入设计.md》尚未完成的端到端功能。原设计文档仍是完整需求和最终验收基线，本文档只定义第 4、5、6、7 批的实现范围、依赖关系、验证方式和完成判定。

前三批已经提交了角色库数据层基础能力，但没有完成游戏内入口、场景 XML、roster 生成和 Character Editor 运行时接入。第 4-7 批必须补齐这些边界，不能把数据层测试或旧 PawnKind 擂台测试当作角色库功能完成。

## 界面职责边界

### 角色库管理弹窗

角色库管理弹窗是新的独立弹窗。它由现有“导出角色模板（框选）”DebugAction 进入，DebugAction 名称和入口改为“导出角色”或等价中文名称。

角色库管理弹窗负责以下功能：

- 读取和校验当前项目角色库。
- 显示角色库完整路径、项目身份、文件状态、有效角色数量、战斗组数量和最后读取结果。
- 显示单角色模板和战斗组记录。
- 按名称、种族、DefName、PawnKind、来源 Mod、UUID 和依赖 Mod 搜索。
- 查看角色详情和战斗组成员详情。
- 显示角色来源、依赖 Mod、装备、服装、特性、技能、异种、基因、能力、Hediff、资源和可读取的 Character Editor 字段。
- 使用实时源 Pawn 头像或 race/PawnKind 图标回退显示。
- 提供“框选导出模板角色”入口。
- 提供“框选导出战斗组”入口。
- 提供路径选择、刷新、复制可读 ID、单条删除和整组删除。
- 删除前显示引用位置和已引用状态。
- 删除后保留外部引用并显示角色已删除或角色组已删除。
- Character Editor 不可用时允许打开并管理已有记录，但阻止新的 Character Editor 导出。
- 无效 XML、重复 UUID、路径不可访问和保存失败时保留旧有效清单。

弹窗关闭或暂时收起后，框选操作使用 RimWorld 原生矩形选择工具。框选完成后返回角色库管理弹窗，显示导出预览和失败诊断，由用户确认后写入角色库。两个导出按钮是互相独立的入口，一次操作不能隐式同时创建单角色模板和战斗组。

### 群战工作台

群战工作台不承担角色库管理职责。工作台只提供角色库记录的选取和删除操作：

- 在人员模式编队中选取单角色模板。
- 在人员模式编队中整体选取战斗组。
- 显示只读角色摘要和引用来源。
- 显示角色已删除或角色组已删除的缺失状态。
- 删除工作台中的成员引用。
- 删除整个工作台编队或赛事引用时遵守现有工作台规则。

群战工作台不能编辑 Character Editor 原始数据，不能把角色库记录写入旧 PawnTemplate 编辑器，不能拆分战斗组，不能代替角色库管理弹窗执行框选导出、路径选择或角色详情维护。

## 现有缺口基线

截至前三批提交，以下能力仍缺失或只有占位代码：

1. `CharacterEditorReflectionAdapter` 没有按参考实现完成 `SavePawn`、`GetUsedModIds`、`LoadString`、`GeneratePawn` 和 `SpawnPawn` 的真实签名、实例字段和调用顺序。
2. 现有“导出角色模板（框选）”仍写入旧 `TemporaryPawnData`，没有打开新的角色库管理弹窗。
3. 没有角色库管理弹窗，也没有角色库导出预览、详情、路径和删除引用 UI。
4. 群战工作台只有 `CharacterLibraryId` 和 `CharacterLibraryProjectPath` 数据字段，没有只读角色库选择器和战斗组整体选择器。
5. `ScenarioLoader`、`ArenaLoader` 和 `GroupCombatLoader` 没有完整解析 `template + project` 和 `characterGroup + project`。
6. 现有 `ResolvedCombatRoster`、`ResolvedSquadMember` 和 `GroupCombatUnit` 没有稳定表达角色库来源、角色 UUID、战斗组 UUID、成员 UUID、项目路径和清单哈希。
7. 群战和擂台生成仍使用 PawnKind、PawnTemplate 或 SquadTemplate，不调用 Character Editor 生成路径。
8. 生成后的比赛 faction、布局位置、图形缓存和 HAR 外观缓存没有由角色库运行时统一覆盖和验证。
9. 群战、普通淘汰、极限挑战和魔王轮战的结果报告没有角色库来源和成员 UUID 追踪字段。
10. 删除前没有自动扫描当前工作台、预设和外部赛事 XML 的全部引用。
11. Character Editor 不可用、依赖 Mod 缺失、角色数据损坏、生成失败和 faction 设置失败没有形成稳定的分级诊断。
12. 真实游戏测试没有使用角色库记录运行群战、普通淘汰、极限挑战和魔王轮战。

## 参考代码和实现原则

Character Editor 反射接线必须以仓库内 Universal Blueprints 1.7 反编译代码为准，不根据猜测实现：

- `参考文档/Universal_Blueprints/1.7/Assemblies/Decompiled/RimworldPrefabProject/RimworldPrefabProject.Core.Utils/CharacterEditorReflectionHelper.cs`
- `参考文档/Universal_Blueprints/1.7/Assemblies/Decompiled/RimworldPrefabProject/RimworldPrefabProject.Core.Export/PrefabExportManager.cs`
- `参考文档/Universal_Blueprints/1.7/Assemblies/Decompiled/RimworldPrefabProject/RimworldPrefabProject.Core.PrefabPlace/PrefabExtraContentApplier.cs`

如果仓库内参考代码不足，使用 RimDevTools 的 Mod 拉取和反编译能力补齐当前 Character Editor 版本源码。拉取结果只作为开发参考，不把第三方程序集加入编译期引用。

参考实现确认的运行路径如下：

- 检查 `void.charactereditor` 是否已安装并启用。
- 通过反射查找 `CharacterEditor.PresetPawn` 和 `CharacterEditor.PawnxTool`。
- 实例化 `PresetPawn`。
- 调用 `PresetPawn.SavePawn(pawn, -1)` 导出字符串。
- 调用 `PawnxTool.GetUsedModIds(pawn)` 获取依赖 Mod。
- 调用 `PresetPawn.LoadString(string)` 并检查返回状态。
- 调用 `PresetPawn.GeneratePawn(bool, bool)`。
- 从 `PresetPawn` 实例字段取得生成 Pawn。
- 调用 `PawnxTool.SpawnPawn(pawn, preset, position)` 在指定格子生成。
- 使用线程或调用作用域标记 Character Editor 生成过程，避免与普通 Pawn 生成路径混淆。
- 生成后由 LogSyncMod 设置比赛 faction、布局位置和图形缓存。

角色库记录不能转换为旧 PawnTemplate 记录。旧 PawnTemplate、旧 SquadTemplate、旧 XML 和旧工作台 JSON 的语义必须保持不变。

## 第 4 批：角色库管理弹窗与真实 Character Editor 桥接

### 目标

完成新的角色库管理弹窗，修改旧框选导出 DebugAction 的入口，并让单角色模板和战斗组导出真正调用 Character Editor。

### 实现范围

#### 反射桥接

- 重写 `CharacterEditorReflectionAdapter` 的初始化和方法签名匹配。
- 增加 Character Editor 启用状态检测和反射接口诊断。
- 增加 `GetUsedModIds` 解析为 required Mod ID 列表。
- 增加导出数据格式标识。
- 增加 Character Editor 原始字符串长度、解析状态和哈希校验。
- 增加生成作用域。
- 增加生成后 Pawn 基础 Def、race、PawnKind、渲染器、图形和 HAR 可选组件刷新。
- 将以下错误分开报告：未安装、未启用、类型未找到、方法未找到、导出失败、数据解析失败、生成失败、生成 Pawn 无效。

#### 新角色库管理弹窗

新增独立窗口，例如 `Dialog_CharacterLibrary`，不复用 `Dialog_ArenaWorkbench` 作为角色库管理窗口。

窗口至少包含：

- 当前项目和角色库路径区。
- 文件状态和最后读取结果区。
- 搜索输入和来源过滤。
- 单角色模板列表。
- 战斗组列表。
- 详情区。
- “框选导出模板角色”按钮。
- “框选导出战斗组”按钮。
- 刷新、路径选择、复制 ID、删除按钮。
- 导出预览和确认区域。

窗口中的角色详情只显示实际可读取字段。不能读取的 Character Editor 私有状态不显示为空占位，也不能伪装成已验证字段。

#### DebugAction 修改

- 将现有“导出角色模板（框选）”入口改成打开新的角色库管理弹窗。
- 原生矩形选择只由角色库管理弹窗的两个导出按钮触发。
- 框选时只选择当前地图存活 Pawn。
- 模板导出按角色信息指纹去重。
- 战斗组导出保留框选结果顺序并且每次创建新组记录。
- Character Editor 不可用时阻止写入，但允许管理已有库。
- 写入前验证新清单，失败时保留旧清单。

#### 群战工作台选取入口

- 在人员模式编队的“添加成员”菜单增加“从角色库选择单角色”和“从角色库选择战斗组”。
- 单角色以只读引用写入工作台。
- 战斗组以不可拆分的整体引用写入工作台。
- 工作台不显示角色编辑按钮，不打开旧 PawnTemplate 编辑器。
- 工作台只允许移除引用，不执行角色库记录删除。

### 第 4 批验证

- Character Editor 已启用时，真实 Pawn 能导出字符串和 required Mods。
- Character Editor 未启用时，角色库弹窗可打开但导出被阻止。
- 反射方法缺失时显示具体诊断。
- 框选模板导出多个 Pawn 后只生成一个清单文件。
- 相同角色不同位置只保留一个模板。
- 相同框选结果重复导出战斗组后保留两个组记录。
- 角色库弹窗能显示详情、搜索、刷新、复制 ID 和删除。
- 工作台能选择单角色和完整战斗组，但不能编辑或拆分。

## 第 5 批：角色库 XML 引用、roster 模型和工作台引用完整性

### 目标

把角色库作为独立 roster 来源接入场景 XML、工作台编译和项目引用解析，同时保持旧 PawnTemplate 和 SquadTemplate 兼容。

### XML 语义

单角色引用使用 `template` 和 `project`，但在角色库来源上下文中解析为 Character Editor 角色 ID：

```xml
<PawnGroup id="special-milira" template="Milira_Colonist_UUID" project=".." count="1" />
```

战斗组引用使用独立的 `characterGroup` 属性：

```xml
<PawnGroup id="captured-team" characterGroup="CapturedTeam_UUID" project=".." count="1" />
```

解析器不能把 `characterGroup` 当作 PawnKind、PawnTemplate 或 SquadTemplate。一个节点不能同时使用 `template`、`characterGroup`、`squad` 和随机 PawnKind 来源。

### 实现范围

- 扩展场景属性白名单和严格字段检查。
- 增加角色库引用类型和值对象。
- 解析绝对项目路径和相对项目路径。
- 省略 `project` 时按场景文件目录向上最多三层查找最近有效角色库。
- 冻结本轮赛事的角色库路径、清单哈希、记录哈希和 required Mods。
- 缺失库、缺失 ID、UUID 冲突、项目不匹配和库损坏时返回包含原始引用、解析路径和可读 ID 的诊断。
- 将单角色记录转换成固定 `ResolvedCombatRoster` 成员来源，不写入 `PawnTemplateXml`。
- 将战斗组转换成固定成员集合，保留组 UUID、成员 UUID 和成员顺序。
- 战斗组不得按 PawnKind 重新随机生成。
- 工作台 JSON 只保存角色库 ID 和项目路径，不复制 Character Editor 字符串。
- 旧 JSON 没有角色库字段时按原流程加载。

### 引用删除扫描

实现统一引用扫描器，删除角色或组前扫描：

- 当前工作台队伍。
- 编队预设。
- 完整赛事预设。
- 当前项目可读取的外部赛事 XML。
- 角色组对成员模板的引用。

删除确认后允许删除，但所有引用必须保留为显式缺失状态，不能改写成随机 PawnKind。

### 第 5 批验证

- 旧 PawnTemplate XML 和旧工作台 JSON 继续加载。
- 单角色 XML 引用能解析到正确项目和 UUID。
- 战斗组 XML 引用能解析到完整冻结成员集合。
- 缺失库、缺失角色、缺失组、缺少 Mod 和项目不匹配都能得到具体诊断。
- 删除后的 XML 引用显示缺失，不会随机替换。
- 工作台可以选取和删除引用，不能编辑角色数据或拆分组。

## 第 6 批：群战和三种擂台运行时生成接入

### 目标

让 Character Editor 单角色和战斗组真正进入群战、普通淘汰、极限挑战和魔王轮战的 roster、生成、战斗、统计、清理和报告链路。

### 统一生成器

新增角色库运行时生成服务，例如 `CharacterLibraryPawnGenerator`，由群战和擂台共用。

每个成员的生成流程必须固定为：

1. 使用冻结的角色库记录和清单哈希。
2. 确认 Character Editor 已启用。
3. 检查 required Mods 全部已加载。
4. 调用 `LoadString`、`GeneratePawn` 和 `SpawnPawn`。
5. 使用赛事布局指定的位置，不使用 Character Editor 保存的位置。
6. 强制设置比赛临时 faction。
7. 验证 Pawn 已生成、已生成在地图、faction 正确、位置有效。
8. 刷新图形、头像和 HAR AlienComp 等可选缓存。
9. 生成初始 Pawn 快照和可观测字段快照。
10. 将角色加入现有战斗 roster、出场展示、死亡统计和清理流程。

角色原始 faction、地图位置、Thing ID、原存档引用和源 Pawn 对象不能迁移到赛事。

### 比赛持续运行优先级

比赛继续执行后续场次是群战和三种擂台的绝对第一优先级。该规则适用于 Character Editor 角色库、旧 PawnTemplate、PawnKind、派系战斗组和其他第三方生成来源。

- 缺少 Mod、Character Editor 不可用、角色数据错误、Pawn 生成失败、faction 设置失败、角色与冻结配置不一致、快照验证失败和其他单 Pawn 错误都不能直接终止当前比赛或整个赛事。
- 逐 Pawn 隔离失败。无法生成或无法安全参战的 Pawn 跳过并记录，其余有效成员继续比赛，不得替换成随机 Pawn。
- 有效 Pawn 与冻结角色身份、装备、技能、异种或其他配置不一致时继续参赛，记录为诊断或兼容警告，不因不一致直接中断。
- 一方全部成员无法生成或无法安全参战时，直接判该方负并完成本场结算，然后继续其他场次。
- 本场因其他错误无法继续时，先隔离本场。能归因到一方时直接判该方负并继续赛程。
- 无法归因或双方均无法参赛时，记录技术性无结果，按当前赛制的技术结算规则推进，不重复重试确定性错误，不影响其他可执行场次。
- 只有游戏进程、地图或共享战斗状态已经无法安全启动后续场次时，才允许结束整个运行。结束前保留已完成场次，并逐场标记未执行场次和技术终止原因。

持续运行策略不能吞掉错误。跳过成员、配置差异、技术判负、技术性无结果和未执行场次都必须进入结构化结果、报告和诊断，包含阶段、责任队伍或无法归因状态、角色 UUID 和原始错误。

### 缺失成员策略

- Character Editor 缺失、依赖 Mod 缺失、数据损坏、生成失败或 faction 设置失败的成员跳过并记录诊断。
- 队伍仍有至少一个可生成成员时继续比赛。
- 队伍没有任何可生成成员时直接判负。
- 两支队伍都没有可生成成员时按现有失败规则结束，并保留双方诊断。
- 不得静默替换为 PawnKind 随机生成。
- 同样的跳过和继续规则适用于旧 PawnTemplate、PawnKind、派系战斗组和其他第三方生成器的单成员错误。
- 有效 Pawn 与冻结 roster 或角色配置不一致时继续参赛，记录差异，不得单独终止比赛。
- 单场其他错误能归因到一方时直接判该方负并继续后续场次；无法归因或双方均失败时按技术性无结果推进，不能无限重试确定性错误。

### 四类运行入口

#### 群战

- 角色库单角色进入人员模式编队。
- 战斗组整体进入人员模式编队。
- 成员数量、顺序、来源 ID 和 UUID 进入群战结果。
- 原有 `groupcombat` 的两队限制、AI、伤害统计和清理继续生效。

#### 普通淘汰擂台

- 单角色和战斗组可以作为固定 entrant roster。
- 每场比赛使用冻结角色数据。
- 角色库来源和成员 UUID 进入每场结果。

#### 极限挑战

- 单角色固定成员支持人数或预算规则时，必须明确成员复制策略。
- 战斗组作为冻结成员集合，不能按 PawnKind 随机替换。
- 现有乘法、固定加法、人数增长和 CP 增长规则继续运行。
- 每个增长档位都记录角色库组 ID 和成员 UUID。

#### 魔王轮战

- 魔王和挑战者都可以使用角色库记录。
- 每位魔王的单场结果保留来源 ID、组 ID 和成员 UUID。
- 轮战顺序、逐魔王重置和挑战者晋级规则保持现有语义。

### 生成后覆盖

- 比赛临时 faction 覆盖 Character Editor 原始 faction。
- 群战布局覆盖 Character Editor 原始位置。
- 角色模板和战斗组的位置不进入身份、去重和生成输入。
- 生成后比较期望 faction、期望位置和实际 Pawn 状态。

### 第 6 批验证

- 角色库单角色进入真实群战并完成生成、战斗、统计和清理。
- 战斗组成员按原有顺序进入真实群战。
- 普通淘汰擂台使用角色库角色完成一场对战。
- 极限挑战至少完成一档增长和一场后续对战。
- 魔王轮战至少完成两个魔王的连续对战。
- 生成角色 faction 是比赛 faction，不是角色原始 faction。
- 生成位置来自赛事布局，不是角色库或 Character Editor 原始位置。
- 失败成员被跳过并记录，空队伍按规则判负。
- 缺少模组、生成错误、角色不一致和第三方 Pawn 错误都不会中断赛事；有效成员继续，空队伍技术判负，单场责任方判负后继续其余场次。

## 第 7 批：可见性、结果追溯、错误兼容和最终真实验收

### 目标

补齐角色卡、引用标识、结果报告、错误恢复和跨项目体验，完成文档全部验收。

### 角色卡和可见性

- 角色卡显示可读 ID、UUID、DefName、race、PawnKind、来源 Mod、装备摘要和关键状态。
- 武器和服装使用 RimWorld 原生 Def 图标。
- 当前地图源 Pawn 存在时使用实时渲染预览。
- 源 Pawn 不存在时使用 race/PawnKind 图标。
- 不在主 XML 中保存 Base64 图片。
- 头像缓存如有需要必须是独立可选缓存，并由角色库维护和清理。
- 搜索和刷新不能每帧扫描磁盘。

### 结果和报告

扩展 `GroupCombatUnit`、`GroupCombatRoundResult`、`ArenaMatch` 和 `ArenaTournamentResult`，增加：

- 来源类型。
- 角色库路径。
- 角色库清单哈希。
- 角色可读 ID。
- 角色 UUID。
- 战斗组可读 ID。
- 战斗组 UUID。
- 组成员 UUID。
- Character Editor 原始数据哈希。
- required Mods 快照。
- 生成失败或跳过原因。

群战报告、普通淘汰报告、极限挑战报告和魔王轮战报告必须能从结果反查角色库记录。旧结果文件没有这些字段时继续加载。

### 错误兼容

建立稳定错误码和用户可读诊断，至少覆盖：

- `CHARACTER_EDITOR_NOT_INSTALLED`
- `CHARACTER_EDITOR_NOT_ENABLED`
- `CHARACTER_EDITOR_REFLECTION_MISSING`
- `CHARACTER_EDITOR_DATA_INVALID`
- `CHARACTER_EDITOR_SPAWN_FAILED`
- `CHARACTER_LIBRARY_PATH_UNAVAILABLE`
- `CHARACTER_LIBRARY_XML_INVALID`
- `CHARACTER_LIBRARY_UUID_DUPLICATE`
- `CHARACTER_LIBRARY_RECORD_MISSING`
- `CHARACTER_LIBRARY_GROUP_MISSING`
- `CHARACTER_LIBRARY_REQUIRED_MOD_MISSING`
- `CHARACTER_LIBRARY_RACE_DEF_MISSING`
- `CHARACTER_LIBRARY_PAWN_KIND_DEF_MISSING`
- `CHARACTER_LIBRARY_FACTION_OVERRIDE_FAILED`
- `CHARACTER_LIBRARY_SAVE_FAILED`

每个错误应能在角色库弹窗、XML 静态校验、群战结果和擂台结果中保留上下文。

### 项目路径体验

- 在统一设置中显示 `ManualProjectBinding` 当前绑定项目。
- 显示当前角色库目录和默认 ProjectData 目录。
- 外部角色库目录属于当前项目，不能自动被其他项目复用。
- 角色库可以位于游戏目录或模组目录，但部署、发行和 Workshop 输入必须排除角色库文件。
- 路径不可用时提示重新选择或切回当前项目默认目录，不静默切换项目。

### 第 7 批验证

- 四类真实运行都生成包含角色库身份的结果和报告。
- 角色卡、头像、Def 图标、搜索和刷新可用。
- 删除后引用显示缺失并能定位原始项目路径和可读 ID。
- Character Editor 不可用时普通 PawnTemplate、旧 XML 和旧工作台功能继续可用。
- 角色库错误不破坏旧测试会话和旧结果加载。
- 部署输入不包含 ProjectData 角色库 XML。
- 完成一次真实部署。
- 完成一次真实群战。
- 完成普通淘汰、极限挑战和魔王轮战真实赛事。
- 读取 RimDevTools 返回的原始结果、报告、截图和日志路径，不复制测试产物。

## 依赖关系和提交边界

四批必须按顺序实现和单独提交。

- 第 4 批依赖前三批角色库数据层，但不依赖 XML roster 接入。
- 第 5 批依赖第 4 批稳定的角色库记录和适配器诊断。
- 第 6 批依赖第 5 批冻结引用和独立 roster 来源模型。
- 第 7 批依赖第 6 批运行时生成和结果字段。

每批必须包含：

- 实现代码。
- 与该批范围对应的核心测试。
- 1.7 游戏侧构建。
- 旧功能回归测试。
- 单独 Git 提交。

第 6 批和第 7 批必须增加真实游戏测试。真实测试不能只用旧 PawnKind 场景，必须使用实际生成的 Character Editor 角色库记录。

## 完整验收清单

- [ ] 旧框选导出入口打开新的角色库管理弹窗。
- [ ] 角色库管理弹窗拥有独立的路径、列表、详情、导出、删除和刷新能力。
- [ ] 群战工作台只负责角色库记录的选取和删除，不编辑 Character Editor 数据。
- [ ] 单角色模板导出调用真实 Character Editor 并按指纹去重。
- [ ] 战斗组导出调用真实 Character Editor，保留成员顺序且不去重。
- [ ] 角色库只产生一个 XML 清单文件。
- [ ] `template + project` 和 `characterGroup + project` XML 引用可解析。
- [ ] 角色库引用按项目隔离并冻结路径和哈希。
- [ ] 单角色和战斗组进入群战 roster。
- [ ] 单角色和战斗组进入普通淘汰擂台。
- [ ] 单角色和战斗组进入极限挑战。
- [ ] 单角色和战斗组进入魔王轮战。
- [ ] Character Editor 生成后比赛 faction 和位置由 LogSyncMod 覆盖。
- [ ] 生成角色进入快照、结果、死亡判定和清理流程。
- [ ] 失败成员按规则跳过，空队伍判负。
- [ ] 所有来源的单成员错误和角色不一致都按继续运行策略隔离，不中断其他场次。
- [ ] 单场无法继续时能归因则技术判负并继续赛程，无法归因时按技术性无结果推进，不无限重试。
- [ ] 角色库身份和 UUID 出现在群战及三种擂台结果中。
- [ ] 角色库不可用时普通 PawnTemplate 功能不受影响。
- [ ] 旧 XML、旧工作台 JSON 和旧结果继续加载。
- [ ] 所有错误类型都有具体诊断。
- [ ] 完成真实部署和四类真实赛事验证。

## 完成标准

只有当第 4、5、6、7 批全部提交、各批验证通过，并且真实 Character Editor 角色分别完成群战、普通淘汰、极限挑战和魔王轮战验证后，才可以将原设计文档标记为完整实现。
