// ---------------------------------------------------------------
// 官方插件 · 工具命令
//
// 提供一组快捷键命令，不占界面空间。命令也会出现在插件页的「命令」列表里，
// 可以直接点着用，不需要记快捷键。
//
// 快捷键格式："Ctrl+Alt+X"，宿主只认 Ctrl / Alt / Shift + 一个主键。
// ---------------------------------------------------------------
using System;
using System.Diagnostics;
using System.Windows.Forms;
using MVPlayerNative.Core;

namespace OfficialTools
{
    [MVPlugin("official-tools", "官方工具")]
    public sealed class OfficialToolsPlugin : MVPluginBase, ICommandPlugin
    {
        private static readonly string[] Ids = { "mute", "copy-title", "open-dir", "vol-up", "vol-down" };
        private static readonly string[] Names = { "静音 / 取消静音", "复制当前歌名", "打开插件目录", "音量 +", "音量 -" };
        private static readonly string[] Keys2 = { "Ctrl+Alt+M", "Ctrl+Alt+C", "Ctrl+Alt+O", "Ctrl+Alt+Up", "Ctrl+Alt+Down" };
        private static float _lastVol = 0.7f;

        public override void Load(IPluginHost host)
        {
            base.Load(host);
            Host.Log("[official-tools] 命令已注册：" + string.Join("、", Names));
        }

        public string[] CommandIds { get { return Ids; } }
        public string[] CommandNames { get { return Names; } }
        public string[] CommandKeys { get { return Keys2; } }

        public void Execute(string id)
        {
            if (id == "mute")
            {
                if (Host.Volume > 0.001f)
                {
                    _lastVol = Host.Volume;
                    Host.SetVolume(0f);
                    Host.Toast("已静音");
                }
                else
                {
                    Host.SetVolume(_lastVol > 0.001f ? _lastVol : 0.7f);
                    Host.Toast("取消静音");
                }
            }
            else if (id == "copy-title")
            {
                var s = Host.NowPlaying;
                if (s == null) { Host.Toast("当前没有播放"); return; }
                string text = string.IsNullOrEmpty(s.ArtistText) ? s.Name : (s.Name + " - " + s.ArtistText);
                try
                {
                    Clipboard.SetText(text);
                    Host.Toast("已复制：" + text);
                }
                catch (Exception ex) { Host.Toast("复制失败：" + ex.Message); }
            }
            else if (id == "open-dir")
            {
                try { Process.Start("explorer.exe", PluginManager.RootDir); }
                catch (Exception ex) { Host.Toast("打不开：" + ex.Message); }
            }
            else if (id == "vol-up")
            {
                Host.SetVolume(Host.Volume + 0.05f);
                Host.Toast("音量 " + (int)Math.Round(Host.Volume * 100) + "%");
            }
            else if (id == "vol-down")
            {
                Host.SetVolume(Host.Volume - 0.05f);
                Host.Toast("音量 " + (int)Math.Round(Host.Volume * 100) + "%");
            }
        }
    }
}
