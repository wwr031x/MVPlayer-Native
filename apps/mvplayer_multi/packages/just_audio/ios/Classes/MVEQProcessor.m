#import "MVEQProcessor.h"
#import <AudioToolbox/AudioToolbox.h>
#import <MediaToolbox/MediaToolbox.h>
#include <math.h>
#include <string.h>
#include <stdlib.h>
#include <os/lock.h>

#define MV_EQ_BANDS 10
#define MV_EQ_MAX_CHANNELS 8
#define MV_EQ_Q 1.41

typedef struct {
    BOOL enabled;
    double gains[MV_EQ_BANDS];
    unsigned long version;
    BOOL anyNonZero;
} MVEQSettings;

typedef struct {
    double b0, b1, b2, a1, a2;
} MVBiquad;

typedef struct {
    void *processor;
    double sampleRate;
    int channelCount;
    BOOL interleaved;
    BOOL formatFloat32;
    unsigned long version;
    BOOL active;
    double preamp;
    MVBiquad coeffs[MV_EQ_BANDS];
    float z1[MV_EQ_MAX_CHANNELS][MV_EQ_BANDS];
    float z2[MV_EQ_MAX_CHANNELS][MV_EQ_BANDS];
} MVEQTapContext;

static const double kMVFrequencies[MV_EQ_BANDS] = {
    31.0, 62.0, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0
};

@interface MVEQProcessor (Private)
- (MVEQSettings)snapshotSettings;
@end

static void mv_eq_recompute(MVEQTapContext *ctx, const MVEQSettings *s) {
    ctx->version = s->version;
    ctx->active = s->enabled && s->anyNonZero;
    memset(ctx->z1, 0, sizeof(ctx->z1));
    memset(ctx->z2, 0, sizeof(ctx->z2));
    if (!ctx->active) return;

    double sr = ctx->sampleRate > 0 ? ctx->sampleRate : 44100.0;
    double maxGain = 0.0;
    for (int i = 0; i < MV_EQ_BANDS; i++) {
        if (s->gains[i] > maxGain) maxGain = s->gains[i];
    }
    // 与 Windows 端一致：按最大提升量的 30% 做预衰减。
    ctx->preamp = pow(10.0, -(maxGain * 0.3) / 20.0);

    for (int i = 0; i < MV_EQ_BANDS; i++) {
        double f0 = kMVFrequencies[i];
        if (f0 > sr * 0.45) f0 = sr * 0.45;
        if (f0 < 10.0) f0 = 10.0;
        double A = pow(10.0, s->gains[i] / 40.0);
        double w0 = 2.0 * M_PI * f0 / sr;
        double alpha = sin(w0) / (2.0 * MV_EQ_Q);
        double cosw = cos(w0);
        double b0 = 1.0 + alpha * A;
        double b1 = -2.0 * cosw;
        double b2 = 1.0 - alpha * A;
        double a0 = 1.0 + alpha / A;
        double a1 = -2.0 * cosw;
        double a2 = 1.0 - alpha / A;
        MVBiquad *c = &ctx->coeffs[i];
        c->b0 = b0 / a0;
        c->b1 = b1 / a0;
        c->b2 = b2 / a0;
        c->a1 = a1 / a0;
        c->a2 = a2 / a0;
    }
}

static inline float mv_eq_tick(MVEQTapContext *ctx, int ch, float input) {
    double x = (double)input * ctx->preamp;
    for (int b = 0; b < MV_EQ_BANDS; b++) {
        MVBiquad *c = &ctx->coeffs[b];
        double y = c->b0 * x + ctx->z1[ch][b];
        ctx->z1[ch][b] = (float)(c->b1 * x - c->a1 * y + ctx->z2[ch][b]);
        ctx->z2[ch][b] = (float)(c->b2 * x - c->a2 * y);
        x = y;
    }
    // 与 Windows 端一致的 tanh 软限幅，避免大增益削波。
    return (float)tanh(x);
}

static void mv_eq_init(MTAudioProcessingTapRef tap, void *clientInfo, void **tapStorageOut) {
    MVEQTapContext *ctx = (MVEQTapContext *)calloc(1, sizeof(MVEQTapContext));
    if (!ctx) {
        *tapStorageOut = NULL;
        return;
    }
    ctx->processor = clientInfo;
    ctx->sampleRate = 44100.0;
    ctx->channelCount = 2;
    ctx->interleaved = NO;
    ctx->formatFloat32 = NO;
    ctx->version = 0;
    *tapStorageOut = ctx;
}

