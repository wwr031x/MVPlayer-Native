# MVPlayer 四平台音乐接口实现规格（C# / .NET Framework 4.8 版）

> 本文档从 Electron 版 MVPlayer 的 Node 后端源码（`D:\MVPlayer\app\server\*`、`D:\MVPlayer\app\electron\*`）逆向整理，目标是让一个**只看本文档、不看 Node 源码**的 C# 开发者能照抄实现：网易云、QQ 音乐、酷狗、汽水音乐四平台的搜索、播放、歌词、歌单、登录。
>
> 阅读顺序建议：先看 §0 结论速查，再按平台读 §3–§6；实现播放前务必读 §7（拉流与本地代理），实现登录前务必读 §8（无 WebView 环境可行性）。

标记约定：

| 标记 | 含义 |
| --- | --- |
| ✅ 已验证 | Node 版实测跑通，可照抄 |
| ⚠️ 有坑 | 能跑通但源码注释/实测记录过失败表现，照抄时注意 |
| ❌ 不可靠 | Node 版自己也没真正跑通，或依赖 Electron 专有能力，纯 .NET 无法照抄 |
| 🔒 需登录 | 必须带登录 cookie |
| 🖥 需桌面能力 | 需要 Electron 隐藏窗口 / Chromium 网络栈，纯 WinForms 无同等能力 |

---

## 0. 结论速查

### 0.1 四平台能力矩阵

| 能力 | 网易云 ne | QQ 音乐 qq | 酷狗 kg | 汽水 qs |
| --- | --- | --- | --- | --- |
| 搜索 | ✅ 纯 HTTP，weapi 加密 | ✅ 纯 HTTP，**无签名无 cookie** | ✅ 纯 HTTP，无签名 | ✅ 纯 HTTP，车机通道免登录 |
| 单曲详情 | ✅ | ✅（musicu） | ⚠️ 用搜索接口代替 | ✅ |
| 播放地址 | ✅ 纯 HTTP，需登录拿高音质；VIP 歌拿不到 | 🔒 musicu + 登录 cookie | 🔒 md5 签名 + 登录 userid/token | ✅ 纯 HTTP（车机通道），可能只给受保护音源 |
| 歌词 | ⚠️ 接口偶发卡 14s/163s，源码加 8s 超时兜底 | ❌ 未接入 | ❌ 未接入 | ❌ 接口存在但 `data=null` |
| 歌单列表 | ✅ | 🔒 musicu + `tmeLoginType` | ❌ Web/App 接口全被拒 | 🔒 `/luna/pc/me/playlist` |
| 歌单曲目 | ✅ | 🔒 `CgiGetDiss`（上限 100/页） | ❌ 只有「页面抓取」通道 | ❌ 需 a_bogus |
| 每日推荐 | ✅ | ❌ 未接入 | ❌ | ✅ 车机 `/feed/song-tab/`（公开） |
| 喜欢/收藏 | ✅ `/weapi/radio/like` | 🔒 写接口在 Node 版未实现（只读 dirId=201） | ❌ | ❌（只能读到歌单元信息） |
| 扫码登录 | ✅ 纯 HTTP 可完整实现 | ❌ 需官方网页窗口 | ❌ 需官方网页窗口 | ❌ 需 bdms.js 签名（Electron 隐藏窗口） |

### 0.2 一句话结论

- **网易云**：唯一可以「纯 HTTP 完整实现搜索 + 播放 + 歌词 + 歌单 + 扫码登录」的平台。QR 登录必须走**明文 `/api/**`** 接口，不能走 weapi。
- **QQ 音乐**：搜索完全免签免登录（`client_search_cp`）；播放与歌单要 `musicu.fcg` + 登录 cookie + `comm.tmeLoginType/g_tk/authst` 三件套，缺一个就是 `code=500001`。登录本身只能靠「官方网页登录后抓 cookie」，无 WebView 时必须让用户手动粘贴 cookie。
- **酷狗**：搜索免签；播放要 `md5(hash+"kgcloud")` 签名 + 登录 `userid` + `token`（cookie 名是 `t` 不是 `token`）。任何「我的歌单」接口都被 WAF 拒绝（`Access Deny !!!` / 20017），只有 m 站 `/plist/list/<uid>` 在**移动 UA** 下能返回 JSON。
- **汽水**：曲库（搜索/播放/推荐/歌单曲目）走**车机开放平台公开通道**，完全免登录、纯 HTTP，是最省事的一路；但「我的歌单」要登录 cookie，而**登录本身在纯 WinForms 里做不了**（`a_bogus` 只能由官方 `bdms.js` 生成）。

### 0.3 最大三个坑（先记住）

1. **QQ `comm` 有两个变体，别混**：播放接口（`vkey.GetVkeyServer`）用 `ct:19`，只要 `{uin, format, ct, cv, authst}`；**用户数据接口**（歌单/曲目）用 `ct:24`，必须补 `tmeLoginType:"1"` + `g_tk=hash33(qm_keyst)` + `authst=qm_keyst`，缺一个就是 `code=500001`。微信扫码登录得到的 `uin` 是 19 位 `wxuin`。另外 Cookie 必须用**全量** raw（白名单会丢 `pgv_pvid`/`_tme_did`）。
2. **酷狗什么都得带 Referer + 移动 UA**：搜索必须 `Referer: https://www.kugou.com/`；播放必须 `Referer: https://m.kugou.com/`；歌单接口只认移动 UA，且 Node 的 undici 会被 WAF 直接回 `Access Deny !!!`——C# 的 `HttpClient` 指纹同样可能被拒，歌单这条路基本等于不可用。
3. **本地必须做音频代理**：QQ（`y.qq.com`）、酷狗（`m.kugou.com`）、网易云（`music.163.com`）、汽水（`douyin.com`）的 CDN 都要 Referer 才稳；而 WPF/WinForms 的 `MediaPlayer`/`NAudio` 无法给请求加 header。C# 端必须用 `HttpListener` 起一个本地代理（`http://127.0.0.1:<port>/stream?src=...`），带 header 转发上游，并把 `Range` 透传，否则拖动进度条会失效。

---

## 1. 本地 HTTP 端点总表（Electron 版对外面，C# 版可按需保留/简化）

Node 版 `server.mjs` 的默认监听：`127.0.0.1:7665`（`MVPORT`/`PORT` 环境变量可覆盖，端口占用时最多换 5 次随机端口）。所有响应统一为 JSON，成功带 `ok:true`，失败 `{ok:false,error:"..."}`。前端 `public/js/api.js` 在 `!data.ok` 时直接 `throw new Error(data.error)`。

> C# 版如果不再需要 Web 前端，§1 可以只保留 `search / providerUrl / stream / accounts / login` 这几条。但**字段结构建议完全照抄**，因为前端 JS 与它绑定。

### 1.1 基础

| 路由 | 方法 | 查询/表单参数 | 返回 | 前端是否用 |
| --- | --- | --- | --- | --- |
| `/api/health` | GET | - | `{ok:true, loggedIn:boolean, profile:object\|null, nowHour:number}` | ✅ 启动时探活 |
| `/api/settings` | GET | - | `{ok:true, settings:object}` | ✅ |
| `/api/settings` | POST | body: `{settings:{...}}` 或裸对象（浅合并） | `{ok:true, settings:object}` | ✅ |
| `/api/state` | GET / POST | body: 任意 JSON（桌面歌词共享状态） | `{ok:true}` / 400 `{ok:false,error:'bad json'}` | ✅ |
| `/api/app` | POST | `?action=<name>` + JSON body | `{ok:true, ...result}`；无桌面宿主时 `{ok:false,error:'no desktop host'}` | ✅（重载/登录/窗口） |

`/api/settings` 的读写实现要点：读文件先去 UTF-8 BOM（`\uFEFF`），解析失败或非对象返回 `{}`；写文件先写 `.tmp` 再 `rename` 原子替换（避免半个 JSON）。

### 1.2 搜索与歌曲

| 路由 | 方法 | 参数 | 返回 |
| --- | --- | --- | --- |
| `/api/search` | GET | `q`（必填）、`limit=30`、`offset=0`、`src=ne\|qq\|kg\|qs\|all`（默认 `ne`） | `{ok:true, src, total:number, songs:Song[]}` |
| `/api/song` | GET | `id` | `{ok:true, song:Song}` |
| `/api/url` | GET | `id`（网易云） | info 原样展开 + `stream:"/api/stream?id=..."`，即 `{url, type, br, size, fee, playable, reason, stream}`（前端要求带 `ok:true`，C# 实现请补上） |
| `/api/provider/url` | GET | `src=qq&mid=<songmid>&mediaMid=<media_mid>`；`src=kg&hash=<hash>`；`src=qs&id=<trackId>&quality=high` | QQ/KG：`{ok:!!url, src, url, format?, reason, error?}`；QS：`{ok, src, url, format, quality, reason, error?}` |
| `/api/stream` | GET | `id`（网易云），支持 `Range` | 音频字节流（`audio/*`，206/200） |
| `/api/provider/stream` | GET | `src=qq\|kg\|qs` + `id`/`mid`/`hash` + `mediaMid`，支持 `Range` | 音频字节流 |
| `/api/img` | GET | `u=<urlencoded 图片地址>` | 图片字节流（`Cache-Control: public, max-age=86400`） |
| `/api/lyric` | GET | `id`（网易云） | `{ok:true, lrc, tlyric, klyric, noLyric:boolean, cached?, error?}` |
| `/api/toplists` | GET | `cat=全部`、`limit=30`、`offset=0` | `{ok:true, playlists:Playlist[], total?}`（内部 `...data` 展开） |

`/api/search` 的关键行为：

- `src=all`：四平台并发（`Promise.allSettled`）→ 只取成功结果 → **交错合并**（第 1 轮每平台各取 1 首、第 2 轮再各取 1 首……直到凑满 `limit`）→ 再跑 `mergeAcrossPlatforms` 去重（同一首歌在不同平台只留一条，`sources` 里记多个来源）。前端拿到 `songs[i].sources` 后按顺序尝试播放。
- 单平台 `src=qq|kg|qs` 走 `providers.searchBySource`，返回的 `songs` 与 `ne` 同构（见 §2）。
- `q` 为空直接 `{ok:true, total:0, songs:[]}`。

### 1.3 歌单 / 收藏 / 每日推荐

