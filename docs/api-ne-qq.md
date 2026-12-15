# 网易云 / QQ 音乐 平台接口规格（C# 重写版）

> 目标：把 Electron 版 MVPlayer 后端里两个平台的全部数据接口，整理成 C# 可以照着实现的形式。
> 每个接口都写清：**方法 + 完整 URL（含真实 query 取值）→ 必需请求头（一字不差）→ 请求体（网易云注明 weapi 加密 / 明文 /api/）→ 响应字段路径 → 映射到 Track/Playlist 的哪个属性 → 坑与降级**。
>
> 来源分三类，正文里分别标注：
> - **[E]** Electron 源码里已实现（`app/server/*.mjs`），行为按源码描述；
> - **[实测]** 本鱼在 2026-11-14 用真实登录态直接打平台接口验证过（脚本在 `C:\Users\User\Downloads\deepseek\probe-neqq\`）；
> - **[新方案]** Electron 版没做、由本次实测补出来的方案。
>
> 实测账号：
> - 网易云：`userId=10019437820`（昵称「该民航」，vipType=110，黑胶 VIP）；
> - QQ 音乐：微信扫码登录，`uin=1152921505387254021`（19 位 wxuin），2026-11-03 建立的新空账号，`musicKey` 长 99。该票据**可读歌单/可播放免费曲，但写接口与最近播放在本机一律 `req_0.code=1000`**，原因见 §2.9/§2.10。
>
> 相关文档：`D:\MVPlayer-Native\docs\api-spec.md` 已有 weapi 加密的完整 C# 代码与四平台总览，本文不重复贴大段实现，只写接口契约与差异。

---

## 0. 通用约定

### 0.1 统一数据模型（C# 建议直接用 record）

```csharp
record Track(
    string Source, string Id, string MediaMid, string Name,
    string[] Artists, string Album, string AlbumId,
    string PicUrl, long DurationMs, int Fee);   // Fee: 0 免费 / 1 付费或 VIP

record Playlist(
    string Source, string Id, string Name, string Cover,
    int TrackCount, string Creator, string Description, long UpdatedAt);

record Profile(
    string Source, bool LoggedIn, string UserId, string Nickname,
    string Avatar, bool Vip, bool PlaybackReady, string Note);
```

- `DurationMs` 统一毫秒。**QQ 的 `interval` 是秒**，必须 ×1000；网易云 `dt` 本来就是毫秒。
- `Fee` 只做「是否可能付费」提示，不决定能不能播；能不能播以取流结果为准。
- `Id`：网易云是数字歌曲 id；QQ 是 songmid（字符串，26 位左右）。
- `MediaMid`：QQ 专用，取流文件名要用；网易云忽略（置空或等于 Id）。

### 0.2 能力矩阵（本次结论）

| 能力 | 网易云 | QQ 音乐 |
|---|---|---|
| 搜索 | ✅ [E][实测] | ✅ [E][实测] |
| 播放取流 | ✅ [E][实测] | ✅ [实测]（免费曲 C400 可播，VIP 曲无地址） |
| 歌词 | ✅ [E][实测] | 🆕 [实测]（fcgi / musicu 双通道） |
| 我的歌单 | ✅ [E][实测] | ✅ [E][实测]（空账号只有「我喜欢」） |
| 歌单详情 | ✅ [E][实测] | ✅ [E][实测]（单页上限 100，可翻页） |
| 每日推荐歌曲 | ✅ [E][实测]（44 首） | 🆕 [实测]（30 首，走 510 卡片） |
| 每日推荐歌单 | 🆕 [实测]（20 个） | —（QQ 无对应概念，用推荐歌单代替） |
| 收藏 / 我喜欢（读） | 🆕 [实测]（likelist 700 个 id） | ✅ [E][实测]（dirId=201，当前 0 首） |
| 收藏 / 我喜欢（写） | ✅ [E]（`/api/like`） | ⚠️ 方案已定位（签名通道），本机票据 `req=1000` 未写成功 |
| 最近播放（读） | 🆕 [实测]（`play/record` 100 条） | ⚠️ 模块/参数已知，本机票据 `req=1000`，未验证 |
| 最近播放（上报） | 🆕 [实测]（`feedback/weblog` code 200） | —（QQ 由服务端记录，无客户端上报接口） |
| 云盘 | 🆕 [实测]（列表 4 条） | —（无此概念） |
| 登录 | ✅ 扫码 + cookie [实测] | ✅ cookie 抓取 + 本地判定 [E][实测] |

### 0.3 错误处理总则

- 网易云：`code` 为 200 或 800 视为成功；`301`/`-460` 多为登录态失效；`400` 参数错误；其余按 `message/msg` 抛错。扫码接口的 801/802/803/800 是**业务状态码**，不能当错误。
- QQ：先看顶层 `code`（必须 0），再看 `req_0.code`（必须 0）。`500003` = module 不存在；`40000` = 参数错误；`1000` = 无登录态/无权限（本机实测写接口与最近播放都是它）；`104003` = 无版权或该音质需 VIP；`104009` = 该音质文件不存在（换格式重试）。
- 所有平台请求都带 10–20 秒超时；歌词额外加 8 秒软超时；失败一律「降级为空数据 + 原因」，不要把异常抛到 UI 线程。

---

## 1. 网易云音乐（NE）

### 1.0 请求骨架（所有 weapi 接口共用）

**Base**：`https://music.163.com`

**请求头（一字不差）**

| Header | Value |
|---|---|
| `User-Agent` | `Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36` |
| `Referer` | `https://music.163.com/` |
| `Origin` | `https://music.163.com` |
| `Cookie` | `os=pc; appver=2.9.7; channel=netease; __remember_me=true; ` + 登录 cookie（`MUSIC_U`、`__csrf`、`NMTID`，以及 `MUSIC_A_T`/`MUSIC_R_T` 等全部原样） |
| `Content-Type` | `application/x-www-form-urlencoded` |

> Cookie 前缀四项是 Electron 版写死的「客户端身份」，不要省；`os=pc` 影响部分接口返回 PC 版数据。

**加密（weapi）**

- `params = Base64(AES-128-CBC-PKCS7(AES-128-CBC-PKCS7(json, "0CoJUm6Qyw8W8jud"), secret))`
  - `json` 是明文业务体，**自动追加 `csrf_token`**；
  - `secret` = 8 字节随机数的 16 位十六进制字符串（16 个 ASCII 字符）；
  - IV 固定 `0102030405060708`。
- `encSecKey = RSA(secret 字符反转 → 大端 → e=65537 mod n)`，十六进制补足 256 字符。
  - n = `00e0b509f6259df8642dbc35662901477df22677ec152b5ff68ace615bb7b725152b3ab17a876aea8a5aa76d2e417629ec4ee341f56135fccf695280104e0312ecbda92557c93870114af6c9d05c4f7f0c3685b7a46bee255932575cce10b424d813cfe4875d3e82047b97ddef52741d546b8e289dc6935b3ece0462db0a22b8e7`
  - 前导 `00` 只是符号位，C# `BigInteger` 解析时注意字节序。
- 请求体：`params=<urlencode(params)>&encSecKey=<urlencode(encSecKey)>`。
- URL：`https://music.163.com<path>?csrf_token=<urlencode(csrf)>`；`csrf` 取 cookie 的 `__csrf`，没有就空串（`?csrf_token=`）。
- C# 现成实现见 `api-spec.md §3.1`；本文只要求：**每个 weapi 请求都必须带 csrf_token（体 + query 两处）**。

**明文接口**：路径以 `/api/` 开头，`Content-Type` 仍是 `application/x-www-form-urlencoded`，body 直接 `type=1` 这种表单，不加 csrf、不加密（扫码登录专用）。

**Cookie 维护**：每个响应都读 `Set-Cookie` 并合并进本地 jar（Electron 的 `absorbSetCookie` 逻辑）。网易云会在任意 weapi 响应里刷新 `__csrf`/`MUSIC_U` 的有效期。

---

### 1.1 登录：扫码 + cookie

#### 1.1.1 创建二维码 key（明文 /api/）

- **方法 / URL**：`POST https://music.163.com/api/login/qrcode/unikey`
- **请求头**：§1.0 的头（`Content-Type: application/x-www-form-urlencoded`），Cookie 用当前 jar（未登录也要带那四项前缀）。
- **请求体（明文表单）**：`type=1`
- **响应**：`{"code":200,"unikey":"<36 位字符串>"}`
- **映射**：二维码内容 = `https://music.163.com/login?codekey=<unikey>`，交给本地 QR 生成库画图。
- **实测**：`code=200`，`unikey` 长度 36。
- **坑**
  - 必须走 `/api/` 明文。`/weapi/login/qrcode/unikey` 也能建，但轮询时会把 801/802 当错误抛掉，且确认登录只回 800，表现为「授权完就过期」。
  - 每次创建都会让旧 key 失效；轮询期间不要重复创建。
  - unikey 有效期约 5 分钟（过期后 800），UI 要能重新生成。

