# 酷狗（kg）/ 汽水（qs）接口规格 —— 可直接照抄的 C# 实现手册

> **本文档定位**：Electron 版 MVPlayer 后端（`D:\MVPlayer\app\server\*`、`D:\MVPlayer\app\electron\*`）里酷狗与汽水两个平台的全部数据接口，逐条给出 **URL / 请求头 / 请求体 / 响应字段路径 / 字段到歌曲属性的映射 / 坑与降级**，供 .NET 4.8 版直接照写。
>
> **实测时间**：2026-11-14 10:05–10:20（Asia/Shanghai）。实测程序：`D:\tmp-apispec\p*.mjs`，运行于 `C:\Users\User\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\node\bin\node.exe`（Node 22 内置 fetch/undici）。
> **实测方式**：Node `fetch`（undici）+ 手工指定 UA/Referer，无 Electron、无浏览器 TLS 栈。
>
> 标记约定：✅ 实测通过可照抄 ｜ ⚠️ 能通但有坑 ｜ 🔒 需登录态 ｜ ❌ 经实测不可用 ｜ 🖥 只能靠 Electron/WebView2 能力 ｜ 🆕 本次实测新结论（Electron 版没做过）

---

## 0. 先读这一段：本文档推翻了旧文档的 5 条结论

`docs/api-spec.md` §0.1 的能力矩阵基于「Electron 版实现到什么程度」，而本次对接口本身的实测发现其中 **5 条是错的（或前提写错）**，C# 版按旧结论会白白放弃能力：

| # | 旧结论 | 本次实测 | 影响 |
| --- | --- | --- | --- |
| 1 | 酷狗歌单曲目「只有页面抓取通道」 | 🆕 `mobiles.kugou.com/api/v3/special/song` **纯 HTTP 可用**，一次拿全 27 首（`pagesize=30`），可分页 | 「我的歌单 → 曲目」可以纯 HTTP 做，不需要 WebView2 抓页面 |
| 2 | 汽水歌单曲目「需 a_bogus」 | 🆕 `GET https://api.qishui.com/luna/playlist/detail?aid=386088&playlist_id=<id>` **无签名、免登录**返回公开歌单全部 355 首；旧结论里的 `1000006 ERR_REQUEST_FORBIDDEN` 是**漏了 `aid=386088`** | 「汽水歌单曲目」可以纯 HTTP 做（私有好歌单需登录 cookie） |
| 3 | 汽水歌词「接口存在但 `data=null`」 | 🆕 汽水**没有独立歌词接口**，歌词内嵌在曲目对象的 `display_info.lyric_info.lyric_entity.content`（`type:"krc"` 逐字格式），实测可取并转 LRC | 汽水歌词可做 |
| 4 | 汽水扫码登录「需 bdms.js，纯 HTTP 不可行」 | 🆕 `passport/web/get_qrcode` 与 `check_qrconnect` **不需要 `a_bogus`**，纯 HTTP 直接返回 token + PNG 二维码；之前的 `error_code:4031「当前版本过低」` 是**缺参数**（缺 `passport_jssdk_type/p_js_t/account_sdk_source` 等），不是缺签名 | 扫码登录可纯 HTTP 实现（详见 §3.9） |
| 5 | 汽水 `encrypt_info` 非空 ⇒ 不可播 | 🆕 `encrypt:true` 的档位 `main_url` 直连仍 206（`audio/mp4`、magic `ftypM4A`），**不需要解密** | 取流不要因为 encrypt 字段就放弃 |

> 另：旧文档说「酷狗歌单 `m.kugou.com/plist/list/<uid>` 在移动 UA 下能返回 JSON」——实测 **uid 当歌单 id 用会返回 `{list:false}`**，正确用法见 §2.4。

---

## 1. 公共约定

### 1.1 三个 UA 常量（一字不差）

```text
UA_WEB    = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36"
UA_KG_M   = "Android15-1070-11083-46-0-DiscoveryDRADProtocol-wifi"
UA_QS_PC  = "LunaPC/3.0.0(290101097)"
UA_QS_CAR = "LunaOpenSDK/1.0.10"
UA_QS_APP = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) SodaMusic/3.2.1 Chrome/136.0.7103.59 Electron/36.4.0-rs.22.release.main.1 TTElectron/36.4.0-rs.22.release.main.1 Safari/537.36"
```

| UA | 用途 | 备注 |
| --- | --- | --- |
| `UA_WEB` | 酷狗搜索、歌词（krcs/lyrics）、mobiles 接口 | Electron 源码里所有酷狗 Web 请求都用它 |
| `UA_KG_M` | 酷狗 m 站（`m.kugou.com`）页面/JSON 接口 | 形状怪但必须原样；换成普通移动 UA 未必被拒，但 Electron 版实测只用这个 |
| `UA_QS_PC` | 汽水 `/luna/pc/*`（我的歌单、我的信息） | **按 UA 分档，浏览器 UA 会被直接拒**（`1000016`） |
| `UA_QS_CAR` | 汽水车机开放平台（搜索/播放/推荐/歌单曲目） | 必须与 `sdk_version_name=0.0.1` 等参数匹配 |
| `UA_QS_APP` | 汽水 passport 扫码登录 | 版本号要和 `version_code=3.5.2` 对得上，否则 `4031 版本过低` |

### 1.2 请求头通则

- 所有酷狗 Web 接口：`Referer: https://www.kugou.com/`（搜索/歌词）或 `https://m.kugou.com/`（m 站播放/页面）。
- 汽水车机接口：**不需要** Referer/Origin/Cookie，只需要 `user-agent` + `access-token` + `content-type: application/json`。
- 汽水 `/luna/*`：只认 `user-agent: LunaPC/3.0.0(290101097)` + `cookie`。
- 汽水 passport：`accept: application/json, text/javascript`、`referer: https://api.qishui.com/`，**不需要** `a_bogus`。

### 1.3 封面（汽水抖音图床）拼接规则 —— 实测唯一正确写法

汽水的 `cover_url` / `url_cover` / `url_avatar` 都是三段式：

```jsonc
{ "urls": ["https://p3-luna.douyinpic.com/img/", "https://p6-luna.douyinpic.com/img/"],
  "uri":  "tos-cn-v-2774c002/oIAIAITAzvMIVFCeSAWEEgfGIeCGaCLtGqbBpj",
  "template_prefix": "tplv-b829550vbb",
  "need_complete_url": true }
```

正确拼法：

```text
cover = urls[0] + uri + "~" + template_prefix + "-image.webp"
```

实测三变体（同一个 cover）：

| 拼法 | 结果 |
| --- | --- |
| `urls[0] + uri` | `400`（JSON 错误体） |
| `urls[0] + uri + "~tplv-xxx.image"` | `400` |
| `urls[0] + uri + "~tplv-xxx-image.webp"` | ✅ `200 image/webp`（204 058 B） |

> `template_prefix` 自带 `tplv-` 前缀，别再拼一次。`qishui-user.mjs` 里对 `/luna/pc` 的封面用的是 `~<prefix>.image` 形式（PC 端另一套 CDN 规则），**车机通道一律用 `-image.webp`**。

### 1.4 统一歌曲模型（C# 侧建议照抄）

Electron 版前端使用的字段（`providers.mjs` 归一化结果）：

```text
id        string   平台内唯一 id（酷狗=hash，汽水=media_id）
mediaMid  string   额外 id（酷狗=HQFileHash，汽水=同 id）
name      string   歌名（去掉 "歌手 - " 前缀后的纯歌名）
artists   string   歌手，多歌手用 "、" 连接（splitArtists 用 /[、&,，/]/ 拆）
album     string   专辑名
albumId   string   专辑 id（用于拼封面）
picUrl    string   封面完整 URL
duration  int      毫秒
fee       int      0=免费 1=付费/VIP（前端显示付费角标）
sources   array    {src, id} 多平台同一首歌的合并结果
```

---

## 2. 酷狗（kg）

**平台常量**

```text
SEARCH_UA   = UA_WEB
SEARCH_REF  = https://www.kugou.com/
M_UA        = UA_KG_M
M_REF       = https://m.kugou.com/
LYRIC_UA    = UA_WEB
LYRIC_REF   = https://www.kugou.com/
```

### 2.1 搜索 ✅

```http
GET https://songsearch.kugou.com/song_search_v2
    ?keyword=%E6%99%B4%E5%A4%A9
    &page=1
    &pagesize=30
    &platform=WebFilter
    &userid=0
    &clientver=2000
    &iscorrection=1
    &privilege_filter=0
    &filter=10
Referer: https://www.kugou.com/
User-Agent: <UA_WEB>
```

| 参数 | 取值 | 说明 |
| --- | --- | --- |
| `keyword` | `Uri.EscapeDataString(q)` | 必填 |
| `page` | `floor(offset / limit) + 1` | 从 1 起；实测 page=2 返回下一批 |
| `pagesize` | 默认 30 | 上限建议 ≤ 50 |
| `platform` | `WebFilter` | 固定 |
| `userid` | `0` | 游客位，固定 |
| `clientver` | `2000` | 固定 |
| `iscorrection` | `1` | 拼写纠错 |
| `privilege_filter` | `0` | 不过滤付费 |
| `filter` | `10` | 固定 |

**响应**：`json.data.total`、`json.data.lists[]`

实测（`keyword=晴天`，200，6 206 B）：`data.total=480` 级别；`lists[0]` 字段：

