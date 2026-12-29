// EQ 设备适配档案（拆到独立 partial 文件，便于持续扩充热门蓝牙耳机/音箱）。
// 曲线来自 2023–2026 年公开评测/实测频响的常见缺陷归纳，只做温和纠偏；
// 佩戴、耳套贴合、ANC/低音增强开关与个人偏好都会改变听感，应用后仍可拖动推子微调。
using System;
using System.Collections.Generic;
using System.Text;

namespace MVPlayerNative.Core
{
    public sealed partial class EqState
    {
        // 匹配顺序有意义：同品牌更具体的型号必须排在泛化关键词前面（如 Buds5 Pro 在 Xiaomi Buds 之前）。
        public static readonly List<EqDeviceProfile> DeviceProfiles = new List<EqDeviceProfile>
        {
            new EqDeviceProfile
            {
                Id = "airpods_pro3",
                Name = "AirPods Pro 3（2025）",
                Defect = "比 Pro 2 更暖、低频略强、2.5–5.5kHz 小峰、10kHz 以上延伸更多",
                Detail = "轻收 62–125Hz 暖厚低频，补 1–2kHz 存在感，压 4–8kHz 小峰，保留 16kHz 延伸；适合 AirPods Pro 3。",
                Bands = new float[] { 0f, -1.5f, -1f, -0.5f, 0.5f, 0.5f, 0f, -1f, -1.5f, 1f },
                Keywords = new string[] { "airpodspro3" },
            },
            new EqDeviceProfile
            {
                Id = "airpods_pro",
                Name = "AirPods Pro 2",
                Defect = "低频偏暖、4–8k 齿音偏亮",
                Detail = "削减 60–250Hz 暖厚低频，压 4–8kHz 峰并补 16kHz 空气感；适合 AirPods Pro 2。",
                Bands = new float[] { 0f, -1.5f, -1f, -0.5f, 0.5f, 1f, 0.5f, -1.5f, -2f, 1.5f },
                Keywords = new string[] { "airpodspro" },
            },
            new EqDeviceProfile
            {
                Id = "airpods4",
                Name = "AirPods 4 / 4 ANC",
                Defect = "半入耳 60Hz 以下滚降、2k 略突",
                Detail = "补 62–125Hz 厚度，轻压 2kHz 齿音并补 4kHz 清晰度；适合 AirPods 4 半入耳。",
                Bands = new float[] { 0.5f, 1.5f, 1.5f, 0.5f, 0f, 0.5f, -1.5f, 0.5f, 0f, 0f },
                Keywords = new string[] { "airpods4" },
            },
            new EqDeviceProfile
            {
                Id = "airpods_max",
                Name = "AirPods Max（USB-C / 2）",
                Defect = "低频厚实、临场感略退、极高频偏少",
                Detail = "轻收 62–125Hz 低频厚度，补 1–4kHz 临场感与 8–16kHz 空气感；适合 AirPods Max USB-C 与二代。",
                Bands = new float[] { 0f, -0.5f, -0.5f, 0f, 0f, 0.5f, 0.5f, 0.5f, 1f, 1.5f },
                Keywords = new string[] { "airpodsmax" },
            },
            new EqDeviceProfile
            {
                Id = "beats_powerbeats2",
                Name = "Beats Powerbeats Pro 2（2025）",
                Defect = "低频均衡、10kHz 以上滚降约 8dB、偶有齿音偏锐",
                Detail = "补 16kHz 空气感与 8kHz 一点光泽，轻压 4kHz 偶发齿音，保留均衡低频；适合 Powerbeats Pro 2。",
                Bands = new float[] { 0f, 0f, 0f, 0f, 0f, 0f, 0f, -0.5f, 0.5f, 2f },
                Keywords = new string[] { "powerbeatspro2", "powerbeats" },
            },
            new EqDeviceProfile
            {
                Id = "beats_studio",
                Name = "Beats Studio Pro",
                Defect = "5k 以上偏亮、齿音明显",
                Detail = "补 250–500Hz 温度，压 4–16kHz 偏亮高频，减少齿音与金属声；适合 Beats Studio Pro。",
                Bands = new float[] { 0f, -0.5f, 0f, 0.5f, 0.5f, 0f, -0.5f, -1.5f, -2.5f, -1.5f },
                Keywords = new string[] { "beatsstudio" },
            },
            new EqDeviceProfile
            {
                Id = "beats_solo4",
                Name = "Beats Solo 4",
                Defect = "20–800Hz 欠量、3–9kHz 高峰",
                Detail = "补 31–1kHz 低频与厚度，重压 4–16kHz 亮峰；实测 3–5kHz 高出目标 10dB 以上，适合 Solo 4。",
                Bands = new float[] { 1f, 1.5f, 1.5f, 1.5f, 1f, 0.5f, 0f, -2.5f, -3f, -2f },
                Keywords = new string[] { "beatssolo" },
            },
            new EqDeviceProfile
            {
                Id = "beats_pill",
                Name = "Beats Pill（2024）",
                Defect = "低频与高频偏抬、中频略凹、大音量失真",
                Detail = "轻收 31–125Hz 与高频，补 250Hz–2kHz 人声凹陷；最大音量易混浊，建议留出余量。",
                Bands = new float[] { -1f, -1.5f, -0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0f, 0.5f, 0.5f },
                Keywords = new string[] { "beatspill" },
            },
            new EqDeviceProfile
            {
                Id = "sony_over",
                Name = "Sony WH-1000XM5 / XM4",
                Defect = "低频溢入中频、10k 以上偏暗",
                Detail = "收 31–250Hz 低频与 250Hz 箱音，轻压 4kHz，抬 8–16kHz 补空气感；适合 WH-1000XM5 / XM4。",
                Bands = new float[] { -1.5f, -2f, -1.5f, -1.5f, 0.5f, 0.5f, 0f, -0.5f, 1.5f, 3.5f },
                Keywords = new string[] { "wh1000xm5", "wh1000xm4" },
            },
            new EqDeviceProfile
            {
                Id = "sony_xm6",
                Name = "Sony WH-1000XM6",
                Defect = "低频略抬、高频偶有 50Hz/10k 小峰",
                Detail = "比 XM5 更均衡，只做轻收 62–125Hz 与 250Hz，补一点 8–16kHz 空气感；适合 WH-1000XM6。",
                Bands = new float[] { 0f, -1f, -1f, -0.5f, 0f, 0f, 0f, 0f, 0.5f, 1.5f },
                Keywords = new string[] { "wh1000xm6" },
            },
            new EqDeviceProfile
            {
                Id = "sony_wf1000xm6",
                Name = "Sony WF-1000XM6（2026）",
                Defect = "ANC 下 60–125Hz 低频过强、4–8kHz 偏亮齿音",
                Detail = "收 62–125Hz 过量低频，补 500Hz–1kHz 中频，压 4–8kHz 提亮区；适合 WF-1000XM6。",
                Bands = new float[] { -0.5f, -2f, -1.5f, -0.5f, 0.5f, 0.5f, 0f, -1f, -1.5f, 0f },
                Keywords = new string[] { "wf1000xm6" },
            },
            new EqDeviceProfile
            {
                Id = "sony_tws",
                Name = "Sony WF-1000XM5",
                Defect = "30–300Hz 偏多、2–5k 略凹",
                Detail = "减 62–250Hz 低频，抬 2kHz 补人声与乐器，补 16kHz 空气感；适合 WF-1000XM5。",
                Bands = new float[] { -1f, -2f, -1.5f, -1f, 0.5f, 0.5f, 2f, 0f, 0.5f, 2f },
                Keywords = new string[] { "wf1000xm5" },
            },
            new EqDeviceProfile
            {
                Id = "sony_wfc",
                Name = "Sony WF-C510 / C710N",
                Defect = "低频保守下潜少、高频偏暗、3k 略峰",
                Detail = "补 31–125Hz 下潜与 8–16kHz 亮度，轻压 4kHz 小峰；适合 WF-C510 / WF-C710N。",
                Bands = new float[] { 1.5f, 1.5f, 1f, 0f, 0f, 0f, 0.5f, 1f, 2f, 2.5f },
                Keywords = new string[] { "wfc510", "wfc710" },
            },
            new EqDeviceProfile
            {
                Id = "sony_ult_wear",
                Name = "Sony ULT WEAR",
                Defect = "出厂低频轰头、上中频发闷、偶有齿音",
                Detail = "收 31–250Hz 轰头低频，补 500Hz–2kHz 被盖住的人声，压 4–16kHz 齿音；建议关闭 ULT 增强使用。",
                Bands = new float[] { -3f, -3.5f, -2.5f, -1f, 0.5f, 1f, 0.5f, -1f, -1.5f, -0.5f },
                Keywords = new string[] { "ultwear", "whult900" },
            },
            new EqDeviceProfile
            {
                Id = "sony_ult_field1",
                Name = "Sony ULT Field 1",
                Defect = "ULT 关闭偏薄、开启偏轰、极高频衰减",
                Detail = "建议关闭 ULT 后用此曲线补 62–125Hz 与高频空气感；开 ULT 时偏低频，可把 62/125Hz 推子调回 0。",
                Bands = new float[] { 0.5f, 1.5f, 1f, 0f, 0.5f, 0.5f, 0.5f, 1f, 1.5f, 1.5f },
                Keywords = new string[] { "ultfield1" },
            },
            new EqDeviceProfile
            {
                Id = "bose_qc_ultra_earbuds2",
                Name = "Bose QC Ultra Earbuds（二代）",
                Defect = "明显 V 形、低频与极高频两端过抬、中频被压",
                Detail = "收 31–125Hz 过量低频，抬 500Hz–1kHz 被压中频，压 8–16kHz 过多空气感；适合 QC Ultra Earbuds 二代。",
                Bands = new float[] { -1.5f, -2f, -1.5f, -0.5f, 0.5f, 1f, 0.5f, 0f, -1f, -1.5f },
                Keywords = new string[] { "quietcomfortultraearbuds", "qcuitraearbuds", "ultraearbuds" },
            },
            new EqDeviceProfile
            {
                Id = "bose_qc_ultra_headphones2",
                Name = "Bose QC Ultra Headphones（二代）",
                Defect = "低频 3–6dB 偏重、中频略退、3–8kHz 个体差异大",
                Detail = "温和收 62–125Hz 低频 1–1.5dB，抬 500Hz–1kHz 人声，保留高频延伸；CustomTune 个体差异大，可按听感微调。",
                Bands = new float[] { -0.5f, -1.5f, -1f, -0.5f, 0.5f, 0.5f, 0.5f, 0f, 0f, 0.5f },
                Keywords = new string[] { "quietcomfortultraheadphones", "qcuitraheadphones", "ultraheadphones" },
            },
            new EqDeviceProfile
            {
                Id = "bose_ultra",
                Name = "Bose QC Ultra（初代）/ QuietComfort",
                Defect = "低频暖厚、150–300Hz 松、9k 峰",
                Detail = "收 31–250Hz 多余低频，轻抬 500Hz–2kHz 人声，压 8kHz 峰并补 16kHz；适合 QC Ultra 初代与 QuietComfort 旧款。",
                Bands = new float[] { -1.5f, -2f, -1.5f, -1f, 0.5f, 1f, 0.5f, 0f, -1.5f, 1.5f },
                Keywords = new string[] { "quietcomfort", "qcultra", "qc45", "qc35" },
            },
            new EqDeviceProfile
            {
                Id = "bose_soundlink_flex",
                Name = "Bose SoundLink Flex / Flex 2",
                Defect = "超低频缺失、整体均衡",
                Detail = "小箱体无法补出 40Hz，只轻补 62–125Hz 厚度与 8–16kHz 空气感；适合 SoundLink Flex 系列。",
                Bands = new float[] { 0.5f, 1.5f, 1f, 0f, 0f, 0f, 0f, 0.5f, 0.5f, 0.5f },
                Keywords = new string[] { "soundlinkflex" },
            },
            new EqDeviceProfile
            {
                Id = "bose_soundlink_plus",
                Name = "Bose SoundLink Plus",
                Defect = "低频与高频略抬、低频衔接略拖",
                Detail = "轻收 31–125Hz，补 500Hz–2kHz 让衔接更干净，保留一点高频亮度；适合 SoundLink Plus。",
                Bands = new float[] { -1f, -1.5f, -0.5f, 0f, 0.5f, 0.5f, 0f, 0.5f, 0.5f, 0.5f },
                Keywords = new string[] { "soundlinkplus" },
            },
            new EqDeviceProfile
            {
                Id = "bose_soundlink_max",
                Name = "Bose SoundLink Max",
                Defect = "开箱低频偏轰、高音量易失真",
                Detail = "收 31–125Hz 低频与 250Hz 箱音，补 500Hz–2kHz 人声；高音量失真属硬件限制，建议留余量。",
                Bands = new float[] { -1.5f, -2f, -1.5f, -0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f },
                Keywords = new string[] { "soundlinkmax" },
            },
            new EqDeviceProfile
            {
                Id = "jbl_tune",
                Name = "JBL Tune / Vibe 系",
                Defect = "低频轰、3–4k 顶、8k 齿音",
                Detail = "减 31–125Hz 轰头低频，抬 500Hz–1kHz 人声，压 4–16kHz 尖锐感；适合 Tune 770NC/510BT/520BT、Vibe 系。",
                Bands = new float[] { -3f, -2.5f, -1f, -0.5f, 0.5f, 1.5f, 0.5f, -1f, -2.5f, -1.5f },
                Keywords = new string[] { "jbltune", "jblvibe", "tune770", "tune510", "tune520", "jblfree", "jblwave" },
            },
            new EqDeviceProfile
            {
                Id = "jbl_live_beam4",
                Name = "JBL Live Beam 4（2026）",
                Defect = "V 形偏重低音、30–40Hz 隆起、下中频凹、高频靠前",
                Detail = "收 31–125Hz 低频隆起，补 250Hz–2kHz 下中频与人声，轻压 8–16kHz 前冲高频；适合 Live Beam 4。",
                Bands = new float[] { -1f, -1.5f, -1f, 0.5f, 1f, 0.5f, 0.5f, 0f, -0.5f, -0.5f },
                Keywords = new string[] { "livebeam4", "jblbeam4" },
            },
            new EqDeviceProfile
            {
                Id = "jbl_tour_one_m3",
                Name = "JBL Tour One M3（2025）",
                Defect = "2.5–3kHz 峰略早、4–8kHz 略凹、8kHz 以上偏亮",
                Detail = "微补 31–125Hz 低频冲击，轻压 2–4kHz 峰，补 4kHz 过渡并压 8–16kHz 偏亮区；适合 Tour One M3。",
                Bands = new float[] { 0.5f, 0.5f, 0.5f, 0f, 0.5f, 0.5f, -0.5f, 1f, -0.5f, -0.5f },
                Keywords = new string[] { "touronem3", "jbltourone", "tourone" },
            },
            new EqDeviceProfile
            {
                Id = "jbl_tour3",
                Name = "JBL Tour Pro 3 / Live Beam 3",
                Defect = "默认低频隆起、高频略松散",
                Detail = "轻收 31–125Hz 隆起，抬 500Hz–1kHz 人声并微补 8–16kHz 光泽；适合 Tour Pro 3、Live Beam 3。",
                Bands = new float[] { -1.5f, -1.5f, -1f, 0f, 0.5f, 0.5f, 0f, 0f, 0.5f, 0.5f },
                Keywords = new string[] { "jbltour", "tourpro3", "livebeam3" },
            },
            new EqDeviceProfile
            {
                Id = "jbl_go4",
                Name = "JBL Go 4",
                Defect = "低频瘦弱缺厚度、中频最好、高频稍弱",
                Detail = "补 31–125Hz 厚度与一点 4–8kHz 亮度；体积限制下潜，不要大幅抬 31Hz。",
                Bands = new float[] { 1.5f, 2.5f, 2f, 1f, 0f, 0f, 0f, 0.5f, 0.5f, 0f },
                Keywords = new string[] { "jblgo4" },
            },
            new EqDeviceProfile
            {
                Id = "jbl_flip7",
                Name = "JBL Flip 7 / Flip 6",
                Defect = "低频量感足但 1k 中频略退、高频前冲",
                Detail = "轻补 31–125Hz，压 1kHz 让中频不被夹击，微补 2–4kHz 清晰度；适合 Flip 7 / Flip 6。",
                Bands = new float[] { 1f, 1.5f, 1f, 0f, -0.5f, 0f, 0.5f, 0.5f, 0.5f, 0.5f },
                Keywords = new string[] { "jblflip7", "jblflip6" },
            },
            new EqDeviceProfile
            {
                Id = "jbl_charge6",
                Name = "JBL Charge 6 / Charge 5",
                Defect = "低频比前代更重、沉浸感一般",
                Detail = "收 31–125Hz 多余低频，抬 500Hz–2kHz 人声，微补高频细节；建议关闭 Playtime Boost。",
                Bands = new float[] { -1.5f, -1.5f, -0.5f, 0f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f },
                Keywords = new string[] { "jblcharge6", "jblcharge5" },
            },
            new EqDeviceProfile
            {
                Id = "jbl_xtreme4",
                Name = "JBL Xtreme 4 / Xtreme 3",
                Defect = "默认低频冲击保守、声场偏窄",
                Detail = "补 31–125Hz 低频冲击与 500Hz–4kHz 中高频存在感；声场偏窄属硬件限制，EQ 无法扩展立体声。",
                Bands = new float[] { 1f, 2f, 1f, 0f, -0.5f, 0f, 0.5f, 1f, 0.5f, 0.5f },
                Keywords = new string[] { "jblxtreme4", "jblxtreme3" },
            },
            new EqDeviceProfile
            {
                Id = "soundcore_over",
                Name = "Soundcore Space One / Pro",
                Defect = "低频过量轰头、中频空洞、高频闷",
                Detail = "减 31–125Hz 过量低频，抬 500Hz–4kHz 补人声细节，抬 8–16kHz 补高频；适合 Space One / Space One Pro。",
                Bands = new float[] { -2.5f, -3f, -2f, 0f, 1f, 1.5f, 1.5f, 1.5f, 2f, 2f },
                Keywords = new string[] { "spaceone" },
            },
            new EqDeviceProfile
            {
                Id = "soundcore_boom2",
                Name = "Soundcore Boom 2",
                Defect = "低频与中低频偏重、BassUp 易糊、高频偏人工",
                Detail = "收 31–125Hz 与 500Hz 浑浊，抬 1–8kHz 让细节更自然；建议关闭 BassUp 再套用。",
                Bands = new float[] { -2.5f, -2.5f, -1.5f, 0f, 0.5f, 0.5f, 0.5f, 1f, 1.5f, 1.5f },
                Keywords = new string[] { "boom2" },
            },
            new EqDeviceProfile
            {
                Id = "soundcore_motion300",
                Name = "Soundcore Motion 300",
                Defect = "下潜有限、上中频与高频后撤、BassUp 会糊",
                Detail = "轻度补 62–125Hz 与 1–8kHz，收一点 500Hz 中低浑浊；建议关闭 BassUp。",
                Bands = new float[] { 0f, 1f, 0.5f, -0.5f, 0f, 0.5f, 1f, 1f, 1f, 0.5f },
                Keywords = new string[] { "motion300" },
            },
            new EqDeviceProfile
            {
                Id = "soundcore_liberty5pro",
                Name = "Soundcore Liberty 5 Pro / Pro Max（2026）",
                Defect = "默认 Signature 低频夸张浑厚、压中高频",
                Detail = "收 31–125Hz 过量低频，补 500Hz–2kHz 人声，保留高频细节；建议切 Balanced / Clear Vocals 预设叠加使用，Pro / Pro Max 通用。",
                Bands = new float[] { -1f, -2f, -1.5f, -0.5f, 0.5f, 1f, 0.5f, 0f, 0f, 0.5f },
                Keywords = new string[] { "liberty5pro", "liberty5promax", "liberty5", "soundcoreliberty5" },
            },
            new EqDeviceProfile
            {
                Id = "soundcore_tws",
                Name = "Soundcore Liberty 4 NC / P 系",
                Defect = "V 形、低频糊、个别高频发硬",
                Detail = "收 31–125Hz 低频，抬 500Hz–1kHz 中频，压 4–8kHz 硬齿音；适合 Liberty 4 NC / P40i / P30i。",
                Bands = new float[] { -2.5f, -2f, -1f, 0.5f, 1.5f, 1.5f, 0.5f, -0.5f, -1.5f, 0f },
                Keywords = new string[] { "liberty", "p40i", "p30i", "p20i", "soundcore" },
            },
            new EqDeviceProfile
            {
                Id = "xiaomi_sound_party",
                Name = "小米蓝牙音箱 Pro（Sound Party）",
                Defect = "低频量足偏暖、小房间易轰、高音偏柔、高音量失真",
                Detail = "收 62–125Hz 约 1.5dB 与 250Hz 0.5dB，保留中频，补 4–16kHz 约 1–1.5dB；建议关闭 Bass Boost，音量控制在 80% 以内。",
                Bands = new float[] { 0f, -1.5f, -1.5f, -0.5f, 0f, 0f, 0.5f, 1f, 1.5f, 1.5f },
                Keywords = new string[] { "soundparty", "蓝牙音箱pro", "xiaomibluetoothspeakerpro", "mdz39db" },
            },
            new EqDeviceProfile
            {
                Id = "xiaomi_sound_outdoor",
                Name = "小米蓝牙音箱 Sound Outdoor",
                Defect = "整体均衡、大音量低频略散失真",
                Detail = "只为 62Hz 微收一点，补 1–8kHz 清晰度；大音量失真属硬件限制，建议留余量。",
                Bands = new float[] { 0f, -0.5f, 0f, 0f, 0f, 0f, 0.5f, 0.5f, 0.5f, 0.5f },
                Keywords = new string[] { "soundoutdoor", "xiaomisoundoutdoor" },
            },
            new EqDeviceProfile
            {
                Id = "xiaomi_buds5pro",
                Name = "小米 Buds 5 Pro",
                Defect = "低频强、中频完整、9kHz 以上陡降偏闷",
                Detail = "轻收 62–125Hz，抬 4–16kHz 补被滚降的空气感与细节；适合 Xiaomi Buds 5 Pro。",
                Bands = new float[] { 0f, -1f, -0.5f, 0f, 0f, 0f, 0.5f, 1f, 2f, 2.5f },
                Keywords = new string[] { "xiaomibuds5pro", "buds5pro" },
            },
            new EqDeviceProfile
            {
                Id = "xiaomi_buds6",
                Name = "小米 Buds 6（2026 半入耳）",
                Defect = "半入耳漏气导致 125Hz 以下低频偏薄、ANC 较弱",
                Detail = "温和补 62–125Hz 低频与 250Hz 厚度，保留 4–8kHz 清晰度；半入耳无法补出下潜，嘈杂环境可切自适应听感。",
                Bands = new float[] { 0.5f, 1.5f, 1.5f, 0.5f, 0f, 0f, 0f, 0.5f, 0.5f, 0f },
                Keywords = new string[] { "xiaomibuds6" },
            },
            new EqDeviceProfile
            {
                Id = "xiaomi_buds",
                Name = "小米 Buds 4 Pro / 5",
                Defect = "低频散且轰、分离度差、高频暗",
                Detail = "收 31–250Hz 浑浊低频，抬 500Hz–2kHz 人声清晰度，补 8–16kHz 高频；适合小米 Buds 4 Pro / Buds 5。",
                Bands = new float[] { -2f, -2f, -1.5f, -0.5f, 0.5f, 1f, 0.5f, 0f, 1f, 1.5f },
                Keywords = new string[] { "xiaomibuds", "小米buds" },
            },
            new EqDeviceProfile
            {
                Id = "redmi_buds8pro",
                Name = "Redmi Buds 8 Pro（2026）",
                Defect = "50–100Hz 低频堆积偏多、50Hz 以下滚降、人声质感偏毛",
                Detail = "收 62–125Hz 堆积低频，补 500Hz–4kHz 人声线条与清晰度，微补高频；下潜不足属硬件限制。",
                Bands = new float[] { 0f, -1.5f, -1f, 0f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f },
                Keywords = new string[] { "redmibuds8pro" },
            },
            new EqDeviceProfile
            {
                Id = "redmi_buds6pro",
                Name = "Redmi Buds 6 Pro / 5 Pro",
                Defect = "低频强略暖、高频延伸一般",
                Detail = "轻收 31–125Hz，微抬 500Hz–2kHz 人声与 8–16kHz 高频；适合 Redmi Buds 6 Pro / 5 Pro。",
                Bands = new float[] { -1f, -1.5f, -1f, 0f, 0.5f, 0.5f, 0f, 0.5f, 1.5f, 1.5f },
                Keywords = new string[] { "redmibuds6pro", "redmibuds5pro" },
            },
            new EqDeviceProfile
            {
                Id = "freebuds_6i",
                Name = "华为 FreeBuds 6i",
                Defect = "低频偶有共鸣、中频前突、高频略多",
                Detail = "轻收 31–125Hz 低频共鸣，轻压 2–4kHz 前突与 8kHz 亮感；适合 FreeBuds 6i。",
                Bands = new float[] { -1f, -1f, -0.5f, 0f, 0.5f, 0.5f, 0f, 0f, 0f, 0f },
                Keywords = new string[] { "freebuds6i" },
            },
            new EqDeviceProfile
            {
                Id = "freeclip2",
                Name = "华为 FreeClip 2（开放式）",
                Defect = "低频增强但下中频凹陷、10kHz 峰偏亮、大音量齿音",
                Detail = "轻收 125Hz，补 250Hz–1kHz 下中频厚度，压 4–16kHz（10kHz 附近尤其明显）亮度与齿音；开放耳廓仍无法获得入耳式下潜，建议音量不超过 50–60%。适合 FreeClip 2。",
                Bands = new float[] { 0f, 0f, -0.5f, 1f, 1.5f, 0.5f, 0f, -0.5f, -1.5f, -1.5f },
                Keywords = new string[] { "freeclip2" },
            },
            new EqDeviceProfile
            {
                Id = "freeclip",
                Name = "华为 FreeClip（初代开放式）",
                Defect = "开放耳廓低频量感少",
                Detail = "温和补 62–125Hz，不压中频；开放式结构无法获得入耳式下潜，补量控制在 1.5dB 以内。适合初代 FreeClip。",
                Bands = new float[] { 0.5f, 1.5f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f },
                Keywords = new string[] { "freeclip" },
            },
            new EqDeviceProfile
            {
                Id = "freebuds_pro5",
                Name = "华为 FreeBuds Pro 5（2026）",
                Defect = "默认/ANC 下低频过重轰头、7kHz 高频峰偏刺、中频靠前",
                Detail = "收 31–125Hz 低频，轻收 250Hz 中低厚度，压 4–8kHz 高频齿音峰，保留 500Hz–2kHz 人声；建议 ANC 下使用。",
                Bands = new float[] { -0.5f, -1.5f, -1f, -0.5f, 0.5f, 0.5f, 0.5f, -1f, -1f, 0f },
                Keywords = new string[] { "freebudspro5" },
            },
            new EqDeviceProfile
            {
                Id = "freebuds_pro",
                Name = "华为 FreeBuds Pro 3 / 4",
                Defect = "深低频被强化、中低频后退、高频亮",
                Detail = "轻收 31–125Hz 深低频，补 250Hz–1kHz 中频，压 4–8kHz 亮感；适合 FreeBuds Pro 3 / 4。",
                Bands = new float[] { -2f, -1.5f, -0.5f, 0.5f, 1f, 1f, 0.5f, -1f, -1f, 0.5f },
                Keywords = new string[] { "freebudspro", "freebuds4", "freebuds5", "freebuds6", "huawei", "华为" },
            },
            new EqDeviceProfile
            {
                Id = "galaxy_buds4pro",
                Name = "Samsung Galaxy Buds4 Pro（2026）",
                Defect = "默认重低音轰头、60–125Hz 过量、6–8kHz 略尖",
                Detail = "削 31–125Hz 重低音，补 500Hz–2kHz 被压中频，轻压 4–8kHz 尖峰；建议切到 Clear/均衡预设叠加使用。",
                Bands = new float[] { -1f, -2f, -1.5f, -0.5f, 0.5f, 1f, 0.5f, -0.5f, -0.5f, 0f },
                Keywords = new string[] { "galaxybuds4pro", "buds4pro" },
            },
            new EqDeviceProfile
            {
                Id = "galaxy_buds3",
                Name = "Samsung Galaxy Buds3 Pro",
                Defect = "低频 +5dB、4–9k 偏亮",
                Detail = "收 31–125Hz 低频，抬 500Hz–1kHz 中频，压 2–8kHz 明亮峰；适合 Galaxy Buds3 Pro。",
                Bands = new float[] { -1.5f, -2f, -1.5f, -0.5f, 0.5f, 0.5f, -0.5f, -1f, -1.5f, 0.5f },
                Keywords = new string[] { "galaxybuds3pro", "buds3pro" },
            },
            new EqDeviceProfile
            {
                Id = "galaxy_buds3fe",
                Name = "Samsung Galaxy Buds3 FE",
                Defect = "低频比目标多、高频略多但不刺",
                Detail = "轻收 31–125Hz，压一点 2–8kHz；适合 Galaxy Buds3 FE。",
                Bands = new float[] { -1f, -1f, -0.5f, 0f, 0f, 0.5f, 0.5f, -0.5f, -0.5f, 0f },
                Keywords = new string[] { "galaxybuds3fe", "buds3fe" },
            },
            new EqDeviceProfile
            {
                Id = "galaxy_buds3_std",
                Name = "Samsung Galaxy Buds3",
                Defect = "佩戴不贴时低频流失、高频过亮",
                Detail = "微补 62–250Hz 弥补佩戴漏气，轻压 2–8kHz 亮感；建议先选贴合耳套，EQ 只能部分弥补。",
                Bands = new float[] { 0f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, -0.5f, -0.5f, 0f },
                Keywords = new string[] { "galaxybuds3", "galaxybuds" },
            },
            new EqDeviceProfile
            {
                Id = "oppo_enco_air4pro",
                Name = "OPPO Enco Air4 Pro",
                Defect = "偏低频 V 形、中频略退、高频偶有齿音",
                Detail = "轻收 31–125Hz，补 250Hz–2kHz 人声，压 4–8kHz 偶发齿音；开启 Bass Boost 会加重低频，建议关闭。",
                Bands = new float[] { -1f, -1.5f, -1f, 0.5f, 1f, 0.5f, 0f, -0.5f, -1f, 0f },
                Keywords = new string[] { "oppoencoair4pro", "encoair4pro" },
            },
            new EqDeviceProfile
            {
                Id = "nothing_ear3",
                Name = "Nothing Ear (3)（2025）",
                Defect = "低频重、V 形中频略凹、3.5kHz 刺耳峰",
                Detail = "削 62–125Hz 低频，补 500Hz–1kHz 中频，压 4kHz 附近 3.5kHz 峰与 8–16kHz 齿音；适合 Nothing Ear (3)。",
                Bands = new float[] { -0.5f, -1.5f, -1f, 0f, 0.5f, 0.5f, 0f, -1.5f, -1f, -0.5f },
                Keywords = new string[] { "nothingear3" },
            },
            new EqDeviceProfile
            {
                Id = "nothing_ear2024",
                Name = "Nothing Ear（2024）",
                Defect = "低频略抬、极高频偏轻",
                Detail = "轻收 31–125Hz，补 8–16kHz 极高频光泽；整体均衡，只做小幅修正。",
                Bands = new float[] { -1f, -1.5f, -1f, 0f, 0f, 0f, 0f, 0f, 0.5f, 1f },
                Keywords = new string[] { "nothingear2024" },
            },
            new EqDeviceProfile
            {
                Id = "nothing_ear",
                Name = "Nothing Ear (a)",
                Defect = "低频偏少、中频略退、高频偏多",
                Detail = "补 31–125Hz 低频与 500Hz–1kHz 中频，压 4–16kHz 偏多高频；适合 Nothing Ear (a)。",
                Bands = new float[] { 1.5f, 1.5f, 0.5f, 0f, 0.5f, 0.5f, 0f, -1f, -2f, -1f },
                Keywords = new string[] { "nothingear" },
            },
            new EqDeviceProfile
            {
                Id = "pixel_buds_pro2",
                Name = "Google Pixel Buds Pro 2",
                Defect = "整体中性、深低频少、2k 略突出、4–6k 略凹",
                Detail = "轻补 62–125Hz 与 4kHz，压 2kHz 减少大音量齿音；耳套贴合度对低频影响很大。",
                Bands = new float[] { 0f, 0.5f, 0.5f, 0f, 0f, 0.5f, -1f, 0.5f, 0f, 0f },
                Keywords = new string[] { "pixelbudspro2", "pixelbuds" },
            },
            new EqDeviceProfile
            {
                Id = "oppo_enco_x4",
                Name = "OPPO Enco X4（2026）",
                Defect = "偏暖、125–250Hz 低频略厚、6–8kHz 有两处小峰偏亮",
                Detail = "收 125–250Hz 一点暖厚低频，补 1–2kHz 人声，轻压 4–8kHz 高频小峰；建议关闭 BassWave 并切 High-Resolution 原声模式。",
                Bands = new float[] { 0f, -1f, -1f, -0.5f, 0.5f, 0.5f, 0.5f, -0.5f, -1f, 0f },
                Keywords = new string[] { "oppoencox4", "encox4" },
            },
            new EqDeviceProfile
            {
                Id = "oneplus_buds4",
                Name = "OnePlus Buds 4（2025）",
                Defect = "低频过重溢入下中频发浑、高频偏暗无生气",
                Detail = "收 31–125Hz 低频与 250Hz 浑浊，补 500Hz–2kHz 被盖中频，抬 4–16kHz 补回亮度；适合 OnePlus Buds 4，建议关闭 BassWave。",
                Bands = new float[] { -1.5f, -2f, -1.5f, -0.5f, 0.5f, 1f, 0.5f, 0.5f, 1.5f, 1.5f },
                Keywords = new string[] { "oneplusbuds4" },
            },
            new EqDeviceProfile
            {
                Id = "oneplus_buds3",
                Name = "OnePlus Buds Pro 3",
                Defect = "V 形、低频与亮高频突出、250–500Hz 下凹",
                Detail = "收 31–125Hz，补 250Hz–2kHz 凹陷，压 4–16kHz 亮高频；适合 OnePlus Buds Pro 3。",
                Bands = new float[] { -1f, -1.5f, -1f, -0.5f, 1f, 1f, 0.5f, -0.5f, -1f, 0f },
                Keywords = new string[] { "oneplusbuds" },
            },
            new EqDeviceProfile
            {
                Id = "sennheiser_mtw5",
                Name = "Sennheiser Momentum True Wireless 5（2026）",
                Defect = "偏暖 V 形、低频溢入下中频、4–16kHz 齿音偏硬",
                Detail = "收 62–125Hz 低频，补 500Hz–1kHz 下中频，压 4–16kHz 偏亮高频；适合 Momentum True Wireless 5。",
                Bands = new float[] { 0f, -1f, -0.5f, 0f, 0.5f, 1f, 0.5f, -1.5f, -1f, -1f },
                Keywords = new string[] { "momentumtruewireless5", "mtw5", "momentum5" },
            },
            new EqDeviceProfile
            {
                Id = "sennheiser_m4",
                Name = "Sennheiser Momentum 4 Wireless",
                Defect = "V 形偏暖、超低频厚重、5–9kHz 金属峰、极高频偏暗",
                Detail = "收 31–125Hz 超低频与 250Hz 中低浑浊，轻压 4–8kHz 齿音峰，补 16kHz 空气感；适合 Momentum 4 Wireless。",
                Bands = new float[] { -1f, -1.5f, -1f, 0f, 0.5f, 0.5f, 0f, -0.5f, -0.5f, 1f },
                Keywords = new string[] { "momentum4wireless", "momentum4" },
            },
            new EqDeviceProfile
            {
                Id = "sennheiser_mtw4",
                Name = "Sennheiser Momentum True Wireless 4",
                Defect = "整体均衡、50Hz 略抬、5k 略凹",
                Detail = "极温和收 62Hz、补 4–8kHz 一点光泽；本身接近中性，不建议大幅调整。",
                Bands = new float[] { 0f, 0.5f, 0.5f, 0f, 0f, 0f, 0f, 1f, 0.5f, 0f },
                Keywords = new string[] { "momentumtruewireless4", "mtw4" },
            },
            new EqDeviceProfile
            {
                Id = "technics_az100",
                Name = "Technics EAH-AZ100（2025）",
                Defect = "低频略暖厚、200Hz 轻微过量、高频细节偏暗",
                Detail = "轻收 62–250Hz 低频厚度，抬 1–8kHz 补人声通透与高频细节，16kHz 微提空气感；适合 EAH-AZ100。",
                Bands = new float[] { 0f, -0.5f, -1f, -0.5f, 0f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f },
                Keywords = new string[] { "eahaz100", "az100" },
            },
            new EqDeviceProfile
            {
                Id = "technics_az80",
                Name = "Technics EAH-AZ80",
                Defect = "中性均衡，极低频与高频光泽略保守",
                Detail = "轻补 31–62Hz 与 8–16kHz；适合 EAH-AZ80。",
                Bands = new float[] { 0.5f, 0.5f, 0f, 0f, 0f, 0f, 0f, 0.5f, 1f, 0.5f },
                Keywords = new string[] { "eahaz80", "az80" },
            },
            new EqDeviceProfile
            {
                Id = "nothing_headphone1",
                Name = "Nothing Headphone (1)（2025）",
                Defect = "200–500Hz 中频偏低、8kHz 以上滚降偏暗、100Hz 轻微 boom",
                Detail = "轻收 62–125Hz 低频，补 250–500Hz 下中频人声厚度与 4–16kHz 高频空气感；适合 Nothing Headphone (1)。",
                Bands = new float[] { 0f, -0.5f, -0.5f, 1.5f, 1.5f, 0.5f, 0f, 1f, 1f, 1.5f },
                Keywords = new string[] { "nothingheadphone1", "nothingheadphone" },
            },
            new EqDeviceProfile
            {
                Id = "marshall_monitor3",
                Name = "Marshall Monitor III A.N.C.（2024）",
                Defect = "V 形：低频与高频突出、200–500Hz 中频不足、6.25kHz 偏亮",
                Detail = "收 62–125Hz 低频与 8kHz 附近 6.25kHz 亮感，补 500Hz–1kHz 中频，保留高频空气感；适合 Monitor III A.N.C.。",
                Bands = new float[] { -0.5f, -1.5f, -1f, 0f, 1.5f, 1f, 0.5f, -0.5f, -1.5f, -0.5f },
                Keywords = new string[] { "monitoriii", "monitor3", "monitoranc", "marshallmonitor" },
            },
            new EqDeviceProfile
            {
                Id = "bw_pi8",
                Name = "Bowers & Wilkins Pi8（2024）",
                Defect = "低频强且略压中频、上中频偏前、10kHz 峰过亮发闪",
                Detail = "轻收 62–125Hz 低频，补 500Hz–1kHz 中频，压 8kHz 附近 10kHz 亮峰；适合 Pi8。",
                Bands = new float[] { -0.5f, -1f, -1f, -0.5f, 0.5f, 0.5f, 0.5f, -0.5f, -1.5f, -0.5f },
                Keywords = new string[] { "bowerswilkinspi8", "bwpi8", "pi8" },
            },
            new EqDeviceProfile
            {
                Id = "bw_px8s2",
                Name = "Bowers & Wilkins Px8 S2（2025）",
                Defect = "整体均衡偏暖、低频有力、高频更锐利",
                Detail = "只做极温和微调：轻收 62–125Hz 一点低频厚度与 4–8kHz 锐度，保留 Px8 S2 的解析与动态；不建议大幅调整。",
                Bands = new float[] { 0f, -0.5f, -0.5f, 0f, 0f, 0f, 0f, -0.5f, -0.5f, 0f },
                Keywords = new string[] { "px8s2", "px8" },
            },
            new EqDeviceProfile
            {
                Id = "bo_h100",
                Name = "Bang & Olufsen Beoplay H100（2024）",
                Defect = "默认 Optimal 偏暗、上中频略退、ANC 下高频更闷",
                Detail = "轻收 62–125Hz 一点低频，补 500Hz–2kHz 上中频存在感与 4–16kHz 空气感；适合 Beoplay H100，ANC 下尤其建议。",
                Bands = new float[] { 0f, -0.5f, -0.5f, 0f, 0.5f, 0.5f, 0.5f, 0.5f, 1f, 1f },
                Keywords = new string[] { "beoplayh100", "h100" },
            },
            new EqDeviceProfile
            {
                Id = "marshall_major",
                Name = "Marshall Major V / IV",
                Defect = "80Hz 低音峰、250–800Hz 凹陷、3–4k 峰、极高频衰减",
                Detail = "按实测缺陷做较深修正：收 62–125Hz 与 2–8kHz 亮峰，补 250Hz–1kHz 厚度与 16kHz；建议中等音量使用。",
                Bands = new float[] { -1f, -3f, -2f, 1f, 3.5f, 1f, -3f, -8f, -2f, 2.5f },
                Keywords = new string[] { "major", "marshallmajor" },
            },
            new EqDeviceProfile
            {
                Id = "edifier_neobuds_planar",
                Name = "漫步者 NeoBuds Planar（2025）",
                Defect = "平面单元中高解析强、低频明显不足、高频偶有刺感",
                Detail = "温和补 62–125Hz 低频（不超过 1.5dB，避免劈啪失真），轻压 4–8kHz 刺感；适合 NeoBuds Planar。",
                Bands = new float[] { 0.5f, 1.5f, 1f, 0.5f, 0f, 0f, 0f, -0.5f, -0.5f, 0f },
                Keywords = new string[] { "neobudsplanar", "edifierneobudsplanar", "neobuds" },
            },
            new EqDeviceProfile
            {
                Id = "edifier_w820nb",
                Name = "漫步者 W820NB / Plus",
                Defect = "低频偏少、5–8kHz 略亮、ANC 开启再丢低频",
                Detail = "补 31–125Hz，轻压 4–8kHz 偏亮区；ANC 开启时低频会再减少，可把 62/125Hz 推子略微上推。",
                Bands = new float[] { 1f, 1.5f, 1f, 0f, 0f, 0f, 0f, -1f, -1f, 0f },
                Keywords = new string[] { "edifierw820nb", "w820nb" },
            },
            new EqDeviceProfile
            {
                Id = "qcy_melobuds",
                Name = "QCY MeloBuds Pro（HT08）",
                Defect = "低频冲击强偶盖中频、高频偏亮、极高频滚降",
                Detail = "收 31–125Hz，压一点 4–8kHz，补 8–16kHz；各评测对高频描述有分歧，可按听感微调。",
                Bands = new float[] { -1f, -1f, -0.5f, 0f, 0.5f, 0.5f, 0f, 0f, 1f, 1.5f },
                Keywords = new string[] { "qcymelobuds", "melobuds", "ht08" },
            },
            new EqDeviceProfile
            {
                Id = "budget_tws",
                Name = "漫步者 / QCY / 倍思 入门款",
                Defect = "低频轰头、齿音重、人声靠后",
                Detail = "收 31–125Hz 轰头低频，抬 500Hz–2kHz 人声，压 4–8kHz 齿音；适合漫步者、QCY、倍思、Redmi 入门真无线。",
                Bands = new float[] { -2f, -1.5f, -1f, 0f, 1f, 1.5f, 1f, -0.5f, -1.5f, -0.5f },
                Keywords = new string[] { "edifier", "漫步者", "qcy", "baseus", "倍思", "redmibuds", "haylou", "soundpeats", "earfun", "tozo" },
            },
            new EqDeviceProfile
            {
                Id = "marshall",
                Name = "Marshall Emberton III / II",
                Defect = "低频下潜短、中低厚、高频略糙",
                Detail = "补 62–125Hz 冲击，轻收 250–500Hz 中低厚度，抬 1–4kHz 清晰度，压 16kHz 毛刺；适合 Emberton 系列。",
                Bands = new float[] { 0.5f, 1.5f, 1f, -0.5f, 0f, 1f, 2f, 2f, 0.5f, -1f },
                Keywords = new string[] { "emberton" },
            },
            new EqDeviceProfile
            {
                Id = "marshall_middleton",
                Name = "Marshall Middleton II / I",
                Defect = "低频厚实偏多、中高频细节与亮度不足",
                Detail = "收 31–125Hz，抬 500Hz–8kHz 让人声与乐器更清晰；适合 Middleton 系列。",
                Bands = new float[] { -2f, -2.5f, -1.5f, -0.5f, 0.5f, 1f, 1.5f, 2f, 1f, 0f },
                Keywords = new string[] { "middleton" },
            },
            new EqDeviceProfile
            {
                Id = "marshall_willen",
                Name = "Marshall Willen II",
                Defect = "小箱体绝对低频量感有限、大音量下低频变薄",
                Detail = "轻补 62–125Hz，保留其中频靠前的调音；建议音量不超过四分之三。",
                Bands = new float[] { 0.5f, 1.5f, 1f, 0f, 0.5f, 0.5f, 0.5f, 0.5f, 0f, 0f },
                Keywords = new string[] { "willen" },
            },
            new EqDeviceProfile
            {
                Id = "ue_wonderboom4",
                Name = "UE Wonderboom 4",
                Defect = "80Hz 以下坍塌、300–400Hz 峰、高频细节少",
                Detail = "轻补 31–125Hz，收 250–500Hz 鼻音峰，补 4–16kHz；最大音量易失真，建议中等音量使用。",
                Bands = new float[] { 1f, 1.5f, 0.5f, -1f, -0.5f, 0f, 0f, 1f, 1.5f, 1f },
                Keywords = new string[] { "wonderboom" },
            },
            new EqDeviceProfile
            {
                Id = "speaker_portable",
                Name = "便携蓝牙音箱（通用）",
                Defect = "小箱体缺下潜、中低发闷、高频糙",
                Detail = "补 62–125Hz 低频冲击，收 250–500Hz 中低发闷，抬 1–8kHz 清晰度；适合未单独列出的 JBL Flip/Charge/Go、SoundLink 等小音箱。",
                Bands = new float[] { 0.5f, 2f, 1.5f, -0.5f, -0.5f, 0.5f, 1f, 1.5f, 1.5f, 0.5f },
                Keywords = new string[] { "flip", "charge", "jblgo", "go3", "go4", "xtreme", "partybox", "soundlink", "boombox", "speaker", "音箱", "jbl", "marshall" },
            },
            new EqDeviceProfile
            {
                Id = "generic_headphone",
                Name = "通用蓝牙耳机（偏暖）",
                Defect = "低频偏多、人声略闷",
                Detail = "温和收 31–125Hz 低频，抬 500Hz–2kHz 人声与 16kHz 空气感；未列入型号的偏暖蓝牙耳机可先用这条。",
                Bands = new float[] { -1.5f, -2f, -1f, -0.5f, 0.5f, 1f, 0.5f, 0f, 0.5f, 1f },
                Keywords = new string[] {  },
            },
            new EqDeviceProfile
            {
                Id = "generic_speaker",
                Name = "通用蓝牙音箱 / 车载",
                Defect = "低频下潜不足、中低发闷",
                Detail = "轻补 62–125Hz 低频，收 250–500Hz 发闷，抬 1–8kHz 清晰度；适合未知蓝牙音箱与车载蓝牙。",
                Bands = new float[] { 0.5f, 2f, 1.5f, -0.5f, -1f, 0f, 0.5f, 1f, 1.5f, 1f },
                Keywords = new string[] {  },
            },
        };

