# Character Editor 角色库引用（当前后端限 1.7）

角色库是 Character Editor 原始角色数据的项目隔离清单。当前提取并交付的场景运行后端只支持 RimWorld 1.7。1.6 模板同样携带本参考和 XML 示例，便于共享输入与工具文档，但不能据此声称 1.6 已支持角色库场景运行。

## 清单与解析

默认清单路径是项目根目录 `.tools/ProjectData/LogSyncMod.CharacterLibrary.xml`。显式 `project` 可以指向包含该文件的目录，也可以指向项目根目录，解析后会冻结规范化绝对路径和 SHA-256 清单哈希。省略 `project` 时，从场景 XML 所在目录开始向上最多检查三层，每层优先查找 `.tools/ProjectData/LogSyncMod.CharacterLibrary.xml`，不扫描磁盘、当前工作目录或游戏目录。

角色记录拥有稳定的可读 `id`、UUID、DefName、名称、race/PawnKind、来源 Mod、`requiredMods`、捕获时间、Character Editor 原始字符串和原始数据哈希。战斗组拥有独立的组 ID/UUID、名称和按 `order` 冻结的成员数据。清单缺失、损坏、重复身份或记录不存在时，预校验和运行都必须保留 `CHARACTER_LIBRARY_*` 诊断，不改写为随机 PawnKind。

读取角色库做诊断、搜索或规划时，跳过 `ObservedPawn` 和 `CharacterEditorData` 节点的正文。它们可能包含数 MB 的角色字符串和完整 Pawn XML，不能一次性读入上下文。优先用流式 XML 读取或只提取记录/组的 ID、UUID、名称、DefName、requiredMods、顺序、文件大小和 SHA-256；只有运行时确实需要生成指定成员时，才把单个目标记录的原始数据交给本地生成器。不要在聊天中回显这些节点内容，也不要为了查看它们复制清单。

## PawnGroup 语法

角色库来源只能在 `PawnGroup` 上使用，且一个节点必须且只能提供一种来源：

```xml
<PawnGroup id="captured-character"
           template="Colonist_UUID"
           project=".."
           count="3" />
<PawnGroup id="captured-group"
           characterGroup="CapturedTeam_UUID"
           project=".."
           count="1" />
```

`template` 表示单角色记录。`count` 会重复同一冻结记录，范围为 1—200。`characterGroup` 表示完整冻结组，成员数量和顺序来自清单，`count` 只能为正数，不能把组拆成随机成员或按 PawnKind 扩充。`template`、`characterGroup`、`squad` 和随机 PawnKind 不能在同一节点混用。`project` 只能与角色库来源一起使用。

群战和三种擂台在载入阶段读取一次清单，冻结清单路径、清单哈希、记录/组 UUID、成员顺序、required Mods 和 Character Editor 数据。运行中修改 XML 不会改变当前场次。

## 生成与比赛语义

角色库成员由 Character Editor 反射适配器执行 `LoadString`、`GeneratePawn` 和 `SpawnPawn`。生成前检查 Character Editor 是否安装并启用，检查 `requiredMods` 是否全部加载。生成后由 LogSyncMod 覆盖比赛临时 faction 和布局位置，刷新图形缓存并把来源、UUID、哈希和生成诊断写入 roster 与结果。Character Editor 保存的位置、原始 faction、Thing ID 和源 Pawn 不会迁移到比赛。

成员级错误（缺少 Character Editor、依赖 Mod、数据损坏、生成失败、faction 设置失败或快照差异）会隔离该成员并继续使用可参赛成员，不能静默替换为随机 Pawn。某队没有可参赛成员时本场进入技术判负，两队都为空时进入技术性无结果。可归因的本场失败推进为技术判负，无法归因的失败推进为技术性无结果。只有地图、游戏进程或共享战斗状态已损坏时才停止后续场次。所有跳过成员、责任队伍、错误码和未执行场次必须保留在结构化结果中。

## 静态校验与结果核对

角色库场景需要 `config_version=2`、`game_version=1.7`。先用与运行相同的 `--mode`、`--scenario-path` 和 `--test-name` 加 `--validate-only`，确认清单路径、来源互斥、记录存在和冻结名单。预校验不启动游戏，也不能证明 Character Editor 实际生成成功。

运行后核对 `ResolvedRosters`、`CharacterLibraryPath`、`CharacterLibraryHash`、成员 UUID/组 UUID/顺序、`requiredMods`、生成错误和 `technicalLoss`/`technicalNoResult` 结算。擂台结果还要核对每场的角色库 roster 快照，群战结果要核对每个 Pawn 的来源和清理状态。结果中的警告表示实际参赛名单或快照与冻结输入存在差异时按实际情况继续，不能仅凭比赛完成判断角色配置完全匹配。