```text
SongName 晴天  SingerName 周杰伦  SingerId  AlbumID 966846  AlbumName 叶惠美
FileHash B3A52A7A958BF0AED0EBFBA2E9A818B7     ← 128k，取流/歌词都用它
HQFileHash 1B56126A8A03924F1DD066259C095CBC   ← 320k
SQFileHash 0A69169202DE95AAF24A9944CCF0730D   ← 无损
ResFileHash / SuperFileHash
Duration 269（秒）  FileSize  Bitrate  PayType  Privilege 10  Price
Audioid 20505418  ID 32100650  MixSongID  MvHash 92B86DA2E11C3C84DE3A944ED12D97F1
FileName "周杰伦 - 晴天"  ExtName  PublishTime  QualityLevel  HiFiQuality
```

**字段映射**

| 响应路径 | 歌曲属性 | 规则 |
| --- | --- | --- |
| `data.lists[].FileHash` | `id` | 空则依次退 `HQFileHash`→`SQFileHash`→`ResFileHash`；全空丢弃该条 |
| `data.lists[].HQFileHash` | `mediaMid` | 空则回退 `FileHash` |
| `data.lists[].SongName` | `name` | 空则用 `FileName` 去 `" - "` 前缀 |
| `data.lists[].SingerName` | `artists` | 按 `、 & , ， /` 拆再 `、` 拼 |
| `data.lists[].AlbumName` | `album` | |
| `data.lists[].AlbumID` | `picUrl` | `https://imge.kugou.com/stdmusic/240/{AlbumID}.jpg`（`{240→480}` 可换大图） |
| `data.lists[].Duration` | `duration` | **秒 → ×1000** |
| `data.lists[].Privilege` | `fee` | `Privilege >= 10 && != 0` ⇒ 1，否则 0 |

**坑**

1. **不要用 `mobilecdn.kugou.com`**：证书是腾讯 CDN 的，`https` 必报 `ERR_TLS_CERT_ALTNAME_INVALID`（Electron 源码注释原话）。
2. 备用搜索（同一个关键词、另一种响应形状）：`GET https://mobiles.kugou.com/api/v3/search/song?keyword=周杰伦&page=1&pagesize=2` → `{status:1,errcode:0,data:{total:480,info[]}}`，字段是小写 `hash/songname/singername/filename/duration/filesize`。
3. `songsearch` 不校验 cookie，**带不带 cookie 结果一样**，不需要登录。

### 2.2 播放取流 ✅🔒

```http
GET https://m.kugou.com/app/i/getSongInfo.php
    ?cmd=playInfo
    &hash=B6C0B2125E5BFC4F6F5EA650853D717C
    &key=md5(hash.toLowerCase() + "kgcloud")
User-Agent: <UA_WEB>
Referer: https://m.kugou.com/
```

- `hash`：歌曲 `id`（即 `FileHash`）。**小写化后再算 key**。
- `key` 算法：`MD5( hash.ToLowerInvariant() + "kgcloud" )`，32 位小写十六进制。校验用：`B6C0B2125E5BFC4F6F5EA650853D717C` → `b578ab143e6c0c313c934f72114f105c`；`E27D215509FB825DB33C933BB6FA548C` → `ce77eddc3e5b88c362f8d1b393705eae`。
- 登录后 Electron 版会再追加 `&userid=<uid>&token=<token>`（见 §2.7），**游客态不传也能拿到免费曲**；付费曲必须登录才可能给 url。

**响应（200，免费曲实测）**

```jsonc
{
  "url": "https://sharefs.kugou.com/202611141008/02aed1.../v3/b6c0b2.../yp/full/ap1000_us0_pi409_s155205772.mp3",
  "backup_url": ["https://sharefs.tx.kugou.com/202611141008/.../yp/full/...mp3"],
  "bitRate": 128, "extName": "mp3", "fileSize": 3122451, "timeLength": 195,
  "songName": "Ignite", "singerName": "Zedd", "albumid": "8875502",
  "album_img": "", "imgUrl": "http://imge.kugou.com/stdmusic/{size}/20200729/....jpg",
  "audio_id": 0, "album_audio_id": 0, "mvhash": "", "hash": "B6C0...",
  "privilege": 8, "pay_type": 0, "status": 1, "errcode": 0, "error": "",
  "extra": { "320hash": "...", "128hash": "...", "highhash": "...", "sqhash": "...",
             "320filesize": 10839530, "highfilesize": 60921110 }
}
```

**字段映射**：`url` → 播放地址；`bitRate`/`fileSize`/`extName` → 码率信息；`timeLength`（秒）→ 时长；`imgUrl` 里的 `{size}` 替换成 `240` 或 `480`；`error` 非空 ⇒ 取不到流。

**付费曲实测**（`hash` 对应 `Privilege=10 / pay_type=3`，如《孤勇者》）：`url = ""`、`error = "需要付费"`、`errcode=0`。

**坑**

1. **只能拿 128 kbps**。传 `320hash`、`HQFileHash`、`hash_high` 都试过，返回的仍是 `bitRate=128`；追加 `&bitrate=320` / `&quality=320` / `&from=mkugou` 全部无效（5 变体实测一致，`fileSize` 恒为 128k 的字节数）。想要 320/无损必须登录且可能是 VIP，Electron 版也没做。
2. 无 `url` 时不要抛异常，降级成「该曲暂不可播（可能 VIP）」，前端显示 `fee` 角标。
3. 播放地址**是时效签名的**（路径里带 `/202611141008/` 这种时间戳），约几小时后失效 → C# 侧要按 id 缓存 + 失效重取，不要持久化。
4. 上游 CDN 不需要 Referer 就能拉，但项目里统一走本地代理加 `Referer: https://m.kugou.com/` 更稳（见 §5.3）。

### 2.3 歌词 ✅（两步）

#### 2.3.1 搜歌词 id

```http
GET https://krcs.kugou.com/search
    ?ver=1
    &man=no
    &client=pc
    &keyword=%E6%99%B4%E5%A4%A9
    &duration=269
    &hash=B3A52A7A958BF0AED0EBFBA2E9A818B7
    &album_audio_id=
Referer: https://www.kugou.com/
User-Agent: <UA_WEB>
```

**三个必守条件（实测）：`client=pc`、`keyword` 非空、`hash` 用 `FileHash`（不能用 HQFileHash）。**

| 参数 | 取值 | 说明 |
| --- | --- | --- |
| `ver` | `1` | |
| `man` | `no` | |
| `client` | **`pc`** | 用 `mobi` 会 404 |
| `keyword` | 歌名（已 URL 编码） | **不能为空** |
| `duration` | 歌曲时长**秒**（列表里的 `Duration`） | 用于匹配歌词版本，可留空但不准 |
| `hash` | `FileHash` | |
| `album_audio_id` | 可留空 | 搜索结果的 `Audioid` |

**响应**（200）：

```jsonc
{ "status": 200, "errcode": 200, "info": "",
  "candidates": [ { "id": "274944371", "accesskey": "2A7B35884B3C20E9D3281686BA59A3F8",
                    "song": "晴天", "singer": "周杰伦", "duration": 269792, "language": "国语",
                    "krctype": 1, "score": 60, "content_format": 1, "download_id": "274944371",
                    "product_from": "官方推荐歌词" } ],
  "ugccandidates": [], "ai_candidates": [], "proposal": [] }
```

取 `candidates[0].id` + `candidates[0].accesskey`（有多个时可挑 `score` 最高 / `duration` 最接近的）。

失败表现：`{"status":404,"info":"Not Found","candidates":[]}` —— 说明三个条件有一个没满足。

> `https://lyrics.kugou.com/search` 与 `https://krcs.kugou.com/search` **完全等价**（实测同样 200、同样候选）。

#### 2.3.2 下载 LRC

```http
GET https://lyrics.kugou.com/download
    ?ver=1
    &client=pc
    &id=274944371
    &accesskey=2A7B35884B3C20E9D3281686BA59A3F8
    &fmt=lrc
    &charset=utf8
User-Agent: <UA_WEB>
```

**响应**（200）：

```jsonc
{ "status": 200, "error_code": 0, "fmt": "lrc", "charset": "utf8",
  "contenttype": 0, "content": "77u/W2lkOiQwMDAwMDAwMF0NC...", "id": "274944371" }
```

`content` 是 **base64**（`77u/` = UTF-8 BOM）。解码后即标准 LRC：

```text
[id:$00000000]
[ar:陈奕迅]
[ti:孤勇者]
[hash:f6ff8bf2...]
[00:00.00]孤勇者（《英雄联盟：双城之战》动画中文主题曲）
[00:14.69]...
```

实测样本：《孤勇者》2 944 B、《海阔天空》1 791 B（均含 BOM）。

**坑**

1. `fmt=krc`（逐字歌词）能拿到 base64（4 798 B），解码后是二进制，magic `6b72633138db`（`krc18`）——**需要 zlib 解压 + RSA 解密，Electron 版未实现**。C# 若只做滚动歌词，用 `fmt=lrc` 足够。
2. `content` 里带 UTF-8 BOM，解码后要 `TrimStart('\uFEFF')`，否则第一行 `[id:...]` 解析失败。
3. 换行是 `\r\n`，按行 split 时同时兼容 `\r\n` / `\n`。

### 2.4 我的歌单（重点：20017 到底是什么）🔒

#### 2.4.1 先说结论

酷狗有三条完全不同的路，**只有第 3 条在纯 HTTP 下可行**：

