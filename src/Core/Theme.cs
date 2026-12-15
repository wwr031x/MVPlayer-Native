using System;
// 主题：从 Electron 版 style.css 的 :root 变量抄来的色板与度量。
// 所有 UI 绘制统一从这里取色，避免散落的魔数。
using System.Drawing;

namespace MVPlayerNative.Core
{
    public static class Theme
    {
        // ---- 底色（对齐 Mineradio：#08090B 底 / #0E1014 面板） ----
        public static Color BgDeep   = Color.FromArgb(5, 6, 8);
        public static Color Bg       = Color.FromArgb(8, 9, 11);      // #08090B

        /// <summary>
        /// 把可能带 alpha 的表面色与不透明底色混合，得到可直接赋给 Form.BackColor 的不透明色。
        /// WinForms 窗体不支持半透明 BackColor（圣诞主题 SurfaceElevated 的 alpha=244 会抛
        /// “控件不支持透明的背景色”），弹窗前统一走这里。
        /// </summary>
        public static Color OpaqueOnBg(Color c)
        {
            if (c.A >= 255) return c;
            int a = c.A;
            int r = (c.R * a + Bg.R * (255 - a)) / 255;
            int g = (c.G * a + Bg.G * (255 - a)) / 255;
            int b = (c.B * a + Bg.B * (255 - a)) / 255;
            return Color.FromArgb(255, r, g, b);
        }
        public static Color BgLift   = Color.FromArgb(14, 16, 20);    // #0E1014
        public static Color Glass    = Color.FromArgb(132, 16, 18, 24);
        public static Color GlassHard= Color.FromArgb(232, 14, 16, 20);
        public static Color Card     = Color.FromArgb(20, 23, 29);
        public static Color CardHi   = Color.FromArgb(31, 35, 43);
        public static Color Line     = Color.FromArgb(28, 255, 255, 255);
        public static Color LineSoft = Color.FromArgb(14, 255, 255, 255);

        // ---- 文字（Mineradio 是白 + 灰阶） ----
        public static Color Text      = Color.FromArgb(255, 255, 255);
        public static Color TextSoft  = Color.FromArgb(196, 202, 214);
        public static Color TextSub   = Color.FromArgb(152, 160, 176);  // 副标题/时间/辅助说明：比 Dim 亮一档，保证在模糊封面上可读
        public static Color TextDim   = Color.FromArgb(126, 133, 148);
        public static Color TextFaint = Color.FromArgb(88, 94, 106);    // 原 74 对比度偏低，提亮到 88（仅用于最次要的装饰性文字）

        // ---- 强调色（Mineradio: --home-accent #00f5d4，点缀香槟金 #f4d28a） ----
        /// <summary>主题插件给的强调色（静态基准）。Accent 会优先返回动态取色。</summary>
        public static Color Accent      = Color.FromArgb(0, 245, 212);
        private static Color _accentLive = Color.Empty;

        /// <summary>
        /// 当前实际使用的强调色。宿主每帧把「跟着封面的取色」写进来，
        /// 这样所有读 Theme.Accent 的地方（77 处）自动跟随，不用一处处改成动态取色。
        /// </summary>
        public static Color AccentNow
        {
            get
            {
                // 圣诞限定皮肤激活时，强调色固定为圣诞红，不被“随封面取色”覆盖
                if (_holiday) return HolidayAccent;
                return _accentLive.IsEmpty ? Accent : _accentLive;
            }
        }

        /// <summary>写入动态强调色（传 Color.Empty 表示回退到静态 Accent）。</summary>
        public static void SetAccentLive(Color c)
        {
            _accentLive = c;
        }

        // ---- 圣诞限定皮肤（仅 2026-12-25 当天，或关于页连点强制预览时开启）----
        private static bool _holiday;
        public static Color HolidayAccent = Color.FromArgb(224, 70, 60);   // 圣诞红
        private static Color _bakAccent, _bakAccentDeep, _bakAccentGlow;
        private static Color _bakGold, _bakOnAccent, _bakLyricGlow;
        private static bool _holidayBak;

        /// <summary>开启/关闭红金圣诞皮肤；关闭时恢复进入前的配色。</summary>
        public static void SetHoliday(bool on)
        {
            if (on == _holiday) return;
            if (on)
            {
                if (!_holidayBak)
                {
                    _bakAccent = Accent;
                    _bakAccentDeep = AccentDeep;
                    _bakAccentGlow = AccentGlow;
                    _bakGold = Gold;
                    _bakOnAccent = OnAccent;
                    _bakLyricGlow = LyricGlow;
                    _holidayBak = true;
                }
                _holiday = true;
                Accent = HolidayAccent;
                AccentDeep = Color.FromArgb(150, 30, 34);
                AccentGlow = Color.FromArgb(70, 224, 70, 60);
                Gold = Color.FromArgb(247, 220, 158);
                OnAccent = Color.FromArgb(255, 244, 232);
                LyricGlow = Color.FromArgb(150, 255, 205, 130);
                Version++;
            }
            else
            {
                _holiday = false;
                if (_holidayBak)
                {
                    Accent = _bakAccent;
                    AccentDeep = _bakAccentDeep;
                    AccentGlow = _bakAccentGlow;
                    Gold = _bakGold;
                    OnAccent = _bakOnAccent;
                    LyricGlow = _bakLyricGlow;
                }
                Version++;
            }
        }

