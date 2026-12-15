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
