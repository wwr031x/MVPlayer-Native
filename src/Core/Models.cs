// 数据模型：跨平台统一的歌曲 / 歌单 / 歌词 / 账号结构。
// 对齐 Electron 版 server/model.mjs 的 Song 结构：
//   { source, id, mediaMid?, name, artists[], album, picUrl, duration(ms), fee }
using System;
using System.Collections.Generic;

namespace MVPlayerNative.Core
{
    /// <summary>音乐来源。</summary>
    public static class Src
    {
        public const string NetEase = "ne";
        public const string QQ      = "qq";
        public const string Kugou   = "kg";
        public const string Qishui  = "qs";
        public const string Local   = "local";   // 本机文件（不参与在线搜索/登录，Id 存绝对路径）
        public const string All     = "all";

        // 内置四个平台 + 插件注册的源。
        // 用 List 而不是 readonly 数组：插件可以在启动后往搜索列表里追加自己的源。
        private static readonly List<string> _searchable = new List<string> { NetEase, QQ, Kugou, Qishui };

        public static string[] Searchable { get { return _searchable.ToArray(); } }

        /// <summary>插件注册新数据源时调用。</summary>
        public static void AddExternal(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (_searchable.Contains(id)) return;
            _searchable.Add(id);
        }
    }

    /// <summary>一首歌（跨平台统一结构）。</summary>
    public sealed class Song
    {
        public string Source = Src.NetEase;
        /// <summary>平台内歌曲 ID；网易云是数字 id，QQ 是 songmid，酷狗是 hash，汽水是数字/字符串 id。</summary>
        public string Id = "";
        /// <summary>QQ 播放要 media_mid；酷狗要 album_id。</summary>
        public string MediaMid = "";
        public string AlbumId = "";

        public string Name = "";
        public List<string> Artists = new List<string>();
        public string Album = "";
        public string PicUrl = "";
        public int DurationMs;
        /// <summary>付费标记：1/4/8 之类的平台原值，非 0 表示 VIP/付费。</summary>
        public int Fee;
        /// <summary>聚合搜索时同一首歌在多平台的来源（去重），供搜索面板画多平台徽标。</summary>
        public System.Collections.Generic.List<string> AllSources;

        // ---- 播放期异步填充（不参与相等判断） ----
        public System.Drawing.Image CoverImage;
        /// <summary>列表缩略图（36×36）缓存。从 CoverImage 缩一次就留着 ——
        /// 每帧从 640×640 的大图 bicubic 缩到 36×36 单张要 5~10ms，一屏 8 行就是 80ms。</summary>
        public System.Drawing.Image ThumbSmall;
        public string StreamUrl = "";
        /// <summary>拉流时该带的 Referer / Cookie（下发给本地代理）。</summary>
        public string Referer = "";
        public string Cookie = "";
        /// <summary>歌词（合并翻译后的 LRC 原文）。</summary>
        public string LyricText = "";
        /// <summary>平台给出的音质标签，比如 "320k" / "flac"。</summary>
        public string Quality = "";
        /// <summary>宿主希望插件优先试的音质档：auto / standard / higher / lossless。仅内存态，不入库。</summary>
        public string WantedLevel = "";

        public string ArtistText
        {
            get
            {
                if (Artists == null || Artists.Count == 0) return "未知歌手";
                return string.Join(" / ", Artists.ToArray());
            }
        }

        public bool IsVip { get { return Fee != 0; } }

        public string Key { get { return Source + ":" + Id + ":" + (MediaMid ?? ""); } }

        public override string ToString() { return Name + " — " + ArtistText; }
    }

    /// <summary>歌单（我的歌单 / 每日推荐 / 搜索结果合集）。</summary>
    public sealed class Playlist
    {
        public string Source = Src.NetEase;
        public string Id = "";
        public string Name = "";
        public string PicUrl = "";
        public int TrackCount;
        public string Creator = "";
        /// <summary>kind: daily 每日推荐 / mine 我的歌单 / search 搜索 / fav 喜欢</summary>
        public string Kind = "mine";
        public string Sub = "";
        /// <summary>平台私有的附加标记：QQ 用 "liked" 标记「我喜欢」这种虚拟歌单</summary>
        public string Meta = "";
        /// <summary>已经拿到的曲目（每日推荐这类没有歌单 id 的内容直接挂在这里）。</summary>
        public List<Song> Preloaded = null;

        public System.Drawing.Image CoverImage;

        /// <summary>歌单搜索结果跨平台合并后的来源列表（同一歌单名+作者在多个平台都有时用于画徽标组）。</summary>
        public System.Collections.Generic.List<string> AllSources;

        public override string ToString() { return Name; }
    }

    /// <summary>一行歌词。</summary>
    public sealed class LyricLine
    {
        public double At;      // 秒
        public double Dur;     // 秒（到下一行为止）
        public string Text = "";
        public string Trans = "";

        public double End { get { return At + (Dur > 0 ? Dur : 6); } }
    }

    /// <summary>账号状态。</summary>
    public sealed class Account
    {
        public string Source = Src.NetEase;
        public bool Logged;
        public string Uid = "";
        public string Name = "";
        public string Avatar = "";
        public string Note = "";
        public System.Drawing.Image AvatarImage;
        /// <summary>平台凭证：cookie 串或 token。</summary>
        public string Cookie = "";

        public Account Clone()
        {
            return (Account)MemberwiseClone();
        }
    }

    /// <summary>播放模式。</summary>
    public enum PlayMode
    {
        List = 0,       // 列表循环
        Single = 1,     // 单曲循环
        Shuffle = 2,    // 随机播放
        Sequential = 3, // 顺序播放（播到末尾停止）
    }
}
