// 自定义快捷键的序列化、解析、校验与显示。
// 存储格式采用稳定的英文键名（如 Ctrl+Alt+Left），界面显示时换成更紧凑的符号。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;

namespace MVPlayerNative.Core
{
    internal static class HotkeySpec
    {
        public const string DefaultPrev = "Ctrl+Alt+Left";
        public const string DefaultNext = "Ctrl+Alt+Right";
        public const string DefaultPlay = "Ctrl+Alt+P";

        public const uint MOD_ALT = 0x1;
        public const uint MOD_CONTROL = 0x2;
        public const uint MOD_SHIFT = 0x4;
        public const uint MOD_WIN = 0x8;
        public const uint MOD_NOREPEAT = 0x4000;

        private static readonly KeysConverter Conv = new KeysConverter();

        private static string KeyToString(Keys key)
        {
            try
            {
                string s = Conv.ConvertToString(null, CultureInfo.InvariantCulture, key);
                return string.IsNullOrEmpty(s) ? "" : s.Trim();
            }
            catch { return ""; }
        }

        private static bool TryParseKey(string token, out Keys key)
        {
            key = Keys.None;
            if (string.IsNullOrEmpty(token)) return false;
            try
            {
                object o = Conv.ConvertFrom(null, CultureInfo.InvariantCulture, token.Trim());
                if (!(o is Keys)) return false;
                key = (Keys)o;
                return (key & Keys.KeyCode) != Keys.None;
            }
            catch { return false; }
        }

        private static bool IsModifierKey(Keys key)
        {
            Keys k = key & Keys.KeyCode;
            return k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu ||
                   k == Keys.LWin || k == Keys.RWin || k == Keys.None;
        }

        private static string FormatMods(uint mods)
        {
            var parts = new List<string>();
            if ((mods & MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((mods & MOD_ALT) != 0) parts.Add("Alt");
            if ((mods & MOD_SHIFT) != 0) parts.Add("Shift");
            if ((mods & MOD_WIN) != 0) parts.Add("Win");
            return string.Join("+", parts.ToArray());
        }

        private static bool TryParseCore(string spec, out uint mods, out Keys key)
        {
            mods = 0;
            key = Keys.None;
            if (string.IsNullOrEmpty(spec)) return false;
            string[] raw = spec.Split('+');
            var tokens = new List<string>();
            for (int i = 0; i < raw.Length; i++)
            {
                string t = raw[i] == null ? "" : raw[i].Trim();
                if (t.Length > 0) tokens.Add(t);
            }
            if (tokens.Count == 0) return false;

            for (int i = 0; i < tokens.Count - 1; i++)
            {
                string t = tokens[i].ToLowerInvariant();
                if (t == "ctrl" || t == "control" || t == "ctl") mods |= MOD_CONTROL;
                else if (t == "alt" || t == "option") mods |= MOD_ALT;
                else if (t == "shift") mods |= MOD_SHIFT;
                else if (t == "win" || t == "windows" || t == "super" || t == "meta") mods |= MOD_WIN;
                else return false;
            }

            string last = tokens[tokens.Count - 1];
            if (!TryParseKey(last, out key)) return false;
            if (IsModifierKey(key)) return false;
            return true;
        }

        public static bool TryParse(string spec, out uint modifiers, out uint vk)
        {
            modifiers = 0;
            vk = 0;
            uint m; Keys key;
            if (!TryParseCore(spec, out m, out key)) return false;
            modifiers = m;
            vk = (uint)(key & Keys.KeyCode);
            return vk != 0;
        }

        public static string Normalize(string spec, string fallback)
        {
            if (spec == null) return fallback ?? "";
            if (spec.Trim().Length == 0) return "";
            uint m; Keys key;
            if (!TryParseCore(spec, out m, out key)) return fallback ?? "";
            string keyName = KeyToString(key);
            if (keyName.Length == 0) return fallback ?? "";
            string mods = FormatMods(m);
            return mods.Length == 0 ? keyName : mods + "+" + keyName;
        }

        public static string FromKeyData(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.None || IsModifierKey(key)) return null;
            uint mods = 0;
            if ((keyData & Keys.Control) != 0) mods |= MOD_CONTROL;
            if ((keyData & Keys.Alt) != 0) mods |= MOD_ALT;
            if ((keyData & Keys.Shift) != 0) mods |= MOD_SHIFT;
            // WinForms 的 Keys 不包含 Win 键修饰位，录制时 Win 组合键不会进入 ProcessCmdKey。
            string keyName = KeyToString(key);
            if (keyName.Length == 0) return null;
            string modsText = FormatMods(mods);
            return modsText.Length == 0 ? keyName : modsText + "+" + keyName;
        }

        public static bool Validate(string spec, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(spec) || spec.Trim().Length == 0)
            {
                error = "请先按下一个组合键";
                return false;
            }
            uint mods; Keys key;
            if (!TryParseCore(spec, out mods, out key))
            {
                error = "无法识别这个按键";
                return false;
            }
            uint vk = (uint)(key & Keys.KeyCode);

            if (vk >= 0xB0 && vk <= 0xB3)
            {
                error = "媒体键请用上方「全局媒体键」开关控制";
                return false;
            }
            if (vk == 0xB4 || vk == 0xB5) // 浏览器主页 / 启动媒体选择
            {
                error = "这个按键不适合作为切歌快捷键";
                return false;
            }

            if (mods == 0)
            {
                bool isFunc = vk >= 0x70 && vk <= 0x87; // F1-F24
                if (!isFunc)
                {
                    error = "请搭配 Ctrl / Alt / Shift，或使用 F1–F12";
                    return false;
                }
                if (key == Keys.F11)
                {
                    error = "F11 已用于全屏切换";
                    return false;
                }
            }
            if (mods == MOD_CONTROL && vk == (uint)(Keys.I & Keys.KeyCode))
            {
                error = "Ctrl+I 已用于无限播放切换";
                return false;
            }
            if (mods == MOD_ALT && key == Keys.F4)
            {
                error = "Alt+F4 已用于关闭窗口";
                return false;
            }
            return true;
        }

