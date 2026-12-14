# 第三方代码与许可归档

本目录存放**不参与编译、不进入发布包**的第三方参考代码与许可说明。

## OfflineBeatAnalyzer（Mineradio，GPL-3.0-only）

- 来源仓库：https://github.com/XxHuberrr/Mineradio-paused （原 `XxHuberrr/Mineradio`，已停止更新）
- 参考文件：`dj-analyzer.js`（离线节拍 / 段落分析）。
- 另有 `qishui-auth-v6.js`、`qishui-qr-login.js` 仅通过网络阅读用于登录机制调研，**未复制进产品源码**。
- 归档文件：`OfflineBeatAnalyzer.Mineradio-GPL3.cs.txt`
- 处置时间：2026-12-12

### 为什么移出 `src`

该 C# 文件是对 Mineradio `dj-analyzer.js` 的逐算法移植：onset 检测、自适应阈值、BPM/相位网格、段落步进、拍点分类等的结构、数值常量与命名均与原实现对应。GPL-3.0 下，衍生作品若随闭源软件分发，需要按 GPL 提供对应源码并保留许可声明，与当前闭源发布计划冲突。

移出前已全仓检索确认：该文件**没有任何调用方**，未接入播放或可视化，仅因 `build.ps1` 的 `/recurse:src\*.cs` 被编译进 exe。因此移出不影响现有功能。

### 重要说明

- 仅修改文件头注释，或声称“按思路重写、未复制”，**不能**改变其作为衍生作品的法律性质；本项目未采用该表述。
- 本说明是工程层面的风险记录，不构成法律意见；正式发布前建议由法务确认。

### 若将来要在闭源版本中使用离线节拍

可选路径（任选其一）：

1. 使用 MIT / BSD / Apache-2.0 等宽松许可的节拍分析库或实现，并保留其许可声明；
2. 由**未接触过**上述 GPL 源码的开发者，基于通用数字信号处理知识独立实现（净室），并保留独立开发过程证据；
3. 将相关代码按 GPL-3.0 开源，随产品提供完整对应源码与许可文本。

若选择开源分发：把 `.cs.txt` 移回 `src/Player/OfflineBeatAnalyzer.cs`，保留文件头来源与 GPL 声明，并在发布包中附带 GPL-3.0 许可证全文及对应源码。