| 路由 | 方法 | 参数 | 返回 |
| --- | --- | --- | --- |
| `/api/mine` | GET | - | `{ok:true, loggedIn:boolean, profile:object\|null, playlists:Playlist[]}` |
| `/api/me/overview` | GET | - | `{ok:true, profiles:Profile[], capabilities:{[src]:Caps}, loggedInCount:number}` |
| `/api/mine/playlists` | GET | `src=all\|ne\|qq\|kg\|qs` | `{ok:true, src, groups:PlaylistGroup[], loggedInCount:number}` |
| `/api/playlist` | GET | `id`（网易云） | `{ok:true, playlist:{id,name,coverImgUrl,description,trackCount,tracks[]}}` |
| `/api/playlist/tracks` | GET | `src=ne\|qq\|kg\|qs`、`id` | `{ok:true, src, playlist:Playlist, songs:Song[]}`；异常 502 `{ok:false,error:'歌单加载失败'}` |
| `/api/daily` | GET | - | `{ok:true, loggedIn, songs:Song[]}`（网易云每日推荐，最多 200 首） |
| `/api/recommend` | GET | `limit=12` | `{ok:true, playlists:{id,name,picUrl,playCount,copywriter}[]}`（网易云推荐歌单） |
| `/api/like` | GET | `id`、`like=1\|0` | 未登录 `{ok:false,error:'请先登录'}`（HTTP 200）；成功 `{ok:true, liked:boolean, ...}` |
| `/api/qs/recommend` | GET | `limit=20`、`scene` | `{ok:true, songs, hasMore}`（汽水每日推荐，免登录） |
| `/api/qs/scenes` | GET | - | `{ok:true, scenes:[{id,name,group}]}` |
| `/api/qs/playlists` | GET | `q`、`limit=20` | `{ok:true, playlists:Playlist[]}` |
| `/api/qs/playlist` | GET | `id`、`ownerId`、`limit=100` | `{ok:true, playlist, songs}` |

`/api/mine/playlists` 的 `groups` 每项结构（**C# 版最值得照抄的聚合结构**）：

```json
{
  "src": "qq",
  "label": "QQ 音乐",
  "supported": true,
  "loggedIn": true,
  "ok": true,
  "items": [ /* Playlist[] */ ],
  "error": "",
  "note": ""
}
```

- `supported=false` → 该平台没有 `userPlaylists` 能力位，`note` 说明原因；
- `loggedIn=false` → `note="未登录"`；
- 请求超时/异常 → `ok:false` + `error`，且**不缓存这次失败**；
- 整体 TTL 600s，账号指纹变化（`src:loggedIn:userId` 串）会换缓存键。

### 1.4 登录

| 路由 | 方法 | 参数 | 返回 |
| --- | --- | --- | --- |
| `/api/accounts` | GET | - | `{ok:true, ne:{supported,loggedIn,profile}, qq:{supported,loggedIn,playbackReady,partial,nickname,note}, kg:{supported,loggedIn,playbackReady,nickname}, qs:{supported,loggedIn,nickname,avatar,vip,playbackReady,note}}` |
| `/api/login/qr` | GET | `src=ne\|qs`；`mode=rewrite\|passport`（qs） | ne：`{ok:true, key, svg}`（SVG 文本）；qs：`{ok:true, key, svg:"<img ...>" , mode, tip}`，失败 502；网页模式无桌面能力时 501 |
| `/api/login/check` | GET | `src`、`key` | ne：`{ok:true, status:"waiting\|scanned\|expired\|ok", profile?}`；qs：`{ok:true, status, message?}` 或 `{ok:true,status:"ok",profile:{nickname,avatar},account}` |
| `/api/login/import` | POST | body `{src:"qq"\|"kg", cookie:"a=1; b=2"}` | `{ok:true, account:object}` / 400 `{ok:false,error}` |
| `/api/login/logout` | POST | body `{src}` | `{ok:true}` |
| `/api/logout` | POST | - | `{ok:true}`（只登出网易云） |

`/api/accounts` 里 `ne.loggedIn` 依赖 `await ncm.account()`——Node 版曾因漏 `await` 导致永远 `false`，C# 版别犯。

### 1.5 壁纸（可选，与音乐无关）

`/api/wallpaper/engine`（扫描 Steam Wallpaper Engine 创意工坊 431960）、`/api/wallpaper/file?p=`、`/api/wallpaper/meta`、`POST /api/wallpaper`、`/api/wallpaper`（视频流，支持 Range，越界 416）。C# 版若保留，注意 `file` 白名单校验（只允许扫描结果里的绝对路径），否则等于开了任意文件读取。

### 1.6 前端实际消费的字段（实现兼容性清单）

C# 版若还要复用现有 `public/js/api.js` + `app.js`，下面这些字段名一个都不能改：

| 场景 | 字段 |
| --- | --- |
| 搜索/播放列表渲染 | `songs[].id`、`name`、`artists[]`（数组，前端 `join(' / ')`）、`album`、`picUrl`、`duration`、`fee`、`source`、`mediaMid`、`sources[]` |
| 多源兜底播放 | `song.sources[].{src,id,mediaMid,fee}`（按数组顺序逐个试）；`song.fee === 1 \|\| sources.some(s => s.fee === 1)` → 打 VIP 标记 |
| 播放地址 | `providerUrl` 返回的 `url`、`reason`；`providerStream(src,id,mediaMid)` 返回的是**可直接喂给 `<audio>` 的 URL 字符串** |
| 歌单卡片 | `playlist.cover \|\| playlist.coverImgUrl`、`playlist.name`、`playlist.trackCount` |
| 账号卡片 | `acc.playbackReady`（`false` 时文案是「已登录」而不是「已连接，可以播放」）、`acc.nickname`、`acc.loggedIn` |
| 登录 | `loginQr(src,mode)` 的 `key` 与 `svg`；`loginCheck(key,src)` 的 `status`（`waiting`/`scanned`/`expired`/`ok`/`verify`）与 `message` |
| 首页 | `daily()`、`mine()`、`recommend(12)`、`minePlaylists('all')` 四个并发请求 |

### 1.7 典型响应示例（照抄用）

`GET /api/search?q=晴天&limit=3&src=all`（已合并去重，`sources` 有多条说明多平台命中同一首）：

```jsonc
{
  "ok": true, "src": "all", "total": 3,
  "songs": [{
    "key": "ne:1901371647",
    "source": "ne", "id": 1901371647, "mediaMid": "1901371647",
    "name": "晴天", "artists": ["周杰伦"], "album": "叶惠美", "albumId": 1886010,
    "picUrl": "https://p1.music.126.net/....jpg",
    "duration": 269000, "fee": 0,
    "sources": [
      { "src": "ne", "id": 1901371647, "mediaMid": "1901371647", "fee": 0 },
      { "src": "qq", "id": "003OUlho2HcRHC", "mediaMid": "003OUlho2HcRHC", "fee": 0 }
    ]
  }, { /* ... */ }]
}
```

`GET /api/provider/url?src=qq&mid=003OUlho2HcRHC&mediaMid=003OUlho2HcRHC`：

```jsonc
{ "ok": true, "src": "qq",
  "url": "https://ws.stream.qqmusic.qq.com/C400003OUlho2HcRHC.m4a?guid=123&vkey=ABC&uin=456&fromtag=120032",
  "format": "m4a" }
```

拿不到时：

```jsonc
{ "ok": false, "src": "qq", "url": "",
  "reason": "QQ 返回无权限（104003）：这首歌全部音质都需要 VIP", "error": "" }
```

`GET /api/accounts`：

```jsonc
{
  "ok": true,
  "ne": { "supported": true, "loggedIn": true,
           "profile": { "userId": 123456, "nickname": "xxx", "avatarUrl": "https://p1.music.126.net/..." } },
  "qq": { "supported": true, "loggedIn": true, "playbackReady": true, "partial": false,
           "nickname": "", "note": "" },
  "kg": { "supported": true, "loggedIn": false, "playbackReady": false, "nickname": "" },
  "qs": { "supported": true, "loggedIn": false, "nickname": "", "avatar": "", "vip": false,
           "playbackReady": true,
           "note": "登录态已就绪；曲库搜索与播放走公开通道，无需登录也能用" }
}
```

> `ne.profile` 是网易云**原始** profile（`userId/nickname/avatarUrl`，注意不是 `avatar`），与 `qq/kg/qs` 的扁平结构不同——这是 Node 版遗留的不一致，C# 版建议统一，但前端读取时两种都要兼容。

`GET /api/mine/playlists?src=all`：

```jsonc
{
  "ok": true, "src": "all", "loggedInCount": 2,
  "groups": [
    { "src": "ne", "label": "网易云", "supported": true, "loggedIn": true,
      "ok": true, "error": "", "note": "",
      "items": [{ "key": "ne:123", "source": "ne", "id": 123, "name": "我喜欢的音乐",
                  "cover": "https://p1.music.126.net/...", "trackCount": 120,
                  "creator": "xxx", "description": "", "updatedAt": 1730000000,
                  "sources": [{ "src": "ne", "id": 123 }] }] },
    { "src": "kg", "label": "酷狗音乐", "supported": true, "loggedIn": false,
      "ok": true, "error": "", "note": "未登录", "items": [] }
  ]
}
```

---

## 2. 统一数据模型（四平台都必须产出这个形状）

### 2.1 Song

```jsonc
{
  "key": "qq:003OUlho2HcRHC",   // `${source}:${id}`
  "source": "qq",                // ne | qq | kg | qs
  "id": "003OUlho2HcRHC",        // 平台内唯一 ID（ne 是数字串；qq 是 songmid；kg 是 hash；qs 是 track id）
  "mediaMid": "003OUlho2HcRHC",  // 可选，QQ 的 media_mid；缺省时 C# 端用 id 兜底
  "name": "晴天",
  "artists": ["周杰伦"],          // 一定是数组；前端 join(' / ')
  "album": "叶惠美",
  "albumId": "0025NhlN2yWrP4",
  "picUrl": "https://y.gtimg.cn/music/photo_new/T002R300x300M0000025NhlN2yWrP4.jpg",
  "duration": 269000,            // 毫秒（唯一例外见 §4.3 QQ 歌单曲目坑）
  "fee": 1,                      // 0=免费, 1=VIP/付费（前端据此打标记并尝试降级音质）
  "sources": [                   // 聚合搜索合并后的多来源
    { "src": "qq", "id": "003OUlho2HcRHC", "mediaMid": "003OUlho2HcRHC", "fee": 1 }
  ]
}
```

C# 建议直接定义：

```csharp
sealed class Song {
    public string Key, Source, Id, MediaMid, Name, Album, AlbumId, PicUrl;
    public List<string> Artists = new List<string>();
    public long Duration;      // ms
    public int Fee;            // 0/1
    public List<SongSource> Sources = new List<SongSource>();
}
sealed class SongSource { public string Src, Id, MediaMid; public int Fee; }
```

### 2.2 Playlist

```jsonc
{
  "key": "qq:9801570738",
  "source": "qq",
  "id": "9801570738",
  "name": "我喜欢",
  "cover": "https://y.gtimg.cn/...",
  "trackCount": 120,
  "creator": "nickname",
  "description": "",
  "updatedAt": 1730000000,       // 秒级时间戳（各平台原样透传，未统一单位）
  "sources": [{ "src": "qq", "id": "9801570738" }]
}
```

### 2.3 Profile（账号）

```jsonc
{
  "source": "qq",
  "label": "QQ 音乐",
  "loggedIn": true,
  "userId": "123456789",
  "nickname": "xxx",
  "avatar": "",
  "vip": false,
  "playbackReady": true,   // false 表示「登录了但播放授权没生成」（QQ 常见 partial 态）
  "note": "",
  "capabilities": {
    "search": true, "playUrl": true, "userPlaylists": true,
    "playlistTracks": true, "liked": true, "recent": false, "daily": false
  }
}
```

### 2.4 跨平台去重与合并（`src=all` 时必须实现）

源码 `providers.mjs` 的 `mergeAcrossPlatforms` 逻辑，逐条照抄：