#### 1.1.2 轮询扫码状态（明文 /api/）

- **方法 / URL**：`POST https://music.163.com/api/login/qrcode/client/login`
- **请求头**：同 1.1.1
- **请求体（明文表单）**：`key=<unikey>&type=1`
- **响应**：`{"code":801|802|803|800,"message":"..."}`
- **状态机（照抄 Electron 注释）**
  - `801` → `waiting`（等待扫码）；实测 `message="等待扫码"`。
  - `802` → `scanned`（已扫码，待确认）。
  - `803` 或 `200` → **成功**；此响应的 `Set-Cookie` 里带 `MUSIC_U` 等，先落 jar，再调 1.1.3 复核账号。
  - `800` → 可能只是「已被别的轮询吃掉 803」，**先调账号接口**：有 profile 就当成功，否则才是 `expired`。
  - 其他 → 按 waiting 处理（不要报错）。
- **坑**
  - 803 只返回一次，多个轮询并发时只会有一个拿到；Electron 用「800 再复核」兜底，C# 建议单飞轮询（同一个 key 同时只有一个请求）。
  - 必须保存 803 的整组 Set-Cookie；只存 `MUSIC_U` 也能用，但 `__csrf` 缺失会导致后续 weapi 的 csrf 为空，部分写接口会失败。

#### 1.1.3 账号信息 / 登录判定

- **方法 / URL**：`POST https://music.163.com/weapi/w/nuser/account/get?csrf_token=<csrf>`
- **请求头**：§1.0
- **请求体（weapi）**：`{}`（加密后仍会带 `csrf_token`）
- **响应**：`{"code":200,"account":{...},"profile":{"userId":10019437820,"nickname":"该民航","avatarUrl":"...","vipType":110,...}}`
- **映射**：`userId → Profile.UserId`，`nickname → Nickname`，`avatarUrl → Avatar`，`vipType>0 → Vip=true`。
- **实测**：`code=200`，`profile.userId=10019437820`，`vipType=110`。
- **坑**：未登录时 `profile` 为 `null`（code 仍可能是 200），**不能只看 code**。Electron 缓存 15 秒，C# 建议同样短缓存，避免首页/登录面板/播放同时打三次。

#### 1.1.4 登出

- **方法 / URL**：`POST https://music.163.com/weapi/logout?csrf_token=<csrf>`
- **请求体（weapi）**：`{}`
- **响应**：`code=200`。
- **降级**：忽略网络错误，本地清空 cookie jar 与账号缓存即可。

#### 1.1.5 cookie 复用 / 导入（Electron 版未实现路由）

Electron 只有 `POST /api/login/import {src,cookie}`，且只支持 `qq`/`kg`，**网易云没有导入入口**。C# 需要自己补：

1. 用户粘贴一整条 `Cookie` 字符串（从浏览器 F12 复制）。
2. 至少要有 `MUSIC_U`；`__csrf` 有就一起存。
3. 若缺 `__csrf`：先 `GET https://music.163.com/`（带该 Cookie），从响应 `Set-Cookie` 里收集 `__csrf`；再调 1.1.3 验证。若仍拿不到，用空 csrf 试调 1.1.3，能拿到 profile 就可用。
4. 存盘：`{ MUSIC_U, __csrf, NMTID, ... }` 原样 JSON，等同 Electron 的 `session.json`。
5. 日志脱敏：不要把 `MUSIC_U` 打进日志。

---

### 1.2 搜索

- **方法 / URL**：`POST https://music.163.com/weapi/cloudsearch/pc?csrf_token=<csrf>`
- **请求头**：§1.0
- **请求体（weapi 加密，明文 JSON 如下）**

```json
{"s":"周杰伦","type":1,"limit":30,"offset":0,"total":true,"csrf_token":"<csrf>"}
```

- **响应关键路径**
  - `result.songCount` → 总数（实测 274）
  - `result.songs[]` → 歌曲数组
- **字段映射**

| 响应路径 | 映射 |
|---|---|
| `songs[].id` | `Track.Id` |
| `songs[].name` | `Track.Name` |
| `songs[].ar[].name`（数组） | `Track.Artists[]` |
| `songs[].al.name` | `Track.Album` |
| `songs[].al.id` | `Track.AlbumId` |
| `songs[].al.picUrl` | `Track.PicUrl` |
| `songs[].dt` | `Track.DurationMs`（已是毫秒） |
| `songs[].fee` | `Track.Fee`（0 免费 / 1 VIP / 4 购买专辑等，只做提示） |
| `songs[].mv` | MV id（本项目暂不用） |

- **实测**：`code=200`，`result.songCount=274`，首条字段齐全。
- **坑 / 降级**
  - `type:1` 是单曲；`type:10` 专辑、`1000` 歌单、`1002` 用户，别混。
  - 主接口失败（超时/风控）时回退老接口：`POST /weapi/v1/search/get`，**同样的 body**；响应结构是 `result.songs[]`，但没有 `songCount`（用 `result.songCount` 不存在 → 置 0 或按 `songs.Count`）。
  - `limit` 建议 ≤100，`offset` 深翻页会被限；搜索页最多给到 1000 条就够。
  - 歌名里含 `&`/`+` 时 JSON 编码即可，不要手动拼 query。

---

### 1.3 歌曲详情（批量）

- **方法 / URL**：`POST https://music.163.com/weapi/v3/song/detail?csrf_token=<csrf>`
- **请求体（weapi）**

```json
{"c":"[{\"id\":\"1901371647\"}]","csrf_token":"<csrf>"}
```

> `c` 是**字符串**，内容是一个 JSON 数组；id 用字符串包起来。这是最容易写错的地方。

- **响应**：`songs[]`，字段同 1.2 的 `songs[]`（`ar/al/dt/fee`）。
- **映射**：同 1.2。
- **坑 / 降级**
  - `c` 写成数组（而不是字符串）会 400 或空结果。
  - 单次建议 ≤100 个 id；批量失败就退化成逐首搜索补数据。
  - 下架歌曲不会出现在 `songs[]`，要按请求 id 对齐。

---

### 1.4 播放取流

- **方法 / URL**：`POST https://music.163.com/weapi/song/enhance/player/url/v1?csrf_token=<csrf>`
- **请求体（weapi）**

```json
{"ids":"[3312638623]","level":"exhigh","encodeType":"aac","csrf_token":"<csrf>"}
```

> `ids` 也是**字符串**，内容为 JSON 数组（数字 id）。

- **响应关键路径**：`data[0]`：

| 字段 | 含义 / 映射 |
|---|---|
| `id` | 歌曲 id |
| `url` | 播放地址；`null` = 不可播 |
| `br` | 实际码率（实测 exhigh 为 256005） |
| `size` | 字节数 |
| `type` | 容器（实测 `m4a`；`encodeType:"mp3"` 时给 mp3） |
| `level` | 实际档位（`standard`/`higher`/`exhigh`） |
| `fee` | 计费类型 |
| `freeTrialInfo` | 非 null = 只有试听片段（VIP 曲未登录/非会员） |

- **实测**：`code=200`，`data[0]={br:256005,type:"m4a",level:"exhigh",freeTrialInfo:null,url:"http://m801.music.126.net/..."}`（黑胶账号）。
- **坑 / 降级**
  - 档位：`standard`(128k) / `higher`(192k) / `exhigh`(320k，AAC 实际 256k)；从高到低依次重试，取第一个有 `url` 的。
  - `url` 可能是 `http://`，C# 播放器要允许明文 HTTP；也可在下载/代理层转 https。
  - VIP 曲在非会员下常见「`url` 为 null 但 `freeTrialInfo` 有值」→ UI 标「试听 30 秒」；完全无 url 才标「不可播」。
  - Electron `/api/url` 缓存 4 分钟；C# 建议同样缓存，但**播放失败要立刻清缓存重取**。
  - 不要用外链 `https://music.163.com/song/media/outer/url?id=xxx.mp3`（会被 302 到 404，且音质不可控）。

---

### 1.5 歌词

- **方法 / URL**：`POST https://music.163.com/weapi/song/lyric?csrf_token=<csrf>`
- **请求体（weapi）**

