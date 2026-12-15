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