static void mv_eq_finalize(MTAudioProcessingTapRef tap) {
    MVEQTapContext *ctx = (MVEQTapContext *)MTAudioProcessingTapGetStorage(tap);
    if (ctx) free(ctx);
}

static void mv_eq_prepare(MTAudioProcessingTapRef tap, CMItemCount maxFrames, const AudioStreamBasicDescription *processingFormat) {
    MVEQTapContext *ctx = (MVEQTapContext *)MTAudioProcessingTapGetStorage(tap);
    if (!ctx || !processingFormat) return;
    memset(ctx->z1, 0, sizeof(ctx->z1));
    memset(ctx->z2, 0, sizeof(ctx->z2));
    ctx->sampleRate = processingFormat->mSampleRate > 0 ? processingFormat->mSampleRate : 44100.0;
    ctx->formatFloat32 = (processingFormat->mFormatID == kAudioFormatLinearPCM) &&
        ((processingFormat->mFormatFlags & kAudioFormatFlagIsFloat) != 0) &&
        processingFormat->mBitsPerChannel == 32;
    ctx->interleaved = (processingFormat->mFormatFlags & kAudioFormatFlagIsNonInterleaved) == 0;
    int ch = (int)processingFormat->mChannelsPerFrame;
    if (ch < 1) ch = 1;
    if (ch > MV_EQ_MAX_CHANNELS) ch = MV_EQ_MAX_CHANNELS;
    ctx->channelCount = ch;
    ctx->version = 0;
    MVEQProcessor *proc = (__bridge MVEQProcessor *)ctx->processor;
    MVEQSettings s = [proc snapshotSettings];
    mv_eq_recompute(ctx, &s);
}

static void mv_eq_unprepare(MTAudioProcessingTapRef tap) {
    // 保留存储，下一次 prepare 会重置状态。
}

static void mv_eq_process(MTAudioProcessingTapRef tap,
                          CMItemCount numberFrames,
                          MTAudioProcessingTapFlags flags,
                          AudioBufferList *bufferListInOut,
                          CMItemCount *numberFramesOut,
                          MTAudioProcessingTapFlags *flagsOut) {
    OSStatus err = MTAudioProcessingTapGetSourceAudio(tap, numberFrames, bufferListInOut, flagsOut, NULL, numberFramesOut);
    if (err != noErr || !bufferListInOut || !numberFramesOut) return;
    MVEQTapContext *ctx = (MVEQTapContext *)MTAudioProcessingTapGetStorage(tap);
    if (!ctx || !ctx->processor || !ctx->formatFloat32) return;

    MVEQProcessor *proc = (__bridge MVEQProcessor *)ctx->processor;
    MVEQSettings s = [proc snapshotSettings];
    if (s.version != ctx->version) {
        mv_eq_recompute(ctx, &s);
    }
    if (!ctx->active) return;

    CMItemCount frames = *numberFramesOut;
    if (frames <= 0) return;

    if (ctx->interleaved) {
        if (bufferListInOut->mNumberBuffers < 1) return;
        AudioBuffer *buf = &bufferListInOut->mBuffers[0];
        if (!buf->mData) return;
        int chCount = ctx->channelCount;
        int dataChannels = (int)buf->mNumberChannels;
        if (dataChannels > 0 && dataChannels < chCount) chCount = dataChannels;
        float *data = (float *)buf->mData;
        for (CMItemCount f = 0; f < frames; f++) {
            float *frame = data + f * dataChannels;
            for (int c = 0; c < chCount; c++) {
                frame[c] = mv_eq_tick(ctx, c, frame[c]);
            }
        }
    } else {
        int bufferCount = (int)bufferListInOut->mNumberBuffers;
        for (int b = 0; b < bufferCount; b++) {
            AudioBuffer *buf = &bufferListInOut->mBuffers[b];
            if (!buf->mData) continue;
            int ch = b % MV_EQ_MAX_CHANNELS;
            float *data = (float *)buf->mData;
            for (CMItemCount f = 0; f < frames; f++) {
                data[f] = mv_eq_tick(ctx, ch, data[f]);
            }
        }
    }
}

