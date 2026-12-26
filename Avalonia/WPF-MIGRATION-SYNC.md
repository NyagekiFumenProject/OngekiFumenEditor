# WPF ↔ Avalonia 迁移同步基线（唯一权威记录）

> 本文件只回答一个问题：**Avalonia 项目当前同步到 WPF 项目的哪个 commit？**
>
> 任何「WPF 与 Avalonia 的功能/内容差异、迁移缺口」分析，动手前先读本文件取基线；
> 做完一次同步或一次对比之后，必须回写本文件。基线记错 = 整份差异分析结论失真。

- 更新日期：2026-10-21
- 仓库：`F:/Source/OngekiFumenEditor`（WPF 与 Avalonia 同处一个 git 仓库，真实 gitdir 在仓库根）
- 两棵树：`OngekiFumenEditor/`（WPF 原项目）、`Avalonia/`（移植项目）

## 1. 当前基线

| 字段 | 值 |
| --- | --- |
| **WPF 最后已同步 commit** | `8b2940785e9b16b450e70fe248cfd16fa1d89040` — "Update Readme.md" |
| 同步日期 | 2026-09-19 |
| 同步方式 / 合入提交 | `b26b79118f6c664ab6d113fdf5ccac9a3fba71ab` — "Merge remote-tracking branch 'origin/master' into avalonia12"（第二父即 `8b2940785`） |
| 分叉基线（初始移植来源） | `a00e90ab4980079875df3532fcbdc7d5a8a16373` — "fix crash"，初始移植提交 `6d452ce16` 的父提交（2026-01-06） |
| 上一次对比分析报告 | `Avalonia/docs/wpf-master-to-avalonia-migration-review-2026-09-19.html`（报告内三元组：本地 master `a00e90ab4` / origin/master `8b2940785` / HEAD `1b63794eb`） |
| 最近一次反向分析报告（Avalonia → WPF 回移候选） | `Avalonia/docs/avalonia-to-wpf-editor-render-backport-review-2026-09-29.md`（2026-09-29；分类计数 **A 可直接回移 12 / B 需适配 3 / C 不适用 9 / D Avalonia 侧未落地 4**；落地记录见该报告 §9：**A1–A4、A6–A12、B1、B2 已回移，A5、B3 不做**） |
| 更早的对照报告 | `Avalonia/docs/wpf-master-origin-master-comparison-2026-09-03.html`（合并基点 `a00e90ab4980`，264 提交） |
| 待同步 | 同步点之后 WPF 树有 84 个路径的差异，其中 16 个提交只改 WPF 树、Avalonia 未跟进（见 §3） |

> 注意区分：**分叉基线 `a00e90ab4`** 是移植起点（2026-01-06，Avalonia 树由此复制），
> **同步点 `8b2940785`** 是最后一次把 WPF `origin/master` 整体合入 Avalonia 线的位置（2026-09-19）。
> 两者相差 264/265 个上游提交，不要混用。

## 2. 分支现状（2026-09-29）

- 本地 `master` == `origin/master` == `c9703670`；2026-09-29 02:10 `master` 被 fast-forward 到 Avalonia 线
  （`git reflog show master`：`93bb119d master@{...}: merge avalonia: Fast-forward`）。
  因此现在**一个分支里同时装 WPF 与 Avalonia 两棵树**，上游 `8b2940785` 当时还没有 `Avalonia/` 目录
  （`Avalonia/` 由 `6d452ce16` 引入）。
- 历史分支：`origin/avalonia` = `93bb119d`，`origin/avalonia12` = `fad7319db`，均已并入 master 线。

## 3. 待同步清单（`8b294078` 之后只改 WPF 树、`Avalonia/` 命中 0，共 16 个提交）

按提交时间从旧到新：

| commit | 主题 |
| --- | --- |
| `f20d4766` | refactor(graphics): abstract Skia canvas access behind ISkiaRenderContext |
| `bde6f0eb` | feat(graphics): add backend-independent offscreen rendering |
| `b7c76dc3` | fix(exit): terminate render backends before any await in OnExit |
| `8276152f` | refactor: align file names with declared types (core naming mismatches) |
| `ea56b1c0` | refactor: rename files copied from FumenMetaInfoBrowser to match their types |
| `3d265914` | refactor: align remaining file names (casing, plurality, module entry files) |
| `44ae8e6b` | refactor: fix MenuDefintions -> MenuDefinitions typo in OptionGeneratorTools |
| `158dc00a` | refactor: rename AudioAdjustWindow module entry file to match its class |
| `0703634c` | docs(graphics): rewrite the new offscreen comments and messages in plain English |
| `2fbb15c8` | refactor(graphics): drop vestigial [Serializable] from DefaultOpenGLTexture |
| `9023f9a6` | refactor: name the module menu holders MenuDefinitions and restore their file names |
| `efa82af9` | refactor(waveform): extract the waveform polyline geometry into WaveformGeometry |
| `b836e990` | feat(waveform): add a drawWaveform flag to IWaveformDrawing.Draw |
| `b733016b` | feat(waveform): pre-render the waveform into offscreen blocks and reuse them while panning |
| `79cf276f` | fix(graphics): keep offscreen waveform blocks opaque and accumulate alpha linearly |
| `9290c4d8` | refactor(graphics): render OpenGL text with a Skia rasterized glyph atlas |

另有两个提交同时动了两棵树，不构成待同步内容：`535fbc630`（删 `Polyline2D.CSharp` 子模块）、
`fe73136f`（文档整理，含 `Avalonia/docs/`）。

范围依据（供复核）：

- `docs/offscreen-render-context-design.md` 首行：「目标工程：`OngekiFumenEditor`（WPF）——**Avalonia 侧不在本次范围内**」。
- `docs/naming-audit.md` §三「Avalonia 侧（待处理）」：A 17 + B 6 + C 4 共 27 处；
  抽查证实 WPF 已是 `Kernel/Graphics/IImage.cs`、`Utils/Attributes/MapToViewAttribute.cs`，
  Avalonia 仍是 `ITexture.cs`、`MapToViewAttubute.cs`。

## 4. 复核命令（怀疑本文件过期时先跑这些）

```bash
cd F:/Source/OngekiFumenEditor
git ls-remote origin refs/heads/master                    # 上游 master 是否已前进
git log --oneline <lastSyncCommit>..HEAD -- OngekiFumenEditor/     # 同步点之后 WPF 树上的提交
git diff --name-status <lastSyncCommit>..HEAD -- OngekiFumenEditor | wc -l   # 路径数（2026-09-29 时为 84）
git show --name-only --format= <commit> | grep -c '^Avalonia/'     # 该提交是否已同步到 Avalonia 侧
git show -s --format='%h %ad %s%n%p' --date=iso <mergeCommit>      # 同步 merge 的第二父 = 同步点
```

## 5. 更新协议

1. **触发时机**：完成一次 WPF → Avalonia 内容同步（整分支合并或逐条移植），或完成一次差异/缺口分析之后。
2. **必改字段**：§1 的「WPF 最后已同步 commit / 同步日期 / 同步方式 / 上一次对比分析报告」。
3. **必须追加**：在 §6 历史记录末尾加一行；**不得删除旧行**（历史基线是排查旧结论的依据）。
4. **同步点推进后**：§3 待同步清单按新同步点重算（重新列出仍待同步的提交），不是直接删掉。
5. 本文件是**跟踪文件**，必须提交进仓库；不要放进 `.workbuddy/` 等会被外部清理进程删除的目录。
6. `AGENTS.md` 在本仓库被 `.gitignore:284` 忽略（本地文件、不入库）：所以读写纪律写在**本文件**里，
   本文件才是唯一入库的权威记录；`Avalonia/AGENTS.md` 只是本地的工作提示。

## 6. 历史记录

