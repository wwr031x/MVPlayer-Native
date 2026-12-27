// 把插件的 ISourcePlugin 接进 Aggregator 的 IPlatform 体系。
// 这样「万物皆插件」对数据源也成立：第三方平台只要实现 ISourcePlugin，
// 注册后就能出现在搜索里、能被选为播放源。
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MVPlayerNative.Core;

namespace MVPlayerNative.Platforms
{
    /// <summary>适配器：ISourcePlugin → IPlatform。</summary>
    public sealed class PluginSourceAdapter : IPlatform
    {
        private readonly ISourcePlugin _p;
        private readonly string _src;

        public PluginSourceAdapter(ISourcePlugin plugin)
        {
            _p = plugin;
            _src = plugin.SourceId;
        }

        public string Src { get { return _src; } }

        public Task<List<Song>> SearchAsync(string keyword, int limit, CancellationToken ct)
        {
            // 插件搜索是同步的，放到线程池跑，避免阻塞 UI 线程
            return Task.Run(delegate
            {
                try
                {
                    var r = _p.Search(keyword, limit);
                    if (r == null) return new List<Song>();
                    // 插件可能忘了填 Source，这里补上，否则播放时找不到源
                    for (int i = 0; i < r.Count; i++)
                        if (r[i] != null && string.IsNullOrEmpty(r[i].Source)) r[i].Source = _src;
                    return r;
                }
                catch (Exception ex)
                {
                    MVPlayerNative.Core.Log.Warn("[plugin-src] " + _src + " 搜索失败：" + ex.Message);
                    return new List<Song>();
                }
            }, ct);
        }

        public Task<bool> ResolvePlayUrlAsync(Song song, CancellationToken ct)
        {
            return Task.Run(delegate
            {
                try
                {
                    string url = _p.ResolveStreamUrl(song);
                    if (string.IsNullOrEmpty(url)) return false;
                    song.StreamUrl = url;
                    return true;
                }
                catch (Exception ex)
                {
                    MVPlayerNative.Core.Log.Warn("[plugin-src] " + _src + " 解析地址失败：" + ex.Message);
                    return false;
                }
            }, ct);
        }

        // 下面这些能力内置平台有、插件源暂时没有，返回空即可
        public Task<List<Playlist>> GetMyPlaylistsAsync(CancellationToken ct)
        {
            return Task.FromResult(new List<Playlist>());
        }

        public Task<List<Song>> GetTracksAsync(Playlist pl, CancellationToken ct)
        {
            return Task.FromResult(new List<Song>());
        }

        public Task<string> GetLyricAsync(Song song, CancellationToken ct)
        {
            return Task.FromResult("");
        }

        public Account GetAccount()
        {
            return null;
        }
    }

    /// <summary>
    /// 插件数据源注册表。给 Theme.SourceLabel/SourceColor 查名字和颜色用。
    /// </summary>
    public static class PluginSourceRegistry
    {
        private static readonly Dictionary<string, ISourcePlugin> _map =
            new Dictionary<string, ISourcePlugin>();

        public static ISourcePlugin Find(string src)
        {
            if (string.IsNullOrEmpty(src)) return null;
            ISourcePlugin p;
            if (_map.TryGetValue(src, out p)) return p;
            return null;
        }

        public static void Register(ISourcePlugin p)
        {
            if (p == null || string.IsNullOrEmpty(p.SourceId)) return;
            _map[p.SourceId] = p;
        }

        public static void Clear() { _map.Clear(); }

        /// <summary>把所有插件源挂到聚合器上，并把它们的 id 加进可搜索列表。</summary>
        public static int AttachAll(Aggregator agg)
        {
            int n = 0;
            var list = MVPlayerNative.Core.PluginManager.OfType<ISourcePlugin>();
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                try
                {
                    string id = p.SourceId;
                    if (string.IsNullOrEmpty(id)) continue;
                    Register(p);
                    Src.AddExternal(id);
                    if (agg != null) agg.Register(new PluginSourceAdapter(p));
                    MVPlayerNative.Core.Log.Info("[plugin-src] 已接入数据源 " + id + "（" + p.SourceName + "）");
                    n++;
                }
                catch (Exception ex)
                {
                    MVPlayerNative.Core.Log.Warn("[plugin-src] 接入失败：" + ex.Message);
                }
            }
            return n;
        }
    }
}
