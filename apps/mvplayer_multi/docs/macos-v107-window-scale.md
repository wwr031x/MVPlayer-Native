# 增量说明（2026-12-27）：对齐 Windows v1.0.7 整窗等比缩放

> 本文是 `docs/macos-parity-gap.md` 第 11/12 节的增量补充；差距清单第 1.2 行已在本分支更新为「整窗等比缩放 + 字号缩放」。

官网 `website/index.html` 标注的最新测试版为 v1.0.7，新增点为「整窗与字体等比例缩放」：拖动窗口右下角握把或边缘改变大小时，标题栏、页面、设置面板、按钮图标与全部文字按同一比例放大/缩小。此前跨端只做了文字缩放（`fontScale` 85%–135% 走 `MediaQuery.textScaler`），**图标、间距、控件尺寸不跟随**，属于 1.2 项未对齐的部分。

补齐实现 `lib/core/ui_scale.dart`：

| 组成 | 说明 |
|---|---|
| `windowScaleSupported` | 仅 macOS 桌面端启用（`!kIsWeb && Platform.isMacOS`），移动端继续走屏宽自适应，避免整屏被整体缩小 |
| `computeWindowScale(Size)` | 以 Win 端默认主窗口 1280×800 为设计基准，取较短边比例（16:9/16:10 窗口都不裁切），clamp 到 0.85–1.4；`Size.zero`/负数回落 1.0 |
| `WindowScaledSurface` | 子树逻辑视口 = 真实窗口 / scale，再由 `FittedBox(BoxFit.contain)` 还原，因此布局尺寸、图标、间距、文字与鼠标命中区域共用同一比例；`fontScale` 仍叠加在 `textScaler` 上（整窗缩放已物理放大文字，不重复相乘） |

接线位置：`lib/main.dart` 的 `MaterialApp.builder` 由原来的 `MediaQuery(textScaler:)` 换成 `WindowScaledSurface(fontScale: app.fontScale, enabled: windowScaleSupported)`；比例 ≈1 时直接返回原子树，避免无谓的 FittedBox 层。对话框/菜单挂在同一个 Navigator 下，随之等比缩放。

验证：`test/window_scale_test.dart` 9 项（比例计算 6：基准 1.0、1600×1000→1.25、960×640→下限 0.85、3840×2160→上限 1.4、1280×720→0.9 不裁切、零/负尺寸回落；组件 3：放大窗口整体铺满无溢出、关闭时无 FittedBox、字号缩放仍生效）。本地 `flutter analyze` → `No issues found!`，`flutter test` → `+89: All tests passed!`。

## 2. 为什么不把 Windows 端 C# 直接编译到 macOS

按仓库实测：Windows 端 78 个 `.cs`、40,726 行，其中 `src/UI` 16,750 行、`src/Player` 7,243 行几乎全部绑定 Windows API——`System.Drawing` 90 处、`System.Windows.Forms` 39 处、WASAPI 22 处，`DllImport` 覆盖 `winmm`/`kernel32`/`mfplat`/`winsqlite3`/`bcrypt`/`user32`/`ole32`/`mfreadwrite`，另有 WebView2 2 处。WinForms 官方只支持 Windows，「改个语言」实际等于换 Avalonia/MAUI 重画全部 UI，并把音频管线（WASAPI→CoreAudio）与插件宿主（DLL 加载→跨端等价实现）整体重写，最终维护三套代码而非两套。因此跨端采取「Win 端行为为唯一基准、Flutter 单份共享 Dart + 平台通道」的路线：平台相关能力收敛在 `lib/core/platform_services.dart`（窗口/音频设备/系统信息/桌面歌词/电源事件），共享 Dart 改动最小且 iOS/Android 复用。
