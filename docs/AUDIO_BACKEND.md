# 音频后端现状与后续方案

## 后端

`Settings.AudioBackend`：`0` = 内置（WPF MediaPlayer，默认）、`1` = WASAPI（实验）、`2` = waveOut（winmm）。
设置页「音频后端」可切换，重启生效。打开失败会自动回退到内置后端。

- `src\Player\WaveOutPlayer.cs` —— waveOut 输出层。4 个 60ms 缓冲轮转；每次 `waveOutWrite` 前重建 `WAVEHDR`
  （只保留 `WHDR_PREPARED`，否则残留的 `WHDR_INQUEUE` 会让写入被静默忽略）；`PickDevice()` 枚举设备并跳过
  `virtual/todesk/vb-audio/cable/voicemeeter/steam/obs/nvidia/discord` 等虚拟声卡，避免声音进了虚拟设备；
  `DevicePlayedMs()` 用 `waveOutGetPosition` 驱动进度。
- `src\Player\AudioEngine.cs` —— 三态后端，`UseWasapi(bool)` / `UseWaveOut(bool)` 互斥。
  注意 `_volume`（宿主设的）和 `_rtVol`（实际增益）必须分开记账：切歌淡出会把 `_volume` 置 0，
  若增益直接读 `_volume` 就永久静音了。

## 已确认的根因

**`IMFSourceReader` 不插解码器。** 本机视频平台返回的是 M4A/AAC（`MF_MT_SUBTYPE = {00001610-...}`，
这是 `MFAudioFormat_AAC` 不是 MP3），`GetNativeMediaType` 该流只枚举出 AAC 一种原生类型，
`SetCurrentMediaType(PCM)` 恒返回 `E_INVALIDARG (0x80070057)`，于是 `ReadSample` 一直返回
**未解码的 743 字节 AAC 帧**（日志 `[mfread] max=743 cur=743 ba=1`）。把压缩帧当 PCM 送声卡 = 电流声。

已经排除的方向（都有日志证据，不要重复试）：
- vtable 槽位（`IMFSample.ConvertToContiguousBuffer` = 41、`IMFSourceReader` 见下）
- `ReadSample` 的流索引（已改成 `MF_SOURCE_READER_FIRST_AUDIO_STREAM`）
- `MF_SOURCE_READER_ENABLE_AUDIO_PROCESSING=1`（已用 mfplat 的 `MFSetAttributeUint32` 设置，不依赖槽位）
- `MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS=0`（已删除，它会挡 MFT 加载）
- 设备选择、音量归零、`WAVEHDR` 标志

系统里解码能力是齐的：`MFTEnumEx(MFT_CATEGORY_AUDIO_DECODER, 0x7)` 返回 **18 个**音频解码 MFT
（`D:\MVPlayer-Native\verify\mft_enum.cs` 可复现），注册表有 `Microsoft AAC Audio Decoder MFT`
`{32D186A7-218F-4C75-8876-DD77273A8999}`。

## 下一步：手动驱动 AAC 解码 MFT

`IMFSourceReader` 只管解封装（它给的 743 字节帧就是 `IMFTransform` 的合法输入），解码自己做：

1. `CoCreateInstance({32D186A7-218F-4C75-8876-DD77273A8999}, IID_IMFTransform)`
2. 建输入类型：`MF_MT_MAJOR_TYPE = MFMediaType_Audio`、`MF_MT_SUBTYPE = MFAudioFormat_AAC`、
   `MF_MT_AUDIO_SAMPLES_PER_SECOND`、`MF_MT_AUDIO_NUM_CHANNELS`、`MF_MT_AAC_PAYLOAD_TYPE = 0`、
   `MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION = 0x29`；`SetInputType(0, ...)`
3. `GetOutputAvailableType(0, i, ...)` 挑一个 PCM 16bit 的输出类型；`SetOutputType(0, ...)`
4. 每帧：`MFCreateMemoryBuffer` + `MFCreateSample` → `ProcessInput(0, sample, 0)`
   → `ProcessOutput(0, 1 个 MFT_OUTPUT_DATA_BUFFER, out status, out sample)` → `IMFMediaBuffer::Lock` 取 PCM
5. PCM 直接喂 `WaveOutPlayer`（waveOut 声明成 PCM 格式，不需要自己重采样）

**实现注意**：验证程序 `verify\aac_mft.cs` 用 `delegate` + `ref Guid`/`out object` 的托管封送会栈失衡崩溃
（报「Exception.ToString() 失败」）。要照 `src\UI\D3D9.cs` 的写法：**全部用 `IntPtr` 存接口指针，
`Marshal.GetDelegateForFunctionPointer` 取方法，参数里只出现 `IntPtr`/`int`/`uint`/`long`，不传托管对象。**

关键 vtable 槽位（`IUnknown` 占 0..2）：

| 接口 | 方法 | 槽位 |
|---|---|---|
| `IMFAttributes` | `GetUINT32` / `SetUINT32` / `SetGUID` | 7 / 21 / 24 |
| `IMFMediaType` | 继承 `IMFAttributes` | — |
| `IMFTransform` | `GetOutputAvailableType` / `SetInputType` / `SetOutputType` / `ProcessInput` / `ProcessOutput` | 14 / 15 / 16 / 24 / 25 |
| `IMFMediaBuffer` | `Lock` / `Unlock` | 3 / 4 |
| `IMFSample` | `ConvertToContiguousBuffer` | 41（继承 `IMFAttributes` 30 个方法） |
| `IMFSourceReader` | `GetCurrentMediaType` / `SetCurrentMediaType` / `SetCurrentPosition` / `ReadSample` / `Flush` | 6 / 7 / 8 / 9 / 10 |

## 更省事但功能受限的备选

用内置 MediaPlayer 正常播放，同时用 `WasapiLoopback` 采集系统输出喂 `IDspPlugin`。
**但这条路只能做分析/可视化，不能「处理后再播放」**：MediaPlayer 一静音，loopback 采到的也是静音。
