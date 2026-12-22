# WPF 树迁移到 LibreWPF（progpu-rendering-port）架构

日期：2026-12-15

## 目标与结论

将 `OngekiFumenEditor/`（WPF 树）从原生 `Microsoft.NET.Sdk` + Windows WPF 迁到
[LibreWPF](https://github.com/wieslawsoltes/LibreWPF) 的 `progpu-rendering-port` 发布包
（`LibreWPF.Sdk/0.1.0-preview.69`、`LibreWPF.Transport/0.1.0-preview.69`、
`LibreWPF.ProGPU/0.1.0-preview.69` 及 `ProGPU.* 0.1.0-preview.69`）。

- 项目只切换项目 SDK 与 TFM（`net10.0-windows`，LibreWPF 预览版要求），XAML/资源/应用代码保持原样。
- LibreWPF 的 Windows `ManagedPortable` 宿主使用本地 `LibreWPF.Transport` 托管 WPF 程序集
  （PresentationFramework/Core/WindowsBase `11.0.0.0`）和 ProGPU 运行时图；窗口底层仍由系统
  `Microsoft.WindowsDesktop.App` 10 的 `wpfgfx_cor3.dll` / `PresentationNative_cor3.dll` 提供。
- 编辑器绘图统一走已有的 Skia CPU 渲染后端（`SkiaRenderControl_CPU` → `WriteableBitmap`），
  在 LibreWPF 宿主下验证可正常显示与交互。OpenGL/DirectX 渲染路径依赖 Windows-only 互操作，
  在 LibreWPF 下被禁用并自动回退。

## 项目文件变更

| 项目 | 变更 |
| --- | --- |
| `OngekiFumenEditor/OngekiFumenEditor.csproj` | `Sdk="LibreWPF.Sdk/0.1.0-preview.69"`、`net10.0-windows`、`EnableDefaultResourceItems=false`、`ProGpuWpfStbImageSharpVersion=2.30.16` |
| `OngekiFumenEditor.CommandLine/OngekiFumenEditor.CommandLine.csproj` | LibreWPF SDK、`net10.0-windows`、`ProGpuWpfStbImageSharpVersion=2.30.16` |
| `OngekiFumenEditor.Benchmark/OngekiFumenEditor.Benchmark.csproj` | LibreWPF SDK、`net10.0-windows`、`ProGpuWpfStbImageSharpVersion=2.30.16` |
| `Tools/RecommendedScriptVerifier/RecommendedScriptVerifier.csproj` | `net10.0-windows`（保持普通 SDK） |
| `tests/*/*.csproj` | TFM 同步 `net10.0-windows`；`sixlabors-removal`、`bullet-placement` 切 LibreWPF SDK；`grid-placement` / `soflan-group-tree` / `hit-ranges` 额外复制编辑器输出目录的 `*.dll` |
| `Dependences/gemini` 子模块 | `Gemini`、`Gemini.Modules.Output` TFM 降为 `net10.0-windows`；`AppBootstrapper.Configure` 的目录 MEF 扫描对 `ReflectionTypeLoadException` / `TypeLoadException` 容错 |
| `Dependences/SvgToXaml` 子模块 | `SvgConverter` TFM 降为 `net10.0-windows` |

说明：

1. `EnableDefaultResourceItems=false`：LibreWPF SDK 默认会把所有常见图片加入 `Resource`。
   原项目依赖 `<None Update="Resources\editor\*.png"><CopyToOutputDirectory>` 在运行期以文件
   形式读取皮肤纹理；关闭默认资源项后恢复经典 WPF SDK 语义。
2. `ProGpuWpfStbImageSharpVersion=2.30.16`：LibreWPF SDK 默认传入 StbImageSharp 2.30.15，
   与 `FontStashSharp.PlatformAgnostic 1.6.2`（要求 >= 2.30.16）冲突（NU1605）。
3. 子模块 `Dependences/gemini`、`Dependences/SvgToXaml` 的改动已提交至各自子模块仓库，并随主仓库 `libreWPF` 分支提交更新 gitlink。

## 运行时适配

1. `Utils/LibreWpfRuntime.cs`：通过已加载/随程序集输出的 `ProGPU.Wpf` 判定当前为 LibreWPF 宿主。
2. `IRenderManagerImpl.IsAvailable`：`DefaultRenderManager` 仅列出/选择可用实现，配置指向不可用
   实现时回退到可用实现并写 WARN。`DefaultOpenGLRenderManagerImpl` 在 LibreWPF 下不可用，
   `InitializeRenderControl`/`CreateRenderControl`/`CreateOffscreenToImage` 会抛
   `PlatformNotSupportedException`。
3. `DefaultSkiaDrawingManagerImpl`：LibreWPF 下把 `OpenGL`/`DirectX`/`DirectX12` 后端回退为 `CPU`；
   `RenderBackendTypeSupport` 与设置页只暴露可用后端，并在打开设置页时校正无效选择。
4. `ProgramSetting` 默认渲染管理器从 `OpenGL` 改为 `Skia`（`SkiaRenderBackend` 默认仍是 `CPU`），
   因此新配置默认即为 Skia CPU；旧配置（`OpenGL` + `DirectX`）会自动回退。
5. `FumenVisualEditorViewModel`：新增 `renderLoopPrepared` 门控。LibreWPF 宿主会在内容挂载后
   立刻触发布局/渲染回调，早于 `PrepareRenderLoop` 完成；此前 `OnEditorRender` 访问未初始化的
   `drawTargetOrder` 抛空引用并打断初始化。现在就绪前跳过该帧，初始化完成后再进入渲染循环。
6. `EditorLoadingDialogViewModel.CloseAsync`：改用 `TryCloseAsync(null)`（走 `Window.Close()`），
   不再通过反射设置 `Window.DialogResult`，避免宿主模态状态校验差异导致的关闭异常。
7. Gemini `AppBootstrapper`：MEF 反射扫描无法加载类型的运行时程序集时跳过（启动继续）。

## 验证记录

- `dotnet build OngekiFumenEditor.sln -c Release`、主项目 Debug/Release：0 error；Release 构建的
  `RecommendedScriptVerifier` 通过。
- 回归 harness：`grid-placement` 262/262、`soflan-group-tree` 290/290、`sixlabors-removal` 47/47、
  `hit-ranges` 几何通过。
  - `bullet-placement` 除 1 项既有失配（`window deactivation does not cancel the batch placement
    session`，由 `a0aa4354` 扩展 `CancelTransientInteractions` 范围、`abf1bcf5` 测试未同步导致）
    外均通过。
- Release 实例后台启动（窗口立即最小化）：
  - 加载本地 `PresentationFramework/PresentationCore/WindowsBase` 11.0.0.0 与 `ProGPU.*` 程序集；
  - 默认配置下日志：`Skia Drawing Manager initialized successfully, backendType:CPU.`；
  - 编辑器加载各步骤 `Ready`，无空引用/30s 超时/对话框关闭异常；
  - MCP e2e：1237/1238。唯一失败为既有 ISF 用例期望失配：`SoflanPatternMissingForIdleArea`
    期望 2 实得 1——`areaD`（X 范围 `[2,4]`）覆盖了 seed 谱面中 X=4 的 Hold，而
    `IndividualSoflanAreaCheckUtils.IsInsideArea` 使用 `x <= EndIndicator.XGrid.TotalUnit`
    把端点算在区域内（见 `SoflanPatternMissingForArea` 的 error 结果），与迁移无关。
- 旧配置回退：配置 `DefaultRenderManagerImplementName=OpenGL`、`SkiaRenderBackend=DirectX`
  启动，日志出现两条 fallback WARN，实际以 Skia CPU 运行，MCP e2e 00/10 共 127/127 通过。

## 已知边界与后续

- `ProGpuWpfRendererMode=NativeMilWgpu`（ProGPU native MIL 渲染）在当前 preview.69 包可编译但在
  本机运行期于 `ProGpuWpfWindowHost.RenderNativeMilFrame` 抛
  `System.InvalidOperationException: The native MIL renderer requires a typed WPF root visual.`，
  未启用；继续使用 SDK 默认 `ManagedPortable` 宿主，编辑器画布使用 Skia CPU 后端。
  待 LibreWPF native MIL 宿主稳定后可再评估切换。
- OpenGL（`GLWpfControl`/WGL）与 Skia DirectX/D3D9On12 后端保留源码编译，但在 LibreWPF 下
  不可用并自动回退 CPU。若需要 GPU 加速画布，后续应通过 LibreWPF/ProGPU 的渲染接口实现。
- `ProGPU.Wpf` 程序集内的不可加载内部类型会令 MEF 全目录反射扫描失败，当前由 Gemini 扫描容错
  跳过；应用运行不受影响，但无法通过反射列出这些内部类型。
- WPF 树测试项目从 `net11.0-windows` 统一到 `net10.0-windows`；`global.json` 的 SDK 仍为
  `11.0.100`（SDK 11 可以构建 net10 目标，已验证）。

## 方法 2.2：启用 ProGPU 便携窗口宿主并改用 WPF WindowChrome

> 分支：`libreWPF`；基线提交：`ffa86c6d`。详见 `Avalonia/WPF-MIGRATION-SYNC.md` 2026-12-15 第二条记录。

### 动机

LibreWPF preview.69 的 `ManagedPortable` 在 Windows 上默认走 SDK 原生 WPF 路径（窗口/合成底层仍由系统
`wpfgfx_cor3.dll` 提供）。要换成 ProGPU 渲染宿主，且保留 WPF 布局/绑定，需要：

1. 在应用启动时显式注册 ProGPU 便携窗口宿主；
2. 避开 MahApps `MetroWindow` 内 ControlzEx `WindowChromeBehavior` 的 Win32 HWND 依赖，按方法 2.2 改用
   WPF 自带 `System.Windows.Shell.WindowChrome` 自定义 chrome。

### 提交内容

- `OngekiFumenEditor/Utils/LibreWpfPortableHostBootstrap.cs`：`[ModuleInitializer]` 在
  `OperatingSystem.IsWindows() && LibreWpfRuntime.IsActive` 时调用
  `ProGpuWpfNativeMediaServices.Initialize()`、`Application`/`Clipboard` 模块初始化，以及
  `WpfPortableWindowActivation.TryRegisterPresentationFrameworkActivation()` /
  `TryRegisterPresentationCoreClipboardService()`。
- Gemini 子模块：
  - 新增 `Framework/Controls/PortableWindow.cs`：`Window` 子类，提供
    `ShowMinButton`/`ShowMaxRestoreButton`/`ShowCloseButton`/`IsCloseButtonEnabled`/`SaveWindowPosition`
    依赖属性；模板按钮点击处理最小化/最大化还原/关闭。
  - `Themes/Generic.xaml`：`PortableWindow` 默认样式与模板。使用
    `shell:WindowChrome`（`CaptionHeight=30`、`ResizeBorderThickness=0`、`GlassFrameThickness=0`、
    `UseAeroCaptionButtons=False`）与自绘标题栏（30x30 图标、`Segoe UI` 14 标题、46x30 的三个 caption
    按钮，使用 `Segoe MDL2 Assets` 字形和 Gemini VS2013 主题画刷）；`IsActive=False` 时切换非激活画刷；
    `NoResize`/`Show*Button`/`IsCloseButtonEnabled` 通过触发器联动。
  - `Themes/VS2013/Controls/Window.xaml`：移除基于 MahApps `MetroWindow` 的 `MainWindowStyle`（保留兼容资源键）。
  - `Modules/MainWindow/Views/MainWindowView.xaml`：根元素改为 `Gemini.Framework.Controls.PortableWindow`。
- 主项目：23 个 `mah:MetroWindow` 窗口（XAML 与 code-behind）全部改为 `PortableWindow`；移除
  `Style="{...MainWindowStyle}"`；`SplashScreenView` 移除 `WindowTitleBrush`/`GlowBrush` 属性。

### 截图对比与校正

以 `tests/mcp-e2e/.tmp/seed.ogkr` 在相同 1600x920 client 区域对比（`PrintWindow` 外框 1614x934 裁剪 7px
非客户区）：

| 区域 | 结果 |
| --- | --- |
| 整体布局、菜单/工具栏/标签条/编辑区边界 | 像素位置一致（蓝色条 y=106..107、画布起点 y=112） |
| XGrid 竖线、TGrid 横线 | 位置一致（竖线 x=56,105,...；横线 y=180,181,394,395,...） |
| 标题栏按钮 glyph | 逐像素一致（x 区间 1479..1488 / 1525..1534 / 1571..1580，y 范围一致） |
| 标题文字 | 校正后暗像素 bbox 一致 `(40,10)-(168,22)`（初版 `(32,12)-(160,24)`，已通过 30x30 图标列宽与 `-2` 纵向位移修正） |
| 背景/边框色 | 背景 `#EEEEF2` 一致；边框 `#9A9EB8` vs `#9B9FB9`（±1，ProGPU 边缘舍入） |
| 残余差异 | ProGPU vs MIL 文字/图像光栅化：标题栏 2.81%、chrome 2.94%、编辑器 0.40%（含光标状态列差异）；30x30 标题图标颜色/采样略有差别 |

### 验证结果

- `dotnet build OngekiFumenEditor.sln -c Release`：0 error。
- 便携宿主真实运行：加载 `ProGPU.Wpf` / `ProGPU.Backend` / `Silk.NET.GLFW` / `Silk.NET.WebGPU` 等模块，无
  `wpfgfx_cor3.dll`；`EditorLoadingDialogView`（NoResize `PortableWindow`）模态显示关闭正常。
- 完整 MCP e2e：1237/1238（唯一失败为既有 ISF 测试期望失配）。
- 旧的 MahApps `MetroWindow` 仍被 `App.xaml` 主题资源与部分控件引用（保留 MahApps 包），本改动只替换窗口壳层。

### 已知问题

1. **解析/加载延迟**：preview.69 的 `ProGpuWpfWindowHost.RunPortableNativeLoop` 空闲时
   `Thread.Sleep(16ms)` 阻塞 UI 线程。解析期间后台线程对每个属性通知调用
   `CommonPropertyChangedBase`→Caliburn `OnUIThread`→同步 `Dispatcher.Invoke`，每次需等宿主下一次
   16ms 轮询（栈见 `OngekiMovableObjectBase.set_XGrid` → `XamlPlatformProvider.OnUIThread`），
   使 `editor.open_fast` 等解析路径耗时 ~22–41s。需 LibreWPF 宿主在 Dispatcher 有操作时即时唤醒
   （替代固定 sleep），或改造解析期属性通知策略。
2. **非客户区**：便携 `HiddenResizable` 窗口在 Windows 保留 7px 不可见 resize 边框；`GetWindowRect`
   1600x920 对应 client 1586x906，`PrintWindow` 全窗截图四周为黑色。截图对比需按 client 区域裁剪。
3. **未实现的 MahApps 行为**：`SaveWindowPosition` 仅保留属性未做持久化；标题栏双击最大化、系统菜单、
   Glow 边框、窗口过渡未实现；窗口拖动/缩放由便携宿主 caption/border 处理。
4. **仍存在的原生组件**：`PresentationNative_cor3.dll` 仍从应用本地包加载；窗口文字/图像仍由
   ProGPU 的 WPF 重放渲染，和 MIL 存在轻微抗锯齿/缩放差异。

## 2026-12-16：preview.69 已知问题整改与严格验证

> 分支：`libreWPF`；上接 2026-12-15 方法 2.2 提交（`dbb07112`）。本轮逐项处理上述 4 类已知问题。

### 4.1 解析/加载延迟

- 根因确认：`ProGpuWpfWindowHost.RunPortableNativeLoop` 空闲时 `Thread.Sleep(16ms)` 阻塞 UI 线程；
  解析期间每个模型属性通知都经 `CommonPropertyChangedBase` → Caliburn `OnUIThread` → 同步
  `Dispatcher.Invoke` 回到 UI 线程，单次最多等待 16ms，`editor.open_fast` 实测 22–41s。
- 修复：`CommonPropertyChangedBase` 新增 `AsyncLocal` 作用域的 `SuppressUIThreadMarshaling()`，
  仅包裹尚未绑定 UI 的解析构建期（`DefaultOngekiFumenParser` 的 `Task.Run` 内、`.nyageki` 的
  `DeserializeAsync` 全程），作用域内属性通知在当前线程同步派发，保持模型内部监听器顺序；
  `OngekiFumen`、`FumenMetaInfo`/`BpmDef`、`RangeValue`、`IndividualSoflanAreaListMap` 改继承
  `CommonPropertyChangedBase`，复用通知参数缓存。
- 验证（Release，后台启动并最小化后）：`open_fast` 1216ms、`open_proj` 493ms、二次 `open_fast` 5847ms；
  独立一次 `open_fast` 1190ms（整改前 22–41s）。打开 `seed.ogkr` 后数量与基线一致：
  `LaneCount=282 / Tap=1004 / Hold=98 / Bell=69 / Bullet=550 / Bpm=2 / Soflan=53`。

### 4.2 便携窗口非客户区

- `PortableWindow` 在 ProGPU 宿主 HWND 上安装 `comctl32` 子类钩子：`WM_NCCALCSIZE` 返回 0，使
  client 区域等于窗口外框（消除 Windows 7px 不可见 resize 边框）；`WM_NCHITTEST` 仅在 Normal 且可
  缩放时把外缘 7px 映射为 `HTLEFT/HTRIGHT/HTTOP/HTBOTTOM/HT*CORNER`；Loaded 后一次性
  `ReconcileNaturalOuterBounds` 让 `Width/Height` 表示外框尺寸。
- 验证（100% DPI=96；窗口外框 1000x800）：`GetWindowRect=(460,190)-(1460,990)`、
  `GetClientRect=1000x800`、client 原点=(460,190)；命中测试 left=10/right=11/top=12/bottom=15/
  tl=13/br=17、center=1、title=1。400x400 配置窗口在最大化时外框
  `0,0 1920x1032`（工作区），双击还原后回到 `80,40 1600x920`。

### 4.3 MahApps 行为

- 标题栏：`OnTitleBarMouseLeftButtonDown` 在按钮外处理双击最大化/还原（`ClickCount` 或双击时间 +
  屏幕位移阈值，兼容便携宿主延迟投递），单击拖动调用 `DragMove()`；`OnTitleBarMouseRightButtonUp`
  与 `OnTitleIconMouseLeftButtonDown` 通过 `GetSystemMenu`/`TrackPopupMenuEx`/`PostMessage(WM_SYSCOMMAND)`
  在物理屏幕坐标打开原生系统菜单。真实鼠标脚本验证：双击最大化 `0,0 1920x1032`、再双击还原
  `80,40 1600x920`；右键标题栏与左键标题图标均创建可见 `#32768` 菜单，Esc 后消失。
- `SaveWindowPosition`：新增 `PortableWindowPlacementStore`，按窗口类型把普通态外框
  (`Left/Top/Width/Height`) 与 `IsMaximized` 持久化到
  `%LOCALAPPDATA%/OngekiFumenEditor/portable-window-placements.txt`（原子替换、有限数值校验）。
  Splash 验证：预置 `300|200|1000|700` 启动复原；拖改 `350,220 1100x720` 后关闭写回并在重启后
  精确复原，client=outer。
- SplashScreen：恢复 `WindowTitleBrush=Transparent`、`GlowBrush=Black`、`Background` 动态资源；
  `NoResize` 触发隐藏最小化/最大化按钮、关闭按钮保持可见；1000x700 PrintWindow 截图为 2px 黑色
  Glow 边框 + `#EEEEF2` 背景，标题文字/按钮位置与基线一致。
- Glow/过渡：模板 `GlowBorder` 使用 `GlowBrush`，非激活时切换 `NonActiveGlowBrush`；`WindowBorder`
  激活/非激活边框色与 LightTheme 差异仅 1 级；`WindowTransitionsEnabled` 保留兼容；现有窗口未使用
  MahApps 内容过渡，移除后行为等价。Splash Glow 与主窗边框截图已复测。

### 4.4 原生依赖与清理

- `PresentationNative_cor3.dll` 追踪：加载路径为共享框架
  `C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\10.0.12\PresentationNative_cor3.dll`，
  应用目录无本地副本；来源是 LibreWPF 托管 WPF 程序集（WindowsBase/PresentationCore/
  PresentationFramework/UIAutomationTypes）的 `OSVersionHelper` 静态构造函数在 Windows 上 P/Invoke
  OS 版本查询函数（`src/Microsoft.DotNet.Wpf/src/Shared/System/Windows/Interop/OSVersionHelper.cs`）。
  渲染路径不依赖它（`wpfgfx_cor3.dll` 未加载，ProGPU/Silk.NET 已加载）；在 preview.69 中无法由应用层
  消除，已隔离为共享框架依赖，待上游将 OS 版本检测改为托管实现。
- MahApps/ControlzEx 清理：Gemini 移除 `MahApps.Metro` 包引用；`App.xaml` 移除 `Light.Blue.xaml`
  主题合并并以 `HighlightTextBrush=#FF00589F`（实测原 `MahApps.Brushes.Highlight`）替代；
  `AppBootstrapper` 的 MahApps `Application.Invoke` 扩展改为 `Dispatcher.Invoke`；
  `WindowCommands.xaml` 移除 MahApps `WindowButtonCommands`；清理 `NAudioManager`、
  `FumenVisualEditorViewModel.Drawing`、`SelectionFilterView.xaml.cs`、`AppBootstrapper` 等残留 using，
  并同步清理 `tests/bullet-placement` 的 MahApps 资源与引用。输出目录与 `.deps.json` 已无
  `MahApps.Metro.dll`/`ControlzEx.dll`。
- WinForms 清理：`FileDialogHelper.OpenDirectory` 改用 `Microsoft.Win32.OpenFolderDialog`（支持标题与
  初始目录）；音频/日志/程序设置三个目录选择按钮统一走该 helper；删除 `BatchModeSubmodeCommandHandler`、
  `SelectionArea`、`LambdaTriggerAction`、`SplashScreenViewModel` 的未使用 WinForms using。NAudio
  默认输出由 `WaveOut` 改为 `NAudio.WinMM` 的 `WaveOutEvent`，通过 `ExcludeAssets="all"` 排除
  `NAudio.WinForms`；SharpVectors 改为显式引用 WPF 程序集，输出不再包含依赖 WinForms 的
  `SharpVectors.Rendering.Gdi.dll`。运行期模块检查不再加载 `System.Windows.Forms`、`NAudio.WinForms`、
  `SharpVectors.Rendering.Gdi`。独立 LibreWPF 探针验证 `OpenFolderDialog` 在便携宿主下弹出原生
  `#32770` 对话框并可正常取消（退出码 0）。
- 标题图标/文字光栅化：确认 `logo32.ico` 同时含 32x32 DIB 与 256x256 PNG；原生 WPF 选择 32x32，
  LibreWPF.Transport 的 `IconBitmapDecoder.CompareDirectoryEntries` 降序选择 256x256，导致标题图标
  明显变清/变形。现从 `logo32.ico` 第一帧提取 32x32 RGBA 为 `Resources/Icons/logo32.png` 并作为
  WPF Resource，`AppBootstrapper` 改用它。标题文字暗像素 bbox 基线/现版均为 `(40,10)-(168,22)`；
  残余为原生 WPF 的 ClearType 彩色子像素对 ProGPU 灰度抗锯齿。
- 额外兼容修复：`FumenBulletPalleteListViewerView.xaml` 移除 3 处 `TextDecorations="Baseline"`——
  LibreWPF portable 文本集成对非零 decorations 会抛 `PlatformNotSupportedException`；同步适配测试
  harness（`ThreadKeyboardState` 支持 PortableKeyboardDevice 的内部按键表、bullet-placement 跳过
  仅 MIL 可用的 `RenderTargetBitmap` 证据截图、sixlabors-removal fixture 改用 `ImageUtils.EncodePng`/
  SkiaSharp 编码，避开 portable encoder 仅支持 BMP 的限制）。

### 最终验证

- `dotnet build OngekiFumenEditor.sln -c Release`：0 error；主项目 Debug 0 error。
- 最终 1600x920 截图 vs 原生 WPF 基线（激活态）：整体 changed=1.74%、d>24=0.96%、平均通道差 0.534；
  标题栏 d>24=1.89%、按钮 d>24=0.88%、top-chrome d>24=2.50%、标题图标 d>24=0.11%（仅 59 像素变化，
  整改前 56.22%）、编辑器区域 d>24=0.75%（含底部状态栏鼠标坐标文本差异）；边框激活
  `#9A9EB8` vs `#9B9FB9`、非激活 `#CBCDDA` vs `#CCCEDB`（±1）。
- 完整 MCP e2e：1237/1238（唯一失败为既有 `SoflanPatternMissingForIdleArea` 期望失配：
  `ISF areas naming an undefined soflan group without holds are reported :: expected 2, got 1`）。
- 回归 harness：`grid-placement` 262/262、`soflan-group-tree` 290/290、`hit-ranges` 几何通过、
  `sixlabors-removal` 47/47；`bullet-placement` 进行到既有失配
  `window deactivation does not cancel the batch placement session`（与迁移无关，a0aa4354 与测试
  abf1bcf5 的既有不一致）。

### 2026-12-16：UI 响应超过 1 秒与音频线程满载性能修复

- 根因 1（UI 卡顿）：ProGPU preview.69 的 GPU 命中测试在合成场景变化后重建
  `GpuHitTestDeviceIndex`；默认 `OrderedStages` 执行模式每次重建都会在 UI 线程同步编译全新的
  ordered-hit-test 管线集（11 条管线，约 1.3s）。`SkiaRenderControlBase` 通过
  `CompositionTarget.Rendering` 逐帧 `InvalidateVisual`，导致每次布局失效后的下一次命中测试都
  重新编译管线；`SendMessageTimeout(WM_NULL)` 10 次采样中 9 次超过 5000ms，命中测试栈落在
  `Compositor.TryCompileOrderedHitTestPipeline`，完整 MCP e2e 耗时 1786s。
- 修复 1：`LibreWpfPortableHostBootstrap` 通过自定义 `WpfPortableWindowActivation` 宿主工厂
  创建 `ProGpuWpfWindowHost`，把内部 `CompositorOptions.EnableGpuHitTesting` 设为 `false`，
  恢复原生 WPF 托管视觉树命中测试；同时为未设置该变量的场景设置
  `PROGPU_HIT_TEST_EXECUTION=single-pass`，让弹出窗口等剩余 GPU 命中测试宿主复用持久化管线缓存。
- 根因 2（音频线程满载）：默认 `AudioOutputType=Wasapi` 的
  `new WasapiOut(AudioClientShareMode.Shared, 0)` 使用事件同步且超时为 0，
  `WasapiOut.PlayThread` 在 `WaitHandle.WaitMultiple` 中忙等，打开任意带音频的谱面后持续占满
  1 个 CPU 核心（3s 采样 3109ms）。
- 修复 2：`NAudioManager` 的 Wasapi 输出延迟改为 100ms（与 `WaveOutEvent.DesiredLatency` 一致）。
- 验证：Release 0 error；后台最小化启动后把窗口移到屏幕外/边缘（不移动鼠标、不激活前台）打开
  `seed.ogkr`，`open_fast=1212ms` 成功；`WM_NULL` 延迟 12 次采样最大 10.5ms、稳态 0.1–0.6ms
  （修复前同场景 800ms–5s 超时）；应用内只读脚本确认主窗口中心 `InputHitTest` 命中
  `SkiaRenderControl_CPU`，`ProGpuWpfDiagnostics.TryHitTestInputOwner` 返回 false；5s 进程 CPU
  297ms（约单核 6%，全为 UI 线程），Wasapi 线程增量 0ms。测试实例已关闭。

### 2026-12-16：修复菜单弹出缓慢与弹窗阴影发黑

- 根因 1（菜单等待）：ProGPU preview.69 的原生弹窗宿主 `WpfPortableNativePopupHost` 会为每个弹出窗口单独创建
  `CompositorOptions`，并强制 `EnableGpuHitTesting=true`。每个新弹窗首次指针命中都会重建 GPU 命中测试索引并在
  UI 线程重新编译命中测试管线（`OrderedStages` 下为整套管线），因此点击菜单/子菜单展开时出现长时间停顿。
- 根因 2（阴影发黑）：原生弹窗使用独立透明帧缓冲窗口，WPF `SystemDropShadowChrome` 的半透明阴影 alpha 被合成
  为不透明黑色，表现为菜单四周的粗硬黑边（菜单阴影应为主窗口内容上的柔和半透明阴影）。
- 修复：`LibreWpfPortableHostBootstrap` 在未显式设置环境变量时设置 `PROGPU_WPF_DISABLE_NATIVE_POPUPS=1`，改用
  LibreWPF 支持的 owner-composited 弹窗回退路径。弹窗根视觉并入主宿主合成，主宿主已关闭 GPU 命中测试并走原生
  WPF 托管命中测试，阴影随主合成按正常 alpha 混合。设置仅在用户未显式指定时生效，可通过环境变量覆盖。
- 验证：临时 Release 输出目录构建 0 error；后台测试实例（不激活前台、不移动鼠标、窗口移至屏幕外）打开
  `seed.ogkr` 成功（`open_fast=1193–1309ms`）；打开 File 菜单后 `ProGpuWpfDiagnostics.TryGetPortablePopupSnapshot`
  返回 `OpenCount=1, VisibleCount=1, NativeWindowCount=0, NativeWindowGpuHitTestCount=0`，确认未创建原生弹窗宿主且
  弹窗不再产生 GPU 命中测试管线；程序化 `WpfInputEventArgs` 命中 `Save All` 并出现高亮，点击 `Run garbage collector`
  后 `MouseDown/MouseUp` 均被处理且菜单关闭；定时打开菜单期间 3.5s 延迟采样最大 31.2ms（周期约 15ms，无 >1s
  停顿），复用弹窗重开耗时 1.3ms；截图中菜单阴影为柔和浅灰渐变，无黑边。测试实例已关闭，临时输出目录已清理。

### 2026-12-16：修复 LibreWPF 编辑器持续渲染卡顿与菜单响应

- 根因 1（持续渲染自排队）：LibreWPF 下 `SkiaRenderControlBase` 原先订阅
  `CompositionTarget.Rendering` 并每帧 `InvalidateVisual`，在 ProGPU 便携宿主的 WPF 集成中形成
  不断重新排队的 Render 优先级循环，使 Dispatcher 队列始终有高优先级工作。
- 根因 2（默认刷新等待 250ms）：`WpfPortableWindowActivation` 默认渲染唤醒与更新滴答调用
  `FlushWpfDispatcherOperations("Input","Render","ApplicationIdle")`；持续的 Render/Input 工作
  使 `ApplicationIdle` 标记每帧超时（250ms），编辑器呈现掉到几帧/秒，菜单与 UI 交互随之卡顿。
- 修复：`SkiaRenderControlBase` 在 LibreWPF 下不再订阅 `CompositionTarget.Rendering`，改为维护
  可见渲染控件集合并暴露 `HasActivePortableRenderControls` / `NotifyPortableHostRenderTick`；
  原生 WPF 路径不变。`LibreWpfPortableHostBootstrap` 新增自定义 `ContinuousRenderScheduler`
  （仅当宿主可见、非最小化且存在可见 Skia 控件时保持待呈现请求）与
  `BoundedDispatcherFlushBridge`：替换宿主 `UpdateTick` 与 `RenderWakeupRequested` 处理，在宿主
  更新滴答中推进延迟输入、定时器状态与关闭检查，对可见控件执行失效后在 8ms 超时内以
  `Background` 标记刷新 Dispatcher，不再等待 `ApplicationIdle`；渲染唤醒回调只推进计时器与关闭
  检查，不再同步刷新。宿主隐藏/最小化时跳过控件失效，仅每 32 个滴答周期性刷新后台。
- 验证：Release 0 error（68 个既有警告）；后台离屏测试实例打开 `fixture.nyagekiProj`，稳态
  `PresentedFrameCount` 2.111s 增加 69（约 33fps，`SkippedFrameCount=0`）；`WM_NULL`
  `SendMessageTimeout` 12 次采样多数 0.1–0.8ms、最大 16.1ms；10 个主菜单项程序化展开耗时
  首次冷开 61.09ms、复用重开 0.63ms、其他菜单 4.81ms；最终窗口 `PrintWindow` 截图界面与编辑区
  渲染完整。测试实例已停止，临时诊断字段与脚本已清理。

### 2026-12-16：修复窗口列表首次打开与选项窗口打开/关闭长时间卡顿

- 根因 1（窗口菜单首次打开约 2s 冻结）：ProGPU 在 Windows D3D12 自动选择 FXC 编译器。首次
  绘制带 `DropShadowEffect` 的菜单弹窗时 `Compositor.ApplyAndDrawEffect` 走
  `RenderOffscreen → GetVectorPipeline → DeviceCreateRenderPipeline`，在 UI 线程同步编译新的
  矢量/效果管线；`dotnet-stack` 采样落在 `Silk.NET.WebGPU.WebGPU.DeviceCreateRenderPipeline`。
  首次打开后管线进入缓存，后续菜单变快。
- 修复 1（DXC）：主项目新增 `ProGPU.Backend.Dx12` 0.1.0-preview.69 引用，并显式设置
  `RuntimeIdentifier=win-x64`（同时 `AppendRuntimeIdentifierToOutputPath=false` 保持既有
  `bin/Release/net10.0-windows` 输出路径）；包目标替换为 DXC 版 `wgpu_native.dll` 并复制
  `dxcompiler.dll`/`dxil.dll` 及其清单。因 preview.69 的 `ProGpuWpfWindowOptions` 尚未暴露
  `Dx12CompilerOptions` 属性，`LibreWpfPortableHostBootstrap` 在任何设备创建前设置
  `PROGPU_DX12_SHADER_COMPILER=dxc`（用户显式指定时保留其值）。
- 根因 2（选项窗口打开/关闭数秒）：Windows 上 ProGPU 默认每个顶层宿主使用独立渲染设备与
  `Compositor`，新窗口首帧需要重新编译文本/矢量/位图及效果管线；同时此前的
  `ContinuousRenderScheduler` 以全局可见 Skia 控件判断持续渲染，导致不含 Skia 控件的模态选项
  窗口宿主也持续 Present，关闭请求排队等待约 6.2s。另发现按宿主隔离后，模态加载对话框期间
  主窗口宿主循环暂停，编辑器控件首帧必须显式请求，否则加载会话等待 30s 超时。
- 修复 2（按宿主渲染隔离 + 共享设备）：
  - `SkiaRenderControlBase` 在 LibreWPF 下以弱引用登记所有控件，通过
    `Window.GetWindow` + `ProGpuWpfDiagnostics.TryGetWindowHost` 匹配所属 ProGPU 宿主；
    `ContinuousRenderScheduler` 的持续渲染判断与 `NotifyPortableHostRenderTick` 仅作用于本宿主
    控件，避免无 Skia 的对话框持续渲染。
  - `LibreWpfPortableHostBootstrap` 为辅助窗口通过反射设置内部
    `ProGpuWpfWindowOptions.SharedRenderDeviceOwner` 为主窗口宿主，复用主窗口的 D3D12 设备和
    设备级管线缓存。
  - `FumenVisualEditorViewModel.PrepareRenderLoop` 与 `RenderControl_Loaded` 在准备渲染循环/
    启动渲染上下文后主动调用 `renderControl.InvalidateVisual()`，确保模态加载对话框期间首帧
    也会在对话框宿主循环的泵送中执行，加载会话不再等待首帧超时。
- 验证：`dotnet build OngekiFumenEditor.sln -c Release` 0 error（78 个既有警告）；正常输出包含
  `dxcompiler.dll`、`dxil.dll` 与 DXC 版 `wgpu_native.dll`。后台离屏全新实例打开
  `fixture.nyagekiProj`：`open_ms=1172`，日志 `InitializingRender→Ready` 约 56ms，无 30s
  超时；未先打开任何菜单时首次 Options：窗口出现 234ms、`WM_CLOSE` 到窗口消失 94ms
  （修复前 6262ms）、期间 `WM_NULL` ping 14–31ms；首次 Window 菜单 setter 36.19ms、随后 ping
  最大 21.3ms（修复前首次 ping 1756.9ms）；主编辑区稳态约 34–46fps。测试实例已停止，临时脚本、
  反编译/包缓存与中间输出目录已清理。

### 2026-12-16：统一选项窗口为 PortableWindow 风格并修复标题栏按钮显隐

- 问题：`Gemini.Modules.Settings.Views.SettingsView` 仍使用原生 `<Window>` 与
  `WindowOptionsBehavior`（通过 Win32 `SetWindowLong` 去掉最小化/最大化与图标），在 LibreWPF
  便携宿主中表现为黑色原生标题栏和默认窗口按钮，与主窗口及其他 `PortableWindow` 对话框风格不一致。
- 修复：`SettingsView.xaml` 根元素改为 `mah:PortableWindow`，设置 `ShowMinButton="False"` 与
  `ShowMaxRestoreButton="False"`，移除 `WindowOptionsBehavior`；`SettingsView.xaml.cs` 基类改为
  `PortableWindow` 并从主窗口复制 `Icon`（`logo32`）。同时 `PortableWindow` 中
  `ShowMinButton`/`ShowMaxRestoreButton`/`ShowCloseButton` 的模板 `DataTrigger` 在 LibreWPF 下未生效，
  新增依赖属性变更回调与 `OnApplyTemplate`/`OnPropertyChanged` 中的 `UpdateCaptionButtons()`：
  显式按 `ResizeMode==NoResize` 或对应属性切换 `PART_MinButton`/`PART_MaxRestoreButton`/
  `PART_CloseButton` 的 `Visibility`；该修复也覆盖其他依赖这些属性隐藏按钮的对话框。
- 验证：`dotnet build OngekiFumenEditor.sln -c Release` 0 error（78 个既有警告）；离屏测试实例
  打开 `fixture.nyagekiProj` 后在运行时检查 Options 窗口：`ShowMinButton=false`、
  `ShowMaxRestoreButton=false`、`ShowCloseButton=true`、`Icon!=null`，
  `PART_MinButton`/`PART_MaxRestoreButton` 为 `Collapsed`、`PART_CloseButton` 为 `Visible`；
  `PrintWindow` 截图显示浅色自定义标题栏、应用图标 + `Options` 标题 + 仅关闭按钮，与主窗口一致。
  最终 Release 已重新启动（PID 33452，窗口 `(80,60)` `1600x920` 不抢焦点，打开
  `fixture.nyagekiProj`，主编辑区约 35fps）。

### 2026-12-16：LibreWPF/ProGPU 源码克隆接入 Dependences 并由主项目引用使用

- 源码依赖：新增子模块 `Dependences/LibreWPF`（`progpu-rendering-port`，`3ca935d`）与
  `Dependences/ProGPU`（LibreWPF 固定提交 `a37f235`）；`LibreWPF/external/ProGPU` 由
  `scripts/build-librewpf-source.ps1` 维护为指向 `Dependences/ProGPU` 的目录联接，LibreWPF
  各工程通过该路径及其 `ProGpuSourceRoot` 直接引用 ProGPU 源码。
- 源码构建脚本：`scripts/build-librewpf-source.ps1` 使用 LibreWPF 选择的 .NET SDK 11 与
  Visual Studio 完整 MSBuild（含 C++ x64 工具链）构建
  - WindowsBase/PresentationCore（含 Windows x64 DirectWriteForwarder）、PresentationFramework/
    ReachFramework、System.Windows.Presentation；
  - PresentationUI（`OS=Unix` 便携路径）与 `PresentationFramework.Aero/Aero2/AeroLite/Classic/
    Fluent/Luna/Royale`、`System.Windows.Controls.Ribbon`；
  - `ProGPU.Wpf` 与 ProGPU 源码依赖（通过 `dotnet msbuild` 构建，避免嵌套 `global.json` 的 SDK
    解析冲突）。
  脚本将 22 个 WPF 与 14 个 ProGPU 托管程序集、`LibreWPF.FluentSymbols.ttf` 暂存到
  `Dependences/LibreWPF/artifacts/progpu-wpf-managed` 与 `Dependences/ProGPU/artifacts/progpu-managed`，
  并写入 `build.stamp` 供 MSBuild 增量判断。
- 工程引用：新增 `scripts/LibreWpfSourceDependencies.props`，主项目与 `OngekiFumenEditor.CommandLine`、
  `OngekiFumenEditor.Benchmark`、`tests/bullet-placement`、`tests/sixlabors-removal` 导入后统一
  设置 `ProGpuWpfReferenceMode=LocalArtifacts`、源码产物根目录与源码输入目标；显式 `<Reference>`
  覆盖完整 WPF 程序集清单（含 `System.Windows.Presentation`、全部主题与 Ribbon）及完整 ProGPU
  托管闭包（含 `Backend.Dawn`/`Scene.Native`/`Text.Shaping`/`WinRT`）。`BuildLibreWpfSourceDependencies`
  在 `PrepareForBuild` 前按源码时间戳增量调用构建脚本；`CopyLibreWpfSourceRuntimeAssets`、
  `CopyLibreWpfNativeRuntimeAssets`、`CopyProGpuNativeRuntimeAssets` 在构建输出后复制源码 DLL、字体、
  WPF/ProGPU 原生运行库。
- 原生负载：`LibreWPF.Transport`（`ExcludeAssets=all`，仅取 `runtimes/win-x64/native`，含
  `DirectWriteForwarder.dll` 所需的 `ijwhost.dll`/`vcruntime140_cor3.dll` 及
  `PresentationNative_cor3.dll`/`wpfgfx_cor3.dll`/`PenImc_cor3.dll`/`D3DCompiler_47_cor3.dll`）与
  `ProGPU.Backend.Native`（`ExcludeAssets=all`，仅取 `progpu_native*.dll`）固定使用
  `0.1.0-preview.69`，与当前源码钉住的 DXC 清单（`schemaVersion=1`、
  `lockSha256=9361a74f…`）一致；主项目保留 `ProGPU.Backend.Dx12 0.1.0-preview.69`。
  preview.70 的 `wgpu-native-build.json` 为 `schemaVersion=2`、`lockSha256=3740ec19…`，会被当前
  `ProGPU.Backend.WgpuDx12CompilerArtifact.Validate` 拒绝，故不使用。
- 验证：
  - `powershell -File scripts/build-librewpf-source.ps1 -Configuration Release` 成功暂存源码产物；
  - `dotnet build OngekiFumenEditor.sln -c Release`、`-c Debug` 均 0 error；
    `OngekiFumenEditor.Benchmark`、`tests/bullet-placement`、`tests/sixlabors-removal` 均 0 error；
  - 主项目 Release 输出 36 个源码构建程序集与暂存目录 MD5 完全一致；输出包含
    `DirectWriteForwarder.dll`、`ijwhost.dll`、`vcruntime140_cor3.dll`、`PresentationNative_cor3.dll`、
    `wpfgfx_cor3.dll`、`PenImc_cor3.dll`、`D3DCompiler_47_cor3.dll`、`progpu_native*.dll`、
    `dxcompiler.dll`、`dxil.dll`、`wgpu_native.dll` 及 `LibreWPF/Fonts/LibreWPF.FluentSymbols.ttf`；
    `wgpu-native-build.json` schema/hash 与源码常量一致（`b2f5c990…`）；
  - 后台最小化启动 Release 实例 8 秒后 `HasExited=False`、`Responding=True`、标题
    `Ongeki Fumen Editor`；进程加载模块路径均来自 `bin/Release/net10.0-windows`，其中
    `ProGPU.Wpf.dll` 为 `0.1.0-preview.70+3ca935d59e242ee7d0ad7969d3b58d3f117cfe3f`，
    `PresentationFramework/PresentationCore/WindowsBase` 为 `11.0.0-dev`。测试实例随后停止。

### 2026-12-17：废弃 Skia/OpenGL 渲染并切换唯一 ProGPU 渲染管理器；修复编辑器帧率卡顿

- 渲染器切换：删除 `OngekiFumenEditor/Kernel/Graphics/Skia/`、`Kernel/Graphics/OpenGL/`、
  `Kernel/Graphics/Text/SkiaFontFallback.cs` 与 `PortableRenderControlRegistry`；新增
  `Kernel/Graphics/ProGPU/` 下的 `ProGPURenderManagerImpl`（`Name="ProGPU"`）、`ProGPURenderContext`、
  `ProGPURenderControl`、`ProGPUDrawCommandListReplay`、`ProGPUImage`、`ProGPUStringDrawing` 与离屏
  lane/context/adapter。系统字体枚举改用 `ProGPU.Text.FontManager.Default`；移除 OpenTK、Vortice
  D3D 互操作与 `SkiaSharp.Views.WPF`，仅保留 `SkiaSharp` 供既有图像工具/像素比较测试。
- 画布呈现：每个 ProGPU 控件持有 `Rgba8Unorm` 预乘 `GpuTexture`，通过
  `Compositor.RenderOffscreen` 把回放后的 `DrawingVisual` 渲染进纹理，再经
  `PortableNativeImageSourceFactory`（`IProGpuContextTextureLeaseSource`/
  `IProGpuInvalidatingTextureSource`）零拷贝呈现；无 `WriteableBitmap` 回读、无 WPF/GL 原生窗口
  互操作。文本使用 `TextLayout`/`TtfFont`；高亮通过 `ApplyGaussianBlur` + `WpfShaderEffect`
  预计算缓存，失败记录 `ProGPU highlight shader failed: ...` 并回退基础纹理。
- 帧率问题根因：`LibreWpfPortableHostBootstrap` 在每个宿主更新滴答同步执行
  `Flush("Background", 8ms)`，而 WPF 侧存在持续渲染工作（`AudioPlayerToolViewer` 的
  `CompositionTarget.Rendering` 与 UI 失效会不断重排/重绘），导致主线程每帧被 Dispatcher 刷新
  占用多毫秒；打开性能面板等次要窗口时又因事件驱动宿主 `DoEvents()` 阻塞而进一步掉帧。
- 修复：
  - 画布改为宿主 tick 驱动：`ProGPURenderControl.RenderFromHostTick` 直接调用
    `IRenderContext.RenderFrame` 更新共享 `GpuTexture`，仅在尺寸/ImageSource 变化时
    `InvalidateVisual`，稳态不再逐帧触发 WPF retained visual 重绘/重放；`OnRender` 仍负责把最新纹理
    绘制到 WPF 场景，纹理更新后宿主下一帧即可呈现。
  - `LibreWpfPortableHostBootstrap` 可见窗口不再逐帧阻塞 `Flush`；每个宿主 tick 对所有可见次要
    窗口宿主执行非阻塞 `DoEvents()` 泵送（调用期间临时把 Silk 窗口 `IsEventDriven` 置 `false` 并恢复，
    避免事件驱动等待阻塞主循环），保证次要窗口在布局、定时器与失效后都能及时呈现，主窗口最小化时
    同样生效；WPF Dispatcher 由原生消息泵与非阻塞宿主泵送驱动，不额外启动后台唤醒 Timer。最小化
    宿主保留每 32 tick 的 8ms bounded flush 以兼容加载对话框。
  - 播放进度不再依赖 WPF `CompositionTarget.Rendering`：`AudioPlayerToolViewerViewModel` 在运行期
    订阅编辑器 `IRenderContext.OnRender`，根据 `RenderContext` 属性变化重新绑定；编辑器
    `RenderContext` 属性改为通知式属性，随上下文创建/释放更新订阅，避免 WPF 进入持续渲染循环。
- 验证：`dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug`、`dotnet build
  OngekiFumenEditor.sln -c Release`（25 个既有警告）、`OngekiFumenEditor.Benchmark` Release（34 个
  既有警告）均 0 error；`tests/bullet-placement --rendering-only`（Release）、`grid-placement` 262、
  `soflan-group-tree` 290、`hit-ranges` 几何、`sixlabors-removal` 47 通过；MCP e2e `1237/1238`
  （唯一失败为既有 `SoflanPatternMissingForIdleArea` 基线）。后台 Release 实例打开
  `fixture.nyagekiProj` 并播放/滚动/打开性能面板时主编辑区稳态约 60–64fps（通过宿主
  `PresentedFrameCount` 采样面板打开态为约 64fps），面板可正常显示并在关闭/重开编辑器后正确刷新
  空态/有上下文内容，且不拖慢主窗口；选中 Tap 后高亮像素正确更新；外部 `WM_NULL` ping 0–16ms；
  最小化实例 `openFast` 约 0.3s 完成。临时性能统计与探测脚本已清理，最终测试实例已停止。

### 2026-12-18：修复最小化后从任务栏恢复窗口时渲染停止（黑屏）

- 现象：通过标题栏最小化按钮最小化编辑器窗口后，经任务栏或 OS 级 `ShowWindow(SW_RESTORE)` 恢复，画布变黑且不再更新。
- 根因：标题栏最小化把 WPF `Window.WindowState` 设为 `Minimized`，经 `PortableWindowActivationService.SetWindowState` →
  `ProGpuWpfWindowHost.SetWindowState` 将宿主缓存 `_windowState` 设为 `Minimized`。经任务栏/OS 恢复只改变 GLFW 原生窗口状态；
  `SilkNetWpfWindowEventService`/`ProGpuWpfWindowHost` 未订阅 `IWindow.StateChanged`，WPF `WindowState` 与宿主
  `_windowState` 停留在 `Minimized`。`ShouldPumpNativeRender()` 与 `ContinuousRenderScheduler.IsContinuousRenderActive`
  因此永久为 false，`DoRender` 不再执行，恢复后的 swapchain 无新帧而显示黑屏。
- 修复：`OngekiFumenEditor/Utils/LibreWpfPortableHostBootstrap.cs` 的 `BoundedDispatcherFlushBridge` 在首次宿主 tick 订阅
  `SilkWindow`（`Silk.NET.Windowing.IWindow`）的 `StateChanged` 事件；原生状态为 `Normal`/`Maximized` 且 WPF/宿主仍为
  `Minimized` 时，在 Dispatcher 上同步 WPF `WindowState`（沿 `_OnWindowStateChanged` →
  `PortableWindowActivationService.SetWindowState` → `Host.SetWindowState` → `RequestRenderAndWakeNativeLoop` 恢复），
  必要时直接调用 `Host.SetWindowState`；宿主释放时取消订阅。未改动 `Dependences/LibreWPF` 子模块。
- 验证：`dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug --no-restore` 0 error；Debug 实例打开
  `tests/mcp-e2e/.tmp/fixture.nyagekiProj`（Ready），运行期脚本将 `Application.Current.MainWindow.WindowState` 设为
  `Minimized`（WPF/宿主均为 Minimized，`PresentedFrameCount` 停在 2），再用 Win32 `ShowWindow(SW_RESTORE)` 模拟任务栏恢复：
  WPF/宿主状态自动回到 Normal，`PresentedFrameCount` 在 0.8s 间隔采样为 396 → 450 → 504（约 67fps），`SkippedFrameCount=0`。

### 2026-12-18：修复拉伸窗口后最小化/恢复时尺寸回退到 1000x800

- 现象：拖动调整主窗口尺寸（如宽度 1000、高度拉伸到工作区高度 1032）后点最小化，再从任务栏或 Alt+Tab 恢复，
  窗口会回退到 1000x800（Gemini 主窗口的默认 `MainWindowRectWidth/Height`）。
- 根因：LibreWPF 便携模式下原生拖拽 resize 只更新 PresentationSource 与 `ActualWidth/ActualHeight`，不经过
  HwndSource 的 `WM_SIZE` 路径；`MainWindowView` 的 `Width/Height` 又 TwoWay 绑定到 `MainWindowViewModel`
  （默认 1000x800），导致 `Window.Width/Height` DP 停留在旧值。窗口从最小化恢复时 WPF 再次按旧 DP 应用客户端尺寸，
  把窗口拉回 1000x800。
- 修复：`OngekiFumenEditor/Utils/LibreWpfPortableHostBootstrap.cs` 的 `BoundedDispatcherFlushBridge` 在每个宿主 tick
  执行 `SynchronizeWpfOuterSizeFromNative()`：仅当 WPF/宿主窗口均为 `Normal`、可见且 Silk 原生状态为 `Normal` 时，
  等待 `ActualWidth/ActualHeight` 连续两 tick 稳定后，将偏差 >0.5 的 WPF `Window.Width/Height` 同步为实际外框尺寸
  （经 TwoWay 绑定回写到视图模型与退出保存值）；若同步触发客户区尺寸变化，则用原 `host.Width/Height` 恢复宿主客户区。
- 验证：`dotnet build OngekiFumenEditor/OngekiFumenEditor.csproj -c Debug --no-restore` 0 error；Debug 实例打开
  `fixture.nyagekiProj`，原生调整到 1000x1032 与 1200x900 后 WPF `Width/Height`、VM 绑定值与宿主尺寸一致；点击标题栏
  最小化按钮再经原生恢复，窗口保持 1200x900，状态 `Normal`，`PresentedFrameCount` 4675→4729 持续增长。

### 2026-12-19：ProGPU/LibreWPF 五项性能与架构优化及基准验证

1. **离屏渲染通道非阻塞释放、目标池化与共享设备零回读**：
   - `ProGPUOffscreenRenderLane.ReleaseTarget` 改为单向异步入队，移除调用线程 `ManualResetEventSlim.Wait()` 同步等待；
   - 活动窗口设备可用时离屏通道借用共享 `WgpuContext`，直接输出 GPU 纹理支撑的 `ProGPUImage`（按需惰性 `ReadPixels`），免除 `ReadPixels` + LOH `byte[]` + `WritePixels` 往返；无窗口设备时按 `(width, height)` 池化复用回读目标纹理；
   - `AudioPlayerToolViewerViewModel.WaveformBlocks` 复用同尺寸 `IOffscreenRenderContext` 与顶点列表；`ProGPUImage` 立即释放高斯模糊中间纹理并限制高亮缓存容量、清扫失效 `WgpuContext`；`ProGPURenderManagerImpl.Term()` 增加终止门控。
2. **`ProGPUStringDrawing` 字体解析去扫描与无锁缓存**：
   - 修正默认回退字体名 `"consola"` → `"Consolas"`，移除每次测量/绘制前遍历全部系统字体的 `GetDefaultHandle()` 与 `.ToLower()` 分配；
   - 通过 `ProgramSetting` 事件缓存字体与抗锯齿开关，使用并发字典缓存字体匹配、文本布局边界与画刷。
3. **`ProGPUDrawCommandListReplay` 实例复用与零分配折线/索引渐变网格**：
   - 控件与离屏通道各自复用 `ProGPUDrawCommandListReplay` 及画刷/画笔缓存；
   - `BuildLineSegments` 过滤双端 `alpha <= 0` 的透明桥接段；实线折线直接走 `DrawLine` / `SceneDrawingContext.PointBuffer` + `DrawPolyline` 零分配路径；≥64 段的连续渐变折线走 16 位索引抗锯齿 `VertexMesh2D` 单次提交。
4. **60Hz 宿主桥接与 `PortableWindow.GetHandle` 去反射**：
   - `LibreWpfPortableHostBootstrap` 将属性 setter、宿主方法与字段读取编译为强类型委托，`SilkWindow.IsEventDriven` 改为接口直调；
   - Gemini `PortableWindow.GetHandle()` 优先返回 `subclassedHandle` 并缓存编译表达式访问链。
5. **启动期 MEF PE 元数据预筛与 `.nyageki` 后台解析**：
   - Gemini `AppBootstrapper` 使用 `PEReader`/`MetadataReader` 跳过原生 DLL、`.resources.dll` 及未引用 `System.ComponentModel.Composition`/`Gemini`/宿主程序集的非插件 DLL，并避免父工作目录递归扫描；
   - `DefaultNyagekiFumenParser.DeserializeAsync` 移入 `Task.Run` 线程池配合 `SuppressUIThreadMarshaling()`。
6. **基准与回归验证**（`tests/progpu-perf-optimization-check` 26/26 通过）：
   - 竞争态离屏 `Dispose()`：`8.017 ms → 0.002 ms`；20 块 `2050x320` 波形烘焙：`55.24 ms → 29.72 ms`（无头池化 `42.59 ms`）、分配 `63.24 MB → 17.6 KB`，与无头回读逐像素 0 差异；
   - `MeasureString`（默认空字体）：`25614.8 ns (18408.9 B/op) → 2341.6 ns (0 B/op)`，自定义未知字体稳态 `251.0 ns (0 B/op)`；
   - `1280x720` 标准帧：合成命令 `648 → 449`、CPU 回放 `876.4 us → 371.3 us`、分配 `1.23 MB/f → 44.2 KB/f`，与基线逐像素 0 差异（`diffPx=0`）；800 段渐变帧：命令 `800 → 1`、分配 `404.9 KB/f → 182.6 KB/f`（像素差 `0.0020%`）；
   - 宿主 `RenderWakeup`：`641.3 ns (104 B/op) → 400.0 ns (0 B/op)`；`PortableWindow.GetHandle`：`448.8 ns (72 B/op) → 2.1 ns (0 B/op)`；
   - 启动 MEF 扫描：`3603.83 ms (23 异常) → 185.01 ms (0 异常)`，516 个部件与动态第三方子目录插件发现均通过；
   - 621 KB `.nyageki` 解析期间 UI 线程最大停顿：`386.30 ms → 6.47 ms`；
   - 既有回归 `bullet-placement --rendering-only`、`grid-placement` 262、`soflan-group-tree` 290、`hit-ranges`、`sixlabors-removal` 47 全部通过；后台最小化真实 Release 实例 MCP `openProject(fixture.nyagekiProj)` 耗时 `814 ms`，日志 0 错误。

### 2026-12-19：`PortableWindowPlacementStore` 改为 `Gemini.Properties.Settings` 配置读写

- `Dependences/gemini`：参照 `LanguageCode` 与 `MainWindowRect*` 的持久化方式，在 `Gemini.Properties.Settings`（`Settings.settings` / `Settings.Designer.cs` / `app.config`）新增用户配置项 `PortableWindowPlacements`；`PortableWindowPlacementStore` 改为直接读写 `Settings.Default.PortableWindowPlacements` 并调用 `Settings.Default.Save()`，移除独立 `%LOCALAPPDATA%\...\portable-window-placements.txt` 文件与硬编码目录名。
- `OngekiFumenEditor`：依托既有的 `ApplicationSettingsBaseInjector` 自动将 `Gemini.Properties.Settings.Default` 接入 `OverlayJsonSettingsProvider`，各子窗口位置统一写入便携 `config.json`（`Gemini.Properties.Settings.PortableWindowPlacements`），无需额外路径配置代码。

### 2026-12-19：全分支代码质量与架构审查重构及性能对比

1. **并发安全与资源生命周期加固**：
   - `ProGPUOffscreenRenderContext`：统一在 `stateGate` 下维护 `pending` 计数与 `idle` 事件切换，消除复用上下文时跨线程提交与完成的竞态死锁/早释风险，并在 `Dispose()` 中释放 `ManualResetEventSlim`；
   - `LibreWpfPortableHostBootstrap`：宿主关闭时立即解除 `SilkWindow.StateChanged` 事件订阅，并静态缓存次级窗口激活反射元数据。
2. **渲染核心层解耦与内存分配削减（`Kernel/Graphics/ProGPU`）**：
   - 移除 `ProGPUDrawCommandListReplay` 对 `Modules.FumenVisualEditor.Graphics.Drawing.DrawingTargetContext` 的反向模块依赖，删除遗留空壳适配器 `ProGPUOffscreenReplayContextAdapter`，回放与文本测量仅依赖 `IPerfomenceMonitor`；
   - 将 `Front/Back` 双缓冲槽位内聚到 `ProGPURenderContext`，移除 `ProGPURenderManagerImpl` 的 `contextSlots` 字典并补齐 `cachedRenderControlMap` 线程锁与标准 `ArgumentException` 校验；
   - 预计算视口变换并脏标记缓存 `BaseTransform`，按帧池化复用 `TexturePatch[]`；修正 `ProGPUStringDrawing.Draw` 在 `Underline | Strike` 组合样式下漏绘删除线的分支缺陷并缓存装饰画笔；
   - `ProGPURenderControl` 采用写时复制弱引用数组快照 + `PresentationSource` 变更驱动的 O(1) 宿主缓存，复用 `ProGPUCanvasTextureLease`，并修正高分屏非整数 DPI 下的逻辑尺寸截断与物理像素取整。
3. **`PortableWindow` 跨平台/模板修正、零魔法字符串 MEF 发现与 XAML 命名空间统一**：
   - `Gemini` `AppBootstrapper`：移除 `ShouldInspectDllForMef` 硬编码的库名前缀与目录名黑名单字符串，改为纯 ECMA-335 元数据规范判定（`!peReader.HasMetadata` 过滤原生库、`!assemblyDef.Culture.IsNil` 按 ECMA-335 II.22.2 过滤多语言卫星资源库）配合以 `typeof(ExportAttribute).Assembly` / `typeof(AppBootstrapper).Assembly` / `SelectAssemblies()` 为种子的 `AssemblyReferences` 可达闭包传播（天然支持直接 `[Export]` 与多跳 `[InheritedExport]` 契约扩展且与目录枚举顺序无关），并精简 `PopulateAssemblySourceUsingAssemblyCatalog` 释放临时 `AssemblyCatalog`；
   - `Gemini` `PortableWindow`：所有 Win32 P/Invoke 均增加 `OperatingSystem.IsWindows()` 守卫；模板补齐 `NonActiveWindowTitleBrush` 绑定（`SplashScreenView` 同步设置透明失焦标题栏）、无图标窗口自动折叠 `TitleIcon` 空白占位、`ResizeMode.CanMinimize` 禁用最大化按钮；清理 `SettingsView.xaml.cs` 双重 BOM；
   - 统一清理主仓库 25 个 `.xaml` 与 `Gemini` 2 个 `.xaml` 中遗留的 `xmlns:mah` / `xmlns:mahapps` 前缀为标准 `xmlns:gemini="http://schemas.timjones.io/gemini"` / `xmlns:controls`，移除 `Vector2ExtensionMethod` 恒等扩展与 `OngekiFumenEditor.csproj` 重复属性。
4. **重构前后实测对比与回归结果**：
   - 启动期 MEF 扫描：稳态 `208.69 ms`（构建后首启 `281.22 ms`，较初始基线 `3603.83 ms` 提速约 13–17×，首机异常 `23 → 0`，516 个部件完全一致）；
   - `HasActiveRenderControls`：`439.9 ns (128 B/op) → 39.8–41.0 ns (0 B/op)`；
   - `1280x720` 标准帧回放：CPU `413.5 us/f → 318.7 us/f`，每帧分配 `44,192 B/f → 18,080 B/f`，与基线逐像素 0 差异（`diffPx=0`）；
   - `tests/progpu-perf-optimization-check` **50/50**（含零魔法字符串校验、二跳 `[InheritedExport]` 动态插件发现、卫星/无关库零加载校验、全部无参 `PortableWindow` XAML BAML 实例化验证）及 5 套既有回归套件全部通过。

### 2026-12-19：全分支 30 项 Bug 深度审查修复与全量验证

1. **ProGPU 跨线程 `WgpuContext.RenderLock` 同步与离屏/缓存加固**：
   - `ProGPURenderControl.PresentCommands`、`ProGPUOffscreenRenderContext.RenderCore`、`ProGPUImage` 上传/高亮/`ReadPixels` 与资源释放统一按 `RenderLock → ProGPUImage.gate` 锁序同步；借用窗口设备失效时自动回退无头渲染，队列空闲时及时释放已关闭窗口上下文；
   - `ProGPUOffscreenRenderContext.Dispose()` 在重新获取 `stateGate` 后释放 `ManualResetEventSlim`，`Finish()`/`Loop()` 补齐异常兜底；无头池化目标在 `CleanColor == null` 时始终清屏防脏像素残留；
   - `ProGPUImage` 改按 `WgpuDeviceIdentity` 缓存消除次级窗口重复上传与上下文滞留；高亮缓存改为真 LRU + 帧后延迟淘汰 + 着色器失败节流，并修复 `HighlightShader` 预乘 RGB 平方偏暗（升级 `HighlightShaderKey` 为 `v2`）；`RemoveRenderContext` 改为先 `StopRendering()` 再清理槽位。
2. **ProGPU 绘制、控件与 `CommonDrawingBase` 缺陷修复**：
   - `ProGPUStringDrawing` 修正 `DrawText` 重复叠加 `Font.Ascender` 偏移及 OpenType `UnderlinePosition` 符号反转，补齐多行 `\n` 度量；
   - `ProGPUDrawCommandListReplay` 修正短渐变折线 `LinearGradientBrush` 坐标变换、HiDPI `DrawBeam` 缩放与 `TextureWrapT.Repeat` 平铺、接入 `currentProjectionMatrix`、去除高亮 `sigma` 重复缩放并防 `NaN`/`Infinity`；
   - `ProGPURenderControl` 引入引用计数 `RefCountedGpuTexture` / `ProGPUCanvasTextureLease`、修复 `MatchesHost` 浮窗切宿主后回退旧 `boundHost`、修复 `LimitFPS > 0` 缩放黑屏闪烁；修正 `CommonDrawingBase` 矩阵栈底守卫写反。
3. **波形面板与便携宿主桥接修复**：
   - `AudioPlayerToolViewerViewModel` 将波形图块代数、释放标志与缓存全量纳入 `waveformBlocksLock`，补齐 `DrawCommandList` 异常归还、`SuspendWaveformRuntime()` 显存立即释放与非阻塞离屏释放，以及 `Render()` 非正视口守卫；
   - `LibreWpfPortableHostBootstrap` 双向同步 `Normal`/`Minimized`/`Maximized` 三态，窗口关闭时完全解绑 `UpdateTick`/`RenderWakeupRequested`/`SilkWindow` 事件，外框同步改用 `SetCurrentValue`。
4. **`Gemini` `PortableWindow`、`AppBootstrapper` 与源码构建/发布脚本修复**：
   - `PortableWindow` 修复最大化 `WM_NCCALCSIZE` 四边裁切、`WM_NCDESTROY` 自卸载、HiDPI `Left/Top` 物理像素漂移、断屏失屏工作区钳制、最大化/最小化保存保护、`Show*Button`/`IsCloseButtonEnabled` 标题栏与系统菜单权限同步、顶边缩放热区避让标题按钮与 `GetHandle()` 按实例回退；`PortableWindowPlacementStore` 写盘失败回滚缓存；`Generic.xaml` 恢复原生 `ResizeBorderThickness="6"`；
   - `Gemini.AppBootstrapper` 修复盘符根目录 `IsAncestorDirectory` 误触发全盘扫、按目录深度优先顶层程序集、移除 `GetInstance` 死循环并加固 `OnExit`；
   - 修复 `scripts/build-librewpf-source.ps1` 联接检测路径，在 `scripts/LibreWpfSourceDependencies.props` 增加 `IncludeLibreWpfSourceAssetsInPublish` 目标将 `DirectWriteForwarder.dll`、`LibreWPF.FluentSymbols.ttf` 与原生运行时 DLL 纳入 `dotnet publish`。
5. **验证结果**：
   - `OngekiFumenEditor.sln` Release 与主项目 Debug 均 0 error；
   - `tests/progpu-perf-optimization-check` **80/80** 通过；实测 `dotnet publish` 全部必需原生/混合/字体资产齐全无冲突；既有 5 套回归套件全数通过。
