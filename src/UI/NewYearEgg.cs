// 元旦彩蛋（2027）：纯时间阶段判定，不依赖任何 UI 状态，方便单独核对边界。
// 说明：故意不接入公告、更新日志与设置项，只在到点时静默出现。
using System;

namespace MVPlayerNative.UI
{
    internal enum NewYearPhase
    {
        None = 0,
        Countdown = 1,   // 2026-12-31 23:59:00 ~ 2027-01-01 00:00:00
        Celebrate = 2,   // 2027-01-01 00:00:00 ~ 00:01:00
        Greeting = 3     // 2027-01-01 当天剩余时间
    }

    internal struct NewYearMoment
    {
        public NewYearPhase Phase;
        public int SecondsLeft;   // Countdown 阶段：60..1
        public double Elapsed;    // 距倒计时开始 / 午夜零点已过去的秒数
        public double Fraction;   // Countdown 阶段：0..1 进度
        public int Year;
    }

    internal static class NewYearEgg
    {
        public const int TargetYear = 2027;

        private static readonly DateTime CountdownStart = new DateTime(2026, 12, 31, 23, 59, 0, DateTimeKind.Local);
        private static readonly DateTime Midnight = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Local);
        private static readonly DateTime CelebrateEnd = new DateTime(2027, 1, 1, 0, 1, 0, DateTimeKind.Local);
        private static readonly DateTime GreetingEnd = new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Local);

        private static readonly DateTime PreviewStart = DateTime.Now;
        private static readonly string PreviewMode = ReadPreviewMode();

        private static string ReadPreviewMode()
        {
            try
            {
                string v = Environment.GetEnvironmentVariable("MVPLAYER_NEWYEAR_PREVIEW");
                if (string.IsNullOrEmpty(v)) return "";
                return v.Trim().ToLowerInvariant();
            }
            catch { return ""; }
        }

        public static bool PreviewActive
        {
            get { return PreviewMode.Length > 0; }
        }

        public static NewYearMoment Evaluate(DateTime localNow)
        {
            DateTime now = localNow;

            // 仅用于本地调试：MVPLAYER_NEWYEAR_PREVIEW=countdown|celebrate|greeting
            // 不写入界面、不写进公告，正式运行环境变量为空时完全不生效。
            if (PreviewMode.Length > 0)
            {
                double elapsedPreview = (DateTime.Now - PreviewStart).TotalSeconds;
                if (elapsedPreview < 0) elapsedPreview = 0;
                if (PreviewMode == "countdown" || PreviewMode == "1")
                {
                    // 23:59:44 起步：16 秒后自动跨入 00:00，方便一口气看完整条链路。
                    now = CountdownStart.AddSeconds(44.0 + elapsedPreview);
                }
                else if (PreviewMode == "celebrate" || PreviewMode == "2")
                {
                    now = Midnight.AddSeconds(1.5 + (elapsedPreview % 8.0));
                }
                else if (PreviewMode == "greeting" || PreviewMode == "3")
                {
                    now = Midnight.AddHours(12);
                }
            }

            var m = new NewYearMoment();
            m.Year = TargetYear;

            if (now >= CountdownStart && now < Midnight)
            {
                double remain = (Midnight - now).TotalSeconds;
                int sec = (int)Math.Ceiling(remain);
                if (sec < 1) sec = 1;
                if (sec > 60) sec = 60;
                double el = (now - CountdownStart).TotalSeconds;
                m.Phase = NewYearPhase.Countdown;
                m.SecondsLeft = sec;
                m.Elapsed = el;
                m.Fraction = Math.Max(0.0, Math.Min(1.0, el / 60.0));
                return m;
            }

            if (now >= Midnight && now < CelebrateEnd)
            {
                m.Phase = NewYearPhase.Celebrate;
                m.Elapsed = (now - Midnight).TotalSeconds;
                m.Fraction = Math.Max(0.0, Math.Min(1.0, m.Elapsed / 60.0));
                return m;
            }

            if (now >= CelebrateEnd && now < GreetingEnd)
            {
                m.Phase = NewYearPhase.Greeting;
                m.Elapsed = (now - Midnight).TotalSeconds;
                m.Fraction = 1.0;
                return m;
            }

            m.Phase = NewYearPhase.None;
            m.SecondsLeft = 0;
            m.Elapsed = 0;
            m.Fraction = 0;
            return m;
        }
    }
}
