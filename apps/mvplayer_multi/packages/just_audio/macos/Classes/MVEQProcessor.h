#import <Foundation/Foundation.h>
#import <AVFoundation/AVFoundation.h>

NS_ASSUME_NONNULL_BEGIN

/// Apple 端（iOS / macOS）10 段参数均衡器：
/// 通过 MTAudioProcessingTap 挂到 just_audio 的每个 AVPlayerItem 的 audioMix 上，
/// 在音频输出前做 RBJ peaking biquad + 自动预衰减 + tanh 软限幅。
@interface MVEQProcessor : NSObject

+ (instancetype)shared;

/// gains 为 10 段 dB 增益（31 / 62 / 125 / 250 / 500 / 1k / 2k / 4k / 8k / 16k Hz），范围 ±12 dB。
- (BOOL)applyEnabled:(BOOL)enabled gains:(NSArray<NSNumber *> *)gains;

/// 为播放器条目挂载 EQ AudioMix（幂等，可重复调用）。
- (void)attachToItem:(AVPlayerItem *)item;

@end

NS_ASSUME_NONNULL_END
