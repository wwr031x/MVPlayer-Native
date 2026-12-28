# macOS / 跨端增量：账号登录页「网络与接口自检」（2026-12-28）

## 1. 解决的问题

用户端反馈「安卓四个平台一个都登录不了」「搜索出来的歌曲封面拿不到」。这类问题此前只能靠猜：DNS/代理不通、二维码接口失败、轮询通道不对、搜索主通道 500、封面 CDN 拒绝 UA/Referer，任意一环坏掉，界面表现都是「登录不了 / 没有封面」。

`lib/core/net_doctor.dart` 与 `lib/screens/net_doctor_page.dart` 早已写好，但**没有任何入口引用**（`grep NetDoctor lib --include=*.dart` 只命中自身），等于一个空壳页面。本次把它真正接进产品，并改成可离线单测的结构。

## 2. 改动

| 文件 | 改动 |
|---|---|
| `lib/core/net_doctor.dart` | 引入可注入钩子 `authOf` / `platformOf` / `coverFetch`（默认仍走 `AuthProviderRegistry` / `PlatformRegistry` / `httpGet`），新增 `DoctorCover`、`coverRefererFor(String url)` 静态方法，把原来内联的 Referer 推导抽出来，便于单测与复用 |
| `lib/screens/net_doctor_page.dart`（新增文件，此前未被引用） | 进入即自动跑，逐项实时插入结果行（`onLine` 回调）、显示单项耗时会、全部跑完显示「全部通过 / N 项异常」，右上「复制报告」把带耗时的纯文本报告写入剪贴板 |
| `lib/screens/account_login_page.dart` | 「扫码登录」与「粘贴 Cookie」两个 Tab 底部都加入 `_buildDoctorEntry`：卡片标题「网络与接口自检」+ 「开始自检」按钮，点击 `push(NetDoctorPage)` |
| `test/net_doctor_test.dart`（新增） | 12 项离线单测：四平台全绿 17 行、取码失败不再轮询、轮询失败、搜索抛异常、封面 403、封面 <=64B 拦截页、取图异常不抛出、Referer/Accept 请求头、`onLine` 顺序、`coverRefererFor` 域名映射、`reportLine` 格式、`toReport` 标题/时间/行数 |

## 3. 自检跑了什么

对四个平台各跑四项，全部带真实耗时：

1. **取二维码**：`createQrChallenge()` → 记录 key 前缀、服务端 PNG 字节数、是否有可本地渲染的 `qrData`
2. **轮询一次**：`pollQrChallenge()` → `phase` 必须是 waiting/scanned 才算通过（confirmed 之外的通道错误会直接暴露成 FAIL）
3. **搜索**：`search('周杰伦', limit: 2)` → 0 条或抛异常都算 FAIL（QQ 走三级兜底时耗时会明显偏高，能直接看出主通道是否 500）
4. **封面取图**：与界面同一条链路（浏览器 UA + 按域名 Referer）拉图片，非 200 或 <=64B（拦截页）判 FAIL

报告格式（可直接复制发给开发者）：

```
MVPlayer 网络自检报告
时间：2026-12-28T18:30:52.334603
[OK] 运行环境 · 0ms · linux Linux 6.6.95...
[OK] 网易云 · 取二维码 · 303ms · key=33880da5-0… png=0B data=有
[OK] 网易云 · 轮询 · 312ms · phase=QrPhase.waiting msg=等待扫码
[OK] 网易云 · 搜索 · 611ms · 2 条 · 想你就写信 (Live)
[OK] 网易云 · 封面 · 304ms · 48809B · https://p1.music.126.net/...
...
```

## 4. 实测结果（真实网络，Flutter Linux 桌面端实跑）

在云主机上用同一份 Dart 代码构建 Linux 桌面端并真实运行（Windows/macOS 之外的对照环境），从「设置 → 账号登录 → 网易云」进入登录页，点「开始自检」：

| 平台 | 取二维码 | 轮询 | 搜索 | 封面 |
|---|---|---|---|---|
| 网易云 | 303ms（key+qrData） | 312ms | 611ms · 2 条 | 304ms · 48809B |
| QQ 音乐 | 321ms（服务端 PNG 437B） | 255ms | 6200ms · 2 条（三级兜底） | 233ms · 21315B |
| 酷狗 | 387ms | 367ms | 498ms · 2 条 | 197ms · 29970B |
| 汽水音乐 | 1334ms（PNG 13683B） | 907ms | 1363ms · 2 条 | 1252ms · 911265B |

结论：四平台「取二维码 / 轮询 / 搜索 / 取封面」在本环境下全部通过；报告可通过「复制报告」原样取出（剪贴板实测 1488 字节）。

## 5. 验证状态

- `flutter analyze` → `No issues found!`
- `flutter test` → `+101: All tests passed!`（原 89 项 + 新增 12 项）
- 真实运行：Linux 桌面端实跑，界面/交互/网络链路均为真实进程
- 未验证：macOS 真机与 Android 真机上的点击链路（本环境无 macOS/无可用模拟器）；用户端账号风控类失败仍需用户本人扫码复现，自检报告正是为此准备