        // 菜单里按品牌分组展示；id 与 DeviceProfiles 对应。
        public static readonly string[][] DeviceGroups = new string[][]
        {
            new string[] { "Apple / Beats", "airpods_pro3", "airpods_pro", "airpods4", "airpods_max", "beats_powerbeats2", "beats_studio", "beats_solo4", "beats_pill" },
            new string[] { "Sony", "sony_over", "sony_xm6", "sony_wf1000xm6", "sony_tws", "sony_wfc", "sony_ult_wear", "sony_ult_field1" },
            new string[] { "Bose", "bose_qc_ultra_earbuds2", "bose_qc_ultra_headphones2", "bose_ultra", "bose_soundlink_flex", "bose_soundlink_plus", "bose_soundlink_max" },
            new string[] { "JBL", "jbl_tune", "jbl_live_beam4", "jbl_tour3", "jbl_tour_one_m3", "jbl_go4", "jbl_flip7", "jbl_charge6", "jbl_xtreme4" },
            new string[] { "Soundcore", "soundcore_over", "soundcore_boom2", "soundcore_motion300", "soundcore_liberty5pro", "soundcore_tws" },
            new string[] { "小米 / Redmi", "xiaomi_sound_party", "xiaomi_sound_outdoor", "xiaomi_buds5pro", "xiaomi_buds6", "xiaomi_buds", "redmi_buds8pro", "redmi_buds6pro" },
            new string[] { "华为 / 荣耀", "freebuds_6i", "freebuds_pro5", "freeclip2", "freeclip", "freebuds_pro" },
            new string[] { "三星 / 手机品牌", "galaxy_buds4pro", "galaxy_buds3", "galaxy_buds3fe", "galaxy_buds3_std", "oppo_enco_x4", "oppo_enco_air4pro", "nothing_ear3", "nothing_ear2024", "nothing_ear", "pixel_buds_pro2", "oneplus_buds4", "oneplus_buds3" },
            new string[] { "其他耳机", "sennheiser_mtw5", "sennheiser_mtw4", "sennheiser_m4", "technics_az100", "technics_az80", "nothing_headphone1", "marshall_monitor3", "marshall_major", "bw_pi8", "bw_px8s2", "bo_h100", "edifier_neobuds_planar", "edifier_w820nb", "qcy_melobuds", "budget_tws" },
            new string[] { "音箱 / 通用", "marshall", "marshall_middleton", "marshall_willen", "ue_wonderboom4", "speaker_portable", "generic_headphone", "generic_speaker" },
        };

