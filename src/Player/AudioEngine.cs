// 播放引擎：WPF MediaPlayer 封装（WinForms 里用 WPF 播放器是唯一不需要第三方解码器的可靠方案）。
// 负责：开流 / 暂停 / seek / 音量 / 结束与失败事件 / 失败重试 / 位置轮询。
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using MVPlayerNative.Core;
using MVPlayerNative.Platforms;

namespace MVPlayerNative.Player
{
    internal enum PlayState { Idle, Opening, Playing, Paused, Failed }

    internal sealed class AudioEngine : IDisposable
    {
        // MediaPlayer 是延迟创建的：直接在内核里 new 会触发 WMP 的 COM 初始化，
        // 而这台机器装了一堆蓝牙音频设备（Xiaomi/HUAWEI 好几个），COM 枚举它们要等
        // 两分多钟超时，表现就是「程序启动了但窗口两分钟不出来」。
        // 所以构造 AudioEngine 时不碰它，等真正第一次要播放（或预热）时再建。
        private MediaPlayer _mpCore;
        private bool _mpEventsHooked;
        private MediaPlayer _mp
        {
            get
            {
                if (_mpCore == null)
                {
                    _mpCore = new MediaPlayer();
                    _mpCore.Volume = _volume;
                    if (!_mpEventsHooked)
                    {
                        _mpEventsHooked = true;
                        _mpCore.MediaOpened += OnOpened;
                        _mpCore.MediaEnded += OnEnded;
                        _mpCore.MediaFailed += OnFailed;
                        _mpCore.BufferingStarted += (s, e) => { };
                    }
                }
                return _mpCore;
            }
        }

        // ---- 可选 WASAPI 后端（实验）----
        // _useWasapi 为 false 时下面这些东西全是 null，所有方法走原来的 MediaPlayer 路径，零风险。
        private bool _useWasapi;
        // ---- waveOut 后端（winmm，PCM 直推）----
        private bool _useWaveOut;
        private bool _waveFallback;
        private int _preferredWaveDev = -1;   // -1=系统默认；否则 waveOut 设备索引
        private volatile WaveOutPlayer _wp;
        private volatile bool _wpStop = true;
        private volatile bool _wpPaused;
        private bool _wpEnded;
        private bool _wpDrained;
        private long _wpDurMs;
        private long _wpPosBase;
        private long _wpPlayed;
        private int _wpTick0;
        private int _wpChunks;
        private int _wpUnderRun;
        private int _wpUnderRunLastTick;
        private readonly object _wpGate = new object();
        // 串行化「开流 / seek / 停止 / 切输出设备」这几个生命周期操作，
        // 防止后台蓝牙设备切换与 UI 切歌同时改 _wp/_mfDec。
        private readonly object _lifecycleGate = new object();
        private MfDecoder _mfDec;

        // ---- PCM 预取环形缓冲（网络抖动与解码延迟隔离）----
        // 解码线程提前把未来 ~10 秒的 16bit PCM 解出来放进环形缓冲，waveOut 音频线程只从内存里取；
        // 这样即使 CDN 偶发卡顿或系统瞬时卡顿，播放也不会因为拿不到下一块数据而出现“咔哒/爆音/电流声”。
        private const int PcmRingBytes = 2 * 1024 * 1024;
        private const int PcmChunkBytes = 4096;
        private byte[] _pcmRing = new byte[PcmRingBytes];
        private int _pcmReadPos, _pcmWritePos, _pcmCount;
        private int _pcmGen;
        private volatile bool _pcmEof;
        private string _pcmError = "";
        private Thread _pcmThread;
        private readonly object _pcmLock = new object();
        // seek 合并队列：UI 线程只登记目标位置，真正的停顿/定位/重开预取全部放到后台线程，
        // 连续拖点进度条不会卡住 UI 线程，也不会因为预取线程正持着解码器锁而互相死等。
        private readonly object _seekLock = new object();
        private long _seekReqMs;
        private bool _seekReqHas;
        private int _seekReqGen;
        private long _seekDisplayMs = -1;
        private Thread _seekWorker;
        private volatile int _streamGen;
        private WasapiOut _wo;
        private volatile bool _wStop;
        private long _wPosBaseMs;       // seek 后的基准位置
        private long _wPlayedMs;        // 自上次 seek 起已播放的毫秒
        private bool _wPaused;
        private double _wVol = 0.85;
        private double _rtVol = 0.85;
        private readonly object _gate = new object();

        public event Action<Exception> Failed;
        public event Action Ended;
        public event Action Opened;
        /// <summary>系统媒体键（WM_APPCOMMAND）：PlayPause / Next / Prev / Stop。UI 层在这里挂队列操作。</summary>
        public event Action<MediaCommand> MediaCommandReceived;

        private double _volume = 0.85;
        private PlayState _state = PlayState.Idle;
        private string _currentUrl = "";
        private int _openSeq;

        public AudioEngine()
        {
            // 故意不在这里碰 MediaPlayer（见字段说明），第一次访问 _mp 时才会真正创建。
        }

        /// <summary>关闭 MediaPlayer（没创建过就什么都不做，避免为了 Close 而触发那两分钟的 COM 初始化）。</summary>
        private void CloseMp()
        {
            if (_mpCore == null) return;
            try { _mpCore.Close(); } catch { }
        }

        public PlayState State { get { return _state; } }
        public string CurrentUrl { get { return _currentUrl; } }

        public double Volume
        {
            get { return _volume; }
            set
            {
                _volume = Math.Max(0, Math.Min(1, value));
                _wVol = _volume;
                _rtVol = _volume;
                if (_wo != null) _wo.Gain = (float)_volume;
                if (_wp != null) _wp.Volume = (int)Math.Round(_volume * 100);
                // 只更新已经创建过的 MediaPlayer：音量变化绝不能反向触发 COM/WMP 初始化。
                if (_mpCore != null) { try { _mpCore.Volume = _volume; } catch { } }
            }
        }

        /// <summary>播放/暂停时做淡入淡出用的瞬时音量（不影响 _volume 记忆值）。</summary>
        public void SetRealtimeVolume(double v)
        {
            _rtVol = Math.Max(0, Math.Min(1, v));
            if (_wo != null) _wo.Gain = (float)_rtVol;
            if (_mpCore != null) { try { _mpCore.Volume = Math.Max(0, Math.Min(1, v)); } catch { } }
        }

        public TimeSpan Position
        {
            get
            {
                if (_useWaveOut) return TimeSpan.FromMilliseconds(WavePositionMs());
                if (_useWasapi)
                {
                    long ms = WasapiPositionMs();
                    return TimeSpan.FromMilliseconds(ms);
                }
                try { return _mp.Position; } catch { return TimeSpan.Zero; }
            }
            set
            {
                if (_useWaveOut) { EnqueueWaveSeek((long)value.TotalMilliseconds); return; }
                if (_useWasapi) { WasapiSeek((long)value.TotalMilliseconds); return; }
                try { _mp.Position = value; } catch { }
            }
        }

        public TimeSpan Duration
        {
            get
            {
                if (_useWaveOut) return TimeSpan.FromMilliseconds(_wpDurMs);
                if (_useWasapi) return TimeSpan.FromMilliseconds(_wDurMs);
                try
                {
                    if (_mp.NaturalDuration.HasTimeSpan) return _mp.NaturalDuration.TimeSpan;
                }
                catch { }
                return TimeSpan.Zero;
            }
        }

        public double PositionSec
        {
            get { var p = Position; return p.TotalSeconds; }
            set { try { Position = TimeSpan.FromSeconds(value < 0 ? 0 : value); } catch { } }
        }

        public double DurationSec { get { return Duration.TotalSeconds; } }

        /// <summary>偏好的 waveOut 输出设备（-1=系统默认）。下次打开流时生效。</summary>
        public int PreferredOutputDeviceId
        {
            get { return _preferredWaveDev; }
            set { _preferredWaveDev = value; }
        }

        /// <summary>当前是否真正运行在 waveOut 后端（失败回退 MediaPlayer 后为 false）。</summary>
        public bool IsWaveOut
        {
            get { return _useWaveOut; }
        }

        /// <summary>选择输出后端：0=内置 MediaPlayer，1=WASAPI（实验），2=waveOut 自渲染（支持均衡器）。</summary>
        public void SetBackend(int backend)
        {
            _useWasapi = backend == 1;
            _useWaveOut = backend == 2;
            _waveFallback = false;
        }

        /// <summary>当前实际输出设备名（waveOut 已打开时为驱动名，否则按偏好解析）。</summary>
        public string CurrentOutputDeviceName
        {
            get
            {
                try
                {
                    if (_wp != null && !string.IsNullOrEmpty(_wp.DeviceName))
                        return _wp.DeviceName;
                }
                catch { }
                return AudioDevices.DisplayName(_preferredWaveDev, null);
            }
        }

        /// <summary>
        /// 运行时切换输出设备：
        ///  - 正在 waveOut 播放/暂停时，保留解码器与 PCM 环形缓冲，只轻量替换 waveOut 设备句柄（无缝，不重新联网开流）；
        ///  - 空闲或当前是内置/WASAPI 时，按原逻辑记录偏好，必要时切回 waveOut 重开流。
        /// 返回 false 表示未能即时切换（偏好已保存，可重启生效）。
        /// </summary>
        public bool SwitchOutputDevice(int id, out string error)
        {
            lock (_lifecycleGate)
            {
                error = "";
                _preferredWaveDev = id;

                string url = _currentUrl;
                bool hasUrl = !string.IsNullOrEmpty(url);
                long posMs = 0;
                bool wasPlaying = false;
                if (hasUrl)
                {
                    try { posMs = (long)Position.TotalMilliseconds; }
                    catch { }
                    wasPlaying = (_state == PlayState.Playing);
                }

                // 具体设备只能由 waveOut 按索引打开；内置/WASAPI 走系统默认端点。回退态下切设备也重新启用 waveOut。
                if ((id >= 0 || _waveFallback) && !_useWaveOut)
                {
                    _useWasapi = false;
                    _useWaveOut = true;
                    _waveFallback = false;
                }

                if (!_useWaveOut)
                {
                    error = "当前音频后端不支持即时切换，已保存，重启程序后生效";
                    return false;
                }

                if (!hasUrl) return true; // 下次播放时用新设备

                // 已停止 / 播放失败：只记偏好即可，绝不把旧歌重新拉起来。
                if (_state == PlayState.Idle || _state == PlayState.Failed) return true;

                // 已到流末尾（尾部缓冲正在排空）：旧输出还活着就让它把尾音播完；只记偏好，下次播放走新设备。
                WaveOutPlayer curWp;
                MfDecoder curDec;
                lock (_wpGate) { curWp = _wp; curDec = _mfDec; }
                if (_wpEnded && (curWp == null || !curWp.IsDeviceLost)) return true;
                if (curWp != null && curDec != null && !_wpStop && !_wpEnded)
                {
                    string keepErr;
                    if (SwitchWaveDeviceKeepStream(id, false, out keepErr)) return true;
                    error = keepErr;
                    Log.Warn("[audio] 轻量切换输出设备失败：" + keepErr);
                    // 旧输出还活着：保留当前播放；旧输出已失效则继续走下面的重开兜底，别守着死句柄静音。
                    WaveOutPlayer still;
                    lock (_wpGate) { still = _wp; }
                    if (still != null && !still.IsDeviceLost) return false;
                }

                // 兜底路径（原本的实现）：WaveOpen 内部会先 WaveStop 再重开并 seek。
                WaveOpen(url, false);

                if (!_useWaveOut || _wp == null)
                {
                    error = "切换到该输出设备失败，已回退到默认输出";
                    if (wasPlaying) { try { Play(); } catch { } }
                    return false;
                }

                try { WaveSeekCoreLocked(posMs); } catch { }
                if (wasPlaying) WavePlay();
                else WavePause();
                return true;
            }
        }