```json
{"id":"3312638623","lv":-1,"kv":-1,"tv":-1,"rv":-1,"csrf_token":"<csrf>"}
```

- **响应关键路径**
  - `lrc.lyric` → 原文 LRC（实测 704 字符）
  - `tlyric.lyric` → 中文翻译 LRC（可能空）
  - `klyric.lyric` → 逐字/卡拉 OK LRC（可能空）
  - `romalrc.lyric` → 罗马音（可能空）
  - `nolyric:true` / `uncollected:true` → 无歌词 / 未收录
- **映射**：`lrc → 主歌词`；`tlyric → 翻译行`（按时间轴跟主歌词合并）；`klyric` 优先做逐字高亮；空则回退纯文本。
- **坑 / 降级**
  - 纯音乐返回 `nolyric:true` 且 `lrc.lyric` 为空 → UI 显示「纯音乐，请欣赏」。
  - **接口偶发极慢**：Electron 实测单曲卡过 14s、163s。必须 `Task.WhenAny(task, Task.Delay(8s))`，超时先返回空歌词并标 `noLyric`，后台可继续补。
  - 失败的结果不要缓存（下次可能就好了）；成功结果缓存 500 条，按 id 命中。
  - `lv:-1` 表示取最新版本；不要传 0。

---

### 1.6 我的歌单

- **方法 / URL**：`POST https://music.163.com/weapi/user/playlist?csrf_token=<csrf>`
- **请求体（weapi）**

```json
{"uid":10019437820,"limit":100,"offset":0,"includeVideo":true,"csrf_token":"<csrf>"}
```

- **响应关键路径**：`playlist[]`
- **映射**

| 路径 | 映射 |
|---|---|
| `playlist[].id` | `Playlist.Id` |
| `playlist[].name` | `Playlist.Name` |
| `playlist[].coverImgUrl` | `Playlist.Cover` |
| `playlist[].trackCount` | `Playlist.TrackCount` |
| `playlist[].creator.nickname` | `Playlist.Creator` |
| `playlist[].description` | `Playlist.Description` |
| `playlist[].updateTime` | `Playlist.UpdatedAt`（毫秒时间戳） |
| `playlist[].specialType` | 5 = 「我喜欢的音乐」；1 = 我创建；0 = 收藏 |
| `playlist[].subscribed` | 是否收藏（true 收藏别人的） |

- **实测**：12 个歌单；`specialType=5` 的「该民航喜欢的音乐」`id=10116346324`、`trackCount=700`。
- **坑 / 降级**
  - `uid` 必须来自 1.1.3 的 `profile.userId`，不是 `account.id`（两者通常相同，但以 profile 为准）。
  - `limit` 最大 100；超过 100 个歌单要翻页（`offset += 100`）。
  - `includeVideo:true` 会把「视频歌单」也带回来；只要音频就按 `playlist[].type`/`specialType` 过滤，或干脆保留（视频歌单进详情也能取到歌）。
  - 未登录返回 `code=301` 或空数组；先判账号再请求。

---

### 1.7 歌单详情

- **方法 / URL**：`POST https://music.163.com/weapi/v6/playlist/detail?csrf_token=<csrf>`
- **请求体（weapi）**

```json
{"id":"10116346324","n":1000,"s":8,"csrf_token":"<csrf>"}
```

- **响应关键路径**：`playlist`
  - `playlist.id/name/coverImgUrl/description/trackCount/updateTime`
  - `playlist.tracks[]`（歌曲数组，字段同 1.2）
  - `playlist.creator.nickname`
- **映射**：同 1.6 + `tracks[] → Track[]`。
- **实测**：「我喜欢」详情返回 `trackCount=700`、`tracks` 700 条。
- **坑 / 降级**
  - `tracks[]` 里可能夹 `null`（下架/版权移除），必须过滤。
  - `n:1000` 是单次上限；`trackCount > 1000` 时 `tracks` 只回前 1000 条，Electron 没有继续取，C# 若要做完整列表需另找分页接口（**Electron 版未实现，需新方案**；临时降级：显示「共 N 首，仅加载前 1000」）。
  - 歌单详情不校验登录，公开歌单可直接取（但 `tracks` 里 VIP 曲照样给元数据）。
  - `s:8` 是固定参数，保持即可。

---

### 1.8 每日推荐歌曲 ★（Electron 已实现，C# 重点）

- **方法 / URL**：`POST https://music.163.com/weapi/v3/discovery/recommend/songs?csrf_token=<csrf>`
- **请求体（weapi）**

```json
{"offset":0,"limit":200,"total":true,"csrf_token":"<csrf>"}
```

- **响应关键路径**
  - `data.dailySongs[]`（新结构，实测 44 首）
  - 老结构兜底：`recommend[]`
  - `data.keys` 实测为 `fromCache,dailySongs,orderSongs,recommendReasons,mvResourceInfos,demote,algReturnDemote,dailyRecommendInfo`
- **映射**：`dailySongs[]` 每项字段同 1.2 的 `songs[]`（`id/name/ar/al/dt/fee`），直接 `Track`。
- **实测**：`code=200`，`data.dailySongs.length=44`。
- **坑 / 降级**
  - **必须登录**；Electron 先调 1.1.3，未登录直接返回空。
  - 每天 6:00 左右换一批（服务端决定），客户端按「当天第一次打开」缓存即可；不要长期缓存。
  - `limit:200` 是请求上限，服务端实际给 30–50 首；不要以为能拿 200。
  - 返回空数组但 code=200：多为账号当日行为不足/新号；UI 提示「今日推荐还没生成」，不要报错。
  - `recommendReasons` 可用于展示推荐理由（可选）。

---

### 1.9 每日推荐歌单 ★（Electron 未实现，本次实测打通）

- **方法 / URL**：`POST https://music.163.com/weapi/v1/discovery/recommend/resource?csrf_token=<csrf>`
- **请求体（weapi）**：`{"csrf_token":"<csrf>"}`（无业务字段）
- **响应关键路径**：`recommend[]`（实测 20 个）
- **映射**

| 路径 | 映射 |
|---|---|
| `recommend[].id` | `Playlist.Id` |
| `recommend[].name` | `Playlist.Name` |
| `recommend[].picUrl` | `Playlist.Cover` |
| `recommend[].trackCount` | `Playlist.TrackCount` |
| `recommend[].playcount` | 播放量（UI 展示） |
| `recommend[].copywriter` | 推荐语（UI 展示） |

- **实测**：`code=200`；`data.keys=featureFirst,haveRcmdSongs,recommend`；20 个；首条 `id=3136952023`「私人雷达」、`trackCount=55`。
- **与 Electron 的区别**
  - Electron 的 `/api/recommend` 用的是 `/weapi/personalized/playlist`（首页「推荐歌单」，`result[]`），**不是每日推荐歌单**。
  - 每日推荐歌单是登录用户专属、每天更新；未登录会返回 `code=301` 或空。
- **坑 / 降级**
  - 首条可能是「私人雷达」等特殊歌单（id 不是普通歌单），拿 id 进 1.7 也能取到曲目；UI 可原样展示。
  - 失败时降级到 `/weapi/personalized/playlist`（1.10 的 Electron 方案），并标「推荐」而不是「每日推荐」。

---

### 1.10 首页推荐歌单（Electron 已实现，备用）

- **方法 / URL**：`POST https://music.163.com/weapi/personalized/playlist?csrf_token=<csrf>`
- **请求体（weapi）**：`{"limit":12,"offset":0,"total":true,"n":1000,"csrf_token":"<csrf>"}`
- **响应**：`result[]`，字段 `id/name/picUrl/playCount/copywriter`。
- **映射**：同 1.9。
- **坑**：不需要登录；`limit` 建议 ≤30。作为 1.9 的降级源。

---

### 1.11 收藏 / 我喜欢

#### 1.11.1 读取「我喜欢」的 id 列表（Electron 未实现，本次实测）

- **方法 / URL**：`POST https://music.163.com/weapi/song/like/get?csrf_token=<csrf>`
- **请求体（weapi）**：`{"uid":10019437820,"csrf_token":"<csrf>"}`
- **响应**：`{"code":200,"ids":[<700 个数字 id>],"checkPoint":1794586763249}`
- **实测**：700 个 id，`checkPoint` 为毫秒时间戳。
- **用途**：批量标红心状态（配合搜索/歌单结果）；比逐首查快得多。
- **坑**
  - 只给 id，不给歌曲元数据；要展示列表还得用 1.7 的「我喜欢」歌单详情（`specialType=5`）。
  - `ids` 可能很大，C# 用 `HashSet<long>`。

