using System;
using System.IO;
using Microsoft.Win32;

namespace MVPlayerNative.UI
{
    /// <summary>
    /// WebView2 Runtime 探测。
    /// Win11 自带；Win10 多数随 Edge 安装。有它才能内嵌官方登录页（P1 方案），
    /// 没有就回退「外部浏览器 + 粘贴 Cookie」。
    /// </summary>
    public static class WebView2Probe
    {
        // Evergreen Runtime 的注册表项（64/32 位两处都查）
        private const string KeyWow = @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        private const string Key64 = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";

        /// <summary>返回已安装的 Runtime 版本号；没装返回空串。</summary>
        public static string GetRuntimeVersion()
        {
            string v = ReadValue(KeyWow);
            if (string.IsNullOrEmpty(v)) v = ReadValue(Key64);
            if (string.IsNullOrEmpty(v))
            {
                // 兜底：EdgeWebView 安装目录
                try
                {
                    string p = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                               + @"\Microsoft\EdgeWebView\Application";
                    if (Directory.Exists(p))
                    {
                        var dirs = Directory.GetDirectories(p);
                        if (dirs.Length > 0) v = Path.GetFileName(dirs[0]);
                    }
                }
                catch { }
            }
            return v ?? "";
        }

        public static bool IsAvailable { get { return !string.IsNullOrEmpty(GetRuntimeVersion()); } }

        private static string ReadValue(string key)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(key))
                {
                    if (k == null) return "";
                    object v = k.GetValue("pv");
                    return v == null ? "" : v.ToString();
                }
            }
            catch { return ""; }
        }
    }
}