@implementation MVEQProcessor {
    os_unfair_lock _lock;
    MVEQSettings _settings;
}

+ (instancetype)shared {
    static MVEQProcessor *instance = nil;
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{
        instance = [[MVEQProcessor alloc] init];
    });
    return instance;
}

- (instancetype)init {
    self = [super init];
    if (self) {
        _lock = OS_UNFAIR_LOCK_INIT;
        memset(&_settings, 0, sizeof(_settings));
        _settings.enabled = NO;
        _settings.version = 1;
    }
    return self;
}

- (BOOL)applyEnabled:(BOOL)enabled gains:(NSArray<NSNumber *> *)gains {
    MVEQSettings next;
    memset(&next, 0, sizeof(next));
    next.enabled = enabled;
    next.anyNonZero = NO;
    for (int i = 0; i < MV_EQ_BANDS; i++) {
        double g = 0.0;
        if (gains && (NSUInteger)i < gains.count) {
            g = gains[i].doubleValue;
        }
        if (g > 12.0) g = 12.0;
        if (g < -12.0) g = -12.0;
        next.gains[i] = g;
        if (fabs(g) > 0.01) next.anyNonZero = YES;
    }
    os_unfair_lock_lock(&_lock);
    next.version = _settings.version + 1;
    _settings = next;
    os_unfair_lock_unlock(&_lock);
    return YES;
}

- (MVEQSettings)snapshotSettings {
    os_unfair_lock_lock(&_lock);
    MVEQSettings copy = _settings;
    os_unfair_lock_unlock(&_lock);
    return copy;
}

- (void)attachToItem:(AVPlayerItem *)item {
    if (!item) return;
    if (item.audioMix != nil) return;
    AVAsset *asset = item.asset;
    if (!asset) return;
    NSArray<AVAssetTrack *> *tracks = asset.tracks;
    for (AVAssetTrack *t in tracks) {
        if ([t.mediaType isEqualToString:AVMediaTypeAudio]) {
            __weak typeof(self) weakSelf = self;
            dispatch_async(dispatch_get_main_queue(), ^{
                if (item.audioMix == nil) [weakSelf configureItem:item asset:asset];
            });
            return;
        }
    }
    // 远程流媒体资产在创建时 tracks 可能为空，异步加载后再挂载。
    __weak typeof(self) weakSelf = self;
    [asset loadValuesAsynchronouslyForKeys:@[@"tracks"] completionHandler:^{
        AVKeyValueStatus status = [asset statusOfValueForKey:@"tracks" error:nil];
        if (status != AVKeyValueStatusLoaded) return;
        dispatch_async(dispatch_get_main_queue(), ^{
            if (item.audioMix == nil) [weakSelf configureItem:item asset:asset];
        });
    }];
}

- (void)configureItem:(AVPlayerItem *)item asset:(AVAsset *)asset {
    if (!item || item.audioMix != nil) return;
    AVAssetTrack *audioTrack = nil;
    for (AVAssetTrack *t in asset.tracks) {
        if ([t.mediaType isEqualToString:AVMediaTypeAudio]) {
            audioTrack = t;
            break;
        }
    }
    if (!audioTrack) return;

    MTAudioProcessingTapCallbacks callbacks;
    callbacks.version = kMTAudioProcessingTapCallbacksVersion_0;
    callbacks.clientInfo = (__bridge void *)self;
    callbacks.init = mv_eq_init;
    callbacks.finalize = mv_eq_finalize;
    callbacks.prepare = mv_eq_prepare;
    callbacks.unprepare = mv_eq_unprepare;
    callbacks.process = mv_eq_process;

    MTAudioProcessingTapRef tap = NULL;
    OSStatus status = MTAudioProcessingTapCreate(kCFAllocatorDefault, &callbacks,
        kMTAudioProcessingTapCreationFlag_PostEffects, &tap);
    if (status != noErr || tap == NULL) return;

    AVMutableAudioMixInputParameters *params =
        [AVMutableAudioMixInputParameters audioMixInputParametersWithTrack:audioTrack];
    params.audioTapProcessor = tap;
    CFRelease(tap);

    AVMutableAudioMix *mix = [AVMutableAudioMix audioMix];
    mix.inputParameters = @[params];
    item.audioMix = mix;
}

@end
