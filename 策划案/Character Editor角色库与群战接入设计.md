# Character Editor 角色库与群战接入设计

## 目标

将游戏内的角色框选导出升级为统一的角色库管理入口。由 Character Editor 负责保存和重建 Pawn 数据，LogSyncMod 负责导出、角色库索引、工作台显示、XML 引用、比赛阵营转换及群战生命周期。

用户可在地图框选一个或多个角色，并通过两个独立按钮选择导出方式：

- **框选导出模板角色**：框选的每个 Pawn 成为角色库中的独立只读模板，后续可在群战工作台中引用；模板导出会按角色信息去重。
- **框选导出战斗组**：本次框选结果作为一个独立群战组记录保存；每次导出都生成新的组记录，不和已有战斗组去重。

角色记录由 Character Editor 数据驱动。角色库条目在工作台只读，允许查看和删除，不进入现有 PawnTemplate 编辑器修改。若要修改角色，应回到游戏中编辑 Pawn 后重新导出为新记录。

## 现有实现与复用边界

Universal Blueprints 已经实现 Character Editor 的反射接线。其 1.7 适配器通过反射查找 `CharacterEditor.PresetPawn`、`CharacterEditor.PawnxTool`，调用 `SavePawn` 导出字符串，再通过 `LoadString`、`GeneratePawn` 和 `SpawnPawn` 恢复 Pawn。导出内容还带有角色所需 Mod ID。该调用路径可作为实现依据，不直接引用 Character Editor 程序集，避免编译期依赖。

参考实现位于：

- `参考文档/Universal_Blueprints/1.7/Assemblies/Decompiled/RimworldPrefabProject/RimworldPrefabProject.Core.Utils/CharacterEditorReflectionHelper.cs`
- `参考文档/Universal_Blueprints/1.7/Assemblies/Decompiled/RimworldPrefabProject/RimworldPrefabProject.Core.Export/PrefabExportManager.cs`
- `参考文档/Universal_Blueprints/1.7/Assemblies/Decompiled/RimworldPrefabProject/RimworldPrefabProject.Core.PrefabPlace/PrefabExtraContentApplier.cs`

LogSyncMod 现有的 `TemporaryPawnCapture` 和 `PawnTemplate` 继续用于简化模板、运行时快照和结果验证。新增 Character Editor 角色记录是一种独立来源类型，不转换成简化 PawnTemplate，也不改变已有 XML 中 PawnTemplate 的语义。

Character Editor 数据用于生成新的 Pawn，不迁移源 Pawn 对象、Thing ID、原存档引用或地图归属。生成时由群战系统指定出生位置并将角色阵营替换为对应的比赛阵营。角色原始派系不覆盖比赛编队派系。

## DebugAction 与角色库界面

将现有“导出角色模板（框选）”DebugAction 改为“导出角色”，入口直接打开角色库管理弹窗。弹窗包含角色记录列表、详情区、两个导出按钮、删除命令、角色库路径选择和刷新状态。

主要流程如下：

1. 打开弹窗时解析当前选定角色库，检查文件结构和 XML 列表版本。
2. 自动发现该库内的角色模板和战斗组记录，按名称、种族、DefName、来源 Mod、PawnKind 和 UUID 搜索。
3. 点击“框选导出模板角色”或“框选导出战斗组”后关闭或暂时收起弹窗，进入 RimWorld 原生矩形选择工具。
4. 选择框内符合条件的存活 Pawn，生成对应导出预览。
5. 用户确认后调用 Character Editor 导出每个 Pawn 字符串，并写入当前角色库。两个按钮是独立入口，不在同一次操作中隐式同时生成两种记录。
6. 完成后重新读取同一个角色库，在列表中显示新增记录。

弹窗中的模板库条目只读。操作包括查看、复制可读 ID、删除单个记录、删除整组记录、刷新，以及两个框选导出按钮。角色库条目在被工作台或 XML 引用时显示特殊的“已引用”标识。删除任何记录都需要二次确认，确认后允许删除；删除组记录只移除该组，不级联删除其他角色记录。

弹窗详情区显示捕获时可直接读取的角色信息：种族、PawnKind、武器、服装、特性、技能、异种、基因、能力、Hediff、资源和来源 Mod。使用 RimWorld 原生 Def 图标显示这些项目。无法读取的内容隐藏，不显示空占位项，也不把未知的 Character Editor 私有状态伪装成已解析信息。