        private static Dictionary<string, EqDeviceProfile> DeviceProfileMap;

        private static Dictionary<string, EqDeviceProfile> BuildDeviceProfileMap()
        {
            var map = new Dictionary<string, EqDeviceProfile>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < DeviceProfiles.Count; i++)
            {
                EqDeviceProfile p = DeviceProfiles[i];
                if (p != null && !string.IsNullOrEmpty(p.Id)) map[p.Id] = p;
            }
            return map;
        }

        public static EqDeviceProfile FindDeviceProfile(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (DeviceProfileMap == null) DeviceProfileMap = BuildDeviceProfileMap();
            EqDeviceProfile p;
            return DeviceProfileMap.TryGetValue(id, out p) ? p : null;
        }

        /// <summary>把输出设备名归一化成小写、无空格/连字符/括号的匹配键。</summary>
        public static string NormalizeDeviceKey(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = char.ToLowerInvariant(s[i]);
                if (char.IsWhiteSpace(c) || c == '-' || c == '_' || c == '(' || c == ')' ||
                    c == '（' || c == '）' || c == '/' || c == '.' || c == '·' || c == ':' || c == '：')
                    continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>根据 waveOut 输出设备名匹配设备适配档案；未识别返回 null（不会误套通用曲线）。</summary>
        public static EqDeviceProfile MatchDeviceProfile(string deviceName)
        {
            string key = NormalizeDeviceKey(deviceName);
            if (key.Length == 0) return null;
            for (int i = 0; i < DeviceProfiles.Count; i++)
            {
                EqDeviceProfile p = DeviceProfiles[i];
                if (p == null || p.Keywords == null || p.Keywords.Length == 0) continue;
                for (int k = 0; k < p.Keywords.Length; k++)
                {
                    string kw = p.Keywords[k];
                    if (!string.IsNullOrEmpty(kw) && key.IndexOf(kw, StringComparison.Ordinal) >= 0) return p;
                }
            }
            return null;
        }
    }
}