#### 1.11.2 写入喜欢 / 取消喜欢（Electron 已实现）

- **方法 / URL**：`POST https://music.163.com/weapi/radio/like?alg=itembased&trackId=<歌曲id>&like=true&time=3&csrf_token=<csrf>`
  - 取消：`like=false`。
- **请求头**：§1.0
- **请求体（weapi）**：`{"csrf_token":"<csrf>"}`（业务参数全在 query）
- **响应**：`{"code":200,"playlistId":10116346324}`（`playlistId` 即「我喜欢」歌单 id）
- **映射**：成功后本地把该 id 加入/移出红心集合。
- **坑 / 降级**
  - 路径叫 `radio/like`，但对普通歌曲同样生效；`alg=itembased&time=3` 是必填的固定值，少一个就可能 400。
  - 必须登录；未登录返回 301。
  - Electron 的 `GET /api/like?id=&like=0|1` 就是包它，没有批量接口；C# 做「批量收藏」时按 200–300ms 间隔串行，避免风控。
  - 写入后「我喜欢」歌单详情的 `trackCount` 会变，列表页要么失效缓存，要么本地 +1/-1。

---

### 1.12 最近播放（读取）★（Electron 未实现，本次实测）

- **方法 / URL**：`POST https://music.163.com/weapi/v1/play/record?csrf_token=<csrf>`
- **请求体（weapi）**

```json
{"uid":10019437820,"type":0,"limit":100,"offset":0,"total":true,"csrf_token":"<csrf>"}
```

- **响应关键路径**
  - `type:0` → `allData[]`（所有时间，实测 100 条，响应只有 `allData` + `code`）
  - `type:1` → `weekData[]`（最近一周）
- **映射**

| 路径 | 映射 |
|---|---|
| `allData[].song.id` | `Track.Id` |
| `allData[].song.name` | `Track.Name` |
| `allData[].song.ar[].name` | `Track.Artists[]` |
| `allData[].song.al.*` | `Album/AlbumId/PicUrl` |
| `allData[].song.dt` | `DurationMs` |
| `allData[].playCount` | 播放次数（UI 可显示） |
| `allData[].score` | 排序权重（服务端已排好） |

- **实测**：`code=200`，`allData.length=100`。
- **坑 / 降级**
  - 必须登录；`uid` 来自 profile。
  - 服务端固定最多 100 条，`offset`/`limit` 基本不生效（实测没有分页字段），**没有「加载更多」**。
  - `song` 偶尔缺失（云盘/下架）→ 过滤。
  - 未登录或接口失败：本地用「自己上报的 weblog 记录」兜底（C# 可自己存最近 100 条）。

---

### 1.13 播放记录上报（Electron 未实现，本次实测）

- **方法 / URL**：`POST https://music.163.com/weapi/feedback/weblog?csrf_token=<csrf>`
- **请求体（weapi，注意 `logs` 是字符串）**

```json
{
  "logs": "[{\"action\":\"play\",\"json\":{\"download\":0,\"end\":\"playend\",\"id\":3312638623,\"sourceId\":\"\",\"time\":30,\"type\":\"song\",\"wifi\":0,\"source\":\"list\",\"mainSite\":\"1\"}}]",
  "csrf_token": "<csrf>"
}
```

- **响应**：`{"code":200,"data":...,"message":...}`；实测 code=200。
- **映射**：无返回数据；只影响网易云侧「最近播放」与推荐画像。
- **上报时机（建议）**
  - 开始播放后 30 秒发一次（`end:"playend"` 也可，Electron 注释用 playend）；
  - 或歌曲播完/切歌时发一次；
  - 同一首 30 秒内不要重复发。
- **坑 / 降级**
  - `logs` 必须是 **JSON 字符串**，不是数组；写成数组会被当参数错误。
  - `time` 是秒；`id` 是数字歌曲 id；`sourceId` 留空；`source:"list"`、`mainSite:"1"` 照抄。
  - 失败静默丢弃，不要重试轰炸（会被风控）。

---

### 1.14 云盘列表（Electron 未实现，本次实测）

- **方法 / URL**：`POST https://music.163.com/weapi/v1/cloud/get?csrf_token=<csrf>`
- **请求体（weapi）**：`{"limit":100,"offset":0,"csrf_token":"<csrf>"}`
- **响应关键路径**
  - `data[]`（实测 4 条）
  - `count`（总数）、`size`（已用空间）、`maxSize`（总空间）、`hasMore`、`cursor`、`upgradeSign`
- **映射**

| 路径 | 映射 |
|---|---|
| `data[].songId` | `Track.Id`（云盘曲目 id） |
| `data[].songName` | `Track.Name` |
| `data[].artist` | `Track.Artists[]`（按 `/` 拆） |
| `data[].album` | `Track.Album` |
| `data[].fileSize` | 文件大小（字节，UI 展示） |
| `data[].addTime` | 上传时间（毫秒时间戳） |
| `data[].simpleSong.id/name/ar/al/dt/fee` | 优先用 `simpleSong` 映射成完整 Track |

- **实测**：`code=200`，`data.length=4`，`hasMore=false`。
- **坑 / 降级**
  - 云盘曲目取流仍走 1.4（用 `songId`/`simpleSong.id`），但云盘曲的版权/可用性由服务端判，可能返回 `url:null`；本次未单独实测取流。
  - 上传/删除/匹配歌词等接口 **Electron 版未实现**，本项目暂不需要；若以后要，需另找 `cloud/upload` 系列方案。
  - 分页用 `offset += limit`，`hasMore=false` 停。

---

### 1.15 网易云路由映射 / 降级矩阵

| Electron 路由 | 上游接口 | 备注 |
|---|---|---|
| `GET /api/search` | 1.2 | 失败回退 `/weapi/v1/search/get` |
| `GET /api/song` | 1.3 | 单曲 |
| `GET /api/url` | 1.4 | exhigh；缓存 4 分钟 |
| `GET /api/lyric` | 1.5 | 8 秒超时 + 500 条缓存 |
| `GET /api/playlist` | 1.7 | `n:1000` |
| `GET /api/mine` | 1.1.3 + 1.6 | 未登录返回 `loggedIn:false` |
| `GET /api/daily` | 1.8 | 未登录返回空 |
| `GET /api/recommend` | 1.10 | 首页推荐歌单 |
| `GET /api/toplists` | `/weapi/playlist/list` | `cat/order/limit/offset` |
| `GET /api/like` | 1.11.2 | 无读取列表路由 |
| `GET /api/login/qr` | 1.1.1 | 返回 SVG |
| `GET /api/login/check` | 1.1.2 | 801/802/803/800 |
| `POST /api/logout` | 1.1.4 | 清 jar |
| — | 1.9/1.11.1/1.12/1.13/1.14 | **Electron 无路由，本文新增** |

---

## 2. QQ 音乐

### 2.0 请求骨架（musicu / musics 共用）

**Host**：`https://u.y.qq.com/cgi-bin/musicu.fcg`（普通 JSON 通道）；签名通道是 `https://u6.y.qq.com/cgi-bin/musics.fcg`（见 §2.12）。

**请求头（一字不差）**

| Header | Value |
|---|---|
| `User-Agent` | `Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36` |
| `Referer` | `https://y.qq.com/` |
| `Origin` | `https://y.qq.com` |
| `Content-Type` | `application/json`（musicu）；`text/plain`（musics ag-1，见 §2.12） |
| `Cookie` | **raw 全量 cookie**（见下） |

**Cookie 处理**

- 登录后用 WebView 抓 `document.cookie` 或 CookieManager 全量键值，**不要白名单裁剪**。Electron 的教训：白名单会丢 `pgv_pvid`、`_tme_did`，导致风控/签名异常。
- 关键键：
  - `uin` / `wxuin` / `p_uin` / `qqmusic_uin` → 取 **纯数字** 作为 `uin`（微信登录是 19 位 wxuin）。
  - `qm_keyst` / `qqmusic_key` / `music_key` / `wxskey` → `musicKey`（`authst`）。
  - `tmeLoginType` / `login_type` → 微信登录通常是 `1` 或 `2`；缺 `tmeLoginType` 是旧版 500001 的根因。
- 本地判定：
  - `loggedIn = uin && (musicKey || p_skey || skey)`
  - `playbackReady = uin && musicKey`
  - 不联网也能判；但「票据是否还有效」只有发请求才知道（见 2.1）。

**comm（普通请求）**

