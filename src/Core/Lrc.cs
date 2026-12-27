// LRC 解析：时间标签 / 多标签行 / offset / 制作人信息过滤 / 纯文本均分 / 纯音乐判定 / 翻译合并。
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace MVPlayerNative.Core
{
    public static class Lrc
    {
        // 网易云会在时间标签后带序号后缀（如 [00:12.34-1]），不认会让整行被当成无时间戳正文。
        private static readonly Regex TimeRx =
            new Regex(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?(?:-\d+)?\]", RegexOptions.Compiled);

        private static readonly Regex OffsetRx =
            new Regex(@"\[offset\s*:\s*([+-]?\d+)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // 元信息行：[ti:歌名][ar:歌手][al:专辑][by:制作][offset:0][length:03:20]——不是歌词正文
        private static readonly Regex MetaLineRx =
            new Regex(@"^\s*\[(?:ti|ar|al|by|offset|length|re|ve|au|kana)\s*:[^\]]*\]\s*$",
                RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // 版权/制作信息行：形如「作词 : 周杰伦」「录音助理 : 刘勇志」——标签里含下列词就整行丢弃
        private static readonly Regex CreditLabelRx =
            new Regex(@"^\s*([^:：]{1,16})\s*[:：]", RegexOptions.Compiled);

        // 没写冒号的署名行：「作词 周杰伦」「作曲 某某」。这里只收多字词——
        // 单字「词/曲/鼓」必须带冒号才算署名，否则「曲终人散」「鼓浪屿」这种正常歌词会被误杀。
        private static readonly Regex CreditBareRx =
            new Regex(@"^\s*(作词|作曲|编曲|制作人|制作|出品人|出品|监制|混音|母带|吉他|贝斯|键盘|和声|合声|弦乐|录音|发行|统筹|策划|配唱|企划|后期|封面|视觉|文案|艺术|演唱|原唱|OP|SP)" +
                      @"(?:师|人|手|棚|室|组|团队|总监|助理|指导)?\s*(?:[:：\-–—]\s*|\s+)\S",
                RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly string[] CreditWords = new[]
        {
            "作词", "作曲", "编曲", "制作人", "制作", "监制", "混音", "母带", "录音", "和声", "合声",
            "配唱", "统筹", "企划", "策划", "发行", "出品人", "出品", "吉他", "贝斯", "鼓", "键盘",
            "弦乐", "小提琴", "大提琴", "演奏", "演唱", "原唱", "翻唱", "原曲", "原词",
            "OP", "SP", "Rap", "设计", "插画", "封面", "视觉", "导演", "后期", "助理",
            "工程", "总监", "宣发", "人声", "指导", "校对", "编辑", "监棚", "录音棚",
            "录音室", "工作室", "鸣谢", "感谢", "版权", "推广", "艺统", "词", "曲",
        };

        // 网易云对纯音乐会返回一行「纯音乐，请欣赏」；有的词库只有「暂无歌词」「请欣赏」「♪♪」
        private static readonly Regex PlaceholderRx =
            new Regex(@"^(纯音乐\s*[，,、]?\s*(?:请欣赏|欣赏)?|请欣赏|暂无歌词|无歌词|没有歌词|纯音乐|instrumental|music|♪+|\.{3,}|…+)$",
                RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>占位文本（「纯音乐，请欣赏」「暂无歌词」「♪♪」之类）——不是真歌词，不该拿去显示。</summary>
        public static bool IsPlaceholderText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return true;
            string t = text.Trim();
            if (t.Length > 24) return false;
            return PlaceholderRx.IsMatch(t);
        }

        private static bool IsCreditLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();

            // 1) 冒号标签：「作词 : 周杰伦」「录音助理 ：刘勇志」
            var m = CreditLabelRx.Match(t);
            if (m.Success)
            {
                string label = m.Groups[1].Value;
                for (int i = 0; i < CreditWords.Length; i++)
                    if (label.IndexOf(CreditWords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            // 2) 没写冒号的署名：「作词 周杰伦」「混音师 李四」
            if (CreditBareRx.IsMatch(t)) return true;

            // 3) 「歌名 - 歌手 (英文名)」式标题行：短、中间是 " - "、没有句子标点
            if (t.Length <= 40)
            {
                int dash = t.IndexOf(" - ", StringComparison.Ordinal);
                if (dash > 0 && dash < t.Length - 3 &&
                    t.IndexOf('，') < 0 && t.IndexOf('。') < 0 &&
                    t.IndexOf('？') < 0 && t.IndexOf('！') < 0 &&
                    t.IndexOf(',') < 0 && t.IndexOf('?') < 0)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 平台把翻译歌词拼成「主歌词\n&lt;&lt;&lt;TRANS&gt;&gt;&gt;\n翻译」返回，这里拆成两段；
        /// 没有分隔符时 trans 为空。
        /// </summary>
        public static void SplitTranslation(string raw, out string main, out string trans)
        {
            main = raw ?? "";
            trans = "";
            if (main.Length == 0) return;
            const string sep = "<<<TRANS>>>";
            int at = main.IndexOf(sep, StringComparison.Ordinal);
            if (at < 0) return;
            trans = main.Substring(at + sep.Length).Trim();
            main = main.Substring(0, at);
        }

        public static List<LyricLine> Parse(string lrc)
        {
            return Parse(lrc, 0);
        }

        /// <summary>解析 LRC 文本；durHint 是歌曲总时长（秒），只有整首纯文本时才用来均分时间轴。</summary>
        public static List<LyricLine> Parse(string lrc, double durHint)
        {
            bool creditOnly, instrumental;
            return Parse(lrc, durHint, out creditOnly, out instrumental);
        }

        /// <summary>
        /// 解析 LRC 文本。
        /// creditOnly：过滤前有正文行、过滤后一行不剩——整首只有制作署名/占位文本（按纯音乐处理）。
        /// instrumental：原文里出现过「纯音乐 / 请欣赏 / 暂无歌词」这类占位行。
        /// </summary>
        public static List<LyricLine> Parse(string lrc, double durHint, out bool creditOnly, out bool instrumental)
        {
            creditOnly = false;
            instrumental = false;
            var res = new List<LyricLine>();
            if (string.IsNullOrEmpty(lrc)) return res;

            string main, trans;
            SplitTranslation(lrc, out main, out trans);

            // offset 全局偏移（毫秒，正数表示歌词提前）
            var offMatch = OffsetRx.Match(main);
            double offset = 0;
            if (offMatch.Success)
            {
                double ms;
                if (double.TryParse(offMatch.Groups[1].Value, out ms)) offset = -ms / 1000.0;
            }

            var plain = new List<string>();   // 没有任何时间戳的正文行：整首纯文本时按总时长均分
            int rawCount = 0;                 // 过滤前的带时间戳正文行数（含署名/占位行），用来区分「只有制作信息」

            var rows = main.Replace("\r", "").Split('\n');
            for (int r = 0; r < rows.Length; r++)
            {
                string raw = rows[r];
                if (raw.Trim().Length == 0) continue;   // 空行
                if (MetaLineRx.IsMatch(raw)) continue;  // [ti:] [ar:] 这类元信息

                var ms = TimeRx.Matches(raw);
                string text = TimeRx.Replace(raw, "").Trim();

                if (ms.Count == 0)
                {
                    // 没有时间戳：只可能是纯文本歌词正文（署名行、占位行、元信息都要挡掉）
                    if (text.Length == 0) continue;
                    if (IsPlaceholderText(text)) { instrumental = true; continue; }
                    if (IsCreditLine(text)) continue;
                    plain.Add(text);
                    continue;
                }

                rawCount += ms.Count;
                if (text.Length == 0) continue;
                if (IsPlaceholderText(text)) { instrumental = true; continue; }
                if (IsCreditLine(text)) continue;
                // 纯音乐标记
                if (text.StartsWith("纯音乐", StringComparison.Ordinal) && text.Length <= 8) { instrumental = true; continue; }

                foreach (Match m in ms)
                {
                    int mm = int.Parse(m.Groups[1].Value);
                    int ss = int.Parse(m.Groups[2].Value);
                    double frac = 0;
                    if (m.Groups[3].Success)
                    {
                        var f = m.Groups[3].Value;
                        while (f.Length < 3) f += "0";
                        frac = int.Parse(f.Substring(0, 3)) / 1000.0;
                    }
                    res.Add(new LyricLine { At = Math.Max(0, mm * 60 + ss + frac + offset), Text = text });
                }
            }

            // 6.5 纯文本均分：整份歌词一个时间戳都没有，但有多行正文——按 dur/(n+1) 摊开时间轴。
            // 总时长未知或太短（≤4s）时宁可不显示，也不要让所有行挤在同一秒亮起来。
            if (res.Count == 0 && plain.Count > 0 && durHint > 4)
            {
                double gap = durHint / (plain.Count + 1);
                for (int i = 0; i < plain.Count; i++)
                    res.Add(new LyricLine { At = Math.Max(0, gap * (i + 1) + offset), Text = plain[i] });
            }

            res.Sort((a, b) => a.At.CompareTo(b.At));

            // 去重（同时间同文本）
            var dedup = new List<LyricLine>(res.Count);
            foreach (var l in res)
            {
                if (dedup.Count > 0)
                {
                    var prev = dedup[dedup.Count - 1];
                    if (Math.Abs(prev.At - l.At) < 0.01 && prev.Text == l.Text) continue;
                }
                dedup.Add(l);
            }

            for (int i = 0; i < dedup.Count; i++)
                dedup[i].Dur = (i + 1 < dedup.Count ? dedup[i + 1].At : dedup[i].At + 6) - dedup[i].At;

            // 只有制作信息（作词/作曲/编曲……）算纯音乐，不该当成歌词显示
            creditOnly = rawCount > 0 && dedup.Count == 0;

            if (!string.IsNullOrEmpty(trans) && dedup.Count > 0) MergeTranslation(dedup, trans);
            return dedup;
        }

        /// <summary>把翻译歌词按时间戳合并进主歌词（容差 0.35s）。</summary>
        public static void MergeTranslation(List<LyricLine> main, string transLrc)
        {
            if (main == null || main.Count == 0 || string.IsNullOrEmpty(transLrc)) return;
            var trans = Parse(transLrc);
            if (trans.Count == 0) return;
            int j = 0;
            foreach (var line in main)
            {
                while (j < trans.Count && trans[j].At < line.At - 0.35) j++;
                if (j < trans.Count && Math.Abs(trans[j].At - line.At) <= 0.35)
                    line.Trans = trans[j].Text;
            }
        }

        /// <summary>判断是不是「纯音乐 / 无歌词」文本（网易云对纯音乐会返回一行 "纯音乐，请欣赏"）。</summary>
        public static bool IsInstrumentalNote(string lrc)
        {
            if (string.IsNullOrEmpty(lrc)) return false;
            string main, trans;
            SplitTranslation(lrc, out main, out trans);
            var t = TimeRx.Replace(main, "").Trim();
            return t.IndexOf("纯音乐", StringComparison.Ordinal) >= 0 && t.Length < 30;
        }

        /// <summary>当前应高亮的行号（没有则 -1）。</summary>
        public static int ActiveIndex(List<LyricLine> lines, double pos)
        {
            if (lines == null || lines.Count == 0) return -1;
            int idx = -1;
            // 二分：找到 at <= pos 的最后一行
            int lo = 0, hi = lines.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (lines[mid].At <= pos + 0.08) { idx = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return idx;
        }
    }
}