        /// <summary>
        /// 品牌青，主题插件覆盖不了。
        /// 封面取色时拿它做混合基准 —— 要是用可被覆盖的 Accent，
        /// 主题一换（比如琥珀）混合结果就被主题色主导，"随封面变色"就看不出来了。
        /// </summary>
        public static readonly Color BrandAccent = Color.FromArgb(0, 245, 212);
        public static Color AccentDeep  = Color.FromArgb(0, 186, 162);
        public static Color AccentGlow  = Color.FromArgb(64, 0, 245, 212);

        /// <summary>AccentNow 的暗调（乘 0.76），用于渐变收尾、暗态按钮。</summary>
        public static Color AccentNowDeep
        {
            get
            {
                Color a = AccentNow;
                return Color.FromArgb(a.R * 76 / 100, a.G * 76 / 100, a.B * 76 / 100);
            }
        }

        /// <summary>AccentNow 的低透明度光晕。</summary>
        public static Color AccentNowGlow(int alpha)
        {
            Color a = AccentNow;
            return Color.FromArgb(alpha, a.R, a.G, a.B);
        }
        public static Color LyricGlow  = Color.FromArgb(94, 205, 255);
        public static Color Gold       = Color.FromArgb(244, 210, 138);   // #f4d28a
        public static Color Danger     = Color.FromArgb(236, 65, 65);     // 危险/退出/删除（与网易红同值，语义化命名）
        public static Color DangerText = Color.FromArgb(236, 100, 100);   // 危险按钮上的浅红文字
        public static Color OnAccent   = Color.FromArgb(6, 20, 18);       // 强调色实底上的深色文字/图标（如 EQ 启用态）
        public static Color LyricA     = Color.FromArgb(168, 246, 255);   // #A8F6FF
        public static Color LyricB     = Color.FromArgb(126, 205, 255);   // #7ECDFF

        // ---- 平台品牌色 ----
        public static Color BrandNetEase = Color.FromArgb(236, 65, 65);
        public static Color BrandQQ      = Color.FromArgb(49, 194, 124);
        public static Color BrandKugou   = Color.FromArgb(43, 168, 255);
        public static Color BrandQishui  = Color.FromArgb(255, 90, 130);

        // ---- 尺寸 ----
        public const int TopBarH  = 56;
        public const int PlayerH  = 92;    // 悬浮胶囊的高度（不贴底，由 PlayerBottomGap 决定留白）
        public const int PlayerBottomGap = 16;   // 胶囊离窗口底部的距离
        public const int PlayerSideGap   = 36;   // 胶囊左右内缩
        public const int WinBtnW  = 34;
        public const int Radius   = 14;
        public const int RadiusLg = 18;
        public const int CapsuleRadius = 46;     // 播放胶囊圆角（Mineradio 是 50px）

        // ---- 圆角阶梯（组件统一用这里，避免 10/12/14/16/18 混用） ----
        public const int RadiusSm = 10;   // 小封面、徽章、小按钮
        public const int RadiusMd = 14;   // 卡片、输入框
        public const int RadiusXl = 22;   // 大卡片、弹层

        // ---- 间距阶梯（4 的倍数） ----
        public const int SpXs = 4;
        public const int SpSm = 8;
        public const int SpMd = 12;
        public const int SpLg = 16;
        public const int SpXl = 24;
        public const int Sp2Xl = 32;

        // ---- 字号阶梯（px，正文基准 12.5） ----
        public const float FsXs   = 10f;
        public const float FsSm    = 11f;
        public const float FsBase  = 12.5f;
        public const float FsMd    = 13.5f;
        public const float FsLg    = 15f;
        public const float FsXl    = 17f;
        public const float Fs2Xl   = 22f;
        public const float Fs3Xl   = 25f;

        // ---- 表面层级（卡片/胶囊/弹层），插件主题可覆盖 ----
        public static Color SurfaceCapsule = Color.FromArgb(228, 23, 26, 33);  // 播放胶囊：比普通卡片更实，避免后面内容透出来显脏
        public static Color SurfaceElevated = Color.FromArgb(244, 22, 25, 32); // 悬浮面板/弹层