```json
{
  "ct": 24, "cv": 0, "format": "json",
  "uin": "1152921505387254021",
  "qq": "1152921505387254021",
  "platform": "yqq.json",
  "g_tk": 123456789,
  "g_tk_new_20200303": 123456789,
  "authst": "<musicKey>",
  "tmeLoginType": 1
}
```

- `g_tk = hash33(musicKey)`：

```text
h = 5381
for each char c in key:  h = (h + ((h << 5) + c)) & 0x7fffffff
```

- 微信登录必须带 `tmeLoginType`（`"1"` 或 `1` 均可，Electron 用字符串 `"1"`，本次实测数字 `1` 也通）。
- 取流接口用 `ct:19, cv:0`（见 2.3），用户数据接口用 `ct:24, cv:0`（或 `cv:4747474`）。
- 请求体固定 `{"comm":{...},"req_0":{"module":"...","method":"...","param":{...}}}`；一次可带 `req_0/req_1/...`，本项目只用 `req_0`。

**错误码**

| 值 | 含义 | 处理 |
|---|---|---|
| `0` | 成功 | 继续看 `req_0.code` |
| `1000` | 未登录 / 无权限（本机写接口与最近播放实测值） | 提示重新登录 |
| `40000` | 参数错误 / module 不匹配 | 检查字段名 |
| `500003` | module 不存在 | 换接口 |
| `104003` | 无版权或该音质需 VIP（取流） | 换下一个格式 |
| `104009` | 该音质文件不存在 | 换格式 |
| `2001` | 签名/请求格式错误（musics 通道） | 检查 zzc/ag-1 |

---

### 2.1 登录判定（cookie 判定）

QQ 没有「服务端校验 cookie」的稳定接口：

- `https://c.y.qq.com/rsc/fcgi-bin/fcg_get_profile_homepage.fcg`（带 `g_tk`）在本次微信票据下返回 `code=1000`；
- `music.UserInfo.userInfoServer` 返回 `1000`；
- `GetPlaylistByUin` 传**随机 uin** 也能返回 200（实测 `1234567890` 返回 2 个歌单），**不能拿它验证登录**。

所以 Electron 的判定是纯本地的（§2.0），C# 照抄即可。若要「验证票据还能不能播」，用一个探针：

- 对一首**免费**曲（例如每日推荐 510 里的免费歌）请求 `C400` 取流；
- `req_0.code=0` 且 `purl` 非空 → 票据可用；
- 全格式 `104003` → 票据不可用或该曲 VIP（免费曲不该 104003）；
- `1000` → 票据失效。

> 实测：本机票据 `C400` 取免费曲成功 → `playbackReady=true`；`M800` 对同一首也返回 `104003`，说明**免费账号只配 128k m4a（C400）**，见 2.3。

**登录方式（C#）**：WebView2 打开 `https://y.qq.com/` 让用户扫码/QQ 登录，登录成功后抓全量 cookie；或让用户粘贴 cookie。保存字段至少：`uin`、`musicKey`、`tmeLoginType`、`raw` 全量。

---

### 2.2 搜索

#### 2.2.1 主通道：c.y.qq.com（Electron 用这个）

- **方法 / URL**：

```text
GET https://c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&p=1&n=30&w=%E7%A8%BB%E9%A6%99
```

  - `p` = `floor(offset / limit) + 1`（从 1 开始）
  - `n` = limit（建议 ≤30/50）
  - `w` = `Uri.EscapeDataString(query)`
- **请求头**：§2.0 的 UA/Referer/Origin/Cookie（这个接口不需要登录，但带上无妨）。
- **响应关键路径**
  - `data.song.totalnum`（实测「稻香」600，封顶值）
  - `data.song.list[]`
- **映射**

| 路径 | 映射 |
|---|---|
| `list[].songmid` | `Track.Id` |
| `list[].songid` | 数字歌曲 id（写喜欢/收藏用） |
| `list[].songname` | `Track.Name` |
| `list[].singer[].name` | `Track.Artists[]` |
| `list[].albumname` | `Track.Album` |
| `list[].albummid` | `Track.AlbumId` + 封面 |
| `list[].interval` | `Track.DurationMs` = `interval * 1000` |
| `list[].pay.payplay` | `Fee`（0 免费 / 非 0 付费） |

- **封面拼接**：`https://y.gtimg.cn/music/photo_new/T002R300x300M000{albummid}.jpg`
- **实测**：`code=0`，`totalnum=600`，首条 `songmid=0027oMO61wWi55`、`songid=718475`、`interval=299`。
- **坑 / 降级**
  - **没有 `file.media_mid`**：搜索列表只给 songmid；取流时用 `mediaMid = songmid` 兜底，但**当 media_mid ≠ songmid 时会 104003/104009**（实测「稻香」真正 media_mid 是 `0020wJDo3cx0j3`，不是 songmid）。
  - 分页 `p` 有上限（深页会重复/空）；搜索页最多翻到 10 页左右。
  - 缺字段时用 2.2.2 补 `media_mid`，或从歌单详情（2.5/2.6）拿。

#### 2.2.2 补充通道：桌面搜索（可拿 media_mid，但不稳定）

- **方法 / URL**：`POST https://u.y.qq.com/cgi-bin/musicu.fcg`
- **请求体**

```json
{"comm":{"ct":19,"cv":1859,"uin":"0"},"req_0":{"module":"music.search.SearchCgiService","method":"DoSearchForQQMusicDesktop","param":{"query":"稻香","num_per_page":3,"page_num":1,"search_type":0,"grp":1}}}
```

- **响应**：`req_0.data.body.song.list[]`，字段 `mid`、`id`、`name`、`interval`、`file.media_mid`、`file.size_320mp3`、`pay.pay_play`、`singer[]`、`album{name,mid}`。
- **实测**：一次成功返回 `mid=003aAYrm3GE0Ac → file.media_mid=0020wJDo3cx0j3`；但随后多次重试出现 `list` 空 / `req_0.code=2001`（疑似风控或参数漂移）。
- **结论**：**不能作为唯一搜索入口**；用 2.2.1 做主搜索，需要 media_mid 时再单独补一次（失败就退回 songmid 兜底）。

---

### 2.3 播放取流

- **方法 / URL**：`POST https://u.y.qq.com/cgi-bin/musicu.fcg`
- **请求头**：§2.0（`Content-Type: application/json`，Cookie 全量）
- **请求体**

```json
{
  "comm": {"uin":"1152921505387254021","format":"json","ct":19,"cv":0,"authst":"<musicKey>"},
  "req_0": {
    "module": "vkey.GetVkeyServer",
    "method": "CgiGetVkey",
    "param": {
      "guid": "1234567890",
      "songmid": ["003aAYrm3GE0Ac","003aAYrm3GE0Ac","003aAYrm3GE0Ac","003aAYrm3GE0Ac","003aAYrm3GE0Ac"],
      "songtype": [0,0,0,0,0],
      "uin": "1152921505387254021",
      "loginflag": 1,
      "platform": "20",
      "filename": ["M8000020wJDo3cx0j3.mp3","F0000020wJDo3cx0j3.flac","RS010020wJDo3cx0j3.flac","C4000020wJDo3cx0j3.m4a","M5000020wJDo3cx0j3.mp3"]
    }
  }
}
```

- **文件名规则**：`<prefix><mediaMid>.<ext>`，**不是 songmid**（除非 mediaMid==songmid）。
- **音质阶梯（照抄 Electron）**

| 顺序 | prefix | ext | 说明 |
|---|---|---|---|
| 1 | `M800` | mp3 | 320k；免费账号常 104003 |
| 2 | `F000` | flac | 无损；VIP |
| 3 | `RS01` | flac | 无损（另一档）；VIP |
| 4 | `C400` | m4a | 128k AAC；**免费账号实测可播** |
| 5 | `M500` | mp3 | 128k；兜底 |

- **响应关键路径**
  - `req_0.code` 必须 0
  - `req_0.data.midurlinfo[]`：每个 filename 对应一项，`result`+`purl`
  - `req_0.data.sip[0]`：CDN 前缀（实测 `http://aqqmusic.tc.qq.com/`）
- **拼 URL**：`url = sip[0] + midurlinfo[i].purl`，取**第一个 `purl` 非空**的项；`format` 取对应 prefix。
- **实测结果（2026-11-14，微信票据）**

| 曲目 | M800 | C400 |
|---|---|---|
| 时间线（免费） | `104003`, purl 空 | **`code=0`, `purl=C400001lVP1700Fxgw.m4a?guid=10000&vkey=...`** |
| 通关那个黑色的梦（免费） | `104003` | **`code=0`** |
| 稻香（VIP） | `104003` | `104003` |