1. 优先级 `SRC_RANK = {ne:0, qq:1, kg:2, qs:3}`。
2. 歌名归一化 `normName`：转小写；全角括号 `（）【】` → 半角；删除所有空白与这些标点：`· ・ , ， . 。 ! ！ ? ？ ' " “ ” ‘ ’ - — _ / \`。
3. 歌手判定 `sameArtist`：两边歌手名集合**求交集**即算同一歌手；任一方为空则放行。
   > 源码注释：三平台歌手写法差异大，只比 `artists[0]` 会漏合并。
4. 命中后 `pushSource`：按 `src + String(id)` 去重追加到 `sources`。
5. 择优替换主记录：`优先级更高 || (旧无 picUrl 且新有) || (旧无 duration 且新有)` → 用新记录替换；`duration` 取两者最大值。
6. 输出前 `sources` 按 `SRC_RANK` 排序，删内部字段 `__artists`；
7. 最后按 `sources.length` 降序、同数量保持原下标（稳定排序）。

---

## 3. 网易云（ne）

### 3.1 weapi 加密（核心，必须精确）

源码 `server/ncm.mjs`。**这套是 weapi**——Node 版没有使用 eapi（`/eapi/xxx` 的 AES-CBC + 自定义 header）也没有用 linuxapi，C# 版不需要实现它们；只有扫码登录走明文 `/api/**`（见 §3.4）。常量：

```
PRESET_KEY = "0CoJUm6Qyw8W8jud"      // 16 字节
IV         = "0102030405060708"      // 16 字节
PUB_KEY    = "010001"                // hex，即 RSA 公钥指数 e = 65537
MODULUS    = "00e0b509f6259df8642dbc35662901477df22677ec152b5ff68ace615bb7b725152b3ab17a876aea8a5aa76d2e417629ec4ee341f56135fccf695280104e0312ecbda92557c93870114af6c9d05c4f7f0c3685b7a46bee255932575cce10b424d813cfe4875d3e82047b97ddef52741d546b8e289dc6935b3ece0462db0a22b8e7"   // 256 hex = 128 字节
BASE       = "https://music.163.com"
UA         = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36"
```

**第一层 AES**

```
aesEncrypt(text, key) = Base64( AES-128-CBC( UTF8(text), key=UTF8(key), iv=UTF8(IV), padding=PKCS7 ) )
```

**随机密钥**

```
secret = 16 个字符的随机 hex 串
// 源码：crypto.randomBytes(8).toString('hex').slice(0,16)
```

**第二层**

```
params    = aesEncrypt( aesEncrypt(JSON.stringify(payload), PRESET_KEY), secret )
encSecKey = rsaEncrypt(secret)
```

**RSA**

```
rsaEncrypt(text):
    // 关键：先把字符串按「字符」反转（不是字节反转）
    reversed = reverse(text)
    m = BigInt( "0x" + hex(UTF8(reversed)) )      // 文本按大端整数解释
    c = m ^ 0x10001 mod MODULUS                  // 模幂，e = 65537
    return hex(c) 左侧补零到 256 个字符
```

C# 实现要点（.NET Framework 4.8 没有现成「文本转大数模幂」API）：

```csharp
static string Aes(string text, string key) {
    using (var aes = new AesManaged { Mode = CipherMode.CBC, Padding = PaddingMode.PKCS7 })
    {
        aes.Key = Encoding.UTF8.GetBytes(key);                       // 16 字节
        aes.IV  = Encoding.UTF8.GetBytes("0102030405060708");
        using (var enc = aes.CreateEncryptor())
            return Convert.ToBase64String(enc.TransformFinalBlock(Encoding.UTF8.GetBytes(text), 0, Encoding.UTF8.GetByteCount(text)));
    }
}

// 大数模幂：用 System.Numerics.BigInteger（.NET 4.8 自带 System.Numerics.dll）
static string RsaEncrypt(string text) {
    var rev = new string(text.Reverse().ToArray());
    var bytes = Encoding.UTF8.GetBytes(rev);
    // 大端字节序 → 正数
    var arr = new byte[bytes.Length + 1];           // 末尾补 0，保证符号位为 0
    Array.Copy(bytes, arr, bytes.Length);
    var m = new BigInteger(arr);                    // 小端读取，所以补 0 在末尾
    var e = new BigInteger(new byte[] { 0x01, 0x00, 0x01, 0x00 });  // 65537 小端
    var n = ParseHexBigEndian(MODULUS);             // 大端 hex → BigInteger
    var c = BigInteger.ModPow(m, e, n);
    var hex = c.ToString("x").TrimStart('0');
    return hex.PadLeft(256, '0');
}
```

> `MODULUS` 以 `00` 开头是为了给 BigInteger 留符号位；`ParseHexBigEndian` 要按大端拼接（先反转字节再用 `new BigInteger`）：

```csharp
static BigInteger ParseHexBigEndian(string hex) {
    if (hex.Length % 2 == 1) hex = "0" + hex;
    var bytes = new byte[hex.Length / 2];
    for (int i = 0; i < bytes.Length; i++)
        bytes[i] = Convert.ToByte(hex.Substring((bytes.Length - 1 - i) * 2, 2), 16); // 末尾才是高字节
    return new BigInteger(bytes);
}
```

**请求体**

```
POST https://music.163.com/weapi/<path>?csrf_token=<csrf>
Content-Type: application/x-www-form-urlencoded
Body: params=<urlencoded base64>&encSecKey=<urlencoded 256 hex>
```

`payload` 里会自动补一个 `csrf_token`（值即当前 cookie 里的 `__csrf`，没有就空串），同时 URL query 上也带一份。

**必需 headers**

```
User-Agent: <UA>
Referer:    https://music.163.com/
Origin:     https://music.163.com
Cookie:     os=pc; appver=2.9.7; channel=netease; __remember_me=true; [登录后追加 MUSIC_U=...; __csrf=...]
```

> 固定 cookie 前缀 `os=pc; appver=2.9.7; channel=netease; __remember_me=true` 是必须的——缺了会被降级成访客。登录态核心是 `MUSIC_U`。

**Cookie 落地**：保存响应 `Set-Cookie` 的键值对到 `session.json`；`Max-Age=0` 或空值表示删除。

**明文接口**（`/api/**`）：不走加密，直接 `application/x-www-form-urlencoded` POST（或 GET），仍然带同样的 UA/Referer/Cookie。

### 3.2 业务接口

| 功能 | 方法/路径 | 请求字段 | 取响应字段 |
| --- | --- | --- | --- |
| 搜索 | `POST /weapi/cloudsearch/pc` | `{s, type:1, limit, offset, total:true}` | `result.songCount` → total；`result.songs[]` |
| 搜索（回退） | `POST /weapi/v1/search/get` | 同上 | 同上 |
| 歌曲详情 | `POST /weapi/v3/song/detail` | `{c: "[{\"id\":\"<id>\"}]"}`（**字符串化的 JSON 数组**） | `songs[]` |
| 播放地址 | `POST /weapi/song/enhance/player/url/v1` | `{ids:"[<id>]", level:"exhigh", encodeType:"aac"}` | `data[0]` → `url/type/br/size/fee/freeTrialInfo` |
| 歌词 | `POST /weapi/song/lyric` | `{id, lv:-1, kv:-1, tv:-1, rv:-1}` | `lrc.lyric`、`tlyric.lyric`、`klyric.lyric`、`nolyric` |
| 歌单详情 | `POST /weapi/v6/playlist/detail` | `{id, n:1000, s:8}` | `playlist{id,name,coverImgUrl,description,trackCount,tracks[]}` |
| 喜欢/取消 | `POST /weapi/radio/like?alg=itembased&trackId=<id>&like=true\|false&time=3` | 无 body | `code` |
| 每日推荐 | `POST /weapi/v3/discovery/recommend/songs` | `{offset:0, limit:200, total:true}` | `data.dailySongs`（旧版 `recommend`） |
| 推荐歌单 | `POST /weapi/personalized/playlist` | `{limit, offset:0, total:true, n:1000}` | `result[]{id,name,picUrl,playCount,copywriter}` |
| 榜单 | `POST /weapi/playlist/list` | `{cat, order:"hot", limit, offset, total:true}` | `playlists[]` |
| 我的歌单 | `POST /weapi/user/playlist` | `{uid, limit:100, offset:0, includeVideo:true}` | `playlist[]` |
| 账号 | `POST /weapi/w/nuser/account/get` | 无 | `profile{userId,nickname,avatarUrl}` |

响应错误判定：`json.code` 存在且不等于 `200`/`800` 时抛错（`800` 是「无版权/未播放」类非致命码，源码放行）。

**字段映射（`cloudsearch` 的 song → 统一 Song）**

```
id        = s.id
name      = s.name
artists   = (s.ar || s.artists).map(a => a.name)
artistIds = 同上 .id
album     = (s.al || s.album).name
albumId   = 同上 .id
picUrl    = (s.al || s.album).picUrl || s.picUrl
duration  = s.dt || s.duration     // 毫秒
fee       = s.fee ?? 0
mv        = s.mv
```

**播放地址字段**

```jsonc
{
  "data": [{
    "id": 1901371647,
    "url": "http://m701.music.126.net/.../xxx.mp3",   // 拿不到时为 null
    "br": 320000,
    "size": 1234567,
    "type": "mp3",
    "fee": 0,
    "freeTrialInfo": null    // 非 null 表示「只能试听 30 秒」
  }]
}
```

`playable = !!url`；`reason = url ? null : (freeTrialInfo ? "trial" : "unavailable")`。

### 3.3 播放地址到底够不够？（回答「outer/url」问题）

- Node 版**只**用 weapi 的 `/weapi/song/enhance/player/url/v1`，**从未**使用外链 `https://music.163.com/song/media/outer/url?id=xxx.mp3`。
- weapi 通道的行为：未登录一般给 128k（`level` 会被降级）；登录后免费账号可拿 `exhigh`（320k）；VIP 歌曲在未登录/VIP 过期时返回 `url=null` 且 `fee=1`，或带 `freeTrialInfo`（30 秒试听）。**这就是源码里 `playable`/`reason` 的来源。**
- 建议 C# 版：只用 weapi 这条；`level` 按 `exhigh → higher → standard` 依次降级重试（源码固定 `exhigh`，但降级更稳）。**不要**依赖 `outer/url`：它对未登录用户经常只回 128k 甚至 403，且必须带 Referer，Node 版没有验证过。

### 3.4 扫码登录（纯 HTTP，最完整的一条）

**必须用明文 `/api/**`，不能用 weapi。** 源码注释原文：

> /weapi 版本会把 801/802/803 当成错误抛掉，且确认登录后只回 800（表现为「授权完就过期」）。

步骤：

1. **取 unikey**
   ```
   POST https://music.163.com/api/login/qrcode/unikey
   Content-Type: application/x-www-form-urlencoded
   Body: type=1
   → { "code":200, "unikey":"6a1b2c..." }
   ```
   二维码内容：`https://music.163.com/login?codekey=<unikey>`（用任意 QR 库渲染成 PNG/位图即可；Node 版用 `qrcode` npm 包输出 SVG）。

2. **轮询**
   ```
   POST https://music.163.com/api/login/qrcode/client/login
   Body: key=<unikey>&type=1
   → { "code": 800|801|802|803 }
   ```

3. **状态码映射**

   | code | 含义 | 处理 |
   | --- | --- | --- |
   | `801` | 等待扫码 | `status="waiting"` |
   | `802` | 已扫码待确认 | `status="scanned"` |
   | `803` | 授权成功 | 调 `account()` 取资料；成功回 `status="ok"` |
   | `800` | 过期 | **先再调一次 `account()`**：`803` 只回一次，可能被别的轮询吃掉了；有账号就 `ok`，否则 `expired` |
   | `200` | 兼容码 | 同 `803` |

4. **账号接口**：`POST /weapi/w/nuser/account/get` → `profile{userId,nickname,avatarUrl}`。

5. **Cookie 落地**：登录成功后服务端会 `Set-Cookie` 一串；必须保存 `MUSIC_U`（核心登录票据）与 `__csrf`。源码把整串 jar 存进 `session.json`。

6. **轮询间隔**：源码前端约 1–2 秒一次。建议 2 秒，最多 3 分钟。

### 3.5 歌单/收藏接口字段

- 我的歌单 `playlist[]`：`id, name, coverImgUrl, trackCount, creator.nickname, description, updateTime`。
- 歌单详情：`playlist.tracks[]` 里每首是 `track` 结构（`id, name, ar[], al{}, dt, fee`），部分歌是 `null`（已下架），要过滤。
- 每日推荐 `data.dailySongs[]` 同 `track` 结构。
- 喜欢接口返回 `{code:200}` 即成功；`like=false` 取消。

---

## 4. QQ 音乐（qq）

### 4.1 搜索：完全免签免登录

```
GET https://c.y.qq.com/soso/fcgi-bin/client_search_cp
    ?format=json
    &p=<page>              // page = floor(offset / limit) + 1
    &n=<limit>
    &w=<urlencode(关键词)>
Headers:
    Referer: https://y.qq.com/
    User-Agent: Mozilla/5.0 ... Chrome/126.0.0.0 ...
```

响应：

```jsonc
{
  "code": 0,
  "data": {
    "song": {
      "totalnum": 100,
      "list": [{
        "songmid": "003OUlho2HcRHC",
        "media_mid": "003OUlho2HcRHC",
        "songname": "晴天",
        "albumname": "叶惠美",
        "albummid": "0025NhlN2yWrP4",
        "interval": 269,                 // 秒！
        "singer": [{ "name": "周杰伦", "mid": "0025C44T2wRwHi" }],
        "pay": { "payplay": 1 }          // 0=免费
      }]
    }
  }
}
```

映射（`providers.mjs`）：

```
id       = songmid
mediaMid = media_mid || songmid
name     = songname || name
artists  = singer[].name
album    = albumname
picUrl   = albummid ? "https://y.gtimg.cn/music/photo_new/T002R300x300M000" + albummid + ".jpg" : ""
duration = (Number(interval) || 0) * 1000
fee      = Number(pay.payplay) === 0 ? 0 : 1
```

**响应字段坑**：`format=json` 必须带，否则返回 `callback(...)` JSONP；`w` 要 URL 编码（中文）；`p` 从 1 开始。

### 4.2 播放地址：`musicu.fcg` + 音质阶梯 + 登录 cookie

**请求**

```
POST https://u.y.qq.com/cgi-bin/musicu.fcg
Headers:
    Content-Type: application/json
    Referer: https://y.qq.com/
    User-Agent: <Chrome 126>
    Cookie: <qq 全量 cookie>
Body:
{
  "comm": {
    "uin": "<uin 字符串>",
    "format": "json",
    "ct": 19,
    "cv": 0,
    "authst": "<qm_keyst 或 qqmusic_key 或 music_key 或 wxskey>"
  },
  "req_0": {
    "module": "vkey.GetVkeyServer",
    "method": "CgiGetVkey",
    "param": {
      "guid": "<1e9+random，字符串>",
      "songmid":   ["<songmid>", "<songmid>", ...],
      "songtype":  [0, 0, ...],
      "uin": "<uin 字符串>",
      "loginflag": 1,
      "platform": "20",
      "filename": [
        "M800<mediaMid>.mp3",
        "F000<mediaMid>.flac",
        "RS01<mediaMid>.flac",
        "C400<mediaMid>.m4a",
        "M500<mediaMid>.mp3"
      ]
    }
  }
}
```

**音质阶梯**（源码 `QQ_FORMATS`，顺序不能改）：

| 前缀 | 扩展名 | 含义 |
| --- | --- | --- |
| `M800` | `.mp3` | 320 kbps MP3（源码注释明确） |
| `F000` | `.flac` | 无损 FLAC |
| `RS01` | `.flac` | 另一种 FLAC 档（源码未注明细节） |
| `C400` | `.m4a` | AAC（免费账号常能拿到的档） |
| `M500` | `.mp3` | 较低码率 MP3（128k 量级） |

**一次请求把 5 个候选全塞进去**：`songmid`/`songtype` 数组长度必须和 `filename` 一致（都指向同一首歌）。服务端对没有权限的档位返回 `result: 104003`，对有的档位返回 `purl`。

源码注释：免费账号申请 `M800`(320k) 会返回 `result=104003`（无权限），必须回退到 `C400`/`M500`。

**响应**

```jsonc
{
  "code": 0,
  "req_0": {
    "code": 0,
    "data": {
      "sip": ["https://ws.stream.qqmusic.qq.com/"],   // 可能多个，取第一个
      "midurlinfo": [{
        "songmid": "003OUlho2HcRHC",
        "filename": "M800003OUlho2HcRHC.mp3",
        "purl": "M800003OUlho2HcRHC.mp3?guid=...&vkey=...&uin=...",   // 无权限时为空串
        "result": 104003                                             // 无权限码
      }, ...]
    }
  }
}
```

> `comm` 变体提醒：上面这个播放请求用 `ct:19`，**不要**加 `tmeLoginType`/`g_tk`；只有 §4.3 的歌单/曲目接口（`ct:24`）才需要三件套。两处混用会得到 `code=500001`。

取数逻辑：

```
遍历 midurlinfo，取第一个 purl 非空的：
    url    = (data.sip[0] ?? "https://ws.stream.qqmusic.qq.com/") + purl
    format = QQ_FORMATS[命中下标].前缀对应的扩展名（mp3/flac/m4a）

全都无 purl：
    若所有 result === 104003 → reason = "QQ 返回无权限（104003）：这首歌全部音质都需要 VIP"
    否则                     → reason = "QQ 返回空播放地址（可能需要 VIP 或授权已过期）"
```

**前置检查**：`playbackReady == false`（只有 uin 没有 key）时**不要发请求**，直接返回「QQ 音乐需要登录后才能播放」。

**关于 `filename[]` 的坑**：`filename` 用的是 `media_mid`（搜索结果的 `media_mid`，通常等于 `songmid`）；老的 `M800<songmid>.mp3` 也能用，但换过 media_mid 的歌必须用 mediaMid。C# 端一律按「`mediaMid ?? songmid`」拼。

### 4.3 用户歌单 / 歌单曲目 / 喜欢（🔒 + 三件套）

`musicu.fcg` 的用户数据模块需要**额外**三个 `comm` 字段，缺一即 `code=500001`：

```jsonc
"comm": {
  "ct": 24,
  "cv": 0,
  "format": "json",
  "uin": "<uin>",
  "tmeLoginType": "1",     // 微信扫码登录必须是字符串 "1"；QQ 扫码是 "0"
  "g_tk": "<hash33(qm_keyst)>",
  "authst": "<qm_keyst>"
}
```

`hash33` 算法（QQ 空间同款）：

```csharp
static uint Hash33(string s) {
    uint h = 5381;
    foreach (char c in s) h += (h << 5) + (uint)c;
    return h & 0x7fffffff;
}
```

JS 原版：`let h = 5381; for (...) h += (h << 5) + s.charCodeAt(i); return h & 0x7fffffff;`（注意 JS 的 `<<` 是 32 位有符号运算，最后 `& 0x7fffffff` 后转字符串——C# 用 `uint` 等价）。

**Cookie 必须全量**：源码用 `qq.raw`（原始键值对）重建 Cookie，而不是 `accounts.mjs` 里那个白名单串。白名单会丢 `pgv_pvid`、`_tme_did`，导致被拒。

**歌单列表**

```jsonc
{ "comm": {...}, "req_0": {
  "module": "music.musicasset.PlaylistBaseRead",
  "method": "GetPlaylistByUin",
  "param": { "uin": "<uin 字符串>" }
} }
```

响应 `req_0.data.v_playlist[]`：

| 字段 | 含义 | 映射到 Playlist |
| --- | --- | --- |
| `dirId` | 目录 ID（`201` = 我喜欢） | `dirid` |
| `tid` / `disstid` | 歌单 ID | `id`（字符串） |
| `dirName` / `title` | 名称 | `name` |
| `picUrl` / `cover` | 封面 | `cover` |
| `songNum` | 曲目数 | `trackCount` |
| `updateTime` | 更新时间 | `updatedAt` |
| `nickname` / `creator` | 创建者 | `creator` |

**歌单曲目**

```jsonc
{ "comm": {...}, "req_0": {
  "module": "music.srfDissInfo.DissInfo",
  "method": "CgiGetDiss",
  "param": {
    "disstid": 9801570738,   // 必须是数字
    "dirid": 201,
    "tag": 1,
    "song_begin": 0,
    "song_num": 100,         // 上限 100
    "userinfo": 1
  }
} }
```

响应 `req_0.data`：`songlist[]`、`total_song_num`、`songlist_size`、`hasmore`、`dirinfo.title`。

单曲字段映射（`qq-user.mjs` 的 `shapeSong`）：

```
id       = mid || songmid
mediaMid = file.media_mid || mid
name     = name || title
artists  = singer[].name
album    = album.name
albumId  = album.mid || pmid
picUrl   = "https://y.gtimg.cn/music/photo_new/T002R300x300M000" + albumMid + ".jpg"
duration = Number(interval) || 0        // ⚠️ 秒，未乘 1000
fee      = Number(song.pay && song.pay.pay_play) || 0
```

**坑**：`duration` 源码直接用 `interval`（秒），没乘 1000，与其它平台（毫秒）不一致。C# 端要么统一乘 1000，要么让 TimeSpan 用秒——**不要混用**。

**分页坑**：`song_num` 上限 100，超过 100 首的歌单只回前 100 首；`hasmore` / `total_song_num` 能拿到，需要循环 `song_begin += 100`。

**喜欢**：在歌单列表里找 `dirId === 201`。源码**只读**，没有实现「点喜欢」的写接口。

**账号资料**：`GetLoginUserInfo` 的 `data.info` 只有 `nick`，没有 uid/uin（源码记录），所以昵称从登录响应的 cookie 也拿不到——QQ 版账号卡片昵称经常为空，属正常。

### 4.4 QQ 登录（无 WebView 的降级方案）

Node 版做法：`BrowserWindow` 打开 `https://y.qq.com/n/ryqq/profile`（分区 `persist:mvplayer-qqmusic-login`），自动点「登录」，轮询 cookie 每 1200ms，命中 `hasQQLogin` 就 `POST /api/login/import {src:"qq", cookie}`。

判定函数（等价 C# 实现）：

```csharp
bool HasQQLogin(string cookie) {
    var uin = GetCookie(cookie, "uin") ?? GetCookie(cookie,"qqmusic_uin") ?? GetCookie(cookie,"p_uin") ?? GetCookie(cookie,"wxuin");
    uin = new string((uin ?? "").Where(char.IsDigit).ToArray());
    var key = GetCookie(cookie,"qm_keyst") ?? GetCookie(cookie,"qqmusic_key") ?? GetCookie(cookie,"music_key") ?? GetCookie(cookie,"wxskey");
    var loose = key ?? GetCookie(cookie,"p_skey") ?? GetCookie(cookie,"skey");
    return !string.IsNullOrEmpty(uin) && !string.IsNullOrEmpty(loose);
}
```

`playbackReady` 另外要求 `key`（`qm_keyst` 系）存在——只有 `p_skey`/`skey` 时是 `partial`（能查资料、不能播放）。

**纯 HTTP 能否替代？**

- 源码**没有**实现 QQ 的纯 HTTP 扫码协议（`ptqrshow`/`ptqrlogin`）。QQ 音乐用的是 QQ 账号体系（`xui.ptlogin2.qq.com`），理论上有纯 HTTP 路线，但需要处理 `ptqrtoken`、`qrsig`、多次跳转与 `check_sig`，**Node 版从未验证**，本文档不给出未经实测的细节。
- **推荐路径（纯 WinForms 唯一稳的）**：
  1. 引导用户用系统浏览器（`Process.Start`）打开 `https://y.qq.com/` 并登录；
  2. 让用户从浏览器 DevTools 或 cookie 导出工具复制 cookie 串；
  3. WinForms 提供「粘贴 cookie」输入框 + `POST /api/login/import` 等价逻辑；
  4. 校验：`uin`（数字）+ `qm_keyst`（或 `qqmusic_key`/`music_key`/`wxskey`）都存在才算 `playbackReady`。
- 关键 cookie 名：`uin`（或 `qqmusic_uin`/`p_uin`/`wxuin`）、`qm_keyst`（或 `qqmusic_key`/`music_key`/`wxskey`）、以及播放必需的 `pgv_pvid`/`_tme_did`（**不要过滤掉**）。
- 微信扫码得到的 `uin` 是 19 位 `wxuin`，`tmeLoginType` 必须是 `"1"`；QQ 账号登录是 `"0"`。

### 4.5 QQ 的「不可靠/未接入」清单

| 功能 | 状态 | 说明 |
| --- | --- | --- |
| 歌词 | ❌ 未接入 | Node 版没有任何 QQ 歌词实现 |
| 每日推荐 | ❌ 未接入 | 同上 |
| 写「喜欢」 | ❌ 未实现 | 只读 `dirId=201` |
| 推荐/榜单 | ❌ 未接入 | 只有搜索 |
| 歌单封面/昵称 | ⚠️ | `picUrl`/`nickname` 在部分响应里缺失，需空值兜底 |

---

## 5. 酷狗（kg）

### 5.1 搜索（免签，但必须带 Referer）

```
GET https://songsearch.kugou.com/song_search_v2
    ?keyword=<urlencode>
    &page=<1 起>
    &pagesize=<limit>
    &platform=WebFilter
    &userid=0
    &clientver=2000
    &iscorrection=1
    &privilege_filter=0
    &filter=10
Headers:
    Referer: https://www.kugou.com/
    User-Agent: <Chrome 120>
```

响应 `data.lists[]`，`data.total`。

映射（`providers.mjs`）：

```
hash     = FileHash || HQFileHash || SQFileHash || ResFileHash
mediaMid = HQFileHash || FileHash
id       = hash
name     = SongName || FileName   (trim)
artists  = SingerName 按 /[、&,，\/]/ 切分
album    = AlbumName
picUrl   = AlbumID ? "https://imge.kugou.com/stdmusic/240/" + AlbumID + ".jpg" : ""
duration = Duration * 1000
fee      = (Privilege >= 10 && Privilege !== 0) ? 1 : 0
```

音质对应：`FileHash` = 128k、`HQFileHash` = 320k、`SQFileHash` = flac。

**证书坑（重要）**：不要再试 `mobilecdn.kugou.com`——它的 HTTPS 证书是腾讯 CDN 的，会报 `ERR_TLS_CERT_ALTNAME_INVALID`（源码注释原文）。只用 `songsearch.kugou.com`。

### 5.2 播放地址（🔒 + md5 签名）

前置：必须已导入酷狗 cookie（`userid` 非 0 且 `token` 非空），否则直接返回「酷狗需要登录后才能播放」。

```
key = md5( lower(hash) + "kgcloud" )

GET https://m.kugou.com/app/i/getSongInfo.php
    ?cmd=playInfo
    &hash=<hash>
    &key=<key>
    &userid=<userid>
    &token=<token>
Headers:
    Referer: https://m.kugou.com/
    User-Agent: <Chrome 120>
```

响应：

```jsonc
{
  "status": 1,
  "url": "http://fs.audio.kugou.com/.../xxx.mp3",   // 成功
  "backup_url": ["http://.../yyy.mp3"],             // 备用地址（源码未用，建议兜底）
  "error": "...",                                   // 失败时
  "fileName": "晴天 - 周杰伦",
  "timeLength": 269
}
```

源码只取 `json.url`；失败用 `json.error`，没有就回「酷狗返回空播放地址」。**建议 C# 版加 `backup_url[0]` 兜底**。

签名算法意图：`key` 是服务端约定的「hash + 固定盐」的 md5，盐就是 `kgcloud`（小写）。`hash` 必须转小写后再拼。

### 5.3 我的歌单：三条路全被 WAF 拒绝（❌）

源码记录的三条失败路径（照抄这些结论可以省你几天）：

1. **App 云歌单接口**（签名已复刻成功，但仍被拒）
   ```
   POST https://gateway.kugou.com/v7/get_all_list
   Header: x-router: cloudlist.service.kugou.com
   签名: md5( SALT + sorted(k=v 拼接) + JSON.stringify(data) + SALT )
   SALT = "OIlwieks28dk2k092lksi2UIkp"
   query: {dfid, mid, uuid:"-", appid:"1005", clientver:"20489", clienttime, token, userid, plat:1}
   body:  {userid, token, total_ver:979, type:2, page:1, pagesize:30}
   UA:    "Android15-1070-11083-46-0-DiscoveryDRADProtocol-wifi"
   额外 header: kg-rc / kg-thash / kg-rec / kg-rf
   ```
   结果：越过 WAF（不再是 `Access Deny`），但业务层回 `{"status":0,"error_code":20017}`；不带 token 回 `20010`；换 mid/plat/v6~v8 全部 `20017`。**结论：网页拿到的 `t` token 与 App 端绑定，这条路走不通。**

2. **Web 接口**：`mobiles.kugou.com/api/v3/user/playlist`、`wwwapi.kugou.com/yy/index.php?r=user/playlist` → 一律 `Access Deny !!!`；`m.kugou.com/api/v3/*` → `No Action Found!`；`www.kugou.com/*` → 404 或 684KB 反爬页。

3. **唯一可行**：Electron 登录分区里**页面上下文内的 fetch**（Chromium 网络栈 + 页面 cookie + 正确 TLS 指纹），或 m 站 `/plist/list/<uid>` / `/plist/index/<uid>`，**且只对移动 UA 返回 JSON**（桌面 UA 会 301 到 www 首页）。

**C# 的现实**：`HttpClient` 的 TLS/HTTP 指纹与 Chromium 不同，WAF 大概率同样拒绝。**建议直接标为不支持**，或退化为「用户粘贴歌单链接 → 抓页面 `a[href*="mixsong"]`」：

```
页面 URL 形如 https://www.kugou.com/yy/special/single/<sid>.html
或        https://www.kugou.com/songlist/<sid>/
抓取规则：a[href*="mixsong"]，hash = 正则 mixsong/([a-z0-9]+)\.html，文本 "歌名 - 歌手"（最多 300 首）
```

### 5.4 酷狗登录（无 WebView 的降级方案）

Node 版：打开 `https://www.kugou.com/newuc/user/uc/type=edit`（先开这个「预热页」再 1.6 秒后跳首页），轮询 cookie，命中即导入。

判定函数：

```csharp
bool HasKugouLogin(string cookie) {
    var uid = GetCookie(cookie,"userid") ?? GetCookie(cookie,"KugooID") ?? GetCookie(cookie,"kugouID")
           ?? GetCookie(cookie,"UserId") ?? GetCookie(cookie,"uid") ?? GetCookie(cookie,"kg_uid");
    var token = GetCookie(cookie,"token") ?? GetCookie(cookie,"Token") ?? GetCookie(cookie,"t") ?? GetCookie(cookie,"kg_token");
    return !string.IsNullOrEmpty(uid) && uid != "0" && !string.IsNullOrEmpty(token);
}
```

**关键坑**：酷狗登录后写的是 **`t`（登录 token）** 和 **`KuGoo`（SSO 票据）**，不是 `token`；游客态也会下发 `userid=0`，必须 `uid + token` 同时存在且 `uid != "0"` 才算登录。

**推荐路径**：与 QQ 相同——外部浏览器登录 → 手动粘贴 cookie → 校验 `userid`/`t` → 存本地。纯 HTTP 登录协议 Node 版未实现、未验证，**不要尝试**。

### 5.5 酷狗其他「不可靠」

| 功能 | 状态 | 说明 |
| --- | --- | --- |
| 歌词 | ❌ 未接入 | |
| 歌单曲目 | ❌ | 仅页面抓取通道，且要拿 hash |
| 喜欢 | ❌ | 无接口 |
| 每日推荐 | ❌ | |
| 码率/时长 | ⚠️ | `Duration` 单位是秒，映射时已乘 1000 |

---

## 6. 汽水音乐（qs）

汽水有两条完全独立的路：

| 通道 | 用途 | 是否要登录 | 签名 | 纯 HTTP |
| --- | --- | --- | --- | --- |
| **车机开放平台**（`open.douyin.com/api/luna/v1/platform`） | 搜索、单曲详情、播放、推荐、场景、歌单曲目 | ❌ 免登录 | 无（靠车机身份参数 + `access-token`） | ✅ 完全可行 |
| **PC 主站**（`api.qishui.com/luna/pc/*`） | 我的歌单、账号资料 | 🔒 | `LunaPC` UA + cookie | ✅ 可行（前提是已有 cookie） |
| 登录（护照） | 扫码拿 cookie | - | `a_bogus` + `msToken`（官方 bdms.js） | ❌ 不可行 |

### 6.1 车机通道：取 access-token

```
GET https://open.qishui.com/api/luna/v1/platform/client/token/get/?<COMMON 参数>
     &trigger_type=cold_start        // 首次；后续可用 warm_start
Headers:
    User-Agent: LunaOpenSDK/1.0.10   // 源码未显式设置，建议带上兜底
```

响应 `body.client_token`，有效期按 30 分钟处理（失败码 `28001008` 表示 token 失效，重取一次即可）。

`COMMON` 参数（**必须原样带上，这是服务端识别「车机 SDK」的依据**）：

```jsonc
{
  "aid": "765213", "app_id": "765213",
  "app_name": "byte_autoservice_lite",
  "version_code": "100010", "version_name": "1.0.10",
  "channel": "bydSong",
  "sdk_aid": "753999",
  "caller_name": "luna_open_sdk",
  "sdk_version_code": "100000100", "sdk_version_name": "0.0.1",
  "sdk_channel": "Test",
  "vehicle_type": "BYD", "device_brand": "BYD", "device_type": "BYD",
  "device_platform": "android", "resolution": "1920x1080",
  "os_version": "13", "ac": "wifi",
  // 设备身份（自己生成、持久化）
  "device_id": "<19 位数字>", "did": "<同 device_id>", "iid": "<同 device_id>",
  "vehicle_id": "qishui-<device_id>",
  "_timestamp": 1730000000,       // 秒
  "_nonce": 12345                 // random 0..65535
}
```

设备号生成：`randomBytes(8) 读成 64 位无符号 % 9e18 + 1e18`，即 19 位十进制数字，存本地文件固定下来。

### 6.2 车机通道：通用调用

```
POST https://open.douyin.com/api/luna/v1/platform<endpoint>?<COMMON 参数>
Headers:
    user-agent:  LunaOpenSDK/1.0.10
    content-type: application/json
    access-token: <client_token>
Body: JSON.stringify({ ...业务参数, "common_params": {} })
```

响应判定：

```
code = body.err_no ?? body.data.error_code
code == 28001008 且未重试 → 清 token，重取后重发一次
code 非 0                 → 抛「汽水接口 <endpoint> 返回 err_no=<code> <err_msg>」
成功                       → 返回 body.data
```

### 6.3 车机通道：各 endpoint

| 功能 | endpoint | 业务参数 | 取数路径 |
| --- | --- | --- | --- |
| 搜索单曲 | `/search/` | `{q, cursor, search_id, from_search_id, search_method:"input", search_type:"track", search_scene:"normal", scene_name:"search", ab_param:"", last_viewed_media:{}}` | `data.result_groups` 中 `id=="tracks"` 的 `data[]`，实体 `row.entity.track \|\| row.track_entity` |
| 单曲详情 | `/media/mget/` | `{media_list:[{id:"<trackId>", type:"track"}], card_context:{}}` | `data.media_list[]`，按 `media_id` 或 `track_entity.base_info.id` 匹配 |
| 播放地址 | 同 `/media/mget/` | 同上 | `track.player_info` |
| 每日推荐 | `/feed/song-tab/` | `{played_media:[], is_first_request:true, with_client_cache:false, is_did_first_request:false, count:<1..50>, feed_preference:{scene_mode_id, scene_mode_select_time, preference_mode, total_request_count:1, preference_mode_request_count:1, current_mode_request_count:1}}` | `data.items[].entity.media.track_entity` |
| 推荐场景 | `/feed/mode/` | `{}` | `data.feed_mode_block[].feed_mode[].entity.feed_mode.scene_mode.scene_mode_id` |
| 搜索歌单 | `/search/`（`search_type:"playlist"`） | 同搜索 | `result_groups` 中 `id=="playlists"` 的 `data[]`，实体 `entity.playlist \|\| playlist` |
| 歌单曲目 | `/playlist/detail/` | `{playlist_id:"<id>", owner_id:"<ownerId>", count:100, cursor, type:null}` | `data.media_entities[].track_entity` |

**分页**：搜索 `has_more = group.has_more === true`，`next_cursor` 必须是安全整数且 `> cursor` 才继续，最多 6 页；歌单曲目 `next = data.next_cursor`，`has_more !== true || !next || next === cursor` 就停。

### 6.4 车机通道：字段映射

单曲（`toSong`）：

```
id       = base_info.id
name     = base_info.name
artists  = related_info.artist_links[].name
album    = related_info.album_link.name
albumId  = related_info.album_link.id
picUrl   = coverUrl(display_info)
duration = base_info.duration_ms
fee      = commerce_info.playable_condition === "1 == 1" ? 0 : 1
mediaMid = ""
```

**封面拼接（必须精确）**：

```
urls[0] + uri + "~" + template_prefix + "-image.webp"
```

`template_prefix` 自带 `tplv-` 前缀，**不能多加或少加一个 `tplv-`，否则 400**。`display_info` 里曲目封面字段是 `cover_url`，歌单封面是 `url_cover`，取数顺序 `cover_url || url_cover || cover`。

> 注意：PC 主站通道（§6.6）的拼法不同——`urls[0] + uri + "~" + template_prefix + ".image"`。两条路不要混用。

歌单：`base_info{id, owner_id, title, desc}`、`display_info.url_cover`、`resource_cnt.track_cnt`。

### 6.5 播放地址（重要）

`player_info` 可能为空 → 直接回「汽水没有返回播放信息」。

对 `variant` 依次尝试 `full`、`preview`：

```
info = player[variant].video_model_info
```

1. **首选 `info.video_model`**（可能是 JSON 字符串，需要先 `JSON.parse`）：
   取 `video_list[]`，过滤掉加密条目和没有 `main_url` 的：
   ```
   加密判定 encrypted = encrypt_info.encrypt || encrypt_info.spade_a || PlayAuth || Number(Encrypt||0)
   命中 → { url: main_url, quality: QUALITY[video_meta.quality] || "standard", br: video_meta.bitrate }
   ```
2. **退化到 `info.url_player_info`**（VOD GetPlayInfo 的 URL）：GET 该地址 →
   列表取 `Result.Data.PlayInfoList || data.PlayInfoList || PlayInfoList` →
   ```
   { url: MainPlayUrl, quality: QUALITY[Quality.ToLower()] || "standard", br: Bitrate, size: Size }
   ```
3. 质量档位排序：`["standard","high","lossless","hires"]`，`QUALITY` 映射为
   `{medium:"standard", higher:"high", highest:"high", lossless:"lossless", hi_res:"hires"}`。
   过滤 `rank <= 目标档`（全被过滤则用全部），按 quality 降序 + br 降序取第一条。
4. 返回 `{url, type:"m4a", br, size, quality, playable:true, preview, expiresAt: info.expire_at*1000}`。
5. 全部失败 → `{url:"", playable:false, reason:"汽水只返回了受保护音源（需要客户端解密，本项目不做）"}`。

**实测**：拉到的音频响应为 `HTTP 206 audio/mp4`，前 16 字节 `0000001c 66747970 4d344120`（`ftypM4A`）——标准 M4A，任何解码器都能放。**需要 `Referer: https://www.douyin.com/` + `User-Agent: LunaOpenSDK/1.0.10`**（Node 代理就是这么设的）。

**歌词**：`/lyric/`、`/media/lyric/`、`/track/lyric/`、`/media/mget/lyric/` 四个候选接口一律 `data=null`。**结论：汽水歌词不可用，标 ❌。**

### 6.6 PC 主站：我的歌单（🔒）

```
GET https://api.qishui.com/luna/pc/me/playlist?aid=386088
Headers:
    user-agent: LunaPC/3.0.0(290101097)     // 浏览器 UA 会被拒
    cookie:     <qishui cookie>
```

响应：`playlists[]`，成功判定 `status_code` 缺省/为 0（有的响应用 `status_info.status_code`）。

单条歌单字段映射：

```
id          = p.id
name        = p.title || p.public_title
cover       = PC 拼法：urls[0] + uri + (template_prefix ? "~" + template_prefix + ".image" : "")
trackCount  = p.stats.count || p.resource_cnt.count || 0
creator     = p.owner.nickname
description = p.public_title != p.title ? p.public_title : ""
updatedAt   = p.update_time
type        = p.type            // 1=我喜欢的音乐, 4=抖音收藏的音乐（实测值）
```

**账号资料**：`GET https://api.qishui.com/luna/pc/me?aid=386088`（同 UA/cookie），资料在 `my_info || data.my_info`：

```
userId   = user_id || id || uid
nickname = nickname || "汽水音乐用户"
avatar   = avatar_url || avatar_big_url || medium_avatar_url
isVip    = is_vip === true || vip_stage 非空
```

失效码：`1000016`、`8` 才清空登录态（网络错误保留）。cookie 有效性判定正则：

```
/(^|;\s*)(sessionid|sessionid_ss|sid_guard|sid_tt)=/
```

### 6.7 汽水扫码登录：为什么纯 .NET 做不了

Node 版链路（仅作理解，C# 不要照抄）：

1. 隐藏 `BrowserWindow` 加载官方 `bdms.js`（`https://lf-headquarters-speed.yhgfb-cn-static.com/obj/rc-client-security/web/stable/1.0.0.41/bdms.js`，约 238KB），调 `bdms.init({aid:386088, paths:['/passport']})`；
2. 之后**页面内**的 XHR 会被自动补上 `a_bogus`（44 字符）与 `msToken`（118 字符，`localStorage.xmst/xmsty`）；
3. 出码 `GET https://api.qishui.com/passport/web/get_qrcode/?<公共参数>&next=https://api.qishui.com&need_logo=false&need_short_url=false` → `data.token`；
4. PC 深链二维码：`https://bff-pc.qishui.com/light/invoke/scan_login?token=<token>&os=Windows&computer_name=<主机名>`（**不能用服务端原始 `qrcode_index_url`**，那是「身份验证」码，扫完换不出登录态）；
5. 轮询 `POST https://api.qishui.com/passport/web/check_qrconnect/`，参数 `{need_logo:false, need_short_url:false, is_frontier:true, token, is_new_login:1, next:"https://api.qishui.com"}`；
6. 状态映射：`error_code=2046` → 二次安全验证；`7` → 太频繁（源码强制 ≥2500ms 间隔）；`status` 为 `3|confirmed` 或有 `session_cookie` → 成功；`scanned|scan|2` → 已扫；`expired|refused|canceled` → 过期/拒绝；
7. 收割 cookie：从分区 cookie 罐取 `qishui.com` 域的全部 cookie + 响应里的 `session_cookie`，必须含 `sessionid|sessionid_ss|sid_guard|sid_tt`。

**纯 HTTP 不可行的原因**：`a_bogus` 是字节 client-security 的混淆算法，官方只以 238KB 混淆 JS 形式提供（算法核心不公开，无法离线复刻；能确定的只有：由请求 URL+body 参与哈希、输出固定 44 字符、`msToken` 118 字符放在 query）；网页版护照接口对 `aid=386088` 只开放 `get_qrcode`/`check_qrconnect`，其它方法一律 `error_code=16`。C# 里用 WebView2 理论可行（把 bdms.js 注入一个隐藏的 WebView2 页面），但**那就不是「无浏览器内核」了**——如果允许 WebView2，这是最省事的方案（注意 `aid` 与 UA 必须伪装成 `SodaMusic/3.2.1`）。

**纯 WinForms 的唯一降级路径**：

- 汽水的**曲库功能全部免登录**，登录只影响「我的歌单」和账号卡片；
- 若确实要歌单：让用户从已登录的汽水 PC 客户端/浏览器导出 `qishui.com` 的 cookie（`sessionid`、`sessionid_ss`、`sid_guard`、`sid_tt`），提供「粘贴 cookie」入口，直接调 §6.6 的 `/luna/pc/me/playlist`；
- 源码的 `/api/login/import` **只支持 qq/kg**，汽水 cookie 导入没有现成入口——C# 版要自己加。

---

## 7. 播放与拉流（C# 必读）

### 7.1 各平台 CDN 需要的头

| 平台 | 音频上游 | Referer | User-Agent |
| --- | --- | --- | --- |
| 网易云 | `http://m7xx.music.126.net/...` | `https://music.163.com/` | Chrome 120 |
| QQ | `https://ws.stream.qqmusic.qq.com/` + purl（或 `sip[0]`） | `https://y.qq.com/` | Chrome 120 |
| 酷狗 | `http://fs.audio.kugou.com/...` | `https://m.kugou.com/` | Chrome 120 |
| 汽水 | `url_player_info` 返回的 CDN | `https://www.douyin.com/` | `LunaOpenSDK/1.0.10` |

**结论：不能直接把 URL 丢给 `MediaPlayer`/`NAudio`。** 原因：

1. 它们无法附加 `Referer`/自定义 `User-Agent`，QQ/酷狗/汽水会直接 403；
2. 播放器需要**随机拖动**，必须支持 `Range` 请求，而地址是带 `vkey`/`token` 的临时 URL，过期后要重新取；
3. 源码对所有音频做了「预热缓存」（前 256KB）以降低首播延迟。

### 7.2 本地代理设计（照抄 Node 版）

```
GET http://127.0.0.1:<port>/stream?id=<id>                             // 网易云（Node 版是独立端点）
GET http://127.0.0.1:<port>/provider/stream?src=qq&id=<songmid>&mediaMid=<mid>
GET http://127.0.0.1:<port>/provider/stream?src=kg&id=<hash>
GET http://127.0.0.1:<port>/provider/stream?src=qs&id=<trackId>&quality=high
```

C# 版可以合并成一个 `/stream?src=...`，只要内部按 `src` 分发即可。

代理行为：

1. 先按 `src` 调对应「取播放地址」逻辑（Node 版有 4 分钟缓存：网易云 4min、QQ/KG/QS 10min）。缓存命中直接用，避免每次拖动都重新签名。
2. 上游请求必须带 §7.1 的 Referer/UA，并**透传客户端的 `Range`**。
3. 只等响应头（15 秒超时），超时返回 `504` + `{"ok":false,"error":"上游音频超时或连接被断开"}`。
4. 上游状态码非 `200`/`206` 时透传状态码；不可播（无 URL）返回 `404`。
5. 透传这几个响应头：`Content-Type`、`Content-Length`、`Content-Range`、`Accept-Ranges`、`ETag`；响应加 `Cache-Control: no-store`。
6. 可选预热：对 `Range: bytes=0-262143` 的请求，把首段 ≤640KB 缓存起来（最多 8 条），后续同 URL 的 `bytes=0-*` 直接本地回 206。

C# 骨架（`HttpListener`）：

```csharp
var listener = new HttpListener();
listener.Prefixes.Add($"http://localhost:{port}/");   // 用 localhost 前缀，通常无需 URL ACL
listener.Start();

while (true) {
    var ctx = await listener.GetContextAsync();
    _ = Task.Run(() => Handle(ctx));

    async Task Handle(HttpListenerContext ctx) {
        var q = ctx.Request.QueryString;
        string src = q["src"] ?? "ne", id = q["id"];
        string range = ctx.Request.Headers["Range"];

        var info = ResolveUrl(src, id, q["mediaMid"], q["quality"]);   // 带缓存
        if (string.IsNullOrEmpty(info.Url)) {
            ctx.Response.StatusCode = 404;
            WriteJson(ctx, new { ok = false, error = info.Reason });
            return;
        }

        var req = new HttpRequestMessage(HttpMethod.Get, info.Url);
        if (!string.IsNullOrEmpty(range))
            req.Headers.TryAddWithoutValidation("Range", range);
        req.Headers.TryAddWithoutValidation("Referer", info.Referer);
        req.Headers.TryAddWithoutValidation("User-Agent", info.UserAgent);

        var up = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        ctx.Response.StatusCode = (int)up.StatusCode;
        CopyHeader(up, ctx.Response, "Content-Type", "Content-Length", "Content-Range", "Accept-Ranges", "ETag");
        ctx.Response.AddHeader("Cache-Control", "no-store");

        using (var body = await up.Content.ReadAsStreamAsync())
            await body.CopyToAsync(ctx.Response.OutputStream);
        ctx.Response.Close();
    }
}
```

`HttpListener` 在非管理员账号下用 `http://localhost:<port>/` 前缀一般可用；若报 `Access is denied`，改用 `TcpListener` 手写极简 HTTP/1.1（支持 `Range` 与 `Content-Range`）即可，逻辑同上。

播放器端：`MediaPlayer.Open(new Uri("http://127.0.0.1:PORT/stream?src=qq&id=...&mediaMid=..."))`，拖动进度条时播放器会自己发 `Range`，代理透传即可。

### 7.3 网易云特殊点

- 源码固定 `level="exhigh"`。建议降级链：`exhigh → higher → standard`，每次失败重取。
- `freeTrialInfo != null` 表示只能试听，源码把 `reason` 标成 `"trial"`，前端会提示；C# 版建议直接跳过并提示「VIP 歌曲，仅可试听 30 秒」。
- 网易云歌词接口极慢（源码实测 14s/163s），必须设 8 秒超时兜底，超时返回空歌词而不是等待。

### 7.4 封面代理

所有平台封面都要走同一套白名单代理（Node 版 `/api/img?u=`）：

- 白名单正则：`/(^|\.)(music\.126\.net|126\.net|gtimg\.cn|gtimg\.com|qpic\.cn|imge\.kugou\.com|kugou\.com)$/`
- 不在白名单 → `403 host not allowed`（防止 SSRF）
- Referer：`gtimg/qpic → https://y.qq.com/`、`kugou → https://www.kugou.com/`、其它 → `https://music.163.com/`
- `Cache-Control: public, max-age=86400`

---

## 8. 登录：无 WebView 的纯 WinForms 可行性矩阵

| 平台 | 纯 HTTP 登录 | 无 WebView 最小可行路径 | 关键 cookie 字段 | 判定「可用」的条件 |
| --- | --- | --- | --- | --- |
| 网易云 | ✅ **完全可行** | 直接实现 §3.4（unikey + 轮询），QR 用任意库渲染 | `MUSIC_U`、`__csrf` | 能拿到 `profile.userId` |
| QQ 音乐 | ❌ 未实现 | 外部浏览器登录 → 用户粘贴 cookie → 校验导入 | `uin`(或 `qqmusic_uin`/`p_uin`/`wxuin`)、`qm_keyst`(或 `qqmusic_key`/`music_key`/`wxskey`)、`pgv_pvid`、`_tme_did` | `uin` + key 都有 → 可查；key 为 `qm_keyst` 系 → `playbackReady` |
| 酷狗 | ❌ 未实现 | 同上，粘贴 cookie | `userid`(或 `KugooID`/`kugouID`/`uid`)、`t`(或 `token`)、`KuGoo` | `userid != "0"` 且 token 非空 |
| 汽水 | ❌ 技术上不可行（a_bogus） | 曲库免登录即可用；歌单需用户导出 cookie 粘贴 | `sessionid`、`sessionid_ss`、`sid_guard`、`sid_tt` | cookie 正则命中任意一个 |

补充说明：

- QQ 的 `partial` 态：有 `uin` + `p_skey`/`skey` 但**没有** `qm_keyst` 系 → 能查资料不能播放。UI 上要区分「已登录」与「已连接，可以播放」两种文案（源码就是这么做的）。
- 酷狗游客态也会下发 `userid=0`，必须排除。
- 汽水如果允许引入 WebView2，扫码登录可以照抄 §6.7；否则只能降级。

---

## 9. 歌单 / 收藏 / 每日推荐：四平台对照

| 功能 | 网易云 | QQ 音乐 | 酷狗 | 汽水 |
| --- | --- | --- | --- | --- |
| 我的歌单 | `POST /weapi/user/playlist` `{uid,limit:100,offset:0,includeVideo:true}` → `playlist[]` | `musicu` `GetPlaylistByUin` → `v_playlist[]` | ❌（WAF） | `GET /luna/pc/me/playlist?aid=386088` → `playlists[]` |
| 歌单曲目 | `POST /weapi/v6/playlist/detail` `{id,n:1000,s:8}` | `musicu` `CgiGetDiss`（`song_num≤100`，需翻页） | ❌（只能抓 `songlist` 页面） | ❌（需 a_bogus）；**但公开歌单可用车机 `/playlist/detail/`** |
| 每日推荐 | `POST /weapi/v3/discovery/recommend/songs` | ❌ | ❌ | ✅ `/feed/song-tab/`（免登录） |
| 喜欢 | `POST /weapi/radio/like?alg=itembased&trackId=&like=true&time=3` | 只读 `dirId=201` | ❌ | ❌ |
| 推荐歌单 | `/weapi/personalized/playlist` | ❌ | ❌ | `/search/`（`search_type:"playlist"`） |

歌单字段统一见 §2.2；注意各平台 `updatedAt` 单位不一（秒），`trackCount` 有时是字符串，转换时都要 `try/catch`。

---

## 10. 坑清单（逐条 + 出错表现）

| # | 平台 | 坑 | 出错表现 | 处理 |
| --- | --- | --- | --- | --- |
| 1 | 网易云 | weapi 会把 `801/802/803` 当错误抛 | 登录后立刻「已过期」 | QR 登录必须走明文 `/api/**` |
| 2 | 网易云 | `803` 只回一次 | 别的轮询吃掉后一直 `expired` | `800` 时再调一次 `account()` 兜底 |
| 3 | 网易云 | 歌词接口偶发卡 14s / 163s | 页面转圈 | 8 秒超时 + 空歌词兜底 |
| 4 | 网易云 | `params` 是**两层** AES | 只加密一层 → `code=400`/参数错误 | 严格按 §3.1 |
| 5 | 网易云 | RSA 要**字符反转** | 不反转 → 登录成功但拿不到数据/`-460` | 按字符反转，不是字节 |
| 6 | 网易云 | 缺固定 cookie 前缀会被降级 | 搜索少结果、播放 128k | 带 `os=pc; appver=2.9.7; channel=netease; __remember_me=true` |
| 7 | 网易云 | `ids`/`c` 是**JSON 字符串**而非数组 | 解析失败 | `ids:"[123]"`、`c:"[{\"id\":\"123\"}]"` |
| 8 | QQ | 用户数据接口的 `comm` 缺 `tmeLoginType`/`g_tk`/`authst` | `code=500001` | 三件套全带（仅 `ct:24` 那套），微信登录 `tmeLoginType="1"` |
| 9 | QQ | Cookie 用白名单会丢字段 | 500001 / 播放失败 | 用**全量** cookie，别过滤 `pgv_pvid`、`_tme_did` |
| 10 | QQ | 免费账号申请 `M800` 无权限 | `result=104003` | 一次带 5 个 filename，取第一个有 `purl` 的 |
| 11 | QQ | `interval` 是秒 | 歌曲时长显示 269 秒当 269 毫秒 | 映射时 `*1000`（歌单曲目源码漏了，C# 要补） |
| 12 | QQ | `CgiGetDiss` 上限 100 | 100+ 首的歌单只有前 100 | `song_begin += 100` 翻页 |
| 13 | QQ | `GetLoginUserInfo` 无 uid/uin | 昵称/头像为空 | 空值兜底即可 |
| 14 | 酷狗 | `mobilecdn.kugou.com` 证书错误 | `ERR_TLS_CERT_ALTNAME_INVALID` / C# `AuthenticationException` | 只用 `songsearch.kugou.com` |
| 15 | 酷狗 | 少 Referer | 403 / 空 JSON | 搜索 `www.kugou.com`，播放 `m.kugou.com` |
| 16 | 酷狗 | token 在 cookie 里叫 `t` | 「缺少 token」 | 兼容 `t`/`token`/`Token`/`kg_token` |
| 17 | 酷狗 | 游客 `userid=0` | 误判已登录 | 必须 `userid != "0"` |
| 18 | 酷狗 | App 云歌单 token 绑定 | `error_code=20017`（无 token 为 20010） | 放弃该接口 |
| 19 | 酷狗 | Web 接口被 WAF 拦 | `Access Deny !!!` | 放弃；或抓页面 |
| 20 | 酷狗 | m 站只对移动 UA 返回 JSON | 桌面 UA 301 到首页 | UA 用 `Android15-1070-11083-46-0-DiscoveryDRADProtocol-wifi` |
| 21 | 汽水 | `status_code` 有时在 `status_info` 里 | 误判失败 | 两处都取，缺省按 0 |
| 22 | 汽水 | 封面 `template_prefix` 自带 `tplv-` | 400 | 不要重复拼 `tplv-`；注意 PC/车机两种后缀 |
| 23 | 汽水 | `/playlist/detail/` 只传 `playlist_id` | 空/403 | 必须同时传 `owner_id`（`base_info.owner_id`） |
| 24 | 汽水 | 主站 `/luna/playlist/detail` 无签名 | `status_code=1000006 ERR_REQUEST_FORBIDDEN` | 走车机通道，或放弃 |
| 25 | 汽水 | 轮询太快 | `error_code=7` 访问太频繁 | 间隔 ≥2500ms |
| 26 | 汽水 | 二次安全验证 | `error_code=2046` | 提示用户去手机端验证后重扫 |
| 27 | 汽水 | 原始 `qrcode_index_url` 是验证码 | 扫完换不出登录态 | 必须用 `bff-pc` 深链 |
| 28 | 汽水 | 车机 `access-token` 过期 | `err_no=28001008` | 清 token 重取一次 |
| 29 | 汽水 | `video_model` 是字符串 | JSON 解析崩溃 | 先判 `JTokenType.String` 再 parse |
| 30 | 汽水 | 加密音源 | 无 `main_url` | 过滤 `encrypt_info.encrypt`/`spade_a`/`PlayAuth`/`Encrypt` |
| 31 | 通用 | 各平台 `fee` 语义不一（网易云有 `fee=4/8`） | VIP 判断错 | 统一归一化成 `0/1`（源码：QQ `pay.payplay`、酷狗 `Privilege`、汽水 `playable_condition`） |
| 32 | 通用 | 音频都不带 Referer 会 403 | 播放器「无法播放」 | 统一走本地代理 |
| 33 | 通用 | `MediaPlayer` 不支持自定义 header | 代理外无法播放 | §7.2 |

---

## 11.「不可靠 / 未接入」清单与替代建议

| 功能 | Node 版状态 | 证据 | 替代建议 |
| --- | --- | --- | --- |
| 汽水歌词 | ❌ 不可靠 | `/lyric/`、`/media/lyric/`、`/track/lyric/`、`/media/mget/lyric/` 全 `data=null` | 不做，或用第三方歌词源按「歌名+歌手」匹配 |
| 汽水歌单曲目（登录态） | ❌ 不可靠 | `/luna/pc/playlist/detail` 无 `media_resources`；主站要 a_bogus | 只支持「公开歌单」，走车机 `/playlist/detail/` |
| 汽水扫码登录（纯 HTTP） | ❌ 不可行 | 需 bdms.js 生成 a_bogus/msToken | 免登录用曲库；歌单让用户粘 cookie |
| 酷狗我的歌单 | ❌ 不可靠 | 20017 / `Access Deny !!!` / m 站只认移动 UA | 标为不支持，或页面抓 `mixsong` |
| 酷狗歌单曲目 | ❌ 不可靠 | 同上 | 同上 |
| QQ 歌词 / 每日推荐 | ❌ 未接入 | 源码无实现 | 不做 |
| QQ 写「喜欢」 | ❌ 未实现 | 只读 `dirId=201` | 只显示不写入 |
| QQ/酷狗 扫码登录 | ❌ 不可行（纯 HTTP） | 只走 Electron 官方窗口 | 手动粘贴 cookie |
| 网易云 `outer/url` 外链 | ❌ 未验证 | Node 版从未使用 | 用 weapi 播放接口 |
| 汽水 `status_code` 数字/字符串 | ⚠️ | 各接口混用 | 统一 `Convert.ToInt32` 容错 |

---

## 12. 附录

### 12.1 C# 环境要点（.NET Framework 4.8）

- **TLS**：`ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;`（4.8 默认可能不含 TLS1.2，酷狗/汽水必须）。
- **JSON**：4.8 没有 `System.Text.Json`，用 `Newtonsoft.Json`；汽水接口的 `video_model` 是「JSON 字符串里的 JSON」，用 `JToken` 判断类型再 parse。
- **压缩**：`HttpClient` 默认会发 `Accept-Encoding: gzip`，部分接口返回乱码时改成手动 gzip 解压或禁用自动解压。
- **大数**：`System.Numerics.BigInteger` 在 `System.Numerics.dll`，需手动引用（4.8 自带）。
- **二维码**：用 `QRCoder`（NuGet）生成 PNG，替代 Node 的 `qrcode` 包。
- **HTTP 代理**：`HttpClientHandler.Proxy = null` 避免继承系统代理（访问 127.0.0.1 本地代理时尤其重要）。
- **Cookie 管理**：`CookieContainer` 与字符串互转要自己实现（`GetCookieString` / `SetCookies`），注意 `Path=/`、`Domain=.kugou.com`。

### 12.2 常用常量速查

| 名称 | 值 |
| --- | --- |
| 网易云 PRESET_KEY | `0CoJUm6Qyw8W8jud` |
| 网易云 IV | `0102030405060708` |
| 网易云 PUB_KEY | `010001` |
| 网易云 UA | Chrome/120 |
| QQ 搜索 UA | Chrome/126 |
| QQ `comm.ct`（播放） | `19` |
| QQ `comm.ct`（用户数据） | `24` |
| QQ 喜欢目录 ID | `201` |
| 酷狗签名盐 | `kgcloud`（小写 hash + 盐，md5） |
| 酷狗 App 歌单 SALT | `OIlwieks28dk2k092lksi2UIkp`（已废弃路径） |
| 汽水车机 aid | `765213` |
| 汽水 PC aid | `386088` |
| 汽水 SDK UA | `LunaOpenSDK/1.0.10` |
| 汽水 PC UA | `LunaPC/3.0.0(290101097)` |
| 汽水车机通道入口 | `https://open.douyin.com/api/luna/v1/platform` |
| 汽水 token 入口 | `https://open.qishui.com/api/luna/v1/platform/client/token/get/` |

### 12.3 关键错误码速查

| 平台 | 码 | 含义 |
| --- | --- | --- |
| 网易云 | `code=200/800` | 正常 / 非致命 |
| 网易云 | `code=301` | 未登录 / 需要登录 |
| 网易云 | `code=-460` | 加密参数错误（常见于 RSA 没反转） |
| QQ | `code=500001` | `comm` 三件套缺失或 cookie 不全 |
| QQ | `result=104003` | 该音质无权限 |
| 酷狗 | `error_code=20010` | 无 token |
| 酷狗 | `error_code=20017` | token 与 App 端不匹配 |
| 汽水 | `err_no=28001008` | access-token 过期 |
| 汽水 | `status_code=1000006` | `ERR_REQUEST_FORBIDDEN`（缺 a_bogus） |
| 汽水 | `status_code=1000016` / `8` | 登录态失效 |
| 汽水 | `error_code=2046` | 二次安全验证 |
| 汽水 | `error_code=7` | 访问太频繁 |

### 12.4 与 Node 版的字段差异（C# 照抄时注意）

| 位置 | Node 版 | 建议 C# |
| --- | --- | --- |
| QQ 歌单曲目 `duration` | `interval`（秒） | `interval * 1000` |
| 汽水 `fee` | `playable_condition === "1 == 1" ? 0 : 1` | 同逻辑，字符串全等比较 |
| 网易云 `fee` | 原样透传（可能 0/1/4/8） | 归一化 `!=0 → 1` |
| 酷狗 `duration` | `Duration * 1000` | 同 |
| 汽水 PC 封面 | `~tplv-xxx.image` | 同（别与车机的 `-image.webp` 混） |
| 车机封面 | `~tplv-xxx-image.webp` | 同 |

### 12.5 签名依赖说明（回答「用了哪个 npm 包」）

**结论：Node 版没有用任何第三方音乐签名 npm 包。** `D:\MVPlayer\app\package.json` 的依赖只有 `dijkstrajs`、`pngjs`、`qrcode`（二维码渲染）。所有签名都是手写或借官方 JS：

| 平台 | 签名/加密 | 实现方式 | 有无更简单的免签替代 |
| --- | --- | --- | --- |
| 网易云 | weapi：AES-128-CBC 双层 + 裸 RSA 模幂 | **手写**（Node 内置 `crypto` + `BigInt`），无 npm 包 | 搜索/播放/歌单**没有**免签路径；但登录可用明文 `/api/**`（唯一免签口子） |
| QQ | `g_tk = hash33(qm_keyst)` | **手写**（10 行位运算） | 搜索接口 `client_search_cp` **完全免签**；播放 `musicu` 也不需要签名，只要登录 cookie + 正确 `comm` |
| 酷狗 | `key = md5(lower(hash) + "kgcloud")` | **手写**（`crypto.createHash('md5')`） | 搜索免签；播放只需这一个 md5，**无需登录也能算，只是要 token 才能拿到地址** |
| 酷狗（已废弃） | App 歌单 `md5(SALT + sorted(k=v) + body + SALT)` | 手写并复刻成功，但业务层 20017 | 无（已被 token 绑定杀死） |
| 汽水 | `a_bogus`（44 字符）+ `msToken`（118 字符） | **调官方 `bdms.js`**（字节 client-security，238KB 混淆 JS）在 Electron 隐藏窗口里 `bdms.init({aid:386088, paths:['/passport']})` 注入 XHR | **有**：车机开放平台通道（`open.douyin.com/api/luna/v1/platform`）**完全免签、免登录**，搜索/播放/推荐/歌单曲目全走这条 |

给 C# 的取舍建议：

1. 网易云必须自己实现 AES + RSA（§3.1 已给完整 C# 骨架，约 60 行）。
2. QQ 用 `client_search_cp` 做搜索，`musicu` 做播放/歌单；`g_tk` 十行搞定，**不要试图复刻 App 端签名**。
3. 酷狗只做「搜索 + 播放」，`kgcloud` md5 一行；歌单直接放弃。
4. 汽水**只用**车机通道，完全绕开 `a_bogus`；这是四平台里唯一「零签名」就能搜索+播放的通道。