| 路 | 接口 | 结论 |
| --- | --- | --- |
| A. App 云歌单 | `POST https://gateway.kugou.com/v7/get_all_list` + 自研 `signature` | ❌ `error_code=20017`。签名算法已复刻（见下），但 `token` 必须是 **App 端 token**，网页 `t` cookie 与之不绑定 → 无解 |
| B. Web 用户接口 | `mobiles.kugou.com/api/v3/user/playlist`、`wwwapi.kugou.com/yy/index.php?r=user/playlist` | ❌ 一律 `Access Deny !!!`（WAF，这就是 C# 版踩的坑） |
| C. **m 站页面通道** | `GET https://m.kugou.com/plist/index/<uid>?json=true` | ✅ **Electron 版走的就是这条**，返回 JSON，不需要签名 |

#### 2.4.2 路 A 的签名与失败原因（记录下来避免重复踩）

```text
POST https://gateway.kugou.com/v7/get_all_list
x-router: cloudlist.service.kugou.com
User-Agent: Android15-1070-11083-46-0-DiscoveryDRADProtocol-wifi
kg-rc / kg-thash / kg-rec / kg-rf: （Electron 版照抄的 App 端头）
```

Query 参数：

```text
dfid=<设备id>&mid=<设备id>&uuid=-&appid=1005&clientver=20489&clienttime=<ms>
&token=<登录token>&userid=<uid>&plat=1
```

Body：

```json
{ "userid": 123456789, "token": "xxxx", "total_ver": 979, "type": 2, "page": 1, "pagesize": 30 }
```

签名：

```text
SALT = "OIlwieks28dk2k092lksi2UIkp"
signature = md5( SALT + <按 key 升序拼 k=v> + JSON.stringify(body) + SALT )
```

结果：**无 token → `20010`；带网页 `t` token → `error_code=20017`。** 20017 的本质是「token 与会话端不匹配」，不是缺签名。C# 版被 WAF 拒成 20017 时，说明它拿的是网页 token 在打 App 接口 —— 这条路本身走不通，换 C。

#### 2.4.3 路 C：m 站读我的歌单（Electron 版实现，C# 照抄）

**前提**：要有登录 cookie（`userid` ≠ `'0'`）。Electron 版通过隐藏窗口登录酷狗后，从分区里读 cookie（`providers.json` 存 `userid/token`）。

```http
GET https://m.kugou.com/plist/index/1234567890?json=true&page=1
User-Agent: <UA_KG_M>
Referer: https://m.kugou.com/
Cookie: <酷狗登录 cookie 全量>
```

- `uid` 来自 cookie 的 `userid`（候选名依次 `userid`→`KugooID`→`kugouID`→`UserId`→`uid`→`kg_uid`）。
- `page` 从 1 起，**实测 page=2 生效**（第一页 `firstId=3900117`，第二页变成 `3766636`）。
- 响应：`json.plist.list.info[]`，每页 30 个，`json.plist.list.total`。

**歌单字段映射**

| 响应路径（候选名，取第一个非空） | 歌单属性 |
| --- | --- |
| `specialid` / `special_id` / `global_collection_id` / `gcid` / `listid` / `plistid` / `id` | 歌单 id |
| `specialname` / `special_name` / `listname` / `playlistname` / `name` / `title` | 歌单名 |
| `songcount` / `song_count` / `total_count` / `total` / `songnum` / `count` | 曲目数 |
| `imgurl` / `img_url` / `img` / `cover` / `banner_url` / `pic` | 封面（`imgurl` 含 `{size}` 占位，替换成 `240`/`480`） |
| `username` / `nickname` / `singername` | 创建者 |
| `intro` | 描述 |
| `playcount` / `play_count_text` | 播放量文案 |
| `type` | 歌单类型 |

**实测（游客态，2026-11-14）**

```text
GET /plist/index/0?json=true                → 200, 176 857 B, info=30 条, total=600   ← uid=0 = 全站热门
GET /plist/index/1234567890?json=true       → 与 uid=0 完全一样                      ← 不存在的 uid 回退热门
GET /plist/index/0?json=true&page=2         → 200, 182 883 B, firstId 3766636        ← 分页有效
GET /plist/index/1794494106?json=true       → 200, 289 B, total=0, info=[]           ← 真实 uid：按用户过滤
GET /plist/list/1794494106?json=true        → 200, 304 B, list.list.info=[]          ← 同上
```

> ⚠️ **这里有个真坑**：uid 是**不存在的数字**（或 `0`）时接口不报错，而是**回退成全站热门歌单**（`total=600`）。只有传入**真实存在的用户 uid** 才会按用户过滤（实测 `1794494106` → `total=0`，因为这个用户没有公开歌单）。
>
> 所以 C# 必须：① 只在 `userid` 存在且 ≠ `'0'` 时调用；② 若返回 `total == 600` 且 `firstId == 3900117`，判定为「uid 未被识别 → 昵称/uid 取错了」，不要当成用户数据展示；③ 无 cookie 时只可能拿到**公开**歌单，私密歌单（含「我喜欢」）必须登录。

**Electron 版的另一手**：它先用 `https://m.kugou.com/plist/list/<uid>?json=true`，再退到 `/plist/index/<uid>?json=true`，两个包的形状分别是 `{list:{list:{info}}}` 与 `{plist:{list:{info}}}`，都兼容。C# 建议两个都试（`list/list/info` 优先）。

**降级**：拿不到时抛「酷狗需要登录后才能读取歌单（请先用官方窗口登录）」，不要显示空列表误导用户。

#### 2.4.4 歌单曲目 —— 🆕 用 mobiles，别用 m 站

**m 站 `plist/list/<specialid>?json=true` 只给 10 首**（实测 total=27 却只返回 `info[10]`；`&page=2`、`/2?json=true` 均返回同一批 → 分页无效）。所以曲目改走 mobiles：

```http
GET https://mobiles.kugou.com/api/v3/special/song
    ?specialid=3900117
    &page=1
    &pagesize=30
    &plat=0
    &version=8000
    &area_code=1
    &mid=1
User-Agent: <UA_WEB>
Referer: https://www.kugou.com/
```

- 最小可用参数：`specialid` + `page` + `pagesize`（实测只带这三个也 200）。
- `with_res_tag=1` 会把 JSON 包在 `<!--KG_TAG_RES_START-->` 注释里，**建议不带**（否则要先拆标记）。

**响应**

```jsonc
{ "status": 1, "errcode": 0, "error": "",
  "data": { "timestamp": 1794622361, "total": 27, "info": [ {
      "filename": "Zayde Wølf - King", "hash": "855E58231B7D1DE1B0AC090B51802295",
      "320hash": "...", "sqhash": "...", "320filesize": 10839530, "filesize": 4336106,
      "duration": 194, "privilege": 10, "pay_type": 3, "album_id": 36548677,
      "mvhash": "97BDCFCF85E954999EED3D5118022B1C", "audio_id": 23938267,
      "album_audio_id": 985871602, "extname": "mp3", "bitrate": 128,
      "trans_param": { "language": "粤语", "hash_multitrack": "...", "ogg_128_hash": "..." }
  } ] } }
```

实测：`specialid=3900117` → `total=27`，`pagesize=30` 一次给全 27 首；`page=2&pagesize=10` 正确返回第 11–20 首（首条变 `Bishop Briggs - CHAMPION`）→ **分页有效**。

**映射**

| 路径 | 属性 | 规则 |
| --- | --- | --- |
| `data.info[].hash` | `id` | |
| `data.info[].filename` | `name` + `artists` | 按 `" - "` 拆：前段=歌手，后段=歌名（`"Zayde Wølf - King"`）；拆不出就整体当歌名 |
| `data.info[].duration` | `duration` | 秒 ×1000 |
| `data.info[].album_id` | `albumId`/`picUrl` | `https://imge.kugou.com/stdmusic/240/{album_id}.jpg` |
| `data.info[].privilege` | `fee` | ≥10 且 ≠0 ⇒ 1 |
| `data.info[].320hash` | 备用 hash | 取流仍用 `hash`（见 §2.2 坑 1） |

**Electron 版的旧做法（不推荐，但要知道）**：把歌单 id 拼成 `https://www.kugou.com/yy/special/single/<sid>.html` 或 `https://www.kugou.com/songlist/<sid>/`，用隐藏窗口打开后扫 DOM 里的 `a[href*="mixsong"]`，正则 `/mixsong\/([a-z0-9]+)\.html/i` 取 hash。实测 TOP500 页面 22 首全对，但**单曲页会返回「没找到歌曲」，且必须 `loadURL` 后等 ≥1200ms 再 executeJavaScript（酷狗有二次跳转，立刻执行报 `Script failed to execute`）**。C# 侧若不用 WebView2，直接走上面的 mobiles 接口即可。

### 2.5 每日推荐 ⚠️（Electron 版未实现，本文给出可用方案）

Electron 后端**没有**酷狗推荐/首页接口。实测可用的是 m 站首页 JSON：

```http
GET https://m.kugou.com/?json=true
User-Agent: <UA_KG_M>
Referer: https://m.kugou.com/
```

响应顶层：`{JS_CSS_DATE, kg_domain, src, fr, ver, data[], special[], rank{total,list}, ts, banner[], singers[], __Tpl}`。

`data[]` 是 10 首推荐曲，字段与 `special/song` 基本同构（实测首条）：