角色头像优先使用当前地图源 Pawn 的实时渲染预览。角色已离开地图或无法绑定源实例时，显示 race / PawnKind 图标。不要把图片 Base64 塞入主 XML 清单。若将来确实需要离线头像，应设计独立可选缓存，并由角色库维护和清理。

框选前弹窗显示当前选定角色库路径、有效记录数量、文件状态和最后读取结果。无效 XML、重复 ID 或 Character Editor 不可用时阻止写入，并保留源文件。Character Editor 不可用时不回退为普通角色模板，但允许角色库弹窗打开并继续管理已有记录。

## 两种导出模式

### 单角色模板

框选的每个 Pawn 分配独立可读 ID，并作为一个只读 Character Editor 角色记录加入角色库。ID 使用 `DefName_UUID` 形式，UUID 部分保证唯一。位置不进入模板身份，也不参与去重。

导出后每个记录都可在群战工作台的“角色库”选择器中找到，并作为一个具名成员插入人员模式编队。角色实例数量和预算仍由工作台编队规则控制。

### 一次性战斗组

框选区域内的所有 Pawn 组成一个具名战斗组记录。组成员保存各自的 Character Editor 数据、角色 ID 和原有顺序。位置不保存，也不参与组身份或生成位置。

战斗组作为一个组记录出现在角色库和工作台，可整体加入一支人员模式编队。战斗组不能在工作台中拆分使用，用户需要单角色时必须单独再次进行模板角色框选导出。

战斗组是冻结成员集，不按 PawnKind 重新随机生成，也不把 Character Editor 数据转成现有随机 PawnGroupMaker 语义。每个成员的角色数据按记录生成，之后统一套用比赛 faction 与场地站位。组成员人数受现有单编队 200 人上限约束，超限时导出预览报错，不静默截断。

## 身份与 UUID

每个单角色记录及每个组记录使用稳定的 UUID。建议生成完整 UUID v4，小写无连字符形式作为内部唯一键；对外显示和 XML 引用使用 `DefName_UUID` 或 `GroupName_UUID` 的可读 ID，例如：

```xml
<PawnTemplateRef id="Milira_Colonist_8f6d2c4e0c914d2ab1730e7d2f7dc1a4" project=".." />
```

记录同时保存 DefName 和可读 ID。DefName 是导出时的 PawnKind DefName，若不存在则使用 Pawn race DefName；DefName 不参与唯一性判定。UUID 生成后不因改名、文件排序或重新扫描而变化。显示名称可以独立修改，不改变可读 ID。

模板导出需要去重。去重依据是角色信息指纹，至少包含种族、PawnKind、武器、服装、特性、技能、异种、基因、能力、Hediff、资源、来源 Mod 和 Character Editor 原始数据哈希，不包含名称、文件位置或框选位置。已经录入的相同角色不重复录入。不同位置的同一角色视为同一模板。

战斗组导出不去重。每次点击“框选导出战斗组”都建立新的组 ID，即使成员、装备和角色信息与已有组完全相同也保留新记录。战斗组不拆分成模板，用户需要单独再次使用“框选导出模板角色”导出单角色模板。

## 角色库文件与路径

每个角色库目录只维护一个 XML 清单文件，例如：

```text
<选定目录>/LogSyncMod.CharacterLibrary.xml
```

清单集中存放单角色模板、战斗组、元数据和 Character Editor 数据。不为每个角色另建 XML 文件，不把角色字符串存入 `LogSyncMod.ArenaWorkbench.json`。文件更新采用临时文件写入后原子替换，写入前验证整个新清单；解析、校验或保存失败时保留旧有效清单。

角色库按项目隔离。默认目录为当前绑定 RimDevTools 项目的：

```text
<项目根目录>/.tools/ProjectData/
```

工作台路径来自 `ManualProjectBinding.Resolve()` 的明确项目上下文，不从当前工作目录、游戏安装目录、部署 Mods 目录或日志目录推断。角色库文件因此留在项目运行数据中，不进入部署、发行或 Git。

弹窗允许为当前项目选择其他文件夹。选择结果只属于当前项目，不能被另一个项目自动复用。用户选择文件夹后，程序在该目录直接查找固定名称的 `LogSyncMod.CharacterLibrary.xml`：

