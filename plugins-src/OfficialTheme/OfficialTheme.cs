// ---------------------------------------------------------------
// 官方插件 · 琥珀强调色
//
// 只换强调色，不动背景/卡片/文字。
//
// 为什么只改强调色：软件里有不少绘制用硬编码颜色（经典播放页的分隔线、装饰光带等），
// 只改 Theme 的静态值会和那些硬编码色混在一起，出现贯穿画面的亮线 —— 实测过，不能用。
// 强调色是纯增量：所有进度条、按钮高亮、强调文字、呼吸光都读 Theme.Accent，
// 换它不会和任何硬编码色打架，切换后画面立刻有观感变化。
// ---------------------------------------------------------------
using System.Drawing;
using MVPlayerNative.Core;

namespace OfficialTheme
{
    [MVPlugin("official-theme-amber", "官方主题 · 琥珀")]
    public sealed class OfficialThemePlugin : MVPluginBase, IThemePlugin
    {
        // 只覆盖强调色，其余返回 null 表示不覆盖
        public Color? Background { get { return null; } }
        public Color? Card { get { return null; } }
        public Color? Text { get { return null; } }
        public Color? Accent { get { return Color.FromArgb(245, 166, 35); } }
        public float CornerRadius { get { return -1f; } }
    }
}