```jsonc
{ "songname": "我年轻过", "song_name": "我年轻过", "singer_name": "刘德华", "filename": "刘德华 - 我年轻过",
  "hash": "E27D215509FB825DB33C933BB6FA548C", "hash_high": "B474B60D458AF8BF9BC513066FFAABE4",
  "320hash": "F7010F78AB3DC300B422EA68A40368D8", "sqhash": "95AB15449DB26CB5DE96EC3CC56D5F22",
  "duration": 270, "duration_high": 270, "filesize": 4336106, "320filesize": 10839530,
  "bitrate": 128, "bitrate_high": 1799, "extname": "mp3",
  "album_id": "214749463", "album_sizable_cover": "https://imgessl.kugou.com/stdmusic/{size}/20261111/....jpg",
  "audio_id": 1109033806, "album_audio_id": 985871602, "mvhash": "54CDF8418531783788FEB0EDC74275B4",
  "privilege": 8, "pay_type": 3, "privilege_high": 10, "320privilege": 10,
  "song_url": "https://m.kugou.com/mixsong/gayneaa4.html",
  "authors": [ { "author_name": "刘德华", "author_id": 1573, "sizable_avatar": "..." } ],
  "recommend_reason": "", "trans_param": { "language": "粤语", "union_cover": "...", ... } }
```

- 映射：`song_name`→name、`singer_name`→artists、`hash`→id、`album_id`+`album_sizable_cover`({size})→picUrl、`duration`×1000、`privilege`→fee。
- 只有 10 首，且 `page` 参数无效（实测 `/?json=true&page=2` 返回同一份 380 630 B）。
- **`album_sizable_cover` 里的 `{size}` 要替换**（`240`/`480`/`800`）。

**备选（每日推荐不够时）**：榜单接口同样免签：

```http
GET https://mobiles.kugou.com/api/v3/rank/song?rankid=8888&page=1&pagesize=30&plat=0&version=8000&area_code=1&mid=1
GET https://mobiles.kugou.com/api/v3/rank/info?rankid=8888&plat=0&version=8000
```

实测 `rankid=8888`（TOP500）→ `data.total=500`，`info[]` 字段含 `songname/hash/320hash/hash_high/filename/duration/privilege/album_sizable_cover/mvhash`；`rank/info` 返回 `{rankid, rankname, ranktype, intro, imgurl, bannerurl}`。

**已证伪**（这些路径返回文本 `Access Deny !!!`，是 WAF，不是参数问题）：

```text
GET https://mobiles.kugou.com/api/v3/index/recommend
GET https://mobiles.kugou.com/api/v3/rcmd/song
GET https://mobiles.kugou.com/api/v3/rcmd/album
GET https://mobiles.kugou.com/api/v3/home/rcmd
GET https://mobiles.kugou.com/api/v3/user/playlist    ← 注意：这个也被拦，所以「我的歌单」不能走 mobiles
```

> 判断 WAF 的方法：HTTP 200 但 body 就是 15 字节的 `Access Deny !!!`。C# 侧遇到非 JSON 先判这个字符串。

### 2.6 收藏 / 我喜欢 ❌（Electron 版未实现，需要新找方案）

**Electron 后端没有任何「喜欢/收藏」实现**（`adapters/kg.mjs` 的 capabilities 只有 search/playUrl/userPlaylists/playlistTracks；`/api/like` 只对网易云生效）。

已实测证伪的路径（全部 200 但 body = `No Action Found!`，16 字节）：

```text
GET https://m.kugou.com/fav/list?json=true
GET https://m.kugou.com/song/fav?json=true
GET https://m.kugou.com/user/index?json=true
GET https://m.kugou.com/plist/index/0?json=true&type=1      ← type=1 与不带 type 结果相同
GET https://m.kugou.com/yy/html/user.html
```

已由旧记录证伪（不重复踩）：`/newuc/user/uc/type=playlist`、`/newuc/user/uc/type=fav`、`/yy/html/mine.html` 都是空白页；`gateway.kugou.com/v1|v2|v3/get_user_playlist` 用页面 `infSign` 现签后仍 `502 Bad Gateway`（kws 风控）。

**结论：Electron 版未实现，需要新找方案。** 以下是尚未验证、但可行的方向（C# 若要实现按顺序试）：

1. **页面通道**：WebView2 打开 `https://www.kugou.com/newuc/user/uc/type=fav`（登录态），等 SPA 渲染后用 `ExecuteScriptAsync` 抓 DOM（Electron 版有 `kg:pageDom` 能力但没接这个页面）。若页面确实渲染出列表，从 DOM 取 `mixsong/<hash>` 即可。
2. **App 端接口**：`/v7/get_all_list` 的 `type` 参数换 `1`（猜测是收藏）——但仍受 20017 阻塞，需 App 端 token。
3. **降级**：UI 上把酷狗「我喜欢」隐藏或禁用，只保留「歌单」。

### 2.7 登录（拿 cookie）🖥

Electron 版做法（`login-window.cjs` + `kg-page.cjs`）：

```text
1. BrowserWindow(partition = "persist:mvplayer-kugou-login") 打开 https://www.kugou.com/
   预热页: https://www.kugou.com/newuc/user/uc/type=edit
2. 每 1200 ms 轮询 session.cookies.get({})，命中即导入
3. 命中判定 hasKugouLogin：
   uid   = cookie["userid"] || KugooID || kugouID || UserId || uid || kg_uid
   token = cookie["token"] || Token || t || kg_token
   uid 必须存在且 !== "0"（游客态也会下发 userid=0）
4. 昵称 = UserName || NickName
5. POST http://127.0.0.1:<port>/api/login/import  body {"src":"kg","cookie":"<全量 raw cookie>"}
```

要点：

- **必须用原生鼠标事件**点「登录」按钮（`webContents.sendInputEvent`），`element.click()` 不算用户手势，扫码弹层会被弹窗拦截器挡掉；按钮在视口外先 `setZoomFactor(0.75)` 再重试。C#/WebView2 侧对应做法是 `CoreWebView2.SendKeyEvent` 或 `CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent")`。
- 酷狗扫码是 `window.open` 子窗口（SSO 弹层），要放行新窗口并共享同一 cookie 容器。
- 拿到的 cookie 里，取流/歌单只需要 `userid` + `t`（= `token`）。

**C# 降级方案（无 WebView2 时）**：让用户手动粘贴 cookie 串，用上面的正则解析出 `userid`/`token`，写进配置。`userid=0` 视为未登录。

### 2.8 附加可用接口（本次实测，Electron 版未用，C# 可选用）

| 能力 | 请求 | 响应关键路径 |
| --- | --- | --- |
| 专辑曲目 | `GET https://mobiles.kugou.com/api/v3/album/song?albumid=966846&page=1&pagesize=30&plat=0&version=8000&area_code=1` | `data.{total,info[]}`，字段同 special/song（含 `320hash/sqhash/mvhash`） |
| 歌单元信息 | `GET https://mobiles.kugou.com/api/v3/special/info?specialid=3900117&plat=0&version=8000&area_code=1` | `data.{specialname,imgurl,songcount,playcount,nickname,singername,intro,global_specialid,type}` |
| 榜单曲目 | `GET https://mobiles.kugou.com/api/v3/rank/song?rankid=8888&page=1&pagesize=30&plat=0&version=8000&area_code=1&mid=1` | `data.{total,info[]}` |
| 备用搜索 | `GET https://mobiles.kugou.com/api/v3/search/song?keyword=<kw>&page=1&pagesize=30` | `data.{total,info[]}` |
| 歌单曲目（m 站，仅前 10 首） | `GET https://m.kugou.com/plist/list/<specialid>?json=true` | `list.list.{total,info[]}` |

---

## 3. 汽水音乐（qs）

汽水有**三条完全不同的通道**，一定要分清：

| 通道 | Host / 前缀 | 认证 | 用途 |
| --- | --- | --- | --- |
| ① 车机开放平台 | `https://open.douyin.com/api/luna/v1/platform/*`（token 从 `https://open.qishui.com/api/luna/v1/platform/client/token/get/` 取） | 匿名 `access-token` | 搜索、媒体详情、播放地址、推荐、公开歌单曲目 |
| ② PC 端 | `https://api.qishui.com/luna/pc/*` | 登录 cookie + `UA_QS_PC` | 我的信息、我的歌单列表 |
| ③ Luna 主站 | `https://api.qishui.com/luna/*` | 公开接口匿名，私有需 cookie | 歌单曲目（含曲目全量） |
| ④ passport | `https://api.qishui.com/passport/web/*` | 匿名（**不需要 a_bogus**） | 扫码登录 |

### 3.1 取车机 token（所有①的前提）✅

```http
GET https://open.qishui.com/api/luna/v1/platform/client/token/get/?<COMMON>&<DEVICE>&trigger_type=cold_start
User-Agent: LunaOpenSDK/1.0.10
```

**COMMON（13 个，一字不差）**

```text
aid=765213
app_id=765213
app_name=byte_autoservice_lite
version_code=100010
version_name=1.0.10
channel=bydSong
sdk_aid=753999
caller_name=luna_open_sdk
sdk_version_code=100000100
sdk_version_name=0.0.1
sdk_channel=Test
vehicle_type=BYD
device_brand=BYD
device_type=BYD
device_platform=android
resolution=1920x1080
os_version=13
ac=wifi
```

**DEVICE（每次请求追加，19 位纯数字，本地持久化一份即可）**

```text
device_id=7391770345512345678
did=7391770345512345678
iid=7391770345512345678
vehicle_id=qishui-7391770345512345678
_timestamp=<Unix 秒>
_nonce=<随机整数>
```