        /// <summary>
        /// 保留当前解码器 / PCM 环形缓冲 / EQ 状态，只把 waveOut 播放句柄换到新设备。
        /// 先在新设备上以暂停态打开候选播放器（期间旧设备继续出声），打开成功后再原子换主，
        /// 这样蓝牙握手慢或目标设备临时打不开都不会提前中断当前播放。
        /// 必须在 _lifecycleGate 内调用。
        /// </summary>
        private bool SwitchWaveDeviceKeepStream(int id, bool force, out string error)
        {
            error = "";
            MfDecoder dec;
            WaveOutPlayer oldWp;
            int target = id >= 0 ? id : WaveOutPlayer.PickDevice();
            string targetName = WaveOutPlayer.DeviceNameOf(target);

            lock (_wpGate)
            {
                oldWp = _wp;
                dec = _mfDec;
                if (dec == null || _wpStop || _wpEnded)
                {
                    error = "当前没有可保留的 waveOut 流";
                    return false;
                }
                // 同一台设备（索引和驱动名都一致）且句柄未失效：无需切换，避免重复重开造成顿音。
                if (oldWp != null && !force && !oldWp.IsDeviceLost
                    && IsSameOutput(oldWp, target, targetName))
                {
                    _preferredWaveDev = id;
                    return true;
                }
            }

            // 1) 候选播放器先暂停打开：旧设备在此期间继续正常播放。
            string openErr;
            WaveOutPlayer cand = CreatePausedCandidate(id, out openErr);
            int finalId = id;
            if (cand == null && id != AudioDevices.DefaultId)
            {
                int defTarget = WaveOutPlayer.PickDevice();
                string defName = WaveOutPlayer.DeviceNameOf(defTarget);
                bool oldIsSameDefault = oldWp != null && !oldWp.IsDeviceLost
                    && IsSameOutput(oldWp, defTarget, defName);
                if (oldIsSameDefault)
                {
                    // 旧输出本来就在系统默认设备上且还能用：直接保留，不做无意义的重开。
                    error = openErr;
                    return false;
                }
                Log.Warn("[audio] 打开目标设备失败：" + openErr + "，尝试退回系统默认输出");
                string fallbackErr;
                cand = CreatePausedCandidate(AudioDevices.DefaultId, out fallbackErr);
                finalId = AudioDevices.DefaultId;
                if (cand == null)
                {
                    error = string.IsNullOrEmpty(openErr) ? fallbackErr : openErr;
                    return false;
                }
            }
            else if (cand == null)
            {
                error = openErr;
                return false;
            }

            // 2) 原子换主：结算旧设备已播放时间与队列里将被丢弃的毫秒数，再切换指针。
            int queuedMs = 0;
            WaveOutPlayer prev = null;
            bool desiredPlaying = _state == PlayState.Playing;
            lock (_wpGate)
            {
                if (_wpStop || !ReferenceEquals(_mfDec, dec))
                {
                    cand.Close();
                    error = "播放已停止";
                    return false;
                }
                prev = _wp;
                if (prev != null && oldWp != null && !ReferenceEquals(prev, oldWp))
                {
                    cand.Close();
                    error = "播放状态已变化";
                    return false;
                }
                if (prev != null)
                {
                    desiredPlaying = _state == PlayState.Playing;
                    int now = Environment.TickCount;
                    if (!_wpPaused)
                    {
                        _wpPlayed += Math.Max(0, now - _wpTick0);
                        _wpTick0 = now;
                    }
                    if (!prev.IsDeviceLost)
                    {
                        try { queuedMs = prev.QueuedMs(); } catch { queuedMs = 0; }
                        // 旧设备队列里尚未播出的内容被丢弃，新设备从环形缓冲当前读位置继续；
                        // 位置补偿 queuedMs，保证进度条/歌词与切换后的声音对齐。
                        _wpPlayed += Math.Max(0, queuedMs);
                    }
                }
                _wp = cand;
                _wpEnded = false;   // 新设备从环形缓冲当前位置继续；若已到 EOF，NeedData 会再次触发排空
                _wpDrained = false;
                _wpPaused = !desiredPlaying;
                _wpTick0 = Environment.TickCount;
            }

            // 3) 旧设备静音后关闭；新设备恢复到原来的播放/暂停状态，并尽快开始出声。
            if (prev != null && !ReferenceEquals(prev, cand))
            {
                try { prev.Pause(); } catch { }
            }
            cand.Volume = (int)Math.Round(_volume * 100);
            if (desiredPlaying) { try { cand.Resume(); } catch { } }
            else { try { cand.Pause(); } catch { } }
            _preferredWaveDev = finalId;
            _state = desiredPlaying ? PlayState.Playing : PlayState.Paused;
            Log.Info("[audio] 无缝切换输出设备 -> " + cand.DeviceName + " (dev=" + cand.DeviceId
                + ", 保留解码缓冲, 补偿 " + queuedMs + "ms)");
            if (prev != null && !ReferenceEquals(prev, cand))
            {
                try { prev.Close(); } catch { }
            }
            return true;
        }

        private static bool IsSameOutput(WaveOutPlayer wp, int target, string targetName)
        {
            if (wp == null) return false;
            // 系统默认（WAVE_MAPPER）背后的实际端点会随系统默认设备变化而变化：每次显式切换
            // （蓝牙接入/断开后“跟随默认”、用户重选系统默认）都重新绑定，否则会被误判成同一设备而不动作。
            if (target == AudioDevices.DefaultId || wp.DeviceId == AudioDevices.DefaultId) return false;
            return wp.DeviceId == target
                && (string.IsNullOrEmpty(targetName) || targetName == wp.DeviceName);
        }

        /// <summary>在指定设备上以暂停态打开候选 waveOut 播放器；失败时自动释放，不触碰当前播放状态。</summary>
        private WaveOutPlayer CreatePausedCandidate(int id, out string error)
        {
            error = "";
            WaveOutPlayer wp = new WaveOutPlayer();
            WaveOutPlayer self = wp;
            wp.PreferredDeviceId = id;
            wp.NeedData = delegate(byte[] b, int f) { WaveOutNeedData(self, b, f); };
            wp.Drained = delegate { OnWaveDrained(self); };
            wp.DeviceLost = delegate { OnWaveDeviceLost(self); };
            bool opened = false;
            try { opened = wp.Open(_outRate, _outCh, true); }
            catch (Exception ex) { error = ex.Message; }
            if (!opened)
            {
                if (string.IsNullOrEmpty(error)) error = wp.LastError ?? "waveOutOpen 失败";
                try { wp.Close(); } catch { }
                return null;
            }
            return wp;
        }

        /// <summary>音频线程连续写入失败（蓝牙断开/设备拔出）：冻结进度时钟并后台切回系统默认输出。</summary>
        private void OnWaveDeviceLost(WaveOutPlayer owner)
        {
            if (owner == null) return;
            lock (_wpGate)
            {
                if (!ReferenceEquals(_wp, owner) || _wpStop) return;
                if (!_wpPaused)
                {
                    _wpPlayed += Math.Max(0, Environment.TickCount - _wpTick0);
                    _wpTick0 = Environment.TickCount;
                }
                _wpPaused = true;   // 停止进度时钟，避免设备失效期间进度虚跑
            }
            Log.Warn("[audio] 输出设备写入失败（可能已断开），自动切回系统默认输出");
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try
                {
                    // 蓝牙断开瞬间 winmm 设备列表可能还没刷新，允许短暂重试，避免又掉回整曲重开。
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        if (attempt > 0) { try { Thread.Sleep(250); } catch { } }
                        lock (_lifecycleGate)
                        {
                            if (_wpStop) return;
                            if (_wp != null && !ReferenceEquals(_wp, owner)) return; // 已被其它切换救活
                            _preferredWaveDev = AudioDevices.DefaultId;
                            string err;
                            if (SwitchWaveDeviceKeepStream(AudioDevices.DefaultId, true, out err))
                            {
                                Log.Info("[audio] 输出设备丢失自动恢复成功（第 " + (attempt + 1) + " 次尝试）");
                                return;
                            }
                            Log.Warn("[audio] 自动切回默认输出尝试 " + (attempt + 1) + " 失败：" + err);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("[audio] 自动恢复输出设备异常：" + ex.Message);
                }
            });
        }