| 日期 | 动作 | WPF 侧 commit | 合入 / 报告 | 说明 |
| --- | --- | --- | --- | --- |
| 2026-01-06 | 初始移植（分叉） | `a00e90ab4980` | `6d452ce16` startup huge porting from WPF to Avalonia | Avalonia 树由此状态复制 |
| 2026-09-03 | 对比分析 | `a00e90ab4980`..`8b2940785` | `Avalonia/docs/wpf-master-origin-master-comparison-2026-09-03.html` | 264 提交，合并基点 `a00e90ab4980` |
| 2026-09-19 | 对比分析 | `a00e90ab4980`..`8b2940785` | `Avalonia/docs/wpf-master-to-avalonia-migration-review-2026-09-19.html` | 265 提交，逐项核对是否已迁到 Avalonia |
| 2026-09-19 | 同步（合并） | `8b2940785` | `b26b79118` | WPF `origin/master` 并入 `avalonia12`；当前同步点 |
| 2026-09-29 | 建立本文件 | `8b2940785` | — | 记录同步点、分叉基线与 84 路径待同步清单 |
| 2026-09-29 | 反向差异分析（Avalonia → WPF 回移候选） | `8b2940785` | `Avalonia/docs/avalonia-to-wpf-editor-render-backport-review-2026-09-29.md` | 逐提交核对 Avalonia 侧编辑器渲染改动与 WPF 现状：A 可直接回移 12、B 需适配 3、C 不适用/已等价 9、D Avalonia 侧未落地 4；推荐顺序与可复用基准已列出 |
| 2026-09-29 | 反向回移落地（Avalonia → WPF，逐项签入） | `8b2940785` | 报告 §9（15 个 WPF 提交，`b785a155`…`45afda72`） | 已回移 **A1–A4、A6–A12、B1、B2**；**A5、B3 不做**；每项独立提交 + WPF 解决方案构建，关键项附临时差分冒烟；A1–A4 经独立只读评审判定 faithful（1 处有意偏差：A4 剪除未用组后重建帧内区间缓存）。**注意方向：本行是 Avalonia → WPF，不改变 §3 的 WPF → Avalonia 待同步清单。** |
| 2026-09-29 | 性能修复（WPF 侧，非同步） | `18c372e6` | `docs/render-performance-profile-2026-09-29.md` §8 进度 + 行「`OnEditorRender` Bullets LINQ 改直写循环」 | 预览模式子弹/Bell 分桶查询去 LINQ：`BinaryFindRange(yield)` + `Where` 逐 target 重枚举 → `BinaryFindRangeIndex` + 索引循环（谓词内联）直写目标桶（新增 `AddVisibleTGridRangeObjectsInto`），并清掉块内恒真内层 `if (IsPreviewMode)` 与死 `AsEnumerable()` 初始化。基准 `OngekiFumenEditor.Benchmark/Benchmarks/BulletBellQueryBenchmarks.cs`：T=1 下 0.58–0.80×、每帧分配 208–264 B → 0。**Avalonia 树尚未移植**：`Avalonia/src/OngekiFumenEditor.Avalonia/Modules/FumenVisualEditor/ViewModels/FumenVisualEditorViewModel.Drawing.cs:547-600` 仍是旧形态（含恒真内层判断、死初始化、`GetCurrentTGrid()` 取时刻）。不改变同步点。 |
| 2026-09-29 | 性能剖析（WPF 侧运行时测量，非同步） | `7f0f2953ea`（测量时 WPF 树 HEAD == 桌面部署版本） | `docs/render-performance-profile-2026-09-29.md` | EventPipe 采样/分配/GC + 计数器 + GCDump + SOS 堆转储，测量运行中的 `OngekiFumenEditor.exe`（PID 29936，稳态渲染谱面）。**不改变同步点。** 附带跨树核对（仅文件存在性与 MVVM 基类）：`GridBase` 通知模式两树相同但 Avalonia 用 CommunityToolkit（无 Caliburn 闭包）；`TGrid/XGrid` 算术分配、`VisibleLineVerticesQuery`、`GetChildObjectsFromTGrid` 等热点文件两树皆有，Avalonia **无 NAudio/WasapiOut**、**无 `DrawPlayableAreaHelper_new.cs`**。 |
| 2026-09-29 | 性能修复（WPF 侧，非同步） | `e67c3e1a`（含子模块 `Dependences/gemini` `3f6d5b2`） | — | 日志输出链路去 UI 阻塞：`OutputViewModel.Append` 由「每行 `StringBuilder.ToString()` + 全文替换 TextBox」改为「增量 `IOutputView.AppendText` + 合并刷新」；`FileLogOutput` 改为一次 drain 批量写文件（原先每行开关一次文件）；`Log` 队列把「入队 + 判断是否唤醒」与「空队列 + 停止」放在同一把锁下，顺带让 `WaitForAllLogWriteDone()` 成为真屏障。实测（真实窗口 + 真实 TextBox，5739 行/1.21 MiB 真实会话日志）：输出面板整批灌入 461986 ms → 202 ms、视图更新 5739 次 → 2 次、150 行/秒突发下输入延迟 p50 9452 ms → 1.4 ms（max 19918 ms → 64 ms）；文件日志 5739 行 1755 ms → 14 ms；前后视图中文本逐字符一致（1264680 chars）。**Avalonia 树没有对应输出面板模块（其日志只走 console/file），不改变同步点。** |
| 2026-09-29 | 回归工具（WPF 侧，非同步） | `dd97d9ad`（工具在 `OngekiFumenEditor.OutputPaneCheck/`） | — | 把上述输出面板的验收从临时脚手架固化成仓库常驻检查：真实窗口 + 真实 Dispatcher + 真实 `OutputView`/`TextBox`（窗口在屏外），覆盖自动滑动（开=跟尾并精确钉在末尾、关=保持读者位置 top/middle/bottom 且不被新日志拽走、切回=下一次刷新重新钉尾）、清理（视图清空 + 之后内容无丢失/重复）、以及吞吐与输入延迟测量。`dotnet run --project OngekiFumenEditor.OutputPaneCheck -c Release`，检查失败退出码 1；已登记进 `OngekiFumenEditor.sln`。旧实现同样通过全部行为检查（最终状态逐字符一致），差异只在成本：同场景 555 行 1889 ms → 26 ms。 |
| 2026-10-07 | 修复（WPF 侧，非同步） | `3c94592e` | 回归用例在 `tests/mcp-e2e/suites/70-metainfo-check.mjs` | `WrongLocation` 规则接受水平轨道段：整段 T 相同、只有 X 变化（如同一时刻的 WLS/WLE 瞬时墙）的段在该时刻覆盖一段 X 区间，物件落在区间内（含 1 单位容差）即算贴合轨道，不再因零时长段插值只取起点键而误报。新增 MCP e2e 回归用例（建墙 + 零时长段 + 3 个 tap：终点键/区间内不报、区间外仍报）。实测：真实谱面（0836_03）8 条误报清零、其余结论不变；e2e 全套 1224/1224 通过。**Avalonia 树尚未移植**（`Avalonia/src/OngekiFumenEditor.Avalonia/Modules/FumenCheckerListViewer/Base/DefaultRulesImpl/DockableObjectWrongLocationCheckRule.cs` 仍是旧形态）。不改变同步点。 |
| 2026-10-07 | 修复（WPF 侧，非同步） | `6968f757` | 回归用例在 `tests/mcp-e2e/suites/70-metainfo-check.mjs` | `ObjectTimelineNotAligned` 改为格点判据：偏移量与拍长的最大公因数 ≥ 10 网格（4/4 下即 1/48 拍 = 1/192 音符；短拍号放宽到 ≥ 1/48 拍；分子为 0 或不整除 ResT 的拍号退化为整 TGrid 单位）→ 全整数运算。既消除旧浮点判等在拍序号变大后把 1/3 算成 3.0000000000000426 的误报，也覆盖 3/8、5/8、7/12 等被旧 `{1/n,(n-1)/n}` 允许集漏掉的 k/n 位置。语料实测（4871 张谱面 / 1,569,151 个 tap）：旧逻辑 52,780 条报告 → 新 95 条（消除 52,728；新增 43 条均为 1–5 网格级真离格）。真实谱面 0836_03（9 条）与 1192_03（19 条）全部清零；e2e 全套 1228/1228。**Avalonia 树尚未移植**（`Avalonia/src/OngekiFumenEditor.Avalonia/Modules/FumenCheckerListViewer/Base/DefaultRulesImpl/CommonObjectTimelineNotAlignedCheckRule.cs` 仍是旧形态）。不改变同步点。 |
| 2026-10-07 | 新增检查规则（WPF 侧，非同步） | `ea74d3c5` | 回归工具 `OngekiFumenEditor.FumenCheckerTests/`（按 csproj 单独调用，不入 sln）+ `tests/mcp-e2e/suites/70-metainfo-check.mjs`（ruleCount=22） | 依据游戏本体（SDDT 1.60，`D:\sddt160`）的 Reader/运行时代码，新增 7 条「游戏侧会崩溃/卡死」规则：`BulletPalleteDuplicateId`（BPL id 重复 → 字典 Add 抛异常）、`SoflanPatternMissingForArea`（ISF 组无对应 soflan 且区域内有 Hold → `lane.format()` 字典索引崩溃）、`OrphanLaneRecord`（延伸段无起点 → recID=-1 残缺轨道 / 第二条则字典重复键）、`ColorfulLaneRecordColumns` 与 `BeamRecordColumns`（列数不足 → 按列索引越界）、`HoldProgressJudgeLoop`（PROGJUDGE_BPM 相对该段 BPM 过大 → 判定点步长 0、读谱死循环）、`BpmOutOfRange`（BPM ≤0 → 时间轴换算被跳过）。为此引入解析期缺陷通道 `OngekiFumen.ParseIssues`（解析器上报重复 BPL id / 孤立延伸段 / 列数不足），lane/beam 解析器补齐列数守卫；`EnemySetCheckRule` 扩为 WAVE1 与 BOSS 任一缺失都报 Error（游戏侧 `if (!flag2 || !flag)` 会丢弃整组 EST，旧规则只查 BOSS 且仅 Suggest），`ObjectTimelineNotAligned` 在 BPM 非法时跳过（原先会从 `TimeSpan` 抛异常打崩整批检查）。验收：新 harness 66/66（golden 零告警基线、逐规则正反用例、kitchen-sink、67 张样例谱面 sweep），e2e 1228/1228；官方谱面 0836_03 / 1192_03 在 22 条规则下仍零告警。**Avalonia 树尚未移植**（其 `Modules/FumenCheckerListViewer/` 仍只有旧 15 条规则，也没有解析期缺陷通道）。不改变同步点。 |
| 2026-10-08 | 新增检查规则（WPF 侧，非同步） | `22586507` | 回归用例在 `OngekiFumenEditor.FumenCheckerTests/`（按 csproj 单独调用，不入 sln） | 新增 `DefaultSoflanLastSpeedNonPositive`（警告档 `problem`）：取默认变速组（组 0）内 TGrid 最大的一条变速记录，其 Speed ≤ 0（非正速）即报——非正倍率会让游戏侧的时间轴映射停滞/倒退；既有 `Soflan` 规则只查「组末尾累积倍率是否回到 1x」，覆盖不到最后一条变速取值本身。描述走本地化资源（en/zh-Hans/ja + Designer）。验收：harness 75/75（新增 3 用例：默认组末条 0x→命中、0.5x→不报、非默认组 0x→不报；kitchen-sink 9 条同谱各命中一次），样例谱面 sweep 67 张仅 1 条真实命中（`22863_04` 以 `SFL 65 960 120 0x` 收尾且其后仍有音符，已登记白名单），e2e 全套 1228/1228（ruleCount=23），官方谱面 0836_03 / 1192_03 在 23 条规则下零告警。**Avalonia 树尚未移植**（其 `Modules/FumenCheckerListViewer/` 仍只有旧 15 条规则）。不改变同步点。 |
| 2026-10-08 | 修复（WPF 侧，非同步） | `9aeb073c` | 验证用 headless 探针（脚本未入库） | 音频加载不再经 NAudio `AudioFileReader` 的 ACM 路径：`WAVE_FORMAT_EXTENSIBLE`（如 24bit PCM 的 wav）在 `AudioFileReader` 里会走 `acmFormatSuggest` 转码，缺 ACM 驱动的机器上直接 `NoDriver calling acmFormatSuggest` 失败，`DefaultMusicPlayer.Load` 抛错后采样为空——播放与 AudioPlayerToolViewer 波形/频谱都没有内容。改为 `AudioCompatibilizer.OpenSampleProvider`：优先 `WaveFileReader` + 按位深/SubFormat 的托管转换器（PCM 8/16/24/32、float32），托管覆盖不到的（ADPCM/µ-law/mp3/extensible-float）才回退 `AudioFileReader`；音乐与音效两处调用点统一，并顺带释放底层 reader。验证：同机同文件 A/B 探针（旧路径复现 ACM 失败；新路径解出 129.94s / 48kHz / 2ch / 12,474,370 采样、峰值 1.0）；编辑器构建 0 error；checker harness 75/75。**Avalonia 树尚未移植**（其 `Kernel/Audio/NAudioImpl/` 走 `INAudioFileReaderFactory` + `ToSampleProvider()`，结构不同、本次未改，是否需要对应处理未核实）。不改变同步点。 |
| 2026-10-08 | 性能审查（WPF 侧，非同步） | `5548703e` | `docs/fumen-load-performance-audit-2026-10-08.md`（26 条编号清单 + 实测基线，**尚未实施**） | 对「点开工程 → 编辑器可用」整链做只读审查：解析文本热路径（每行按目标类型重复整行切分、数值转换全走 LINQ 而 Span 快速路径成死代码、按 RecordId 找 lane 触发 IntervalTree 整表快照拷贝）、对象进模型（`IntervalTree.Add` 线性去重、排序集合逐条 `List.Insert` 且解析期未用批处理、每物件多路 PropertyChanged 订阅、TGrid setter 闭包+全局并发字典）、加载编排（同一音频整曲解码两次、四段重活严格串行、就绪前阻塞式 LOH CompactOnce、WASAPI latency=0 忙轮询、Music.xml 解析两次）共 26 条，逐条给 file:line、机制、收益与改动风险，并含建议实施顺序与「已做到位、不要重复建议」清单。实测基线取自编辑器自身分步日志（0836_03 解析 0.61 s / 全程 2.61 s；1192_03 2.08 s / 5.38 s）；仓库 BDN 因本机杀软杀子进程未能给出语料级数据。**Avalonia 树未覆盖**（其音频/渲染结构不同）。不改变同步点。 |
| 2026-10-08 | 性能修复（WPF 侧，非同步） | `1a71946a` | 审查清单第 18 条 + `docs/fumen-load-performance-audit-2026-10-08.md` | 打开工程不再为「取音频时长」整曲解码：`IAudioManager` 新增 `GetAudioDurationAsync`（wav 读 RIFF 头、mp3 走 `Mp3FileReader` 帧索引、acb 先走转换落盘缓存再读 wav 头；取不到回退 `LoadAudioAsync`），6 处调用点（快速打开含手工选择音频分支、列表浏览器、新建工程对话框、MCP 两处、命令行）全部切换，旧 `CalcAudioDuration` 删除；时长与旧路径同源同值（同为对应 reader 的 `TotalTime`）。实测 0836_03（音频为 acb）：解析前段 1.58 s → ~0.31 s（其中新增的时长读取 9 ms）；构建 0 error、harness 75/75。**Avalonia 树尚未移植**（其 `IAudioManager` 需补同名成员；Avalonia 音频走 `INAudioFileReaderFactory`，实现方式可自定）。不改变同步点。 |
| 2026-10-08 | 新增功能（WPF 侧，非同步） | 工作区改动（未提交） | 校验工程 `OngekiFumenEditor.RhythmAnalysisCheck/`（按 csproj 单独调用，不入 sln）+ `docs/rhythm-spectrum-design.md` | 新增音频频谱节奏曲线（「看得见节奏」）：`Kernel/Audio/Rhythm/`（1024 点 Hann STFT，5ms/帧 → 对数幅度 → 每 bin 150ms 背景窗口抑制持续音 → 低/中/高三频段谱通量 → 分频段局部自适应归一化 → 加权合成一条 0–1 曲线），并在 AudioPlayerToolViewer 叠加这一条镜像曲线（`RhythmGeometry.BuildCurve`，按像素列降采样，默认开、开关 `ShowRhythmCurve`、颜色 `WaveformRhythmCurveColor`），显示侧再做一次色调映射 `RhythmCurveTone`（局部均值强调 λ + γ 压缩，均在原生帧率、降采样之前施加，读取范围外扩模糊核半径、曲线首尾之外补 0 以保证窗口边缘与歌曲末尾都不产生伪影；强度由 `RhythmCurveIntensity` 下拉档位给出：Default=原样、Enhanced=1.5/0.7、Strong=2.0/1.3）。分析侧只产出曲线：起音事件/音频节拍线/面板 BPM 读数与速度估计按作者要求**整体移除**（不是默认关闭）。验收：合成用例 14/14（150BPM 鼓组 p90/mean=2.85、150/150 击打为局部凸起、击打均值/整体均值=2.81；纯踩镲 75/75 凸起、比值 7.13；持续和弦 p90/mean=1.25 保持平坦；静音全零；16bit→null；几何 6 项）；真实歌曲 3 首 216–275s 分析 0.9–1.2s、p90/mean 1.82–1.94；实机（Debug、真实窗口后台最小化）日志 `[Rhythm] 分析完成 3647ms, 曲线帧数=33033`、整会话 0 条 ERROR。**Avalonia 树尚未移植**（其 `Modules/AudioPlayerToolViewer/` 只有包络波形、`Kernel/Audio/` 无 `Rhythm/`；移植点：新增 `Kernel/Audio/Rhythm/` 与 `RhythmGeometry`、MVVM 侧曲线接入、对应设置项与三语资源）。不改变同步点。 |
| 2026-10-09 | 节奏曲线算法切换（WPF 侧，非同步） | 工作区改动（未提交） | `docs/rhythm-spectrum-design.md` §3、§7 + 独立校验工程 `OngekiFumenEditor.RhythmAnalysisCheck/`、`OngekiFumenEditor.RhythmDiagnostics/`（均不入 sln） | `DefaultRhythmAnalyzer` 默认切换到已验证的敏感方案：1024 点周期 Hann、200fps、15ms 滞后谱沿频率轴取 ±1 bin 最大值、正差分减 0.03、σ=7.5ms 高斯平滑、分频段 3s 局部归一化（尺度下限 `max(0.1, 原始通量 P95×0.25)`）、1/1/0.6 合成；不加相干能量门控、BPM 依赖或曲目特判。旧 150ms 背景均值与 50ms 平滑从生产删除，仅作诊断研究对照；诊断生产基线随之迁移。IRhythmAnalyzer 契约、MEF、曲线数据格式与 UI/强度档映射均不变。验收：常驻行为校验 **34/34**；250BPM 内部击打 58/58、120ms 长尾后弱同音色击打 2/2，恒幅音/小幅纯音高颤音/和弦+极小噪声均无内部可见假峰；music0964 全曲 27939 帧逐帧诊断误差 0，93.010s 弱二次峰高度 0.1705（Enhanced 后 0.1053），生产几何 PNG 中仍独立可见；14 组冻结 holdout 的逐帧误差均为 0。敏感方案仍会在宽带噪声与长尾上产生额外峰，未宣称准确鼓点检测。**Avalonia 树尚未移植**，本次未改 Avalonia 代码，不改变同步点。 |
| 2026-10-09 | 清理（WPF/Avalonia 侧，非同步） | 工作区改动（未提交） | — | 静态核对确认 WPF 主渲染路径使用 `DrawPlayableAreaHelper_new`、旧 `DrawPlayableAreaHelper.cs` 无实例化；Avalonia 同名 helper 仍由主视图与测试使用。移除 WPF 旧 helper、Earcut 子模块及两棵树中的项目引用、解决方案条目和 CI 初始化项；同步点不变。 |
| 2026-10-11 | 修复（WPF 侧，非同步） | `b439ef5f` | 真实 GUI：用 Debug 构建快速打开无音频的裸 ogkr，音频选择框可见可选（选定后加载到 `Ready`）；另有未入库的最小 WPF 复现工程对照（旧顺序必现冻结，新顺序正常） | 修「加载对话框卡在等待手动选择音频文件、音频选择框永不显示」：`EditorLoadingSession.Begin` 改为 `BeginAsync`，等加载对话框真正显示（`EditorLoadingDialogViewModel.ViewShownTask`，视图 Loaded / 提前结束 / 显示失败都会完成）后才把 session 交还调用方。原先流程在第一个真正异步点之前全是同步代码（裸 ogkr 的音频定位没有 await），会先一步进入音频选择框自己的模态循环；排队中的「显示加载对话框」操作随后只能在该循环里执行——两个模态循环嵌套顺序倒置，选择框窗口已创建但永不显示、整条加载流程死锁且取消按钮也失效（只能杀进程）。5 个调用点（`DocumentOpenHelper` ×2、`FumenVisualEditorViewModel.DoNew/DoLoad`、`OgkiFumenListBrowserViewModel.LoadFumen`）改用 `await BeginAsync`。Avalonia 树没有加载对话框设计（其 FastOpen 直接弹选择框），不受影响，不改变同步点。 |
| 2026-10-11 | 新增功能（WPF 侧，非同步） | `514249b6` | 一次性 MCP 探针验证（脚本未入库，位于 `tests/mcp-e2e/.tmp/`） | 拖动物件时水平位置强制整数 XGrid 单位：新设置 `ForceXGridIntegerUnit`（默认开；设置窗口「文档→编辑器」页「用户交互」组；en/zh-Hans/ja 三语 + tooltip）开启时 `DefaultObjectInteractiveAction.OnMoveCanvas` 把 XGrid 取整到最近整数 unit（`XGridCalculator.RoundToIntegerUnit`，半值远离零，Grid 置 0）；已吸附轨道的 Tap/Hold/HoldEnd 拖动当帧由轨道接管 X 时保持精确贴合、不取整（`IsXGridSnappedToLaneThisMove` 帧标记，Dockable/HoldEnd 两处均置位；HoldEnd 贴合分支由 `laneX ?? relativePoint.X` 显式化，行为等价）。实测（自建 X=1.5 轨道）：自由物件 1.7→2 且 Grid=0、吸附 Tap 与吸附 HoldEnd 均保持 1.5、关闭开关恢复 1.7；mcp-e2e 全套 1228/1228。**Avalonia 树尚未移植**（其 `DefaultObjectInteractiveAction.cs` 无对应取整与切换开关），不改变同步点。 |
| 2026-10-11 | 清理与守卫（WPF 侧，非同步） | 工作区改动（未提交） | 一次性 MCP 探针验证（脚本未入库，位于 `tests/mcp-e2e/.tmp/`） | 移除 `IsLocked` 体系：删除 `IsLocked`、`EditorLockedVisibility`、`LockAllUserInteraction`、`UnlockAllUserInteraction` 及全部关联（7 处鼠标/拖放交互的锁定检查、剪贴板 2 处、InterpolateAll/StandardizeFormat 的锁定调用、`Resources.EditorLock`/`EditorUnlock` 三语文案），`IsDesignMode` 简化为 `!IsUserRequestHideEditorObject`。并为物件增删改查快捷键命令补编辑模式前置检查（预览模式下 Toast 复用 `Resources.EditorMustBeDesignMode`「请先将编辑器切换到编辑模式」）：Delete/Ctrl+A/Esc、快速放置 Tap/Hold、5× 放置到各轨道、换可停靠轨道类型、critical/曲线控制点、Flick 方向、选整条轨道/关联曲线、菜单全选/反选/镜像 XGrid；批量模式三入口（Alt+B 进入、子模式切换键、批量鼠标放置/删除）；`HideOrShow`（切模式本身）按指示不加检查。实测：预览模式下各命令被拦且谱面与选择状态不变、切回编辑模式恢复（探针 9/9）；mcp-e2e 全套 1228/1228。**Avalonia 树暂未处理**（按指示），不改变同步点。 |
| 2026-10-11 | 文案排版（WPF 侧，非同步） | `e91c969a` | — | 设置窗口 35 条「勾选／取消勾选」结构的 tooltip 改为多行显示：首行上下文（如有）、勾选行、取消勾选行、补充说明行（如有），换行以 `&#xA;` 写入 .resx 值；三语（en/zh-Hans/ja）各 35 条；非该结构的提示文案不变。实测：构建 0 error；运行时探针读取编译后资源为 3 行（4/4）。**Avalonia 树暂未处理**（按约定），不改变同步点。 |
| 2026-10-11 | Tooltip 补全（WPF 侧 + gemini 子模块，非同步） | `ca3410d4` | 一次性 MCP 探针验证（脚本未入库，位于 `tests/mcp-e2e/.tmp/`） | 三处 UI 补 tooltip：①「编辑器设置」工具窗 15 项（勾选／取消勾选多行，沿用 `SettingsToolTipEditor*` 命名）；②子弹管理面板 14 处（新建／删除／过滤按钮、过滤框、10 个列头）；③工具箱 24 个物件列表项（新增「物件作用」描述）。工具箱 tooltip 经 gemini 子模块实现：`ToolboxItemAttribute.Description` + 可选 `IToolboxItemLocalizer` MEF 钩子（主仓库 `ToolboxItemLocalizer` 用资源解析、缺失时原样回退；子模块提交 `77aba07`）；三语（en/zh-Hans/ja）共新增 53 条资源。实测：构建 0 error（含子模块）；运行时探针 8/8（本地化解析与回退、生成器 attribute 数据链、ViewModel 转发、设置／子弹／工具箱资源抽样）。**Avalonia 树暂未处理**（按约定），不改变同步点。 |
| 2026-10-11 | Tooltip 补全（WPF 侧，非同步） | `bd04fc19` | 一次性 MCP 探针验证（脚本未入库，位于 `tests/mcp-e2e/.tmp/`） | 三处补 tooltip：①「变速组列表」11 处（建组输入/按钮、两个列表共 8 个列头、变速点列表开关）；②属性浏览器操作视图 6 处（Beam 两条拖拽条、Wall 两条拖拽条、合并轨道、原地生成轨道）；③「音频延迟调整」窗 12 处（两个输入来源、两个浏览按钮、重算物件复选（多行勾选／取消勾选）、按秒／按 TGrid 模式及 Unit/Grid/BPM 字段、处理按钮）；三语（en/zh-Hans/ja）各新增 29 条资源。实测：独立输出目录完整构建 0 error；独立实例运行时探针 5/5（抽样资源解析、多行格式）。**Avalonia 树暂未处理**（按约定），不改变同步点。 |
| 2026-10-11 | 修复（WPF 侧，非同步） | `2c8a6a3d` | 独立验证：Python 复算脚本 + 临时 WPF 验证工程（均未入库，位于 `%TEMP%`） | 修正 OGKR `T_*`（尤其 T_TOTAL/T_HOLD/T_SHOLD）的 Hold 判定公式，对齐游戏本体：① `HoldTickStepCalculator.Calculate` 改为逐位复刻游戏 `MU3.Reader.BPM.getProgressJudgeGrid()`——BPM/PROGJUDGE 以 float32 参与、BPM 先按 `Mathf.Max(bpm, 3.75f)` 抬到 3.75 以上，唯一有意偏离是结果夹在 `[1, int.MaxValue]`（游戏在极端输入下会把步长算成 0 或溢出为负，其判定点循环会失去推进性/死循环，编辑器不复刻该缺陷）；② `FumenStatisticsCalculator.CalculateHold` 删除行内重复实现、统一调用 `HoldTickStepCalculator`，基准由 `MetaInfo.TRESOLUTION >> 2` 改为 `DefaultStandardBeatLen`（=1920/4，与 `Hold.CalculateJudgeTGrid` 判定点绘制一致），闭环 Avalonia 文档记录的「两处分辨率基准不一致」；③ PROGJUDGE_BPM 合法阈值改为与游戏 Header.decode 一致（`<= 1.00001 → 240`；原实现接受 `>= 1`，会把游戏实际读作 240 的值写进文件并按其统计）；④ 删除不再使用的 `FumenStatisticsInvalidHoldTiming` 资源（en/zh-Hans/ja + Designer）。核对结论：`T_TOTAL = T_TAP + T_HOLD + T_SIDE + T_SHOLD + T_FLICK` 的分类与游戏 `NotesManager._totalNotes` 一致（Hold 起点计 Tap/SideTap、judgeList 每点计 Hold/SideHold 且恒含终点、起点单独一次、Bell 不入 total）——即 Hold 的 combo 贡献 = 起点 1 + 含终点在内的全部判定点。验证：49 张真实 ogkr 独立复算（游戏算法对照）修复前后均与文件 T_* 一致（样本无 BPM<3.75，输出不变）；40 万随机 + 2 的幂边界对照，新算法与游戏 float32 算法逐位一致（0 差异）；临时 WPF 验证工程 43/43（含 3.0 BPM 场景 T_HOLD 549 对旧公式 1280、跨 BPM 150→480 为 20、240→3.0 为 557；wall/CR/tap/flick/bell 分类与 T_TOTAL 自洽；Coerce/TryParse 阈值）；WPF Debug 构建 0 error。**Avalonia 树尚未移植**：其 `HoldTickStepCalculator.cs` 仍是 log2 闭式（无 float32/3.75 下限、阈值 1f），`FumenStatisticsCalculator.cs` 仍传 `timeResolution_ >> 2`，测试 `HoldTickStepTests.cs` 固化了旧行为（移植时需同步更新）。不改变同步点。 |
| 2026-10-11 | 新增功能（WPF 侧，非同步） | `2c8a6a3d`（与上一行同一提交；本轮改动随该提交一并入库） | 真实 WPF 渲染探针（临时工程，未入库，位于 `%TEMP%`）：屏外窗口 + 真实 BAML/DataGrid/绑定 | 谱面统计对话框「T_* 命令」页新增两项派生指标：① **白金分数满分**（行「白金分数」/Platinum score/プラチナスコア）= `T_TOTAL × 2`，依据游戏 `Counters.addPlatinumScore`（每判定单元最多 2 分）与 `updatePlatinumScore` / `DataManager` 的 `platinumScoreMax = totalNotesNum × 2`（已核对游戏 `volumeNotesTech` 8 槽权重全为 1，故与加权口径等价）；② **HoldTick 贡献占比**（行「HoldTick 占比」）= `(T_HOLD + T_SHOLD) / T_TOTAL`，以一位小数百分比显示，描述列展开分子分母（如 `66.7%` 对应 `16 / 24`）。实现：`FumenStatisticsResult` 新增 `PlatinumScoreMax/HoldTickObjects/HoldTickShare`（由 `FumenStatisticsCalculator` 统一计算，可供脚本/导出复用）；`StatisticsRow` 新增可选 `ValueText`（仅命令页值列改绑 `CountText`，百分比等非整数指标可显示，对象页不受影响）；三语资源 en/zh-Hans/ja + Designer 各新增 4 条（`FumenStatisticsPlatinumScore[Description]`、`FumenStatisticsHoldTickShare[Description]`）。实测：因本机有运行中的 `OngekiFumenEditor.exe` 与 VS 占用原输出目录，完整构建的复制阶段不可用（编译阶段 0 错误）；改在隔离沙箱（复制现有 Debug 输出并用 `obj` 新编译主程序集覆盖）运行验收探针 **ALL PASS**——数据层（`PlatinumScoreMax=48`、`HoldTickObjects=16`、`Share=0.666667`；空谱面 0/0）、ViewModel 行（9 行、`CountText="48"` 与 `"66.7%"`、描述含 `16`/`24`）、真实窗口渲染（TabControl/命令页 DataGrid 定位成功、值列绑定路径 = `CountText`、渲染后单元格实际文本 `48` 与 `66.7%`、描述列非空）。**Avalonia 树尚未移植**（其 `FumenStatisticsResult`/`FumenStatisticsDialogViewModel`/`FumenStatisticsDialogView` 均无对应字段与行），不改变同步点。 |
| 2026-10-20 | 实施方案文档（WPF 侧，非同步） | 本次仅文档改动，未修改功能代码 | [docs/pr45-bullet-placement-implementation-plan.md](../docs/pr45-bullet-placement-implementation-plan.md) | 基于 PR #45 功能需求，静态核对当前 WPF 管理器、鼠标／拖放、吸附、撤销及快捷键入口，整理连续放置、取消保护、伤害循环的六阶段实施流程与验收清单；Q-1～Q-4 给出推荐口径但未改写为已确认需求。功能开发与 GUI 验收尚未执行。**Avalonia 树本次未处理，不改变同步点 `8b2940785`。** |
| 2026-10-20 | 界面约束确认（WPF 文档，非同步） | 本次仅文档改动，未修改 XAML 或功能代码 | [功能需求](../docs/pr45-bullet-placement-functional-requirements.md) U 节、[实施方案](../docs/pr45-bullet-placement-implementation-plan.md) F-2 / V-12 | 按用户要求以 PR #45 指定的 `FumenBulletPalleteListViewerView.xaml` diff 为硬约束，核对原始补丁（视图 blob `30f7bf18c → 271be5a41`）：新增宽 110 的“连续放置”列、两个 CheckBox 及原事件绑定，保留右侧原 Bullet／Bell 创建和克隆入口、操作列宽 240。撤销先前缩短标题、删除旧入口和收紧布局的建议，并同步调整拖放口径与验收；未进行 GUI 验收。**Avalonia 树本次未处理，不改变同步点 `8b2940785`。** |
| 2026-10-20 | MVVM 约束修订（WPF 文档，非同步） | 本次仅文档改动，未修改 XAML 或功能代码 | [功能需求](../docs/pr45-bullet-placement-functional-requirements.md) U 节、[实施方案](../docs/pr45-bullet-placement-implementation-plan.md) F-1 / F-2 / V-1 | 按用户要求移除 U-3 原事件契约，覆盖上一条记录中“保留原事件绑定”对新增复选框的要求：改用状态绑定与命令，由唯一放置会话驱动勾选；ViewModel 不持有控件、不直接修改控件属性、不依赖加载或数据上下文事件同步状态。其余 U 编号、界面外观布局、右侧既有入口和 A／B／C 功能基线保持不变；未进行 GUI 验收。**Avalonia 树本次未处理，不改变同步点 `8b2940785`。** |
| 2026-10-20 | 预览绘制落点确认（WPF 文档，非同步） | 本次仅文档改动，未新增 helper 或修改功能代码 | [实施方案](../docs/pr45-bullet-placement-implementation-plan.md) R-8 / F-3 / V-3 / V-11 | 按用户指定，在方案中将 A-3 的绘制落点确定为 `FumenVisualEditor/Graphics/Drawing/Editors/DrawProjectilePlacementPreviewHelper`：复用现有绘制上下文与投射物绘制资源，读取与正式放置共享的吸附后候选位置；不另算吸附规则、不注册物件命中、不修改谱面。明确静止指针下视口／吸附设置变化时的预览刷新及 helper 生命周期接入。尚未实施或进行 GUI 验收。**Avalonia 树本次未处理，不改变同步点 `8b2940785`。** |
| 2026-10-20 | 预览请求接口设计（WPF 文档，非同步） | 本次仅文档改动，未修改生产接口 | [实施方案](../docs/pr45-bullet-placement-implementation-plan.md) R-9 / I-1 / F-1 / F-3 | 按用户要求规划 `IFumenBulletPalleteListViewer.IsRequestPlaceBatchProjectilePreview` 与 `RequestBatchPlaceProjectileInfo`，新增信息契约 `IPlaceBatchProjectileInfo` 描述模板和 Bullet／Bell 类型；方案建议以只读 `Pallete`、`IsBell` 表达内容，请求标志由信息是否存在派生。管理器呈现唯一放置会话的请求，绘制 helper 通过接口消费，不复制维护状态；补充空值、通知、实例复用及跨谱面预览保护约定。接口和 helper 尚未实施，未进行 GUI 验收。**Avalonia 树本次未处理，不改变同步点 `8b2940785`。** |
| 2026-10-21 | 功能实现与回归（WPF 侧，非同步） | `48c08772`（`WIP` 检查点）；后续解耦改动未提交 | [实施记录 §6](../docs/pr45-bullet-placement-implementation-plan.md#6-实现与验证记录2026-10-21)、[独立回归工程](../tests/bullet-placement/BulletPlacementCheck.csproj) | 完成 PR #45 子弹管理器持续放置与伤害快捷键：新增只读 `IPlaceBatchProjectileInfo`／管理器请求属性及 MVVM 互斥勾选，保留指定 diff 外观和旧创建／克隆入口；编辑器持有唯一会话，复用吸附与提交链，点击／拖动释放一次一个并保持会话；新增 `DrawProjectilePlacementPreviewHelper`，复用贴图和锚点、无谱面／命中副作用；B-1 右键取消由绘图区原有鼠标事件完成，B-2 由 `IEditorDocumentManager.OnActivateEditorChanged` 判断，B-5 由编辑器原有 `Grid_Drop` 在 Drop 时取消，未额外订阅窗口 `ContextMenuOpening`／`QueryContinueDrag`；未注册任何窗口鼠标事件，左键手势清理在原有 `OnMouseDown`／`OnMouseUp` 内完成。输入接线在 `FumenVisualEditorViewModel` 构造函数订阅 `IEditorDocumentManager.OnActivateEditorChanged` 并在 `Dispose` 解除；`FumenVisualEditorView.xaml.cs` 保持原版，不再依赖视图生命周期注册输入事件。采用方案 D-1～D-4，已回写需求 Q 节。验证：WPF Debug 构建成功；独立行为／真实 XAML 路由／Skia CPU 光栅回归 212 项通过；既有 MCP 全套 1228/1228；后台真实实例完成放置、F13 配置加载与路由、Undo／Redo 和预览截图。物理输入、浮动窗口、原生 OLE 拖拽及其他渲染后端未逐项交互验收，边界见实施记录。测试实例停止，临时配置还原。**Avalonia 功能代码本轮未处理，不改变同步点 `8b2940785`。** |

| 2026-10-18 | 修复（WPF 侧，非同步） | `f47b823f`、`85799db1`、`0a7e4251`、`2e2c8a87` | 一次性验证工程 `tests/mcp-e2e/.tmp/undo-check`（未入库；40 项断言全过）+ `dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug` 0 error + 后台启动冒烟（自建实例启动到 MCP ready 无异常后停止） | 为四项此前不进 Undo/Redo 的编辑器操作补封装：① TGrid 计算器「赋给选中物件」改为 `LambdaUndoAction`（`TGridCalculatorToolViewerViewModel.CreateApplyTGridAction`）；②「重算编辑器滚动高度」改为命令内联 `LambdaUndoAction`（撤销恢复旧 `AudioDuration` 并重算）；③ 变速分组新建与拖拽移动改为 `LambdaUndoAction` / `FumenSoflanGroupListViewerViewModel.CreateMoveAction`（`SoflanGroupWrapItemGroup.Insert` 取代无调用者的 `InsertBefore`，新增三语资源 `SoflanGroupMove`；拖到空目标不再丢项）；④ 辅助菜单「调整可停靠物件水平位置」改为单个批量 `LambdaUndoAction`。**Avalonia 树尚未移植以上四项，本次不改变同步点。** |

| 2026-10-25 | 清理（WPF 侧，非同步） | `cf367160` | `docs/sixlabors-removal.md` + `tests/sixlabors-removal/`（按 csproj 单独调用，不入 sln） | 移除 `SixLabors.Fonts 2.1.3` / `SixLabors.ImageSharp 3.1.12`（顺带消除 ImageSharp 3.1.12 的 Moderate 漏洞 GHSA-gwg2-r3hj-4w44）：字体枚举改用 `SKFontManager.Default.FontFamilies`（新增 `Kernel/Graphics/Text/SystemFontFamilyProvider`，替换 Skia 绘制与设置页两处，删除无消费者的 `FontHandle.FilePath`）；图片解码/拉伸/垂直翻转/PNG 编码改用 SkiaSharp 版 `Utils/ImageUtils`（替换 jacket 生成、`ImageLoader` 的 AB 分支、`LoadCardImageConverter`），像素语义保持未预乘 RGBA32 与原有翻转方向。`TexturePlugin.dll` 仅在未被调用的 `TextureImportExport` 中引用 ImageSharp，jacket 生成/读取路径实测不加载。验证：Release 构建 0 error；`tests/sixlabors-removal` 47/47 通过（含 Generate→AB→ImageLoader→Converter 端到端、错误路径、字体缓存与方向断言）；`project.assets.json`/`dotnet list package`/Release 产物无 SixLabors；自构建实例启动冒烟正常。**Avalonia 树仍使用 SixLabors，本次未处理，不改变同步点 `8b2940785`。** |

## 本次 WPF 独立改动（2026-10-16）

- WPF：子弹和激光判定范围显示。
- Avalonia：本次未移植。
- 不改变现有同步点。

## 2026-10-18：PR 排版整理

- 按官方 `.editorconfig` 及相邻 WPF 代码整理缩进、初始化器和回调换行，功能不变。
- Avalonia 代码本次未处理，不改变同步点。

## 2026-10-21：PR #44 判定范围重写（WPF）

- WPF：弹幕落点与命中范围共用目标解析规则，包含玩家历史位置、速度安全边界及确定性随机包络；实际落点实体带状绘制，随机范围以虚线包络绘制。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-21：PR #44 后续修复（WPF）

- WPF：Beam 判定带宽度改用 `WidthId.WidthDraw`，对齐游戏 `BeamNote.setup` 的 widthID 1..5 → 2/3/4/12/20 映射（`ed0de203`）。
- WPF：投射物 0 速取命中帧玩家位置、负速保留反向轨迹与命中后落点，复刻游戏 `calcNoteFrameAimBulletCreate`（`a45e222f`）。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-21：判定范围开关迁移到全局设置（WPF）

- WPF：`ShowBulletHitRanges`/`ShowBeamHitRanges` 从 `FumenVisualEditorViewModel` 迁移到 `EditorGlobalSetting`（默认开启，设置窗口「文档→编辑器→渲染」页提供开关并随 Apply 保存）；移除编辑器右键上下文菜单中的两个开关。
- 测试：`tests/hit-ranges` 覆盖全局设置默认值与设置页绑定探针；构建 0 error、回归通过。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-21：判定范围绘制目标缓存开关（WPF）

- WPF：`BulletHitRangeDrawingTarget`/`BeamHitRangeDrawingTarget` 在构造函数读取一次全局开关并订阅 `EditorGlobalSetting.Default.PropertyChanged` 更新字段，渲染只读字段；实现 `IDisposable` 取消订阅。
- 测试：`tests/hit-ranges` 增加关闭开关后不生成绘制命令的断言。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-21：判定范围与玩家位置查询分配优化（WPF）

- WPF：`BulletHitRangeDrawingTarget`/`ProjectileBatchDrawTargetBase` 每帧缓存玩家位置委托，消除每个子弹/铃铛 64 B 的委托分配；`BeamHalfWidthPixels` 改为直接调用 `ConvertXGridToX`，去掉每个 Beam 的 lambda/闭包；`PlayerLocationRecorder.GetLocationXUnit` 改用 `SortableCollection` 索引器，消除 `ElementAtOrDefault` 的 80 B/op 枚举器分配。
- 基准（Release，2,000,000 次）：`Resolve`（FixField/Player）、`GetLocationXUnit`、Beam 半宽均为 **0 B/op**；优化前分别为 64、144（含 recorder 80）、80、0 B/op（Beam 的闭包被 JIT 栈分配，但委托调用未内联，耗时约 110 ns/op）。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-22：判定范围轮廓参数命名（WPF）

- WPF：`HitRangeGeometry.AddOutline` 的 `relative` 参数改为 `dashed`，调用点使用命名参数，表达实际语义（随机包络虚线 / 固定落点实线）。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-22：变速分组查看器功能审查（WPF，仅文档）

- WPF：新增 `docs/soflan-group-viewer-audit-2026-10-22.md`，审查 `FumenSoflanGroupListViewer` 及组模型/SGWI 持久化/组色链路，记录 SG-1～SG-18 问题；本次未修改功能代码。
- 说明：PR #46 的合并已按用户要求回滚（`af5d65ee` → `4c9bff35`），审查文档作为功能现状记录保留，供后续重新合并/修复时参考。
- Avalonia：本次未处理，不改变现有同步点。

## 2026-10-22：ISF 变速分组树状显示重构审查（WPF，仅文档）

- WPF：新增 `docs/soflan-group-tree-display-refactor-2026-10-22.md`，基于回滚后的 `master` 审查 `SoflanGroupWrapItemGroup`/ListView 伪树、选中/拖拽/SGWI 持久化链路，记录 TR-1～TR-14；方案对比扩展为 A～I（组即节点、Category+ID 徽标、组实体+可选 Category、DataGrid 主从表、自绘 TreeListView、两级主从、单层列表），并给出迁移/验收清单；本次未修改功能代码。
- Avalonia：本次未处理，不改变现有同步点。

## 2026-10-22：ISF 变速分组树状显示重构（WPF）

- WPF：按方案 E 实施：新增 `SoflanGroupTree`（组文件夹根级、不可嵌套，只含 Group）；组树布局改由项目文件 `SoflanGroupTree` 节点持有，谱面文件不再写组布局，旧 `[SGC]`/`[SGF]`/`[SGWI]` 仅保留读取迁移；查看器改为 TreeView + 节点 VM，保留 Design/Preview/Draw（D/P/S 标签、固定列并跨层级对齐，开关 ToolTip 随勾选/选中状态动态说明）、右侧明细（仅显示选中组，标题带组号，组文件夹不显示，移除 Group 列）、通用默认变速组名称/说明 ToolTip/禁止拖动、新建/重命名/删除/拖拽/撤销与稳定组色；统一属性编辑器/明细/设置等数值显示格式，消除 float 噪声；删除旧 `SoflanGroupWrapItem*` 双层模型。
- WPF：查看器新建按钮改为弹窗输入名称（空名使用「新的变速组」/「新的组文件夹」默认名），移除工具栏左侧输入框；五个工具栏按钮全部补 ToolTip，按钮文案区分为「新建变速组」/「新建组文件夹」；组色改为黄金角高饱和/高亮度配色；无活跃编辑器或无谱面时查看器整体禁用。
- 测试：`tests/soflan-group-tree` 241 项通过；Debug/Release 构建 0 error；后台 GUI 冒烟覆盖建组/删除撤销/重命名/空名默认命名/无编辑器禁用。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：PR #46 功能按方案 E 落地（WPF）

- WPF：重新实现 PR #46 需求中可落地部分：ISA 两点放置（查看器复选框、右下角精简面板、可选连续放置、吸附/规范化/目标组锁定/撤销）、中断取消（右键/Esc/切文档/切模式/批量模式/拖放/快速创建/窗口失焦）、组属性选择对话框（`IPropertyUIGenerator` + `SoflanGroupTypeUIView` + 树状 `SoflanGroupSelectDialogView`，按查看器层级/组色/#组号排列，默认滚动到当前组，双击直接确认，底部按钮用默认名快速新建组且不弹命名框）、有引用组删除对话框（转移/连同引用删除/取消，整体撤销恢复对象与选中）、删除组编号保留（避免撤销恢复冲突）、组属性变更即时重建绘制归属缓存；默认组显示名统一为「默认变速组」；新增三语文案。
- 文档：新增 `docs/pr46-implementation-status-2026-10-23.md`，逐条记录 A/B/C/D/E/F/G/H/U/S/V 状态、冲突处理与未实现项；G 组 15% 物件染色暂不实现。
- 测试：`tests/soflan-group-tree` 290 项通过；Debug/Release 构建 0 error；后台 GUI 冒烟覆盖复选框/紧凑面板/连续放置/两点创建/撤销重做/树状组选择对话框（颜色、#组号、默认滚动）/删除对话框/目标组失效。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：新增 ISF 面积重叠检查规则（WPF）

- WPF：新增 `IndividualSoflanAreaOverlap` 检查规则（`Modules/FumenCheckerListViewer/Base/DefaultRulesImpl/IndividualSoflanAreaOverlapCheckRule.cs`），级别 `problem`。把每个 `IndividualSoflanArea` 视为 T×X 矩形（`TGrid`/`EndIndicator` 两端范围归正），按 T 起点排序后扫描，只有两个矩形的交集面积为正才报（首尾相接、左右并排等仅共享边界的布局不报）；每条重叠对输出一条结果，`LocationDescription` 给出共享 T/X 范围，导航指向较晚开始的区域（`NavigateToObjectBehavior`，MCP `editor.check` 直接回报 objectId/tGrid）。三语文案（en/zh-Hans/ja）与 `Resources.Designer.cs` 同步新增 `IndividualSoflanAreaOverlap`。
- 文档：`Resources/skills/ongeki-fumen-editor/references/05-runtime-automation-and-mcp.md` 规则目录更新为 24 条（core 20 条），补充新规则说明。
- 测试：`tests/mcp-e2e/suites/70-metainfo-check.mjs` 的 ruleCount 断言更新为 24，并新增 8 条回归断言（跨组重叠命中 1 条、级别 problem、导航对象/家族/共享 T/X 范围、两种贴边方向不报、清理后无残留）；`node tests/mcp-e2e/run.mjs` 全套 1236/1236 通过；`dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug` 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：ISA 角标拖动重构（WPF）

- WPF：新增 `IndividualSoflanAreaInteractiveAction`（`Modules/FumenVisualEditor/ViewModels/Interactives/Impls/`）并注册到 `ObjectInteractiveManager`：ISA 本体与 End 的三角角标拖动时，被拖顶点直接跟手，允许暂时越过另一顶点（`EndIndicator.SetTGridUnclamped` 绕过 `End >= Start` 的常规夹取）；松手时 `IndividualSoflanArea.NormalizeCorners()` 把 X/T 最小值写回本体、最大值写回 End，保证「左下=本体、右上=End」。拖动结束写入一个 `LambdaUndoAction`，撤销/重做同时恢复两个顶点。
- WPF：`IndividualSoflanAreaDrawingTarget` 的矩形上下边改用 min/max，两个角标改为按各自对象坐标绘制并注册命中（原先固定注册在 bbox 左下/右上）；End 拖到另一侧后三角仍贴在指针下，不再出现角标与对象错位。
- 验证：脚本直接驱动交互 action（关闭磁吸以取精确坐标）覆盖 End 拖到本体左下、T 越过本体下方、本体拖过 End、本体+End 多选整体平移，结果分别为 `(-3,8)..(0,10)`、`(0,6)..(5,10)`、`(0,10)..(5,16)`、平移 `(+3,+2)`；MCP undo/redo 恢复正确；`node tests/mcp-e2e/run.mjs` 1236/1236 通过；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：修复 ISA 复制粘贴崩溃与端点丢失（WPF）

- WPF：`IndividualSoflanAreaEndIndicator.TGrid` setter 在 `RefIndividualSoflanArea` 暂时为 null（`CopyNew` 构造期）时不再抛 `NullReferenceException`。
- WPF：`IndividualSoflanArea.Copy` 补齐 `SoflanGroup` 与 End 的 X/T 复制；剪贴板来源过滤排除 `IndividualSoflanAreaEndIndicator`（与 Soflan/LaneBlockArea 的 End 一致），避免 End 被单独复制。
- WPF：粘贴时为 ISA End 应用与本体相同的水平/时间偏移（移动与镜像模式），粘贴完成后调用 `NormalizeCorners()` 保持「左下=本体、右上=End」。
- 验证：实际 GUI 实例中选中本体+End 后执行复制/粘贴，新区域组号、宽度、长度与源一致，剪贴板不再崩溃；MCP undo/redo 正常；`node tests/mcp-e2e/run.mjs` 1236/1236 通过；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：ISA 放置光标改为数据绑定（WPF）

- WPF：`FumenVisualEditorViewModel` 新增 `CurrentCursor`（ISA 放置期间为 `Cursors.Cross`，否则 null），随 `IsIsaPlacementActive` 一起通知；`OnRenderControlHostLoaded` 对动态创建的渲染控件用 `SetBinding(FrameworkElement.CursorProperty, ...)` 建立单向绑定，移除 `renderControlElement` 字段、`PropertyChanged` 手工订阅与 `UpdateIsaPlacementCursor`。
- 验证：GUI 实例脚本检查渲染控件的 `Cursor` 在开始 ISA 放置后为 `Cursors.Cross`、取消后恢复 null；`node tests/mcp-e2e/run.mjs` 1236/1236 通过；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：复制粘贴以 ISA 矩形中点为重心（WPF）

- WPF：剪贴板范围/重心计算新增 `GetMeasureCanvasPositions`：ISA 贡献 Start 与 End 两个顶点，`CalculateRangeCenter`、`CalculateXMirror`、`CalculateYMirror` 都按包围盒计算；单块 ISA 的中心即 Start-End 直线中点，粘贴时目标点落在矩形中心。
- 验证：GUI 脚本复制 Start(-3,10)-End(3,14) 的 ISA，以 (500, 源中心 Y+1000) 为目标粘贴，新区域中点 `(500.000009, 11285.714)` 与目标一致；`node tests/mcp-e2e/run.mjs` 1236/1236 通过；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：ISA 终点默认值改用可空背字段（WPF）

- WPF：移除 `IndividualSoflanAreaEndIndicator` 的 `tGridHasSet` 标志，改用 `TGrid?` 背字段：`null` 表示终点尚未显式设置，首次读取时复制起点并固化；显式赋值后终点独立。赋值统一走 `SetTGridCore`，保留 `End >= Start` 约束、子属性变化订阅与 `SetTGridUnclamped`。
- 验证：未设置终点的 ISA 读到 `End=Start`、`GridLength=0`；设置 `End=14` 后把 `Start` 移到 12，`End` 仍为 14；`node tests/mcp-e2e/run.mjs` 1236/1236 通过；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：合并 PR #43（WPF）

- 合并 `as2er:codex/grid-copy-paste-movement`（head `44417889`）到 `pr43` 分支，保留本树此前的 ISA/光标/剪贴板改动。
- PR 自带记录摘要：
  - 2026-10-18：Grid PR 补充修复——Start 横移与坐标 Unit/Grid 修改时先失效相邻路径缓存，再通知绘制与贴轨监听者；时间范围不变时不重建区间索引。
  - 2026-10-18：Tap/Hold 邻近换线——8 像素内换线，Hold 以头决定轨道，单拖头保持尾时间、同拖头尾保持时长；仅拖尾不换线。
  - 2026-10-21：WPF Grid 交互边界重构——选择拖动事务归入 ObjectInteractiveManager，剪贴板只调度纯 Grid 平移与交互吸附；LaneGeometry / LaneSwitchResolver 不引用 VM。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：快捷键配置键统一 kbd_editor_*（WPF）

- WPF：`BatchModeToggle` 配置键直接改名为 `kbd_editor_ToggleBatchMode`，新增三语资源（复用原「切换批量模式」文案）；不保留旧键兼容或迁移。
- 验证：隔离实例读回 `ConfigKey=kbd_editor_ToggleBatchMode`；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：修复 Playtime 的 Stopwatch tick 单位（WPF）

- WPF：`DefaultMusicPlayer.GetTime` 中 `TimeSpan.FromTicks(sw.ElapsedTicks)` 改为 `sw.Elapsed`。前者把 Stopwatch 原始 tick 当成 TimeSpan tick（1e7/s）使用，在 QPC 频率非 10MHz 的机器上 Playtime 会按 `Frequency/1e7` 缩放（页面报告的 2,533,209Hz 机器为 0.2533x，慢约 3.95 倍）。
- 验证：本机 `Stopwatch.Frequency=10,000,000`，修复前后均约 1.0x；模拟 2,533,209Hz 时错误写法 2 秒只得到 506.6ms，修复公式得到 2000ms；修复后实例播放 2 秒 `CurrentTime=2001.4ms`（ratio=1.00003）。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：Duration 使用重采样后的流时长（WPF）

- WPF：`DefaultMusicPlayer.Load` 最终 `Duration` 改为 `loadedReader.TotalTime`，与 `Seek`/`CurrentTime` 共用重采样后的流基准；原始 `processedProvider.Duration` 仅作为加载期临时值。
- 验证：30s fixture 上 `Duration=30000ms`，`Seek(Duration)` 后 `CurrentTime=30000ms`；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：暂停时以音频流位置校准时间（WPF）

- WPF：`DefaultMusicPlayer.Pause` 的 `pauseTime` 从 `GetTime()`（Stopwatch 推算）改为 `audioFileReader.CurrentTime`，与 `Seek` 的校准口径一致，避免多次暂停/继续累积误差。
- 验证：6 轮 500ms 播放/暂停，修复后前 4 轮 `CurrentTime` 精确为 500/1000/1500/2000ms；暂停按流位置校准后不再基于 Stopwatch 累积（输出缓冲预读可能带来一次约 10ms 前跳）。Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：Grid 拖动事务命名对齐实现（WPF）

- WPF：取消入口 `CancelPlacementTools` 改名 `AbortSelectionDrag`；`EndSelectionGridDrag(bool cancel)` 拆为 `CommitSelectionDrag()` / `AbortSelectionDrag()`；`MoveSelectionGridDrag` 改名 `UpdateSelectionDrag`，调用点与 `tests/grid-placement` 反射入口同步。
- WPF：拖动状态按实际语义重命名：`isSelectRangeDragging`→`isObjectDragStarted`、`currentDraggingActionId`→`autoScrollRedispatchToken`、`placementInputView`→`editorView`、`selectionGridDrag`→`activeSelectionDrag`、`selectionWasDirty`→`isDirtyBeforeDrag`、`selectionUndoActions/Count`→`undoStackBeforeDrag/undoCountBeforeDrag`、`selectionHasExternalChanges`→`hasExternalChangesDuringDrag`、`applyingSelection`→`isApplyingDragSnapshots`、`observedFumen`→`dragFumen`。
- 验证：`dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug/Release` 均 0 error；`dotnet run --project tests/grid-placement/GridPlacement.csproj -c Release -p:EditorAssemblyDirectory=<隔离 Release 输出>` 228 项通过。本机有运行中的编辑器锁定默认 `bin`，构建输出重定向到未被版本控制的 `artifacts/`。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：音频缓冲读取改为块复制（WPF）

- WPF：`BufferWaveStream.Read(byte[])` / `Read(float[])` 从逐元素循环改为 `Buffer.BlockCopy` / `Span.CopyTo`，保持 `Position` 前进量与返回值语义；末尾不足和越界读取仍返回实际数量。
- 验证：临时实例反射构造缓冲流，byte/float 读取内容、Position 前进与末尾读取均正确；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：Seek 按 BlockAlign 对齐（WPF）

- WPF：`DefaultMusicPlayer.Seek` 的字节偏移向下对齐到 `WaveFormat.BlockAlign`，避免 `ConvertTGridToAudioTime` 的 ticks 精度落到半帧/半样本导致左右声道错位。
- 验证：Seek 到 123.456ms 后位置为 47400 字节（8 的倍数），`CurrentTime=123.4375ms`（误差小于一个样本帧）；继续播放正常。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：新增基于设备播放位置的 DefaultMusicPlayer_new（WPF）

- WPF：新增 `DefaultMusicPlayer_new`（未接入 `NAudioManager`，生产仍用旧实现）。时间源完全改为 `IWavePosition.GetPosition()` / `OutputWaveFormat`，不使用 Stopwatch 或旧逻辑回退；`Play` / `Pause` / `Seek` 以设备字节位置重建基准，并处理 WaveOut 32 位位置回绕；`NAudioManager` 增加 internal `TryGetOutputPosition`。
- 验证：临时切换新实现后，6 轮 500ms 播放/暂停的 `CurrentTime` 与真实时间差约 2ms 且不累积；Seek 123.456ms 对齐到 123.4375ms（8 字节）；继续播放正常；Debug 构建 0 error。生产已恢复旧播放器。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-23：启用设备位置播放器，ASIO 回退旧实现（WPF）

- WPF：`NAudioManager.LoadAudioAsync` 在非 ASIO 且输出设备实现 `IWavePosition` 时使用 `DefaultMusicPlayer_new`；ASIO 继续使用旧 `DefaultMusicPlayer`。新增播放器实现选择日志。
- 验证：Wasapi 实例日志显示 `Music player implementation: DefaultMusicPlayer_new`；播放 1 秒 `CurrentTime=1001.8ms`（ratio 0.9987），Seek 123.456ms 对齐到 123.4375ms；`node tests/mcp-e2e/run.mjs --url ...` 1236/1236 通过；Debug 构建 0 error。ASIO 分支因本机无驱动未实机验证，按类型显式回退。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-24：输入中断监听移出 View（WPF）

- WPF：`FumenVisualEditorView.xaml.cs` 恢复为无事件代码，View 不再新增或修改交互逻辑。原由 View 转发的窗口失焦、工具箱拖入、卸载/DataContext 变化改由 ViewModel 处理：
  - `HookWindowFocus` 监听 `Window.Deactivated` 与 `DragDrop.PreviewDragEnterEvent`（工具箱数据格式），触发 `AbortSelectionDrag`；
  - `OnPlacementActiveEditorChanged` 在编辑器切走时触发 `AbortSelectionDrag`；
  - `Dispose` / `OnDeactivateAsync` 原有取消路径保持不变。
- 验证：View 与 master 完全一致；`node tests/mcp-e2e/run.mjs --url ...` 1236/1236 通过；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-24：DragEnter 注册迁入渲染控件生命周期（WPF）

- WPF：`FumenVisualEditorView` 保持无事件代码；工具箱拖入监听从窗口 `PreviewDragEnterEvent` 改为渲染控件 `DragDrop.DragEnterEvent`。
- `OnRenderControlHostLoaded` 注册 `renderControl.AddHandler(DragDrop.DragEnterEvent, ...)` 并保存控件与委托；`Dispose` 中注销。窗口失焦仍由 `HookWindowFocus` 的 `Window.Deactivated` 处理。
- 验证：View 与 master 一致；`node tests/mcp-e2e/run.mjs --url ...` 1236/1236 通过；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-24：DragEnter 改用 Message.SetAttach 绑定（WPF）

- WPF：渲染控件的 `DragEnter` 不再手动 `AddHandler`/`RemoveHandler`，改为在既有 `Message.SetAttach(renderControl, ...)` 字符串中增加 `[Event DragEnter] = [Action OnToolboxDragEntered($executionContext)]`；`OnToolboxDragEntered` 改为 `ActionExecutionContext` 签名，仍检查 `ToolboxDragDrop.DataFormat` 后调用 `AbortSelectionDrag()`。
- 删除 `renderControlElement` / `toolboxDragEnterHandler` 字段及 `Dispose` 中的手动注销。
- 验证：View 与 master 一致；Caliburn attach 无解析错误；`node tests/mcp-e2e/run.mjs --url ...` 1236/1236 通过；Debug 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-24：验证 OnDeactivateAsync 不能替代 Window.Deactivated（WPF）

- 实验：临时删除 `FumenVisualEditorViewModel.IsaPlacement.cs` 的 `focusedWindow` / `HookWindowFocus` / `UnhookWindowFocus` / `OnFocusedWindowDeactivated` 及三处调用，仅依赖 `OnDeactivateAsync(close:false)` 的现有清理；随后按精确反向编辑恢复。
- 新增 `tests/bullet-placement/DeactivationChecks.cs` 并在 `Program.cs` 注册，用隐藏 `ProbeWindow.OnDeactivated` 触发真实 `Window.Deactivated`，不显示/激活窗口。覆盖 ISA 两阶段取消与迟到取点、真实选择拖动事务回滚（T 坐标、`IsDirty`、撤销栈、自动滚动重派发）、批量放置不受影响、文档失活/文档切换/关闭路径、重复失活与重复激活。
- 实测结论：替换后 19 条窗口失焦断言失败——ISA 阶段/光标/目标组残留、迟到取点在 `WaitingSecondPoint` 下仍会创建 ISA 与撤销记录、拖动事务不中止不回滚、重新激活后不再监听窗口；文档切换与关闭场景全部通过。故 `OnDeactivateAsync` 只覆盖文档生命周期，不能等价取代窗口失焦处理，生产实现保留原样。
- 验证：`dotnet build OngekiFumenEditor.sln -c Debug` 0 error；`tests/bullet-placement` 282/282；`tests/grid-placement` 228/228；自构建隔离实例 `node tests/mcp-e2e/run.mjs --url http://127.0.0.1:39281/mcp` 1236/1236。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-24：补充 IDeactivate 生命周期事件契约测试（WPF）

- 新增 `tests/bullet-placement/LifecycleEventChecks.cs` 并在 `Program.cs` 注册，用真实编辑器固定 Caliburn `AttemptingDeactivation` / `Deactivated` 的行为：
  - 窗口失焦不触发任一事件，文档保持 active；ISA 仍由窗口失焦专用路径取消。
  - 文档切换/失活：`AttemptingDeactivation`（IsActive=true，ISA 仍在）→ 清理 → IsActive=false → `Deactivated`（WasClosed=false），各一次。
  - 关闭：两次事件均 WasClosed=true，Dispose 先于 Deactivated；重复关闭会再次触发事件（IsInitialized 仍为 true），但 Dispose 与销毁通知只发生一次。
  - `AttemptingDeactivation` 抛异常会阻止清理与 IsActive 转换；`Deactivated` 抛异常发生在清理之后，移除处理器后可重新激活。
  - `Deactivated` 支持异步 handler，`DeactivateAsync` 会等待其 Task 完成后才结束。
- 验证：`tests/bullet-placement` 320/320；生产代码未改动。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-24：Debug 构建转发 Caliburn.Micro 日志（WPF）

- WPF：新增 `Utils/CaliburnLogAdapter.cs`（`#if DEBUG`），实现 `Caliburn.Micro.ILog` 并把 `Info` / `Warn` / `Error` 转发到项目 `Utils.Log`；消息保留 Caliburn 类型名（`{类型全名}: {内容}`），日志调用者标签固定为 `CMLog`（输出 `<CMLog:行号>`），格式化失败或日志管道未就绪时退回 `Debug.WriteLine`，不影响 Caliburn 控制流。
- `AppBootstrapper.Configure` 在日志输出与 `CoreLog` 解析器初始化后设置 `LogManager.GetLog = type => new CaliburnLogAdapter(type)`，同样位于 `#if DEBUG`。
- 验证：Debug 实例启动日志出现 `<CMLog:41> Caliburn.Micro.NameTransformer/Screen/ViewModelBinder ...`；`tests/bullet-placement` 320/320；`dotnet build -c Release` 0 error，Release 产物不含 `CaliburnLogAdapter`（条件编译生效）。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-25：修复 Playtime 跳末尾与音效线程占用（WPF）

- `DefaultMusicPlayer_new.GetExpandedOutputPosition`：只有接近 32 位边界的回退才按 `WaveOut` 计数器回绕补 `2^32`；其余回退视为 `WasapiOut` 的 64 位位置抖动，同步调整 `devicePositionBase`，避免 `CurrentTime` 瞬间跳约 3.4 小时、视图被 clamp 到音频末尾。
- `AudioPlayerToolViewerViewModel.OnPlaybackFinished`：删除播放完成后强制 `ScrollTo(Duration - 1s)`，避免把视图钉在末尾并通过自动保存写回工程。
- `FumenVisualEditorViewModel`：加载与保存 `RememberLastDisplayTime` 时都 clamp 到 `[0, AudioDuration - 100ms]`，防止越界值写入工程或再次打开时停在末尾。
- `DefaultFumenSoundPlayer`：`UpdateInternal` 返回距离下一个点音效/节拍器/循环音效开始或结束的毫秒数，`OnUpdate` 据此睡到触发前 5 ms（单次上限 50 ms，空闲 5 ms 轮询），消除常驻忙等且不延迟触发；`Prepare` 改用 `AbortAsync()`，不再在 UI 线程同步 `Wait()` 旧音效线程。
- 验证：Debug 构建 0 error；`UpdateInternal` 调度断言 6/6（点音效间隔、消费后空闲、循环音效开始/结束、越过区间）；`tests/bullet-placement` 320/320；`tests/grid-placement` 228/228；自构建隔离实例 `node tests/mcp-e2e/run.mjs --url http://127.0.0.1:39281/mcp` 1236/1236。WASAPI 位置回退修复依据排查报告的实测（切 WaveOut 即正常、机制确认），本轮未重复音频设备长播实测。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-25：移除未使用的 AngleSharp 传递依赖（WPF）

- 删除 4 处未使用的 `using AngleSharp.*`（`FumenBulletPalleteListViewerViewModel`、`StandardizeFormat`、`HoldDrawingTarget`、`SkiaRenderControl_OpenGL`）。
- 移除 `SimpleSvg2LineSegementInterpolater` 包引用：它自 `SvgToLaneBrowser` 删除后已无代码使用，`AngleSharp` / `AngleSharp.Css` / `AngleSharp.Xml` 全部从依赖图消失，同时消除 `NU1902` 漏洞警告。
- 验证：`dotnet restore` / `dotnet build` 0 error；`tests/bullet-placement` 320/320；`project.assets.json` 中 AngleSharp 与 SimpleSvg 相关条目均为 0。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-25：CI 并行化 —— artifact 上传与谱面服务器推送拆分（仓库根，非 WPF 源码）

- `.github/workflows/BuildProgram.yml`：`build` job 只负责构建与打包，并通过保留 1 天的中转 artifact `editor-zip` 交付 zip；新增 `Upload editor artifact`（job id `publish-artifact`）与 `Push editor zip to fumen server`（job id `push-editor-zip`）两个都 `needs: build`、彼此并行的 job，分别下载中转 zip 后执行 `actions/upload-artifact` 与 `updateEditorZip` 调用；推送 job 保留 job 级 `continue-on-error`。
- 正式 artifact 名与 zip 名统一由 `Compose artifact name` 生成，zip 名由 artifact 名加 `.zip` 派生；名称输入经 env 传入，避免分支名中的 `$`、反引号等字符被 PowerShell 二次解析。
- job 级 `if` 不能读取 `env` 上下文，推送条件改由 `github.event.inputs.BuildConfiguration || 'Release'` 表达；`workflow_dispatch` 选择 Debug 时仍跳过推送。
- 验证：YAML 解析、job 依赖/`needs` 与 outputs 引用断言通过；全部 12 个 `run` 脚本 PowerShell 语法检查通过；artifact/zip 名称与下载路径边界冒烟（含 `/`、`$`、反引号分支名）。未在 GitHub Actions 上实跑。
- Avalonia：本次未处理，不改变同步点 `8b2940785`。

## 2026-10-25：NuGet 依赖审计与升级（WPF）

- 去除：本轮无新增可去除的直接包；`SimpleSvg2LineSegementInterpolater` 与 `AngleSharp` 已在前一提交移除。
- 低风险升级（patch/minor）：FontStashSharp 1.5.5→1.6.2、FontStashSharp.Rasterizers.FreeType 1.2.3→1.2.9、Microsoft.Xaml.Behaviors.Wpf 1.1.142→1.1.161、Nerdbank.GitVersioning 3.9.50→3.10.94、SharpVectors 1.8.5→1.8.6、Svg 3.4.7→3.4.8、System.CommandLine 2.0.8→2.0.13、Microsoft.Extensions.ObjectPool 10.0.0→10.0.13、System.ComponentModel.Composition 10.0.0→10.0.13。
- 漏洞修复：Microsoft.Build 17.7.2→17.14.28，并显式引用并统一 `Microsoft.Build.Framework` / `Microsoft.Build.Tasks.Core` / `Microsoft.Build.Utilities.Core` 17.14.28（修复 GHSA-h4j7-5rxr-p4wc）。SixLabors.ImageSharp 4.1.3 虽修复 GHSA-gwg2-r3hj-4w44，但其构建目标要求在 `dotnet publish` 阶段提供 Six Labors license；无 license 时发布直接失败，已回退到 3.1.12，保留该 Moderate 漏洞，待配置 license 后再升级。
- 验证：`dotnet restore` / `dotnet build OngekiFumenEditor.sln -c Debug` 0 error；`dotnet publish OngekiFumenEditor.csproj -c Release` 成功；`tests/bullet-placement` 320/320；`tests/grid-placement` 228/228；自构建隔离实例 `node tests/mcp-e2e/run.mjs` 1236/1236（含脚本编译）。当前漏洞扫描仍会报告 ImageSharp 3.1.12 的 Moderate 问题。
- 注意：ImageSharp 4.x 使用 Six Labors Split License；`dotnet publish` 必须有 `SixLaborsLicenseKey` / `SixLaborsLicenseFile` 或 `sixlabors.lic`，否则报错。开源仓库使用需确认许可条款，商业分发需评估。
- Avalonia：本次未移植，不改变现有同步点。

## 2026-10-26：PR #43 审查整改 A-1/A-2/A-4（WPF）

- A-1（`94f7b5d3`）：把 `PasteOption` 从 `FumenVisualEditorViewModel` 嵌套类型移到 `Modules/FumenVisualEditor/Base/PasteOption.cs`；删除重复的 `GridPlacementOption` 及 `(GridPlacementOption)pasteOption` 数值强转，剪贴板接口、几何放置和测试统一使用同一枚举。
- A-2（`5917cfb7`）：把 `GridClipboardGeometry` 从 `Kernel/DefaultImpl` 移到 `Modules/FumenVisualEditor/Base` 并降为 `internal`，测试程序集通过 `InternalsVisibleTo("GridPlacement")` 访问；`ObjectInteractiveManager` 不再引用 `Kernel.DefaultImpl`，消除 `ViewModels → Kernel` 具体实现的反向依赖。A-3 未实施，Kernel 侧对 `ViewModels.Interactives.Impls` 的既有引用仍在。
- A-4（`76ac02bf`）：`ObjectInteractiveActionBase.TryAdjustGrid` 由 `internal virtual` 改为 `public virtual`，`DefaultObjectInteractiveAction` 同步改为 `public override`；`ArchitectureChecks` 增加公开可重写断言，外部交互实现可参与整组预检。
- 验证：Debug/Release 构建 0 error；`tests/grid-placement` A-1/A-2 228/228、A-4 229/229；自构建 Debug 实例后台启动并最小化后，`node tests/mcp-e2e/run.mjs` 每轮 1236/1236；MCP 运行时脚本驱动真实剪贴板复制/粘贴 3 个 Bell 后数量 +3，真实拖动 Tap 后 TGrid 5280→5340。
- 审查文档：`docs/pr43-merged-code-style-review-2026-10-26.md` 已更新 §11 清单与 §13 实施状态。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-10-26：PR #43 审查整改 B-1（WPF）

- B-1（`e253fe20`）：新增 `Modules/FumenVisualEditor/Base/OngekiObjectComponents.cs`，复用模型既有 `GetDisplayableObjects()` 提供 `EnumerateSelfAndComponents()` / `GetHeadObject()` / `GetTailObject()` / `GetLaneStartObject()`；`GridClipboardGeometry.Enumerate` 转发到组件枚举，`SelectionGridDrag` 与 `ObjectInteractiveManager.Selection` 删除重复的 Hold/End/轨道类型分支。
- 验证：Debug/Release 构建 0 error；`tests/grid-placement` 249/249（新增 `ObjectComponentsChecks` 20 项）；自构建 Debug 实例后台启动并最小化后，`node tests/mcp-e2e/run.mjs` 1236/1236；MCP 运行时脚本真实复制/粘贴 Hold 数量 +1，拖动 Hold 头 TGrid +90，仅拖头时尾 TGrid 保持不变。
- 审查文档：`docs/pr43-merged-code-style-review-2026-10-26.md` 已更新 B-1 方案、清单与 §13 实施状态。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-10-26：PR #43 审查整改 A-3/A-5（WPF）

- A-3（`446b1edf`）：删除 `DockableObjectInteractiveAction.CalculateOriginalLaneX` 与 `CreateOriginalLaneProjector` 转发，`DefaultFumenEditorClipboard` 与 `SelectionGridDrag` 直接调用 `LaneGeometry.CreateProjector`；贝塞尔投影测试改用 `LaneGeometry`，同时关闭 B-3 的生产死代码。
- A-5（`3381ddf9`）：`OngekiTimelineObjectBase` / `OngekiMovableObjectBase` 把网格子对象的 `Unit/Grid` 分量变化统一转发为 `TGrid`/`XGrid`；`ConnectableStartObject` 删除 `GridBase.Unit/Grid` 的 UI 语义分支，模型层不再出现“属性面板”注释。
- 验证：Debug/Release 构建 0 error；`tests/grid-placement` A-3 249/249、A-5 255/255（A-5 新增 `GeometryNotificationChecks` 6 项）；自构建 Debug 实例后台启动并最小化后，`node tests/mcp-e2e/run.mjs` 1236/1236；真实复制/粘贴 Hold 数量 +1、拖动 Hold 头 TGrid +90，真实修改 XGrid.Grid 后子路径起点同步为 65636，TGrid.Unit 修改后 MinTGrid 更新。
- 审查文档：`docs/pr43-merged-code-style-review-2026-10-26.md` 已更新 A-3/A-5/B-3 的条目状态、§9 状态列、§11 清单、§12 方案与 §13 实施状态。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-10-26：移除 GridPlacement 友元并公开 helper（WPF）

- `7f9f659b`：删除 `AssemblyInfo.cs` 中的 `[assembly: InternalsVisibleTo("GridPlacement")]`；将测试直接引用的 `GridClipboardGeometry`、`LaneGeometry`、`OngekiObjectComponents` 改为 `public`，`OngekiObjectComponents` 的 `EnumerateSelfAndComponents` / `GetHeadObject` / `GetTailObject` / `GetLaneStartObject` 同步公开。
- `LaneSwitchResolver` 与 `SelectionGridDrag` 仍保持 `internal`；测试通过反射访问它们，不依赖友元。
- 验证：Debug/Release 构建 0 error；`tests/grid-placement` 255/255；自构建 Debug 实例 MCP e2e 1236/1236。
- 审查文档：`docs/pr43-merged-code-style-review-2026-10-26.md` 已同步 A-2/A-3/B-3/B-7/D-2 的可见性描述与 §13 说明。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-10-26：PR #43 审查整改 A-6/B-2/B-3/B-4/B-5（WPF）

- A-6（`fb14d45a`）：新增 `FumenVisualEditorViewModel.DragTransactions.cs`，集中拖动事务深度、滚动指标延迟重算与 `IsGridDragTransactionActive`；`ScrollViewer` 与 `OnFumenObjectModifiedChanged` 改为查询属性。
- B-2（`83c70558`）：`LaneGeometry` 新增 `BuildHorizontalRanges`/`TryGetHorizontalRanges`，`CreateProjector` 与 `DockableObjectInteractiveAction.TryGetHorizontalSegmentXRange` 共用；删除交互层重复的 `PrevObject/PathControls` 遍历。
- B-3：已随 A-3（`446b1edf`）完成，`CalculateOriginalLaneX` 与测试反射调用已删除；本轮复核通过。
- B-4（`dc6fddec`）：删除 `SelectionGridDrag.TryMove`/`TryMoveWithSnapping` 与 `LaneSwitchResolver.CandidateQueryCount`；测试改用私有 `TryMoveCore` 与 `candidates` 缓存计数，生产类型不再暴露测试入口。
- B-5（`40b0873d`）：`LaneGeometry` 定义 `LaneSnapDistancePixels = 8d` 与 `XGridMagneticDistancePixels = 4d`；`LaneSwitchResolver`、`DefaultFumenEditorClipboard`、`DockableObjectInteractiveAction`、`DefaultObjectInteractiveAction` 统一引用。
- 验证：Debug/Release 构建 0 error；`tests/grid-placement` 255/255；自构建 Debug 实例后台启动并最小化后，`node tests/mcp-e2e/run.mjs` 每轮 1236/1236；B-2 的 Tap 水平拖动真机脚本执行成功。
- 审查文档：`docs/pr43-merged-code-style-review-2026-10-26.md` 已更新 A-6/B-2/B-3/B-4/B-5 的条目状态、§9 状态列、§11 清单、§12 方案与 §13 实施状态。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-10-27：PR #43 审查整改 B-9（WPF）

- B-9（`905a0fc7`）：`DefaultObjectInteractiveAction.OnDragStart/Move/End` 统一委托 `ObjectInteractiveManager` 的 `SelectionGridDrag`；删除 `DefaultObjectInteractiveAction`/`ConnectableObjectInteractiveAction` 的 `dragInfoMap` 与独立附轨 undo，删除 `DockableObjectInteractiveAction` 的 Tap/Hold 分支和 `IndividualSoflanAreaInteractiveAction`；`OnMouseUp` 删除旧 `BeginCombineAction` 路径；`SelectionGridDrag` 增加单角 ISA 越界后的规范化与统一撤销。
- 验证：Debug/Release 构建 0 error；`tests/grid-placement` 257/257（新增 ISA 单角规范化、单撤销断言）；自构建 Debug 实例后台启动并最小化后，`node tests/mcp-e2e/run.mjs` 1236/1236；真机 ISA 单角拖动后 head=50/tail=100、事务已释放。
- 审查文档：`docs/pr43-merged-code-style-review-2026-10-26.md` 已更新 B-9 条目、§9 状态列、§11 清单、§12 方案与 §13 实施状态。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-10-27：PR #43 审查整改 C-1/C-4/C-8/C-9/C-10/C-11（WPF）

- C-1（`2d0e7943`）：清理 `GridClipboardGeometry` / `DefaultFumenEditorClipboard` 的全限定名，使用 `SystemAction` 别名处理 Caliburn `Action` 冲突。
- C-4（`00fd17ce`）：`LaneGeometry.interpolated` 增加 256 项上限与生命周期注释，清理类尾空行。
- C-8（`e24496d0`）：拖动期间监听 `UndoRedoManager.ActionStack.CollectionChanged` 与 `UndoActionCount`/`RedoActionCount` 属性变化，替代全栈 `ToArray`/`SequenceEqual`；新增外部撤销取消回归。
- C-9（`2b2588fa`）：删除 Dockable 交互中的大段注释旧实现，合并重复说明，仅保留附轨、坐标恢复、调色板复用等关键注释。
- C-10（`58449c50`）：将 `Begin/Update/Commit/AbortSelectionDrag` 合并到 `UserInteractionActions`，删除专用 partial。
- C-11（`a0aa4354`）：新增 `CancelTransientInteractions()`，模式切换、失焦、工具箱拖入、文档切换统一取消拖动/ISA/批量投射物放置；保留删除、取消选择、新建等模型边界的最小 Abort。
- 验证：Debug/Release 构建 0 error；`tests/grid-placement` C-1/C-4 257/257，C-8/C-9/C-10/C-11 259/259；自构建 Debug 实例后台启动并最小化后，`node tests/mcp-e2e/run.mjs` 1236/1236。
- 审查文档：`docs/pr43-merged-code-style-review-2026-10-26.md` 已更新 C-1/C-4/C-8/C-9/C-10/C-11 的条目状态、§9 状态列、§11 清单、§12 方案与 §13 实施状态。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-10-27：PR #43 审查整改 C-13/C-11/C-14/C-15/C-16（WPF）

- C-13（`81dd757c`）：粘贴目标 X 只调用一次 `ConvertXToXGridTotalUnit`，复用结果做范围预检并构造 `XGrid`，删除重复 `ConvertXToXGrid`。
- C-11：已在 `a0aa4354` 完成，本轮复核 `CancelTransientInteractions` 入口与剩余 Abort 边界，无需新代码提交。
- C-14（`0cf61804`）：删除 `GridClipboardGeometry.Clone` 根对象重复 `Tag` 赋值。
- C-15（`63e4227e`）：`Resources.Designer.cs` 的 `PasteInvalidGridPosition` 改为生成器惯用多行 getter；当前环境无 ResGen，未重写整个生成文件。
- C-16（`d6604d24`）：恢复三个 `Resources*.resx` 的 UTF-8 BOM。
- 验证：Debug/Release 构建 0 error；`tests/grid-placement` 259/259；自构建 Debug 实例 MCP e2e 1236/1236；真机非 Direct 粘贴 2 个 Bell 后数量 +2。
- 审查文档：`docs/pr43-merged-code-style-review-2026-10-26.md` 已更新对应状态。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-10-28：PR #43 审查整改 E-2/E-3（WPF）

- E-2（`72b09281`）：明确采用 Grid 语义；`GridClipboardGeometry.ReferencePoint` 按复制根对象的 Grid 包围盒取 X/T 中心（纯轨道取起点、混合选择忽略轨道、ISA 取两角），修复普通物件 T 取最早时间导致四物件参考点落在单行的问题；`SelectedRangeCenterTGridMirror` 改用 `2 * anchor` 保持范围镜像。
- E-3（`7dc66e4b`）：`CopyObjects` 先完成 `CloneSet`，成功后再替换 `currentCopiedSources`；新增 `ThrowingCopyTap` 回归，克隆异常时旧剪贴板仍保留。
- 验证：Debug/Release 构建 0 error；`tests/grid-placement` 262/262；自构建 Debug 实例 MCP e2e 1236/1236；真机四物件两行两列粘贴中心为 T=300/X=0。
- 审查文档：`docs/pr43-merged-code-style-review-2026-10-26.md` 已更新 E-2/E-3 状态。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-15：目标框架升级到 .NET 11（WPF）

- 全树 TFM `net10.0-windows` → `net11.0-windows`：`OngekiFumenEditor`、`OngekiFumenEditor.Benchmark`、`OngekiFumenEditor.CommandLine`、`Tools/RecommendedScriptVerifier`、`Dependences/SvgToXaml/SvgConverter`、`Dependences/gemini/src/Gemini`、`Dependences/gemini/src/Gemini.Modules.Output`，以及 `tests/` 下 5 个 harness。
- `global.json`：`11.0.100-preview.7.26381.103`（本机未安装，导致仓库内任何 `dotnet` 命令不可用）→ `11.0.100`（GA）+ `rollForward: latestFeature`；`.github/workflows/BuildProgram.yml`、`DeployBrowserPages.yml` 的 `dotnet-version` 同步到 `11.0.100`。
- 硬编码 TFM 的路径改为 `$(TargetFramework)`：主 csproj 的 `RecommendedScriptVerifierPath`、`tests/bullet-placement` 的 8 个 `Reference`、`tests/grid-placement` 与 `tests/soflan-group-tree` 的 `EditorAssemblyDirectory`。
- `OngekiFumenEditor.Benchmark`：`Program.cs` 改从程序集元数据读取 TFM（csproj 注入 `TargetFrameworkMoniker`），不再硬编码；`BulletBellQueryBenchmarks` 跟随主项目 `SoflanGroupWrapItem` → `SoflanGroupTree` 的重构，改用内存可见性数组，恢复可编译。
- 验证：Release 构建 0 error（仅既有 NU1701）；`OngekiFumenEditor.CommandLine svg --png` 渲染 800×60000 预览图成功（覆盖 Skia native 路径）；GUI 后台启动并立即最小化后存活至 Welcome 窗口（279.7 MB 工作集）。
- 性能对比（15 个自包含 benchmark 类、357 个对齐用例、ShortRun、同机同 SDK）：net11/net10 Mean 几何平均比 **0.9546**（CV≤15% 高置信子集 0.9530），分配几何平均比 0.9951，59 个用例分配量归零；报告见 `OngekiFumenEditor.Benchmark/README.md` 的「目标框架与 .NET 10 → 11 对比」。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-17：新增 ISF 未定义 soflan 组的潜在隐患检查（WPF）

- WPF：新增 `SoflanPatternMissingForIdleArea` 检查规则（`Modules/FumenCheckerListViewer/Base/DefaultRulesImpl/SoflanPatternMissingForIdleAreaCheckRule.cs`），级别 `problem`。ISF 引用的 soflan group 没有对应 `SFL` 定义、且区域内当前没有 Hold 时报出；同一区域有 Hold 时仍由既有 `SoflanPatternMissingForArea` 报 `error`，两条规则共用 `IndividualSoflanAreaCheckUtils` 的 T/X 命中判定，互不重复。
- 文档/资源：三语文案与 `Resources.Designer.cs` 新增 `SoflanPatternMissingForIdleArea`；skill 文档规则目录更新为 25 条（core 21 条）；`tests/mcp-e2e/suites/70-metainfo-check.mjs` 的 ruleCount 断言 24 → 25。
- 验证：临时 headless harness（复用已删除的 FumenCheckerTests 驱动，未入库）74/74；67 张 Benchmark 样例谱面全部可加载且新规则无误报；Release 构建 0 error。
- 后续修正（`94ce399d`）：`IndividualSoflanAreaOverlap` 不再报告**同组** ISF 的面积重叠——重叠区域最终落到同一个 soflan pattern，游戏行为确定；跨组重叠仍为 `problem`。三语文案、规则目录与 MCP e2e（新增同组重叠不报、跨组仍报）同步更新；临时 harness 72/72、67 张样例无回归、Release 构建 0 error。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-22：新增鼠标滚轮滚动方向反转设置（WPF）

- WPF：新增编辑器全局设置 `ReverseMouseWheelScroll`（默认关闭），在设置窗口「文档→编辑器→用户交互」组内以「反转鼠标滚轮滑动编辑器滚轴方向」复选框提供；勾选后普通鼠标滚轮滚动编辑器视图的方向取反，Ctrl/Shift/Alt + 滚轮的缩放、网格与节拍调整不受影响。实现落在 `FumenVisualEditorViewModel.OnWheelScrollViewer` 的局部 delta，设计模式自由滚动、设计模式判定线拍吸附与预览模式三条滚动路径统一生效；`EditorSetting` 包装属性随全局设置双向同步并延迟保存。
- 资源：en/zh-Hans/ja 三语新增显示名与多行 tooltip（`ReverseMouseWheelScroll` / `SettingsToolTipEditorReverseMouseWheelScroll`）。
- 验证：Debug 构建 0 error；临时无窗口探针（未入库）15/15，覆盖默认值、`EditorSetting` 双向同步、三语资源、设置页复选框绑定，以及真实 `OnWheelScrollViewer` 路径——默认 `+120` 偏移 7500→7550，开启反转后 `+120` 为 7500→7450、`-120` 为 7500→7550。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-26：新增 ogkr 解析性能审核摘要文档（WPF）

- 文档：新增 `OngekiFumenEditor/docs/ogkr-parser-performance-review-2026-11-26.md`，整理第三方（WorkBuddy）审核页对 ogkr 解析的 3 处 O(n²) 热点（`Lanes.FirstOrDefault` 触发 `IntervalTree.Values` 全量快照、解析期 `RelocateDockableObjects` 空转、区间索引逐条 Remove+Add）、`CommandArgs.GetDataArray<T>` 死代码与 `float.TryParse` locale bug、720 谱面实测数据、验证方式、下一轮 backlog 与落地顺序。
- 性质：纯文档记录，未修改任何 WPF 代码；文中结论来自页面转述，未在仓库中逐条复核。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-27：实施 ogkr 解析 P-1 轨道查找优化（WPF）

- P-1（`TryGetStartObject`）：`Parser/Ogkr/CommandParserImpl` 下 5 处解析期 `Lanes.FirstOrDefault(x => x.RecordId == ...)` 改为 `Lanes.TryGetStartObject(...)`，并用返回的 `bool` 做 `if` 判断；`TapCommandParser`/`HoldCommandParser` 缺失时保留原 warn 后继续，`LaneCommandParser`/`WallCommandParser` 缺失时保留原 error + `ReportMissingLaneStart` + `return default`，`LaneBlockCommandParser` 用 `out` 变量取 `LaneType`。删除 4 个文件不再需要的 `using System.Linq;`（`LaneCommandParser` 仍用 LINQ，保留）。
- 验证：`dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug` 0 error；临时 harness 解析 5 个官方谱面（最大 2465 轨道 / 9570 子段），共 10950 项检查——逐 lane 字典命中与枚举引用一致、Tap/Hold `ReferenceLaneStart` 全部解析、子段对象数与命令行数一致、LaneBlock 左右方向计数与 WLS 定义一致；临时 harness 已删除。
- 基准（旧 `48f38545` vs 新 `54115ba5`，Release，4 谱面 × 5 轮中位数）：端到端耗时 −2.4%～−6.6%，分配 −6.1%～−17.7%，序列化摘要两版一致；微基准单次查找约 4–8 ns vs 1.1–13.2 µs。数据与结论见文档 §8.2。
- 文档：`OngekiFumenEditor/docs/ogkr-parser-performance-review-2026-11-26.md` 标记 P-1 已采纳，新增 §8 实施记录。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-27：实施 ogkr 解析 P-3 区间索引批量刷新（WPF）

- P-3（批量重索引）：`IntervalTree` 新增 `RefreshRanges`，批量结束后按当前值一次性重算 staging 中所有范围并只递增一次版本号；`IntervalTreeWrapper` 批量期间记录 dirty，`EndBatchAction` 一次性刷新，替代每个子段触发的逐条 `Remove` + `Add`；`ConnectableObjectList` 暴露 `BeginBatchAction`/`EndBatchAction`/`IsBatching`。
- 解析器：`DefaultOngekiFumenParser.DeserializeAsync` 在解析循环外 `fumen.Lanes.BeginBatchAction()`，`finally` 中 `EndBatchAction()`。`OngekiFumen.AddObject` 在 `Lanes.IsBatching` 时跳过 `RelocateDockableObjects`（P-2 的最小前置，`GetAllDisplayableObjects` 未改）。
- 验证：Debug/Release 0 error；4 个官方谱面摘要与 P-1 完全一致；9304 项检查——每个 lane 的区间查询命中自身、Tap/Hold `ReferenceLaneStart` 全部解析、子段对象数与命令行数一致。
- 基准（P-3 前 `a037c659` vs P-3 后，Release，4 谱面 × 5 轮中位数）：耗时 2570.57→535.54、2902.06→141.49、43.46→10.65、870.03→95.73 ms；分配 3038.35→155.58、2446.91→119.39、47.36→11.83、989.42→73.80 MB。单独 P-3 约 4.1–20.5×，分配 −75%～−95%，与页面 4.6× 的量级一致。
- 文档：`OngekiFumenEditor/docs/ogkr-parser-performance-review-2026-11-26.md` 新增 §8.3。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-27：修复 ogkr 参数解析 B-1/B-2（WPF）

- B-1：删除 `CommandArgs.GetDataArray<T>` 中永不执行的 span 分支；converter 路径去掉 `OfType<T>().ToArray()`，改为一次 `foreach` + 按需 `Array.Resize`；`GetData<T>` 改用数组索引；同一行只 `Split` 一次（`cachedInputs`，`Line` setter 失效）。
- B-2：`float`/`double` 改用 `NumberStyles.Float` + `CultureInfo.InvariantCulture`；`int`/`long` 统一 `NumberStyles.Integer` + InvariantCulture；TypeConverter 后备改用 `ConvertFromInvariantString`。
- 验证：Debug 0 error；4 个官方谱面在 InvariantCulture 与 de-DE 下解析后（序列化固定 invariant）摘要完全一致且等于 P-3 基线；临时 harness 14 项检查覆盖各数值类型、缓存与换行失效。
- 附带发现（未修改）：`DefaultOngekiFumenFormatter` 的序列化仍受当前区域设置影响，de-DE 下输出逗号小数点；建议单独立项。
- 文档：`OngekiFumenEditor/docs/ogkr-parser-performance-review-2026-11-26.md` 新增 §8.4。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-27：实施 ogkr 解析 N-1 区间树查重优化（WPF）

- N-1：`IntervalTree` 增加 `HashSet<TValue> addedValues`，`Add` 的 O(n) 线性查重改为 O(1)；`Remove` 同步移除实际存储值，`Clear` 同步清空，线程安全仍由 `writeGate` 保护。
- Breaking change：当前 `TValue`（引用类型按引用相等、record 按值相等）语义与原来的 `x.Value.Equals(value)` 一致；未来若重写 `Equals` 必须同时正确重写 `GetHashCode`。null 边缘行为从 NRE 变为允许，但现有调用不传 null。
- 验证：Debug/Release 0 error；4 个官方谱面摘要与 B-1/B-2 基线一致；12 项 `IntervalTree` 语义检查通过。
- 基准（9 轮中位数）：端到端分配 −1.0%～−1.7%，GC0/1/2 无回退（`20996_04` Gen1 2→1）；耗时 190.01→190.24、110.35→99.50、9.07→9.23、62.54→71.81 ms，多数差异在噪声内（`20995_03` 均值 +0.8%）。10k 次 `Add` 微基准 36.60→0.37 ms（约 99×），分配 1.27→1.15 MB，常驻 +0.33 MB（HashSet 开销），GC2/1/0 各少 1 次。
- 文档：`OngekiFumenEditor/docs/ogkr-parser-performance-review-2026-11-26.md` 新增 §8.5。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-27：实施 ogkr 解析 N-2 新 RecordId 分配优化（WPF）

- N-2：`ConnectableObjectList` 增加 `maxRecordId` 缓存，`GetNewRecordId()` 从 `Select(x => x.RecordId).Max()`（经 `IntervalTree.Values` 全量快照）改为 `maxRecordId + 1`；`Add` 提升、`Remove` 命中最大值时重算、`RecordId` 变更时按旧/新值决定是否重算。
- 验证：Debug/Release 0 error；临时 harness 16 项语义检查通过（自动分配、删除最大值回退、改大/改小/改回、显式 id、移除集合外对象、索引一致性、10000 次调用 0 分配）。
- 基准（Release，2500 轨道 × 20000 次）：305 ms / 1.4 MB → 0.01 ms / 0 B（旧实现以 `List` 枚举模拟，为下界）。
- 文档：`OngekiFumenEditor/docs/ogkr-parser-performance-review-2026-11-26.md` 新增 §8.6。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-11-28：新增非 View 层 WPF 平台依赖清单（WPF）

- 文档：新增 `OngekiFumenEditor/docs/wpf-platform-usage-non-view-2026-11-28.html`，静态扫描 WPF 树中排除 `UI/`、`**/Views/**`、`*.xaml.cs` 后的 1057 个 `.cs`，列出 172 个引用 `System.Windows.*` 的文件（其中 144 个存在实际类型使用，851 行命中、89 个类型），按 C1–C13 分类给出类型、文件、行号清单，并附公共契约暴露点、WinForms/System.Drawing/PInvoke/Microsoft.Win32 统计与 WPF→Avalonia 映射建议。
- 关键结论：渲染宿主（`SkiaRenderControlBase : FrameworkElement`、`CompositionTarget.Rendering`、`PresentationSource`、`D3DImage`/`WindowInteropHelper`、`WriteableBitmap`）、`Application.Current.Dispatcher`（含所有 ViewModel 的基类 `CommonPropertyChangedBase`）、`MessageBox`（25 文件 79 处）、键位（`Key`/`ModifierKeys`/`KeyGesture`）是非 View 层的主要耦合点。
- 性质：纯文档记录；未修改任何 WPF 代码。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-06：修复撤销恢复时间点设置未生效（WPF，审核条目 A-01）

- 修复：`DefaultEditorUndoManager.ExecuteAction` 在设置 `RecoveryCurrentTimeAfterExecuteAction` 开启时构造了位置恢复包装动作（`CompositeUndoAction`）却未使用，实际仍执行并入栈原始动作；改为执行并入栈包装动作，撤销时在设计模式且原时间点不可见才滚回。
- 文案：三语 `SettingsToolTipEditorRecoveryUndoPosition` 删除「当前限制：未记录包装动作」的过时说明。
- 测试：新增 `tests/undo-recovery/` 无窗口控制台检查（20 项：关×5、开且不可见×10、开且可见×2、预览×3，含计数行回归拦截），Release 构建 0 错误，`tests/grid-placement` 回归 262 项通过；测试取消设置保存事件、反射置位开关字段，不启动编辑器窗口。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-06：修复镜像换色撤销挂轨与克隆保真（WPF，审核条目 A-03）

- 修复：`MenuItemAction_MirrorLaneColors` 撤销只增删轨道、未恢复 Tap/Hold 的 `ReferenceLaneStart`，撤销态下静默悬空并在保存后丢失挂轨；现按实际被镜像轨道逐一配对，执行/撤销/重做三路对称增删轨道与改挂，无可镜像轨道时不注册撤销项。生成时补全首节点与子段 `CurveInterpolaterFactory`、首节点 `IsTransparent`，曲线控制点改用 `CopyNew()` 并显式补 `Tag`（`Copy` 链不复制 Tag），控制点引用由 `InsertControlObject` 设置。
- 测试：新增 `tests/mirror-lane-colors/` 无窗口控制台检查 70 项（执行保真、撤销恢复、重做改挂、无选择/子段未全选/Center 跳过、Center 与可镜像轨道混合、多轨道逐条对应、默认插值器保持；该目录按 `/tests/` 规则仅保留本地）；Release 构建 0 错误，`tests/grid-placement` 262 项与 `tests/undo-recovery` 20 项回归通过。
- 备注：未添加「可镜像类型」预筛选，轨道选择与 `Center` 等不可镜像类型的兼容由镜像生成阶段的跳过与实际配对承担。

## 2026-12-06：修复彩色轨道子段复制丢失颜色（WPF，审核条目 A-04）

- 修复：`ColorfulLaneNext.Copy` 的类型判断误写为只接受 `ColorfulLaneStart`，导致复制整条彩色轨道时每个子段都退回默认 `Akari/3`，并经 ogkr 序列化固化为错误颜色；改为按 `IColorfulLane` 接口判断。`ColorfulLaneStart.Copy` 同步改为接口判断，父子共用同一语义。
- 测试：新增 `tests/colorful-lane-copy/` 无窗口控制台检查 35 项（子段/首节点各向复制、整轨复制、默认色与普通轨道不回归、ogkr 序列化往返保留颜色；注入最小 IoC 驱动真实解析器，该目录按 `/tests/` 规则仅保留本地）；Release 构建 0 错误，`tests/grid-placement` 262 项、`tests/mirror-lane-colors` 70 项、`tests/undo-recovery` 20 项回归通过。反证：回退 `ColorfulLaneNext.Copy` 判断后该测试立即失败。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-15：WPF 树移植到 LibreWPF（progpu-rendering-port）架构（WPF）

- 项目 SDK/TFM：`OngekiFumenEditor`、`OngekiFumenEditor.CommandLine`、`OngekiFumenEditor.Benchmark`、`Tools/RecommendedScriptVerifier`、`tests/*` 切换 `Sdk="LibreWPF.Sdk/0.1.0-preview.69"`（对应 LibreWPF `progpu-rendering-port` 的 NuGet 预览包，引入 `LibreWPF.Transport` / `LibreWPF.ProGPU` / `ProGPU.*` 0.1.0-preview.69 与 PortableBootstrap），TFM 从 `net11.0-windows` 回落到 LibreWPF.Sdk 支持的 `net10.0-windows`（net11 报 transport runtime 目录缺失）。子模块 `Dependences/gemini`（Gemini、Gemini.Modules.Output）与 `Dependences/SvgToXaml`（SvgConverter）TFM 同步为 `net10.0-windows`；子模块修改已提交至各自子模块仓库，并在主仓库本分支提交中更新对应 gitlink。
- 依赖/资源兼容：各 LibreWPF 项目用 `ProGpuWpfStbImageSharpVersion=2.30.16` 覆盖 SDK 默认的 StbImageSharp 2.30.15，避免与 `FontStashSharp.PlatformAgnostic 1.6.2` 产生 NU1605；主项目设 `EnableDefaultResourceItems=false` 保持经典 WPF SDK 语义，防止 LibreWPF 默认把所有图片加入 `Resource` 而让 `Resources/editor/*.png` 等 `CopyToOutputDirectory` 文件从输出目录消失（运行期 `FileNotFoundException`）。
- 渲染适配：新增 `Utils/LibreWpfRuntime.cs`（检测 ProGPU.Wpf 程序集/文件）；`IRenderManagerImpl` 增加 `IsAvailable`，`DefaultRenderManager` 只暴露并选择可用实现（不可用时回退并记 WARN）；OpenGL 渲染管理器在 LibreWPF 下不可用且入口抛 `PlatformNotSupportedException`；Skia 管理器在 LibreWPF 下把 OpenGL/DirectX/DirectX12 后端回退为 CPU（`RenderBackendTypeSupport` 同步过滤设置页选项）；`ProgramSetting` 的默认 `DefaultRenderManagerImplementName` 由 `OpenGL` 改为 `Skia`（默认 `SkiaRenderBackend` 仍为 `CPU`）。
- 运行时修复：`FumenVisualEditorViewModel` 新增 `renderLoopPrepared` 门控，防止首帧渲染回调早于 `PrepareRenderLoop` 完成导致 `OnEditorRender` 空引用（并在 `DisposeRenderLoop` 复位）；`EditorLoadingDialogViewModel.CloseAsync` 改用 `TryCloseAsync(null)` 走 `Window.Close()`，避开 LibreWPF 宿主下 `DialogResult` setter 的模态校验异常；子模块 Gemini `AppBootstrapper.Configure` 的目录 MEF 扫描对 `ReflectionTypeLoadException`/`TypeLoadException` 容错跳过（LibreWPF 输出的 `ProGPU.Wpf` 等运行时程序集存在无法反射的内部类型，原会中断启动）。
- 验证：`dotnet build OngekiFumenEditor.sln -c Release` 与主项目 Debug/Release 均 0 error（RecommendedScriptVerifier 脚本校验通过）；tests harness `grid-placement` 262、`soflan-group-tree` 290、`sixlabors-removal` 47、`hit-ranges` 几何通过（`bullet-placement` 仅 1 项既有失配：`a0aa4354` 将 `CancelTransientInteractions` 扩展到批量投射物放置而 `abf1bcf5` 的失焦测试仍期望保持该会话，与本次无关）；Release 实例后台启动（立即最小化）加载本地 LibreWPF.Transport 11.0.0.0 + ProGPU.*，MCP e2e 1237/1238（唯一失败为既有 ISF 规则期望失配：`SoflanPatternMissingForIdleArea` 期望 2 实得 1，seed 谱面 Hold 位于区域边界 X=4 而 `IndividualSoflanAreaCheckUtils.IsInsideArea` 的 X 判定含端点），编辑器加载全部 `Ready`（约 1s），无渲染异常/30s 超时/对话框关闭异常；旧配置 `OpenGL`+`DirectX` 回退验证产生两条 fallback WARN 并以 Skia CPU 运行（MCP e2e 127/127）。
- 已知边界：`ProGpuWpfRendererMode=NativeMilWgpu`（ProGPU native MIL 渲染）在 preview.69 可构建但运行期抛 `The native MIL renderer requires a typed WPF root visual.`，故保留 SDK 默认 `ManagedPortable` 宿主配合 Skia CPU 渲染后端（Windows 上宿主仍通过系统 `Microsoft.WindowsDesktop.App` 10 的 `wpfgfx_cor3.dll` 提供原生 MIL 窗口底层）；OpenGL/DirectX Skia 后端代码保留编译但在 LibreWPF 下不可用。详见 `OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md`。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-15：方法 2.2 尝试——ProGPU 便携宿主 + WPF WindowChrome 替换 MahApps MetroWindow（WPF）

- 分支/基线：在 `libreWPF` 分支提交初始 LibreWPF 迁移（`ffa86c6d`）之后进行；本条目对应同分支后续提交。
- 宿主切换：新增 `OngekiFumenEditor/Utils/LibreWpfPortableHostBootstrap.cs`（`[ModuleInitializer]`）。在 Windows + LibreWPF 下依次调用 `ProGpuWpfNativeMediaServices.Initialize()`、运行 `Application`/`Clipboard` 模块初始化并调用 `WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation()` / `TryRegisterPresentationCoreClipboardService()`，显式启用 `ManagedPortable` 的 ProGPU/Silk.NET/WebGPU 窗口宿主。运行期加载 `ProGPU.Wpf`/`ProGPU.Backend`/`Silk.NET.GLFW`/`Silk.NET.WebGPU` 等模块，**不再加载 `wpfgfx_cor3.dll`**（窗口/合成底层由 ProGPU 接管；`PresentationNative_cor3.dll` 仍由应用本地包加载）。
- 自定义 chrome（方法 2.2）：Gemini 子模块新增 `Framework/Controls/PortableWindow.cs`（`Window` 子类，保留 `ShowMinButton`/`ShowMaxRestoreButton`/`ShowCloseButton`/`IsCloseButtonEnabled`/`SaveWindowPosition` 兼容属性）并在 `Themes/Generic.xaml` 提供默认样式与模板：使用 WPF `System.Windows.Shell.WindowChrome`（`CaptionHeight=30`、`GlassFrameThickness=0`、`UseAeroCaptionButtons=False`）加自绘标题栏（30x30 图标、标题文字、46x30 最小化/最大化还原/关闭按钮，沿用 Gemini VS2013 主题颜色资源与 Segoe MDL2 Assets 字形）。删除 `Themes/VS2013/Controls/Window.xaml` 中基于 MahApps `MetroWindow` 的 `MainWindowStyle`；Gemini `MainWindowView.xaml`（1 个）与主项目 23 个 `mah:MetroWindow` 窗口（XAML 根元素 + code-behind 基类）全部迁移为 `Gemini.Framework.Controls.PortableWindow`。`SplashScreenView` 的 `WindowTitleBrush`/`GlowBrush` 与 `MainWindowView` 的 `WindowTransitionsEnabled` 已移除。
- 截图对比校正（1600x920 client 区域，打开 `seed.ogkr`）：标题栏/菜单/工具栏/编辑器布局与 XGrid 竖向网格线、TGrid 横向网格线位置完全一致（前景网格线 x=56,105,154...；亮行 y=180,181,394,395... 完全一致）；标题栏最小化/最大化/关闭 glyph x 区间逐像素一致（1479..1488 / 1525..1534 / 1571..1580）；标题文字暗像素 bbox 校正后一致（`(40,10)-(168,22)`，修正前为 `(32,12)-(160,24)`）；标题栏背景 `#EEEEF2`、蓝色 tab 条 `#007ACC` 与画布起始 `y=112` 一致；外边框颜色 ±1（ProGPU 边缘舍入 `#9A9EB8` vs `#9B9FB9`）。残余差异主要是 ProGPU 与 MIL 的文字/图像光栅化差异（30x30 标题图标颜色/采样、ClearType 与灰度抗锯齿；区域 diff：标题栏 2.81%、chrome 2.94%、编辑器 0.40%）。
- 验证：`dotnet build OngekiFumenEditor.sln -c Release` 0 error；强制便携宿主 Release 实例后台启动并打开 `seed.ogkr` 后运行完整 MCP e2e **1237/1238**（唯一失败为既有 ISF 测试期望失配，与本次无关）；`EditorLoadingDialogView`（NoResize `PortableWindow`）模态显示/关闭正常；无异常日志。
- 已知问题（preview.69）：
  - 性能：`ProGpuWpfWindowHost.RunPortableNativeLoop` 空闲时 `Thread.Sleep(16ms)` 阻塞 UI 线程；解析谱面在后台线程逐属性触发 `CommonPropertyChangedBase`→Caliburn `OnUIThread`→`Dispatcher.Invoke`，每次等待至多 16ms，导致 `editor.open_fast` 解析加载耗时约 22–41s（原 WPF 约 1s）。需上游把宿主循环改为可被 Dispatcher 操作唤醒，或调整解析期属性通知策略。
  - 便携窗口 `HiddenResizable` 在 Windows 下有 7px 不可见非客户区（1600x920 外框对应 client 1586x906，PrintWindow 全窗截图外围为黑色）；按 client 区域（1614x934 外框、裁剪 7px）对比时布局完全一致。
  - `SaveWindowPosition` 兼容属性保留但未实现持久化；`WindowTitleBrush`/`GlowBrush`/`WindowTransitionsEnabled` 等 MahApps 专属属性在 `SplashScreenView`/`MainWindowView` 移除；标题栏双击最大化/系统菜单未实现，拖动/缩放依赖便携宿主 caption/border 处理。
  - 仍引用 MahApps.Metro 资源（画笔/控件主题仍在用）与 `System.Windows.Forms` 目录选择框；`LibreWPF.Transport` 仍加载 `PresentationNative_cor3.dll`。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-16：LibreWPF preview.69 已知问题整改（WPF）

- 分支/基线：`libreWPF`，承接 2026-12-15 方法 2.2 提交 `dbb07112`。
- 解析加载性能：`CommonPropertyChangedBase` 新增 `AsyncLocal` 的 `SuppressUIThreadMarshaling()`，在 ogkr/nyageki 解析构建期绕过 Caliburn 同步 `Dispatcher.Invoke`，模型内部通知在当前线程同步派发；`OngekiFumen`、`FumenMetaInfo`/`BpmDef`、`RangeValue`、`IndividualSoflanAreaListMap` 改继承 `CommonPropertyChangedBase`。Release 后台实例 `open_fast` 22–41s → 1.19–1.22s（二次 5.85s），`open_proj` 0.49s，打开后谱面计数与基线一致。
- 便携窗口非客户区：Gemini `PortableWindow` 对 ProGPU 宿主 HWND 安装 `comctl32` 子类钩子（`WM_NCCALCSIZE` 返回 0 使 client=outer，`WM_NCHITTEST` 提供 7px 缩放命中区），Loaded 后 `ReconcileNaturalOuterBounds` 对齐配置外框；实测外框=client=1000x800（DPI 96）、命中码 L/R/T/B/TL/BR 正确，双击最大化 1920x1032 与还原 1600x920 正常。
- MahApps 行为：补全标题栏双击最大化/还原、原生右键系统菜单（标题栏右键与标题图标左键，`GetSystemMenu`/`TrackPopupMenuEx`）、每窗口类型 `SaveWindowPosition` 持久化（`PortableWindowPlacementStore`，Splash 位置/尺寸跨重启精确复原）、Splash `WindowTitleBrush`/`GlowBrush`/按钮显隐行为、`GlowBrush`/`NonActiveGlowBrush` 边框等价实现。
- MahApps/ControlzEx 清理：Gemini 移除 `MahApps.Metro` 包、`App.xaml` 移除 `Light.Blue.xaml` 合并（`MahApps.Brushes.Highlight` 实测 `#FF00589F` 改为本地 `HighlightTextBrush`）、`AppBootstrapper` 改用 `Application.Current.Dispatcher.Invoke`、移除 `WindowButtonCommands` 样式与残留 using；`tests/bullet-placement` 同步清理 MahApps 资源/引用；输出与 deps 无 MahApps/ControlzEx。
- WinForms 清理：目录选择改用 `Microsoft.Win32.OpenFolderDialog`（`FileDialogHelper` + 音频/日志/程序设置页）；移除残留 using；NAudio 默认输出改 `WaveOutEvent` 并排除 `NAudio.WinForms`；SharpVectors 仅显式引用 WPF 程序集（排除 `Rendering.Gdi`）。运行期不再加载 `System.Windows.Forms`/`NAudio.WinForms`/`SharpVectors.Rendering.Gdi`；独立便携宿主探针验证 `OpenFolderDialog` 可弹出并取消。
- 原生依赖/渲染差异：`PresentationNative_cor3.dll` 来源为共享框架 `Microsoft.WindowsDesktop.App/10.0.12`（非应用本地），由 LibreWPF 托管 WPF 的 `OSVersionHelper` 静态构造在 Windows 调用；`wpfgfx_cor3.dll` 未加载，待上游移除。标题图标改从 `logo32.ico` 提取 32x32 首帧为 `Resources/Icons/logo32.png`（LibreWPF 便携 ICO 解码器会选 256x256 帧），图标区域 d>24 差异 56.22% → 0.11%（59 px）；标题文字 bbox 与基线一致 `(40,10)-(168,22)`，残余为 ClearType 彩色子像素 vs ProGPU 灰度抗锯齿。另移除 `FumenBulletPalleteListViewerView.xaml` 3 处不受 portable 文本集成支持的 `TextDecorations="Baseline"`，并适配测试 harness 的 portable 编码/键盘状态限制。
- 验证：`dotnet build OngekiFumenEditor.sln -c Release` 0 error（主项目 Debug 0 error）；最终 1600x920 激活态截图 vs 原生 WPF 基线整体 d>24=0.96%、标题栏 d>24=1.89%、top-chrome d>24=2.50%、editor d>24=0.75%；完整 MCP e2e **1237/1238**（唯一失败为既有 ISF 规则期望失配）；`grid-placement` 262、`soflan-group-tree` 290、`hit-ranges` 通过、`sixlabors-removal` 47，`bullet-placement` 到既有失配 `window deactivation does not cancel the batch placement session` 为止其余通过。
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增 2026-12-16 整改与验证章节。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-16：修复 LibreWPF 下 UI 响应超过 1 秒与音频线程满载（WPF）

- UI 命中测试：ProGPU preview.69 默认 `OrderedStages` 在每次场景变化后重建 GPU 命中测试索引，并在 UI 线程同步编译全新 ordered-hit-test 管线集（约 1.3s）；编辑器 Skia 控件逐帧失效导致每次布局变化后的下一次鼠标命中测试都重复编译管线。`LibreWpfPortableHostBootstrap` 现通过自定义窗口宿主工厂把内部 `CompositorOptions.EnableGpuHitTesting` 设为 `false`（恢复原生 WPF 托管命中测试），并在未设置时为剩余内部宿主设置 `PROGPU_HIT_TEST_EXECUTION=single-pass`。
- 音频线程：默认 `AudioOutputType=Wasapi` 的 `WasapiOut(Shared, 0)` 使用事件同步且超时为 0，`PlayThread` 在 `WaitHandle.WaitMultiple` 忙等，打开带音频谱面后持续占满单核；`NAudioManager` 改为 100ms 延迟（与 `WaveOutEvent` 一致）。
- 验证：Release 构建 0 error；后台最小化且不抢前台的测试实例打开 `seed.ogkr` 成功（`open_fast=1212ms`）；`WM_NULL` 12 次采样最大 10.5ms、稳态 0.1–0.6ms（修复前 800ms–5s 超时）；应用内只读脚本确认中心 `InputHitTest` 命中 `SkiaRenderControl_CPU` 且 GPU 命中测试返回 false；5s 进程 CPU 297ms（约单核 6%），Wasapi 线程增量 0ms。
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增同节记录。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-16：修复菜单弹出缓慢与弹窗阴影发黑（WPF）

- 根因：ProGPU preview.69 原生弹窗宿主为每个弹窗创建独立 Compositor 且强制 `EnableGpuHitTesting=true`，每次新弹窗首次指针命中都会重编译命中测试管线；同时其独立透明帧缓冲把 WPF 弹窗阴影 alpha 合成为不透明黑色硬边。
- 修复：`LibreWpfPortableHostBootstrap` 未显式配置时设置 `PROGPU_WPF_DISABLE_NATIVE_POPUPS=1`，回退到 owner-composited 弹窗路径，弹窗并入主宿主合成并走 WPF 托管命中测试，恢复正常半透明阴影。
- 验证：临时 Release 构建 0 error；后台离屏实例打开 `seed.ogkr` 成功；File 菜单快照 `OpenCount=1 VisibleCount=1 NativeWindowCount=0 NativeWindowGpuHitTestCount=0`；程序化输入命中 `Save All` 高亮且点击 `Run garbage collector` 后菜单关闭；定时打开期间 3.5s 延迟采样最大 31.2ms；截图阴影为柔和浅灰无黑边。
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增同节记录。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-16：修复 LibreWPF 编辑器持续渲染卡顿与菜单响应（WPF）

- 根因：ProGPU preview.69 的默认宿主更新/渲染唤醒路径每次等待 `ApplicationIdle` 标记最长 250ms；LibreWPF 下 `SkiaRenderControlBase` 继续订阅 `CompositionTarget.Rendering` 会形成不断自排队的 Render 优先级循环，使高优先级 WPF 工作持续存在、`ApplicationIdle` 标记每帧超时，界面呈现掉到几帧/秒且菜单弹出明显延迟。
- 修复：`SkiaRenderControlBase` 在 LibreWPF 下不再订阅 `CompositionTarget.Rendering`，改为登记可见渲染控件并由宿主更新滴答驱动 `InvalidateVisual`（原生 WPF 分支保持原逻辑）；`LibreWpfPortableHostBootstrap` 用自定义 `ContinuousRenderScheduler`（可见 Skia 控件且宿主可见、非最小化时保持待呈现）和 `BoundedDispatcherFlushBridge` 替换宿主渲染唤醒/更新滴答：每帧推进延迟输入与定时器、在短超时内以 `Background` 标记刷新 Dispatcher，移除 250ms `ApplicationIdle` 等待；窗口隐藏/最小化时停止控件失效并仅周期性刷新后台。
- 验证：Release 构建 0 error；后台离屏实例打开 `fixture.nyagekiProj` 后稳态 `PresentedFrameCount` 2.111s 内增加 69（约 33fps，`SkippedFrameCount=0`）；`SendMessageTimeout(WM_NULL)` 12 次采样多数 0.1–0.8ms、最大 16.1ms；10 个主菜单项程序化展开：首次冷开 61.09ms、复用重开 0.63ms、其他菜单 4.81ms；最终窗口 `PrintWindow` 截图界面与编辑区渲染完整正常。
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增同节记录。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-16：修复窗口列表首次打开与选项窗口打开/关闭长时间卡顿（WPF）

- 根因 1（窗口菜单首次打开约 2s 冻结）：ProGPU 在 Windows D3D12 自动选择 FXC 编译器；首次绘制使用 `DropShadowEffect` 的菜单弹窗触发 `Compositor.ApplyAndDrawEffect→RenderOffscreen→GetVectorPipeline→DeviceCreateRenderPipeline`，在 UI 线程同步编译新管线，实测 `WM_NULL` 首次响应 1756.9ms（后续缓存命中变快）。
- 修复 1（DXC）：主项目引入 `ProGPU.Backend.Dx12 0.1.0-preview.69` 并显式设置 `RuntimeIdentifier=win-x64`（`AppendRuntimeIdentifierToOutputPath=false` 保持原输出路径）；`LibreWpfPortableHostBootstrap` 在首次创建设备前设置 `PROGPU_DX12_SHADER_COMPILER=dxc`（preview.69 的 `ProGpuWpfWindowOptions` 尚无 `Dx12CompilerOptions` 属性），输出目录携带 DXC 版 `wgpu_native.dll`、`dxcompiler.dll`、`dxil.dll`。
- 根因 2（选项窗口打开/关闭数秒）：Windows 默认每个顶层宿主独立创建设备与 Compositor，新窗口首帧重新编译文本/矢量/位图及效果管线；且此前的持续渲染调度以“任意窗口存在可见 Skia 控件”为条件，导致没有 Skia 控件的模态选项窗口也持续 Present 并反复编译管线，关闭请求等待约 6.2s 才完成。
- 修复 2（按宿主隔离 + 共享设备）：`SkiaRenderControlBase` 以弱引用登记全部 Skia 控件，按 `Window.GetWindow` + `ProGpuWpfDiagnostics.TryGetWindowHost` 匹配所属宿主；`ContinuousRenderScheduler` 与 `NotifyPortableHostRenderTick` 仅驱动本宿主控件。次要窗口在 `LibreWpfPortableHostBootstrap` 中通过 `ProGpuWpfWindowOptions.SharedRenderDeviceOwner` 借用主窗口设备，共享设备级管线缓存。`FumenVisualEditorViewModel.PrepareRenderLoop` 与 `RenderControl_Loaded` 启动渲染上下文后主动请求首帧失效，避免模态加载对话框期间主窗口宿主暂停导致首帧丢失（加载会话原会等 30s 超时）。
- 验证：`dotnet build OngekiFumenEditor.sln -c Release` 0 error（78 个既有警告）；正常输出包含 `dxcompiler.dll`/`dxil.dll`/DXC 版 `wgpu_native.dll`。后台离屏全新实例打开 `fixture.nyagekiProj`：`open_ms=1172`，日志 `InitializingRender→Ready` 约 56ms（无 30s 超时）；未先打开菜单时首次 Options：窗口出现 234ms、`WM_CLOSE` 到窗口消失 94ms（修复前 6262ms）、期间 `WM_NULL` ping 14–31ms；首次 Window 菜单 setter 36.19ms、随后 ping 最大 21.3ms（修复前 1756.9ms）；主编辑区稳态约 34–46fps。
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增同节记录。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-16：统一选项窗口为 PortableWindow 风格并修复标题栏按钮显隐（WPF/Gemini）

- 问题：`SettingsView` 仍是原生 `<Window>` + `WindowOptionsBehavior`（Win32 `SetWindowLong` 调整样式），在 LibreWPF 便携宿主下显示为黑色原生标题栏、默认最小化/最大化/关闭按钮，与主窗口及其他 `PortableWindow` 对话框不一致。
- 修复：`Dependences/gemini` 的 `SettingsView.xaml` 根元素改为 `mah:PortableWindow`，用 `ShowMinButton=False`、`ShowMaxRestoreButton=False` 替代旧行为；`SettingsView.xaml.cs` 基类改为 `PortableWindow` 并复用主窗口 `Icon`（`logo32`）。同步修复 `PortableWindow`：`ShowMinButton`/`ShowMaxRestoreButton`/`ShowCloseButton`/`ResizeMode` 在 LibreWPF 下模板 `DataTrigger` 不生效，新增依赖属性变更回调、`OnApplyTemplate`/`OnPropertyChanged` 中显式设置 `PART_*` 按钮 `Visibility`，并覆盖 `ResizeMode=NoResize` 时隐藏最小化/最大化按钮（对其他 PortableWindow 对话框同样生效）。`WindowOptionsBehavior` 保留但不再被选项窗口使用。
- 验证：`dotnet build OngekiFumenEditor.sln -c Release` 0 error（78 个既有警告）；离屏测试实例打开 `fixture.nyagekiProj` 后打开 Options，`ShowMinButton=False/ShowMaxRestoreButton=False/ShowCloseButton=True`，`PART_MinButton`/`PART_MaxRestoreButton` 均为 `Collapsed`、`PART_CloseButton` 为 `Visible`，图标非空；`PrintWindow` 截图确认浅色自定义标题栏（应用图标 + Options 标题 + 仅关闭按钮）与主窗口风格一致。最终 Release 已重新启动给用户体验（PID 33452，加载 `fixture.nyagekiProj`，主编辑区约 35fps）。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-16：LibreWPF/ProGPU 源码克隆接入 Dependences 并由主项目引用使用（WPF）

- 源码依赖：新增子模块 `Dependences/LibreWPF`（`progpu-rendering-port`，`3ca935d`）与 `Dependences/ProGPU`（LibreWPF 固定提交 `a37f235`）；`LibreWPF/external/ProGPU` 通过目录联接指向同一个 `Dependences/ProGPU` 源码树，避免维护两份 ProGPU 源码。
- 源码构建：新增 `scripts/build-librewpf-source.ps1`，从克隆源码构建 WindowsBase/PresentationCore（含 x64 DirectWriteForwarder）、PresentationFramework/ReachFramework、PresentationUI、全部主题与 Ribbon、ProGPU.Wpf 及其 ProGPU 源码依赖；产物暂存到 `Dependences/LibreWPF/artifacts/progpu-wpf-managed` 与 `Dependences/ProGPU/artifacts/progpu-managed` 并写入 `build.stamp`。
- 主项目接入：新增共享导入 `scripts/LibreWpfSourceDependencies.props`，主项目与 `OngekiFumenEditor.CommandLine`、`OngekiFumenEditor.Benchmark`、`tests/bullet-placement`、`tests/sixlabors-removal` 统一切换 `LibreWPF.Sdk` 的 `LocalArtifacts` 模式；显式引用源码构建的 WPF（含 System.Windows.Presentation/主题/Ribbon）、ProGPU 全托管闭包（含 Backend.Dawn/Scene.Native/Text.Shaping/WinRT），构建前按源码时间戳增量触发源码构建，输出后复制源码 DLL、字体 `LibreWPF.FluentSymbols.ttf` 与原生运行资产（`LibreWPF.Transport`/`ProGPU.Backend.Native` preview.69 原生负载；DxC 仍为 `ProGPU.Backend.Dx12` 0.1.0-preview.69 以匹配源码钉住的 DXC 清单）。
- 验证：`powershell -File scripts/build-librewpf-source.ps1 -Configuration Release` 成功，暂存 22 个 WPF 与 14 个 ProGPU 程序集；`dotnet build OngekiFumenEditor.sln -c Release`、Debug 配置及 Benchmark/bullet-placement/sixlabors-removal 测试工程均 0 error；主项目输出 36 个源码程序集哈希与暂存产物完全一致，原生文件（`DirectWriteForwarder.dll`、`ijwhost.dll`、`vcruntime140_cor3.dll`、`PresentationNative_cor3.dll`、`progpu_native*.dll`、`wgpu_native.dll` 等）齐全；后台最小化启动 Release 实例 8 秒稳定响应（标题 `Ongeki Fumen Editor`），加载自 `bin/Release/net10.0-windows`，`ProGPU.Wpf.dll` 版本 `0.1.0-preview.70+3ca935d5…`，`PresentationFramework/Core/WindowsBase` 版本…
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增同节记录。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-17：废弃 Skia/OpenGL 渲染实现并切换为唯一 ProGPU 渲染管理器（WPF）

- 移除旧实现：删除 `OngekiFumenEditor/Kernel/Graphics/Skia/`、`OngekiFumenEditor/Kernel/Graphics/OpenGL/` 与 `Kernel/Graphics/Text/SkiaFontFallback.cs`；系统字体枚举改用 `ProGPU.Text.FontManager.Default`；移除 OpenTK/OpenGL、Vortice/D3D 互操作与 `SkiaSharp.Views.WPF` 渲染依赖（保留 `SkiaSharp` 库用于 `Utils/ImageUtils.cs` 与既有像素比较测试）；`StbImageSharp` 直接使用 LibreWPF SDK 已提供的 `2.30.16` 版本，去掉重复显式引用。
- 新增 `Kernel/Graphics/ProGPU/` 纯托管渲染器：`ProGPURenderManagerImpl`（`Name="ProGPU"`，`IsAvailable=true`，MEF `IRenderManagerImpl` 导出）、`ProGPURenderContext`、`ProGPURenderControl`（内置 `ProGPUCanvasImageProvider`）、`ProGPUDrawCommandListReplay`、`ProGPUImage`、`ProGPUStringDrawing`、`ProGPUOffscreenRenderLane`/`ProGPUOffscreenRenderContext`/`ProGPUOffscreenReplayContextAdapter`。
- 画布呈现：每个控件持有 `GpuTexture`（`Rgba8Unorm`、`Premultiplied`），通过 `Compositor.RenderOffscreen` 将回放后的 `DrawingVisual` 渲染进纹理，并用 `PortableNativeImageSourceFactory.Create(IProGpuContextTextureLeaseSource/IProGpuInvalidatingTextureSource)` 以纹理租约零拷贝呈现；无 `WriteableBitmap` 拷贝、无 WPF/GL 原生窗口互操作；处理 `RenderDeviceRecreated`、DPI 变化、延迟纹理释放与控件的 `ReleaseRenderer`。
- 绘制语义：`ProGPUDrawCommandListReplay` 覆盖旧 `DrawCommands` 语义（实线/渐变折线、圆、多边形、光束矩阵裁剪与颜色调制、纹理补丁与渐变/alpha/tint、文本 `TextLayout`/`TtfFont`、缓存文本边界），`ProGPUImage` 把解码后的 straight RGBA32 预乘化并按 `WgpuContext` 缓存纹理；高亮预计算通过 `Compositor.ApplyGaussianBlur` + `WpfShaderEffect`（双寄存器采样内阴影近似旧 Skia 模糊+颜色矩阵）生成并缓存，失败时记录 `ProGPU highlight shader failed: ...` 并退回基础纹理；字体与文本抗锯齿设置（`EditorFontFamilyName` / `DisableStringRendererAntialiasing`）绘制时动态读取。
- 离屏渲染：每个管理器单后台 lane 线程持有独立 headless `WgpuContext`/`Compositor`，`RenderToImageAsync` 在 lane 上顺序渲染并 `ReadPixels` 返回 `ProGPUImage`；校验 `PlatformDefault`/`Rgba8888`、`Premul`、`Srgb`，其它选项抛 `NotSupportedException`；`Term` 同步终止 lane 并释放槽位与控件 renderer。
- 最小化/加载首帧修复：`ProGPURenderContext.StartRendering` 主动投递一次 `DispatcherPriority.Loaded` 独立渲染（`RequestStandaloneRender`），`ProGPURenderControl` 拆分 `TryEnsureRendererResources` 供 `OnRender` 与独立渲染复用；`FumenVisualEditorViewModel.OnEditorLoop` 在视口宽高非正（窗口最小化/加载对话框模态尚未布局）时先完成首帧就绪 TCS 再跳过本帧，恢复尺寸后正常渲染，消除最小化实例打开谱面等待 30s 超时导致加载对话框滞留和 MCP 打开请求卡死的问题。
- 宿主接入与帧率修复：`LibreWpfPortableHostBootstrap` 的持续渲染与按宿主 tick 从 `SkiaRenderControlBase` 切换到 `ProGPURenderControl`（`HasActiveRenderControls`/`RequestRenderTick`），保留宿主隔离、共享设备、禁用 GPU 命中测试与 DXC 选择；去掉 `Initialize()` 中 `!OperatingSystem.IsWindows()` 提前返回，仅 Windows 专属 DXC 环境变量保留在 `OperatingSystem.IsWindows()` 分支。可见宿主不再逐帧同步 `Flush("Background", 8ms)`；每个宿主 tick 对所有可见次要窗口宿主以临时关闭事件驱动等待（`SilkWindow.IsEventDriven=false` 后恢复）的方式非阻塞 `DoEvents()` 泵送，既避免事件驱动窗口阻塞主循环，又保证次要窗口的布局、定时器与失效渲染及时呈现在最小化/可见主宿主下均生效；WPF Dispatcher 由原生消息泵与非阻塞宿主泵送驱动，不额外启动后台唤醒 Timer；最小化宿主保留每 32 tick 的 8ms bounded flush；`ProGPURenderControl` 画布改为宿主 tick 直接 `RenderOffscreen` 更新共享 `GpuTexture`，稳态不逐帧 `InvalidateVisual`，消除 WPF 重放/调度阻塞导致的掉帧。
- 播放进度解耦：`AudioPlayerToolViewerViewModel` 移除 `CompositionTarget.Rendering` 订阅，改为在运行期跟随编辑器 `IRenderContext.OnRender`（监听 `RenderContext` 属性变化并在上下文创建/释放时重绑）；`FumenVisualEditorViewModel.RenderContext` 改为通知式属性。编辑器播放进度与高亮/选区更新均由渲染 tick 驱动，不依赖 WPF `CompositionTarget` 渲染循环。
- 配置与设置清理：`App.config`、`ProgramSetting.settings`、`ProgramSetting.Designer.cs` 默认 `DefaultRenderManagerImplementName="ProGPU"`；删除 `SkiaRenderBackend`/`D3DRenderQueueFrameCount`/`MsaaSampleCount`/`GraphicsCompatability`/`OutputGraphicsLog`/`GraphicsLogSynchronous`；设置页仅保留渲染实现下拉与 ProGPU 通用文字选项；更新英/中/日资源工具提示为 ProGPU 说明；`DefaultRenderManager` 在原实现不存在时新增 WARN `Render manager '<name>' was not found; falling back to 'ProGPU'.`（旧配置 `Skia`/`OpenGL` 仍自动回退到 ProGPU）。
- 测试适配：`tests/bullet-placement` 改用 ProGPU 管理器，新增 `--rendering-only` 参数（忽略该标志计算仓库根，只运行 `RenderingChecks.Run`）；`BulletPlacementCheck.csproj` 增加 `ProGPU.Backend.Dx12 0.1.0-preview.69` 与 `win-x64` RID（`AppendRuntimeIdentifierToOutputPath=false`）提供离屏 lane 所需 DXC 原生资产。
- 验证：`dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug` 0 error；`dotnet build OngekiFumenEditor.sln -c Release --no-restore` 0 error（25 个既有警告）；`dotnet build OngekiFumenEditor.Benchmark/OngekiFumenEditor.Benchmark.csproj -c Release --no-restore` 0 error（34 个既有警告）；`tests/bullet-placement --rendering-only`（Release）通过；既有 headless 回归 `grid-placement` 262、`soflan-group-tree` 290、`hit-ranges` 几何、`sixlabors-removal` 47 通过；完整 MCP e2e **1237/1238**，唯一失败为既有基线失配 `SoflanPatternMissingForIdleArea`（`expected 2, got 1`）。Release 后台实例打开 `fixture.nyagekiProj`：日志 `ProGPU render manager initialized successfully.`，无异常/高亮着色器失败；选中 Tap 后高亮像素随渲染 tick 更新、取消选择恢复；播放/滚动并打开性能面板时主编辑区稳态约 60–64fps（宿主 `PresentedFrameCount` 面板打开态采样约 64fps；修复前约 35–45fps 且周期性卡顿），性能面板正常显示、关闭/重开编辑器后空态与有上下文内容均正确刷新且不再拖慢主窗口；外部 `WM_NULL` ping 0–16ms；最小化实例 `openFast` 约 0.3s 完成且无 30s 超时。
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增同节记录。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-18：修复最小化后从任务栏恢复窗口时渲染停止（WPF/ProGPU）

- 问题：主窗口通过标题栏最小化（WPF `Window.WindowState=Minimized`）后，经任务栏或 Win32 `ShowWindow(SW_RESTORE)` 恢复；GLFW 原生窗口已恢复，但 WPF/`ProGpuWpfWindowHost` 仍缓存 `WindowState=Minimized`，`ShouldPumpNativeRender()` 持续返回 false、换帧停止，恢复后的画布保持黑屏。
- 修复：`OngekiFumenEditor/Utils/LibreWpfPortableHostBootstrap.cs` 的 `BoundedDispatcherFlushBridge` 订阅宿主 `SilkWindow`（`Silk.NET.Windowing.IWindow`）的 `StateChanged` 事件；原生状态恢复为 `Normal`/`Maximized` 且 WPF 或宿主仍为 `Minimized` 时，在 Dispatcher 上同步 WPF `WindowState`（触发 `SetWindowState` → `RequestRenderAndWakeNativeLoop`），必要时直接调用 `host.SetWindowState`；释放时取消订阅。未改动 `Dependences/LibreWPF`/`Dependences/ProGPU` 子模块。
- 验证：`dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug --no-restore` 0 error；Debug 实例打开 `fixture.nyagekiProj` 后，脚本最小化 WPF `WindowState`（host=Minimized，frames=2），原生 `SW_RESTORE` 后 WPF/host 均恢复 Normal，宿主 `PresentedFrameCount` 396→450→504（0.8s 采样，约 67fps），`SkippedFrameCount=0`。
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增同节记录。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-18：修复拉伸窗口后最小化/恢复时尺寸回退（WPF/ProGPU）

- 现象：拖动调整主窗口尺寸（如拉伸到 1000x1032）后最小化并从任务栏或 Alt+Tab 恢复，窗口回退到 Gemini 默认 1000x800。
- 根因：LibreWPF 便携模式的原生 resize 只更新 PresentationSource 与 `ActualWidth/ActualHeight`，不经过 HwndSource 的 `WM_SIZE` 路径；`MainWindowView` 的 `Width/Height` TwoWay 绑定到 `MainWindowViewModel`（默认 1000x800）停留旧值，最小化恢复时 WPF 重新按旧 DP 应用客户端尺寸。
- 修复：`OngekiFumenEditor/Utils/LibreWpfPortableHostBootstrap.cs` 的 `BoundedDispatcherFlushBridge` 每个宿主 tick 执行 `SynchronizeWpfOuterSizeFromNative()`：WPF/宿主/原生状态均为 `Normal` 且可见时，待 `ActualWidth/ActualHeight` 连续两 tick 稳定后把偏差 >0.5 的 WPF `Width/Height` 同步为实际外框（TwoWay 绑定回写 VM）；若同步使宿主客户区尺寸变化则用原 `host.Width/Height` 恢复。
- 验证：`dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug --no-restore` 0 error；实例打开 `fixture.nyagekiProj`，原生调整到 1000x1032 与 1200x900 后 WPF/VM/宿主尺寸一致；标题栏最小化→原生恢复后保持 1200x900，状态 `Normal`，`PresentedFrameCount` 4675→4729 增长。
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增同节记录。
- Avalonia：本次未移植，不改变现有同步点 `8b2940785`。

## 2026-12-19：ProGPU/LibreWPF 五项性能与架构优化及回归基准验证（WPF/Gemini）

- 离屏渲染与波形图块（`ProGPUOffscreenRenderLane` / `ProGPUOffscreenRenderContext` / `ProGPUImage` / `AudioPlayerToolViewerViewModel.WaveformBlocks`）：`ReleaseTarget` 改为单向异步投递消除 UI 线程阻塞；离屏通道优先借用活动窗口宿主 `WgpuContext` 直接产出零回读 GPU 纹理 `ProGPUImage`（按需惰性 `ReadPixels`），无宿主时按 `(width,height)` 池化复用回读目标纹理；`WaveformBlocks` 复用同尺寸离屏上下文与顶点缓冲；`ProGPUImage` 立即释放高斯模糊中间纹理、量化 `sigma` 并限制缓存上限、清扫已释放 `WgpuContext`；`ProGPURenderManagerImpl.Term()` 补齐终止标志防止退出后重建后台线程。
- 文本测量与绘制（`ProGPUStringDrawing`）：修正默认回退字体家族拼写 `"consola"` → `"Consolas"`，移除每次 `MeasureString`/`Draw` 前对系统全量字体的线性扫描与 `.ToLower()` 字符串分配，监听 `ProgramSetting` 缓存字体与抗锯齿配置并使用无锁并发字典缓存字体解析、字形边界与画刷。
- 命令列表回放（`ProGPUDrawCommandListReplay` / `ProGPURenderControl`）：按控件与离屏通道复用 `ProGPUDrawCommandListReplay` 实例及内部缓冲/画刷/画笔缓存；`BuildLineSegments` 过滤全透明桥接段；非虚线实线走零分配 `DrawLine`/`DrawPolyline`（直接写入 `SceneDrawingContext.PointBuffer`）；多段渐变折线（≥64 段）走 16 位索引抗锯齿 `VertexMesh2D` 单次提交；`DrawBeam` 消除每帧单元素 `TexturePatch[]` 分配。
- 宿主循环与窗口句柄去反射（`LibreWpfPortableHostBootstrap` / Gemini `PortableWindow`）：`BoundedDispatcherFlushBridge` 与窗口选项属性改为构造期缓存强类型 `Delegate` / 编译表达式树，`SilkWindow.IsEventDriven` 改为接口直调；`PortableWindow.GetHandle()` 优先返回 `subclassedHandle` 并静态编译访问链委托。
- 启动期 MEF 扫描与 `.nyageki` 后台解析（Gemini `AppBootstrapper` / `DefaultNyagekiFumenParser`）：MEF 目录扫描前使用 `PEReader`/`MetadataReader` 过滤无元数据原生库、资源卫星库与不引用 `System.ComponentModel.Composition`/`Gemini`/宿主程序集的非插件库，避免父工作目录递归误扫；`.nyageki` 解析移入 `Task.Run` 线程池配合 `SuppressUIThreadMarshaling()`，消除同步 `StreamReader` 命中对 UI 线程的阻塞。
- 实测性能与回归验证（专项套件 `tests/progpu-perf-optimization-check/` 26/26 通过）：竞争态离屏 `Dispose()` 耗时 `8.017 ms → 0.002 ms`；20 块 `2050x320` 波形离屏耗时 `55.24 ms → 29.72 ms`（无头池化 `42.59 ms`）、分配 `63.24 MB → 17.6 KB`（共享设备零回读图块与无头图块逐像素 0 差异）；默认 `MeasureString` 耗时 `25614.8 ns → 2341.6 ns`（自定义字体稳态 `251.0 ns`）、分配 `18408.9 B/op → 0 B/op`；`1280x720` 标准帧合成命令 `648 → 449`、CPU 回放 `876.4 us → 371.3 us`、每帧分配 `1.23 MB → 44.2 KB`、与基线逐像素 0 差异（`diffPx=0, maxDelta=0`）；800 段渐变帧合成命令 `800 → 1`、分配 `404.9 KB → 182.6 KB`（像素差异 `0.0020%`）；宿主 `RenderWakeup` 分配 `104 B/op → 0 B/op`，`PortableWindow.GetHandle` `448.8 ns (72 B/op) → 2.1 ns (0 B/op)`；启动 MEF 扫描 `3603.83 ms (23 异常) → 185.01 ms (0 异常)`（516 个部件一致，动态生成子目录第三方插件验证可发现）；621 KB `.nyageki` 解析期间 UI 线程最大停顿 `386.30 ms → 6.47 ms`。`OngekiFumenEditor.sln` Release、主项目 Debug、`Benchmark` Release 均 0 error；`bullet-placement --rendering-only`、`grid-placement` 262/262、`soflan-group-tree` 290/290、`hit-ranges`、`sixlabors-removal` 47/47 全部通过；后台最小化真实 Release 实例 MCP `openProject(fixture.nyagekiProj)` 耗时 `814 ms`，日志 0 错误/异常。
- 文档：`OngekiFumenEditor/docs/librewpf-progpu-port-2026-12-15.md` 新增同节记录。
- Avalonia：本次仅修改 WPF 树与 `Dependences/gemini` 子模块，Avalonia 树未处理（其渲染/宿主/解析器结构独立），不改变现有同步点 `8b2940785`。

## 2026-12-19：`PortableWindowPlacementStore` 改为 `Gemini.Properties.Settings` 配置读写（WPF/Gemini）

- 背景：`Dependences/gemini` 子模块中的 `PortableWindowPlacementStore` 原先单独在 `%LOCALAPPDATA%\OngekiFumenEditor\portable-window-placements.txt` 读写独立文本文件，既反向硬编码了宿主应用名，也与 `Gemini` 自身的 `ApplicationSettingsBase` 配置体系割裂。
- 改造：参照 `Gemini` 对 `LanguageCode` / `MainWindowRect*` 的配置读写方式，在 `Gemini/Properties/Settings.settings`、`Settings.Designer.cs`、`app.config` 新增用户作用域字符串配置项 `PortableWindowPlacements`，将 `PortableWindowPlacementStore` 改为直接通过 `Settings.Default.PortableWindowPlacements` 与 `Settings.Default.Save()` 读写窗口位置（变更对比去重，外部配置重载自动刷新内存缓存），彻底移除独立 `.txt` 文件与 `LocalApplicationData` 硬编码路径。在 `OngekiFumenEditor` 中由既有 `ApplicationSettingsBaseInjector` 自动注入 `OverlayJsonSettingsProvider`，窗口位置统一落盘到便携 `config.json` 的 `Gemini.Properties.Settings.PortableWindowPlacements` 节点，宿主无需额外胶水代码。
- 验证：`OngekiFumenEditor.sln` Release 构建 0 error；`tests/progpu-perf-optimization-check` 验证 `PortableWindowPlacements` 属性注册、`OverlayJsonSettingsProvider` 注入、`config.json` 落盘一致性、特殊字符键名往返与外部修改自动失效缓存，全套断言通过。
- Avalonia：Avalonia 树不使用 `Gemini` / `PortableWindow`，本次未修改 `Avalonia/` 业务代码，不改变现有同步点 `8b2940785`。

## 2026-12-19：全分支（`libreWPF` vs `master`）架构审查、代码优雅化重构与前后性能验证（WPF/Gemini）

- 并发与生命周期缺陷修复：`ProGPUOffscreenRenderContext` 的 `OnRequestFinished` 纳入 `stateGate` 同步锁，修复复用离屏上下文时非原子 `pending++` 与跨线程 `Interlocked.Decrement`/`idle.Set()` 竞态导致的 `Dispose()` 永久死锁或提前释放隐患，并在 `Dispose()` 中释放 `ManualResetEventSlim`；`LibreWpfPortableHostBootstrap` 在宿主关闭时立即解除 `SilkWindow.StateChanged` 订阅，消除弹窗关闭后的委托引用滞留。
- 渲染核心层解耦与架构收敛（`Kernel/Graphics/ProGPU`）：移除 `ProGPUDrawCommandListReplay` 对上层业务模块 `Modules.FumenVisualEditor.Graphics.Drawing.DrawingTargetContext` 的反向依赖，删除无用的 OpenGL 遗留适配器 `ProGPUOffscreenReplayContextAdapter`，回放与文本绘制仅接收 `IPerfomenceMonitor`；将双缓冲槽位直接内聚进 `ProGPURenderContext`（移除 `ProGPURenderManagerImpl` 的 `contextSlots` 字典及裸 `Exception` 抛错，为 `cachedRenderControlMap` 补齐线程同步）；预计算视口矩阵并脏标记缓存 `BaseTransform`，按帧池化任意长度 `TexturePatch[]`；修正 `ProGPUStringDrawing.Draw` 在同时开启 `Underline | Strike` 时因 `if/else` 漏绘删除线的缺陷并缓存装饰画笔。
- 控件与宿主热路径优化（`ProGPURenderControl` / `LibreWpfPortableHostBootstrap`）：将每帧 3 次分配新列表/数组并向上遍历 WPF 视觉树的弱引用控件查询改为写时复制弱引用快照 + `PresentationSource` 变更失效的 O(1) 宿主缓存；复用 `ProGPUCanvasTextureLease` 消除每帧租约对象分配；修正非整数 DPI 缩放下逻辑尺寸截断与物理像素四舍五入；静态缓存次级窗口打开时的宿主激活反射元数据。
- `PortableWindow` 完善与全仓 XAML 规范统一：为 `Gemini` `PortableWindow` 全部 Win32 P/Invoke 补齐 `OperatingSystem.IsWindows()` 跨平台守卫；模板补齐 `NonActiveWindowTitleBrush` 绑定（`SplashScreenView` 同步声明透明失焦标题栏）、`Icon == null` 自动折叠空白图标占位、`ResizeMode.CanMinimize` 禁用最大化按钮，并清理 `SettingsView.xaml.cs` 双重 BOM；将主仓库 25 个 `.xaml` 与 `Gemini` 2 个 `.xaml` 中机械替换遗留的 `xmlns:mah` / `xmlns:mahapps` 统一收敛为项目标准 `xmlns:gemini="http://schemas.timjones.io/gemini"` / `xmlns:controls`，移除 `Vector2ExtensionMethod` 与 `OngekiFumenEditor.csproj` 中的冗余遗留代码。
- `Gemini.AppBootstrapper` 零魔法字符串 MEF 发现：移除 `ShouldInspectDllForMef` 中硬编码的 DLL 前缀/文件名/路径黑名单（`"Presentation"`、`"ProGPU."`、`"Silk.NET."`、`"Vortice"`、`".resources.dll"`、`"runtimes"`、`"System.ComponentModel.Composition"`、`"Gemini"`），改为纯 ECMA-335 PE 元数据判定与依赖闭包传播——用 `!peReader.HasMetadata` 排除原生库，用 `!assemblyDef.Culture.IsNil`（ECMA-335 II.22.2）排除多语言卫星程序集，并以 `typeof(ExportAttribute).Assembly`、`typeof(AppBootstrapper).Assembly`、`SelectAssemblies()` 与 `AssemblySource.Instance` 为运行时类型锚点，在 `MetadataReader.AssemblyReferences` 上做不动点可达闭包传播（同时支持直接 `[Export]` 插件与跨中间 SDK 且不限制文件枚举顺序的多跳 `[InheritedExport]` 插件）；`PopulateAssemblySourceUsingAssemblyCatalog` 精简为单次 `Parts.Any()` 判断并及时释放临时 `AssemblyCatalog`。
- 验证与前后性能对比：`OngekiFumenEditor.sln` Release 与主项目 Debug 均 0 error；`tests/progpu-perf-optimization-check` **50/50** 通过（含零魔法字符串静态校验、直接 `[Export]` 与二跳 `[InheritedExport]` 动态插件发现、卫星/无关库零加载校验、21 个无参 `PortableWindow` 派生视图编译态 BAML 全量实例化、模块零反向依赖、16 并发×4 轮离屏上下文复用释放压测、`Underline|Strike` 像素验证）；启动期 MEF 扫描稳态 `208.69 ms`（构建后首启 `281.22 ms`，较初始基线 `3603.83 ms` 提速约 13–17×，首机异常 `23 → 0`，516 个部件完全一致）；`HasActiveRenderControls` 由重构前 `439.9 ns (128 B/op)` 降至 `39.8–41.0 ns (0 B/op)`（提速约 11×），`1280x720` 标准帧 CPU 回放耗时由 `413.5 us/f` 进一步降至 `318.7 us/f`、每帧分配由 `44,192 B/f` 降至 `18,080 B/f`（较初始基线 `876.4 us / 1.23 MB` 累计提速 2.75×、分配降低 98.5%），且与基线逐像素 **0 差异**（`diffPx=0, maxDelta=0`）；既有回归 `bullet-placement --rendering-only`、`grid-placement` 262/262、`soflan-group-tree` 290/290、`hit-ranges`、`sixlabors-removal` 47/47 全部通过。
- Avalonia：本次仅修改 WPF 树与 `Dependences/gemini` 子模块，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-19：全分支 30 项 Bug 深度审查修复与专项回归验证（WPF/Gemini/构建脚本）

- ProGPU 线程安全、离屏与图像缓存修复（`ProGPUOffscreenRenderLane` / `ProGPUOffscreenRenderContext` / `ProGPUImage` / `ProGPURenderManagerImpl` / `ProGPURenderContext`）：为所有跨线程共享 `WgpuContext` 访问（`PresentCommands`、`RenderCore`、`ProGPUImage` 纹理上传/高亮/`ReadPixels` 与资源释放）统一按 `RenderLock → ProGPUImage.gate` 锁序加锁并在借用设备丢失时自动回退无头渲染、队列空闲时及时释放已关闭共享设备；`ProGPUOffscreenRenderContext.Dispose()` 重入 `stateGate` 后再释放 `ManualResetEventSlim`，并在 `Finish()`/`Loop()` 补齐异常保护防止杀掉离屏线程；无头池化目标在 `CleanColor == null` 时清零避免残留上一上下文脏像素；`ProGPUImage` 改按 `WgpuDeviceIdentity` 缓存消除次级窗口重复上传与上下文泄漏，高亮缓存改真 LRU + 帧后延迟淘汰 + 着色器失败节流，修正 `HighlightShader` 预乘 RGB 平方偏暗问题（升级 `HighlightShaderKey` 为 `v2`）；`RemoveRenderContext` 改为先 `StopRendering()` 再清理槽位。
- ProGPU 绘制、控件与基类缺陷修复（`ProGPUStringDrawing` / `ProGPUDrawCommandListReplay` / `ProGPURenderControl` / `CommonDrawingBase`）：修正 `ProGPUStringDrawing.Draw` 重复累加 `Font.Ascender` 导致的整体下偏与 OpenType `UnderlinePosition` 符号反转导致的下划线画在基线上方问题，补齐多行 `\n` 度量；`DrawGradientRun` 将 `LinearGradientBrush` 端点变换到屏幕像素空间；`DrawBeam` 补齐 `RenderScaleX/Y` HiDPI 缩放与 `TextureWrapT.Repeat` 平铺及 `NaN` 防护；`BaseTransform` 接入 `currentProjectionMatrix`，移除纹理空间高亮 `sigma` 重复乘以 `MaxAxisScale` 并为 `DrawTextures`/`BuildLineSegments` 补齐 `NaN`/`Infinity` 守卫；`ProGPUCanvasTextureLease` 改为引用计数防提前释放、`MatchesHost` 浮窗切宿主后不再回退旧 `boundHost`、`LimitFPS > 0` 缩放时强制首帧渲染；修正 `CommonDrawingBase` 的 `PopOverrideModelMatrix` 与 `PopOverrideProjectionMatrix` 栈底守卫写反缺陷。
- 波形面板与便携宿主桥接修复（`AudioPlayerToolViewerViewModel.WaveformBlocks` / `.WaveformDrawing` / `LibreWpfPortableHostBootstrap`）：全锁同步 `waveformBlockGeneration` / `waveformBlocksDisposed` / `blockRenderInFlight` / `waveformBlocks` 消除后台重采样与离屏烘焙竞态及显存泄漏，补齐 `DrawCommandList` 异常归还、`SuspendWaveformRuntime()` 即时冲刷待释放纹理并异步释放离屏上下文，及 `Render()` 非正视口守卫；`BoundedDispatcherFlushBridge` 双向同步 `Normal`/`Minimized`/`Maximized` 三态、关窗时完全解绑宿主与 `SilkWindow` 事件、并以 `SetCurrentValue` 同步外框尺寸避免覆盖 OneWay 绑定。
- `Gemini` `PortableWindow`、`AppBootstrapper` 与源码构建/发布脚本修复：`PortableWindow` 在 `WM_NCCALCSIZE` 处理最大化工作区钳制消除四边裁切、在 `WM_NCDESTROY` 自卸载子类钩子、统一 ProGPU 便携宿主 HiDPI `Left/Top` 物理像素与 DIP 单位消除开关漂移、增加活动显示器工作区钳制防断屏落到屏外、保护最大化/最小化保存尺寸与状态、`ToggleMaximizeRestore` 与系统菜单同步 `Show*Button`/`IsCloseButtonEnabled` 权限、顶边缩放热区避让标题栏按钮、`GetHandle()` 按实例回退 `WindowInteropHelper`；`PortableWindowPlacementStore.Save()` 写盘失败回滚缓存支持重试；`Generic.xaml` 恢复原生 WPF `ResizeBorderThickness="6"` 并仅在图标与按钮上置 `IsHitTestVisibleInChrome="True"`；`AppBootstrapper.IsAncestorDirectory` 修复盘符根目录（如 `C:\`）导致的全盘递归扫描、按目录深度优先加载顶层程序集、移除 `GetInstance` 的 `while(true)` 死循环并为 `OnExit` 补齐空容器与合法矩形校验；修复 `scripts/build-librewpf-source.ps1` 误检 `ProGPU.Wpf.csproj` 导致每次重建联接的问题，并在 `scripts/LibreWpfSourceDependencies.props` 增加 `IncludeLibreWpfSourceAssetsInPublish` 目标将 `DirectWriteForwarder.dll`、`LibreWPF.FluentSymbols.ttf` 与原生运行时 DLL 纳入 `ResolvedFileToPublish`。
- 验证：`OngekiFumenEditor.sln` Release 与主项目 Debug 均 0 error；`tests/progpu-perf-optimization-check` **80/80** 断言全通过（含全部 30 项 Bug 专项回归与并发/故障回退压测，标准帧 CPU 回放 `146.6 us/f`，共享 20 块波形 `35.17 ms / 18.4 KB`）；实测 `dotnet publish` 产出全部 7 项必需原生/混合/字体资产无冲突；既有回归 `bullet-placement --rendering-only`、`grid-placement` 262/262、`soflan-group-tree` 290/290、`hit-ranges`、`sixlabors-removal` 47/47 全部通过。
- Avalonia：本次仅修改 WPF 树、`Dependences/gemini` 子模块与 `scripts/`，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-21：双视图（谱面编辑器 + AudioPlayer）帧率断崖与抖动根因优化（LibreWPF / ProGPU / WPF 宿主桥接）

- LibreWPF（`Dependences/LibreWPF`）：`UIElement`/`Visual`/`DpiUtil` 改用写时发布、读时无锁 `volatile DpiScale[] DpiScaleSnapshot` 消除 `Visual.GetDpi()` 全局锁竞争，`FrameworkElement.GetLayoutClip` 延迟至 `NeedsClipBounds || ClipToBounds` 且开启 `UseLayoutRounding` 时再查 DPI；新增 `IPortableVisualTreeVersionSource` 接口并由 `Visual` 实现（覆盖全部 Visual/UIElement/VisualCollection/RenderData 变更汇聚点），`WpfVisualInvalidationTracker` 在全树支持该接口且版本未变时 O(1) 跳过遍历（非 `Visual` Mock 自动回退全量遍历），同时在 `CaptureObjectVisualStateAndChildren` 与 `SubscribeObject` 复用预采集快照；`ProGpuWpfDrawingFrame` 改用 `EnsureSceneRootChildren` 仅在子节点变化时更新，避免每帧无条件破坏 `SceneCache`；`ProGpuWpfCompositionTarget.ResetRetainedDrawingVisualBranch` 补齐 `visual.Invalidate()`；`ProGpuWpfWindowHost.RunPortableNativeLoop` 在活跃渲染且本轮已呈递帧时跳过 `Thread.Sleep(1 ms)`，消除 Windows `15.625 ms` 系统时钟粒度导致的过睡与帧率剧烈抖动（未呈递与空闲状态仍保留休眠防忙等）。
- ProGPU（`Dependences/ProGPU`）：`Pen.WithThickness` 与 `Compositor` 的 `CreatePenWithThickness`/`TransformCommandPenBrush` 复用不可变 `_dashArray` 消除每帧拷贝分配；`ContainerVisual.ClearChildren()` 空容器不触发脏标记；`Compositor` 追踪 `_compiledSceneTextures` 生命周期与 `_compiledRenderBundleBindGroups` 保活（防跨 60 帧 BindGroup 驱逐），增加空裁剪矩形子树剪枝；将单一无裁剪 `RenderBundle` 升级为按有效像素 Scissor 分段的 `_compiledRenderBundleSegments`，让带 `ScrollViewer`/AvalonDock 裁剪的主窗口 100% 命中预烘焙 `RenderBundle`，并为回退路径补齐 `ScissorRect`/`VertexBuffer`/`IndexBuffer`/`Texture Pipeline`/`BindGroup` 状态去重。
- WPF 宿主桥接（`OngekiFumenEditor/Utils/LibreWpfPortableHostBootstrap.cs`）：`SynchronizeWpfOuterSizeFromNative` 改为 `Resize`/`SizeChanged`/`StateChanged` 事件驱动，`PumpOtherVisibleHosts` 对无待渲染任务的空闲次级窗口按 ~60 Hz 节流避免重复触发 GLFW 手柄轮询。
- 验证与实测性能：`ProGPU.HitQuery.ContractTests` 120/120、`tests/progpu-perf-optimization-check --verify` 80/80、新增 `verify-librewpf-progpu` 69/69（含 4 线程 145K+ 无锁 DPI 并发压测、跨 110 帧 `SceneCache`/`RenderBundle` 实时纹理更新与驱逐、多 `ClipRect` 分段 `RenderBundle` 与回退路径逐字节 0 差异像素校验、18 项 Visual 树变更全矩阵与 Mock 回退）全部通过；`bench-librewpf` 双视图静态场景由 `126.1 FPS (7.93 ms/f, BundleHit=0/120, Alloc=738.5 KB/f)` 提升至 `556.5 FPS (1.80 ms/f, BundleHit=120/120, Alloc=57.6 KB/f)`（4.41×），播放滚动场景由 `175.3 FPS` 提升至 `423.4 FPS`（2.42×）；真实 Release 编辑器 5 秒 `dotnet-trace` 显示 `RunPortableNativeLoop -> Thread.Sleep` 与 `Host.RenderSceneCore` 瓶颈显著消除，有效双画布渲染吞吐大幅提升。
- Avalonia：本次仅修改 `Dependences/LibreWPF`、`Dependences/ProGPU` 与 WPF 侧 `LibreWpfPortableHostBootstrap.cs`，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-21：播放期掉帧根因定位与优化（LibreWPF 订阅选择性刷新 + 播放期 WPF 绑定合帧）

- 诊断方法：新增全后台静音离屏循环播放压测模式 `tests/progpu-perf-optimization-check profile-playback`（`Left=-2600, ShowActivated=false, ShowInTaskbar=false`, `MusicVolume=0, SoundVolume=0`），驱动真实 `20993_04.nyageki`、`DefaultMusicPlayer_new`、`DefaultFumenSoundPlayer`、`FumenVisualEditorViewModel`（含真实 `ScrollBar` 绑定）与 `AudioPlayerToolViewerViewModel`（含真实 `Slider` 绑定与 `OnEditorRenderTick`），分别采集编辑器渲染、音频波形渲染、宿主帧间隔、GC 与缓存命中。实测确认编辑器渲染（`Avg 0.22 ms`）与音频渲染（`Avg 0.12 ms`）本身均不掉帧，真正掉帧源于两条连锁瓶颈：① 播放期间 `OnEditorRenderTick → Process` 每帧通知 `SliderValue` 与 `ReverseVerticalScrollValue`/`ReverseScrollViewerVerticalOffset`（叠加 `OnEditorRender` 每帧重复触发 `RectInDesignMode` 通知），导致 WPF 控件每帧失效整窗 `SceneCache`/`RenderBundle`（命中率 0%）；② `WpfVisualInvalidationTracker` 在任意视觉属性变化时都无条件全量卸载并重建整窗所有事件订阅与快照字典，造成每帧 `862 KB` 内存分配与高频 Gen0 GC 停顿（P99 `17.80 ms`、Max `32.21 ms`）。
- LibreWPF 优化（`Dependences/LibreWPF/src/ProGPU.Wpf/Composition/Mil/WpfVisualInvalidationTracker.cs`）：`VisualStateSnapshot` 纳入 `DrawingContentReference` 并复用预采集 `TryGetPortableDrawingContent`；维护 `_subscribedSources` 集合并引入 `HasSameDependencyReferences` 与 `CanSkipRefreshForDrawingContentChange`，仅在子节点增删、非绘制依赖引用变更或新 `RenderData` 引入未订阅依赖资源时才触发全量 `RefreshSubscriptions()`；纯值属性变更（`VisualOffset`、`Opacity`、`RenderSize`、`Visibility` 及复用已订阅画刷的 `RenderData` 替换）改为就地增量更新 `_visualStateSnapshots` 并推进 `_lastVisualTreeVersion`。
- WPF 侧播放绑定优化（`AudioPlayerToolViewerViewModel.cs`、`FumenVisualEditorViewModel.ScrollViewer.cs`、`FumenVisualEditorViewModel.Drawing.cs`）：新增 `ScrollToForPlayback(time/tGrid, notifyScrollBar)` 与 `FlushScrollBarNotification()`，播放时每帧仍全速更新 `CurrentPlayTime` 与 `scrollViewerVerticalOffset` 以保证谱面与音频画布满帧平滑渲染，而 `SliderValue` 与 `ScrollBar` 的 WPF 绑定通知合并为 ~15 Hz（`66 ms`）节流更新并在暂停/停止/切编辑器时立即冲刷；移除 `RectInDesignMode` 属性 setter 重复通知，渲染热路径直接写入 backing field `rectInDesignMode`。
- 验证与前后性能对比：`verify-librewpf-progpu` 81/81（新增 `WpfVisualInvalidationTracker` 选择性订阅刷新与新未冻结画刷/Clip/子节点增删全覆盖校验）、`--verify` 84/84（新增 `ScrollToForPlayback` 延迟通知与 `FlushScrollBarNotification` 单次冲刷校验）全部通过；10 秒静音离屏循环播放（含 2 次循环回跳，6239 帧）实测：播放帧率 `180.5 → 623.9 FPS`（3.46×），平均帧时 `5.54 → 1.60 ms`，P99 `17.80 → 10.76 ms`，`>16.7ms` 占比 `1.1% → 0.2%`（与静态暂停基线 0.2% 一致），`SceneCache`/`RenderBundle` 命中率 `0% → 97.6%`，每帧分配 `862.0 → 65.4 KB/f`（-92.4%），Gen0 GC 频率 `9.6/s → 2.5/s`；编辑器渲染 `Avg 0.13 ms / P99 0.29 ms`、音频波形渲染 `Avg 0.10 ms / P99 0.21 ms / Max 1.79 ms`。
- Avalonia：本次仅修改 `Dependences/LibreWPF` 与 WPF 侧播放绑定代码，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-21：初次打开菜单栏下拉列表延迟根因修复（ProGPU / LibreWPF 离屏特效与阴影管线后台预热）

- 根因：静默离屏剖析（`tests/progpu-perf-optimization-check profile-menu` + `dotnet-trace` + `PROGPU_BACKEND_DIAGNOSTICS=1`）定位到 Gemini VS2013 主题为菜单 `Popup` 挂载了 `StandardDropShadow`（`DropShadowEffect`）；主窗口直绘 MSAA 4x 交换链从未编译离屏 `SampleCount=1` 管线与阴影模糊计算着色器，导致首次打开菜单栏时 UI 线程被 7 条冷 DX12/DXC PSO 编译同步阻塞约 `1,294 ms`（`Vector_Offscreen` `698.6 ms`、`SolidRect_Offscreen` `132.6 ms`、`Text_Offscreen` `60.8 ms`、`ShadowBlurH/V` `31.2 ms`、`Texture` / `Texture_Offscreen` `371.0 ms`）。
- ProGPU（`Dependences/ProGPU/src/ProGPU.Compute/ComputeAccelerator.cs`、`Dependences/ProGPU/src/ProGPU.Scene/Compositor.cs`）：新增 `ComputeAccelerator.PrewarmShadowBlurPipeline` 与 `Compositor.TryPrewarmOffscreenEffectPipelineStep` / `PrewarmOffscreenEffectPipelines`（共 8 步：`Vector_Offscreen`、`SolidRect_Offscreen`、`SolidRounded_Offscreen`、`Text_Offscreen`、`Texture`、`Texture_Offscreen`、`ShadowBlurH`、`ShadowBlurV`），复用运行时管线创建核心以确保 `WgpuRenderPipelineResourceKey` 100% 一致，并由 `Compositor._prewarmPipelineCache` 在设备资源域 `WgpuDeviceResourceDomain` 中保活至 `Compositor.Dispose()`（在 `RenderLock` 内安全释放）。
- LibreWPF（`Dependences/LibreWPF/src/ProGPU.Wpf/ProGpuWpfWindowHost.cs`）：新增 `IsOffscreenEffectPipelineWarmupCompleted` 与 `ScheduleOffscreenEffectPipelineWarmupIfNeeded()`，在非 Popup 主窗口完成首帧呈递（Frame 1）后启动后台线程分步预热（初始等待 50 ms，每编译 1 条管线让出 5 ms 避免长时间独占 `RenderLock`），并在 `DisposeTarget()` 重置状态以兼容设备丢失恢复；保留 `DropShadowEffect` 原生阴影外观不妥协。
- 验证与前后性能对比：`verify-librewpf-progpu` 85/85（新增 `[15/15]` 验证预热命中设备缓存、首帧阴影弹出层 **0 次**冷管线编译、像素正常输出、5 轮并发后台预热 + 立即 `Compositor.Dispose()` 压测零崩溃零死锁）、`--verify` 84/84、`OngekiFumenEditor.csproj -c Debug` 0 error 全部通过；`profile-menu`（`PROGPU_BACKEND_DIAGNOSTICS=1`）实测：8 条离屏/阴影管线全部在首帧后后台完成预热，后续所有纯 WPF 菜单与真实 Gemini 菜单首次展开期间 **0 次** `[PIPELINE]` 冷编译；`PlainMenu1 pass=1` 总耗时 `1277.7 ms → 178.7 ms`（**-86.0%**），其中渲染 `DoRen` `1182.9 ms → 77.7 ms`（**-93.4%**）；`Gemini _File pass=1` 总耗时 `400.6 ms → 250.8 ms`，其中 `DoRen` `236.4 ms → 73.3 ms`（真实程序首次点击菜单不再叠加前 5 条管线，整体从约 `1.4–1.5 s` 降至约 `250 ms` 级别，其余各顶级菜单首开均在 `27–72 ms`）。
- Avalonia：本次仅修改 `Dependences/ProGPU` 与 `Dependences/LibreWPF`，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-21：播放期高帧率下非匀速运动根因修复（主窗 VSync + 硬件 VBlank 相位对齐 + 帧前同步 + 连续相机坐标）

- 根因（`profile-motion` 实测）：`DefaultMusicPlayer_new`（WASAPI）音频时钟本身高度线性（0.5 ms 轮询残差峰峰值 `0.384 ms`）；非匀速感源于四处叠加问题：① 主窗口默认 `VSync=False`（`PresentMode.Immediate`），784 FPS 无节流提交每秒向 DX12 灌入 ~2,350 次 Pass，引发 24 次/秒 `15–17.5 ms` 背压阻塞并与 60 Hz 显示器 VBlank 失步，导致 60 Hz 扫描输出每帧位移在 `0.89–24.55 px` 剧烈波动（`dT` 标准差 `5.96 ms`，`CV=35.7%`）；② `AudioPlayerToolViewerViewModel` 后于 `OnEditorLoop` 订阅 `OnRender`，导致编辑器画面恒定滞后波形 1 帧（`-17.35 ms`）；③ `VSync=True` 下每 `66 ms` WPF 绑定重建引起的 `3.1 ms` `DoRender` 波动推迟下一帧采样时刻（`dT` 在 `13.69–19.64 ms` 摆动）；④ `AudioTime → TGrid → Y` 两次四舍五入到整型 `TGrid.Grid`（低 BPM/高缩放下呈离散台阶）。
- 修复（仅 WPF 树）：
  - [LibreWpfPortableHostBootstrap.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Utils/LibreWpfPortableHostBootstrap.cs)：主窗口默认启用 `options.VSync = true`（`PresentMode.Fifo`，支持 `ONGEKI_PROGPU_DISABLE_VSYNC=1` 覆盖）；当主窗口已有存活宿主时，次级浮窗/对话框保持 `VSync=false` 避免在主循环泵送中双重等待 VBlank 导致 60→30 FPS 降帧。
  - [PlaybackFrameClock.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Kernel/Audio/PlaybackFrameClock.cs) & [ProGPURenderControl.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Kernel/Graphics/ProGPU/ProGPURenderControl.cs)：新增 `PlaybackFrameClock`，经 Windows `DwmGetCompositionTimingInfo`（292 字节 `Pack=1` 结构体）将播放音频时间就近对齐至硬件 VBlank 相位网格（±半周期死区防跨界跳变、零平均延迟偏移、保持单调性、自动识别 Seek/变速/曲末钳制），并按宿主 `PresentedFrameCount` 共享单帧快照使编辑器与波形时间差归零。
  - [FumenVisualEditorViewModel.Drawing.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Modules/FumenVisualEditor/ViewModels/FumenVisualEditorViewModel.Drawing.cs) & [AudioPlayerToolViewerViewModel.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Modules/AudioPlayerToolViewer/ViewModels/AudioPlayerToolViewerViewModel.cs) / [AudioPlayerToolViewerViewModel.WaveformDrawing.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Modules/AudioPlayerToolViewer/ViewModels/AudioPlayerToolViewerViewModel.WaveformDrawing.cs)：新增 `OnBeforeEditorRender` 事件在 `OnEditorLoop` 渲染前推进当帧时间并直接传入 `TimeSpan` 消除 `TGrid` 往返与 1 帧滞后。
  - [TGridCalculator.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Modules/FumenVisualEditor/TGridCalculator.cs) & [FumenVisualEditorViewModel.ScrollViewer.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Modules/FumenVisualEditor/ViewModels/FumenVisualEditorViewModel.ScrollViewer.cs)：新增连续浮点 `ConvertAudioTimeToTGridUnit`，`OnEditorRender` 相机 `curY` 与 `ConvertAudioTimeToY_DesignMode`/`PreviewMode` 全面消除整型 `Grid` 量化台阶。
- 验证与实测丝滑度/性能：`verify-librewpf-progpu` 85/85、`--verify` 92/92（含 DWM VBlank 结构体、相位去抖 `<0.0002 ms`、Seek/变速/单调性/曲末钳制、60 BPM 多段变速连续坐标误差 `0.00E+00`、主/次窗 VSync 策略专项校验）、`grid-placement` 262/262、`soflan-group-tree` 290/290、`hit-ranges`、`bullet-placement --rendering-only` 与 Debug 构建（0 error）全部通过；`profile-motion` 实测 60 Hz 帧间推进 `dT/Frame` 从 `1.19–32.74 ms (StdDev 5.96 ms, CV 35.7%)` 改善至 **`16.62–16.98 ms (StdDev 0.03 ms, CV 0.2%)`**，双画布时间差从 `-17.35 ms` 降至 **`+0.00 ms`**，开启次级浮窗时主窗稳守 **`60.0 FPS (StdDev 0.01 ms, CV 0.1%)`**；`profile-playback` 5 秒循环播放 `60.0 FPS`、`>33.3 ms` 丢帧 `0`、Gen0 GC `1.0/s`、单帧 CPU/GPU 有效负载仅 `~3.1 ms`（81% 余量）。
- 后续实机抽搐排查与 PLL 升级（`profile-twitch`，真实 `Synthesis.` 谱面 + `host.DoEvents()` + 双向 `ScrollBar` + `WaveformBlocks` + `FumenSoundPlayer` 8 秒实测）：定位到原 `PlaybackFrameClock` 无状态 `Math.Round` 在 `phase = 8.33 ms` 存在硬跳变悬崖——真实主窗 `SceneMiss` 或 DXGI 双缓冲成对呈递将采样相位推过 `8.33 ms` 时会触发 `33.35 ms 猛跳 → 0.00 ms 停顿` 抽搐，且 15 Hz `ScrollBar` 通知与 60 Hz `DefaultMusicPlayer_new.OnScheduleCall` 冗余属性广播加剧了全窗重建与调度抖动。现将 `PlaybackFrameClock` 升级为 **VSync 帧步进锁相环（PLL）**（每呈递帧按硬件刷新周期步进、以 `±0.25 ms/帧` 有界软拉回对齐硬件音频时钟、对 22/11 ms `SceneMiss` 对、31/2 ms DXGI 双缓冲对与 5 ms 队列回填突发免疫，同时对 Seek/变速/多帧真卡顿 `≥3.5 VBlanks` 或 `>80 ms` 偏移即时硬重锁），`ScrollBar` 播放通知降至 `250 ms`（4 Hz），`DefaultMusicPlayer`/`DefaultMusicPlayer_new` 定时回调降至 10 Hz 且仅广播 `CurrentTime`。复测 `verify-librewpf-progpu` 85/85、`--verify` 93/93、Debug 构建 0 error；8 秒 `profile-twitch` 实测：`dEd` 跳变（`>2 ms`）`6 → 0`、停顿（`<1 ms`）`4 → 0`、全 481 帧 `dEd` 稳居 **`16.66 – 16.92 ms`（`StdDev = 0.050 ms`, `CV = 0.30%`）**、位移 `dY` 稳居 **`12.49 – 12.69 px`**（`±0.19 px` 亚像素级匀速），`SceneHit` 提升至 `93.1%`（`448/481`）。
- Avalonia：本次仅修改 WPF 树，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-22：谱面首次加载极慢根因修复（LibreWPF 循环可唤醒等待 + `AcbConverter` 后台同步解码 + 加载流水线并行化）

- 根因：真实日志显示首次打开未命中缓存的 `.acb` 谱面（`Lazy Addiction` / `What's up? Pop!`）耗时 **`21.1–22.6 s`**，其中 `AcbConverter.ConvertAcbFileToWavFile` 独占 **`19.36–22.03 s`**（91.6%）。原因由两处缺陷叠加放大约 60 倍：① LibreWPF [ProGpuWpfWindowHost.cs](file:///f:/OngekiFumenEditor/Dependences/LibreWPF/src/ProGPU.Wpf/ProGpuWpfWindowHost.cs) 的 `RunPortableNativeLoop` 在静态模态加载框期间执行不可中断的 `Thread.Sleep(16 ms)`，后台线程向 UI `Dispatcher` 投递续体无法打断该休眠，导致每次跨线程 `await` 白等 ~14–16 ms；② [AcbConverter.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Kernel/Audio/AcbConverter.cs) 在 UI 同步上下文中循环 `await hcaStream.ReadAsync` + `await waveStream.WriteAsync`（每 40 KB 一次往返，一首 28–32 MB 曲目触发 `1,372–1,548` 次 UI 调度），将原本 `~330 ms` 的 HCA 解码拉长至 `~20 s`。此外 `FumenVisualEditorViewModel.Drawing.cs` 在 `OnEditorRender` 之前同步完成 `renderFirstFrameTaskSource`，导致进程首帧着色器编译被计入 Step 6 `CollectingMemory`。
- 修复：
  - LibreWPF（[ProGpuWpfWindowHost.cs](file:///f:/OngekiFumenEditor/Dependences/LibreWPF/src/ProGPU.Wpf/ProGpuWpfWindowHost.cs)）：以 `WaitForPortableNativeLoopTurn` 取代 `Thread.Sleep`——Windows 上使用 `MsgWaitForMultipleObjectsEx` 等待 `AutoResetEvent` 与 `QS_POSTMESSAGE | QS_INPUT`（`MWMO_INPUTAVAILABLE`，排除 `QS_PAINT`/`QS_TIMER` 防忙等），跨平台使用 `AutoResetEvent.WaitOne`，由 `OnDispatcherWorkAvailable` 与后台 `TryRequestNativeLoopWakeup` 即时唤醒，活跃已呈递热路径零锁零改动。
  - WPF 音频与解码（[AcbConverter.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Kernel/Audio/AcbConverter.cs)、[NAudioManager.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Kernel/Audio/NAudioImpl/NAudioManager.cs)、[MethodExtensions.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Kernel/Audio/NAudioImpl/Utils/MethodExtensions.cs)、[DefaultMusicPlayer_new.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Kernel/Audio/NAudioImpl/Music/DefaultMusicPlayer_new.cs)、[DefaultMusicPlayer.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Kernel/Audio/NAudioImpl/Music/DefaultMusicPlayer.cs)）：整段 `.acb`/HCA 解码移入后台 `Task.Run` 同步缓冲读写，补齐 `CancellationToken`、`.tmp` 原子重命名防残缺缓存污染、0 字节损坏缓存自愈与同 key 并发去重；`DefaultMusicPlayer`/`DefaultMusicPlayer_new` 的采样打开与 `ToWaveProvider().ToArray(ct)` 移至后台线程并在 `finally` 归还 `ArrayPool` 缓冲。
  - WPF 加载流水线（[OgkiFumenListBrowserViewModel.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Modules/OgkiFumenListBrowser/ViewModels/OgkiFumenListBrowserViewModel.cs)、[DocumentOpenHelper.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Utils/DocumentOpenHelper.cs)、[FumenVisualEditorViewModel.Drawing.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Modules/FumenVisualEditor/ViewModels/FumenVisualEditorViewModel.Drawing.cs)）：`.ogkr` 解析与音频时长/ACB 解码并行执行；`LoadFumen` 增加 `IsBusy` 防重入守卫；`renderInitializationTaskSource`/`renderFirstFrameTaskSource` 启用 `RunContinuationsAsynchronously` 并在首帧 `OnEditorRender` 完成后再通知就绪。
- 验证与性能对比：
  - `tests/progpu-perf-optimization-check --verify` **105/105** 通过（新增 T6/T7）：`ShowDialog()` 跨线程 `Dispatcher` 唤醒 `50 hops / 2.0 ms`（**`0.04 ms/hop`** vs 旧 `~15 ms/hop`，提速 **~375×**），空闲 325 ms 仅 41 轮（无忙等）；模态框内真实 `music0247.acb` 冷启动解码 `1,261.4 ms`、热解码 4 路并发去重 **`340.7 ms`**（vs 旧 `19,361 ms`，提速 **~57×**），缓存命中 `0.41 ms`，0 字节损坏缓存自愈、`.tmp` 零残留与中途取消均通过。
  - 既有回归与性能零倒退：`verify-librewpf-progpu` **85/85**、`profile-twitch`（8 s 真实播放：60.25 FPS、`SceneHit 93.2%`、`dEd` 跳变 0 / 停顿 0、`CV 0.21%`）、`profile-menu`（后台预热完成、`PlainMenu1 DoRen 71.1 ms`）、`grid-placement` 262/262、`soflan-group-tree` 290/290、`hit-ranges`、`bullet-placement --rendering-only`、Release/Debug 构建均 0 error 通过。
- Avalonia：本次仅修改 `Dependences/LibreWPF` 与 WPF 树，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-22：CI 独立产物实测修复 — `FileLogOutput` 初始化前写日志引发 `UnobservedTaskException` 转储与 CLI 异常弹窗阻塞（WPF）

- 根因：下载并解压 `Build Program(LibreWPF)` SingleFile 产物至干净临时目录测试时发现：`App.ctor` 内的 `ApplicationSettingsBaseInjector` 与 `OverlayJsonSettingsProvider` 会在 `FileLogOutput.Init()` 之前调用 `FileLogOutput.WriteLog`；`FileLogOutput.WriteLog` 立即在后台线程启动 `WritePendingContents`，抛出 `InvalidOperationException("File log output is not initialized.")` 并留作未观察异常，在 GC 终结时触发 `TaskScheduler.UnobservedTaskException` 写入崩溃 minidump，且 `FinishExceptionHandlingAsync` 在非 GUI 模式下试图通过 `Dispatcher.Invoke` 弹出 `ExceptionTermWindow.ShowDialog()` 导致 `OngekiFumenEditor.CommandLine.exe --help` 挂死。
- 修复：
  - [FileLogOutput.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/Utils/Logs/DefaultImpls/FileLogOutput.cs)：`filePath is null` 时 `WriteLog` 仅入队缓存并返回 `Task.CompletedTask`，`WaitForWriteDone` 提前返回；`Init()` 加锁发布 `filePath` 后统一冲刷早期日志；为 fire-and-forget 批次任务标记异常已观察（显式 `await` 调用方仍可观测异常）。
  - [AppBootstrapper.cs](file:///f:/OngekiFumenEditor/OngekiFumenEditor/AppBootstrapper.cs)：`FinishExceptionHandlingAsync` 在 `!IsGUIMode` 时输出到 `Console.Error` 而不弹出 GUI 崩溃窗。
- 验证：本地发布 SingleFile 实测 `OngekiFumenEditor.CommandLine.exe --help` 正常输出完整帮助并零转储退出（`Dumps=0`），`OngekiFumenEditor.exe` 静默启动就绪零异常零转储；并验证 `Build Program(LibreWPF)` CI 产物端到端通过。
- 补充（单文件发布目录收敛，[LibreWpfSourceDependencies.props](file:///f:/OngekiFumenEditor/scripts/LibreWpfSourceDependencies.props)）：新增 `EmbedProGpuDx12PayloadInSingleFile` 目标，在 `_ComputeFilesToBundle` 前清除来自 `ProGPU.Backend.Dx12`（`$(_ProGpuDx12Payload)`）的 11 个原生 DLL/清单/许可文件的 `ExcludeFromSingleFile=true`，使 `Build Program(LibreWPF)` 发布目录与经典 WPF 版一致仅保留 `Resources/`、`OngekiFumenEditor.exe`、`OngekiFumenEditor.CommandLine.exe`（自解压后随 `wgpu_native.dll` 同目录释放，本地与 CI 产物均实测双程序启动正常且 `Dumps=0`）。
- 补充（恢复 `DisableTransitiveFrameworkReferenceDownloads=true` 并消除 `Microsoft.WindowsDesktop.App` 泄漏）：在 [LibreWpfSourceDependencies.props](file:///f:/OngekiFumenEditor/scripts/LibreWpfSourceDependencies.props) 新增 `_RemoveUnusedWindowsFormsTransitiveFrameworkReference` 剔除 `NAudio.WinForms` 泄漏的 `Microsoft.WindowsDesktop.App.WindowsForms`，在 [OngekiFumenEditor.csproj](file:///f:/OngekiFumenEditor/OngekiFumenEditor/OngekiFumenEditor.csproj) 与 [OngekiFumenEditor.CommandLine.csproj](file:///f:/OngekiFumenEditor/OngekiFumenEditor.CommandLine/OngekiFumenEditor.CommandLine.csproj) 显式声明直接框架引用 `<FrameworkReference Include="Microsoft.AspNetCore.App" />`，并移除 [BuildProgramLibreWPF.yml](file:///f:/OngekiFumenEditor/.github/workflows/BuildProgramLibreWPF.yml) 中的 `-p:DisableTransitiveFrameworkReferenceDownloads=false`。本机按 CI 完整步骤模拟发布至系统临时目录实测：`DisableTransitiveFrameworkReferenceDownloads=true`、`runtimeconfig.json` 彻底无 `Microsoft.WindowsDesktop.App`（仅含 `Microsoft.NETCore.App` 与 `Microsoft.AspNetCore.App`）、输出顶层仅 3 项（`Resources/`、`OngekiFumenEditor.exe`、`OngekiFumenEditor.CommandLine.exe`）、运行时 224 个已加载模块中来自 `Microsoft.WindowsDesktop.App` 的模块为 **0**（所有 WPF/ProGPU 程序集均由 LibreWPF 单文件包加载），CLI/GUI 启动正常且 `Dumps=0`。
- Avalonia：本次仅修改 WPF 树，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-24：LibreWPF 跨平台风险审计（仅新增文档，WPF）

- 分支 / 基线：`libreWPF`，审计对象 HEAD `68d8c1b1`；同步点仍为 `8b2940785`，分叉基线 `a00e90ab4`，两者均未变化。
- 内容：按 A/B/C/D 四类审阅 WPF 树及 LibreWPF、ProGPU、Gemini 等依赖的跨平台风险，共 71 条（A 16、B 36、C 15、D 4），每条附代码位置、LibreWPF 侧依据与建议。未修改任何产品代码。
- 审计发现的 Windows 现有问题（审计时均**未修复**；B-32、A-15 已在后续修复，见下文 2026-12-24 与 2026-12-26 两节）：缺 `System.Private.Windows.Core.dll`，右键文本框或拖工具箱对象时进程退出（B-32）；面板浮动崩溃（A-15）；打开脚本后移动鼠标崩溃（A-11）；脚本编辑器输入依赖 WinForms（A-12）。
- 验证：Windows Release 产物在隐藏桌面实跑；Linux（WSL Ubuntu 24.04 + 虚拟显示器）在临时副本中修补后，主窗口、打开工程、滚动、播放正常，命令行 `convert` 与 `acb` 可用。macOS 未实跑。
- 文档：[librewpf-cross-platform-audit-2026-12-23.html](file:///f:/OngekiFumenEditor/OngekiFumenEditor/docs/librewpf-cross-platform-audit-2026-12-23.html)。
- Avalonia：本次未处理，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-24：修复缺少 `System.Private.Windows.Core` 登记导致拖放/右键文本框崩溃（WPF 构建配置，审计 B-32）

- 分支 / 基线：`libreWPF`，HEAD `68d8c1b1`；同步点仍为 `8b2940785`，分叉基线 `a00e90ab4`，两者均未变化。
- 现象：从工具箱拖动对象时进程退出，`FileNotFoundException: System.Private.Windows.Core, Version=10.0.0.0`。
- 根因：源码版 `PresentationCore` 的 `Clipboard`/`DataObject`/`DragDrop` 依赖该程序集，此前由 `Microsoft.WindowsDesktop.App` 间接提供，`68d8c1b1` 移除该引用后无人提供；LibreWPF SDK 仅在 `Package` 模式将其写入 `deps.json`，本项目使用 `LocalArtifacts` 模式。输出目录即使残留该 DLL，未登记也不会被加载。
- 修复：[LibreWpfSourceDependencies.props](file:///f:/OngekiFumenEditor/scripts/LibreWpfSourceDependencies.props) 显式引用 `LibreWPF.Transport` 包内的 `System.Private.Windows.Core.dll`（微软原版，与 `System.Drawing.Common 10.0.11` 包内文件哈希一致），不重新引入 `Microsoft.WindowsDesktop.App`。
- 验证（隐藏桌面实跑）：Debug 构建与 Release 单文件发布版均可将 BPM Change 从工具箱拖入编辑区（BPM 数 2→3），右键工具箱搜索框正常弹出菜单，无新转储；对照组仅从 `deps.json` 去掉该登记，拖动即以相同异常崩溃。
- 未处理：跨窗口拖放（A-04）；剪贴板旧内容（A-02）见下一节；Debug 下 `AppBootstrapper.ProcessException` 的 `throw exception;` 会覆盖原始堆栈。
- Avalonia：本次未处理，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-25：修复非 Windows 平台剪贴板返回旧内容并改用 GLFW 剪贴板（LibreWPF 子模块，审计 A-02）

- 分支 / 基线：主仓库 `libreWPF`（HEAD `68d8c1b1`），子模块 `Dependences/LibreWPF` 分支 `ogkr`（HEAD `7a95fe9a1`）；同步点仍为 `8b2940785`，分叉基线 `a00e90ab4`，两者均未变化。
- 根因：`PortableClipboardService` 只要有缓存对象就直接返回，不再读取系统剪贴板，其他程序复制的新内容永远读不到。
- 修复：
  - `PortableClipboardService`：每次写入后回读系统文本作为基准；读取时系统文本与基准一致则返回内部对象（保留自定义格式），不一致则视为被其他程序替换。
  - 新增 `GlfwWpfClipboard`：非 Windows 平台在窗口线程上直接使用 GLFW 文本剪贴板，不再依赖 `xclip`/`xsel`/`wl-copy`；其他线程或窗口创建前回退到原有命令行实现。Windows 仍走 OLE，默认实现不变。
  - `ProcessWpfClipboard`：写入类命令不再重定向 stderr，修复 `xclip` 常驻进程占住管道导致调用卡死的既有问题。
- 验证：Ubuntu 24.04 + Xvfb 以 `xclip` 模拟其他程序，修复后 16 项检查全部通过，旧版 `PresentationCore` 同一测试 6 项失败；`PortableClipboardServiceTests` 在 Linux 上 5/5 通过，平台层剪贴板单测在 Windows 上 10/10 通过；Windows Debug 版拖放与右键菜单回归正常。
- 限制：仅同步纯文本；未在 Linux 上运行完整编辑器验证；原生 Wayland 与 macOS 未实测；`ProGPU.Wpf.Tests` 完整工程在本机无法编译（缺 `System.Drawing.Common` 引用等既有问题），相关测试文件通过临时工程链接运行。
- Avalonia：本次未处理，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。

## 2026-12-26：修复面板浮动崩溃并支持跨窗口拖放（gemini / LibreWPF / ProGPU 子模块，审计 A-14、A-15、A-04）

- 分支 / 基线：主仓库 `libreWPF`（改动前 HEAD `fb0b7995`）；子模块提交 `Dependences/gemini` `b4df90e`→`a3c4fe249`、`Dependences/LibreWPF` `4ac9a5d54`→`100a65a69`、`Dependences/ProGPU` `c1de7bac5`→`058e2a0be`；同步点仍为 `8b2940785`，分叉基线 `a00e90ab4`，两者均未变化。
- 现象：把面板拖出或点菜单 Float 时进程崩溃（A-15）；Linux 上 AvalonDock 直接调用 user32/kernel32，显示主窗口即崩溃（A-14）；拖放只能落在拖动源所在的窗口（A-04）。
- 根因：LibreWPF 便携窗口的 `WindowInteropHelper.Handle` 不是真正的 HWND，NuGet 版 AvalonDock 却直接拿它调用 Win32；`PortableDragDropOperation` 只对拖动源窗口做命中测试。
- 修复：
  - gemini：新增 `Dependences/AvalonDock`（上游 `v4.72.1` 源码，Ms-PL），`Gemini.csproj` 改为引用该工程；程序集身份与 NuGet 版一致，`Dirkster.AvalonDock.Themes.VS2013` 仍用 NuGet 包；`OngekiFumenEditor.sln` 已加入该工程。便携窗口改由托管代码处理移动、缩放、最大化和标题栏菜单；停靠指示与分隔条残影画进宿主窗口的 `AdornerLayer`（Windows 上 D3D12 窗口表面不支持透明）；非 Windows 平台不再调用 Win32。
  - LibreWPF：`ProGpuWpfWindowHost.SetWindowState` 状态未变时不重复设置，避免隐藏窗口被提前显示并抢走激活；不激活显示的窗口被明确激活后恢复正常激活行为；`Popup` 在非 Windows 平台不再调用 `GetCursor`；拖放按屏幕坐标在本进程窗口中查找最上层落点，遵守窗口所有权、激活顺序、`Topmost` 与模态限制。
  - ProGPU：X11 不激活显示窗口时设置 `_NET_WM_USER_TIME=0`，避免窗口管理器把焦点给新窗口而中断拖动。
- 验证：
  - Windows Debug（隐藏桌面，投递消息模拟鼠标）：拖出、重新停靠、移动、缩放、双击最大化与还原、自动隐藏、文档标签拖出、带浮动窗口重启恢复均正常；从停靠和浮动的工具箱各连续拖放 4 次，以 MCP 查询核对，每次恰好新增 1 个对应对象。
  - Windows Release 单文件发布版：浮动、跨窗口拖放 2 次、重新停靠正常，无转储。
  - Linux（Ubuntu 24.04 + Xvfb + openbox，AvalonDock 小程序，未使用 Win32 替身库）：启动、拖出、停靠、缩放、双击最大化、自动隐藏、跨窗口拖放正常。
- 限制：Linux 未运行完整编辑器；macOS、多显示器不同缩放、浮动窗口互相停靠未实测；原生 Wayland 不提供窗口全局位置，跨窗口拖放不适用（默认走 XWayland）；拖放到其他程序仍不支持。
- 文档：审计报告 [librewpf-cross-platform-audit-2026-12-23.html](file:///f:/OngekiFumenEditor/OngekiFumenEditor/docs/librewpf-cross-platform-audit-2026-12-23.html) 已将 B-32、A-02、A-14、A-15、A-04 标记为已处理，并记录下列遗留问题。
- 遗留问题（均未修复）：
  - 每次启动后第一次右键面板标题栏不弹菜单，之后正常；停靠状态同样如此，原因未查。
  - 打开谱面时偶发永久卡死：离屏特效预热线程与 UI 线程以相反顺序获取 `RenderLock` 与 `WgpuDeviceResourceDomain._sync`，由 LibreWPF 提交 `289cc77c3` 引入。
  - 打开谱面后关闭程序会崩溃（退出过程中新建 `FumenVisualEditorView`）；换回 NuGet 版 AvalonDock 同样复现。
- Avalonia：本次未处理，`Avalonia/` 业务代码未改动，不改变现有同步点 `8b2940785`。