- 生成规则（Electron 源码）：`(randomBytes(8).readBigUInt64BE() % 9000000000000000000n) + 1000000000000000000n` → 19 位。C#：`RandomNumberGenerator` 生成 19 位十进制串，只要长度 19 即可。
- `trigger_type`：首次 `cold_start`，续期 `warm_start`。
- 同一套 query 参数要**原样**带到后续每个业务请求的 URL 上。

**响应**

```jsonc
{ "client_token": "AAH3k...（22 字符）", "err_no": 0, "err_msg": "", "expires_time": 1794708..., "log_id": "...", "now": 1794622500 }
```

缓存 30 分钟；业务响应 `err_no`/`data.error_code == 28001008` 时重取一次。

### 3.2 搜索 ✅

```http
POST https://open.douyin.com/api/luna/v1/platform/search/?<COMMON>&<DEVICE>
user-agent: LunaOpenSDK/1.0.10
content-type: application/json
access-token: <client_token>
```

Body（字段全给，缺勿删）：

```json
{
  "q": "晴天",
  "cursor": "0",
  "search_id": "5f1c2f4e-6b1a-4c3e-9d1a-2b3c4d5e6f70",
  "from_search_id": "",
  "search_method": "input",
  "search_type": "track",
  "search_scene": "normal",
  "scene_name": "search",
  "ab_param": "",
  "last_viewed_media": {},
  "common_params": {}
}
```

- `search_id`：任意 UUID（每次新生成），实测不影响结果。
- `cursor`：字符串页码，实测第二次 `"20"`。
- `search_type`：`track` / `playlist`。

**响应（⚠️ 行数据在 `data[]`，不是 `rows[]`）**

```jsonc
{ "err_no": 0, "data": {
    "result_groups": [ { "id": "tracks", "has_more": true, "next_cursor": "20",
        "data": [ { "entity": { "track": { ... } }, "meta": {} }, ...20 条 ],
        "log": {} } ] } }
```

| 路径 | 说明 |
| --- | --- |
| `data.result_groups[]` | 数组，按 `id` 找组：`tracks` / `playlists` / `artists` / `albums` / `videos` |
| `组.has_more` | 是否还有下一页 |
| `组.next_cursor` | 下一页游标（字符串，原样回填 `cursor`） |
| `组.data[].entity.track` | 曲目对象（个别行是 `entity.track_entity`，两个都判） |

实测：`q=晴天`、`cursor=0` → `tracks` 组 20 条、`next_cursor="20"`。

### 3.3 曲目对象结构（三个通道三种形状，别混）

#### 3.3.1 车机 track（`entity.track` / `track_entity`）

```text
action_context  base_info  commerce_info  display_info  media_state
media_stats     player_info related_info   risk_info
```

| 字段 | 内容 |
| --- | --- |
| `base_info.id` | 曲目 id（= media_id，取流用） |
| `base_info.name` | 歌名 |
| `base_info.duration_ms` | 毫秒 |
| `base_info.song_maker_team.composers[]/lyricists[].name` | 词曲 |
| `base_info.limiter{background_play, download_status, sharable_platforms}` | 版权限制 |
| `related_info.artist_links[].{id,name}` | 歌手 |
| `related_info.album_link.{id,name,release_date}` | 专辑 |
| `display_info.cover_url` | 封面三段式（见 §1.3） |
| `display_info.label_info.{instrumental,is_original,tags[]}` | 标签 |
| `display_info.lyric_info.lyric_entity.content` | **歌词**（见 §3.5） |
| `commerce_info.playable_condition` | `"1 == 1"` ⇒ 免费，其余 ⇒ 受限 |
| `commerce_info.payment_type` | 2 = 数字单曲 |
| `commerce_info.quality_map.{medium,higher,highest,lossless,immersive}.play_detail.condition` | 各音质是否可播 |
| `player_info.full` / `player_info.preview` | 播放信息（见 §3.4） |
| `player_info.vid` | 视频/音频流 vid |

#### 3.3.2 Luna 主站 track（歌单曲目，`entity.track_wrapper.track`）

比车机版干净，**没有 `player_info`**（所以播放地址仍要回车机通道取）：

```text
id  name  duration(ms)  vid  media_type("track")  vocal  lang_codes[]
album { id, name, release_date, url_cover{...} }
artists [ { id, name, url_avatar{...}, simple_display_name, user_artist_type } ]
bit_rates [ { br, size, quality } ]            ← 只有元信息
label_info { only_vip_download, quality_only_vip_can_play[], quality_map{} }
stats { count_collected, count_comment, count_shared }
song_maker_team { composers[], lyricists[] }
chorus { start, duration }  first_vocal{...}  playable_range{...}
preview {}                                      ← 空对象，没有地址
```

#### 3.3.3 PC 端歌单对象（`/luna/pc/me/playlist`）

```jsonc
{ "playlists": [ {
    "id": "7645930712215257139", "title": "我喜欢的音乐", "public_title": "我喜欢的音乐",
    "url_cover": { "urls": [...], "uri": "...", "template_prefix": "tplv-b829550vbb" },
    "stats": { "count": 123 }, "resource_cnt": { "count": 123 },
    "owner": { "nickname": "..." }, "update_time": 1794614736, "type": 1
} ] }
```

### 3.4 播放取流 ✅（重点是两层 JSON 字符串）

**第一步：拿 track 对象**（任意来源：搜索 / `media/mget` / 歌单）

```http
POST https://open.douyin.com/api/luna/v1/platform/media/mget/?<COMMON>&<DEVICE>
access-token: <client_token>
content-type: application/json

{ "media_list": [ { "id": "7676337516358617115", "type": "track" } ], "card_context": {}, "common_params": {} }
```

响应：`data.media_list[]{ media_id, media_type, track_entity }`。**只返回存在的条目，必须按 `media_id` 或 `track_entity.base_info.id` 匹配回原请求**（实测请求 3 个只回 2 个）。

**第二步：解两层 JSON 字符串**

```text
player_info.full.video_model_info   ← 字符串！先 JsonDocument.Parse
        ↓ 解析后对象里有 video_model
video_model                          ← 又是字符串！再 Parse 一次
        ↓
video_list[]                         ← 数组，每档一个对象
```

`video_model_info`（第一层）字段：`{ expire_at, url_player_info, vid, video_model, video_model_type:1 }`
`video_model`（第二层）字段：

```jsonc
{ "status": 10, "message": "success", "version": 3, "video_id": "...",
  "enable_ssl": true, "video_duration": 237.336, "media_type": "audio",
  "url_expire": ..., 
  "fallback_api": { "fallback_api": "https://vas-lf-x.snssdk.com/video/fplay/1/<hash>/<vid>?aid=765213&..." },
  "video_list": [ { "main_url": "https://v6-default.365yg.com/...", "backup_url": "...",
                    "video_meta": { "quality": "lossless", "vtype": "mp4", "bitrate": 901660,
                                    "codec_type": "flac", "size": 26749574, "file_id": "...",
                                    "file_hash": "...", "real_bitrate": 901660,
                                    "audio_sample_rate": "44100" },
                    "encrypt_info": { "encrypt": true, "kid": "..." }, "gear_des_key": "" } ],
  "volume": ... }
```

**第三步：选档**

- 按 `video_meta.quality` 选，**不要按下标**（实测两首歌的档位顺序不同：一首是 `lossless/highest/medium/higher`，另一首是 `medium/lossless/higher/highest`）。
- 映射到项目音质：`medium`→`standard`、`higher`/`highest`→`high`、`lossless`→`lossless`、`hi_res`→`hires`。
- `codec_type`：`flac` ⇒ 无损（容器仍是 mp4！），`aac` ⇒ 有损。

**第四步：直接 GET `main_url`**

实测（3 首歌 × 4 档，共 10+ 个 URL）：

```text
GET main_url  Range: bytes=0-15
→ 206, content-type: audio/mp4（无损档是 video/mp4）
→ magic: 0000001c 66747970 4d344120  ("ftypM4A ")
         0000001c 66747970 69736f6d  ("ftypisom")
```

- **不需要 Referer、Cookie、签名、解密**。
- `encrypt_info.encrypt=true` 也照样 206（实测 4 档全 true，全部可播）——旧文档「encrypt 非空即不可播」是错的。Electron 版把非空判不可播只是保守策略，C# 可以放宽，**但若某个 URL 实测 403 再回退到 encrypt=false 的档位**。
- `video_list` 里没有可用档时，`player_info.preview` 可能给试听片段（`preview.video_model_info` 同构）。
- **`url_player_info` 不要用**：它是 VOD `GetPlayInfo`，实测返回 `{ResponseMetadata, Result:{EncryptKey, CipherText, Data}}`，`Data` 是密文，不是明文播放列表。

**到期**：`expire_at`（秒）≈ 现在 + 24h；`video_model.url_expire` 也是时间戳。C# 缓存 URL 时存 `expiresAt = expire_at*1000`，过期重取。

**付费曲**：`commerce_info.playable_condition != "1 == 1"` 时，`video_list` 可能只给 `preview` 时长片段（`player_info.preview`）。UI 上按 `fee` 标角标即可，不要重试。

### 3.5 歌词 ✅（内嵌在曲目里，没有独立接口）

```text
track.display_info.lyric_info.lyric_entity
  .content          ← 歌词正文（逐字 krc 格式）
  .type             ← "krc"
  .lang             ← "ZH-HANS-CN"
  .id               ← 歌词 id
  .lyric_contributor.user.{nickname, medium_avatar_url}
```

`content` 格式（实测）：