- **坑 / 降级**
  - **必须轮询全部 5 档**；只请求 M800 会误判「不能播」。
  - `purl` 可能是空字符串而不是缺字段；按 `!string.IsNullOrEmpty` 判。
  - `media_mid` 错 → 104003/104009；搜索来的 songmid 兜底只对「media_mid==mid」的歌有效。
  - 票据失效时返回 `104003`（全部档）或 `1000`；用 2.1 的探针判断。
  - 播放地址有时效（vkey），Electron 不缓存；C# 每次播放前取，或缓存 ≤2 分钟并在 403/404 时重取。
  - `sip` 可能是 `http://`；允许明文 HTTP。

---

### 2.4 歌词

#### 2.4.1 fcgi 通道（明文 LRC，推荐）

- **方法 / URL**：

```text
GET https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=003B9SiE2rxoyd&format=json&nobase64=1&g_tk=5381
```

- **请求头**：`Referer: https://y.qq.com/portal/player.html`（照抄；用 `https://y.qq.com/` 一般也行）+ §2.0 的 UA/Cookie。
- **响应**：`{retcode:0, code:0, subcode:0, lyric:"[ti:]...", trans:""}`
- **映射**：`lyric → 主歌词 LRC`；`trans → 翻译 LRC`。
- **实测**：`code=0`，`lyric` 490 字符（为爱痴狂），`trans` 空。

#### 2.4.2 musicu 通道（base64）

- **方法 / URL**：`POST https://u.y.qq.com/cgi-bin/musicu.fcg`
- **请求体**

```json
{"comm":{"ct":24,"cv":0,"format":"json","uin":"<uin>","authst":"<musicKey>","g_tk":<hash33>,"tmeLoginType":1},
 "req_0":{"module":"music.musichallSong.PlayLyricInfo","method":"GetPlayLyricInfo","param":{"songMid":"003B9SiE2rxoyd","songID":0}}}
```

- **响应**：`req_0.data.lyric` 是 **base64(LRC UTF-8)**；`qrc`、`trans`、`roma` 同理；`crypt` 为 0。
- **实测**：`req_0.code=0`，解码后与 fcgi 完全一致。
- **坑 / 降级**
  - 两个通道都不需要登录；fcgi 更简单，优先用。
  - `trans`/`roma` 可能空字符串；`qrc` 是逐字歌词（JSON 风格），做卡拉 OK 才用。
  - base64 解码后可能带 BOM，去掉再解析。
  - 无歌词时 `lyric` 为空或只有 `[ti:]` 头，UI 显示「暂无歌词」。

---

### 2.5 我的歌单

- **方法 / URL**：`POST https://u.y.qq.com/cgi-bin/musicu.fcg`
- **请求体**

```json
{"comm":{"ct":24,"cv":0,"format":"json","uin":"<uin>","authst":"<musicKey>","g_tk":<hash33>,"tmeLoginType":1},
 "req_0":{"module":"music.musicasset.PlaylistBaseRead","method":"GetPlaylistByUin","param":{"uin":"<uin>"}}}
```

- **响应关键路径**：`req_0.data.v_playlist[]`
- **映射**

| 路径 | 映射 |
|---|---|
| `v_playlist[].tid` | `Playlist.Id`（歌单详情 disstid 用它） |
| `v_playlist[].dirId` | 目录 id；**201 = 我喜欢** |
| `v_playlist[].dirName` | `Playlist.Name` |
| `v_playlist[].songNum` | `Playlist.TrackCount`（可能为 0，空账号正常） |
| `v_playlist[].picUrl` | `Playlist.Cover` |
| `v_playlist[].updateTime` | `Playlist.UpdatedAt`（秒） |
| `v_playlist[].nick` | `Playlist.Creator`（可能空） |

- **实测**：本机账号只有 1 个 `dirId=201, tid=9801570738, dirName=我喜欢, songNum=0`。这是空微信账号，**接口通、没数据**。
- **坑 / 降级**
  - 该接口**不校验登录**：传随机 uin 也返回 200（实测 `1234567890` → 2 个歌单：`dirId=201` + `dirId=1` 默认列表）。所以「返回 0 个」不等于票据失效，可能是账号真的空。
  - 微信登录的 uin 是 wxuin；若返回空列表但网页版有歌单，尝试用 `qqmusic_uin`/`p_uin` 再查一次。
  - `songNum` 是服务端缓存值，可能滞后；以 2.6 的 `total_song_num` 为准。
  - 自建歌单/收藏歌单都会出现在 `v_playlist`；`dirId=1` 是「默认列表」，UI 可隐藏。

---

### 2.6 歌单详情（含分页）

- **方法 / URL**：`POST https://u.y.qq.com/cgi-bin/musicu.fcg`
- **请求体**

```json
{"comm":{"ct":24,"cv":0,"format":"json","uin":"<uin>","authst":"<musicKey>","g_tk":<hash33>,"tmeLoginType":1},
 "req_0":{"module":"music.srfDissInfo.DissInfo","method":"CgiGetDiss",
  "param":{"disstid":8584177317,"dirid":0,"tag":1,"song_begin":0,"song_num":100,"userinfo":1}}}
```

- **参数**
  - `disstid`：歌单 `tid`（数字）；「我喜欢」传 `dirid:201`（disstid 仍传 tid 更稳）。
  - `dirid`：公开歌单 0；「我喜欢」201。
  - `song_begin`：偏移；`song_num`：**最大 100**（实测传 100 得 100）。
  - `tag:1`、`userinfo:1` 固定。
- **响应关键路径**
  - `req_0.data.total_song_num`（实测 229）
  - `req_0.data.songlist[]`（100 条）
  - `req_0.data.songlist_size`
  - `req_0.data.hasmore`（1 = 还有下一页）
  - `req_0.data.dirinfo{id,dirid,title,desc,picurl,songnum}`
- **映射**

| 路径 | 映射 |
|---|---|
| `songlist[].mid` | `Track.Id` |
| `songlist[].name` | `Track.Name` |
| `songlist[].id` | 数字 id（写喜欢用） |
| `songlist[].singer[].name` | `Track.Artists[]` |
| `songlist[].album.name` | `Track.Album` |
| `songlist[].album.mid` | `AlbumId` + 封面 |
| `songlist[].interval` | `DurationMs = interval * 1000`（**秒！**） |
| `songlist[].file.media_mid` | `Track.MediaMid`（取流关键） |
| `songlist[].pay.pay_play` | `Fee` |
| `dirinfo.title` | `Playlist.Name` |
| `dirinfo.picurl` | `Playlist.Cover` |
| `dirinfo.desc` | `Playlist.Description` |

- **实测**：公开歌单 `8584177317` → `total=229`、`songlist=100`、`hasmore=1`；「我喜欢」→ `total=0`、`hasmore=0`。
- **坑 / 降级**
  - **单页 100 上限**：循环 `song_begin += 100`，直到 `hasmore != 1` 或已取满 `total_song_num`。
  - `songlist` 里可能有 `null`/下架项，过滤。
  - 响应里 `interval` 是秒；`qq-user.mjs` 直接当 `duration` 用（Electron 的 bug），C# 一定 ×1000。
  - 公开歌单不需要登录；「我喜欢」需要 `dirid=201` 且登录。

---

### 2.7 每日推荐 ★（Electron 未实现，本次端到端打通）

**两步：先拿「每日 30 首」动态歌单 id，再当普通歌单取 30 首。**

#### 第一步：推荐 Feed

- **方法 / URL**：`POST https://u.y.qq.com/cgi-bin/musicu.fcg`
- **请求体**

```json
{"comm":{"ct":24,"cv":0,"format":"json","uin":"<uin>","authst":"<musicKey>","g_tk":<hash33>,"tmeLoginType":1},
 "req_0":{"module":"music.recommend.RecommendFeed","method":"get_recommend_feed",
  "param":{"direction":0,"page":1,"v_cache":[],"v_uniq":[],"s_num":0}}}
```

- **响应关键路径**
  - `req_0.data.v_shelf[]`（书架）
  - `v_shelf[].v_niche[]`（栏目）
  - `v_niche[].v_card[]`（卡片）
  - 找 `v_card[].subtype === 510` 的卡：

```json
{
  "id": "9802704687",
  "subtype": 510,
  "title": "每日30首",
  "jumptype": 10014,
  "type": 500,
  "time": 1794622046,
  "miscellany": {"dirid": "202", "dttype": "hot"},
  "cover": "https://y.gtimg.cn/..."
}
```