- 找到有效文件时自动加载并将该目录设为当前库。
- 文件不存在时显示空库预览，用户确认后才初始化主清单。
- 文件存在但无效时展示错误并保持原文件，不自动新建或覆盖。
- 不递归搜索任意 XML，避免误读场景、存档或第三方数据。
- 文件夹路径设置保存在游戏 Config 目录下的 LogSyncMod 设置中，重启后自动使用上次选择的目录。
- 若保存路径不可用，提示用户重新选择或切回当前项目的默认 ProjectData 路径，不静默切换到其他项目库。

角色库路径可以允许位于游戏目录或模组目录。实现仍需显示当前完整路径，并防止把角色库纳入部署、发行或 Workshop 上传输入。一次只能选择一个当前角色库，不能在同一工作台会话中混合多个项目的角色库。

角色库 XML 建议包含 schemaVersion、libraryId、更新时间、导出工具版本、Character Editor 数据格式标识及记录列表。每条角色记录包含可读 ID、UUID、DefName、名称、race、PawnKind、来源 Mod、所需 Mod ID、捕获时间和 Character Editor 原始角色字符串。组记录包含可读组 ID、UUID、组名、成员引用或内嵌成员和成员顺序，不包含地图位置。

## 自动发现与群战工作台

群战工作台打开时读取当前角色库路径，并自动加载角色模板和组记录。工作台内提供“角色库”分区或标签：

- 单角色模板只能被选择和加入编队，不能在工作台中编辑其 Character Editor 数据。
- 战斗组只能整体加入队伍，不能在工作台中拆分选择。需要单角色时，重新使用框选模板角色按钮导出。
- 角色条目显示可读 ID、DefName、race、PawnKind、来源 Mod、装备摘要和关键状态。
- 选择条目后可查看详细信息和依赖 Mod。
- 角色库变更通过刷新动作或文件修改时间 / 哈希检查发现；不得在窗口每帧扫描磁盘。
- 如果某角色已被当前赛事 XML 引用但从角色库删除，工作台明确标记为缺失引用，并在赛事中跳过该角色，不静默换成原生随机 Pawn。
- 被删除的角色引用保留项目路径和可读 ID，用特殊 UI 标识显示“角色已删除”。
- 工作台自己的赛程、队伍、AI 和临时参赛修改继续保存在现有工作台 JSON。其成员只持久化角色库可读 ID 与项目路径引用，不复制角色数据。

建议赛事 XML 形态：

```xml
<Team id="A" source="groups" faction="PlayerColony" mode="count" count="4">
  <PawnGroup id="milira-elite" template="Milira_Colonist_8f6d2c4e0c914d2ab1730e7d2f7dc1a4" project=".." count="1" />
</Team>
```

独立角色引用可表示为：

```xml
<PawnGroup id="special-milira" template="Milira_Colonist_8f6d2c4e0c914d2ab1730e7d2f7dc1a4" project="D:/RimworldProjects/MiliraTest" count="1" />
```

战斗组引用使用单独节点，避免把 UUID 组 ID 误认为 PawnTemplate：

```xml
<PawnGroup id="captured-team" characterGroup="CapturedTeam_17ac9400df7d49c6946d6c85f20b59b1" project=".." count="1" />
```

最终 schema 应由现有 `SquadTemplate` / `PawnGroup` 语法约束确定，不能让同一个属性同时表示 PawnKind、简化模板、Character Editor 角色和角色组。

角色引用必须明确目标项目。`project` 支持绝对路径和相对于当前场景 XML 的相对路径。默认省略 `project` 时，解析器从当前场景文件所在目录开始，向上最多检查三层，每层查找 `.tools/ProjectData/LogSyncMod.CharacterLibrary.xml`，使用距离最近且有效的角色库。三层内找不到时报告缺失库，不扫描整个磁盘，也不从当前工作目录或游戏目录猜测。

相对路径目标是项目目录或直接包含角色库的目录，解析后必须规范化为绝对路径并显示在诊断中。场景文件、角色库和当前项目不匹配时，错误必须包含原始引用、解析后的路径和缺失的可读 ID。赛事文件可以引用明确指定的其他项目角色库；省略路径时只按场景路径向上三层查找，不混合多个项目的库。

## 运行时生成与比赛阵营

比赛开始前解析角色库一次，将所需 XML 记录和哈希冻结在本轮赛事输入快照中。之后用户修改文件不会改变正在运行的赛事。

每个成员生成时：

