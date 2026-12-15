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