```text
[14690,6530]<0,210,0>故<210,200,0>事<410,190,0>的<610,180,0>小<810,190,0>黄<1010,200,0>花...
```

- 每行以 `[行起始ms,行时长ms]` 开头；
- 每个字/词后跟 `<相对偏移ms,时长ms,0>`；
- 行与行之间 `\n`。

**转标准 LRC（C# 照着写）**

```text
foreach 行:
    m = Regex.Match(line, @"^\[(\d+),(\d+)\](.*)$")
    if (!m.Success) continue
    startMs = long.Parse(m.Groups[1].Value)
    text    = Regex.Replace(m.Groups[3].Value, @"<\d+,\d+,\d+>", "")
    text    = text.Trim()
    lrc += $"[{startMs/60000:00}:{(startMs/1000)%60:00}.{startMs%1000/10:00}]{text}\r\n"
```

实测输出（31 行，可用）：

```text
[00:14.69]故事的小黄花 从出生那年就飘着
[00:42.09]为你翘课的那一天 花落的那一天
```

- 逐字高亮：同样解析 `<offset,dur,0>` 得每个字的时间戳（C# 卡拉OK 可实现）。
- **不需要单独请求**：`/media/mget` 的响应里同一条 track 就带 `lyric_info`。
- **缺失**：部分曲目 `lyric_info` 为空或 `content` 为 `""` ⇒ 前端显示「该曲暂无歌词」，不要报错。
- 已证伪（别浪费时间）：

```text
api.qishui.com/luna/media/lyric、/luna/media/lyric/mget、/luna/media/lyric/get、
/luna/media/mget、/luna/track/detail                              → 404 Page not found
open.douyin.com/api/luna/v1/platform/{lyric,media/lyric,track/lyric,media/mget/lyric,...} → 开放平台 HTML 404 页
```

### 3.6 我的歌单 🔒（列表 + 曲目都可行）

#### 3.6.1 歌单列表（PC 通道，需登录 cookie）

```http
GET https://api.qishui.com/luna/pc/me/playlist?aid=386088
User-Agent: LunaPC/3.0.0(290101097)
Cookie: sessionid=...; sessionid_ss=...; sid_guard=...; sid_tt=...
```

成功响应：`{ "playlists": [ ... ] }`（`status_code` 字段在成功时**不返回**，只有 `status_info.log_id`，缺省按 0 处理）。

失败响应（无 cookie 实测）：

```jsonc
{ "status_code": 1000016, "status_info": { "status_msg": "登录状态已失效，请重新登录",
    "log_id": "20261114101337040719F936CE2E3151C7", "now": 1794622417 } }
```

| 错误码 | 含义 | 处理 |
| --- | --- | --- |
| `1000016` | 未登录/登录态失效 | 提示重新登录 |
| `1000008` | cookie 失效 | 同上 |

**字段映射**（`qishui-user.mjs::shapePlaylist`）

| 路径 | 歌单属性 |
| --- | --- |
| `id` | id（字符串） |
| `title` ‖ `public_title` | name |
| `url_cover` | cover（按 §1.3 拼） |
| `stats.count` ‖ `resource_cnt.count` | trackCount |
| `owner.nickname` | creator |
| `public_title != title` 时取 `public_title` | description（副标题） |
| `update_time` | updatedAt（秒） |
| `type` | type：`1` = 我喜欢的音乐，`4` = 抖音收藏的音乐 |

实测旧记录（HANDOFF）：`type=1「我喜欢的音乐」id=7645930712215257139`、`type=4「抖音收藏的音乐」id=7645929800158494770`。

#### 3.6.2 歌单曲目 🆕（Luna 主站，公开歌单免登录）

```http
GET https://api.qishui.com/luna/playlist/detail?aid=386088&playlist_id=7200303561195061287
User-Agent: LunaPC/3.0.0(290101097)     ← 浏览器 UA 也能过，但用这个更稳
Cookie: <私有歌单必带>
```

- **`aid=386088` 必须带**！漏掉就是 `1000006 ERR_REQUEST_FORBIDDEN`（旧文档踩的坑），与签名无关。
- 分页：`&cursor=0&count=20`。

**响应**

```jsonc
{ "status_info": { ... }, "has_more": true, "next_cursor": "3", "session_id": "",
  "playlist": { "id", "title", "url_cover", "desc", "count_tracks": 355,
                "owner": { "id", "nickname", "medium_avatar_url" },
                "stats": { "count_collected", "count_shared", "count_visible" },
                "create_time", "update_time", "type", "resource_cnt": { "track_cnt": 486 },
                "public_title" },
  "media_resources": [ { "id": "7654496187366426641", "type": "track",
                         "entity": { "track_wrapper": { "track": { ...见 §3.3.2... } } },
                         "collect_info": { "source_app_id": 8478 }, "index": "0" } ] }
```

实测：

```text
playlist_id=7200303561195061287（公开歌单，无 cookie）
  不带分页 → 200, 2 172 265 B, media_resources = 355 条（全量！）
  &cursor=0&count=20 → 20 条, has_more=true, next_cursor="3"
playlist_id=7645930712215257139（我喜欢的音乐，无 cookie）
  200, { "status_code": 1000005, "status_info": "ERR_RESOURCE_NOT_FOUND" }   ← 私有歌单需登录
```

- 公开歌单：`is_private=false`，纯 HTTP 免登录全量读。
- 私有歌单（我喜欢/抖音收藏/自己建的私密歌单）：**必须带登录 cookie**（`status_code=1000005` 即权限/不存在）。
- `next_cursor` 不一定是数字，原样回填。

**取流衔接**：Luna track 没有 `player_info`，拿 `media_resources[].id`（= media_id）回车机通道 `POST /media/mget/` 取 `video_model_info` → 见 §3.4。实测用歌单里的 id 直接 mget 成功（4 档音质 + 歌词全有）。

**另一种曲目接口（车机通道，也可用）**

```http
POST https://open.douyin.com/api/luna/v1/platform/playlist/detail/?<COMMON>&<DEVICE>
access-token: <client_token>
{ "playlist_id": "7200303561195061287", "owner_id": "_000-xQ2xvhnaZ93wh4rqW1eWtNTzxdHPqiP",
  "count": 100, "cursor": "0", "type": null, "common_params": {} }
```

响应 `data.{playlist, media_entities[{media_id,media_type,track_entity}], has_more, next_cursor}`。

坑：**`count=100` 服务端只给 40 条**（实测 40 → `next_cursor="50"` → 45 条 → `next_cursor="100"`），必须按 `next_cursor` 循环，`has_more=false` 才停。私有歌单走这条会 `err_no=28001035`（无权限），要用 §3.6.2 带 cookie 的 Luna 通道。

### 3.7 每日推荐 ✅（匿名）

```http
POST https://open.douyin.com/api/luna/v1/platform/feed/song-tab/?<COMMON>&<DEVICE>
access-token: <client_token>
content-type: application/json

{
  "played_media": [],
  "is_first_request": true,
  "with_client_cache": false,
  "is_did_first_request": false,
  "count": 20,
  "feed_preference": {
    "scene_mode_id": "48",
    "scene_mode_select_time": 0,
    "preference_mode": "scene_mode",
    "total_request_count": 1,
    "preference_mode_request_count": 1,
    "current_mode_request_count": 1
  },
  "common_params": {}
}
```

- **`scene_mode_id` 不能为空**（实测空值 → `err_no=28001007`）。
- 响应 `data.{has_more, items[]}`，每项 `entity.media.{media_id, media_type, track_entity}`（退化路径：`item.track_entity`、`item.entity.track`）。
- 实测 `count=6` → 6 条（`48` 图书馆 / `33` 驾车 都正常）。

**场景列表**

```http
POST .../feed/mode/  body: {"common_params":{}}
```

响应 `data.feed_mode_block[]`，每个 block：

```jsonc
{ "title": "场景音乐", "max_display_cnt": ..., "type": ...,
  "feed_mode": [ { "entity": { "feed_mode": {
      "scene_mode": { "scene_mode_id": "33", "sub_queue_type": ... },
      "text": "驾车",                       ← 名称字段叫 text，不是 title
      "type": "feed_scene_mode",
      "cutover_toast": "已为你开启驾车",
      "url_info": { ... } } } } ] }
```

实测 44 个场景 id：`33,1,48,38,4,7,8,2,9,41,3,5,11,45,10,13,44,15,47,12,37,6,24,14,40,21,25,18,31,19,28,23,20,16,29,17,22,30,36,34,26,35,39,27,32`

（旧记录里「图书馆 48 / 专注 6 / 摸鱼 34 / 驾车 33 / 通勤必听 1」是各场景的推荐条数。）

> Electron 版已有 `/api/qs/recommend?limit=&scene=` 与 `/api/qs/scenes` 两个 HTTP 端点直接转发这两个接口，C# 可照抄。

### 3.8 收藏 🔒（只能拿歌单壳，曲目要登录）

汽水没有独立「收藏/喜欢」写接口，收藏就是「我喜欢的音乐」歌单：

1. `GET /luna/pc/me/playlist?aid=386088`（§3.6.1）→ 找 `type == 1`（点赞收藏）或 `type == 4`（抖音收藏）。
2. `GET /luna/playlist/detail?aid=386088&playlist_id=<该 id>`（§3.6.2）带登录 cookie → 曲目。

**实测边界**：无 cookie 时该歌单 `1000005`；走车机通道则该歌单 `err_no=28001035`（车机平台对私有歌单无权限）。所以：