        /// <summary>打开并播放一个流地址。seq 变化时旧的开门回调会被丢弃。startAtSec>0 时 waveOut 在预取线程里直接定位后再出声，避免先播开头再跳。</summary>
        public void Open(string url, bool autoPlay = true, double startAtSec = 0)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (startAtSec < 0 || double.IsNaN(startAtSec)) startAtSec = 0;
            lock (_lifecycleGate)
            {
                // 上一首 waveOut 打开失败只是该流临时回退 MediaPlayer；新的 Open 重新尝试 waveOut，
                // 避免一次偶发失败后整个进程永久丢失均衡器后端。
                if (_waveFallback)
                {
                    _waveFallback = false;
                    _useWaveOut = true;
                }
                OpenCore(url, autoPlay, startAtSec);
            }
        }

        private void OpenCore(string url, bool autoPlay, double startAtSec)
        {
            lock (_lifecycleGate)
            {
                if (_useWaveOut) { WaveOpen(url, autoPlay, startAtSec); return; }
                if (_useWasapi) { WasapiOpen(url, autoPlay); return; }
                var seq = Interlocked.Increment(ref _openSeq);
                _currentUrl = url;
                _state = PlayState.Opening;
                try
                {
                    CloseMp();
                    _mp.Open(new Uri(url, UriKind.Absolute));
                    if (autoPlay) _mp.Play();
                }
                catch (Exception ex)
                {
                    Log.Error("打开音频失败 " + NetSession.Trim(url), ex);
                    _state = PlayState.Failed;
                    Safe(Failed, ex);
                }
            }
        }

        public void Play()
        {
            if (_useWaveOut) { WavePlay(); return; }
            if (_useWasapi) { WasapiPlay(); return; }
            try
            {
                _mp.Play();
                if (_state != PlayState.Opening) _state = PlayState.Playing;
            }
            catch (Exception ex) { Log.Warn("play 失败：" + ex.Message); }
        }

        public void Pause()
        {
            if (_useWaveOut) { WavePause(); return; }
            if (_useWasapi) { WasapiPause(); return; }
            try
            {
                _mp.Pause();
                if (_state == PlayState.Playing) _state = PlayState.Paused;
            }
            catch (Exception ex) { Log.Warn("pause 失败：" + ex.Message); }
        }

        public void Stop()
        {
            if (_useWaveOut) { WaveStop(); return; }
            if (_useWasapi) { WasapiStop(); return; }
            try { _mp.Stop(); } catch { }
            _state = PlayState.Idle;
        }

        public void Close()
        {
            if (_useWaveOut) { WaveStop(); return; }
            if (_useWasapi) { WasapiStop(); return; }
            try { CloseMp(); } catch { }
            _currentUrl = "";
            _state = PlayState.Idle;
        }

        /// <summary>
        /// 处理 WndProc 收到的 WM_APPCOMMAND（媒体键 / 耳机线控 / 键盘多媒体键）。
        /// 返回 true 表示这条消息已被消费：调用方应当 <c>m.Result = (IntPtr)1; return;</c>，不要再交给 base.WndProc
        /// （否则 DefWindowProc 会把它翻译成 WM_KEYDOWN，同一个按键触发两次）。
        /// Stop / Pause / 暂停态下的 Play 引擎自己就能做；PlayPause / Next / Prev 依赖队列，只发事件。
        /// </summary>
        public bool HandleAppCommandMessage(IntPtr lParam)
        {
            MediaCommand cmd = MediaKey.Map(MediaKey.CommandFromLParam(lParam));
            if (cmd == MediaCommand.None) return false;

            if (cmd == MediaCommand.Stop)
            {
                Stop();
            }
            else if (cmd == MediaCommand.Pause)
            {
                Pause();
            }
            else if (cmd == MediaCommand.Play)
            {
                if (_state == PlayState.Paused) Play();
            }

            var h = MediaCommandReceived;
            if (h != null)
            {
                try { h(cmd); } catch (Exception ex) { Log.Error("媒体键回调异常", ex); }
            }
            return true;
        }

        private void OnOpened(object s, EventArgs e)
        {
            _state = PlayState.Playing;
            Safe(Opened, null);
        }

        private void OnEnded(object s, EventArgs e)
        {
            _state = PlayState.Idle;
            Safe(Ended, null);
        }

        private void OnFailed(object s, ExceptionEventArgs e)
        {
            var ex = e.ErrorException ?? new Exception("媒体加载失败");
            Log.Warn("MediaFailed: " + ex.Message + " url=" + NetSession.Trim(_currentUrl));
            _state = PlayState.Failed;
            Safe(Failed, ex);
        }

        private static void Safe(Action a, object _)
        {
            if (a == null) return;
            try { a(); } catch (Exception ex) { Log.Error("事件回调异常", ex); }
        }

        private static void Safe(Action<Exception> a, Exception ex)
        {
            if (a == null) return;
            try { a(ex); } catch (Exception e2) { Log.Error("事件回调异常", e2); }
        }

        // ================== WASAPI 后端（实验）==================
        // 设计要点：
        //  - 解码（MfDecoder）和输出（WasapiOut）都是拉模式，设备要数据时回调里读一块 PCM，天然对齐；
        //  - 进度用「seek 基准 + 自上次 seek 起的播放时长」推算，不依赖解码器的内部时钟；
        //  - 任何一步失败都回退到 MediaPlayer，不让用户没声音。

        private long _wDurMs;
        private long _wTick0;
        private bool _wEnded;
        private readonly object _wGate = new object();

        // ================= 十段均衡 + 音质后优化 =================
        // 只有 WASAPI / waveOut 后端能插 DSP；内置 MediaPlayer 没有 PCM 出口，设成内置时均衡/后优化不生效。
        private readonly Equalizer _eq = new Equalizer();
        private readonly AudioEnhancer _post = new AudioEnhancer();
        private int _outRate = 48000;
        private int _outCh = 2;
        private bool _eqOn;
        private bool _postWanted;
        private readonly float[] _eqGains = new float[Equalizer.Bands];

        /// <summary>把均衡设置同步到当前输出后端（MainForm 在设置变化时调用）。</summary>
        public void SyncEq(bool enabled, float[] gainsDb)
        {
            _eqOn = enabled;
            if (gainsDb != null)
            {
                int n = gainsDb.Length < Equalizer.Bands ? gainsDb.Length : Equalizer.Bands;
                for (int i = 0; i < n; i++) _eqGains[i] = gainsDb[i];
            }
            _eq.Configure(_outRate, _outCh, _eqOn, _eqGains);
        }

        /// <summary>
        /// 音质后优化开关：MainForm 按「用户开启 + 当前流是有损/低码率源」传入。
        /// 只影响自渲染 PCM 通路，无损源直通。
        /// </summary>
        public void SyncPostEnhance(bool enabled)
        {
            _postWanted = enabled;
            _post.Configure(_outRate, _outCh, enabled);
        }

        // ================= waveOut 后端 =================

        private void WaveOpen(string url, bool autoPlay, double startAtSec = 0)
        {
            WaveStop();
            MfDecoder dec = null;
            WaveOutPlayer wp = null;
            try
            {
                dec = new MfDecoder();
                dec.Open(url, 0, 0);
                if (!dec.PcmOk)
                    throw new InvalidOperationException("解码器无法输出未压缩 PCM");

                long startMs = startAtSec > 0.5 ? (long)Math.Round(startAtSec * 1000.0) : 0;
                long durMs0 = dec.DurationHns / 10000;
                if (startMs > 0 && durMs0 > 0)
                {
                    if (startMs >= durMs0 - 1500) startMs = 0;
                    else if (startMs > durMs0) startMs = durMs0;
                }
                else if (startMs > 0 && durMs0 <= 0) startMs = 0;

                int rate = dec.SampleRate > 0 ? dec.SampleRate : 44100;
                int ch = dec.Channels > 0 ? dec.Channels : 2;
                wp = new WaveOutPlayer();
                WaveOutPlayer self = wp;
                wp.NeedData = delegate(byte[] b, int f) { WaveOutNeedData(self, b, f); };
                wp.Drained = delegate { OnWaveDrained(self); };
                wp.DeviceLost = delegate { OnWaveDeviceLost(self); };
                wp.PreferredDeviceId = _preferredWaveDev;

                // 先发布流状态并启动预取，再让 waveOut 线程开始拉数据：
                // 保证设备拿到的第一块就是真实 PCM（不是“解码器还没就绪”补的静音）。
                _currentUrl = url;
                lock (_wpGate)
                {
                    _mfDec = dec;
                    _wp = wp;
                    _wpDurMs = durMs0;
                    _wpPosBase = startMs;
                    _wpPlayed = 0;
                    _wpTick0 = Environment.TickCount;
                    _wpStop = false;
                    _wpEnded = false;
                    _wpDrained = false;
                    _wpPaused = !autoPlay;
                }
                _outRate = rate;
                _outCh = ch;
                _eq.Configure(_outRate, _outCh, _eqOn, _eqGains);
                _eq.Reset();   // 新流清空滤波器历史，避免上一首尾态带入新歌产生瞬态
                _post.Configure(_outRate, _outCh, _postWanted);
                _post.Reset();
                StartPcmPrefetch(dec, startMs > 0 ? startMs : -1);

                if (!wp.Open(rate, ch, !autoPlay))
                    throw new InvalidOperationException("waveOutOpen 失败：" + wp.LastError);

                wp.Volume = (int)Math.Round(_volume * 100);
                _state = autoPlay ? PlayState.Playing : PlayState.Paused;
                if (_wpDurMs <= 0) Log.Warn("[waveout] 解码器未给出时长，进度将按已播时间显示");
                Log.Info("[waveout] 已切到 waveOut 后端：" + rate + "Hz/" + ch + "ch dur=" + _wpDurMs + "ms");
                Safe(Opened, null);
            }
            catch (Exception ex)
            {
                Log.Warn("[waveout] 打开失败，回退 MediaPlayer：" + ex.Message);
                _wpStop = true;
                bool prefetchExited = StopPcmPrefetch();
                lock (_wpGate)
                {
                    if (ReferenceEquals(_wp, wp)) { _wp = null; _mfDec = null; }
                }
                if (wp != null) { try { wp.Close(); } catch { } }
                if (dec != null)
                {
                    if (prefetchExited) { try { dec.Dispose(); } catch { } }
                    else DisposeDecoderLater(dec);
                }
                _useWaveOut = false;
                _waveFallback = true;
                _state = PlayState.Idle;
                OpenCore(url, autoPlay, 0);
            }
        }

        // ---------- PCM 预取线程 ----------

        private void StartPcmPrefetch(MfDecoder dec, long seekMs = -1, bool reopenBusy = false)
        {
            int gen;
            lock (_pcmLock)
            {
                _pcmGen++;
                gen = _pcmGen;
                _pcmReadPos = 0;
                _pcmWritePos = 0;
                _pcmCount = 0;
                _pcmEof = false;
                _pcmError = "";
                Monitor.PulseAll(_pcmLock);
            }
            var th = new Thread(delegate() { PcmPrefetchLoop(dec, gen, seekMs, reopenBusy); });
            th.IsBackground = true;
            th.Name = "MVPlayer-PcmPrefetch";
            try { th.Priority = ThreadPriority.AboveNormal; } catch { }
            lock (_pcmLock)
            {
                if (gen == _pcmGen) _pcmThread = th;
            }
            th.Start();
            // 预取启动不再逐曲打印日志，避免高频刷盘。
        }

        /// <summary>停掉当前预取线程。返回 true 表示它已经退出（解码器可安全复用/释放），
        /// false 表示它还卡在网络读取里（此时不要再碰旧解码器，更不能 Dispose 阻塞 UI）。</summary>
        private bool StopPcmPrefetch()
        {
            Thread th;
            lock (_pcmLock)
            {
                _pcmGen++;
                _pcmReadPos = 0;
                _pcmWritePos = 0;
                _pcmCount = 0;
                _pcmEof = true;
                th = _pcmThread;
                _pcmThread = null;
                Monitor.PulseAll(_pcmLock);
            }
            bool joined = true;
            if (th != null && th != Thread.CurrentThread)
            {
                try { joined = th.Join(350); } catch { joined = false; }
            }
            return joined;
        }

        private static void DisposeDecoderLater(MfDecoder d)
        {
            if (d == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { d.Dispose(); } catch { }
            });
        }

        private static bool TrySeekDecoder(MfDecoder d, long ms)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { if (d.SeekMs(ms)) return true; }
                catch (Exception ex) { MVPlayerNative.Core.Log.Warn("[mffmt] seek 异常：" + ex.Message); }
                Thread.Sleep(40 + attempt * 40);
            }
            return false;
        }

        private void FailPcmPrefetch(int gen, string error)
        {
            lock (_pcmLock)
            {
                if (gen == _pcmGen)
                {
                    _pcmError = error ?? "";
                    _pcmEof = true;
                    Monitor.PulseAll(_pcmLock);
                }
            }
        }

        private void PcmPrefetchLoop(MfDecoder dec, int gen, long seekMs, bool reopenBusy)
        {
            MfDecoder loopDec = dec;
            try
            {
                if (reopenBusy)
                {
                    // 旧预取还卡在网络 Read 里、正拿着旧解码器的 _ioGate：
                    // 绝不能再排进旧解码器里等锁（网络卡 30 秒就会跟着静音 30 秒），
                    // 直接另开一条新解码连接定位，再原子换掉 _mfDec；旧解码器等旧线程退出后自行释放。
                    MfDecoder nd = null;
                    try
                    {
                        string url = _currentUrl;
                        if (string.IsNullOrEmpty(url)) { FailPcmPrefetch(gen, "seek_no_url"); return; }
                        nd = new MfDecoder();
                        nd.Open(url, 0, 0);
                        if (!nd.PcmOk) throw new InvalidOperationException("解码器无法输出 PCM");
                    }
                    catch (Exception ex)
                    {
                        if (nd != null) { try { nd.Dispose(); } catch { } }
                        MVPlayerNative.Core.Log.Warn("[waveout] 定位时重建解码器失败：" + ex.Message);
                        FailPcmPrefetch(gen, "seek_reopen_failed");
                        return;
                    }

                    bool okTarget = true;
                    if (seekMs >= 0)
                    {
                        okTarget = TrySeekDecoder(nd, seekMs);
                        if (!okTarget)
                        {
                            MVPlayerNative.Core.Log.Warn("[waveout] 定位 " + seekMs + "ms 失败，回退从头播放");
                            if (!TrySeekDecoder(nd, 0))
                            {
                                try { nd.Dispose(); } catch { }
                                FailPcmPrefetch(gen, "seek_failed");
                                return;
                            }
                        }
                    }
                    MfDecoder oldDec = loopDec;
                    bool stale = false;
                    bool swapped = false;
                    lock (_wpGate)
                    {
                        if (_wpStop || !ReferenceEquals(_mfDec, oldDec)) stale = true;
                        else
                        {
                            _mfDec = nd;
                            dec = nd;
                            loopDec = nd;
                            swapped = true;
                            if (seekMs >= 0 && !okTarget)
                            {
                                _wpPosBase = 0;
                                _wpPlayed = 0;
                                _wpTick0 = Environment.TickCount;
                            }
                        }
                    }
                    if (stale) { try { nd.Dispose(); } catch { } return; }
                    if (swapped) DisposeDecoderLater(oldDec);
                }
                else if (seekMs >= 0)
                {
                    // 旧预取已退出：复用同一条解码器直接定位（快且不用重新握手）。
                    bool ok = TrySeekDecoder(dec, seekMs);
                    if (!ok)
                    {
                        MVPlayerNative.Core.Log.Warn("[waveout] 定位 " + seekMs + "ms 失败，回退从头播放");
                        bool ok0 = TrySeekDecoder(dec, 0);
                        if (ok0)
                        {
                            lock (_wpGate)
                            {
                                _wpPosBase = 0;
                                _wpPlayed = 0;
                                _wpTick0 = Environment.TickCount;
                            }
                        }
                        else
                        {
                            MfDecoder fresh = null;
                            try
                            {
                                string url = _currentUrl;
                                if (!string.IsNullOrEmpty(url))
                                {
                                    fresh = new MfDecoder();
                                    fresh.Open(url, 0, 0);
                                    if (!fresh.PcmOk) { fresh.Dispose(); fresh = null; }
                                }
                            }
                            catch (Exception ex)
                            {
                                MVPlayerNative.Core.Log.Warn("[waveout] 重建解码器失败：" + ex.Message);
                                fresh = null;
                            }
                            if (fresh != null)
                            {
                                MfDecoder old = null;
                                bool swapped = false;
                                lock (_wpGate)
                                {
                                    if (!_wpStop && ReferenceEquals(_mfDec, dec))
                                    {
                                        old = _mfDec;
                                        _mfDec = fresh;
                                        dec = fresh;
                                        loopDec = fresh;
                                        _wpPosBase = 0;
                                        _wpPlayed = 0;
                                        _wpTick0 = Environment.TickCount;
                                        swapped = true;
                                    }
                                }
                                if (swapped)
                                {
                                    try { old.Dispose(); } catch { }
                                    ok0 = true;
                                }
                                else { try { fresh.Dispose(); } catch { } }
                            }
                            if (!ok0)
                            {
                                FailPcmPrefetch(gen, "seek_failed");
                                return;
                            }
                        }
                    }
                    lock (_pcmLock) { if (gen != _pcmGen) return; }
                }

                int ba = dec.BlockAlign > 0 ? dec.BlockAlign : 4;
                int chunk = (PcmChunkBytes / ba) * ba;
                if (chunk < ba) chunk = ba;
                byte[] tmp = new byte[chunk];

                while (true)
                {
                    lock (_pcmLock)
                    {
                        if (gen != _pcmGen) return;
                        // 缓冲满就等消费；被 seek/切歌唤醒后立刻按代数退出。
                        while (gen == _pcmGen && PcmRingBytes - _pcmCount < chunk)
                            Monitor.Wait(_pcmLock, 100);
                        if (gen != _pcmGen) return;
                    }

                    int n;
                    try { n = dec.Read(tmp, 0, chunk); }
                    catch (Exception ex)
                    {
                        MVPlayerNative.Core.Log.Warn("[pcm] 预取读取异常 gen=" + gen + "：" + ex.Message);
                        FailPcmPrefetch(gen, ex.Message);
                        return;
                    }
                    if (ba > 1) n -= n % ba;

                    lock (_pcmLock)
                    {
                        if (gen != _pcmGen) return;   // seek 后旧线程读出来的数据直接丢弃
                        if (n <= 0)
                        {
                            if (dec.LastHr != 0)
                                MVPlayerNative.Core.Log.Warn("[pcm] 读取中断 hr=0x" + dec.LastHr.ToString("X8"));
                            _pcmEof = true;
                            Monitor.PulseAll(_pcmLock);
                            // 到达流末尾由 waveOut 排空逻辑接管，无需额外日志。
                            return;
                        }
                        int first = Math.Min(n, PcmRingBytes - _pcmWritePos);
                        Buffer.BlockCopy(tmp, 0, _pcmRing, _pcmWritePos, first);
                        if (n > first) Buffer.BlockCopy(tmp, first, _pcmRing, 0, n - first);
                        _pcmWritePos = (_pcmWritePos + n) % PcmRingBytes;
                        _pcmCount += n;
                        Monitor.PulseAll(_pcmLock);
                    }
                }
            }
            finally
            {
                // 被 seek/切歌/重开淘汰掉的旧解码器由最后一个还持有它的预取线程收尾释放，
                // 避免在 UI 线程 Dispose 时卡在网络读锁上。
                bool stale;
                lock (_pcmLock) { stale = gen != _pcmGen; }
                if (stale)
                {
                    bool isCurrent;
                    lock (_wpGate) { isCurrent = ReferenceEquals(_mfDec, loopDec); }
                    if (!isCurrent) { try { loopDec.Dispose(); } catch { } }
                }
            }
        }

        private int PcmRingTake(byte[] dst, int offset, int count)
        {
            int first = Math.Min(count, PcmRingBytes - _pcmReadPos);
            Buffer.BlockCopy(_pcmRing, _pcmReadPos, dst, offset, first);
            if (count > first) Buffer.BlockCopy(_pcmRing, 0, dst, offset + first, count - first);
            _pcmReadPos = (_pcmReadPos + count) % PcmRingBytes;
            _pcmCount -= count;
            return count;
        }

        private void OnWaveDrained(WaveOutPlayer owner)
        {
            lock (_wpGate)
            {
                if (!ReferenceEquals(_wp, owner) || _wpStop || _wpDrained) return;
                _wpDrained = true;
            }
            _state = PlayState.Idle;
            MVPlayerNative.Core.Log.Info("[waveout] 设备缓冲播完，触发 Ended");
            Safe(Ended, null);
        }

        /// <summary>waveOut 音频线程取数据：只读内存环形缓冲，不再直接碰网络解码。</summary>
        private void WaveOutNeedData(WaveOutPlayer owner, byte[] buf, int frames)
        {
            var dec = _mfDec;
            if (owner == null || dec == null || _wpStop || !ReferenceEquals(_wp, owner))
            {
                Array.Clear(buf, 0, buf.Length);
                return;
            }
            int ech = dec.Channels > 0 ? dec.Channels : 2;
            int eba = dec.BlockAlign > 0 ? dec.BlockAlign : ech * 2;
            int want = frames * eba;
            if (want > buf.Length) want = (buf.Length / eba) * eba;
            int got = 0;
            bool eof = false;
            string err = "";

            lock (_pcmLock)
            {
                int gen = _pcmGen;
                while (got < want)
                {
                    if (_wpStop || _wpPaused || gen != _pcmGen || !ReferenceEquals(_wp, owner)) break;
                    int need = want - got;
                    if (_pcmCount >= need)
                    {
                        got += PcmRingTake(buf, got, need);
                        Monitor.PulseAll(_pcmLock);
                        continue;
                    }
                    if (_pcmEof)
                    {
                        if (_pcmCount > 0)
                        {
                            got += PcmRingTake(buf, got, Math.Min(_pcmCount, need));
                            Monitor.PulseAll(_pcmLock);
                        }
                        eof = true;
                        err = _pcmError ?? "";
                        break;
                    }
                    // 等待预取线程补数据；此时设备上通常还有多个缓冲在播，不会断音。
                    Monitor.Wait(_pcmLock, 30);
                }
            }

            if (got < want)
            {
                Array.Clear(buf, got, want - got);
                if (!eof && !_wpStop && !_wpPaused)
                {
                    _wpUnderRun++;
                    int nowTick = Environment.TickCount;
                    if (_wpUnderRun <= 3 || nowTick - _wpUnderRunLastTick > 2000)
                    {
                        _wpUnderRunLastTick = nowTick;
                        MVPlayerNative.Core.Log.Warn("[waveout] 供给不足补静音 got=" + got + "/" + want
                            + " ba=" + eba + " 累计=" + _wpUnderRun);
                    }
                }
            }
            if (got > 0)
            {
                // 十段均衡 → 低音质后优化：只处理真实有数据的部分，输出全部落在 got 字节内。
                _eq.Process(buf, got / eba, ech);
                _post.Process(buf, got / eba, ech);
                // 软件音量（用实时增益 _rtVol，而不是 _volume ——
                // 切歌淡出会把 _volume 置 0，用它就会永久静音）
                double g = _rtVol;
                if (g < 0.999)
                {
                    if (g < 0) g = 0; else if (g > 1.2) g = 1.2;
                    for (int i = 0; i + 1 < got; i += 2)
                    {
                        short sv = (short)(buf[i] | (buf[i + 1] << 8));
                        int iv = (int)(sv * g);
                        if (iv > 32767) iv = 32767; else if (iv < -32768) iv = -32768;
                        buf[i] = (byte)(iv & 0xFF);
                        buf[i + 1] = (byte)((iv >> 8) & 0xFF);
                    }
                }
            }
            _wpChunks++;
            if (eof)
            {
                if (!string.IsNullOrEmpty(err)) Log.Warn("[waveout] 预取解码中断：" + err);
                if (owner != null && ReferenceEquals(_wp, owner) && !_wpEnded)
                {
                    _wpEnded = true;
                    // 到达 EOF，直接通知 waveOut 排空缓冲。
                    owner.PlayedToEnd();
                }
            }
        }

        private long WavePositionMs()
        {
            lock (_seekLock)
            {
                if (_seekDisplayMs >= 0) return _seekDisplayMs;
            }
            lock (_wpGate)
            {
                long played = _wpPlayed;
                if (!_wpStop && !_wpPaused) played += Math.Max(0, Environment.TickCount - _wpTick0);
                long ms = _wpPosBase + played;
                if (_wpDurMs > 0 && ms > _wpDurMs) ms = _wpDurMs;
                if (ms < 0) ms = 0;
                return ms;
            }
        }

        /// <summary>UI 线程调用：只登记目标并唤醒后台 seek 线程，立即返回。</summary>
        private void EnqueueWaveSeek(long ms)
        {
            if (ms < 0) ms = 0;
            lock (_seekLock)
            {
                _seekReqMs = ms;
                _seekReqHas = true;
                _seekReqGen = _streamGen;
                _seekDisplayMs = ms;
                if (_seekWorker == null)
                {
                    _seekWorker = new Thread(SeekWorkerLoop);
                    _seekWorker.IsBackground = true;
                    _seekWorker.Name = "MVPlayer-Seek";
                    _seekWorker.Start();
                }
                Monitor.PulseAll(_seekLock);
            }
        }

        /// <summary>后台合并队列：连续多次点进度条时，只执行最新目标；旧目标在执行前被更新请求取代。</summary>
        private void SeekWorkerLoop()
        {
            while (true)
            {
                long ms;
                int gen;
                lock (_seekLock)
                {
                    while (!_seekReqHas) Monitor.Wait(_seekLock);
                    _seekReqHas = false;
                    ms = _seekReqMs;
                    gen = _seekReqGen;
                }
                try
                {
                    lock (_lifecycleGate)
                    {
                        bool superseded;
                        lock (_seekLock) { superseded = _seekReqHas; }
                        if (superseded || gen != _streamGen) continue;
                        WaveSeekCoreLocked(ms);
                    }
                }
                catch (Exception ex)
                {
                    MVPlayerNative.Core.Log.Warn("[waveout] 后台 seek 异常：" + ex.Message);
                }
                lock (_seekLock)
                {
                    if (!_seekReqHas && gen == _streamGen && gen == _seekReqGen) _seekDisplayMs = -1;
                }
            }
        }

        /// <summary>真正的 seek 核心：必须在 _lifecycleGate 内调用。解码器定位放到新预取线程里做。</summary>
        private void WaveSeekCoreLocked(long ms)
        {
            var dec = _mfDec;
            var wp = _wp;
            if (dec == null || wp == null || _wpStop) return;
            if (ms < 0) ms = 0;
            lock (_wpGate)
            {
                if (_wpDurMs > 0 && ms > _wpDurMs) ms = _wpDurMs;
            }

            // 先停喂并清空 waveOut 已排队的旧缓冲（内部与 write 串行），
            // 再停预取、重启预取线程并在其中定位解码器，最后按原播放状态恢复，
            // 避免 seek 瞬间旧 PCM 与新位置拼接产生“砰”，也避免 UI 线程等待网络读取锁。
            bool wasPlaying = _state == PlayState.Playing;
            try { wp.PauseAndFlush(); } catch { }
            bool oldPrefetchExited = StopPcmPrefetch();
            try { _eq.Reset(); } catch { }
            try { _post.Reset(); } catch { }

            lock (_wpGate)
            {
                _wpPosBase = ms;
                _wpPlayed = 0;
                _wpTick0 = Environment.TickCount;
                _wpEnded = false;
                _wpDrained = false;
                _wpUnderRun = 0;
            }
            wp.ResumeEof();
            // 旧预取线程没在 350ms 内退出 => 它正卡在网络读取里，不能把新的 seek 排到旧解码器锁上；
            // 交给预取线程新开一条解码连接定位并替换 _mfDec。
            StartPcmPrefetch(dec, ms, !oldPrefetchExited);

            if (wasPlaying) WavePlay();
            else { _wpPaused = true; }
        }

        private void WavePlay()
        {
            lock (_lifecycleGate)
            {
                WaveOutPlayer wp = _wp;
                if (wp == null) return;
                _wpPaused = false;
                lock (_wpGate) { _wpTick0 = Environment.TickCount; }
                wp.Resume();
                _state = PlayState.Playing;
            }
        }

        private void WavePause()
        {
            lock (_lifecycleGate)
            {
                WaveOutPlayer wp = _wp;
                if (wp == null) return;
                if (!_wpPaused)
                {
                    lock (_wpGate)
                    {
                        _wpPlayed += Math.Max(0, Environment.TickCount - _wpTick0);
                        _wpTick0 = Environment.TickCount;
                    }
                }
                _wpPaused = true;
                wp.Pause();
                if (_state == PlayState.Playing) _state = PlayState.Paused;
            }
        }

        private void WaveStop()
        {
            lock (_lifecycleGate)
            {
                _wpStop = true;
                _wpPaused = false;
                lock (_seekLock)
                {
                    _streamGen++;
                    _seekReqHas = false;
                    _seekReqMs = 0;
                    _seekDisplayMs = -1;
                }
                bool prefetchExited = StopPcmPrefetch();
                WaveOutPlayer wp = null;
                MfDecoder dec = null;
                lock (_wpGate)
                {
                    wp = _wp;
                    _wp = null;
                    dec = _mfDec;
                    _mfDec = null;
                }
                if (wp != null) { try { wp.Close(); } catch { } }
                // 预取线程没退出时不要在这里 Dispose 等网络锁；后台线程等旧读取结束后再释放解码器。
                if (dec != null)
                {
                    if (prefetchExited) { try { dec.Dispose(); } catch { } }
                    else DisposeDecoderLater(dec);
                }
                _state = PlayState.Idle;
            }
        }

        private void WasapiOpen(string url, bool autoPlay)
        {
            WasapiStop();
            try
            {
                var dec = new MfDecoder();
                dec.Open(url, 0, 0);
                // 没锁到未压缩 PCM 说明本机 MF 没法把压缩流解成 PCM；此时再按 PCM 读会得到压缩帧，
                // 送进设备就是满屏电流声 —— 直接抛给调用方回退 MediaPlayer，宁可不用 WASAPI 也不炸耳朵。
                if (!dec.PcmOk) throw new InvalidOperationException("解码器无法输出未压缩 PCM（MF 缺解码器/转换器）");
                var wo = new WasapiOut();
                wo.SourceRate = dec.SampleRate > 0 ? dec.SampleRate : 44100;
                wo.SourceChannels = dec.Channels > 0 ? dec.Channels : 2;
                lock (_wGate)
                {
                    _mfDec = dec;
                    _wo = wo;
                    _wDurMs = dec.DurationHns / 10000;
                    _wPosBaseMs = 0;
                    _wPlayedMs = 0;
                    _wEnded = false;
                    _wStop = false;
                    _wTick0 = Environment.TickCount;
                }
                wo.NeedData += new Action<byte[], int>(WasapiNeedData);
                _outRate = wo.SourceRate;
                _outCh = wo.SourceChannels;
                _eq.Configure(_outRate, _outCh, _eqOn, _eqGains);
                _eq.Reset();   // 新流清空滤波器历史
                _post.Configure(_outRate, _outCh, _postWanted);
                _post.Reset();
                wo.Gain = (float)_wVol;
                wo.Start();
                if (!autoPlay) wo.Pause();
                _state = PlayState.Playing;
                _currentUrl = url;
                _wPaused = false;
                _wPlayedMs = 0;
                _wTick0 = Environment.TickCount;
                if (!autoPlay) { _wPaused = true; _wo.Pause(); }
                if (_wDurMs <= 0)
                {
                    // 解码器没给时长就用 MediaPlayer 兜底（只用来画进度条和判断 EOF，不影响出声）
                    try
                    {
                        _mp.Open(new Uri(url));
                        _mp.Play();
                        _mp.Pause();
                        if (_mp.NaturalDuration.HasTimeSpan) _wDurMs = (long)_mp.NaturalDuration.TimeSpan.TotalMilliseconds;
                        CloseMp();
                    }
                    catch { }
                }
                Log.Info("[wasapi] 已切到 WASAPI 后端：" + (dec.SampleRate) + "Hz/" + dec.Channels + "ch");
                Safe(Opened, null);
            }
            catch (Exception ex)
            {
                Log.Warn("[wasapi] 打开失败，回退 MediaPlayer：" + ex.Message);
                WasapiStop();
                _useWasapi = false;
                Open(url, autoPlay);
            }
        }

        private void WasapiNeedData(byte[] buf, int frames)
        {
            var dec = _mfDec;
            if (dec == null || _wStop)
            {
                Array.Clear(buf, 0, buf.Length);
                return;
            }

            if (_wPaused) { Array.Clear(buf, 0, buf.Length); return; }

            int want = frames * dec.BlockAlign;
            if (want > buf.Length) want = buf.Length;
            // 解码器一次只吐一小块（实测 443 字节，而这里要 1776），
            // 只读一次剩下全用 0 填 => 每帧夹着一段静音，听起来就是"电流声/咔哒声"。
            // 必须循环累积到填满或 EOF。
            int got = 0;
            while (got < want)
            {
                int n;
                try { n = dec.Read(buf, got, want - got); }
                catch { n = 0; }
                if (n <= 0) break;
                got += n;
                if (dec.Eof) break;
            }

            if (got < want) Array.Clear(buf, got, want - got);   // 不足部分必须清零，否则残留上一块数据

            if (got <= 0)
            {
                Array.Clear(buf, 0, buf.Length);
                if (dec.Eof && !_wEnded)
                {
                    _wEnded = true;
                    try { Safe(Ended, null); } catch { }
                }
                return;
            }
            if (got < buf.Length) Array.Clear(buf, got, buf.Length - got);

            // 十段均衡 → 低音质后优化：在交给声卡之前做（PCM 是 16bit 交错，按块对齐算帧数）
            int ech = dec.Channels > 0 ? dec.Channels : 2;
            int eba = dec.BlockAlign > 0 ? dec.BlockAlign : ech * 2;
            int eframes = got / eba;
            if (_eq.Active) _eq.Process(buf, eframes, ech);
            if (_post.Active) _post.Process(buf, eframes, ech);
        }

        private void WasapiPlay()
        {
            if (_wo == null) return;
            _wPaused = false;
            _wTick0 = Environment.TickCount;
            _wo.Resume();
            if (_state != PlayState.Opening) _state = PlayState.Playing;
        }

        private void WasapiPause()
        {
            if (_wo == null) return;
            if (!_wPaused)
            {
                _wPlayedMs += Math.Max(0, Environment.TickCount - _wTick0);
                _wPaused = true;
            }
            _wo.Pause();
            if (_state == PlayState.Playing) _state = PlayState.Paused;
        }

        private void WasapiStop()
        {
            _wStop = true;
            _wPaused = true;
            lock (_wGate)
            {
                if (_wo != null) { try { _wo.Dispose(); } catch { } _wo = null; }
                if (_mfDec != null) { try { _mfDec.Dispose(); } catch { } _mfDec = null; }
            }
            _wPlayedMs = 0;
            _wPosBaseMs = 0;
        }

        private long WasapiPositionMs()
        {
            long baseMs = _wPosBaseMs + _wPlayedMs;
            if (!_wPaused && _wo != null) baseMs += Math.Max(0, Environment.TickCount - _wTick0);
            if (_wDurMs > 0 && baseMs > _wDurMs) baseMs = _wDurMs;
            return baseMs;
        }

        private void WasapiSeek(long ms)
        {
            var dec = _mfDec;
            if (dec == null) return;
            if (ms < 0) ms = 0;

            // 与 waveOut 对称：先停渲染并清空设备缓冲，再定位解码器、清 EQ 历史，
            // 最后按原播放状态恢复，避免旧 PCM 与新位置拼接产生“砰”。
            bool wasPlaying = _state == PlayState.Playing;
            try { if (_wo != null) _wo.PauseAndFlush(); } catch { }
            try { dec.SeekMs(ms); }
            catch (Exception ex) { Log.Warn("[wasapi] seek 失败：" + ex.Message); }
            try { _eq.Reset(); } catch { }
            try { _post.Reset(); } catch { }

            lock (_wGate)
            {
                _wPosBaseMs = ms;
                _wPlayedMs = 0;
                _wEnded = false;
                _wTick0 = Environment.TickCount;
            }

            if (wasPlaying) WasapiPlay();
            else WasapiPause();
        }

        public void Dispose()
        {
            try { WaveStop(); } catch { }
            try { WasapiStop(); } catch { }
            try { CloseMp(); } catch { }
        }
    }

    // =========================================================================
    // 播放链路健壮性层（对齐 Electron 版 app.js 第 2 节）
    //   2.1  多来源解析重试：按顺序试，单个来源 6.5s 超时，最多试 3 个源，全部失败才报错
    //   2.5  不可播四档提示：需要付费/VIP · 该平台暂时不可用 · 网络超时 · 全部来源失败
    //   2.7  下一首预取：播放开始后异步预取「下一首的地址 + 歌词」，缓存上限 60 条，超了整体清空
    //   2.18 媒体键：WM_APPCOMMAND 的 MediaPlayPause / MediaNextTrack / MediaPreviousTrack / MediaStop
    // 这里只新增类型（以及 AudioEngine 上的新成员），不改动原有播放行为。
    // =========================================================================

    /// <summary>不可播原因分档（对齐 Electron 版 2.5 的四档文案）。</summary>
    internal enum UnplayableKind
    {
        None = 0,
        /// <summary>需要付费 / VIP。</summary>
        Vip = 1,
        /// <summary>该平台暂时不可用（版权限制 / 已下架 / 未登录拿不到）。</summary>
        PlatformUnavailable = 2,
        /// <summary>解析播放地址网络超时。</summary>
        NetworkTimeout = 3,
        /// <summary>多来源全部失败。</summary>
        AllSourcesFailed = 4,
    }

    /// <summary>四档不可播提示文案。</summary>
    internal static class PlayFailText
    {
        /// <summary>短标题（日志 / 调试用）。</summary>
        public static string Title(UnplayableKind kind)
        {
            switch (kind)
            {
                case UnplayableKind.Vip: return "需要付费 / VIP";
                case UnplayableKind.PlatformUnavailable: return "该平台暂时不可用";
                case UnplayableKind.NetworkTimeout: return "网络超时";
                case UnplayableKind.AllSourcesFailed: return "全部来源失败";
                default: return "未知原因";
            }
        }

        /// <summary>
        /// 拼一条给 Toast 看的完整文案：先分档，再附具体原因，最后按 Electron 2.5 追加「未登录」尾巴。
        /// fee：歌曲的受限类型（网易云口径 1=VIP / 4=付费专辑 / 8=低音质免费），-1 表示不知道。
        /// </summary>
        public static string Message(UnplayableKind kind, string songName, string detail, bool anyLoggedIn, int fee)
        {
            string name = string.IsNullOrEmpty(songName) ? "这首歌" : "《" + songName + "》";
            string head;
            switch (kind)
            {
                case UnplayableKind.Vip:
                    // 分级：付费专辑 / 低音质免费 / 纯 VIP，别一句话糊过去
                    if (fee == 4) head = name + "属于付费专辑，需要单独购买才能整首播放";
                    else if (fee == 8) head = name + "只有低音质可免费听，无损音质需要会员";
                    else if (!anyLoggedIn) head = name + "需要 VIP，当前未登录、只能试听片段";
                    else head = name + "需要 VIP，当前账号不是会员、只能试听片段";
                    break;
                case UnplayableKind.PlatformUnavailable:
                    head = name + "所在的平台暂时不可用（版权限制或已下架）";
                    break;
                case UnplayableKind.NetworkTimeout:
                    head = name + "解析播放地址超时，网络不太稳，稍后再试";
                    break;
                default:
                    head = name + "所有来源都取不到播放地址";
                    break;
            }
            // 超时档的标题已经说清原因了，再拼「超时 6.5s」只是噪音
            if (!string.IsNullOrEmpty(detail) && kind != UnplayableKind.NetworkTimeout)
                head = head + "：" + detail;
            if (!anyLoggedIn)
                head = head + "（当前未登录，点右上角「登录」扫码后再试）";
            return head;
        }

        /// <summary>把异常压成一行短消息（日志 / 失败原因里用）。</summary>
        public static string Short(Exception ex)
        {
            if (ex == null) return "未知错误";
            string m = ex.Message;
            if (string.IsNullOrEmpty(m)) m = ex.GetType().Name;
            m = m.Replace("\r", " ").Replace("\n", " ").Trim();
            if (m.Length > 90) m = m.Substring(0, 90) + "…";
            return m;
        }
    }

    /// <summary>一个播放来源：平台标签 + 该平台下的这首歌（同一首歌可能有多个平台来源）。</summary>
    internal sealed class PlaySource
    {
        public string Platform = "";
        public Song Song;

        public PlaySource(Song song)
        {
            Song = song;
            Platform = song == null ? "" : song.Source;
        }

        public PlaySource(string platform, Song song)
        {
            Platform = platform;
            Song = song;
        }
    }

    /// <summary>多来源解析的结果。</summary>
    internal sealed class ResolveOutcome
    {
        public bool Ok;
        public bool Cancelled;
        /// <summary>胜出的来源（StreamUrl / Referer / Cookie 已填好）。</summary>
        public Song Song;
        /// <summary>胜出的平台标签。</summary>
        public string Platform = "";
        /// <summary>失败时调用方想显示「原名」就用它。</summary>
        public Song Seed;
        public UnplayableKind Kind = UnplayableKind.None;
        public string Detail = "";
        public int Tried;
        public int TimeoutCount;
        public bool AnyLoggedIn = true;
        /// <summary>每个来源各一句失败原因，按试的顺序。</summary>
        public List<string> Failures = new List<string>();

        public string Text
        {
            get
            {
                if (Ok) return "播放地址已就绪";
                if (Cancelled) return "已取消";
                string n = "";
                int fee = -1;
                if (Song != null) { n = Song.Name; fee = Song.Fee; }
                else if (Seed != null) { n = Seed.Name; fee = Seed.Fee; }
                return PlayFailText.Message(Kind, n, Detail, AnyLoggedIn, fee);
            }
        }
    }

    /// <summary>
    /// 多来源解析器：对齐 Electron 版 app.js:662 resolveStream()。
    /// 顺序试来源（最多 3 个），每个来源 6.5 秒超时，超时单独计数并累计进失败原因。
    /// </summary>
    internal sealed class StreamResolver
    {
        /// <summary>SOURCE_MAX_TRIES = 3。</summary>
        public const int MaxTries = 3;
        /// <summary>SOURCE_TIMEOUT = 6500ms。</summary>
        public const int SourceTimeoutMs = 6500;
        // 首源等这么久就够了：真需要 VIP 的歌服务端会拖着不回，等满 6.5s 再换源太伤体验
        public const int FirstSourceTimeoutMs = 4000;

        private readonly Aggregator _agg;

        public StreamResolver(Aggregator agg) { _agg = agg; }

        public Aggregator Aggregator { get { return _agg; } }

        /// <summary>
        /// 把一首歌扩成多来源候选（含跨平台同名冒烟搜索），再按顺序重试解析。
        /// 不需要跨平台候选时直接用 <see cref="ResolveAsync"/>。
        /// </summary>
        public async Task<ResolveOutcome> ResolveSongAsync(Song seed, CancellationToken ct)
        {
            if (seed == null)
            {
                return await ResolveAsync(new List<PlaySource>(), ct).ConfigureAwait(false);
            }

            // 先直接解析原平台。绝大多数可播歌曲在这里就能拿到地址；
            // 旧逻辑先做跨平台同名搜索，网易云歌曲也要白等 5~7 秒才开始取流。
            var direct = await ResolveAsync(new List<PlaySource> { new PlaySource(seed) }, ct).ConfigureAwait(false);
            if (direct.Cancelled || ct.IsCancellationRequested)
            {
                direct.Cancelled = true;
                return direct;
            }
            if (direct.Ok) return direct;

            // 原平台失败（VIP/下架/超时）后，再搜索跨平台候选。
            var list = new List<PlaySource>();
            List<Song> cands = null;
            if (_agg != null)
            {
                try { cands = await _agg.BuildPlaySourcesAsync(seed, MaxTries, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Log.Warn("多来源候选搜索失败：" + PlayFailText.Short(ex)); }
            }

            bool hasOtherSource = false;
            if (cands != null)
            {
                foreach (Song s in cands)
                {
                    if (s == null) continue;
                    // 原平台/同一首已经试过，失败后不再把它放在候选第一位重复等待。
                    if (string.Equals(s.Source, seed.Source, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(s.Key, seed.Key, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    list.Add(new PlaySource(s));
                    hasOtherSource = true;
                }
            }
            if (!hasOtherSource) return direct;

            var fallback = await ResolveAsync(list, ct).ConfigureAwait(false);
            if (fallback.Cancelled || ct.IsCancellationRequested)
            {
                fallback.Cancelled = true;
                return fallback;
            }
            // 跨平台也失败时，保留原平台的失败归因（VIP/超时/平台不可用），避免错误文案被覆盖。
            if (!fallback.Ok && !string.IsNullOrEmpty(direct.Detail))
            {
                fallback.Detail = direct.Detail + "；跨平台：" + fallback.Detail;
                if (direct.Kind != UnplayableKind.None && fallback.Kind == UnplayableKind.AllSourcesFailed)
                    fallback.Kind = direct.Kind;
            }
            return fallback;
        }

        /// <summary>按顺序试来源：第一个拿到 StreamUrl 的胜出；全失败时按四档归因。</summary>
        public async Task<ResolveOutcome> ResolveAsync(IList<PlaySource> sources, CancellationToken ct)
        {
            var outcome = new ResolveOutcome();
            outcome.AnyLoggedIn = AnyLoggedIn();
            List<PlaySource> list = Normalize(sources);
            if (list.Count == 0)
            {
                outcome.Kind = UnplayableKind.AllSourcesFailed;
                outcome.Detail = "没有可用来源";
                return outcome;
            }
            outcome.Seed = list[0].Song;

            UnplayableKind lastKind = UnplayableKind.PlatformUnavailable;
            for (int i = 0; i < list.Count; i++)
            {
                if (ct.IsCancellationRequested)
                {
                    outcome.Cancelled = true;
                    outcome.Kind = UnplayableKind.AllSourcesFailed;
                    outcome.Detail = "已取消";
                    return outcome;
                }

                PlaySource ps = list[i];
                outcome.Tried++;
                AttemptResult r = await TryOneAsync(ps, ct, i == 0 ? FirstSourceTimeoutMs : SourceTimeoutMs).ConfigureAwait(false);
                if (r.Cancelled)
                {
                    outcome.Cancelled = true;
                    outcome.Kind = UnplayableKind.AllSourcesFailed;
                    outcome.Detail = "已取消";
                    return outcome;
                }
                if (r.Timeout) outcome.TimeoutCount++;
                if (r.Ok)
                {
                    outcome.Ok = true;
                    outcome.Song = ps.Song;
                    outcome.Platform = ps.Platform;
                    Log.Info("多来源解析成功：第 " + (i + 1) + " 个源 [" + ps.Platform + "] " + ps.Song.Name
                             + "（试了 " + outcome.Tried + " 个，超时 " + outcome.TimeoutCount + " 个）");
                    return outcome;
                }

                lastKind = r.Kind;
                outcome.Detail = r.Detail;
                outcome.Failures.Add("[" + ps.Platform + "] " + r.Detail);
                Log.Warn("多来源解析失败 [" + ps.Platform + "] " + r.Detail
                         + (r.Timeout ? "（超时，累计 " + outcome.TimeoutCount + " 个源）" : ""));
            }

            // 全失败定档：全部超时 > 最后一个是 VIP > 多源全挂 > 单源平台不可用
            if (outcome.TimeoutCount > 0 && outcome.TimeoutCount == outcome.Tried)
                outcome.Kind = UnplayableKind.NetworkTimeout;
            else if (lastKind == UnplayableKind.Vip)
                outcome.Kind = UnplayableKind.Vip;
            else if (outcome.Tried >= 2)
                outcome.Kind = UnplayableKind.AllSourcesFailed;
            else
                outcome.Kind = UnplayableKind.PlatformUnavailable;

            // 超时是单独识别并累计的：最终即使不是「超时档」，也要把条数写进原因
            if (outcome.TimeoutCount > 0 && outcome.Detail != null && outcome.Detail.IndexOf("超时") < 0)
                outcome.Detail = outcome.Detail + "（其中 " + outcome.TimeoutCount + "/" + outcome.Tried + " 个源超时）";

            Log.Warn("多来源解析全部失败：试了 " + outcome.Tried + " 个源，超时 " + outcome.TimeoutCount
                     + " 个，定档「" + PlayFailText.Title(outcome.Kind) + "」");
            return outcome;
        }

        /// <summary>去空、去重（同平台同歌只试一次）、截断到 MaxTries。</summary>
        private static List<PlaySource> Normalize(IList<PlaySource> sources)
        {
            var list = new List<PlaySource>();
            if (sources == null) return list;
            var seen = new HashSet<string>();
            for (int i = 0; i < sources.Count && list.Count < MaxTries; i++)
            {
                PlaySource ps = sources[i];
                if (ps == null || ps.Song == null) continue;
                string plat = string.IsNullOrEmpty(ps.Platform) ? ps.Song.Source : ps.Platform;
                if (string.IsNullOrEmpty(plat)) continue;
                if (!seen.Add(plat + "|" + ps.Song.Key)) continue;
                list.Add(new PlaySource(plat, ps.Song));
            }
            return list;
        }

        private bool AnyLoggedIn()
        {
            if (_agg == null) return true;   // 不知道就别乱提示「未登录」
            foreach (IPlatform p in _agg.All)
            {
                try
                {
                    Account a = p.GetAccount();
                    if (a != null && a.Logged) return true;
                }
                catch { }
            }
            return false;
        }

        /// <summary>单次来源解析的中间结果。</summary>
        private sealed class AttemptResult
        {
            public bool Ok;
            public bool Timeout;
            public bool Cancelled;
            public UnplayableKind Kind = UnplayableKind.PlatformUnavailable;
            public string Detail = "";
        }

        /// <summary>试一个来源：6.5s 超时，超时通过 Task.WhenAny 单独识别。</summary>
        private async Task<AttemptResult> TryOneAsync(PlaySource ps, CancellationToken outer, int timeoutMs = SourceTimeoutMs)
        {
            var res = new AttemptResult();
            IPlatform plat = _agg == null ? null : _agg.Get(ps.Platform);
            if (plat == null)
            {
                res.Kind = UnplayableKind.PlatformUnavailable;
                res.Detail = "平台未接入";
                return res;
            }
            Song song = ps.Song;
            if (song == null)
            {
                res.Detail = "歌对象为空";
                return res;
            }
            // 已经解析过（预取命中 / 平台内部缓存）就直接算成功
            if (!string.IsNullOrEmpty(song.StreamUrl))
            {
                res.Ok = true;
                return res;
            }

            bool vip = song.IsVip;
            var timeoutCts = new CancellationTokenSource();
            CancellationTokenSource linked = null;
            Task<bool> call = null;
            try
            {
                linked = CancellationTokenSource.CreateLinkedTokenSource(outer, timeoutCts.Token);
                call = plat.ResolvePlayUrlAsync(song, linked.Token);
            }
            catch (Exception ex)
            {
                res.Kind = vip ? UnplayableKind.Vip : UnplayableKind.PlatformUnavailable;
                res.Detail = "发起请求失败：" + PlayFailText.Short(ex);
                try { if (linked != null) linked.Dispose(); } catch { }
                try { timeoutCts.Dispose(); } catch { }
                return res;
            }
            if (call == null)
            {
                res.Detail = "平台没有返回请求";
                try { if (linked != null) linked.Dispose(); } catch { }
                try { timeoutCts.Dispose(); } catch { }
                return res;
            }

            Task timeoutTask = Task.Delay(timeoutMs, CancellationToken.None);
            Task done;
            try { done = await Task.WhenAny(new Task[] { call, timeoutTask }).ConfigureAwait(false); }
            catch (Exception ex)
            {
                res.Detail = "等待请求失败：" + PlayFailText.Short(ex);
                return res;
            }

            if (!ReferenceEquals(done, call))
            {
                // ---- 超时：单独识别 ----
                if (outer.IsCancellationRequested)
                {
                    res.Cancelled = true;
                    return res;
                }
                try { timeoutCts.Cancel(); } catch { }
                res.Timeout = true;
                res.Kind = UnplayableKind.NetworkTimeout;
                res.Detail = "超时 " + (timeoutMs / 1000.0).ToString("0.0") + "s"
                             + (vip ? "（该源也可能需要 VIP）" : "");
                // 不 dispose：被抛下的请求还握着 linked.Token，等它自己收尾，避免 ObjectDisposedException
                ObserveAbandoned(call);
                return res;
            }

            // ---- 正常返回 ----
            try { if (linked != null) linked.Dispose(); } catch { }
            try { timeoutCts.Dispose(); } catch { }

            if (call.IsCanceled)
            {
                if (outer.IsCancellationRequested) { res.Cancelled = true; return res; }
                res.Kind = vip ? UnplayableKind.Vip : UnplayableKind.PlatformUnavailable;
                res.Detail = "请求被取消";
                return res;
            }
            if (call.IsFaulted)
            {
                Exception ex = call.Exception == null ? null : call.Exception.GetBaseException();
                res.Kind = vip ? UnplayableKind.Vip : UnplayableKind.PlatformUnavailable;
                res.Detail = ex == null ? "请求异常" : PlayFailText.Short(ex);
                return res;
            }

            bool ok = false;
            try { ok = call.Result; }
            catch (Exception ex) { res.Detail = PlayFailText.Short(ex); }
            if (ok && !string.IsNullOrEmpty(song.StreamUrl))
            {
                res.Ok = true;
                return res;
            }

            res.Kind = vip ? UnplayableKind.Vip : UnplayableKind.PlatformUnavailable;
            if (string.IsNullOrEmpty(res.Detail))
            {
                res.Detail = vip
                    ? "整首都需要 VIP / 付费"
                    : "平台没返回可用地址（可能已下架或版权限制）";
            }
            return res;
        }

        /// <summary>超时后任务还会继续跑，挂个空续延把可能的异常吃掉，避免 UnobservedTaskException。</summary>
        private static void ObserveAbandoned(Task t)
        {
            if (t == null) return;
            try
            {
                // 读一下 x.Exception 既能把任务标记为「已观察」，又不留未使用变量（CS0219）
                t.ContinueWith(delegate (Task x) { GC.KeepAlive(x.Exception); }, CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            catch { }
        }

        /// <summary>把胜出来源的播放三件套搬回「界面显示用的那首歌」。</summary>
        public static void ApplyTo(Song target, Song from)
        {
            if (target == null || from == null) return;
            target.StreamUrl = from.StreamUrl == null ? "" : from.StreamUrl;
            target.Referer = from.Referer == null ? "" : from.Referer;
            target.Cookie = from.Cookie == null ? "" : from.Cookie;
            if (!string.IsNullOrEmpty(from.Quality)) target.Quality = from.Quality;
            // 汽水会员曲会走试听片段：把解析阶段确认的付费标记带回界面歌对象
            if (from.Fee != 0) target.Fee = from.Fee;
        }
    }

    /// <summary>一条预取结果（下一首的播放地址 + 歌词）。</summary>
    internal sealed class PrefetchEntry
    {
        public string Key = "";
        /// <summary>队列里的那首歌（原主歌）。</summary>
        public Song Source;
        /// <summary>解析结果；Ok 时 Outcome.Song 是胜出来源、StreamUrl 已填好。</summary>
        public ResolveOutcome Outcome;
        public volatile string Lyric = "";
        public System.DateTime At = System.DateTime.UtcNow;

        public bool HasStream
        {
            get { return Outcome != null && Outcome.Ok && Outcome.Song != null && !string.IsNullOrEmpty(Outcome.Song.StreamUrl); }
        }

        public bool HasLyric
        {
            get { return !string.IsNullOrEmpty(Lyric); }
        }
    }

    /// <summary>
    /// 预取缓存：上限 120 条。以前到上限「整体清空」，长队列播到后面会把下一首刚预取好的地址也
    /// 一起清掉，于是又出现等待；现在按时间淘汰最旧的一条，最近预取的下一首永远留着。
    /// </summary>
    internal sealed class PlayPrefetcher
    {
        public const int Capacity = 120;

        private readonly object _gate = new object();
        private readonly Dictionary<string, PrefetchEntry> _map = new Dictionary<string, PrefetchEntry>();

        public int Count
        {
            get { lock (_gate) { return _map.Count; } }
        }

        public void Clear()
        {
            lock (_gate) { _map.Clear(); }
        }

        public void Put(string key, PrefetchEntry entry)
        {
            if (string.IsNullOrEmpty(key) || entry == null) return;
            lock (_gate)
            {
                entry.Key = key;
                entry.At = System.DateTime.UtcNow;
                if (!_map.ContainsKey(key) && _map.Count >= Capacity)
                {
                    string oldestKey = null;
                    System.DateTime oldest = System.DateTime.MaxValue;
                    foreach (var kv in _map)
                    {
                        if (kv.Value != null && kv.Value.At < oldest)
                        {
                            oldest = kv.Value.At;
                            oldestKey = kv.Key;
                        }
                    }
                    if (oldestKey != null) _map.Remove(oldestKey);
                }
                _map[key] = entry;
            }
        }

        public bool TryGet(string key, out PrefetchEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(key)) return false;
            lock (_gate) { return _map.TryGetValue(key, out entry); }
        }

        public bool TryGetFor(Song song, out PrefetchEntry entry)
        {
            return TryGet(song == null ? "" : song.Key, out entry);
        }
    }

    /// <summary>
    /// 下一首预取器：对齐 Electron 版 app.js:599 prefetchNext()。
    /// 开始播放后延迟 800ms，后台把下一首的多来源地址与歌词先跑一遍塞进缓存，切过去秒开。
    /// 不上限地跑会打爆接口，所以缓存 60 条封顶并整体清空；同一首正在预取时不重复发起。
    /// </summary>
    internal sealed class NextTrackPrefetcher
    {
        // 以前延迟 800ms 才开始预取：用户开播后立刻连点下一首就会撞上空窗。
        // 现在地址一开播就在后台立刻起跑，和音频缓冲并行，切歌时地址已经在缓存里。
        public const int DefaultDelayMs = 0;

        private readonly Aggregator _agg;
        private readonly StreamResolver _resolver;
        private readonly PlayPrefetcher _cache = new PlayPrefetcher();
        private readonly object _gate = new object();

        private CancellationTokenSource _cts = new CancellationTokenSource();
        private string _inflightKey = "";
        private readonly Dictionary<string, Task<PrefetchEntry>> _pending = new Dictionary<string, Task<PrefetchEntry>>();

        public NextTrackPrefetcher(Aggregator agg)
        {
            _agg = agg;
            _resolver = new StreamResolver(agg);
        }

        public PlayPrefetcher Cache { get { return _cache; } }

        /// <summary>切歌 / 暂停时叫停正在跑的预取（不叫停也不会出错，只是浪费流量）。</summary>
        public void Cancel()
        {
            CancelExcept(null);
        }

        /// <summary>
        /// 切到正在预取的同一首时不要取消：否则用户点击会把已进行一半的解析作废，
        /// 然后 StartPlay 再从头请求一次。切到别的歌时才取消旧批次。
        /// </summary>
        public void CancelExcept(string keepKey)
        {
            CancellationTokenSource old = null;
            lock (_gate)
            {
                if (!string.IsNullOrEmpty(keepKey))
                {
                    if (_inflightKey == keepKey) return;
                    // 批量预取的下一首可能仍在 _pending 里（批次 key 是第一首），
                    // 用户正好点了它时同样要保住这批任务，否则等待中的解析会被取消、切歌重新卡一轮。
                    Task<PrefetchEntry> keepTask;
                    if (_pending.TryGetValue(keepKey, out keepTask) && keepTask != null && !keepTask.IsCompleted)
                        return;
                }
                old = _cts;
                _cts = new CancellationTokenSource();
                _inflightKey = "";
            }
            if (old != null)
            {
                try { old.Cancel(); } catch { }
                try { old.Dispose(); } catch { }
            }
        }

        /// <summary>从缓存里拿下一首的结果；命中就用 <see cref="StreamResolver.ApplyTo"/> 把地址搬过去。</summary>
        public bool TryGetFor(Song song, out PrefetchEntry entry)
        {
            return _cache.TryGetFor(song, out entry);
        }

        /// <summary>某首歌的预取仍在进行时，返回可等待的任务；StartPlay 可直接等它，避免重复解析。</summary>
        public bool TryGetPending(Song song, out Task<PrefetchEntry> task)
        {
            task = null;
            if (song == null || string.IsNullOrEmpty(song.Key)) return false;
            lock (_gate) { return _pending.TryGetValue(song.Key, out task); }
        }

        /// <summary>预取「下一首」的候选列表（队列可能过滤掉不可播的，多给几首更稳），取第一首能用的。</summary>
        public void PrefetchNextList(IList<Song> nextCandidates, int delayMs, int maxSongs = 1)
        {
            // 故意不 await：这是后台顺手活（内部全 try/catch，不会抛到线程池）
#pragma warning disable 4014
            PrefetchNextListAsync(nextCandidates, delayMs <= 0 ? DefaultDelayMs : delayMs, maxSongs);
#pragma warning restore 4014
        }

        /// <summary>预取的异步本体（需要等待结果时直接用这个）。</summary>
        public async Task PrefetchNextListAsync(IList<Song> nextCandidates, int delayMs, int maxSongs = 1)
        {
            if (nextCandidates == null || nextCandidates.Count == 0) return;
            int count = Math.Max(1, Math.Min(maxSongs, nextCandidates.Count));
            Song first = null;
            for (int i = 0; i < count; i++)
            {
                if (nextCandidates[i] != null) { first = nextCandidates[i]; break; }
            }
            if (first == null) return;

            string firstKey = first.Key;
            CancellationTokenSource cts;
            lock (_gate)
            {
                if (_inflightKey == firstKey) return;            // 同一批次正在预取，不重复发起
                if (_cts != null) { try { _cts.Cancel(); } catch { } try { _cts.Dispose(); } catch { } }
                _cts = new CancellationTokenSource();
                _inflightKey = firstKey;
                cts = _cts;
            }

            CancellationToken ct = cts.Token;
            try
            {
                if (delayMs > 0)
                {
                    try { await Task.Delay(delayMs, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
                if (ct.IsCancellationRequested) return;

                for (int i = 0; i < count; i++)
                {
                    if (ct.IsCancellationRequested) return;
                    Song seed = nextCandidates[i];
                    if (seed == null || string.IsNullOrEmpty(seed.Key)) continue;

                    PrefetchEntry cached;
                    if (_cache.TryGet(seed.Key, out cached)) continue;   // 已经预取过

                    Task<PrefetchEntry> pending;
                    lock (_gate)
                    {
                        if (_pending.TryGetValue(seed.Key, out pending)) continue;
                        pending = ResolveAndCacheAsync(seed, ct);
                        _pending[seed.Key] = pending;
                    }

                    try { await pending.ConfigureAwait(false); }
                    catch { }
                    finally
                    {
                        lock (_gate) { _pending.Remove(seed.Key); }
                    }
                    if (ct.IsCancellationRequested) return;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Warn("预取下一首失败：" + PlayFailText.Short(ex)); }
            finally
            {
                lock (_gate) { if (ReferenceEquals(_cts, cts)) _inflightKey = ""; }
            }
        }

        private async Task<PrefetchEntry> ResolveAndCacheAsync(Song seed, CancellationToken ct)
        {
            int startedTick = Environment.TickCount;
            try
            {
                // 原平台先解析；失败后内部再做跨平台候选搜索，避免预取也白等一轮搜索。
                ResolveOutcome outcome = await _resolver.ResolveSongAsync(seed, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || outcome.Cancelled) return null;

                var entry = new PrefetchEntry();
                entry.Source = seed;
                entry.Outcome = outcome;

                // 地址一就绪立刻进缓存：切下一首时可以马上开播，不再等歌词接口。
                // 歌词统一由 LyricWarmer / LyricHub 串行后台热身（与预取器共享去重），这里只顺手读一次内存/磁盘缓存，
                // 避免预取器再开一条并发歌词请求把网易云接口拖慢。
                if (outcome.Ok && seed != null && !string.IsNullOrEmpty(seed.Key))
                {
                    string cachedLyric;
                    if (LyricStore.TryGet(seed.Key, out cachedLyric))
                    {
                        entry.Lyric = cachedLyric;
                    }
                }
                _cache.Put(seed.Key, entry);

                Log.Info("预取下一首完成：" + seed.Name + " · "
                         + (outcome.Ok ? "地址 OK[" + outcome.Platform + "]" : "无地址（" + PlayFailText.Title(outcome.Kind) + "）")
                         + " · " + (Environment.TickCount - startedTick) + "ms"
                         + " · 歌词由预热队列准备 · 缓存 " + _cache.Count + "/" + PlayPrefetcher.Capacity);
                return entry;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex)
            {
                Log.Warn("预取下一首失败：" + PlayFailText.Short(ex));
                return null;
            }
        }
    }

    /// <summary>媒体键命令（WM_APPCOMMAND 里我们关心的几条）。</summary>
    internal enum MediaCommand
    {
        None = 0,
        PlayPause,
        Play,
        Pause,
        Next,
        Prev,
        Stop,
    }

    /// <summary>WM_APPCOMMAND 解析：WinForms 没有等价 API，只能自己解 lParam。</summary>
    internal static class MediaKey
    {
        public const int WM_APPCOMMAND = 0x0319;

        // winuser.h：APPCOMMAND_MEDIA_*
        public const int CmdNextTrack = 11;
        public const int CmdPreviousTrack = 12;
        public const int CmdStop = 13;
        public const int CmdPlayPause = 14;
        public const int CmdPlay = 46;
        public const int CmdPause = 47;

        /// <summary>
        /// 取命令码，等价于宏 GET_APPCOMMAND_LPARAM(lParam) = HIWORD(lParam) &amp; ~FAPPCOMMAND_MASK（0xF000）。
        /// </summary>
        public static int CommandFromLParam(IntPtr lParam)
        {
            long v = lParam.ToInt64();
            return (int)((v >> 16) & 0x0FFF);
        }

        public static MediaCommand Map(int command)
        {
            switch (command)
            {
                case CmdPlayPause: return MediaCommand.PlayPause;
                case CmdPlay: return MediaCommand.Play;
                case CmdPause: return MediaCommand.Pause;
                case CmdNextTrack: return MediaCommand.Next;
                case CmdPreviousTrack: return MediaCommand.Prev;
                case CmdStop: return MediaCommand.Stop;
                default: return MediaCommand.None;
            }
        }
    }
}