1. 确认 Character Editor 已启用，检查目标记录的 requiredMods 全部处于加载状态。
2. 调用 Character Editor 的 LoadString / GeneratePawn / SpawnPawn 路径，在指定地图格子创建 Pawn。
3. 强制将 Pawn 的 faction 改为所属比赛队伍的临时 faction，不能沿用角色当前的玩家、敌对或中立派系。
4. 把 Character Editor 自己管理的原始生成定位覆盖为群战布局位置。角色模板和战斗组成员的位置都不写入角色身份，也不作为生成位置或去重条件；比赛统一使用现有默认布局。
5. 刷新图形和 HAR AlienComp 等可选外观缓存，记录生成后 Pawn 的 DefName、race、PawnKind、装备和状态快照。
6. 继续使用现有战斗 roster、出场展示、死亡统计和清理流程。

Character Editor 的保存数据应保留其记录中的名称、年龄、外观、异种、基因、能力、伤病、装备和其他它支持的 Pawn 编辑数据。比赛 faction、地图位置和队伍归属由 LogSyncMod 管理并覆盖。

运行后验证可以比较 Character Editor 原始导出清单与生成 Pawn 快照的可观测字段。对 Character Editor 私有或第三方私有状态，只能检查其生成结果是否成功和 Pawn 是否有效，不将不可读取内容报告为已逐字段验证。

### 比赛持续运行优先级

群战和所有擂台赛事必须把继续执行后续比赛作为绝对第一优先级。此规则适用于 Character Editor 角色、旧 PawnTemplate、PawnKind、派系战斗组及其他第三方生成角色，不限于角色库功能引入的错误。

- 缺少 Character Editor、缺少 required Mod、角色数据损坏、Pawn 生成失败、faction 设置失败、生成角色和冻结配置不一致、快照验证失败或其他单 Pawn 错误，均不得直接中断当前群战或整个赛事。
- 优先逐成员隔离问题。无法生成或无法安全参战的 Pawn 跳过并记录具体错误，其余可生成成员继续参战；不把失败成员替换成随机 Pawn。
- 角色与预期数据不一致但 Pawn 仍有效且可参战时，保留 Pawn 继续比赛，将字段差异记录为诊断或兼容警告。不得因身份、装备、技能、异种或其他配置偏差直接终止比赛。
- 一方的成员全部无法生成或无法安全参战时，直接判该方负并完成本场结算，随后继续赛事中的其他场次。
- 如果本场因生成之外的错误也无法继续，先隔离该场。能归因到一方时直接判该方负，写入技术判负原因并继续其他场次。
- 如果错误无法归因到单方或双方均无法参赛，记录为技术性无结果，并按赛事对应的技术结算规则推进赛程。不得因重复重试同一确定性错误形成无限循环，也不得因此丢弃尚可执行的其他场次。
- 仅当游戏进程、地图或共享战斗状态已经损坏到无法安全启动任何后续场次时，才结束运行；结束前必须保留已完成比赛，并将未执行比赛逐场标记为技术终止及其原因。

比赛持续运行策略不能吞掉错误。所有跳过成员、配置差异、技术判负、技术性无结果和未执行场次都必须写入结构化结果与报告，保留发生阶段、责任队伍或无法归因状态、Pawn/角色 UUID 以及错误信息。

## 删除、引用和文件一致性

- 删除角色库条目前扫描当前工作台队伍、编队预设、完整赛事预设和当前项目可读取的外部赛事 XML 引用。
- 有引用时显示所有引用位置和特殊引用标识，删除仍需要二次确认，但确认后允许删除。删除后保留引用为显式缺失状态，不能把它改写为随机生成。
- 删除组记录不级联删除独立成员模板；角色模板被组引用时按普通引用规则阻止或提示。
- 保存新清单前校验 schema、UUID 唯一性、DefName 字段、依赖列表大小、Character Editor 数据长度和总文件上限。
- 写入错误、磁盘空间不足、反射失败或中断均不能让旧清单变成半写状态。
- 所有引用按稳定 UUID 查找，同时保留可读 ID 供 XML 和 UI 使用，不依赖列表序号、显示名或 DefName 单独判定身份。

## 错误和兼容行为

需分别报告以下情况：Character Editor 未安装或未启用、反射接口未找到、角色数据无法解析、Pawn 生成失败、required Mod 缺失、种族 / PawnKind Def 未加载、UUID 缺失、角色库路径不可访问、清单 XML 损坏、UUID 重复、保存失败和比赛阵营设置失败。