| 能力 | 结论 |
| --- | --- |
| 读收藏歌单的「壳」（名字/封面/数量） | ✅ 登录后 `/luna/pc/me/playlist` |
| 读收藏歌单的曲目 | ✅ 登录后 `/luna/playlist/detail`（需实测确认私有歌单放行；公开歌单已实测 355 首） |
| 收藏/取消收藏（写） | ❌ Electron 版未实现，也没有已知公开接口 → 需要新找方案（抓 PC 客户端 `POST /luna/collect/*` 之类，需 bdms 签名） |

### 3.9 登录 🆕✅（纯 HTTP 可行，**不需要 a_bogus**）

这是本次最重要的核实结果。旧结论「扫码需要 a_bogus，纯 HTTP 不可行」**不成立**。

#### 3.9.1 实测证据

```http
GET https://api.qishui.com/passport/web/get_qrcode/
    ?<COMMON>&next=https%3A%2F%2Fapi.qishui.com&need_logo=false&need_short_url=false
User-Agent: <UA_QS_APP>
accept: application/json, text/javascript
referer: https://api.qishui.com/
```

→ 200，19 359 B：

```jsonc
{ "data": {
    "token": "5529ed08bdaa0ce2e71485e4d6ec0599_hl",
    "qrcode": "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAgAAAAIACAIAAA…",   // 18 738 字符
    "qrcode_index_url": "https://bff-pc.qishui.com/ucenter_web/app/sdk-next?device_platform=PC&next_url=…",
    "expire_time": 1794622762,
    "web_name": "汽水音乐-PC端",
    "copywriting": "{\"page_title\":\"身份验证\",\"title\":\"请使用已登录账号的设备扫码\",\"desc\":…}",
    "error_code": 0, "description": "", "captcha": "", "desc_url": "", "is_frontier": false, "app_name": "" } }
```

对照实验（同一脚本）：

| 请求 | 结果 |
| --- | --- |
| 全参数、**无** `a_bogus` | ✅ `error_code:0` + token + 二维码 PNG |
| 全参数 + 假 `a_bogus`（44 个 `a`） | ✅ 同样成功 |
| 假 `a_bogus` 放 header | ✅ 同样成功 |
| 只带 `aid/next/need_logo/need_short_url/device_platform/version_code/passport_jssdk_version` | ❌ `error_code:4031`「当前版本过低，需要 2.8.8 及以上版本，Mac 商店暂未上架最新版」 |
| 换成 `UA_QS_PC` | ❌ 同上 4031 |

→ **4031 = 缺参数（缺 `passport_jssdk_type/p_js_v/p_js_t/account_sdk_source/language/is_from_ttaccountsdk` 这一组），不是缺签名。** 服务端根本没校验 `a_bogus`。

#### 3.9.2 完整参数表（一字不差）

```text
passport_jssdk_version=2.4.13
passport_jssdk_type=normal
is_from_ttaccountsdk=1
aid=386088
language=zh
account_sdk_source=web
p_js_v=2.4.13
p_js_t=pro
p_zt=3.3.5
p_ver=1.0.29
p_bd=1.0.0.41
biz_trace_id=<8 位 hex>
is_new_login=1
is_from_iesaccountsaas=1
device_id=<16 位数字>
install_id=<15 位数字>
did=<同 device_id>
iid=<同 install_id>
device_platform=PC
version_code=3.5.2
msToken=<118 字符：randomBytes(88).base64url + "==">
```

请求头：

```text
user-agent: <UA_QS_APP>
accept: application/json, text/javascript
referer: https://api.qishui.com/
x-tt-passport-verify-portrait: <uuid>.login
x-tt-passport-trace-id: <16 位 hex>
```

POST 时额外：`content-type: application/x-www-form-urlencoded`、`x-ss-stub: MD5(body) 大写`（Electron 版加了；实测 GET 场景可省）。

#### 3.9.3 轮询扫码

```http
POST https://api.qishui.com/passport/web/check_qrconnect/?<同一套 COMMON>
content-type: application/x-www-form-urlencoded

need_logo=false&need_short_url=false&is_frontier=true&token=<token>&is_new_login=1&next=https%3A%2F%2Fapi.qishui.com
```

响应（未扫码，实测）：

```jsonc
{ "message": "success", "data": { "error_code": 0, "status": "new",
    "scan_app_id": 0, "extra": "", "captcha": "", "desc_url": "", "description": "" } }
```

| `data.status` | 含义 | 处理 |
| --- | --- | --- |
| `new` | 等待扫码 | 继续轮询（间隔 ≥ 2.5 s，建议 3 s） |
| `1`/`2` | 已扫待确认 / 状态变化 | 继续轮询 |
| `3` 或 `confirmed` | 已确认 | 若 `data.session_cookie` 非空则直接收 |
| `error_code: 2046` | 需二次验证 | 提示用户在手机上完成验证 |
| `error_code: 7` | 操作频繁 | 退避重试 |

**收割 cookie**：`data.session_cookie`（若有）+ 客户端 cookie 容器里 `*.qishui.com` 域的 cookie 合并，必须包含 `sessionid` / `sessionid_ss` / `sid_guard` / `sid_tt` 之一，否则视为失败。

#### 3.9.4 二维码内容：两种模式（决定手机是否认）

| 模式 | 二维码内容 | 说明 |
| --- | --- | --- |
| `passport`（原始） | `data.qrcode` 里的 PNG（内容 = `qrcode_index_url`，即 `bff-pc.qishui.com/ucenter_web/app/sdk-next?...`） | 可直接用返回的 base64 PNG 显示。手机汽水 App 扫码可能提示不支持（旧记录：换成 `www.douyin.com` 的 next 会回 `code=1069 不能用该 app 扫码`） |
| `rewrite`（Electron 默认） | `https://bff-pc.qishui.com/light/invoke/scan_login?token=<token>&os=Windows&computer_name=<电脑名>` | **Electron 版实测可用**：先向 passport 取 token，再自己画二维码（QRCoder），指向 PC 客户端深链，手机 App 扫后确认登录 |

C# 实现建议：

```text
1) GET get_qrcode → token（+ 可选直接显示 data.qrcode 的 PNG）
2) 若要 rewrite 模式：QRCodeGenerator 把 scan_login 深链画成二维码（QRCoder 或类似库）
3) 每 3 s POST check_qrconnect，直到 status=3 / session_cookie
4) 保存 cookie 到本地；调一次 GET /luna/pc/me 校验（1000016 表示失败）
```

> 旧结论里「纯 HTTP 不可行」的原因是 Electron 版把「生成 44 位 a_bogus」当成了必需步骤；实测证明 passport 两个接口都不校验它。

#### 3.9.5 降级：手动粘贴 cookie

`POST /api/login/import  {"src":"qs","cookie":"<raw cookie>"}` 是 Electron 版已有的入口（`qishui.setCookie` 会先正则校验 `sessionid|sessionid_ss|sid_guard|sid_tt`，再打 `/luna/pc/me` 复核，错误码 `1000016/1000008` 判失效）。C# 无 WebView2 时可只做这一条：让用户从手机/PC 客户端导 cookie 粘贴。

### 3.10 歌单搜索 ✅

同 §3.2，`search_type` 换成 `"playlist"`，组 id 为 `playlists`：

```jsonc
"data": [ { "entity": { "playlist": {
    "base_info": { "id": "7200303561195061287", "title": "2026抖音爆款热歌丨好听到可以单曲循环",
                   "desc": "...", "owner_id": "_000-xQ2xvhnaZ93wh4rqW1eWtNTzxdHPqiP",
                   "type": 2, "create_time": ..., "update_time": ..., "is_private": false,
                   "review_status": "Accept", "sub_title": "" },
    "display_info": { "url_cover": { "urls": [...], "uri": "...", "template_prefix": "tplv-b829550vbb" } },
    "resource_cnt": { "track_cnt": 355, "media_count": 355, "mv_cnt": ..., "ugc_video_cnt": ... },
    "stats": {...}, "state": {...}, "relation_info": {...} } } } ]
```

Electron 版对应端点：`GET /api/qs/playlists?q=&limit=20`（实测 17 条）。

---

## 4. 字段映射总表（→ 歌曲模型）

| 平台 | name | artists | album | picUrl | duration | fee | id |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 酷狗 搜索 | `SongName` | `SingerName`（拆 `、&,，/`） | `AlbumName` | `imge.kugou.com/stdmusic/240/{AlbumID}.jpg` | `Duration×1000` | `Privilege>=10` | `FileHash` |
| 酷狗 mobiles 曲目 | `filename` 拆 `" - "` 后段 | 前段 | — | `{album_id}` 同上 | `duration×1000` | `privilege>=10` | `hash` |
| 酷狗 m 站首页 | `song_name`/`songname` | `singer_name` | — | `album_sizable_cover`（`{size}`→240） | `duration×1000` | `privilege>=10` | `hash` |
| 汽水 车机 track | `base_info.name` | `related_info.artist_links[].name` | `related_info.album_link.name` | `display_info.cover_url` 拼接 | `base_info.duration_ms` | `playable_condition!="1 == 1"` | `base_info.id` |
| 汽水 Luna track | `name` | `artists[].name` | `album.name` | `album.url_cover` 拼接 | `duration` | `label_info.only_vip_download` | `id` |
| 汽水 歌单 | `title‖public_title` | `owner.nickname`(作者) | — | `url_cover` 拼接 | — | — | `id` |

---

## 5. 坑与降级清单（按优先级）

### 5.1 酷狗