- **实测**：`req_0.code=0`；`v_shelf` 只有一个 `id=201`（为你打造），`v_niche[0].id=203`，`v_card` 两张：`510 每日30首`（id `9802704687`）和 `511`（空标题）。另有 `9802704688` 一类同款卡，取第一张 `subtype=510` 即可。

#### 第二步：取 30 首

- **URL / method**：同 2.6 的 `CgiGetDiss`
- **请求体**

```json
{"comm":{"ct":24,"cv":0,"format":"json","uin":"<uin>","authst":"<musicKey>","g_tk":<hash33>,"tmeLoginType":1},
 "req_0":{"module":"music.srfDissInfo.DissInfo","method":"CgiGetDiss",
  "param":{"disstid":9802704687,"dirid":202,"tag":1,"song_begin":0,"song_num":30,"userinfo":1}}}
```

- **响应**：`req_0.code=0`，`total_song_num=30`，`dirinfo.title="睿的今日私享"`，`songlist` 30 条。
- **实测首条**：`{mid:"003B9SiE2rxoyd", id:251451173, name:"为爱痴狂", interval:141, pay:{pay_play:0}, file:{media_mid:"001bGhqD0LdlRg"}}`。
- **坑 / 降级**
  - 卡 id 每天变；必须每次先拉 Feed，不能缓存 id 过夜。
  - `miscellany.dirid` 是 `"202"`（字符串），`disstid` 用 `id` 数字/字符串均可。
  - `v_shelf`/`v_niche` 结构会变（风格改版时）；递归扫所有 `v_card` 找 `subtype===510`，不要写死 `v_shelf[0].v_niche[0]`。
  - 未登录/无推荐时 Feed 仍可能 code 0 但无 510 卡 → 返回空并提示「登录后生成每日推荐」。
  - 旧的 `music.playlist.PlaylistSquare/GetRecommendSquare` 已不存在（实测 500003），别再试；`PlaylistSquare` 只剩 `GetRecommendFeed`（推荐歌单，见 2.8），**不是每日推荐**。

---

### 2.8 推荐歌单（Electron 未实现，本次实测）

- **方法 / URL**：`POST https://u.y.qq.com/cgi-bin/musicu.fcg`
- **请求体**

```json
{"comm":{"ct":24,"cv":0,"format":"json","uin":"<uin>","authst":"<musicKey>","g_tk":<hash33>,"tmeLoginType":1},
 "req_0":{"module":"music.playlist.PlaylistSquare","method":"GetRecommendFeed",
  "param":{"From":0,"Size":3}}}
```

- **响应关键路径**
  - `req_0.data.List[]`（实测顶层 `Msg/List/HasMore/FromLimit`）
  - `List[].Playlist.basic{tid,dirid,title,desc,cover{small_url,medium_url,big_url},creator{uin,nick,avatar}}`
  - `List[].Playlist.content` / `bHit` / `diy`
- **映射**

| 路径 | 映射 |
|---|---|
| `basic.tid` | `Playlist.Id` |
| `basic.title` | `Playlist.Name` |
| `basic.cover.medium_url` | `Playlist.Cover` |
| `basic.creator.nick` | `Playlist.Creator` |
| `basic.desc` | `Playlist.Description` |

- **实测**：`req_0.code=0`，首条 `tid=8584177317, dirid=11, title=抖音超火：热门歌曲随时听`，`HasMore=true`。
- **坑 / 降级**
  - 匿名可用（实测带 cookie，但该接口本身不需要登录）。
  - `Size` 建议 ≤20；翻页 `From += Size`，看 `HasMore`。
  - 封面字段是 `small_url/medium_url/big_url`，不是 `picUrl`。

---

### 2.9 收藏 / 我喜欢

#### 2.9.1 读取（Electron 已实现）

- 走 2.6：`CgiGetDiss`，`disstid = 我喜欢歌单的 tid`，`dirid = 201`。
- 或先 2.5 找到 `dirId===201` 的那项，拿 `tid`。
- **实测**：本机「我喜欢」`tid=9801570738`，`total=0`（空账号）；接口 `req_0.code=0`。
- **坑**
  - 空列表不是错误；`songlist_size=0`、`hasmore=0`。
  - `dirid=201` 时 `disstid` 传 `tid`；传 0 有的账号也能取，但不同账号行为不一致，优先 tid。

#### 2.9.2 写入（Electron 未实现；方案已定位，本机票据被拒）

**目标接口**

- `module: music.musicasset.PlaylistDetailWrite`
- `method: AddSonglist`（加）/ `DelSonglist`（删）
- `param`：

```json
{"dirId":201,"v_songInfo":[{"songId":449205,"songType":0}]}
```

- `songId` 是**数字 id**（不是 songmid），`songType` 一般 0。

**必须走签名通道**

- 明文 `musicu.fcg` 一律失败（公开资料说 80105；本机实测 `req_0.code=1000`）。
- 签名通道：`POST https://u6.y.qq.com/cgi-bin/musics.fcg?_=<毫秒时间戳>&encoding=ag-1&sign=<urlencode(zzcSign(payload))>`
  - `payload` = 与请求体完全相同的 JSON 字符串；
  - body = `base64(IV(12B) || AES-128-GCM密文 || tag)`，`Content-Type: text/plain`；
  - 响应是「XOR 混淆的 JSON」，解码后 `JSON.parse`。
- 算法细节与测试向量见 §2.12。

**本次实测（重要）**

- 签名通道本身已打通：`GetPlaylistByUin`、`CgiGetDiss` 走 musics 均 `req_0.code=0`（与明文结果一致）。
- 但 `AddSonglist`（dirId 201，songId 449205，数字/字符串、`v_songInfo`/`songInfo`、cv 4747474、tmeLoginType 2 等 6 种组合）**全部 `req_0.code=1000`**。
- 结论：**参数与通道没问题，是这把微信票据没有写权限**。C# 需要用**QQ 号登录**的票据复测（微信新号可能不开放资产写接口）；复测前 UI 不要承诺「写喜欢可用」。
- 备选：在 WebView2 里让用户手动点红心（走网页自身请求），程序只读结果；或等拿到 QQ 号票据后按上面配方实现。

**读取红心状态的备选**：`music.musicasset.SongFav/SongFavRead`、`IsSongFanByMid`（公开实现里有），本机三种参数均 `1000`，未验证；现成可用的仍是 2.9.1 拉整张「我喜欢」再用 `id` 集合判断。

---

### 2.10 最近播放（未验证）

- **方法 / URL**：`POST https://u.y.qq.com/cgi-bin/musicu.fcg`（或签名通道）
- **请求体（来自公开实现 WaveForge，参数已确认形状）**

```json
{"comm":{"ct":24,"cv":4747474,"format":"json","uin":"<uin>","qq":"<uin>","authst":"<musicKey>",
  "g_tk":<hash33>,"g_tk_new_20200303":<hash33>,"tmeLoginType":1},
 "req_0":{"module":"music.musicasset.PlayRecentlyRead","method":"GetPlayRecentlyInfo",
  "param":{"requestCnt":2500,"type":2,"updateTime":0,"lastTime":0}}}
```

- **响应**：`req_0.data.data.songList[]`，行内 `{track,lastTime,listenCnt,lastPlayDevice}`；`track` 字段同 2.6 的 song。
- **本机实测**：明文、签名、`tmeLoginType` 1/2、`cv` 0/4747474 全部 `req_0.code=1000`（签名通道其它读接口正常），**未能验证**。
- **结论**：接口与参数已定位，但需要**有效 QQ 号票据**复测；微信新号大概率同样无权限。**没有可靠的公开替代方案**（QQ 没有匿名最近播放接口）。
- **降级**：C# 本地记录播放历史（自己存最近 200 条），不依赖平台；等票据验证通过再同步。

---

### 2.11 QQ 登录（cookie 判定）

已在 §2.1 说明。补充 C# 实现要点：

- WebView2 登录 `https://y.qq.com/`，监听导航完成后抓 cookie：
  - `CoreWebView2.CookieManager.GetCookiesAsync("https://y.qq.com")`；
  - 或注入 JS `document.cookie`（拿不到 HttpOnly 的 `qm_keyst`，**必须用 CookieManager**）。
- 保存 `raw` 全量键值 + 解析出的 `uin`、`musicKey`、`tmeLoginType`。
- 判定：`loggedIn` 本地算；`playbackReady` 用 2.1 的免费曲探针（可选，启动时一次）。
- 退出：清 cookie + 清本地票据；不需要调服务端 logout。