        public static bool Matches(string spec, Keys keyData)
        {
            uint mods, vk;
            if (!TryParse(spec, out mods, out vk)) return false;
            Keys keyCode = keyData & Keys.KeyCode;
            if ((uint)keyCode != vk) return false;
            uint modsNow = 0;
            if ((keyData & Keys.Control) != 0) modsNow |= MOD_CONTROL;
            if ((keyData & Keys.Alt) != 0) modsNow |= MOD_ALT;
            if ((keyData & Keys.Shift) != 0) modsNow |= MOD_SHIFT;
            return modsNow == mods;
        }

        private static string FriendlyKey(Keys key)
        {
            switch (key)
            {
                case Keys.Left: return "←";
                case Keys.Right: return "→";
                case Keys.Up: return "↑";
                case Keys.Down: return "↓";
                case Keys.PageUp: return "PgUp";
                case Keys.PageDown: return "PgDn";
                case Keys.Back: return "Backspace";
                case Keys.Return: return "Enter";
                case Keys.Space: return "Space";
                case Keys.Capital: return "CapsLock";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
                case Keys.OemPipe: return "\\";
                case Keys.OemOpenBrackets: return "[";
                case Keys.OemCloseBrackets: return "]";
                case Keys.OemSemicolon: return ";";
                case Keys.OemQuotes: return "'";
                case Keys.Oemtilde: return "`";
            }
            // KeysConverter 的显示名里可能带空格，如 "Page Up"
            string s = KeyToString(key);
            return s;
        }

        public static string Display(string spec)
        {
            if (string.IsNullOrEmpty(spec) || spec.Trim().Length == 0) return "未设置";
            uint mods; Keys key;
            if (!TryParseCore(spec, out mods, out key)) return "未设置";
            string modsText = FormatMods(mods);
            string keyText = FriendlyKey(key);
            if (keyText.Length == 0) keyText = "?";
            return modsText.Length == 0 ? keyText : modsText + "+" + keyText;
        }
    }
}