        // ---- 字体 ----
        public const string UiFont   = "Microsoft YaHei UI";
        public const string MonoFont = "Consolas";

        public static Color SourceColor(string src)
        {
            switch (src)
            {
                case "qq": return BrandQQ;
                case "kg": return BrandKugou;
                case "qs": return BrandQishui;
                case "ne": return BrandNetEase;
            }
            // 插件源：用插件自己声明的主题色
            var ext = MVPlayerNative.Platforms.PluginSourceRegistry.Find(src);
            if (ext != null) return ext.SourceColor;
            return BrandNetEase;
        }

        public static string SourceLabel(string src)
        {
            switch (src)
            {
                case "qq": return "QQ";
                case "kg": return "酷狗";
                case "qs": return "汽水";
                case "all": return "全部";
                case "ne": return "网易云";
            }
            var ext = MVPlayerNative.Platforms.PluginSourceRegistry.Find(src);
            if (ext != null) return ext.SourceName;
            return src;
        }

        public static Color Alpha(Color c, int a) { return Color.FromArgb(a, c.R, c.G, c.B); }

        public static Color Blend(Color a, Color b, float t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
    }

        /// <summary>
        /// 让主题插件覆盖内置配色。启动时调一次，之后所有绘制都读新的静态值，
        /// 运行时零开销（比每次取值都查插件快得多）。
        /// </summary>
        /// <summary>
        /// 半透明覆层（原先是「白 X% alpha」，用来在深色底上提亮）。
        /// 改成跟随主题前景色：深色主题下和原来完全一致，浅色主题下自动变成深色叠加。
        /// </summary>
        public static Color White(int a)
        {
            return Color.FromArgb(a, Text.R, Text.G, Text.B);
        }

        /// <summary>纯黑半透明（遮罩、阴影用，不跟主题走 —— 遮罩本来就该是黑的）。</summary>
        public static Color Black(int a)
        {
            return Color.FromArgb(a, 0, 0, 0);
        }

        /// <summary>配色版本号。主题一变就 +1，各处预渲染缓存靠它判断要不要重建。</summary>
        public static int Version = 3;   // v3：设置/调音台/登录面板令牌化，新增 Danger/DangerText/OnAccent；v2 统一字号间距圆角

        public static void ApplyFromPlugin(MVPlayerNative.Core.IThemePlugin p)
        {
            if (p == null) return;
            try
            {
                Color? bg = p.Background;
                if (bg.HasValue)
                {
                    BgDeep = Darken(bg.Value, 0.55f);
                    Bg = bg.Value;
                    BgLift = Lighten(bg.Value, 0.10f);
                    Glass = Color.FromArgb(132, bg.Value.R, bg.Value.G, bg.Value.B);
                    GlassHard = Color.FromArgb(232, bg.Value.R, bg.Value.G, bg.Value.B);
                    SurfaceCapsule = Color.FromArgb(228, BgLift.R, BgLift.G, BgLift.B);
                    SurfaceElevated = Color.FromArgb(244, Lighten(bg.Value, 0.16f).R, Lighten(bg.Value, 0.16f).G, Lighten(bg.Value, 0.16f).B);
                }
                Color? cd = p.Card;
                if (cd.HasValue)
                {
                    Card = cd.Value;
                    CardHi = Lighten(cd.Value, 0.12f);
                }
                Color? tx = p.Text;
                if (tx.HasValue)
                {
                    Text = tx.Value;
                    TextSoft = Color.FromArgb(196, tx.Value.R, tx.Value.G, tx.Value.B);
                    TextSub = Color.FromArgb(152, tx.Value.R, tx.Value.G, tx.Value.B);
                    TextDim = Color.FromArgb(126, tx.Value.R, tx.Value.G, tx.Value.B);
                    TextFaint = Color.FromArgb(88, tx.Value.R, tx.Value.G, tx.Value.B);
                }
                Color? ac = p.Accent;
                if (ac.HasValue) Accent = ac.Value;
                Version++;
                MVPlayerNative.Core.Log.Info("[theme] 已应用插件主题：" + p.GetType().Name + "（配色版本 " + Version + "）");
            }
            catch (Exception ex)
            {
                MVPlayerNative.Core.Log.Warn("[theme] 应用插件主题失败：" + ex.Message);
            }
        }

        private static Color Darken(Color c, float k)
        {
            return Color.FromArgb(c.A, (int)(c.R * k), (int)(c.G * k), (int)(c.B * k));
        }

        private static Color Lighten(Color c, float k)
        {
            int r = (int)(c.R + (255 - c.R) * k);
            int g = (int)(c.G + (255 - c.G) * k);
            int b = (int)(c.B + (255 - c.B) * k);
            return Color.FromArgb(c.A, r > 255 ? 255 : r, g > 255 ? 255 : g, b > 255 ? 255 : b);
        }
    }
}