---

### 2.12 签名通道：zzcSign + ag-1（C# 移植用）

> 用途：QQ 的写接口（AddSonglist/DelSonglist 等）和部分风控接口只接受签名通道。
> 本鱼已用 Node 复刻并验证：签名测试向量全部匹配，读接口 `req=0`。

#### zzcSign

```text
h = SHA1_HEX_UPPERCASE(payload)          // 40 个十六进制字符
part1 = h[23] h[14] h[6]  h[36] h[16] h[40] h[7]  h[19]
part2 = h[16] h[1]  h[32] h[12] h[19] h[27] h[8]  h[5]
scramble = [89,39,179,150,218,82,58,252,177,52,186,123,120,64,242,133,143,161,121,179]
part3[i] = scramble[i] XOR byte(h[2i..2i+2])      // i=0..19
b64 = Base64(part3).Replace("\\","").Replace("/","").Replace("+","").Replace("=","")
sign = ("zzc" + part1 + b64 + part2).ToLowerInvariant()
```

- 测试向量（必须全部通过）：
  - `zzcSign("123")` = `zzcec1b555gzqzg7laztguyjl2bu20r6x1w50c55f60`
  - `zzcSign("hello world")` = `zzcfb3415bc4nfoxmd9uik71mkomtubjfjp141a1cbbcc`
  - `zzcSign("jixun.uk")` = `zzcf47b78apso27mjjbzgbof0szikfkvyqc7fc3a2b5`

#### ag-1 请求

```text
requestKey = 189,48,95,16,208,255,116,182,239,84,218,184,53,181,225,207   (16B)
iv = 12 字节随机
cipher = AES-128-GCM(requestKey, iv, UTF8(payload))   // 末 16B 是 tag
body = Base64(iv || cipher)                            // 注意：base64 字符串，不是原始字节
```

#### ag-1 响应

```text
responseKey = 122,63,140,29,94,155,47,10,108,77,126,139,31,58,92,157,14,43,111,74,129  (21B)
plain[i] = cipher[i] XOR responseKey[i % 21]
```

#### 请求

```text
POST https://u6.y.qq.com/cgi-bin/musics.fcg?_=<Unix 毫秒>&encoding=ag-1&sign=<UrlEncode(sign)>
Content-Type: text/plain
Cookie / Referer / Origin / UA 同 §2.0
```

**坑**

- body 必须是 **base64 文本**；直接发原始字节会返回顶层 `code=2001`（本鱼踩过）。
- 签名算的是「明文 payload」，不是密文。
- sign 里的 `+ / =` 已被去掉，URL 编码可再做一层，无副作用。
- 响应要先 XOR 解码再 `JSON.parse`；直接 parse 会是乱码。

#### C# 要点

- `SHA1.HashData(Encoding.UTF8.GetBytes(payload))` → `Convert.ToHexString(...)`（默认大写，正好）。
- `AesGcm(key, tagSizeInBytes: 16)`：`Encrypt(nonce, plaintext, ciphertext, tag)`，拼 `nonce||ciphertext||tag` 再 `Convert.ToBase64String`。
- `HttpClient` POST 时 `StringContent(body, Encoding.UTF8, "text/plain")`。
- 注意 .NET 的 `AesGcm` 需要 12 字节 nonce，正好。

---

### 2.13 QQ 路由映射 / 降级矩阵

| Electron 路由 | 上游接口 | 备注 |
|---|---|---|
| `GET /api/search?src=qq` | 2.2.1 | 无 media_mid |
| `GET /api/provider/url?src=qq` | 2.3 | 5 档格式轮询 |
| `GET /api/mine/playlists?src=qq` | 2.5 | `GetPlaylistByUin` |
| `GET /api/playlist/tracks?src=qq` | 2.6 | 单页 100（未翻页） |
| 收藏读取 | 2.6 + dirid 201 | 适配器 `liked` |
| — | 2.4 歌词 | **Electron 未实现** |
| — | 2.7 每日推荐 | **Electron 未实现** |
| — | 2.8 推荐歌单 | **Electron 未实现** |
| — | 2.9.2 写喜欢 | **Electron 未实现** |
| — | 2.10 最近播放 | **Electron 未实现** |

---

## 3. 附录

### A. 字段映射总表

| 模型字段 | 网易云 | QQ |
|---|---|---|
| `Track.Id` | `songs[].id` | `songmid` / `mid` |
| `Track.MediaMid` | 同 Id | `file.media_mid`（缺失退回 songmid） |
| `Track.Name` | `name` | `songname` / `name` |
| `Track.Artists[]` | `ar[].name` | `singer[].name` |
| `Track.Album` | `al.name` | `albumname` / `album.name` |
| `Track.AlbumId` | `al.id` | `albummid` / `album.mid` |
| `Track.PicUrl` | `al.picUrl` | `https://y.gtimg.cn/music/photo_new/T002R300x300M000{albummid}.jpg` |
| `Track.DurationMs` | `dt`（ms） | `interval * 1000`（**秒→毫秒**） |
| `Track.Fee` | `fee` | `pay.payplay` / `pay.pay_play` |
| `Playlist.Id` | `playlist.id` | `tid` |
| `Playlist.Cover` | `coverImgUrl` | `picUrl` / `cover.medium_url` |
| `Playlist.TrackCount` | `trackCount` | `songNum` / `total_song_num` |
| `Playlist.UpdatedAt` | `updateTime`（ms） | `updateTime`（s） |

### B. 实测记录（2026-11-14）

| 平台 | 接口 | 结果 |
|---|---|---|
| NE | account | code 200，userId 10019437820，vipType 110 |
| NE | user/playlist | 12 个；我喜欢 id 10116346324，700 首 |
| NE | cloudsearch/pc | 周杰伦 274 条 |
| NE | daily songs | 44 首 |
| NE | daily resource | 20 个（首条私人雷达 3136952023） |
| NE | play/record | 100 条 |
| NE | song/like/get | 700 个 id |
| NE | cloud/get | 4 条 |
| NE | weblog | code 200 |
| NE | QR unikey / check | unikey 36 位；check 801 |
| QQ | search | 稻香 totalnum 600 |
| QQ | lyric fcgi | 490 字 LRC |
| QQ | 每日 Feed | code 0，510 卡 9802704687 |
| QQ | 每日 510 详情 | 30 首，total 30 |
| QQ | 公开歌单 8584177317 | 229 首，单页 100，hasmore 1 |
| QQ | 我喜欢 201 | total 0 |
| QQ | vkey C400 | 免费曲 code 0 有 purl；M800 104003 |
| QQ | signed GetPlaylistByUin | req 0 |
| QQ | signed AddSonglist | req 1000（无写权限） |

### C. Electron 未实现清单（本文新增方案）

| 项 | 状态 |
|---|---|
| NE 每日推荐歌单 | ✅ 实测打通（1.9） |
| NE 我喜欢 id 列表 | ✅ 实测打通（1.11.1） |
| NE 最近播放读取 | ✅ 实测打通（1.12） |
| NE 播放记录上报 | ✅ 实测打通（1.13） |
| NE 云盘列表 | ✅ 实测打通（1.14） |
| NE 网易云 cookie 导入 | ❌ 无路由，需自建（1.1.5） |
| NE 歌单 >1000 首 | ❌ 需新方案（1.7） |
| QQ 歌词 | ✅ 实测打通（2.4） |
| QQ 每日推荐 | ✅ 实测打通（2.7） |
| QQ 推荐歌单 | ✅ 实测打通（2.8） |
| QQ 写喜欢 | ⚠️ 通道/算法已验证，票据无写权限（2.9.2） |
| QQ 最近播放 | ⚠️ 参数已定位，票据 1000，待验（2.10） |
| QQ 每日推荐搜索框/榜单 | ❌ 不做 |

### D. 参考

- Electron 源码：`D:\MVPlayer\app\server\ncm.mjs`、`providers.mjs`、`accounts.mjs`、`adapters\qq-user.mjs`、`server.mjs`。
- 既有总规格：`D:\MVPlayer-Native\docs\api-spec.md`（weapi C# 实现、QQ 取流细节）。
- QQ 签名：`https://github.com/jixunmoe/qmweb-sign`（zzc + ag-1，含 Python 参考）。
- 公开 QQ 接口笔记：`Yyyangshenghao/simple-music` 的 `docs/qq-music-api.md`（每日 510、AddSonglist、签名通道）。
- 探测脚本：`C:\Users\User\Downloads\deepseek\probe-neqq\`（probe.mjs ~ probe12.mjs，可复跑）。