| # | 坑 | 现象 | 处理 |
| --- | --- | --- | --- |
| 1 | WAF 拦 `mobiles/api/v3/user/playlist`、`rcmd/*`、`home/rcmd` | HTTP 200 + body `Access Deny !!!`（15 B） | 先判 body 是否 `Access Deny`，是则走替代路（歌单用 m 站） |
| 2 | `uid=0` 或不存在的 uid 会**回退成全站热门**（600 个） | 不报错，数据看起来正常 | 只在 `userid` 存在且 ≠`0` 时调用；见 `total==600 && firstId==3900117` 即判定 uid 无效 |
| 3 | m 站歌单详情只给前 10 首 | `total=27` 但 `info=10`，`page` 无效 | 曲目改用 `mobiles/api/v3/special/song` |
| 4 | 取流永远 128 kbps | 传 320hash/quality/bitrate 都没用 | UI 只标「标准音质」；不要承诺 320 |
| 5 | 付费曲 `url=""` + `error="需要付费"` | 前端播不出 | 按 `fee` 提前禁用播放 |
| 6 | 播放 URL 有签名时效 | 几小时后 404 | 按 id 缓存 + 失效重取 |
| 7 | 歌词 404 | `status:404 Not Found` | 检查三条件：`client=pc`、`keyword` 非空、`hash` 用 `FileHash` |
| 8 | LRC 带 BOM | 首行解析失败 | `TrimStart('\uFEFF')` |
| 9 | `mobilecdn.kugou.com` TLS 错 | `ERR_TLS_CERT_ALTNAME_INVALID` | 不用这个域名 |
| 10 | `m.kugou.com` 未定义路径 | `No Action Found!`（16 B） | 只调已知路由 |

### 5.2 汽水

| # | 坑 | 现象 | 处理 |
| --- | --- | --- | --- |
| 1 | `video_model_info` / `video_model` **两层 JSON 字符串** | 直接取字段得到字符串 | 解析两次；每层都 try/catch |
| 2 | 音质档位顺序不固定 | 按下标取会拿到 medium | 按 `video_meta.quality` 选 |
| 3 | `err_no=28001008` | token 过期 | 重取 client_token 重试一次 |
| 4 | `err_no=28001007` | `scene_mode_id` 为空 | 推荐必须传场景 id（如 `48`） |
| 5 | `err_no=28001035` | 车机平台读私有歌单 | 改用 `/luna/playlist/detail`（带 cookie） |
| 6 | `1000006 ERR_REQUEST_FORBIDDEN` | `/luna/playlist/detail` 漏 `aid=386088` | 补 aid |
| 7 | `1000016` | 无登录 cookie 调 `/luna/pc/*` | 提示登录 |
| 8 | `1000005 ERR_RESOURCE_NOT_FOUND` | 私有歌单无 cookie | 带 cookie 或隐藏 |
| 9 | `count=100` 只回 40 条 | 以为拿全了 | 按 `next_cursor` 循环到 `has_more=false` |
| 10 | 封面 400 | 直接 `urls[0]+uri` | 必须拼 `~<prefix>-image.webp` |
| 11 | `4031 版本过低` | passport 缺参数 | 补 §3.9.2 全套参数 |
| 12 | 扫码 `2046` / `7` | 二次验证 / 频繁 | 提示用户 / 退避 |
| 13 | 歌词缺失 | `lyric_info` 空 | 显示「暂无歌词」 |
| 14 | `video_list` 为空 | 纯 VIP 曲 | 回退 `player_info.preview`，再不行标不可播 |

### 5.3 本地播放代理（两平台通用，C# 必做）

上游 CDN 对汽水**不校验** Referer，但酷狗 `m.kugou.com` 的 mp3 建议带；而 WPF/WinForms 的播放器无法给请求加 header。Electron 版用 `HttpListener`/Node 做代理（`server.mjs:289-337`）：

```text
GET http://127.0.0.1:<port>/api/stream?src=kg|qs&id=<id>
上游头：
  qq → Referer: https://y.qq.com/
  kg → Referer: https://m.kugou.com/   UA: <UA_WEB>
  qs → Referer: https://www.douyin.com/ UA: LunaOpenSDK/1.0.10
透传：Range, content-type, content-length, content-range, accept-ranges, etag
响应头：Cache-Control: no-store
```

- **必须透传 `Range`**，否则拖动进度条失效。
- 地址失效（404）时清缓存并返回 `404 + reason`，前端提示重试。

---

## 6. 实测记录（2026-11-14）

| 接口 | 结果 |
| --- | --- |
| `songsearch/song_search_v2`（晴天） | 200，6 206 B，`total` 数百 |
| `song_search_v2&pagesize=5&page=1|2` | 200，page1 发如雪 / page2 夜曲 → 分页有效 |
| `m.kugou.com/app/i/getSongInfo.php`（免费曲） | 200，2 775 B，128k mp3，`timeLength=195` |
| 同上（付费曲《孤勇者》） | `url=""`、`error="需要付费"` |
| 同上（320hash / bitrate / quality / from=mkugou 5 变体） | 全部仍 128k |
| `krcs.kugou.com/search`（client=pc） | 200，候选 1 条，`score=60` |
| `krcs.kugou.com/search`（client=mobi 或 keyword 空） | 业务 `status=404 Not Found` |
| `lyrics.kugou.com/download?fmt=lrc` | 200，base64 → 2 944 B LRC（带 BOM） |
| `lyrics.kugou.com/download?fmt=krc` | 200，base64 → 4 798 B 二进制 `krc18`（未解密） |
| `m.kugou.com/plist/index/0?json=true` | 200，176 857 B，30 条/页，`total=600`（全站热门） |
| 同上 `page=2` | 200，182 883 B，`firstId` 变化 → 分页有效 |
| `m.kugou.com/plist/index/1794494106?json=true`（真实 uid） | 200，289 B，`total=0 info=[]` → 按 uid 过滤 |
| `m.kugou.com/plist/index/1234567890`（不存在 uid） | 与 `uid=0` 完全一致 → 回退热门 |
| `m.kugou.com/plist/list/3900117?json=true` | 200，`total=27` 但只 `info[10]`；`page=2` 无效 |
| `mobiles/.../special/song?specialid=3900117&pagesize=30` | 200，40 622 B，**27 条全量** |
| 同上 `page=2&pagesize=10` | 200，第 11–20 首 |
| `mobiles/.../rank/song?rankid=8888` | 200，`total=500` |
| `mobiles/.../special/info` / `rank/info` / `album/song` / `search/song` | 200 可用 |
| `mobiles/.../user/playlist`、`rcmd/*`、`home/rcmd` | `Access Deny !!!` |
| `m.kugou.com/?json=true` | 200，380 630 B，`data[10]` 推荐 |
| `m.kugou.com/fav/*`、`song/fav`、`user/index` | `No Action Found!` |
| 汽水 `client/token/get/` | 200，`client_token` 22 字符 |
| 汽水 `/search/`（晴天） | 200，`tracks` 组 20 条，`next_cursor=20` |
| 汽水 `/media/mget/`（3 id） | 200，只回 2 条（按 media_id 匹配） |
| 汽水播放 `video_list` 全档 GET | 206 `audio/mp4` / `video/mp4`，magic `ftypM4A`，无需解密 |
| 汽水 `/feed/song-tab/`（scene 48 / 33） | 200，各 6 条 |
| 汽水 `/feed/mode/` | 200，44 个场景，名称字段 `text` |
| 汽水 `/luna/pc/me/playlist`（无 cookie） | 200，`1000016 登录状态已失效` |
| 汽水 `/luna/playlist/detail?aid=386088`（公开歌单） | 200，**355 条全量**；`count=20` 分页有效 |
| 汽水同上（我喜欢的音乐，无 cookie） | 200，`1000005 ERR_RESOURCE_NOT_FOUND` |
| 汽水 `/passport/web/get_qrcode/`（全参数无 a_bogus） | 200，token + 18 738 字符 PNG |
| 汽水同上（参数不全） | 200，`error_code 4031 版本过低` |
| 汽水 `/passport/web/check_qrconnect/`（无 a_bogus） | 200，`status:"new"` |
| 汽水封面三变体 | 只有 `~tplv-xxx-image.webp` → 200 `image/webp` |

---

## 7. 与 Electron 版的实现差异（C# 迁移注意）

| 能力 | Electron 版 | C# 建议 |
| --- | --- | --- |
| 酷狗歌单曲目 | 隐藏窗口抓 `mixsong` 链接 | 直接 `mobiles/api/v3/special/song`（免窗口） |
| 酷狗歌单列表 | 隐藏窗口导航 m 站 | `HttpClient` 带 cookie 直接 GET m 站（未实测登录态，先做探测再兜底窗口） |
| 酷狗登录 | BrowserWindow 轮询 cookie | WebView2 轮询 `CoreWebView2.CookieManager`，或手动粘贴 |
| 汽水扫码 | 隐藏窗口跑 `bdms.js` 生成 a_bogus | **纯 HTTP 直连 passport**（§3.9），无需 bdms |
| 汽水歌单曲目 | 未实现（要 bdms） | `/luna/playlist/detail?aid=386088`（§3.6.2） |
| 汽水歌词 | 未实现 | `display_info.lyric_info`（§3.5） |
| 两平台歌词 | 只有网易云 | 都可实现 |

---

*文档结束。所有 URL / 参数 / 字段路径均以 2026-11-14 实测为准；标注「未实测」的条目（酷狗登录态歌单、汽水私有歌单曲目、扫码确认闭环）需要真账号再验证一次。*