旧的可编辑 PawnTemplate 继续保留在工作台的编辑模板库。Character Editor 外部角色库展示在独立的只读来源中，避免把不可编辑记录写入当前 `PawnXml` 编辑器后错误调用 `ArenaWorkbenchDefinitions.ValidatePawn`。

旧赛事文件和旧工作台 JSON 不含 Character Editor 角色 ID，必须按原有流程加载。新模板引用在 Character Editor 不可用时不降级成 PawnKind 随机生成。运行时按可生成成员继续比赛：缺失 Character Editor、缺失角色库、缺失 Mod、角色数据损坏或角色生成失败的成员被跳过并记录诊断。该策略同样覆盖旧 PawnTemplate、PawnKind、第三方生成器和其他来源的单成员生成错误。有效但与冻结身份或配置不一致的 Pawn 继续参赛并记录差异，不因不一致直接中断。若某个队伍没有任何可生成且可参战成员，则该队伍直接判负；只要队伍仍有至少一个可参战成员，当前比赛继续。单场其他错误能归因到一方时直接判该方负并继续剩余赛程；不能归因或双方均失败时按技术性无结果规则推进，不允许确定性错误导致赛事无限重试或跳过其他可执行场次。

角色记录允许简单改名时，改名只修改角色库中的显示名称，不修改可读 ID、DefName、UUID、角色数据哈希或项目路径。如果实现改名会影响引用或角色库一致性，则首版不提供改名按钮，使用重新导出新记录代替。

## 分阶段实施

### 第一阶段：Character Editor 桥接与单角色库

- 新增可选反射适配器，复用 Universal Blueprints 现有类型和方法查找方式。
- 扩展现有 DebugAction 为角色库弹窗和框选流程。
- 建立按项目隔离的单 XML 角色库，支持选目录、自动加载、导出单角色、查看详情、删除和刷新；模板导出去重，战斗组导出不去重。
- 群战工作台显示角色库只读模板，支持将一个 UUID 添加到人员模式编队。
- 群战开始时由 Character Editor 生成 Pawn，替换 faction 后走现有战斗生命周期。

### 第二阶段：一次性战斗组

- 框选后将多个成员作为一个组记录。组记录不和既有组去重，也不创建单角色模板。
- 保存成员角色 ID 和原有顺序，不保存位置；比赛使用现有默认出生布局。
- 工作台可将该组整体加入编队，并显示成员详情；禁止拆分组成员。
- 赛事 roster、结果和报告保留组 ID 与成员角色 ID / UUID，以便结果可追溯。

### 第三阶段：完整的工作台可见性和项目路径体验

- 角色卡补齐图片预览、武器 / 服装 Def 图标和可搜索过滤。
- 完善引用检查、批量删除、文件变更检测和错误修复提示。
- 将 `ManualProjectBinding` 的当前绑定项目与可选外部角色库目录显示在统一设置中，并验证不同项目使用各自的 ProjectData。

## 验收要求

- 框选多个 Pawn 后可分别导出为角色模板；每个模板有稳定唯一 UUID。
- 同一批 Pawn 可导出为一次性战斗组，组内人数和顺序明确，位置不保存也不参与生成。
- 角色库只产生并更新一个 XML 清单文件，无逐角色数据文件。
- 角色库按项目隔离，默认位于绑定目标项目的 `.tools/ProjectData`，也能为当前项目选择自定义目录并在重启后自动使用。
- 群战工作台能自动发现所选角色库，展示单角色和战斗组，只读显示并允许安全删除。
- XML 可通过带 DefName 前缀的可读角色 ID 或战斗组 ID 引用，并指定项目绝对 / 相对路径；缺失 ID、缺失角色库和缺少 Mod 时提供具体错误。
- 由 Character Editor 生成 Pawn 后，比赛 faction 和出生位置由 LogSyncMod 正确覆盖。
- 生成角色进入现有参赛计数、战斗快照、报告、死亡判定和清理流程。
- Character Editor 不可用时，模组仍可正常加载，普通 PawnTemplate 原有功能不受影响；相关角色成员按可生成规则跳过，队伍全空时判负。
- 群战与擂台以继续后续比赛为第一优先级；所有来源的单成员生成错误或有效 Pawn 配置不一致均不得单独中断赛事。空队伍判负，单场不可继续时优先技术判负并继续其他场次。
- 旧 XML、旧工作台 JSON 和旧比赛保存数据继续加载。
- 对 Character Editor 支持范围外的私有状态，只报告未验证 / 不支持，不宣称原样还原。
